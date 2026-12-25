namespace ObservableStateMachine.Tests;

public class StateFactoryTests
{
    [Fact]
    public void Register_同じ型を二重登録すると例外になる()
    {
        var factory = new StateFactory<TestContextLog>();
        factory.Register(() => new StateA());

        Assert.Throws<InvalidOperationException>(() => factory.Register(() => new StateA()));
    }

    [Fact]
    public void Replace_登録済みのファクトリを置き換える()
    {
        var replaced = new StateA();
        var factory = new StateFactory<TestContextLog>();
        factory.Register(() => new StateA());
        factory.Replace(() => replaced);

        using var machine = StateMachine.Create(new TestContextLog(), factory, new R3.FakeFrameProvider());

        Assert.Same(replaced, machine.At<StateA>());
    }
}
