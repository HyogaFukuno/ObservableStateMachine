using R3;

namespace ObservableStateMachine;

public interface IStateMachine<TContext> : IStateHost<TContext>, IDisposable, IAsyncDisposable
{
    Type? CurrentStateType { get; }

    void Initialize();
    
    void SetInitialState<TState>() where TState : State<TContext>;
    
    TState At<TState>() where TState : State<TContext>;

    State<TContext> At(Type stateType);

    ValueTask RunAsync(CancellationToken ct = default);

    void Cancel();
}