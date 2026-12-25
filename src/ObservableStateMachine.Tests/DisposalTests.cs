namespace ObservableStateMachine.Tests;

public class DisposalTests
{
    [Fact]
    public async Task 実行していなければ即座に破棄し二重に破棄しない()
    {
        var f = new StateMachineFixture();

        f.Machine.Dispose();
        f.Machine.Dispose();
        await f.Machine.DisposeAsync();

        Assert.Equal(["StateA.Dispose"], f.Calls);
    }

    [Fact]
    public async Task 破棄後の操作はObjectDisposedExceptionになる()
    {
        var f = new StateMachineFixture();
        f.Machine.Dispose();

        Assert.Throws<ObjectDisposedException>(() => f.Machine.Initialize());
        Assert.Throws<ObjectDisposedException>(() => f.Machine.At<StateA>());
        Assert.Throws<ObjectDisposedException>(() => f.Machine.TryTransition<StateB>());
        Assert.Throws<ObjectDisposedException>(() => f.Machine.Cancel());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => f.Run());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 実行中に破棄するとExitしてからStateを破棄する(bool useAsync)
    {
        var f = new StateMachineFixture();
        var run = f.Run();

        if (useAsync) { await f.Machine.DisposeAsync(); } else { f.Machine.Dispose(); }

        await StateMachineFixture.AssertCanceled(run);
        Assert.Equal(["StateA.Enter", "StateA.Exit", "StateA.Dispose"], f.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnTick内で破棄してもOnTickが戻るまでStateは破棄されない(bool useAsync)
    {
        var f = new StateMachineFixture();
        f.A.Ticking = () =>
        {
            if (useAsync) { _ = f.Machine.DisposeAsync().AsTask(); } else { f.Machine.Dispose(); }
            f.A.Complete();
            f.Log.Add("OnTickの末尾");
        };
        var run = f.Run();

        f.Frames.Advance();

        await StateMachineFixture.AssertCanceled(run);
        Assert.Equal(["StateA.Enter", "StateA.Tick", "OnTickの末尾", "StateA.Exit", "StateA.Dispose"], f.Calls);
    }

    public enum Before { Nothing, Dispose, DisposeAsync }

    [Theory]
    [InlineData(Before.Nothing)]
    [InlineData(Before.Dispose)]
    [InlineData(Before.DisposeAsync)]
    public async Task 別スレッドからのDisposeAsyncはStateの破棄完了まで待つ(Before before)
    {
        using var context = new SingleThreadSynchronizationContext();
        using var release = new ManualResetEventSlim();
        var f = new StateMachineFixture();
        f.A.Disposing = () => release.Wait(TimeSpan.FromSeconds(10));
        var run = await context.InvokeAsync(() => f.Run());

        var first = Task.CompletedTask;
        if (before == Before.Dispose) { f.Machine.Dispose(); }
        if (before == Before.DisposeAsync) { first = f.Machine.DisposeAsync().AsTask(); }
        var dispose = f.Machine.DisposeAsync().AsTask();

        // OnDispose を止めている間は、DisposeAsync も完了してはならない。
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(dispose.IsCompleted);
        Assert.False(f.A.IsDisposed);

        release.Set();
        await StateMachineFixture.Finish(Task.WhenAll(first, dispose));
        Assert.True(f.A.IsDisposed);
        await StateMachineFixture.AssertCanceled(run);
    }

    [Fact]
    public void あるStateのOnDisposeが失敗しても残りのStateを破棄する()
    {
        var f = new StateMachineFixture();
        f.Machine.Initialize();
        f.A.Disposing = static () => throw new InvalidDataException("dispose");

        f.Machine.Dispose();

        Assert.True(f.B.IsDisposed);
    }
}
