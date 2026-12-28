# ObservableStateMachine
R3 based State Machine for Unity and .NET

[![license](https://img.shields.io/badge/LICENSE-MIT-green.svg)](https://github.com/HyogaFukuno/ObservableStateMachine/blob/main/LICENSE)

## 概要

ObservableStateMachineは、[R3](https://github.com/Cysharp/R3)をベースにしたUnity/.NET向けのステートマシンライブラリです。
R3の `FrameProvider` が供給するフレームに合わせてStateを動かし、ステートマシン全体の実行はCancellationTokenで制御します。

任意のフレームの状態を保存して復元できるため、ロールバックや巻き戻しにも対応できます。詳細は[スナップショットとロールバック](#スナップショットとロールバック)の項目を参照してください。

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

### OnTickの間隔とStateの寿命を決める（Lifetime）

`OnTick` は、既定では毎フレーム呼ばれます。`Lifetime` をオーバーライドすると、`OnTick` を呼ぶ間隔や条件、Stateが終了するタイミングを、State自身がR3のオペレーターで決められます。

引数の `ticks` はフレームごとに値を流すObservableです。返したObservableが**値を流すたびに `OnTick` が呼ばれ、完了するとStateが終了**します。

```cs
// 1秒間隔でOnTickを呼び、10秒後に終了するState
class PoisonState : State<Foo>
{
	protected override Observable<Unit> Lifetime(Observable<Unit> ticks)
		=> ticks.ThrottleFirst(TimeSpan.FromSeconds(1)).Take(TimeSpan.FromSeconds(10));

	// 終了後の遷移先は、先に指定しておく
	protected override void OnEnter(Foo context) => stateMachine?.ForceTransition<BarState>();

	protected override void OnTick(Foo context) => Console.WriteLine("毒のダメージ");
}
```

よく使う組み合わせは次のとおりです。

| 返すObservable | 動作 |
|---|---|
| `ticks` | 毎フレーム `OnTick` を呼ぶ（既定） |
| `ticks.Take(60)` | `OnTick` を60回呼んだら終了する |
| `ticks.Take(TimeSpan.FromSeconds(3))` | 3秒後に終了する |
| `ticks.ThrottleFirst(TimeSpan.FromSeconds(1))` | 開始直後に一度呼び、以降は1秒以上の間隔を空けて呼ぶ |
| `ticks.ThrottleLast(TimeSpan.FromSeconds(1))` | 1秒待ってから、1秒間隔で呼ぶ |
| `ticks.Where(_ => !isPaused)` | 条件を満たすフレームだけ呼ぶ |

`Lifetime` は、そのStateに遷移するたびに `OnEnter` の前に呼ばれ、返したObservableは `OnEnter` のあとに購読されます。そのため、時間の計測は毎回最初から始まります。

`Lifetime` をオーバーライドしていても、`CompleteTick()` で途中で終了させることができます。

`Take` や `ThrottleFirst` などに時間を指定した場合は、R3の既定の `TimeProvider` が使われます。R3.Unityを導入したUnityではメインスレッドで動作しますが、それ以外の環境では別のスレッドで完了することがあります。その場合は、`Take(60)` のように回数で指定するか、同じスレッドで動作する `TimeProvider` を引数に渡してください。

### フレームの供給元をStateごとに変える（OverrideFrameProvider）

`OnTick` の基準となるフレームは、`StateMachine.Create()` に渡した `FrameProvider` で決まります。特定のStateだけ別のタイミングで動かしたい場合は、`OverrideFrameProvider` をオーバーライドします。

例えばUnityで、全体は `Update` で動かし、物理演算を扱うStateだけを `FixedUpdate` で動かす場合は、次のようになります。

```cs
class KnockbackState : State<Foo>
{
	// このStateのOnTickだけ、FixedUpdateのタイミングで呼ばれる
	protected override FrameProvider OverrideFrameProvider => UnityFrameProvider.FixedUpdate;

	protected override void OnTick(Foo context)
	{
		// Rigidbodyの操作など
	}
}
```

`null` を返すと、`StateMachine.Create()` に渡したものが使われます（既定）。値は、そのStateに遷移するたびに `OnEnter` の前に読み取られます。Stateの実行中に値を変えても、次に遷移してくるまでは反映されません。

`OverrideFrameProvider` は「どのフレームを基準にするか」、`Lifetime` は「そのフレームのうち、いつ `OnTick` を呼び、いつ終わるか」を決めます。両方を同時に使うこともできます。

### キャプチャを避けてStateを登録する

Stateの生成に外部の値を使う場合、ラムダ式で直接参照するとキャプチャによるアロケーションが発生します。
`Register()` の第一引数に値を渡すと、デリゲートの引数として受け取れるため、`static` ラムダで登録できます。`Replace()` でも同じ書き方ができます。

```cs
// enemyService をキャプチャするため、登録のたびにアロケーションが発生する
factory.Register(() => new ChaseState(enemyService));

// 引数として受け取るため、キャプチャが発生しない
factory.Register(enemyService, static service => new ChaseState(service));

// 複数の値を渡す場合はタプルを使う
factory.Register((enemyService, audio), static x => new AttackState(x.enemyService, x.audio));
```

- タプルなどの値型を渡した場合は、登録時にボックス化が一度だけ発生します。
- 値は登録した時点のものが使われます。キャプチャと異なり、後から元の変数へ代入しても反映されません。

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

### スナップショットとロールバック

あるフレームの状態を保存しておき、あとからそのフレームへ戻すことができます。ロールバック方式のネットワーク対戦や、巻き戻し、リプレイなどに利用できます。

#### 保存する値を決める

どの値を保存するかは、Stateごとに構造体で定義します。`State<TContext>` の代わりに `State<TContext, TSnapshot>` を継承し、`CaptureState` で値を取り出し、`RestoreState` で書き戻します。

```cs
class DashState : State<Player, DashState.StateSnapshot>
{
	// 保存したい値だけを定義する
	public struct StateSnapshot
	{
		public int Elapsed;
	}

	int elapsed;

	protected override StateSnapshot CaptureState() => new StateSnapshot { Elapsed = elapsed };
	protected override void RestoreState(StateSnapshot snapshot) => elapsed = snapshot.Elapsed;

	protected override void OnEnter(Player player) => elapsed = 0;

	protected override void OnTick(Player player)
	{
		player.X += 0.1f;

		// 30フレームで終了する
		if (++elapsed >= 30)
		{
			stateMachine?.ForceTransition<IdleState>();
			CompleteTick();
		}
	}
}

// 保存する値がないStateは、State<TContext>のままでよい
class IdleState : State<Player>
{
	protected override void OnTick(Player player)
	{
		if (player.DashPressed)
		{
			stateMachine?.ForceTransition<DashState>();
			CompleteTick();
		}
	}
}

class Player
{
	public float X;
	public bool DashPressed;
}
```

構造体に含めなかったメンバ変数は、保存も復元もされません。メンバ変数を増やしたときは、構造体への追加を忘れないでください。`List<T>` などの参照型を含めた場合に保存されるのは参照だけで、中身は保存されません。

#### 保存と復元

`StateMachine.Create()` の `snapshotCapacity` に、保持するフレーム数を指定します。あとは `CaptureSnapshot(frame)` で保存し、`RestoreSnapshot(frame)` で戻します。

次の表の値がステートマシンの内部に保存されます。**コンテキストの値は含まれないため、利用者側で保存してください。**

| 値 | 保存するのは |
|---|---|
| 実行中のStateと、指定済みの遷移先 | ステートマシン（自動） |
| `TSnapshot` に定義した、生成済みの全Stateの値 | ステートマシン（自動） |
| コンテキストの値 | 利用者 |

保存と復元は、State自身ではなく、**ステートマシンを動かしている側**が行います。次の例は、Rキーを押している間だけ時間が巻き戻るUnityのコンポーネントです。キー入力にはInput Systemを使っています。

```cs
using System;
using ObservableStateMachine;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour
{
	const int Capacity = 600;

	readonly Player player = new Player();
	readonly float[] positions = new float[Capacity];

	// Advance() を呼んだときだけ、1フレーム進む
	readonly ManualFrameProvider frames = new ManualFrameProvider();
	IStateMachine<Player> stateMachine;
	int frame;
	int oldestFrame;

	void Start()
	{
		var factory = new StateFactory<Player>();
		factory.Register(() => new IdleState());
		factory.Register(() => new DashState());

		stateMachine = StateMachine.Create(player, factory, frames, snapshotCapacity: Capacity);
		stateMachine.SetInitialState<IdleState>();
		_ = stateMachine.RunAsync();
	}

	void FixedUpdate()
	{
		if (Keyboard.current.rKey.isPressed) { Rewind(); } else { Step(); }
		transform.position = new Vector3(player.X, 0, 0);
	}

	void Step()
	{
		// 進める前の状態を保存する
		positions[frame % Capacity] = player.X;
		stateMachine.CaptureSnapshot(frame);

		player.DashPressed = Keyboard.current.spaceKey.isPressed;
		frames.Advance();

		frame++;
		oldestFrame = Math.Max(oldestFrame, frame - Capacity);
	}

	void Rewind()
	{
		if (frame == oldestFrame) { return; }

		// 1フレーム前の状態へ戻す
		frame--;
		player.X = positions[frame % Capacity];
		stateMachine.RestoreSnapshot(frame);
	}

	void OnDestroy() => stateMachine.Dispose();
}
```

ロールバックの場合は、過去のフレームへ戻したあと、正しい入力で現在のフレームまで `CaptureSnapshot` と `Advance` を繰り返します。同じフレームを保存し直すと、前の値は上書きされます。`Advance()` は、実際の1フレームの間に何度でも呼べます。

#### UnityFrameProvider.Updateで動かす場合

`ManualFrameProvider` の代わりに、`UnityFrameProvider.Update` で毎フレーム自動的に進めながら保存することもできます。この場合は、`MonoBehaviour.Update()` の中で保存と復元を行ってください。R3はUnityのUpdateフェーズの先頭で処理を行うため、`Update()` が呼ばれる時点で、そのフレームの `OnTick` は終わっています。

先ほどの例を書き換えると、次のようになります。

```cs
using System;
using ObservableStateMachine;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour
{
	const int Capacity = 600;

	readonly Player player = new Player();
	readonly float[] positions = new float[Capacity];

	IStateMachine<Player> stateMachine;
	int frame;
	int oldestFrame;

	void Start()
	{
		var factory = new StateFactory<Player>();
		factory.Register(() => new IdleState());
		factory.Register(() => new DashState());

		stateMachine = StateMachine.Create(player, factory, UnityFrameProvider.Update, snapshotCapacity: Capacity);
		stateMachine.SetInitialState<IdleState>();
		_ = stateMachine.RunAsync();

		// 最初のOnTickより前の状態を、フレーム0として保存する
		Save();
	}

	void Update()
	{
		if (Keyboard.current.rKey.isPressed) { Rewind(); } else { Step(); }
		transform.position = new Vector3(player.X, 0, 0);
	}

	void Step()
	{
		// OnTickが終わったあとの状態を保存する
		frame++;
		Save();

		// ここで渡した入力は、次のフレームのOnTickで使われる
		player.DashPressed = Keyboard.current.spaceKey.isPressed;
	}

	void Save()
	{
		positions[frame % Capacity] = player.X;
		stateMachine.CaptureSnapshot(frame);
		oldestFrame = Math.Max(oldestFrame, frame - Capacity + 1);
	}

	void Rewind()
	{
		// 一番古いフレームに着いたあとも、毎フレーム復元し続ける
		if (frame > oldestFrame) { frame--; }

		player.X = positions[frame % Capacity];
		stateMachine.RestoreSnapshot(frame);
	}

	void OnDestroy() => stateMachine.Dispose();
}
```

ほかのコンポーネントの `Update()` でもコンテキストの値を変える場合は、すべて終わったあとの `LateUpdate()` で保存と復元を行ってください。

`ManualFrameProvider` を使う場合とは、次の点が異なります。

- 巻き戻している間もステートマシンは止まらず、毎フレーム1回 `OnTick` が呼ばれます。進んだ分は次の `Update()` の復元で元に戻りますが、`OnTick` で鳴らした効果音などは取り消せません。
- 1フレームの間に何フレーム分も計算し直すことはできません。ネットワーク対戦などのロールバックには `ManualFrameProvider` を使ってください。

#### 復元時に呼ばれるメソッド

復元は遷移ではないため、`OnEnter` と `OnExit` は呼ばれません。代わりに、次の順に呼ばれます。

| 順番 | メソッド | 呼ばれるState | 役割 |
|---|---|---|---|
| 1 | `OnDiscard` | 実行中だったState | 購読などを解放する |
| 2 | `RestoreState` | `TSnapshot` を定義した、生成済みの全State | 値を書き戻す |
| 3 | `OnResume` | 復元先のState | 購読などを確保し直す |

`RestoreState` は実行中でないStateでも呼ばれるため、値の書き戻しだけを行ってください。使用回数やクールダウンのように、ほかのStateに遷移しても残る値を正しく戻すためです。

`OnDiscard` と `OnResume` は、`OnEnter` で購読などのリソースを確保しているStateだけがオーバーライドすれば十分です。

```cs
protected override void OnEnter(Foo context) => Subscribe();
protected override void OnResume(Foo context) => Subscribe();

protected override void OnExit(Foo context) => subscription?.Dispose();
protected override void OnDiscard(Foo context) => subscription?.Dispose();
```

#### 注意点

- 保存と復元は、フレームの合間に呼んでください。`OnTick` など、Stateのコールバックの中から呼ぶと例外になります。
- 復元は、Stateを開始したときと同じ `SynchronizationContext` から呼んでください。Unityであればメインスレッドから呼べば問題ありません。
- 復元できるのは、`snapshotCapacity` に指定した数のフレームまでです。上書きされたフレームを復元しようとすると例外になります。
- `Lifetime` の `Take` や `ThrottleFirst` などが内部で数えている時間や回数は復元できず、最初から数え直しになります。復元するStateでは、上の例のように、保存対象のメンバ変数で数えてください。
- `OverrideFrameProvider` で別の `FrameProvider` を指定したStateは、`ManualFrameProvider.Advance()` では進みません。ロールバックするStateでは指定しないでください。
- 計算し直した結果を一致させるため、時間は固定の幅で進めてください。`Time.deltaTime` や乱数は `OnTick` で直接読まず、記録した値をコンテキスト経由で渡してください。
- `CaptureSnapshot` はヒープを確保しませんが、`RestoreSnapshot` はフレームの購読を作り直すためにヒープを確保します。Unity EditorでR3のObservable Trackerのスタックトレース記録を有効にしていると、この確保が大幅に増えるため、計測するときは無効にしてください。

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

## なぜObservableなのか？

### 親主導のStateMachineが抱える問題

広く知られているStateMachineの多くは、親であるStateMachineが、子であるStateを制御する設計になっています。Enter、Tick、Exitなどの処理は、すべて親が同期的に呼び出します。

そのため、**自身の処理が呼ばれるタイミングや条件を、子であるStateが制御できない**という問題があります。

私はこの問題を解決するために、非同期処理と組み合わせた[AsyncStateMachine](https://github.com/HyogaFukuno/AsyncStateMachine)を開発しました。主観ではありますが、非常によくできた設計だと自負しています。しかし、非同期であるがゆえにできないこともありました。

### 非同期では解決できなかったこと

その一つが、**状態の復元**です。

よくある同期的なStateMachineでは、フレームごとの状態をスナップショットとして保存しておき、あとからそのフレームの状態に戻して再開できます。いわゆるロールバックです。

しかし、AsyncStateMachineはこれに対応していません。C#のasync/awaitには、処理がどこまで進んだかを保存し、その途中から再開する手段が用意されていないためです。これは言語仕様による制約なので、ライブラリ側では解決できません。詳細は、AsyncStateMachineのREADMEの[本ライブラリで解決できない問題](https://github.com/HyogaFukuno/AsyncStateMachine#本ライブラリで解決できない問題)でも説明しています。

### 子主導のまま、Tickベースにする

ObservableStateMachineは、親ではなく**子が主導する**という設計方針はそのままに、Tickベース、つまり `OnTick` が同期的に呼ばれることを前提としています。

`OnTick` が呼ばれる基準は `FrameProvider` で決まるため、同期的なStateMachineと同じ感覚で処理を書けます。そのうえで、次のことはState自身が決めます。

- どのフレームを基準に動くか（`OverrideFrameProvider`）
- どの間隔や条件で `OnTick` を呼ぶか（`Lifetime`）
- いつ終了するか（`Lifetime`、`CompleteTick`）

これを支えているのがR3のObservableです。フレームを「値が流れてくるもの」として子に渡すことで、それをどう受け取り、いつ終えるかを子が自由に決められます。

また、`OnTick` は呼ばれるたびに最後まで実行されるため、`await` のように途中で止まっている処理がありません。進み具合がメンバ変数の値として表れるので、保存と復元ができます。どの値を保存するかも、State自身が構造体で定義します。

保存と復元の実行は、原則としてState内からは行えません。ステートマシンを動かしている側が、フレームの合間に `CaptureSnapshot` と `RestoreSnapshot` を呼び出します。

つまりObservableStateMachineは、**同期ベースの利点と、子主導の設計を組み合わせたStateMachine**です。

## ライセンス

本ライブラリは[MITライセンス](https://github.com/HyogaFukuno/ObservableStateMachine/blob/main/LICENSE)で公開しています。
