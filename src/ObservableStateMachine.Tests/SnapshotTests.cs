namespace ObservableStateMachine.Tests;

public class SnapshotTests
{
    [Fact]
    public void 復元は呼び出しの中で完了し次のフレームからTickする()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        f.Machine.CaptureSnapshot(0);
        f.Machine.TryTransition<StateB>();
        f.A.Complete();

        f.Machine.RestoreSnapshot(0);

        // EnterとExitの代わりに、RestoreとDiscardが呼ばれる。
        Assert.Equal(["StateA.Enter", "StateA.Exit", "StateB.Enter", "StateB.Discard", "StateA.Restore"], f.Calls);
        Assert.Equal(typeof(StateA), f.Machine.CurrentStateType);
        Assert.False(f.Machine.IsTransitionRequested);

        f.Frames.Advance();
        Assert.Equal("StateA.Tick", f.Calls.Last());
        Assert.Single(f.Calls, "StateA.Tick");
    }

    [Fact]
    public void 同じステートへも復元でき古い購読は残らない()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        f.Machine.CaptureSnapshot(0);

        for (var i = 0; i < 10; i++) { f.Machine.RestoreSnapshot(0); }
        f.Frames.Advance();

        Assert.Single(f.Calls, "StateA.Tick");
        Assert.Equal(1, f.Frames.GetRegisteredCount());
    }

    [Fact]
    public void 指定済みの遷移先も復元する()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        f.Machine.CaptureSnapshot(0);
        f.Machine.TryTransition<StateB>();
        f.Machine.CaptureSnapshot(1);

        f.Machine.RestoreSnapshot(0);
        Assert.False(f.Machine.IsTransitionRequested);

        f.Machine.RestoreSnapshot(1);
        Assert.True(f.Machine.IsTransitionRequested);
        f.A.Complete();
        Assert.Equal(typeof(StateB), f.Machine.CurrentStateType);
    }

    [Fact]
    public async Task 復元後の遷移とキャンセルでは通常どおりExitを呼ぶ()
    {
        var f = new StateMachineFixture();
        var run = f.Run();
        f.Machine.CaptureSnapshot(0);
        f.Machine.RestoreSnapshot(0);

        f.Machine.Cancel();

        await StateMachineFixture.AssertCanceled(run);
        Assert.Equal(["StateA.Enter", "StateA.Discard", "StateA.Restore", "StateA.Exit"], f.Calls);
    }

    [Fact]
    public async Task 終了後に復元するとRunAsyncで再開する()
    {
        var f = new StateMachineFixture();
        var run = f.Run();
        f.Machine.TryTransition<StateB>();
        f.Machine.CaptureSnapshot(0);
        f.Machine.Cancel();
        await StateMachineFixture.AssertCanceled(run);

        f.Machine.RestoreSnapshot(0);
        Assert.Null(f.Machine.CurrentStateType);

        // 再開する前に保存し直しても、同じ状態として扱う。
        f.Machine.CaptureSnapshot(1);
        f.Machine.SetInitialState<StateB>();
        f.Machine.RestoreSnapshot(1);

        _ = f.Run();
        Assert.Equal("StateA.Restore", f.Calls.Last());
        Assert.Equal(typeof(StateA), f.Machine.CurrentStateType);
        f.A.Complete();
        Assert.Equal(typeof(StateB), f.Machine.CurrentStateType);
    }

    [Fact]
    public async Task 開始前へ復元するとRunAsyncが終了し初期ステートから再実行できる()
    {
        var f = new StateMachineFixture();
        f.Machine.CaptureSnapshot(0);
        var run = f.Run();

        f.Machine.RestoreSnapshot(0);
        await StateMachineFixture.Finish(run);

        Assert.Equal(["StateA.Enter", "StateA.Discard"], f.Calls);

        _ = f.Run();
        Assert.Equal("StateA.Enter", f.Calls.Last());
    }

    [Fact]
    public async Task 復元後にSetInitialStateを呼ぶと初期ステートを優先する()
    {
        var f = new StateMachineFixture();
        var run = f.Run();
        f.Machine.TryTransition<StateB>();
        f.Machine.CaptureSnapshot(0);
        f.Machine.Cancel();
        await StateMachineFixture.AssertCanceled(run);
        f.Machine.RestoreSnapshot(0);

        f.Machine.SetInitialState<StateB>();
        _ = f.Run();

        Assert.Equal("StateB.Enter", f.Calls.Last());
        Assert.False(f.Machine.IsTransitionRequested);
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("Tick")]
    [InlineData("Exit")]
    [InlineData("Restore")]
    [InlineData("Discard")]
    [InlineData("Lifetime")]
    public void コールバックの中からは保存も復元もできない(string callback)
    {
        var f = new StateMachineFixture();
        var exceptions = new List<Exception?>();
        f.Machine.CaptureSnapshot(1);
        void TrySnapshot()
        {
            exceptions.Add(Record.Exception(() => f.Machine.CaptureSnapshot(0)));
            exceptions.Add(Record.Exception(() => f.Machine.RestoreSnapshot(1)));
        }

        switch (callback)
        {
            case "Enter": f.A.Entering = TrySnapshot; break;
            case "Tick": f.A.Ticking = TrySnapshot; break;
            case "Exit": f.A.Exiting = TrySnapshot; break;
            case "Restore": f.A.Restoring = TrySnapshot; break;
            case "Discard": f.A.Discarding = TrySnapshot; break;
            case "Lifetime": f.A.LifetimeOverride = ticks => { TrySnapshot(); return ticks; }; break;
        }

        _ = f.Run();
        if (callback is "Restore" or "Discard")
        {
            f.Machine.CaptureSnapshot(2);
            f.Machine.RestoreSnapshot(2);
        }

        f.Frames.Advance();
        f.A.Complete();

        Assert.NotEmpty(exceptions);
        Assert.All(exceptions, static x => Assert.Contains("callbacks", Assert.IsType<InvalidOperationException>(x).Message));
    }

    [Fact]
    public void OnTick内で終了した直後の続きからは復元できる()
    {
        var f = new StateMachineFixture();
        f.A.Ticking = f.A.Complete;
        Exception? exception = null;
        async Task RunThenCapture()
        {
            await f.Run();
            exception = Record.Exception(() => f.Machine.CaptureSnapshot(0));
        }

        var run = RunThenCapture();
        f.Frames.Advance();

        Assert.True(run.IsCompletedSuccessfully);
        Assert.Null(exception);
    }

    [Fact]
    public void 存在しないフレームの復元は失敗し元の状態を保つ()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        for (var frame = 0; frame <= StateMachineFixture.SnapshotCapacity; frame++) { f.Machine.CaptureSnapshot(frame); }
        f.Machine.TryTransition<StateB>();

        // 0 は 4 で上書き済み、5 は同じ場所に 1 があるだけで、どちらも別のフレームの状態へ戻してはならない。
        Assert.Throws<InvalidOperationException>(() => f.Machine.RestoreSnapshot(0));
        Assert.Throws<InvalidOperationException>(() => f.Machine.RestoreSnapshot(5));

        Assert.True(f.Machine.IsTransitionRequested);
        f.Frames.Advance();
        Assert.Equal("StateA.Tick", f.Calls.Last());

        // 上書きされていないフレームは、すべて復元できる。
        for (var frame = 1; frame <= StateMachineFixture.SnapshotCapacity; frame++) { f.Machine.RestoreSnapshot(frame); }
        Assert.False(f.Machine.IsTransitionRequested);
    }

    [Fact]
    public void フレーム番号と容量の誤りは例外になる()
    {
        var f = new StateMachineFixture();
        Assert.Throws<InvalidOperationException>(() => f.Machine.RestoreSnapshot(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Machine.CaptureSnapshot(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Machine.RestoreSnapshot(-1));

        var factory = new StateFactory<TestContextLog>();
        Assert.Throws<ArgumentOutOfRangeException>(() => StateMachine.Create(f.Log, factory, f.Frames, -1));

        // 容量を指定しない場合は使えない。
        using var disabled = StateMachine.Create(f.Log, factory, f.Frames);
        Assert.Throws<InvalidOperationException>(() => disabled.CaptureSnapshot(0));
        Assert.Throws<InvalidOperationException>(() => disabled.RestoreSnapshot(0));
    }

    [Fact]
    public async Task 開始したときと異なるSynchronizationContextからの復元は例外になる()
    {
        using var context = new SingleThreadSynchronizationContext();
        var f = new StateMachineFixture();
        var run = await context.InvokeAsync(() => f.Run());
        await context.InvokeAsync(() =>
        {
            f.Machine.CaptureSnapshot(0);
            f.Machine.TryTransition<StateB>();
            f.A.Complete();
            return true;
        });

        Assert.Throws<InvalidOperationException>(() => f.Machine.RestoreSnapshot(0));
        Assert.Equal(typeof(StateB), f.Machine.CurrentStateType);

        // 同じ SynchronizationContext からなら、呼び出しの中で復元が完了する。
        var restored = await context.InvokeAsync(() => { f.Machine.RestoreSnapshot(0); return f.Machine.CurrentStateType; });
        Assert.Equal(typeof(StateA), restored);

        await f.Machine.DisposeAsync();
        await StateMachineFixture.AssertCanceled(run);
    }

    [Fact]
    public async Task OnRestoreとOnDiscardの例外はRunAsyncへ届く()
    {
        var restore = new StateMachineFixture();
        restore.A.Restoring = static () => throw new InvalidDataException("restore");
        var restoreRun = restore.Run();
        restore.Machine.CaptureSnapshot(0);
        restore.Machine.RestoreSnapshot(0);
        Assert.Equal("restore", (await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(restoreRun))).Message);

        var discard = new StateMachineFixture();
        discard.A.Discarding = static () => throw new InvalidDataException("discard");
        var discardRun = discard.Run();
        discard.Machine.CaptureSnapshot(0);
        discard.Machine.RestoreSnapshot(0);
        Assert.Equal("discard", (await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(discardRun))).Message);

        // 失敗した復元の情報が、次の実行に持ち越されない。
        Assert.False(restore.Machine.IsTransitionRequested);
        Assert.False(discard.Machine.IsTransitionRequested);
    }

    [Fact]
    public void 破棄後の保存と復元はObjectDisposedExceptionになる()
    {
        var f = new StateMachineFixture();
        f.Machine.Dispose();

        Assert.Throws<ObjectDisposedException>(() => f.Machine.CaptureSnapshot(0));
        Assert.Throws<ObjectDisposedException>(() => f.Machine.RestoreSnapshot(0));
    }
}
