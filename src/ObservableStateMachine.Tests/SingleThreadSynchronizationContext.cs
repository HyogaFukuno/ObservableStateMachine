using System.Collections.Concurrent;

namespace ObservableStateMachine.Tests;

/// <summary>Unity のメインスレッドのように、処理を専用の 1 スレッドで順に実行する SynchronizationContext。</summary>
public sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
{
    readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];

    public SingleThreadSynchronizationContext()
    {
        var thread = new Thread(() =>
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }) { IsBackground = true };
        thread.Start();
    }

    public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(_ =>
        {
            try { completion.SetResult(function()); }
            catch (Exception e) { completion.SetException(e); }
        }, null);
        return completion.Task;
    }

    public void Dispose() => queue.CompleteAdding();
}
