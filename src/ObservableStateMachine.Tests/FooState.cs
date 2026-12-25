using R3;

namespace ObservableStateMachine.Tests;

public class FooState : State<Unit>
{
    protected override Observable<Unit> Lifetime(Observable<Unit> ticks)
        => ticks.Take(TimeSpan.FromSeconds(1.5f));

    protected override void OnTick(Unit context)
        => Console.WriteLine($"{nameof(FooState)} Tick");
}