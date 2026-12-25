using R3;

namespace ObservableStateMachine.Tests;

public class SetupTests
{
    [Fact]
    public void Initialize_登録した全Stateを一度だけ生成して初期化する()
    {
        var log = new TestContextLog();
        var created = 0;
        var factory = new StateFactory<TestContextLog>();
        factory.Register(() => { created++; return new StateA(); });
        factory.Register(() => { created++; return new StateB(); });
        using var machine = StateMachine.Create(log, factory, new FakeFrameProvider());

        var a = machine.At<StateA>();
        machine.Initialize();
        machine.Initialize();

        Assert.Equal(2, created);
        Assert.Equal(["StateA.Initialize", "StateB.Initialize"], log.Snapshot());
        Assert.Same(a, machine.At<StateA>());
        Assert.Same(a, machine.At(typeof(StateA)));
    }

    [Fact]
    public void At_未登録の型は例外になる()
    {
        var f = new StateMachineFixture();

        Assert.Throws<InvalidOperationException>(() => f.Machine.At<UnregisteredState>());
        Assert.Throws<InvalidOperationException>(() => f.Machine.At(typeof(UnregisteredState)));
        Assert.Throws<InvalidOperationException>(() => f.Machine.SetInitialState<UnregisteredState>());
    }

    [Fact]
    public void 実行前の遷移要求は例外になる()
    {
        var f = new StateMachineFixture();

        Assert.Throws<InvalidOperationException>(() => f.Machine.TryTransition<StateB>());
        Assert.Throws<InvalidOperationException>(() => f.Machine.TryTransition(typeof(StateB)));
        Assert.Throws<InvalidOperationException>(() => f.Machine.ForceTransition<StateB>());
        Assert.Throws<InvalidOperationException>(() => f.Machine.ForceTransition(typeof(StateB)));
    }

    [Fact]
    public async Task 実行中の初期化と二重実行は例外になる()
    {
        var f = new StateMachineFixture();
        var run = f.Run();

        Assert.Throws<InvalidOperationException>(() => f.Machine.Initialize());
        Assert.Throws<InvalidOperationException>(() => f.Machine.SetInitialState<StateB>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run());
        Assert.False(run.IsCompleted);
    }
}
