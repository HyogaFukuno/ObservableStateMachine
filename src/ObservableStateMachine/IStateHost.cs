namespace ObservableStateMachine;

public interface IStateHost<TContext>
{
    bool IsTransitionRequested { get; }

    void ForceTransition<TState>() where TState : State<TContext>;
    void ForceTransition(Type stateType);
    bool TryTransition<TState>() where TState : State<TContext>;
    bool TryTransition(Type stateType);
}