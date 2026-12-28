namespace ObservableStateMachine;


/// <summary>
/// ステートマシンが使用するステートの生成方法を登録するファクトリ。
/// </summary>
/// <remarks>
/// 登録内容は <see cref="StateMachine.Create{TContext}"/> の時点でコピーされる。
/// 生成後にこのインスタンスへ加えた変更は、既に生成されたステートマシンには影響しない。
/// </remarks>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
public sealed class StateFactory<TContext>
{
    internal readonly Dictionary<Type, StateRegistration<TContext>> factories = [];


    /// <summary>
    /// ステートの生成方法を登録する。同じ型が登録済みの場合は例外になる。
    /// </summary>
    /// <remarks>
    /// 登録のキーには <typeparamref name="TState"/> が使われる。
    /// デリゲート経由で生成するため、DIコンテナから解決したインスタンスを返すこともできる。
    /// ただし、返したインスタンスはステートマシンの破棄時に一緒に破棄される。
    /// 既存の登録を意図的に差し替える場合は <see cref="Replace{TState}(Func{TState})"/> を使うこと。
    /// 外部の値を使って生成する場合は、<see cref="Register{TArg, TState}(TArg, Func{TArg, TState})"/> を使うとキャプチャを避けられる。
    /// </remarks>
    /// <typeparam name="TState">登録するステートの型。</typeparam>
    /// <param name="factory">ステートのインスタンスを返すデリゲート。ステートマシンごとに最大一度だけ呼ばれる。</param>
    /// <exception cref="InvalidOperationException">同じ型が既に登録されている場合。</exception>
    public void Register<TState>(Func<TState> factory) where TState : State<TContext>
        => Add(typeof(TState), CreateRegistration(factory));


    /// <summary>
    /// 引数を受け取るステートの生成方法を登録する。同じ型が登録済みの場合は例外になる。
    /// </summary>
    /// <remarks>
    /// 外部の値を <paramref name="arg"/> として渡すことで、デリゲートを static ラムダにでき、キャプチャによるアロケーションを避けられる。
    /// 複数の値を渡す場合はタプルを使う。ただし <typeparamref name="TArg"/> が値型の場合は、登録時にボックス化が一度だけ起きる。
    /// <paramref name="arg"/> は登録した時点の値が使われる。キャプチャと異なり、後から元の変数へ代入しても反映されない。
    /// </remarks>
    /// <typeparam name="TArg">デリゲートへ渡す引数の型。</typeparam>
    /// <typeparam name="TState">登録するステートの型。</typeparam>
    /// <param name="arg">デリゲートへ渡す引数。このファクトリから生成した全てのステートマシンで共有される。</param>
    /// <param name="factory">引数を受け取り、ステートのインスタンスを返すデリゲート。ステートマシンごとに最大一度だけ呼ばれる。</param>
    /// <exception cref="InvalidOperationException">同じ型が既に登録されている場合。</exception>
    public void Register<TArg, TState>(TArg arg, Func<TArg, TState> factory) where TState : State<TContext>
        => Add(typeof(TState), CreateRegistration(arg, factory));


    /// <summary>
    /// ステートの生成方法を登録する。同じ型が登録済みであれば差し替える。
    /// </summary>
    /// <remarks>
    /// 未登録の型に対して呼んだ場合は、<see cref="Register{TState}(Func{TState})"/> と同じく単に登録される。
    /// </remarks>
    /// <typeparam name="TState">登録するステートの型。</typeparam>
    /// <param name="factory">ステートのインスタンスを返すデリゲート。ステートマシンごとに最大一度だけ呼ばれる。</param>
    public void Replace<TState>(Func<TState> factory) where TState : State<TContext>
        => factories[typeof(TState)] = CreateRegistration(factory);


    /// <summary>
    /// 引数を受け取るステートの生成方法を登録する。同じ型が登録済みであれば差し替える。
    /// </summary>
    /// <remarks>
    /// 引数の扱いは <see cref="Register{TArg, TState}(TArg, Func{TArg, TState})"/> と同じ。
    /// </remarks>
    /// <typeparam name="TArg">デリゲートへ渡す引数の型。</typeparam>
    /// <typeparam name="TState">登録するステートの型。</typeparam>
    /// <param name="arg">デリゲートへ渡す引数。このファクトリから生成した全てのステートマシンで共有される。</param>
    /// <param name="factory">引数を受け取り、ステートのインスタンスを返すデリゲート。ステートマシンごとに最大一度だけ呼ばれる。</param>
    public void Replace<TArg, TState>(TArg arg, Func<TArg, TState> factory) where TState : State<TContext>
        => factories[typeof(TState)] = CreateRegistration(arg, factory);


    void Add(Type stateType, StateRegistration<TContext> registration)
    {
        if (!factories.TryAdd(stateType, registration))
        {
            throw new InvalidOperationException($"{stateType.Name} is already registered. Use Replace if this is intentional.");
        }
    }

    static StateRegistration<TContext> CreateRegistration<TState>(Func<TState> factory) where TState : State<TContext>
        => new(null, factory, static (_, f) => ((Func<TState>)f).Invoke());

    static StateRegistration<TContext> CreateRegistration<TArg, TState>(TArg arg, Func<TArg, TState> factory) where TState : State<TContext>
        => new(arg, factory, static (a, f) => ((Func<TArg, TState>)f).Invoke((TArg)a!));
}
