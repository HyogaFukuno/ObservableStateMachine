namespace ObservableStateMachine;

/// <summary>
/// ある時点で、ステートマシンがどのステートにいたかを表す値。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IStateMachine{TContext}.CaptureSnapshot"/> で取得し、
/// <see cref="IStateMachine{TContext}.RestoreSnapshot"/> で復元する。
/// </para>
/// <para>
/// 保持するのはステートの型だけで、コンテキストやステートのメンバ変数の値は含まない。
/// 復元したい値はコンテキストに置き、この値と一緒に利用者側で保存すること。
/// </para>
/// </remarks>
public readonly struct StateMachineSnapshot : IEquatable<StateMachineSnapshot>
{
    /// <summary>
    /// 保存しておいた型からスナップショットを組み立てる。
    /// </summary>
    /// <param name="currentStateType">実行中のステートの型。実行していない状態を表す場合は <c>null</c>。</param>
    /// <param name="nextStateType">指定済みの遷移先の型。遷移先がない場合は <c>null</c>。</param>
    public StateMachineSnapshot(Type? currentStateType, Type? nextStateType)
    {
        CurrentStateType = currentStateType;
        NextStateType = nextStateType;
    }

    /// <summary>
    /// 実行中だったステートの型。実行していなかった場合は <c>null</c>。
    /// </summary>
    public Type? CurrentStateType { get; }

    /// <summary>
    /// 指定済みだった遷移先の型。遷移先がなかった場合は <c>null</c>。
    /// </summary>
    public Type? NextStateType { get; }

    /// <inheritdoc/>
    public bool Equals(StateMachineSnapshot other)
        => CurrentStateType == other.CurrentStateType && NextStateType == other.NextStateType;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is StateMachineSnapshot other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(CurrentStateType, NextStateType);

    /// <summary>二つのスナップショットが同じ状態を表すかどうかを返す。</summary>
    /// <param name="left">比較する値。</param>
    /// <param name="right">比較する値。</param>
    public static bool operator ==(StateMachineSnapshot left, StateMachineSnapshot right) => left.Equals(right);

    /// <summary>二つのスナップショットが異なる状態を表すかどうかを返す。</summary>
    /// <param name="left">比較する値。</param>
    /// <param name="right">比較する値。</param>
    public static bool operator !=(StateMachineSnapshot left, StateMachineSnapshot right) => !left.Equals(right);
}
