namespace ObservableStateMachine;


/// <summary>
/// ステートの生成方法一件分の登録内容。ファクトリへ渡す引数の型を隠し、ステートマシンから同じ形で呼べるようにする。
/// </summary>
/// <remarks>
/// 引数の型を知っているのは <paramref name="invoker"/> だけである。何もキャプチャしない static ラムダを渡すこと。
/// 引数が参照型であれば、登録ごとの追加のアロケーションは発生しない。値型の場合はボックス化が一度だけ起きる。
/// </remarks>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
/// <param name="arg">ファクトリへ渡す引数。引数を取らないファクトリでは <see langword="null"/>。</param>
/// <param name="factory">利用者が登録したデリゲート。</param>
/// <param name="invoker"><paramref name="arg"/> と <paramref name="factory"/> を元の型に戻して呼び出すデリゲート。</param>
internal readonly struct StateRegistration<TContext>(object? arg,
                                                     Delegate factory,
                                                     Func<object?, Delegate, State<TContext>> invoker)
{
    public State<TContext> Create() => invoker(arg, factory);
}
