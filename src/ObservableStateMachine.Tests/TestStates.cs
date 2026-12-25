using R3;

namespace ObservableStateMachine.Tests;

/// <summary>全 State が共有する、呼び出し順の記録。</summary>
public sealed class TestContextLog
{
    readonly List<string> entries = [];

    public void Add(string entry)
    {
        lock (entries) { entries.Add(entry); }
    }

    public string[] Snapshot()
    {
        lock (entries) { return [.. entries]; }
    }
}

/// <summary>各コールバックの呼び出しを記録し、テストごとに処理を差し込める State。</summary>
public abstract class RecordingState : State<TestContextLog>
{
    TestContextLog? log;

    string Name => GetType().Name;

    public Action? Entering { get; set; }
    public Action? Ticking { get; set; }
    public Action? Exiting { get; set; }
    public Action? Restoring { get; set; }
    public Action? Discarding { get; set; }
    public Action? Disposing { get; set; }
    public Func<Observable<Unit>, Observable<Unit>>? LifetimeOverride { get; set; }
    public FrameProvider? FrameProviderOverride { get; set; }
    public bool AllowTransition { get; set; } = true;
    public int EnterThreadId { get; private set; }
    public bool IsDisposed { get; private set; }

    public IStateHost<TestContextLog> Host => stateMachine!;

    public void Complete() => CompleteTick();

    protected override FrameProvider? OverrideFrameProvider => FrameProviderOverride;
    protected override bool CanBeTransition(TestContextLog context) => AllowTransition;
    protected override Observable<Unit> Lifetime(Observable<Unit> ticks) => LifetimeOverride?.Invoke(ticks) ?? ticks;

    protected override void OnInitialize(TestContextLog context)
    {
        log = context;
        context.Add($"{Name}.Initialize");
    }

    protected override void OnEnter(TestContextLog context)
    {
        EnterThreadId = Environment.CurrentManagedThreadId;
        context.Add($"{Name}.Enter");
        Entering?.Invoke();
    }

    protected override void OnTick(TestContextLog context)
    {
        context.Add($"{Name}.Tick");
        Ticking?.Invoke();
    }

    protected override void OnExit(TestContextLog context)
    {
        context.Add($"{Name}.Exit");
        Exiting?.Invoke();
    }

    protected override void OnRestore(TestContextLog context)
    {
        context.Add($"{Name}.Restore");
        Restoring?.Invoke();
    }

    protected override void OnDiscard(TestContextLog context)
    {
        context.Add($"{Name}.Discard");
        Discarding?.Invoke();
    }

    protected override void OnDispose()
    {
        Disposing?.Invoke();
        log?.Add($"{Name}.Dispose");
        IsDisposed = true;
    }
}

public sealed class StateA : RecordingState;

public sealed class StateB : RecordingState;

public sealed class UnregisteredState : RecordingState;
