# 変更履歴

本ファイルは [Keep a Changelog](https://keepachangelog.com/ja/1.1.0/) の形式に従い、
バージョニングは [セマンティック バージョニング](https://semver.org/lang/ja/) に従います。

## [Unreleased]

## [1.1.0] - 2026-12-28

### 追加

- `StateFactory` の `Register` と `Replace` に、デリゲートへ渡す引数を受け取るオーバーロードを追加しました。`static` ラムダで登録でき、キャプチャによるアロケーションを避けられます。

## [1.0.0] - 2026-12-25

最初のリリースです。

### 追加

- R3の `FrameProvider` を基準にStateを動かすステートマシンを追加しました。`StateMachine.Create(context, factory, frameProvider)` で生成します。
- Stateの基底クラス `State<TContext>` を追加しました。`OnEnter` / `OnTick` / `OnExit` で処理を記述し、`CompleteTick()` で終了します。`OnEnter` が成功したStateは、キャンセルや例外で終了する場合も `OnExit` が呼ばれます。
- `OnTick` を呼ぶタイミングとStateの寿命を変更する `Lifetime` と、State単位でフレームの供給元を変更する `OverrideFrameProvider` を追加しました。
- ロールバックや巻き戻しのために、状態を保存する `CaptureSnapshot(frame)` と、復元する `RestoreSnapshot(frame)` を追加しました。保持する数は `StateMachine.Create` の `snapshotCapacity` で指定します。復元時は `OnEnter` / `OnExit` の代わりに `OnDiscard` / `OnResume` が呼ばれます。
- 保存する値をStateごとに構造体で定義できる `State<TContext, TSnapshot>` を追加しました。
- `Advance()` を呼んだときだけフレームを進める `ManualFrameProvider` を追加しました。
