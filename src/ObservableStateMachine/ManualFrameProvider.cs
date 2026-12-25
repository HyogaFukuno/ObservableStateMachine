using R3;

namespace ObservableStateMachine;

/// <summary>
/// <see cref="Advance"/> を呼んだときだけフレームを進める <see cref="FrameProvider"/>。
/// </summary>
/// <remarks>
/// <para>
/// ロールバック後の再計算のように、実際の 1 フレームの間に何フレームも進めたい場合や、
/// 固定間隔でシミュレーションを進めたい場合に使う。
/// </para>
/// <para>
/// 処理は <see cref="Advance"/> の中で、登録された順に同期的に実行される。スレッドセーフではない。
/// </para>
/// </remarks>
public sealed class ManualFrameProvider : FrameProvider
{
    readonly List<IFrameRunnerWorkItem> workItems = [];
    long frameCount;
    bool advancing;

    /// <summary>
    /// これまでに進めたフレーム数を返す。
    /// </summary>
    /// <remarks>
    /// ステートマシンを復元しても、この値は巻き戻らない。シミュレーション上のフレーム番号はコンテキストで管理すること。
    /// </remarks>
    /// <returns>フレーム数。</returns>
    public override long GetFrameCount() => frameCount;

    /// <summary>
    /// 毎フレーム実行する処理を登録する。登録した処理は、次の <see cref="Advance"/> から実行される。
    /// </summary>
    /// <param name="callback">登録する処理。</param>
    public override void Register(IFrameRunnerWorkItem callback) => workItems.Add(callback);

    /// <summary>
    /// フレームを一つ進める。
    /// </summary>
    /// <exception cref="InvalidOperationException">フレームを進めている途中で、再度呼び出した場合。</exception>
    public void Advance()
    {
        if (advancing)
        {
            throw new InvalidOperationException("Advance cannot be called while the frame is advancing.");
        }

        advancing = true;
        try
        {
            frameCount++;

            // 実行中に登録された処理は末尾に追加される。次のフレームから実行するため、開始時点の件数だけを処理する。
            var count = workItems.Count;
            var alive = 0;
            for (var i = 0; i < count; i++)
            {
                var item = workItems[i];
                if (MoveNext(item))
                {
                    workItems[alive++] = item;
                }
            }

            workItems.RemoveRange(alive, count - alive);
        }
        finally
        {
            advancing = false;
        }
    }

    bool MoveNext(IFrameRunnerWorkItem item)
    {
        try
        {
            return item.MoveNext(frameCount);
        }
        catch (Exception e)
        {
            // 一つの処理の失敗で他の処理を止めないよう、R3 の FrameProvider と同じく未処理例外として通知し、登録を解除する。
            ObservableSystem.GetUnhandledExceptionHandler().Invoke(e);
            return false;
        }
    }
}
