# ObservableStateMachine
R3 based State Machine for Unity and .NET

[![license](https://img.shields.io/badge/LICENSE-MIT-green.svg)](https://github.com/HyogaFukuno/ObservableStateMachine/blob/main/LICENSE)

## 概要

ObservableStateMachineは、[R3](https://github.com/Cysharp/R3)をベースにしたUnity/.NET向けのステートマシンライブラリです。
R3の `FrameProvider` が供給するフレームに合わせてStateを動かし、ステートマシン全体の実行はCancellationTokenで制御します。

## インストール

ObservableStateMachineは .NET Standard 2.1 以上をサポートしています。パッケージはNuGetから入手することが可能です。

### .NET CLI

```ps1
dotnet add package observable-state-machine
```

### Package Manager

```ps1
Install-Package observable-state-machine
```

### Unity

NuGetForUnityを使用することでUnityでもインストールすることが可能です。詳細は[Unity](#unity-1)の項目を参照してください。

## クイックスタート

ステートマシンを利用するには、State内で参照したいコンテキストのインスタンス、利用するStateを内部で生成するStateFactory、そしてフレームを供給するR3の `FrameProvider` が必要になります。

StateFactoryのインスタンスを生成したら、遷移可能なStateとして動作させたいStateクラスを渡すデリゲートを `StateFactory.Register()` メソッドを用いて指定します。

同じ型を二度 `Register()` すると例外になります。テスト用のモックに差し替えるなど、意図的に既存の登録を上書きしたい場合は `StateFactory.Replace()` を使ってください。

必要なStateのデリゲートをStateFactoryに登録し終えたら、`StateMachine.Create(context, factory, frameProvider)` を用いてステートマシンを生成します。

あとは最初に動作するStateクラスを指定したら、`RunAsync()` を呼ぶだけです。

```cs
using ObservableStateMachine;
using R3;

// 使用するコンテキストクラスの生成
var context = new Foo();

// StateFactoryを生成する
var factory = new StateFactory<Foo>();

// 遷移させたいStateクラスを渡すデリゲートを指定する（DIと連携も可能）
factory.Register(() => new BarState());

// フレームの供給元を用意する（Unityでは UnityFrameProvider.Update などを使う）
using var frameProvider = new TimerFrameProvider(TimeSpan.FromSeconds(1.0 / 60.0));

// コンテキストとファクトリー、フレームの供給元を引数に渡してインスタンスを生成する
await using var stateMachine = StateMachine.Create(context, factory, frameProvider);

// 最初に起動させるStateクラスを指定する
stateMachine.SetInitialState<BarState>();

// 実行
await stateMachine.RunAsync();

// State内で使用したいコンテキストクラス
class Foo {}

// 一つの状態として動作するStateクラス
// State<T>に使用するコンテキストクラスの型を指定することでメソッドの引数からインスタンスを参照できます
class BarState : State<Foo>
{
	int count;

	// Stateの開始時に呼ばれる
	protected override void OnEnter(Foo context) => count = 0;

	// 毎フレーム呼ばれる
	protected override void OnTick(Foo context)
	{
		Console.WriteLine($"BarState.OnTick {++count}");

		// Stateを終了する。次のStateが指定されていなければ、ステートマシンも終了する
		if (count >= 10)
		{
			CompleteTick();
		}
	}

	// Stateの終了時に呼ばれる
	protected override void OnExit(Foo context) => Console.WriteLine("BarState.OnExit");
}
```

### Stateの切り替えについて

ObservableStateMachineでは、ForceTransition、TryTransitionという二つのメソッドを用いて、次に動作するStateを指定します。

ForceTransitionは、遷移先のStateの状態を問わずに次のStateを指定します。

TryTransitionは指定したStateが持つCanBeTransitionメソッドを呼び出し、遷移可能であれば次のStateとして指定します。

```cs
protected override void OnTick(Foo context)
{
	// 親のステートマシンには stateMachine (IStateHost<T>) からアクセスできる
	// nullableなので ?. で呼び出す
	// 指定したStateのCanBeTransitionがtrueなら遷移する
	if (stateMachine?.TryTransition<BazState>() == true)
	{
		CompleteTick();
		return;
	}

	// こちらは遷移先のCanBeTransitionを呼ばない
	stateMachine?.ForceTransition<QuxState>();
	CompleteTick();
}
```

ここで注意なのが、ForceTransition、TryTransitionメソッドは次のStateを指定するだけで、**現在のStateを終了させない**点です。
次のStateにいつ切り替わるかは、子であるStateが制御します。そのため、遷移メソッドを呼び出したあとは、上記のように `CompleteTick()` を呼ぶのを忘れないでください。

`OnTick` の中で `CompleteTick()` を呼んだ場合、`OnExit` と次のStateの `OnEnter` は、`OnTick` から戻ったあとに呼ばれます。

いっぽう、入力の購読など `OnTick` や `OnEnter` の外から呼んだ場合は、`CompleteTick()` の呼び出しの中で `OnExit` まで進みます。遷移させたい場合は、必ず先に遷移メソッドを呼んでください。

### 外部からの遷移要求を検知する

遷移を要求するのは、実行中のState自身とは限りません。メインのステートマシンから、別に動かしているサブのステートマシンへ `subStateMachine.TryTransition<FooState>()` を呼ぶようなケースでは、**要求元と終了の制御元が別**になります。

このとき、サブ側で動いているStateは `TryTransition` の戻り値を受け取れないため、そのままでは終了する契機がありません。`IsTransitionRequested` は「次に実行するStateが確定しているか」を返すので、要求元が自分か外部かを問わず、これを見るだけで終了できます。

```cs
// サブのステートマシンで動作するState
protected override void OnTick(Foo context)
{
	// 自分で遷移を要求していなくても、外部から要求された時点で true になる
	if (stateMachine?.IsTransitionRequested == true)
	{
		CompleteTick();
	}
}
```

```cs
// メインのステートマシン側、あるいは任意の外部から
subStateMachine.TryTransition<FooState>();
```

`ForceTransition` と `TryTransition`（成功時）のどちらでも `true` になり、遷移先の実行が始まる時点で `false` に戻ります。`TryTransition` が `CanBeTransition` に拒否された場合、値は変わりません。

なお `SetInitialState` で指定した初期Stateも遷移先として扱われるため、指定してから `RunAsync` を呼ぶまでは `true` になります。破棄済みのステートマシンでも例外は送出しません。

### 現在実行中のStateを確認する

`IStateMachine<TContext>.CurrentStateType` で、現在実行中のStateの型を取得できます。実行中でない場合は `null` です。

```cs
if (subStateMachine.CurrentStateType == typeof(FooState))
{
	// サブのステートマシンが FooState を実行中
}
```

返す型は `StateFactory` に登録した型です。`Register<FooState>(() => new MockFooState())` のようにファクトリが派生型を返していても `typeof(FooState)` になるため、そのまま `TryTransition(Type)` などに渡せます。

値が切り替わるのは遷移先の実行が始まる時点で、`TryTransition` / `ForceTransition` を呼んだだけでは変わりません。`SetInitialState` を呼んだだけでは `null` のままで、`RunAsync` の終了時にも `null` に戻ります。破棄済みでも例外は送出しません。

### Stateの生成タイミング

Stateのインスタンスは、初期Stateや遷移先として初めて指定された時点で生成され、`OnInitialize` が呼ばれます。特に何もしなくてもこの遅延生成で動作します。

`Initialize()` を呼ぶと、登録済みの全Stateをその場でまとめて生成できます。呼び出しは任意ですが、**生成と `OnInitialize` の実行タイミングを任意の時点へ前倒しできる**ため、ロード画面などで事前に呼んでおくと、ゲームプレイ中のStateの生成を避けられます。

```cs
// ロード画面など、多少のコストを払ってよい場所で呼んでおく
stateMachine.Initialize();

// 以降の遷移ではStateの生成が発生しない
await stateMachine.RunAsync(ct);
```

生成したインスタンスは、遷移のたびに作り直されず再利用されます。Stateのメンバ変数は `OnEnter` で初期化してください。

### ライフサイクル（実行・キャンセル・破棄）

`RunAsync` は「遷移先のStateがなくなったとき」「キャンセルされたとき」「State内で例外が送出されたとき」のいずれかで終了します。

いずれの場合も終了時点で実行状態は解除されるため、同じインスタンスに対して再度 `SetInitialState` と `RunAsync` を呼び直すことができます。

`OnEnter` が正常に終わったStateでは、キャンセルや例外で終了する場合も必ず `OnExit` が呼ばれます。`OnEnter` で確保したリソースは `OnExit` で解放してください。

Stateの実行中にキャンセルすると、`OnExit` を呼んだあとに `RunAsync` が `OperationCanceledException` を送出します。State内で発生した例外も、同じく `RunAsync` の呼び出し元へ伝播します。

`Cancel()` はキャンセルを要求するだけで、実行状態の解除は `RunAsync` 側が行います。そのため、`Cancel()` を呼んだあとに次の実行を組み立てる場合は、必ず `RunAsync` の完了を待ってください。

```cs
var run = stateMachine.RunAsync(ct);

stateMachine.Cancel();

try
{
	await run;                          // ここまで待ってから次を組む
}
catch (OperationCanceledException)
{
}

stateMachine.SetInitialState<BarState>();
await stateMachine.RunAsync(ct);
```

破棄には `Dispose()` と `DisposeAsync()` の二つがあり、どちらも生成済みの全Stateの `OnDispose()` を呼びます。破棄後のステートマシンは再利用できず、以降の操作は `ObjectDisposedException` になります。

実行中に破棄した場合、Stateの破棄は必ず実行中のStateが `OnExit` を終えてから行われます。両者の違いは、**その完了を待つかどうか**です。

`DisposeAsync()` は破棄の完了までを待ちます。破棄が終わったことを保証したい場合はこちらを使ってください。

```cs
await using var stateMachine = StateMachine.Create(context, factory, frameProvider);
```

いっぽう `Dispose()` は完了を待たないため、`OnTick` の中や別のスレッドから呼んだ場合などは、戻った時点でまだ `OnDispose()` が呼ばれていないことがあります。Unityの `MonoBehaviour.OnDestroy()` のように非同期に待てない場所ではこちらを使ってください。

なお、`OnTick` の中で `DisposeAsync()` の完了を同期的に待つと、破棄と `OnTick` が互いを待ち続けてデッドロックします。

### スレッド安全性

本ライブラリはスレッドセーフではありません。単一のステートマシンに対する操作（`RunAsync` / `Cancel` / 遷移メソッド / `Dispose`）は、すべて同一のスレッドから行ってください。Unityであればメインスレッドから扱うことを想定しています。

なお `StateFactory` の登録内容は `StateMachine.Create()` の時点でコピーされます。そのためステートマシンの生成後に `Replace()` で登録を差し替えても、生成済みのステートマシンには影響しません。

## Unity

UnityではNuGetForUnityを用いて `observable-state-machine` をインストールしてください。動作には .NET Standard 2.1 が必要です。

あわせて、`UnityFrameProvider` を使うために[R3のUnity向けパッケージ](https://github.com/Cysharp/R3#unity)（R3.Unity）も導入してください。

```cs
using System;
using ObservableStateMachine;
using R3;
using UnityEngine;

public class Sample : MonoBehaviour
{
	async void Start()
	{
		var factory = new StateFactory<Foo>();
		factory.Register(() => new BarState());

		var stateMachine = StateMachine.Create(new Foo(), factory, UnityFrameProvider.Update);
		stateMachine.SetInitialState<BarState>();

		try
		{
			await stateMachine.RunAsync(destroyCancellationToken);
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
```

## ライセンス

本ライブラリは[MITライセンス](https://github.com/HyogaFukuno/ObservableStateMachine/blob/main/LICENSE)で公開しています。
