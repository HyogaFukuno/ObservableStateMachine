using R3;

namespace ObservableStateMachine;


/// <summary>
/// ステートマシン上で一つの状態として動作する基底クラス。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="OnEnter"/>、<see cref="OnTick"/> の繰り返し、<see cref="OnExit"/> の順に呼ばれる。
/// <see cref="OnTick"/> を呼ぶタイミングと期間は <see cref="Lifetime"/> で、
/// 基準となるフレームは <see cref="OverrideFrameProvider"/> で変更できる。
/// </para>
/// <para>
/// ステートは <see cref="CompleteTick"/> を呼ぶか、<see cref="Lifetime"/> が返した Observable が完了すると終了する。
/// どちらも行わなければ、キャンセルされるまで <see cref="OnTick"/> が呼ばれ続ける。
/// </para>
/// <para>
/// スナップショットの復元では、<see cref="OnEnter"/> と <see cref="OnExit"/> の代わりに
/// <see cref="OnResume"/> と <see cref="OnDiscard"/> が呼ばれる。
/// </para>
/// <para>
/// インスタンスは遷移のたびに作り直されず、再利用される。滞在ごとの状態は <see cref="OnEnter"/> で初期化すること。
/// メンバ変数の値をスナップショットの対象にする場合は、<see cref="State{TContext, TSnapshot}"/> を継承すること。
/// </para>
/// </remarks>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
public abstract class State<TContext> : IDisposable
{
    /// <summary>
    /// 自身を保持しているステートマシン。<see cref="OnInitialize"/> が呼ばれる前は <c>null</c>。
    /// </summary>
    protected IStateHost<TContext>? stateMachine;

    readonly Subject<Unit> completedSubject = new();
#if NET9_0_OR_GREATER
    readonly Lock tickGate = new();
#else
    readonly object tickGate = new();
#endif    
    TaskCompletionSource<bool>? tickCompletion;
    bool ticking;
    bool invoking;
    bool disposed;


    /// <summary>
    /// 今回の滞在中に <see cref="CompleteTick"/> が呼ばれたかどうかを返す。<see cref="Enter"/> のたびに <c>false</c> へ戻る。
    /// </summary>
    internal bool IsCompletionRequested { get; private set; }


    /// <summary>
    /// このステートのコールバックを実行している途中かどうかを返す。
    /// </summary>
    internal bool IsExecutingCallback => ticking || invoking;

    /// <summary>
    /// このステートの Tick に使う <see cref="FrameProvider"/>。<c>null</c> の場合はステートマシンに指定したものを使う。
    /// </summary>
    /// <remarks>
    /// このステートへ遷移するたびに、<see cref="OnEnter"/> の前に読み取られる。滞在中に値を変えても反映されない。
    /// </remarks>
    protected internal virtual FrameProvider? OverrideFrameProvider => null;


    /// <summary>
    /// このステートへ遷移してよいかを返す。
    /// </summary>
    /// <remarks>
    /// <see cref="IStateHost{TContext}.TryTransition{TState}"/> から遷移先の判定に使われる。
    /// <see cref="IStateHost{TContext}.ForceTransition{TState}"/> や初期ステートの指定では呼ばれない。
    /// </remarks>
    /// <param name="context">共有コンテキスト。</param>
    /// <returns>遷移を許可する場合は <c>true</c>。既定では常に <c>true</c>。</returns>
    protected internal virtual bool CanBeTransition(TContext context) => true;

    /// <summary>
    /// <see cref="OnTick"/> を呼ぶタイミングと、このステートの寿命を決める。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 返した Observable が値を流すたびに <see cref="OnTick"/> が一度呼ばれ、完了するとステートが終了する。
    /// 例えば <c>ticks.Take(TimeSpan.FromSeconds(1))</c> を返すと、1 秒後に終了するステートになる。
    /// </para>
    /// <para>
    /// このステートへ遷移するたびに <see cref="OnEnter"/> の前に呼ばれ、返した Observable は <see cref="OnEnter"/> の後に一度だけ購読される。
    /// そのため、時間を扱うオペレーターの計測は <see cref="OnEnter"/> より後に始まる。
    /// </para>
    /// <para>
    /// <c>ThrottleFirst</c> は最初の値を即座に流すため、<see cref="OnEnter"/> の直後に最初の <see cref="OnTick"/> が呼ばれる。
    /// 最初の <see cref="OnTick"/> の前にも間隔を空けたい場合は <c>ThrottleLast</c> を使うこと。
    /// </para>
    /// <para>
    /// オペレーターが内部で数えている時間や回数は、スナップショットに保存されない。
    /// 復元の対象にするステートでは、経過時間などを保存対象の変数で数え、<see cref="CompleteTick"/> で終了させること。
    /// </para>
    /// </remarks>
    /// <param name="ticks">フレームごとに値を流す Observable。</param>
    /// <returns><see cref="OnTick"/> の呼び出し元となる Observable。既定では <paramref name="ticks"/> をそのまま返す。</returns>
    protected virtual Observable<Unit> Lifetime(Observable<Unit> ticks) => ticks;

    /// <summary>
    /// ステートのインスタンスが生成された直後に一度だけ呼ばれる。
    /// </summary>
    /// <param name="context">共有コンテキスト。</param>
    protected virtual void OnInitialize(TContext context) { }

    /// <summary>
    /// このステートの実行が始まるときに呼ばれる。
    /// </summary>
    /// <remarks>
    /// ここで <see cref="CompleteTick"/> を呼ぶと、<see cref="OnTick"/> を一度も呼ばずに終了する。
    /// このメソッドが例外を送出した場合、<see cref="OnExit"/> は呼ばれない。
    /// </remarks>
    /// <param name="context">共有コンテキスト。</param>
    protected virtual void OnEnter(TContext context) { }

    /// <summary>
    /// <see cref="Lifetime"/> が返した Observable が値を流すたびに呼ばれる。既定では毎フレーム呼ばれる。
    /// </summary>
    /// <remarks>
    /// このメソッドが例外を送出すると、<see cref="OnExit"/> を呼んだ後にステートマシンが終了し、
    /// 例外は <see cref="IStateMachine{TContext}.RunAsync"/> の呼び出し元へ伝播する。
    /// </remarks>
    /// <param name="context">共有コンテキスト。</param>
    protected virtual void OnTick(TContext context) { }

    /// <summary>
    /// このステートの実行が終わるときに呼ばれる。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="OnEnter"/> が正常に終わっていれば、キャンセル、破棄、例外で終了する場合も必ず一度呼ばれる。
    /// ただし、スナップショットの復元で打ち切られた場合は、代わりに <see cref="OnDiscard"/> が呼ばれる。
    /// <see cref="OnEnter"/> で確保したリソースはここで解放すること。
    /// </para>
    /// <para>
    /// キャンセルや例外による終了時にこのメソッドも例外を送出した場合は、元の例外を優先し、こちらの例外は握り潰される。
    /// </para>
    /// </remarks>
    /// <param name="context">共有コンテキスト。</param>
    protected virtual void OnExit(TContext context) { }

    /// <summary>
    /// スナップショットの復元によって、このステートの実行が再開するときに呼ばれる。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="OnEnter"/> の代わりに呼ばれる。<see cref="OnEnter"/> で確保しているリソースがあれば、ここで確保し直すこと。
    /// コンテキストと <see cref="State{TContext, TSnapshot}"/> で保存した値はすでに復元されている前提のため、初期化してはならない。
    /// </para>
    /// <para>
    /// 以降の終了処理は通常と同じで、遷移やキャンセルで終了するときは <see cref="OnExit"/> が呼ばれる。
    /// </para>
    /// </remarks>
    /// <param name="context">共有コンテキスト。</param>
    protected virtual void OnResume(TContext context) { }

    /// <summary>
    /// スナップショットの復元によって、このステートの実行が打ち切られるときに呼ばれる。
    /// </summary>
    /// <remarks>
    /// <see cref="OnExit"/> の代わりに呼ばれる。<see cref="OnExit"/> で解放しているリソースがあれば、ここでも解放すること。
    /// メンバ変数は、<see cref="State{TContext, TSnapshot}.RestoreState"/> で書き戻される前の値のままである。
    /// 一方、コンテキストの値はすでに復元されている可能性があるため、変更してはならない。
    /// </remarks>
    /// <param name="context">共有コンテキスト。</param>
    protected virtual void OnDiscard(TContext context) { }

    /// <summary>
    /// ステートが破棄されるときに一度だけ呼ばれる。
    /// </summary>
    /// <remarks>
    /// ステートマシンが実行中に破棄された場合でも、<see cref="OnExit"/> の後に呼ばれる。
    /// 一つのステートの失敗で他のステートの破棄が止まらないよう、
    /// このメソッドが送出した例外はステートマシン側で握り潰される点に注意すること。
    /// </remarks>
    protected virtual void OnDispose() { }


    /// <summary>
    /// このステートを終了させる。遷移先が指定されていれば遷移し、なければステートマシンが終了する。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="OnEnter"/> や <see cref="OnTick"/> の中で呼んだ場合、<see cref="OnExit"/> はそのメソッドが戻ってから呼ばれる。
    /// そのため、続けて <see cref="IStateHost{TContext}.TryTransition{TState}"/> を呼んでも遷移できる。
    /// </para>
    /// <para>
    /// それ以外の場所、例えば入力の購読などから呼んだ場合は、このメソッドが戻る前に
    /// <see cref="OnExit"/> や次のステートの <see cref="OnEnter"/> まで実行されることがある。遷移する場合は、先に遷移先を指定すること。
    /// </para>
    /// <para>
    /// このステートの実行中でないときに呼んでも何も起こらない。
    /// </para>
    /// </remarks>
    /// <exception cref="ObjectDisposedException">このステートが破棄済みの場合。</exception>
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
    
    internal Observable<Unit> Build(Observable<Unit> ticks)
    {
        invoking = true;
        try { return Lifetime(ticks).TakeUntil(completedSubject); }
        finally { invoking = false; }
    }

    internal void Enter(TContext context)
    {
        IsCompletionRequested = false;
        invoking = true;
        try { OnEnter(context); }
        finally { invoking = false; }
    }

    internal void Resume(TContext context)
    {
        IsCompletionRequested = false;
        invoking = true;
        try { OnResume(context); }
        finally { invoking = false; }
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

    internal void Exit(TContext context)
    {
        invoking = true;
        try { OnExit(context); }
        finally { invoking = false; }
    }

    internal void Discard(TContext context)
    {
        invoking = true;
        try { OnDiscard(context); }
        finally { invoking = false; }
    }

    /// <summary>復元のために Tick の購読を終わらせる。フレームの合間にだけ呼ぶこと。</summary>
    internal void StopTicking() => completedSubject.OnNext(Unit.Default);

    /// <summary>値の保存場所を確保し、初期値を記録する。生成直後に一度だけ呼ばれる。</summary>
    internal virtual void PrepareSnapshots(int capacity) { }

    internal virtual void CaptureSnapshot(int slot) { }

    internal virtual void RestoreSnapshot(int slot) { }

    /// <summary>生成直後の値へ戻す。</summary>
    internal virtual void RestoreInitialSnapshot() { }

    
    /// <summary>
    /// このステートを破棄し、<see cref="OnDispose"/> を呼ぶ。二度目以降の呼び出しは何もしない。
    /// </summary>
    /// <remarks>
    /// 通常はステートマシンの破棄時に呼ばれるため、直接呼ぶ必要はない。
    /// </remarks>
    public void Dispose()
    {
        if (disposed) { return; }

        disposed = true;
        OnDispose();
        completedSubject.Dispose();
        GC.SuppressFinalize(this);
    }
}
