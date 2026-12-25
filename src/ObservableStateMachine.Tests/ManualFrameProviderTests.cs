using R3;

namespace ObservableStateMachine.Tests;

public class ManualFrameProviderTests
{
    sealed class WorkItem(Func<long, bool> moveNext) : IFrameRunnerWorkItem
    {
        public bool MoveNext(long frameCount) => moveNext(frameCount);
    }

    [Fact]
    public void 登録した順に実行しfalseを返した処理だけを外す()
    {
        var calls = new List<string>();
        var frames = new ManualFrameProvider();
        frames.Register(new WorkItem(x => { calls.Add($"A{x}"); return true; }));
        frames.Register(new WorkItem(x => { calls.Add($"B{x}"); return false; }));
        frames.Register(new WorkItem(x => { calls.Add($"C{x}"); return true; }));

        frames.Advance();
        frames.Advance();

        Assert.Equal(["A1", "B1", "C1", "A2", "C2"], calls);
        Assert.Equal(2, frames.GetFrameCount());
    }

    [Fact]
    public void 実行中に登録した処理は次のフレームから実行する()
    {
        var calls = new List<string>();
        var frames = new ManualFrameProvider();
        frames.Register(new WorkItem(x =>
        {
            calls.Add($"A{x}");
            frames.Register(new WorkItem(y => { calls.Add($"B{y}"); return false; }));
            return false;
        }));

        frames.Advance();
        Assert.Equal(["A1"], calls);

        frames.Advance();
        Assert.Equal(["A1", "B2"], calls);
    }

    [Fact]
    public void 実行中に再度Advanceを呼ぶと例外になる()
    {
        var frames = new ManualFrameProvider();
        Exception? exception = null;
        frames.Register(new WorkItem(_ => { exception = Record.Exception(frames.Advance); return false; }));

        frames.Advance();

        Assert.IsType<InvalidOperationException>(exception);
        frames.Advance();
        Assert.Equal(2, frames.GetFrameCount());
    }
}
