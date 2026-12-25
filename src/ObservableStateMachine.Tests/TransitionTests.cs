using R3;

namespace ObservableStateMachine.Tests;

public class TransitionTests
{
    [Fact]
    public void Enterは即座に呼ばれTickは次のフレームから毎フレーム呼ばれる()
    {
        var f = new StateMachineFixture();

        _ = f.Run();
        Assert.Equal(["StateA.Enter"], f.Calls);

        f.Frames.Advance();
        Assert.Equal(["StateA.Enter", "StateA.Tick"], f.Calls);

        f.Frames.Advance();
        Assert.Equal(["StateA.Enter", "StateA.Tick", "StateA.Tick"], f.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 遷移すると同じフレームでExitと次のEnterが呼ばれる(bool useTypeOverload)
    {
        var f = new StateMachineFixture();
        f.A.Ticking = () =>
        {
            Assert.True(useTypeOverload ? f.A.Host.TryTransition(typeof(StateB)) : f.A.Host.TryTransition<StateB>());
            Assert.True(f.A.Host.IsTransitionRequested);
            f.A.Complete();
        };

        _ = f.Run();
        Assert.Equal(typeof(StateA), f.Machine.CurrentStateType);

        f.Frames.Advance();
        Assert.Equal(["StateA.Enter", "StateA.Tick", "StateA.Exit", "StateB.Enter"], f.Calls);
        Assert.Equal(typeof(StateB), f.Machine.CurrentStateType);
        Assert.False(f.Machine.IsTransitionRequested);

        f.Frames.Advance();
        Assert.Equal("StateB.Tick", f.Calls.Last());
    }

    [Fact]
    public void 遷移後のEnterはフレームを進めたスレッドで呼ばれる()
    {
        var f = new StateMachineFixture();
        f.A.Ticking = () => { f.A.Host.TryTransition<StateB>(); f.A.Complete(); };
        _ = f.Run();

        f.Frames.Advance();

        // スレッドプールに移ると、ここではまだ Enter が呼ばれていないか、別スレッドで呼ばれている。
        Assert.Equal(Environment.CurrentManagedThreadId, f.B.EnterThreadId);
    }

    [Fact]
    public void CanBeTransitionがfalseならTryTransitionは失敗しForceTransitionは成功する()
    {
        var f = new StateMachineFixture();
        f.B.AllowTransition = false;
        _ = f.Run();

        Assert.False(f.Machine.TryTransition<StateB>());
        Assert.False(f.Machine.TryTransition(typeof(StateB)));
        Assert.False(f.Machine.IsTransitionRequested);

        f.Machine.ForceTransition<StateB>();
        Assert.True(f.Machine.IsTransitionRequested);
        f.A.Complete();

        Assert.Equal(typeof(StateB), f.Machine.CurrentStateType);
    }

    [Fact]
    public async Task 次のStateがなければ正常終了する()
    {
        var f = new StateMachineFixture();
        f.A.Ticking = f.A.Complete;
        var run = f.Run();

        f.Frames.Advance();
        await StateMachineFixture.Finish(run);

        Assert.Equal(["StateA.Enter", "StateA.Tick", "StateA.Exit"], f.Calls);
        Assert.Null(f.Machine.CurrentStateType);
    }

    [Fact]
    public void 同じStateへ再遷移できる()
    {
        var f = new StateMachineFixture();
        var enterCount = 0;
        f.A.Entering = () =>
        {
            // 1 回目の完了要求が 2 回目の滞在に持ち越されないことも確認する。
            if (++enterCount > 1) { return; }
            f.A.Host.TryTransition<StateA>();
            f.A.Complete();
        };

        _ = f.Run();
        f.Frames.Advance(2);

        Assert.Equal(["StateA.Enter", "StateA.Exit", "StateA.Enter", "StateA.Tick", "StateA.Tick"], f.Calls);
    }

    [Fact]
    public async Task Lifetimeが完了するとTickを終えてExitする()
    {
        var f = new StateMachineFixture();
        f.A.LifetimeOverride = static ticks => ticks.Take(2);
        var run = f.Run();

        f.Frames.Advance(5);
        await StateMachineFixture.Finish(run);

        Assert.Equal(["StateA.Enter", "StateA.Tick", "StateA.Tick", "StateA.Exit"], f.Calls);
    }

    [Fact]
    public void Lifetimeは滞在ごとに一度だけ購読される()
    {
        var f = new StateMachineFixture();
        var subscribed = 0;
        f.A.LifetimeOverride = ticks => ticks.Do(onSubscribe: () => subscribed++);

        _ = f.Run();
        f.Frames.Advance(3);

        Assert.Equal(1, subscribed);
    }

    [Fact]
    public void OverrideFrameProviderを指定するとそのフレームでTickする()
    {
        var f = new StateMachineFixture();
        var other = new FakeFrameProvider();
        f.A.FrameProviderOverride = other;
        _ = f.Run();

        f.Frames.Advance(3);
        Assert.Equal(["StateA.Enter"], f.Calls);

        other.Advance();
        Assert.Equal(["StateA.Enter", "StateA.Tick"], f.Calls);
    }
}
