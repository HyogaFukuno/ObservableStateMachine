using R3;

namespace ObservableStateMachine.Tests;

/// <summary>State のメンバ変数の値が、定義した範囲だけ保存、復元されることを確かめる。</summary>
public class StateSnapshotTests
{
    sealed class Context
    {
        public List<string> Calls { get; } = [];
    }

    struct CounterSnapshot
    {
        public int Count;
        public List<int>? Items;
    }

    abstract class CounterState : State<Context, CounterSnapshot>
    {
        public int Count { get; set; }
        public int NotSaved { get; set; }
        public List<int> Items { get; set; } = [];
        public Action? Capturing { get; set; }
        public Action? Restoring { get; set; }

        public void Complete() => CompleteTick();

        protected override CounterSnapshot CaptureState()
        {
            Capturing?.Invoke();
            return new CounterSnapshot { Count = Count, Items = Items };
        }

        protected override void RestoreState(CounterSnapshot snapshot)
        {
            Restoring?.Invoke();
            Count = snapshot.Count;
            Items = snapshot.Items!;
        }

        protected override void OnInitialize(Context context) => Count = 100;

        protected override void OnTick(Context context) => Count++;

        protected override void OnDiscard(Context context) => context.Calls.Add($"{GetType().Name}.Discard:{Count}");

        protected override void OnResume(Context context) => context.Calls.Add($"{GetType().Name}.Resume:{Count}");
    }

    sealed class First : CounterState;

    sealed class Second : CounterState;

    // 値を保存しない State が混ざっていても動作する。
    sealed class Plain : State<Context>;

    static (IStateMachine<Context> Machine, ManualFrameProvider Frames, Context Context) Start(int capacity = 4)
    {
        var context = new Context();
        var frames = new ManualFrameProvider();
        var factory = new StateFactory<Context>();
        factory.Register(static () => new Plain());
        factory.Register(static () => new First());
        factory.Register(static () => new Second());
        var machine = StateMachine.Create(context, factory, frames, capacity);
        machine.At<Plain>();
        machine.SetInitialState<First>();
        _ = machine.RunAsync();
        return (machine, frames, context);
    }

    [Fact]
    public void 定義した値だけを復元する()
    {
        var (machine, frames, _) = Start();
        var state = machine.At<First>();
        var items = state.Items;
        items.Add(1);
        machine.CaptureSnapshot(0);

        frames.Advance();
        frames.Advance();
        state.NotSaved = 5;
        items.Add(2);
        state.Items = [];
        Assert.Equal(102, state.Count);

        machine.RestoreSnapshot(0);

        Assert.Equal(100, state.Count);
        Assert.Equal(5, state.NotSaved);
        // 参照型は参照だけが戻り、中身は戻らない。
        Assert.Same(items, state.Items);
        Assert.Equal([1, 2], state.Items);
    }

    [Fact]
    public void 滞在していないステートの値も復元しOnDiscardとOnResumeの間に行う()
    {
        var (machine, _, context) = Start();
        var first = machine.At<First>();
        var second = machine.At<Second>();
        first.Count = 1;
        second.Count = 2;
        machine.CaptureSnapshot(0);

        first.Count = 10;
        second.Count = 20;
        machine.ForceTransition<Second>();
        first.Complete();
        machine.RestoreSnapshot(0);

        Assert.Equal((1, 2), (first.Count, second.Count));
        Assert.Equal(["Second.Discard:20", "First.Resume:1"], context.Calls);
    }

    [Fact]
    public void 保存より後に生成されたステートは生成直後の値へ戻す()
    {
        var (machine, _, _) = Start();
        machine.CaptureSnapshot(0);
        var second = machine.At<Second>();
        second.Count = 20;
        machine.CaptureSnapshot(1);
        second.Count = 30;

        machine.RestoreSnapshot(0);
        Assert.Equal(100, second.Count);

        machine.RestoreSnapshot(1);
        Assert.Equal(20, second.Count);
    }

    [Fact]
    public async Task 終了後に復元しても値が戻る()
    {
        var (machine, frames, _) = Start();
        var first = machine.At<First>();
        machine.CaptureSnapshot(0);
        frames.Advance();
        machine.Cancel();
        Assert.Null(machine.CurrentStateType);

        machine.RestoreSnapshot(0);
        Assert.Equal(100, first.Count);

        var run = machine.RunAsync(CancellationToken.None).AsTask();
        frames.Advance();
        Assert.Equal(101, first.Count);
        await machine.DisposeAsync();
        await StateMachineFixture.AssertCanceled(run);
    }

    [Fact]
    public async Task RestoreStateの例外は実行中ならRunAsyncへ実行中でなければ呼び出し元へ届く()
    {
        var factory = new StateFactory<Context>();
        factory.Register(static () => new First());
        using var machine = StateMachine.Create(new Context(), factory, new ManualFrameProvider(), 4);
        machine.SetInitialState<First>();
        var run = machine.RunAsync(CancellationToken.None).AsTask();
        machine.CaptureSnapshot(0);
        machine.At<First>().Restoring = static () => throw new InvalidDataException();

        machine.RestoreSnapshot(0);

        await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(run));
        Assert.Null(machine.CurrentStateType);
        Assert.Throws<InvalidDataException>(() => machine.RestoreSnapshot(0));

        // 失敗した後でも、もう一度復元して再開できる。
        machine.At<First>().Restoring = null;
        machine.RestoreSnapshot(0);
        _ = machine.RunAsync(CancellationToken.None);
        Assert.Equal(typeof(First), machine.CurrentStateType);
    }

    [Fact]
    public void 保存に失敗したフレームは復元できない()
    {
        var (machine, frames, _) = Start();
        var first = machine.At<First>();
        machine.CaptureSnapshot(0);
        first.Capturing = static () => throw new InvalidDataException();

        Assert.Throws<InvalidDataException>(() => machine.CaptureSnapshot(0));
        Assert.Throws<InvalidOperationException>(() => machine.RestoreSnapshot(0));

        // 失敗しても実行は続いており、次の保存と復元はできる。
        first.Capturing = null;
        machine.CaptureSnapshot(0);
        frames.Advance();
        machine.RestoreSnapshot(0);
        Assert.Equal(100, first.Count);
    }

    [Fact]
    public void 保存と復元の処理の中から保存や復元はできない()
    {
        var (machine, _, _) = Start();
        var first = machine.At<First>();
        machine.CaptureSnapshot(0);
        var exceptions = new List<Exception?>();
        void TrySnapshot()
        {
            exceptions.Add(Record.Exception(() => machine.CaptureSnapshot(1)));
            exceptions.Add(Record.Exception(() => machine.RestoreSnapshot(0)));
        }

        first.Capturing = TrySnapshot;
        first.Restoring = TrySnapshot;
        machine.CaptureSnapshot(0);
        machine.RestoreSnapshot(0);

        Assert.Equal(4, exceptions.Count);
        Assert.All(exceptions, static x => Assert.IsType<InvalidOperationException>(x));
    }

    [Fact]
    public void 容量を指定しない場合はCaptureStateを呼ばない()
    {
        var factory = new StateFactory<Context>();
        factory.Register(static () => new First { Capturing = static () => throw new InvalidDataException() });
        using var machine = StateMachine.Create(new Context(), factory, new ManualFrameProvider());

        Assert.Equal(100, machine.At<First>().Count);
    }

    [Fact]
    public void 保存ではヒープを確保しない()
    {
        const int count = 10_000;
        var (machine, _, _) = Start(capacity: 60);
        machine.At<Second>();
        machine.CaptureSnapshot(0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 1; frame <= count; frame++) { machine.CaptureSnapshot(frame); }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }
}
