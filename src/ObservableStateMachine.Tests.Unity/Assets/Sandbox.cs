using System;
using ObservableStateMachine;
using R3;
using ReactiveInputSystem;
using UnityEngine;
using UnityEngine.InputSystem;

public record Dummy;

public class DummyState : State<Dummy>
{
    protected override void OnEnter(Dummy context)
        => Debug.Log($"DummyState.Enter Time.frameCount: {Time.frameCount}");

    protected override void OnTick(Dummy context)
    {
        if (Keyboard.current[Key.Space].wasPressedThisFrame)
        {
            if (stateMachine?.TryTransition<Dummy2State>() == true)
            {
                CompleteTick();
                return;
            }
        }
        
        //Debug.Log($"DummyState.Tick Time.frameCount: {Time.frameCount}");
    }

    protected override void OnExit(Dummy context)
        => Debug.Log($"DummyState.Exit Time.frameCount: {Time.frameCount}");
}

public class Dummy2State : State<Dummy>
{
    //protected override FrameProvider OverrideFrameProvider => UnityFrameProvider.FixedUpdate;

    protected override Observable<Unit> Lifetime(Observable<Unit> ticks) 
        => ticks.ThrottleFirst(TimeSpan.FromSeconds(1.0f));

    IDisposable disposable;
    protected override void OnEnter(Dummy context)
    {
        disposable = InputRx.OnKeyDown(Key.Enter).Subscribe(_ => CompleteTick());
        Debug.Log($"Dummy2State.Enter Time.frameCount: {Time.frameCount}");
    }

    protected override void OnTick(Dummy context)
        => Debug.Log($"Dummy2State.Tick Time.frameCount: {Time.frameCount}");

    protected override void OnExit(Dummy context)
    {
        disposable?.Dispose();
        Debug.Log($"Dummy2State.Exit Time.frameCount: {Time.frameCount}");
    }
}

public class Sandbox : MonoBehaviour
{
    IStateMachine<Dummy> stateMachine;
    
    async void Start()
    {
        var factory = new StateFactory<Dummy>();
        factory.Register(() => new DummyState());
        factory.Register(() => new Dummy2State());

        stateMachine = StateMachine.Create(new Dummy(), factory, UnityFrameProvider.Update);
        stateMachine.Initialize();
        stateMachine.SetInitialState<DummyState>();

        try
        {
            await stateMachine.RunAsync(destroyCancellationToken);
            Debug.Log("Closed");
        }
        catch (OperationCanceledException)
        {
            // 再生停止やオブジェクトの破棄による終了
        }
        finally
        {
            stateMachine.Dispose();
        }
    }
}