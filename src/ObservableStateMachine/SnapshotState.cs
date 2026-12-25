namespace ObservableStateMachine;

/// <summary>
/// 自身のメンバ変数の値を、スナップショットで保存、復元できるステートの基底クラス。
/// </summary>
/// <remarks>
/// <para>
/// 保存する値を <typeparamref name="TSnapshot"/> に定義し、<see cref="CaptureState"/> で取り出し、<see cref="RestoreState"/> で書き戻す。
/// どちらもステートマシンの <see cref="IStateMachine{TContext}.CaptureSnapshot"/> と
/// <see cref="IStateMachine{TContext}.RestoreSnapshot"/> から呼ばれるため、直接呼ぶ必要はない。
/// </para>
/// <para>
/// <typeparamref name="TSnapshot"/> に含めなかったメンバ変数は、保存も復元もされない。
/// 参照型を含めた場合に保存されるのは参照だけで、参照先の中身は保存されない。
/// </para>
/// <para>
/// 滞在中かどうかに関係なく、生成済みのすべてのステートが対象になる。
/// そのため、クールダウンや使用回数のように、滞在をまたいで残る値も復元できる。
/// </para>
/// </remarks>
/// <typeparam name="TContext">ステート間で共有するコンテキストの型。</typeparam>
/// <typeparam name="TSnapshot">このステートで保存する値をまとめた構造体。</typeparam>
public abstract class State<TContext, TSnapshot> : State<TContext> where TSnapshot : struct
{
    // 型の決まった配列に直接書き込むため、保存のたびのボックス化が起きない。
    TSnapshot[]? snapshots;
    TSnapshot initialSnapshot;

    /// <summary>
    /// 保存する値を取り出す。
    /// </summary>
    /// <remarks>
    /// 値を読み取るだけにし、遷移の要求や <see cref="State{TContext}.CompleteTick"/> の呼び出しは行わないこと。
    /// 復元に備えて初期値を記録するため、<see cref="State{TContext}.OnInitialize"/> の直後にも一度呼ばれる。
    /// </remarks>
    /// <returns>現在の値。</returns>
    protected abstract TSnapshot CaptureState();

    /// <summary>
    /// 保存した値を書き戻す。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 滞在していないステートでも呼ばれるため、値を書き戻すだけにすること。
    /// 購読などのリソースは、<see cref="State{TContext}.OnDiscard"/> と <see cref="State{TContext}.OnResume"/> で扱う。
    /// 実行中の復元では、<see cref="State{TContext}.OnDiscard"/> の後、<see cref="State{TContext}.OnResume"/> の前に呼ばれる。
    /// </para>
    /// <para>
    /// スナップショットの保存より後に生成されたステートには、生成直後の値が渡される。
    /// </para>
    /// </remarks>
    /// <param name="snapshot">書き戻す値。</param>
    protected abstract void RestoreState(TSnapshot snapshot);

    internal sealed override void PrepareSnapshots(int capacity)
    {
        snapshots = new TSnapshot[capacity];
        initialSnapshot = CaptureState();
    }

    internal sealed override void CaptureSnapshot(int slot) => snapshots![slot] = CaptureState();

    internal sealed override void RestoreSnapshot(int slot) => RestoreState(snapshots![slot]);

    internal sealed override void RestoreInitialSnapshot() => RestoreState(initialSnapshot);
}
