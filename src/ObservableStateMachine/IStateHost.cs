namespace ObservableStateMachine;


/// <summary>
/// ステートから見た、自身をホストしているステートマシン。遷移操作のみを公開する。
/// </summary>
/// <remarks>
/// 遷移メソッドは次のステートを指定するだけで、現在のステートを終了させない。
/// 現在のステートが <see cref="State{TContext}.CompleteTick"/> の呼び出しや
/// <see cref="State{TContext}.Lifetime"/> の完了によって終了した時点で、指定した遷移先が実行される。
/// </remarks>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
public interface IStateHost<TContext>
{
    /// <summary>
    /// 次に実行するステートが確定しているかどうかを返す。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="ForceTransition{TState}"/> または <see cref="TryTransition{TState}"/> が成功すると <c>true</c> になり、
    /// 現在のステートが終了して遷移先の実行が始まる時点で <c>false</c> に戻る。
    /// </para>
    /// <para>
    /// 遷移を要求したのが自分自身か外部かを問わないため、外部からの遷移要求に応じるステートは、
    /// <see cref="State{TContext}.OnTick"/> でこのプロパティを確認して <see cref="State{TContext}.CompleteTick"/> を呼べばよい。
    /// </para>
    /// <para>
    /// <see cref="IStateMachine{TContext}.SetInitialState{TState}"/> で指定した初期ステートも遷移先として扱われるため、
    /// 指定してから実行を開始するまでは <c>true</c> になる。破棄済みの場合も例外は送出しない。
    /// </para>
    /// </remarks>
    bool IsTransitionRequested { get; }


    /// <summary>
    /// 遷移先の <see cref="State{TContext}.CanBeTransition"/> を問わず、次のステートを指定する。
    /// </summary>
    /// <remarks>
    /// すでに遷移先が指定されている場合は上書きする。現在のステートは終了させない。
    /// </remarks>
    /// <typeparam name="TState">遷移先のステートの型。</typeparam>
    /// <exception cref="InvalidOperationException">ステートマシンが実行中でない場合、または遷移先が未登録の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    void ForceTransition<TState>() where TState : State<TContext>;

    /// <inheritdoc cref="ForceTransition{TState}"/>
    /// <param name="stateType">遷移先のステートの型。</param>
    void ForceTransition(Type stateType);

    /// <summary>
    /// 遷移先の <see cref="State{TContext}.CanBeTransition"/> が <c>true</c> の場合のみ、次のステートを指定する。
    /// </summary>
    /// <remarks>
    /// 成功した場合、すでに指定されている遷移先は上書きされる。拒否された場合は、指定済みの遷移先がそのまま残る。
    /// どちらの場合も現在のステートは終了させない。
    /// </remarks>
    /// <typeparam name="TState">遷移先のステートの型。</typeparam>
    /// <returns>遷移先を設定した場合は <c>true</c>、拒否された場合は <c>false</c>。</returns>
    /// <exception cref="InvalidOperationException">ステートマシンが実行中でない場合、または遷移先が未登録の場合。</exception>
    /// <exception cref="ObjectDisposedException">ステートマシンが破棄済みの場合。</exception>
    bool TryTransition<TState>() where TState : State<TContext>;

    /// <inheritdoc cref="TryTransition{TState}"/>
    /// <param name="stateType">遷移先のステートの型。</param>
    bool TryTransition(Type stateType);
}
