namespace ObservableStateMachine.Tests;

public class CancellationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task キャンセルするとExitしてからRunAsyncがキャンセルになる(bool overrideFrameProvider, bool useToken)
    {
        var f = new StateMachineFixture();
        if (overrideFrameProvider) { f.A.FrameProviderOverride = f.Frames; }
        using var cts = new CancellationTokenSource();
        var run = f.RunWithToken(cts.Token);
        f.Frames.Advance();

        if (useToken) { cts.Cancel(); } else { f.Machine.Cancel(); }

        await StateMachineFixture.AssertCanceled(run);
        Assert.Equal(["StateA.Enter", "StateA.Tick", "StateA.Exit"], f.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnTick内のキャンセルはOnTickが戻ってからExitする(bool useToken)
    {
        var f = new StateMachineFixture();
        using var cts = new CancellationTokenSource();
        f.A.Ticking = () =>
        {
            if (useToken) { cts.Cancel(); } else { f.Machine.Cancel(); }
            f.Log.Add("OnTickの末尾");
        };
        var run = f.RunWithToken(cts.Token);

        f.Frames.Advance();

        await StateMachineFixture.AssertCanceled(run);
        Assert.Equal(["StateA.Enter", "StateA.Tick", "OnTickの末尾", "StateA.Exit"], f.Calls);
    }

    [Fact]
    public async Task キャンセル後に初期Stateを設定すれば再実行できる()
    {
        var f = new StateMachineFixture();
        var first = f.Run();
        f.Machine.Cancel();
        await StateMachineFixture.AssertCanceled(first);

        f.Machine.SetInitialState<StateB>();
        _ = f.Run();
        f.Frames.Advance();

        Assert.Equal(["StateA.Enter", "StateA.Exit", "StateB.Enter", "StateB.Tick"], f.Calls);
    }
}
