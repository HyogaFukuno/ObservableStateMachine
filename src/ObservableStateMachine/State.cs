using R3;

namespace ObservableStateMachine;

public abstract class State<TContext> : IDisposable
{
    protected IStateHost<TContext>? stateMachine;
    readonly Subject<Unit> completedSubject = new();
#if NET9_0_OR_GREATER
    readonly Lock tickGate = new();
#else
    readonly object tickGate = new();
#endif    
    TaskCompletionSource<bool>? tickCompletion;
    bool ticking;
    bool disposed;

    internal bool IsCompletionRequested { get; private set; }

    protected internal virtual FrameProvider? OverrideFrameProvider => null;

    protected internal virtual bool CanBeTransition(TContext context) => true;
    protected virtual Observable<Unit> Lifetime(Observable<Unit> ticks) => ticks;
    protected virtual void OnInitialize(TContext context) { }
    protected virtual void OnEnter(TContext context) { }
    protected virtual void OnTick(TContext context) { }
    protected virtual void OnExit(TContext context) { }
    protected virtual void OnDispose() { }

    protected void CompleteTick()
    {
        // OnEnter の時点ではまだ購読が始まっておらず通知が失われるため、要求されたことも記録しておく。
        IsCompletionRequested = true;
        completedSubject.OnNext(Unit.Default);
    }
    
    internal void Initialize(IStateHost<TContext> machine, TContext context)
    {
        stateMachine = machine;
        OnInitialize(context);
    }
    
    internal Observable<Unit> Build(Observable<Unit> ticks) => Lifetime(ticks).TakeUntil(completedSubject);

    internal void Enter(TContext context)
    {
        IsCompletionRequested = false;
        OnEnter(context);
    }

    internal void Tick(TContext context)
    {
        lock (tickGate) { ticking = true; }

        try
        {
            OnTick(context);
        }
        catch (Exception e)
        {
            // 待機者がいる場合、購読はすでに終了していて例外が届かないため、待機者へ渡す。
            EndTick()?.TrySetException(e);
            throw;
        }

        EndTick()?.TrySetResult(true);
    }

    /// <summary>実行中の OnTick が戻るまで待つ。実行中でなければ即座に完了する。</summary>
    internal Task WaitForTickAsync()
    {
        lock (tickGate)
        {
            if (!ticking) { return Task.CompletedTask; }

            // 続きを OnTick と同じスレッド・同じフレームで実行するため、RunContinuationsAsynchronously は付けない。
            tickCompletion ??= new TaskCompletionSource<bool>();
            return tickCompletion.Task;
        }
    }

    TaskCompletionSource<bool>? EndTick()
    {
        lock (tickGate)
        {
            ticking = false;
            var completion = tickCompletion;
            tickCompletion = null;
            return completion;
        }
    }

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