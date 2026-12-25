namespace ObservableStateMachine.Tests;

public class CompletionTests
{
    [Fact]
    public async Task OnEnter内のCompleteTickはTickせずに終了する()
    {
        var f = new StateMachineFixture();
        f.A.Entering = f.A.Complete;

        await StateMachineFixture.Finish(f.Run());

        Assert.Equal(["StateA.Enter", "StateA.Exit"], f.Calls);
    }

    [Fact]
    public void OnTick内のCompleteTickはOnTickが戻ってからExitする()
    {
        var f = new StateMachineFixture();
        f.A.Ticking = () =>
        {
            f.A.Complete();
            Assert.True(f.A.Host.TryTransition<StateB>());
            f.Log.Add("OnTickの末尾");
        };
        _ = f.Run();

        f.Frames.Advance();

        Assert.Equal(["StateA.Enter", "StateA.Tick", "OnTickの末尾", "StateA.Exit", "StateB.Enter"], f.Calls);
    }

    [Fact]
    public async Task OnTickの外から呼んだCompleteTickでも終了する()
    {
        var f = new StateMachineFixture();
        var run = f.Run();

        f.A.Complete();
        await StateMachineFixture.Finish(run);

        Assert.Equal(["StateA.Enter", "StateA.Exit"], f.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnTickの例外はExitの後にRunAsyncへ届く(bool completeBeforeThrow)
    {
        var f = new StateMachineFixture();
        f.A.Ticking = () =>
        {
            if (completeBeforeThrow) { f.A.Complete(); }
            throw new InvalidDataException("tick");
        };
        var run = f.Run();

        f.Frames.Advance();
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(run));

        Assert.Equal("tick", exception.Message);
        Assert.Equal(["StateA.Enter", "StateA.Tick", "StateA.Exit"], f.Calls);
    }

    [Fact]
    public async Task OnTickとOnExitの両方が例外を投げたらOnTickの例外を優先する()
    {
        var f = new StateMachineFixture();
        f.A.Ticking = static () => throw new InvalidDataException("tick");
        f.A.Exiting = static () => throw new InvalidDataException("exit");
        var run = f.Run();

        f.Frames.Advance();
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(run));

        Assert.Equal("tick", exception.Message);
    }

    [Fact]
    public async Task OnExitだけが例外を投げたらRunAsyncへ届く()
    {
        var f = new StateMachineFixture();
        f.A.Entering = f.A.Complete;
        f.A.Exiting = static () => throw new InvalidDataException("exit");

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(f.Run()));

        Assert.Equal("exit", exception.Message);
    }

    [Fact]
    public async Task OnEnterが例外を投げたらExitは呼ばれない()
    {
        var f = new StateMachineFixture();
        f.A.Entering = static () => throw new InvalidDataException("enter");

        await Assert.ThrowsAsync<InvalidDataException>(() => StateMachineFixture.Finish(f.Run()));

        Assert.Equal(["StateA.Enter"], f.Calls);
    }
}
