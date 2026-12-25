namespace ObservableStateMachine;

public sealed class StateFactory<TContext>
{
    internal readonly Dictionary<Type, Func<State<TContext>>> factories = [];

    public void Register<TState>(Func<TState> factory) where TState : State<TContext>
    {
        if (factories.ContainsKey(typeof(TState)))
        {
            throw new InvalidOperationException($"{typeof(TState).Name} is already registered. Use Replace if this is intentional.");
        }
        
        factories[typeof(TState)] = factory;
    }
    
    public void Replace<TState>(Func<TState> factory) where TState : State<TContext>
        => factories[typeof(TState)] = factory;
}