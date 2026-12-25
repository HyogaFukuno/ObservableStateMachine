using ObservableStateMachine;
using ObservableStateMachine.Tests;
using R3;

var factory = new StateFactory<Unit>();
factory.Register(() => new FooState());

var stateMachine = StateMachine.Create(Unit.Default, factory, ObservableSystem.DefaultFrameProvider);
stateMachine.SetInitialState<FooState>();

await stateMachine.RunAsync();
await stateMachine.DisposeAsync();