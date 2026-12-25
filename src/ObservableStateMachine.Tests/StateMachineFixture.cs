using R3;

namespace ObservableStateMachine.Tests;

/// <summary>StateA を初期 State とし、フレームを手動で進められるステートマシン一式。</summary>
public sealed class StateMachineFixture
{
    public const int SnapshotCapacity = 4;

    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public StateMachineFixture()
    {
        var factory = new StateFactory<TestContextLog>();
        factory.Register(() => A);
        factory.Register(() => B);

        Machine = StateMachine.Create(Log, factory, Frames, SnapshotCapacity);
        Machine.SetInitialState<StateA>();
        LogStart = Log.Snapshot().Length;
    }

    public TestContextLog Log { get; } = new();
    public FakeFrameProvider Frames { get; } = new();
    public StateA A { get; } = new();
    public StateB B { get; } = new();
    public IStateMachine<TestContextLog> Machine { get; }

    int LogStart { get; }

    /// <summary>初期化を除いた、実行開始後の呼び出し順。</summary>
    public IEnumerable<string> Calls => Log.Snapshot().Skip(LogStart).Where(static x => !x.EndsWith(".Initialize"));

    public Task Run() => RunWithToken(CancellationToken.None);

    public Task RunWithToken(CancellationToken ct) => Machine.RunAsync(ct).AsTask();

    /// <summary>テストが固まらないように、上限時間付きで完了を待つ。</summary>
    public static Task Finish(Task task) => task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

    public static async Task AssertCanceled(Task run)
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Finish(run));
        Assert.True(run.IsCanceled);
    }
}
