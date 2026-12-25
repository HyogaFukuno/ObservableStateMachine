using R3;

namespace ObservableStateMachine;


/// <summary>
/// フレームごとの通知を <see cref="Observable{T}"/> として扱い、ステートを順に実行するステートマシン。
/// </summary>
/// <remarks>
/// <para>
/// このインターフェースはスレッドセーフではない。一つのインスタンスに対する操作は同一スレッドから行うこと。
/// </para>
/// <para>
/// 実行中に <see cref="IDisposable.Dispose"/> または <see cref="IAsyncDisposable.DisposeAsync"/> を呼ぶと、
/// 実行中のステートの <see cref="State{TContext}.OnExit"/> を経てから、生成済みの全ステートが破棄される。
/// <see cref="IDisposable.Dispose"/> は破棄の完了を待たずに戻ることがあるため、
/// 完了まで待つ必要がある場合は <see cref="IAsyncDisposable.DisposeAsync"/> を使うこと。
/// </para>
/// <para>
/// <see cref="State{TContext}.OnTick"/> の中で <see cref="IAsyncDisposable.DisposeAsync"/> の完了を同期的に待ってはならない。
/// 破棄は <see cref="State{TContext}.OnTick"/> が戻るのを待つため、デッドロックする。
/// </para>
/// </remarks>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
public interface IStateMachine<TContext> : IStateHost<TContext>, IDisposable, IAsyncDisposable
{
    /// <summary>
    /// 現在実行中のステートの型を返す。実行中でない場合は <c>null</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 返すのは <see cref="StateFactory{TContext}"/> に登録した型であり、ファクトリが派生型のインスタンスを返した場合でも
    /// インスタンスの実際の型ではなく登録時の型になる。そのため、返された型はそのまま
    /// <see cref="At(Type)"/> や <see cref="IStateHost{TContext}.TryTransition(Type)"/> に渡せる。
    /// </para>
    /// <para>
    /// 遷移先のステートの <see cref="State{TContext}.OnEnter"/> が呼ばれる直前に切り替わる。遷移を要求しただけでは変わらないため、
    /// 要求済みの遷移先の有無は <see cref="IStateHost{TContext}.IsTransitionRequested"/> で確認すること。
    /// </para>
    /// <para>
    /// <see cref="SetInitialState{TState}"/> を呼んだだけでは <c>null</c> のままで、<see cref="RunAsync"/> の終了時にも <c>null</c> へ戻る。
    /// 破棄済みでも例外は送出しない。
    /// </para>
    /// </remarks>
    Type? CurrentStateType { get; }


    /// <summary>
    /// 登録済みの全ステートを事前に生成する。呼び出しは任意で、未生成のステートは必要になった時点で生成される。
    /// </summary>
    /// <remarks>
    /// ステートの生成と <see cref="State{TContext}.OnInitialize"/> の実行タイミングを、
    /// 初回の遷移時から任意の時点へ前倒しするためのメソッド。
    /// ロード画面などで事前に呼んでおくことで、ゲームプレイ中のステート生成を避けられる。
    /// 生成済みのステートは作り直さない。
    /// </remarks>
    /// <exception cref="InvalidOperationException">ステートマシンが実行中の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    void Initialize();

    
    /// <summary>
    /// <see cref="RunAsync"/> で最初に実行するステートを指定する。
    /// </summary>
    /// <remarks>
    /// 指定は一回の実行で消費される。<see cref="RunAsync"/> の終了後に再度実行する場合は、改めて指定すること。
    /// </remarks>
    /// <typeparam name="TState">最初に実行するステートの型。</typeparam>
    /// <exception cref="InvalidOperationException">ステートマシンが実行中の場合、または指定した型が未登録の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    void SetInitialState<TState>() where TState : State<TContext>;

    
    /// <summary>
    /// 指定した型のステートのインスタンスを取得する。未生成であればこの時点で生成する。
    /// </summary>
    /// <typeparam name="TState">取得するステートの型。</typeparam>
    /// <returns>ステートのインスタンス。同じ型に対しては常に同じインスタンスを返す。</returns>
    /// <exception cref="InvalidOperationException">指定した型が未登録の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    TState At<TState>() where TState : State<TContext>;


    /// <inheritdoc cref="At{TState}"/>
    /// <param name="stateType">取得するステートの型。</param>
    State<TContext> At(Type stateType);


    /// <summary>
    /// ステートマシンを開始し、遷移先がなくなるまで実行し続ける。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 各ステートは <see cref="State{TContext}.OnEnter"/>、<see cref="State{TContext}.OnTick"/> の繰り返し、
    /// <see cref="State{TContext}.OnExit"/> の順に実行される。
    /// <see cref="State{TContext}.OnEnter"/> が正常に終わったステートでは、キャンセルや例外で終了する場合も
    /// <see cref="State{TContext}.OnExit"/> が呼ばれる。
    /// </para>
    /// <para>
    /// 「遷移先のステートがなくなったとき」「<paramref name="ct"/>、<see cref="Cancel"/>、破棄によってキャンセルされたとき」
    /// 「ステート内で例外が送出されたとき」のいずれかで終了する。初期ステートが指定されていない場合は、何も実行せずに終了する。
    /// </para>
    /// <para>
    /// キャンセルがステートの切り替わる合間に検出された場合は、<see cref="OperationCanceledException"/> を送出せずに終了する。
    /// </para>
    /// <para>
    /// 終了時にはいずれの経路でも実行状態が解除されるため、<see cref="SetInitialState{TState}"/> で
    /// 初期ステートを指定し直せば、同じインスタンスで再度実行できる。
    /// </para>
    /// </remarks>
    /// <param name="ct">ステートマシン全体を停止させるためのキャンセルトークン。</param>
    /// <returns>ステートマシンの終了を表すタスク。ステートが送出した例外もこのタスクから伝播する。</returns>
    /// <exception cref="InvalidOperationException">すでに実行中の場合。</exception>
    /// <exception cref="OperationCanceledException">ステートの Tick を待っている間、または Tick 中にキャンセルされた場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    ValueTask RunAsync(CancellationToken ct = default);


    /// <summary>
    /// 実行中のステートマシンにキャンセルを要求する。実行中でない場合は何もしない。
    /// </summary>
    /// <remarks>
    /// <see cref="State{TContext}.OnTick"/> の中から呼んだ場合、<see cref="State{TContext}.OnExit"/> は
    /// <see cref="State{TContext}.OnTick"/> が戻ってから呼ばれる。
    /// このメソッドは終了の完了を保証しないため、続けて次の実行を組み立てる場合は <see cref="RunAsync"/> の完了を待つこと。
    /// </remarks>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    void Cancel();

    /// <summary>
    /// 現在の状態を、指定したフレームのスナップショットとして保存する。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 保存されるのは、実行中のステート、指定済みの遷移先、および <see cref="State{TContext, TSnapshot}"/> を継承したステートの値である。
    /// コンテキストの値は利用者側で保存すること。
    /// </para>
    /// <para>
    /// 保持する数は <see cref="StateMachine.Create{TContext}"/> の <c>snapshotCapacity</c> で決まる。
    /// 同じフレームを再度保存すると上書きされ、<c>snapshotCapacity</c> の倍数だけ離れたフレームを保存した場合も、古い方は上書きされる。
    /// </para>
    /// <para>
    /// 保存場所はステートの生成時に確保済みのため、このメソッド自体はヒープを確保しない。
    /// </para>
    /// <para>
    /// フレームの合間に呼ぶこと。実行中のステートの <see cref="State{TContext}.OnTick"/> などの中からは呼べない。
    /// </para>
    /// </remarks>
    /// <param name="frame">保存するフレームの番号。0 以上で、利用者側で管理しているものを渡す。</param>
    /// <exception cref="InvalidOperationException">ステートのコールバックの中から呼んだ場合、または <c>snapshotCapacity</c> が 0 の場合。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frame"/> が負の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    void CaptureSnapshot(int frame);

    /// <summary>
    /// 指定したフレームで保存した状態へ戻す。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 実行中のステートの <see cref="State{TContext}.OnDiscard"/>、
    /// 生成済みのすべてのステートの <see cref="State{TContext, TSnapshot}.RestoreState"/>、
    /// 復元先のステートの <see cref="State{TContext}.OnResume"/> の順に呼ばれる。
    /// 遷移ではないため、<see cref="State{TContext}.OnExit"/> と <see cref="State{TContext}.OnEnter"/> は呼ばれない。
    /// 復元先が現在と同じステートの場合も同様である。
    /// </para>
    /// <para>
    /// 実行中に呼んだ場合、復元はこのメソッドが戻るまでに完了し、復元先のステートは次のフレームから Tick される。
    /// コンテキストの値は、このメソッドを呼ぶ前に戻しておくこと。
    /// </para>
    /// <para>
    /// その途中でステートが例外を送出した場合、ステートマシンは終了し、例外は <see cref="RunAsync"/> の呼び出し元へ伝播する。
    /// </para>
    /// <para>
    /// 実行中でない場合は、値の書き戻しだけを行い、次に <see cref="RunAsync"/> を呼んだ時点で復元先のステートから再開する。
    /// 逆に、実行していない時点のスナップショットを実行中に復元した場合は、<see cref="RunAsync"/> が正常終了する。
    /// </para>
    /// <para>
    /// <see cref="State{TContext}.Lifetime"/> は復元のたびに購読し直されるため、
    /// 経過時間や回数を数えるオペレーターは最初から数え直しになる。
    /// </para>
    /// <para>
    /// 復元しても、復元先より後のフレームのスナップショットは消えない。計算し直した場合は、保存し直して上書きすること。
    /// </para>
    /// </remarks>
    /// <param name="frame">復元するフレームの番号。<see cref="CaptureSnapshot"/> に渡したものを指定する。</param>
    /// <exception cref="InvalidOperationException">
    /// 指定したフレームのスナップショットがない場合や上書き済みの場合、ステートのコールバックの中から呼んだ場合、
    /// ステートを開始したときと異なる <see cref="SynchronizationContext"/> から呼んだ場合、または <c>snapshotCapacity</c> が 0 の場合。
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frame"/> が負の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    void RestoreSnapshot(int frame);
}
