using R3;

namespace ObservableStateMachine;

public abstract class State<TContext> : IDisposable
{
    protected IStateHost<TContext>? stateMachine;
    readonly Subject<Unit> completedSubject = new();
    bool disposed;

    protected internal virtual FrameProvider? OverrideFrameProvider => null;

    protected internal virtual bool CanBeTransition(TContext context) => true;
    protected virtual Observable<Unit> Lifetime(Observable<Unit> ticks) => ticks;
    protected virtual void OnInitialize(TContext context) { }
    protected virtual void OnEnter(TContext context) { }
    protected virtual void OnTick(TContext context) { }
    protected virtual void OnExit(TContext context) { }
    protected virtual void OnDispose() { }

    protected void CompleteTick() => completedSubject.OnNext(Unit.Default);
    
    internal void Initialize(IStateHost<TContext> machine, TContext context)
    {
        stateMachine = machine;
        OnInitialize(context);
    }
    
    internal Observable<Unit> Build(Observable<Unit> ticks) => Lifetime(ticks).TakeUntil(completedSubject);
    internal void Enter(TContext context) => OnEnter(context);
    internal void Tick(TContext context) => OnTick(context);
    internal void Exit(TContext context) => OnExit(context);
    
    public void Dispose()
    {
        if (disposed) { return; }

        disposed = true;
        OnDispose();
        completedSubject.Dispose();
        GC.SuppressFinalize(this);
    }
}