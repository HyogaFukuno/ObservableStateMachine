namespace ObservableStateMachine.Tests;

public class SnapshotTests
{
    [Fact]
    public void 復元は呼び出しの中で完了し次のフレームからTickする()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        var snapshot = f.Machine.CaptureSnapshot();
        f.Machine.TryTransition<StateB>();
        f.A.Complete();

        f.Machine.RestoreSnapshot(snapshot);

        // EnterとExitの代わりに、RestoreとDiscardが呼ばれる。
        Assert.Equal(["StateA.Enter", "StateA.Exit", "StateB.Enter", "StateB.Discard", "StateA.Restore"], f.Calls);
        Assert.Equal(typeof(StateA), f.Machine.CurrentStateType);
        Assert.Equal(snapshot, f.Machine.CaptureSnapshot());

        f.Frames.Advance();
        Assert.Equal("StateA.Tick", f.Calls.Last());
        Assert.Single(f.Calls, "StateA.Tick");
    }

    [Fact]
    public void 同じステートへも復元でき古い購読は残らない()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        var snapshot = f.Machine.CaptureSnapshot();

        for (var i = 0; i < 10; i++) { f.Machine.RestoreSnapshot(snapshot); }
        f.Frames.Advance();

        Assert.Single(f.Calls, "StateA.Tick");
        Assert.Equal(1, f.Frames.GetRegisteredCount());
    }

    [Fact]
    public void 指定済みの遷移先も復元する()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        var before = f.Machine.CaptureSnapshot();
        f.Machine.TryTransition<StateB>();
        var requested = f.Machine.CaptureSnapshot();
        Assert.Equal(new StateMachineSnapshot(typeof(StateA), typeof(StateB)), requested);

        f.Machine.RestoreSnapshot(before);
        Assert.False(f.Machine.IsTransitionRequested);

        f.Machine.RestoreSnapshot(requested);
        Assert.True(f.Machine.IsTransitionRequested);
        f.A.Complete();
        Assert.Equal(typeof(StateB), f.Machine.CurrentStateType);
    }

    [Fact]
    public async Task 復元後の遷移とキャンセルでは通常どおりExitを呼ぶ()
    {
        var f = new StateMachineFixture();
        var run = f.Run();
        f.Machine.RestoreSnapshot(f.Machine.CaptureSnapshot());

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
        var snapshot = f.Machine.CaptureSnapshot();
        f.Machine.Cancel();
        await StateMachineFixture.AssertCanceled(run);

        f.Machine.RestoreSnapshot(snapshot);
        Assert.Null(f.Machine.CurrentStateType);
        Assert.Equal(snapshot, f.Machine.CaptureSnapshot());

        _ = f.Run();
        Assert.Equal("StateA.Restore", f.Calls.Last());
        Assert.Equal(snapshot, f.Machine.CaptureSnapshot());
    }

    [Fact]
    public async Task 開始前へ復元するとRunAsyncが終了し初期ステートから再実行できる()
    {
        var f = new StateMachineFixture();
        var notStarted = f.Machine.CaptureSnapshot();
        Assert.Equal(new StateMachineSnapshot(null, typeof(StateA)), notStarted);
        var run = f.Run();

        f.Machine.RestoreSnapshot(notStarted);
        await StateMachineFixture.Finish(run);

        Assert.Equal(["StateA.Enter", "StateA.Discard"], f.Calls);
        Assert.Equal(notStarted, f.Machine.CaptureSnapshot());

        _ = f.Run();
        Assert.Equal("StateA.Enter", f.Calls.Last());
    }

    [Fact]
    public void 復元後にSetInitialStateを呼ぶと初期ステートを優先する()
    {
        var f = new StateMachineFixture();
        f.Machine.RestoreSnapshot(new StateMachineSnapshot(typeof(StateB), typeof(StateA)));

        f.Machine.SetInitialState<StateA>();
        _ = f.Run();

        Assert.Equal(["StateA.Enter"], f.Calls);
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
        void TrySnapshot()
        {
            exceptions.Add(Record.Exception(() => f.Machine.CaptureSnapshot()));
            exceptions.Add(Record.Exception(() => f.Machine.RestoreSnapshot(new StateMachineSnapshot(typeof(StateB), null))));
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
        if (callback is "Restore" or "Discard") { f.Machine.RestoreSnapshot(new StateMachineSnapshot(typeof(StateA), null)); }
        f.Frames.Advance();
        f.A.Complete();

        Assert.NotEmpty(exceptions);
        Assert.All(exceptions, static x => Assert.IsType<InvalidOperationException>(x));
        Assert.DoesNotContain("StateB.Restore", f.Calls);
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
            exception = Record.Exception(() => f.Machine.CaptureSnapshot());
        }

        var run = RunThenCapture();
        f.Frames.Advance();

        Assert.True(run.IsCompletedSuccessfully);
        Assert.Null(exception);
    }

    [Fact]
    public void 未登録の型を含む復元は失敗し元の状態を保つ()
    {
        var f = new StateMachineFixture();
        _ = f.Run();
        f.Machine.TryTransition<StateB>();
        var before = f.Machine.CaptureSnapshot();

        Assert.Throws<InvalidOperationException>(() => f.Machine.RestoreSnapshot(new StateMachineSnapshot(typeof(StateB), typeof(UnregisteredState))));

        Assert.Equal(before, f.Machine.CaptureSnapshot());
        f.Frames.Advance();
        Assert.Equal("StateA.Tick", f.Calls.Last());
    }

    [Fact]
    public async Task 開始したときと異なるSynchronizationContextからの復元は例外になる()
    {
        using var context = new SingleThreadSynchronizationContext();
        var f = new StateMachineFixture();
        var run = await context.InvokeAsync(() => f.Run());
        var snapshot = new StateMachineSnapshot(typeof(StateB), null);

        Assert.Throws<InvalidOperationException>(() => f.Machine.RestoreSnapshot(snapshot));
        Assert.Equal(typeof(StateA), f.Machine.CurrentStateType);

        // 同じ SynchronizationContext からなら、呼び出しの中で復元が完了する。
        var restored = await context.InvokeAsync(() => { f.Machine.RestoreSnapshot(snapshot); return f.Machine.CurrentStateType; });
        Assert.Equal(typeof(StateB), restored);

        await f.Machine.DisposeAsync();
        await StateMachineFixture.AssertCanceled(run);
    }

    [Fact]
    public async Task OnRestoreとOnDiscardの例外はRunAsyncへ届く()
    {
        var restore = new StateMachineFixture();
        restore.A.Restoring = static () => throw new InvalidDataException("restore");
        var restoreRun = restore.Run();
        restore.Machine.RestoreSnapshot(restore.Machine.CaptureSnapshot());
        Assert.Equal("restore", (await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(restoreRun))).Message);

        var discard = new StateMachineFixture();
        discard.A.Discarding = static () => throw new InvalidDataException("discard");
        var discardRun = discard.Run();
        discard.Machine.RestoreSnapshot(discard.Machine.CaptureSnapshot());
        Assert.Equal("discard", (await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(discardRun))).Message);

        // 失敗した復元の情報が、次の実行に持ち越されない。
        Assert.Equal(default, restore.Machine.CaptureSnapshot());
        Assert.Equal(default, discard.Machine.CaptureSnapshot());
    }

    [Fact]
    public void 破棄後の保存と復元はObjectDisposedExceptionになる()
    {
        var f = new StateMachineFixture();
        f.Machine.Dispose();

        Assert.Throws<ObjectDisposedException>(() => f.Machine.CaptureSnapshot());
        Assert.Throws<ObjectDisposedException>(() => f.Machine.RestoreSnapshot(default));
    }
}
