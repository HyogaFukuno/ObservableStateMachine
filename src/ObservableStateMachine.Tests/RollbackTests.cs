namespace ObservableStateMachine.Tests;

/// <summary>小さなゲームを使い、巻き戻して計算し直した結果が、巻き戻さずに進めた結果と一致することを確かめる。</summary>
public class RollbackTests
{
    // 全ステートで共有する値。Hash には各ステートのメンバ変数の値も混ぜるため、復元漏れがあれば必ず食い違う。
    record struct World(int Frame, int Position, int Hash);

    sealed class Game
    {
        public World World;
        public int Input;
    }

    record struct GameStateSnapshot(int Elapsed, int VisitCount);

    abstract class GameState : State<Game, GameStateSnapshot>
    {
        protected int elapsed;
        // 滞在をまたいで残る値。滞在していないステートの値も復元されることを確認する。
        int visitCount;

        protected abstract int Id { get; }

        protected override GameStateSnapshot CaptureState() => new(elapsed, visitCount);

        protected override void RestoreState(GameStateSnapshot snapshot) => (elapsed, visitCount) = snapshot;

        protected override void OnEnter(Game game)
        {
            elapsed = 0;
            visitCount++;
            Mix(game, Id * 10 + 1);
        }

        protected override void OnTick(Game game)
        {
            game.World.Frame++;
            elapsed++;
            Mix(game, Id * 10 + 2 + game.Input);
            Update(game);
        }

        protected override void OnExit(Game game) => Mix(game, Id * 10 + 3);

        protected abstract void Update(Game game);

        protected void Go<TState>() where TState : GameState
        {
            stateMachine!.ForceTransition<TState>();
            CompleteTick();
        }

        void Mix(Game game, int value)
            => game.World.Hash = unchecked(((game.World.Hash * 31 + value) * 31 + elapsed) * 31 + visitCount);
    }

    sealed class Idle : GameState
    {
        protected override int Id => 1;

        protected override void Update(Game game)
        {
            if (game.Input == 1) { Go<Run>(); }
            if (game.Input == 2) { Go<Attack>(); }
        }
    }

    sealed class Run : GameState
    {
        protected override int Id => 2;

        protected override void Update(Game game)
        {
            game.World.Position += 3;
            if (game.Input == 0) { Go<Idle>(); }
            if (game.Input == 2) { Go<Attack>(); }
        }
    }

    sealed class Attack : GameState
    {
        protected override int Id => 3;

        protected override void Update(Game game)
        {
            // 遷移先を先に予約し、数フレーム後に終了する。予約中のフレームへの復元も確認できる。
            if (elapsed == 2) { stateMachine!.ForceTransition<Idle>(); }
            if (elapsed == 5) { CompleteTick(); }
        }
    }

    sealed class Simulation
    {
        // 復元で戻る最大 7 フレームと、先読みする最大 8 フレームを保持できる数。
        const int Capacity = 16;

        readonly World[] worlds = new World[Capacity];
        readonly Game game = new();
        readonly ManualFrameProvider frames = new();
        readonly IStateMachine<Game> machine;
        readonly Task run;

        public Simulation()
        {
            var factory = new StateFactory<Game>();
            factory.Register(() => new Idle());
            factory.Register(() => new Run());
            factory.Register(() => new Attack());
            machine = StateMachine.Create(game, factory, frames, Capacity);
            machine.SetInitialState<Idle>();
            run = machine.RunAsync().AsTask();
        }

        public (World World, Type? State, bool Requested) Current => (game.World, machine.CurrentStateType, machine.IsTransitionRequested);

        public void Save()
        {
            var frame = game.World.Frame;
            worlds[frame % Capacity] = game.World;
            machine.CaptureSnapshot(frame);
        }

        public void Load(int frame)
        {
            game.World = worlds[frame % Capacity];
            machine.RestoreSnapshot(frame);
        }

        public void Step(int input)
        {
            Save();
            game.Input = input;
            frames.Advance();
            Assert.False(run.IsCompleted);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void 巻き戻して計算し直した結果は巻き戻さない結果と一致する(int seed)
    {
        const int frameCount = 400;
        var random = new Random(seed);
        var inputs = Enumerable.Range(0, frameCount).Select(_ => random.Next(3)).ToArray();

        // 巻き戻さずに、正しい入力で進めた結果。
        var straight = new Simulation();
        var expected = new List<(World World, Type? State, bool Requested)> { straight.Current };
        foreach (var input in inputs)
        {
            straight.Step(input);
            expected.Add(straight.Current);
        }

        // 毎フレーム、誤った入力で最大 8 フレーム先まで予測し、巻き戻して正しい入力で計算し直す。
        var rollback = new Simulation();
        for (var i = 0; i < frameCount; i++)
        {
            var depth = random.Next(1, 9);
            for (var j = 0; j < depth; j++) { rollback.Step(random.Next(3)); }

            var back = Math.Max(0, i - random.Next(0, 8));
            rollback.Load(back);
            Assert.Equal(expected[back], rollback.Current);
            for (var frame = back; frame <= i; frame++)
            {
                rollback.Step(inputs[frame]);
                Assert.Equal(expected[frame + 1], rollback.Current);
            }
        }

        // 3 種類のステートと、遷移先を予約中のフレームが、すべて検証に含まれていること。
        Assert.Equal(3, expected.Select(static x => x.State).Distinct().Count());
        Assert.Contains(expected, static x => x.Requested);
    }
}
