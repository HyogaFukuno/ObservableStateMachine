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

    [Fact]
    public void Register_引数がファクトリへ渡される()
    {
        var expected = new StateA();
        var factory = new StateFactory<TestContextLog>();
        factory.Register(expected, static state => state);

        using var machine = StateMachine.Create(new TestContextLog(), factory, new R3.FakeFrameProvider());

        Assert.Same(expected, machine.At<StateA>());
    }

    [Fact]
    public void Register_値型の引数は登録時の値が渡される()
    {
        var arg = (Allow: false, State: new StateA());
        var expected = arg.State;
        var factory = new StateFactory<TestContextLog>();
        factory.Register(arg, static x =>
        {
            x.State.AllowTransition = x.Allow;
            return x.State;
        });
        arg = (true, new StateA());

        using var machine = StateMachine.Create(new TestContextLog(), factory, new R3.FakeFrameProvider());

        Assert.Same(expected, machine.At<StateA>());
        Assert.False(expected.AllowTransition);
        Assert.NotSame(expected, arg.State);
    }

    [Fact]
    public void Register_nullの引数もそのまま渡される()
    {
        var factory = new StateFactory<TestContextLog>();
        factory.Register((string?)null, static x => new StateA { AllowTransition = x != null });

        using var machine = StateMachine.Create(new TestContextLog(), factory, new R3.FakeFrameProvider());

        Assert.False(machine.At<StateA>().AllowTransition);
    }

    [Fact]
    public void Register_引数ありとなしで同じ型を二重登録すると例外になる()
    {
        var factory = new StateFactory<TestContextLog>();
        factory.Register(() => new StateA());
        factory.Register(true, static allow => new StateB { AllowTransition = allow });

        Assert.Throws<InvalidOperationException>(() => factory.Register(true, static allow => new StateA { AllowTransition = allow }));
        Assert.Throws<InvalidOperationException>(() => factory.Register(() => new StateB()));
    }

    [Fact]
    public void Replace_引数ありのファクトリで置き換える()
    {
        var replaced = new StateA();
        var factory = new StateFactory<TestContextLog>();
        factory.Register(() => new StateA());
        factory.Replace(replaced, static state => state);

        using var machine = StateMachine.Create(new TestContextLog(), factory, new R3.FakeFrameProvider());

        Assert.Same(replaced, machine.At<StateA>());
    }

    [Fact]
    public void Replace_参照型の引数ではアロケーションが発生しない()
    {
        var arg = new StateA();
        var factory = new StateFactory<TestContextLog>();
        // static ラムダのキャッシュと Dictionary の確保を先に済ませる。
        Replace(factory, arg);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) { Replace(factory, arg); }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);

        static void Replace(StateFactory<TestContextLog> factory, StateA arg) => factory.Replace(arg, static state => state);
    }
}
