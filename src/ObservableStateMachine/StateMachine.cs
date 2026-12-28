using System.Runtime.ExceptionServices;
using R3;

namespace ObservableStateMachine;


/// <summary>
/// <see cref="IStateMachine{TContext}"/> のインスタンスを生成するエントリポイント。
/// </summary>
public static class StateMachine
{
    /// <summary>
    /// ステートマシンを生成する。
    /// </summary>
    /// <remarks>
    /// <paramref name="factory"/> の登録内容はこの時点でコピーされるため、
    /// 生成後にファクトリを変更しても、返されたステートマシンには影響しない。
    /// </remarks>
    /// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
    /// <param name="context">全ステートへ渡される共有コンテキスト。</param>
    /// <param name="factory">使用するステートの生成方法を登録したファクトリ。</param>
    /// <param name="frameProvider">
    /// Tick の基準となるフレームを供給する <see cref="FrameProvider"/>。Unity では <c>UnityFrameProvider.Update</c> などを指定する。
    /// ステートごとに変更する場合は <see cref="State{TContext}.OverrideFrameProvider"/> を使う。
    /// </param>
    /// <param name="snapshotCapacity">
    /// 保持するスナップショットの数。連続するフレームで保存する場合、直近のこの数だけ復元できる。
    /// 既定の 0 では保存場所を確保せず、スナップショットは使えない。
    /// </param>
    /// <returns>生成したステートマシン。使い終わったら破棄すること。</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="snapshotCapacity"/> が負の場合。</exception>
    public static IStateMachine<TContext> Create<TContext>(TContext context,
                                                           StateFactory<TContext> factory,
                                                           FrameProvider frameProvider,
                                                           int snapshotCapacity = 0)
    {
        if (snapshotCapacity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshotCapacity), snapshotCapacity, "The capacity must not be negative.");
        }

        return new StateMachine<TContext>(context, factory, frameProvider, snapshotCapacity);
    }
}


/// <summary>
/// <see cref="IStateMachine{TContext}"/> の実装。
/// </summary>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
/// <param name="context">全ステートへ渡される共有コンテキスト。</param>
/// <param name="factory">使用するステートの生成方法を登録したファクトリ。</param>
/// <param name="frameProvider">Tick の基準となるフレームを供給する <see cref="FrameProvider"/>。</param>
/// <param name="snapshotCapacity">保持するスナップショットの数。</param>
internal sealed class StateMachine<TContext>(TContext context,
                                             StateFactory<TContext> factory,
                                             FrameProvider frameProvider,
                                             int snapshotCapacity) : IStateMachine<TContext>
{
    /// <summary>あるフレームで、ステートマシンがどのステートにいたかの記録。値は各ステートが同じ番号の場所に保存する。</summary>
    struct SnapshotSlot
    {
        public bool IsValid;
        public int Frame;
        public State<TContext>? Current;
        public Type? CurrentType;
        public State<TContext>? Next;
        public Type? NextType;
        // 保存した時点で生成済みだったステートの数。これ以降に生成されたステートには保存した値がない。
        public int StateCount;
    }

    readonly TContext context = context;
    readonly Dictionary<Type, StateRegistration<TContext>> factories = new(factory.factories);
    readonly Observable<Unit> ticks = Observable.EveryUpdate(frameProvider);
    readonly Dictionary<Type, State<TContext>> states = [];
    // 生成した順に並べたステート。破棄するまで増えるだけなので、番号がずれない。
    readonly List<State<TContext>> createdStates = [];
    readonly SnapshotSlot[] snapshotSlots = new SnapshotSlot[snapshotCapacity];
    CancellationTokenSource? exitCancellationTokenSource;
    TaskCompletionSource<bool>? runCompletion;
    State<TContext>? nextState;
    Type? nextStateType;
    Type? currentStateType;
    State<TContext>? currentState;
    // ステートの続きが同期的に実行される SynchronizationContext。復元が呼び出しの中で完了することを保証するために使う。
    SynchronizationContext? tickSynchronizationContext;
    // nextState が遷移先ではなく復元先であることを表す。復元後に戻す遷移先は restoredNextState に置く。
    bool restoreRequested;
    State<TContext>? restoredNextState;
    Type? restoredNextStateType;
    // 実行中のステートを、Exit ではなく Discard で打ち切ることを表す。
    bool discardRequested;
    // Discard の後に書き戻す値の保存場所と、そこに値があるステートの数。
    int restoreIndex;
    int restoreStateCount;
    bool stopRequested;
    // 各ステートの値を保存、復元している途中であることを表す。
    bool processingSnapshot;
    bool disposed;

    public bool IsTransitionRequested => nextState != null;
    public Type? CurrentStateType => currentStateType;
    
    public void ForceTransition<TState>() where TState : State<TContext>
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource == null)
        {
            throw new InvalidOperationException("The method can only be called when the StateMachine is running.");
        }

        var to = At<TState>();
        nextState = to;
        nextStateType = typeof(TState);
    }

    public void ForceTransition(Type stateType)
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource == null)
        {
            throw new InvalidOperationException("The method can only be called when the StateMachine is running.");
        }

        var to = At(stateType);
        nextState = to;
        nextStateType = stateType;
    }

    public bool TryTransition<TState>() where TState : State<TContext>
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource == null)
        {
            throw new InvalidOperationException("The method can only be called when the StateMachine is running.");
        }

        var to = At<TState>();
        if (!to.CanBeTransition(context)) { return false; }

        nextState = to;
        nextStateType = typeof(TState);
        return true;
    }

    public bool TryTransition(Type stateType)
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource == null)
        {
            throw new InvalidOperationException("The method can only be called when the StateMachine is running.");
        }

        var to = At(stateType);
        if (!to.CanBeTransition(context)) { return false; }

        nextState = to;
        nextStateType = stateType;
        return true;
    }
    
    public void Initialize()
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource != null)
        {
            throw new InvalidOperationException("The method can only be called when the StateMachine is not running.");
        }

        // キーは必ず Register 時の型を使う。ファクトリが派生型を返しても At<TState>() と食い違わないようにするため。
        foreach (var pair in factories)
        {
            // At<TState>() で生成済みのインスタンスを破棄せず再利用する。
            if (states.ContainsKey(pair.Key)) { continue; }

            CreateState(pair.Key, pair.Value);
        }
    }

    public void SetInitialState<TState>() where TState : State<TContext>
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource != null)
        {
            throw new InvalidOperationException("The method can only be called when the StateMachine is not running.");
        }
        
        var initial = At<TState>();
        ClearRestore();
        nextState = initial;
        nextStateType = typeof(TState);
    }

    public TState At<TState>() where TState : State<TContext>
    {
        ThrowIfDisposed();

        if (states.TryGetValue(typeof(TState), out var cached))
        {
            return (TState)cached;
        }

        if (!factories.TryGetValue(typeof(TState), out var registration))
        {
            throw new InvalidOperationException($"Type {typeof(TState).Name} is not registered in the factory. Did you forget to add it to StateFactory?");
        }

        return (TState)CreateState(typeof(TState), registration);
    }

    public State<TContext> At(Type stateType)
    {
        ThrowIfDisposed();

        if (states.TryGetValue(stateType, out var cached))
        {
            return cached;
        }

        if (!factories.TryGetValue(stateType, out var registration))
        {
            throw new InvalidOperationException($"Type {stateType.Name} is not registered in the factory. Did you forget to add it to StateFactory?");
        }

        return CreateState(stateType, registration);
    }

    State<TContext> CreateState(Type stateType, StateRegistration<TContext> registration)
    {
        var state = registration.Create();
        state.Initialize(this, context);
        if (snapshotSlots.Length > 0) { state.PrepareSnapshots(snapshotSlots.Length); }

        states[stateType] = state;
        createdStates.Add(state);
        return state;
    }

    public async ValueTask RunAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (exitCancellationTokenSource != null)
        {
            throw new InvalidOperationException("StateMachine is already running.");
        }

        // Cancel/Dispose によってフィールドが差し変わってもループ条件が壊れないようにローカルに退避する。
        var exitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        exitCancellationTokenSource = exitCts;

        // DisposeAsync が「巻き戻りの完了」を待つための通知口。
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        runCompletion = completion;
        var stopped = false;

        try
        {
            while (!exitCts.IsCancellationRequested)
            {
                if (stopRequested)
                {
                    stopped = true;
                    break;
                }

                if (nextState == null)
                {
                    break;
                }

                var current = nextState;
                currentStateType = nextStateType;
                var isRestore = restoreRequested;
                nextState = restoredNextState;
                nextStateType = restoredNextStateType;
                ClearRestore();

                await RunStateAsync(current, isRestore, exitCts.Token);
            }
        }
        finally
        {
            // 正常終了・キャンセル・例外のいずれでも実行状態を解除し、再度 RunAsync できるようにする
            if (ReferenceEquals(exitCancellationTokenSource, exitCts))
            {
                exitCancellationTokenSource = null;
            }
            
            exitCts.Dispose();
            currentState = null;
            currentStateType = null;
            tickSynchronizationContext = null;
            discardRequested = false;
            stopRequested = false;
            ClearRestore();

            // 実行していない時点へ復元した場合だけは、そのとき指定されていた初期ステートを残す。
            if (!stopped)
            {
                nextState = null;
                nextStateType = null;
            }

            try
            {
                // 実行中に Dispose された場合、State の破棄はここまで巻き戻ってから行う。
                if (disposed)
                {
                    DisposeStates();
                }
            }
            finally
            {
                // DisposeAsync の待機側が State の破棄より先に再開しないよう、完了通知は必ず最後に行う。
                if (ReferenceEquals(runCompletion, completion))
                {
                    runCompletion = null;
                }

                completion.TrySetResult(true);
            }
        }
    }


    /// <summary>
    /// 一つのステートを、Enter から Exit まで実行する。
    /// </summary>
    /// <param name="current">実行するステート。</param>
    /// <param name="isRestore">スナップショットの復元による再開かどうか。</param>
    /// <param name="ct">ステートマシン全体の停止を表すキャンセルトークン。</param>
    async Task RunStateAsync(State<TContext> current, bool isRestore, CancellationToken ct)
    {
        currentState = current;

        // キャンセルは ForEachAsync だけに任せる。EveryUpdate にもトークンを渡すと、キャンセルが正常完了として届いてしまう。
        var stateTicks = current.OverrideFrameProvider != null
            ? Observable.EveryUpdate(current.OverrideFrameProvider)
            : ticks;

        var stateTickObservable = current.Build(stateTicks);

        if (isRestore) { current.Resume(context); } else { current.Enter(context); }

        ExceptionDispatchInfo? error = null;
        try
        {
            try
            {
                // OnEnter 内で CompleteTick された場合は、一度も Tick せずに終了する。
                if (!current.IsCompletionRequested)
                {
                    tickSynchronizationContext = SynchronizationContext.Current;
                    await stateTickObservable.ForEachAsync(_ => current.Tick(context), ct);
                }
            }
            finally
            {
                // OnTick 内の CompleteTick / Cancel / Dispose では、OnTick の実行中にここへ到達する。
                // Exit や破棄が OnTick を追い越さないように、OnTick が戻るのを待つ。
                await current.WaitForTickAsync();
            }
        }
        catch (Exception e)
        {
            error = ExceptionDispatchInfo.Capture(e);
        }

        if (discardRequested && error == null)
        {
            discardRequested = false;
            current.Discard(context);
            RestoreValues(restoreIndex, restoreStateCount);
            return;
        }

        // Enter が成功した State は、キャンセルや例外で終わる場合も必ず Exit する。
        try
        {
            current.Exit(context);
        }
        catch when (error != null)
        {
            // 本体の例外を呼び出し元へ届けるため、Exit 側の例外は握り潰す
        }

        error?.Throw();
    }

    public void CaptureSnapshot(int frame)
    {
        ThrowIfDisposed();
        ThrowIfExecutingCallback();

        var index = GetSnapshotIndex(frame);
        ref var slot = ref snapshotSlots[index];

        // CaptureState が失敗した場合に、途中まで上書きした値を復元できないようにする。
        slot.IsValid = false;

        processingSnapshot = true;
        try
        {
            for (var i = 0; i < createdStates.Count; i++) { createdStates[i].CaptureSnapshot(index); }
        }
        finally
        {
            processingSnapshot = false;
        }

        // 復元してから RunAsync を呼ぶまでの間は、復元先を「実行中のステート」として保存する。
        slot.Current = restoreRequested ? nextState : currentState;
        slot.CurrentType = restoreRequested ? nextStateType : currentStateType;
        slot.Next = restoreRequested ? restoredNextState : nextState;
        slot.NextType = restoreRequested ? restoredNextStateType : nextStateType;
        slot.StateCount = createdStates.Count;
        slot.Frame = frame;
        slot.IsValid = true;
    }

    public void RestoreSnapshot(int frame)
    {
        ThrowIfDisposed();
        ThrowIfExecutingCallback();

        var index = GetSnapshotIndex(frame);
        var slot = snapshotSlots[index];
        if (!slot.IsValid || slot.Frame != frame)
        {
            throw new InvalidOperationException($"The snapshot of frame {frame} does not exist. It was never captured, or it was overwritten by a newer one.");
        }

        var running = currentState;
        if (running != null && SynchronizationContext.Current != tickSynchronizationContext)
        {
            throw new InvalidOperationException("RestoreSnapshot must be called on the same SynchronizationContext as the running state.");
        }

        // 実行中の場合は、今の値のまま Discard できるように、Discard の後で値を書き戻す。
        if (running == null) { RestoreValues(index, slot.StateCount); }

        ClearRestore();
        if (slot.Current != null)
        {
            nextState = slot.Current;
            nextStateType = slot.CurrentType;
            restoreRequested = true;
            restoredNextState = slot.Next;
            restoredNextStateType = slot.NextType;
        }
        else
        {
            nextState = slot.Next;
            nextStateType = slot.NextType;
        }

        if (running == null) { return; }

        // 購読を終わらせると、RunAsync の続きがこの呼び出しの中で実行され、復元先の Tick を待つところまで進む。
        stopRequested = slot.Current == null;
        discardRequested = true;
        restoreIndex = index;
        restoreStateCount = slot.StateCount;
        running.StopTicking();
    }

    void RestoreValues(int index, int stateCount)
    {
        processingSnapshot = true;
        try
        {
            for (var i = 0; i < createdStates.Count; i++)
            {
                if (i < stateCount) { createdStates[i].RestoreSnapshot(index); } else { createdStates[i].RestoreInitialSnapshot(); }
            }
        }
        finally
        {
            processingSnapshot = false;
        }
    }

    int GetSnapshotIndex(int frame)
    {
        if (snapshotSlots.Length == 0)
        {
            throw new InvalidOperationException("Snapshots are disabled. Specify snapshotCapacity in StateMachine.Create to use them.");
        }

        if (frame < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), frame, "The frame must not be negative.");
        }

        return frame % snapshotSlots.Length;
    }

    public void Cancel()
    {
        ThrowIfDisposed();

        // 実行状態の解除と Dispose は RunAsync の finally が行う
        try
        {
            exitCancellationTokenSource?.Cancel();
        }
        catch
        {
            // State が登録したコールバックの例外は、キャンセル要求元へ伝達させない
        }
    }


    /// <summary>
    /// キャンセルを要求し、全ステートを破棄する。
    /// </summary>
    /// <remarks>
    /// 実行中の場合、ステートの破棄は <see cref="RunAsync"/> が巻き戻ってから行われるため、
    /// このメソッドが戻った時点では終わっていないことがある。破棄の完了まで待つには <see cref="DisposeAsync"/> を使う。
    /// </remarks>
    public void Dispose()
    {
        if (disposed) { return; }

        disposed = true;

        var exitCts = exitCancellationTokenSource;
        if (exitCts == null)
        {
            DisposeStates();
            return;
        }

        try
        {
            exitCts.Cancel();
        }
        catch
        {
            // States が登録したコールバックの例外は、破棄の呼び出し元へ伝達させない
        }
    }


    /// <summary>
    /// キャンセルを要求し、実行中のステートの巻き戻りと、全ステートの破棄が終わるまで待つ。
    /// </summary>
    /// <remarks>
    /// 先に <see cref="Dispose"/> が呼ばれている場合も、巻き戻りの途中であればその完了を待つ。
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        var completion = runCompletion;
        if (disposed)
        {
            // 先に Dispose / DisposeAsync されていても、巻き戻りの途中ならその完了を待つ。
            if (completion != null)
            {
                await completion.Task.ConfigureAwait(false);
            }

            return;
        }

        disposed = true;
        
        var exitCts = exitCancellationTokenSource;
        if (exitCts == null || completion == null)
        {
            DisposeStates();
            return;
        }

        try
        {
            // CancelAsync はコールバックをスレッドプールで実行し、Exit や OnDispose が別スレッドに移るため使わない。
            exitCts.Cancel();
        }
        catch
        {
            // State が登録したコールバックの例外は、破棄の呼び出し元へ伝達させない。
            // ここで抜けると下の待機に到達できず、DisposeAsync の「完了を待つ」保証が失われる。
        }

        // State 側の例外は RunAsync の呼び出し元が受け取る。ここでは巻き戻りの完了だけを待つ。
        await completion.Task.ConfigureAwait(false);
    }

    void DisposeStates()
    {
        exitCancellationTokenSource?.Dispose();
        exitCancellationTokenSource = null;

        foreach (var state in states.Values)
        {
            try
            {
                state.Dispose();
            }
            catch
            {
                // 破棄する最中に出た例外は無視する
            }
        }

        states.Clear();
        createdStates.Clear();
        Array.Clear(snapshotSlots, 0, snapshotSlots.Length);
        nextState = null;
        nextStateType = null;
        currentStateType = null;
        ClearRestore();
    }

    void ClearRestore()
    {
        restoreRequested = false;
        restoredNextState = null;
        restoredNextStateType = null;
    }

    void ThrowIfExecutingCallback()
    {
        if (processingSnapshot || currentState?.IsExecutingCallback == true)
        {
            throw new InvalidOperationException("The method cannot be called from callbacks of a state. Call it between frames.");
        }
    }

    void ThrowIfDisposed()
    {
        if (disposed) { throw new ObjectDisposedException(nameof(StateMachine<>)); }
    }
}
