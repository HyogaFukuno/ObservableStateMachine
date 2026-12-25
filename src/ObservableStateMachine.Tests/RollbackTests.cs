namespace ObservableStateMachine.Tests;

/// <summary>小さなゲームを使い、巻き戻して計算し直した結果が、巻き戻さずに進めた結果と一致することを確かめる。</summary>
public class RollbackTests
{
    // 値型の World に状態をすべて置き、代入だけで保存と復元ができるようにする。
    record struct World(int Frame, int Position, int Elapsed, int Hash);

    sealed class Game
    {
        public World World;
        public int Input;
    }

    abstract class GameState : State<Game>
    {
        protected abstract int Id { get; }

        protected override void OnEnter(Game game)
        {
            game.World.Elapsed = 0;
            Mix(game, Id * 10 + 1);
        }

        protected override void OnTick(Game game)
        {
            game.World.Frame++;
            game.World.Elapsed++;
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

        static void Mix(Game game, int value) => game.World.Hash = unchecked(game.World.Hash * 31 + value);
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
            if (game.World.Elapsed == 2) { stateMachine!.ForceTransition<Idle>(); }
            if (game.World.Elapsed == 5) { CompleteTick(); }
        }
    }

    sealed class Simulation
    {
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
            machine = StateMachine.Create(game, factory, frames);
            machine.SetInitialState<Idle>();
            run = machine.RunAsync().AsTask();
        }

        public (World World, StateMachineSnapshot Machine) Save() => (game.World, machine.CaptureSnapshot());

        public void Load((World World, StateMachineSnapshot Machine) saved)
        {
            game.World = saved.World;
            machine.RestoreSnapshot(saved.Machine);
        }

        public void Step(int input)
        {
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
        var expected = new List<(World, StateMachineSnapshot)>();
        var straight = new Simulation();
        expected.Add(straight.Save());
        foreach (var input in inputs)
        {
            straight.Step(input);
            expected.Add(straight.Save());
        }

        // 毎フレーム、誤った入力で最大 8 フレーム先まで予測し、巻き戻して正しい入力で計算し直す。
        var rollback = new Simulation();
        var history = new List<(World, StateMachineSnapshot)> { rollback.Save() };
        for (var i = 0; i < frameCount; i++)
        {
            var depth = random.Next(1, 9);
            for (var j = 0; j < depth; j++) { rollback.Step(random.Next(3)); }

            var back = Math.Max(0, i - random.Next(0, 8));
            rollback.Load(history[back]);
            Assert.Equal(expected[back], rollback.Save());
            for (var frame = back; frame <= i; frame++)
            {
                rollback.Step(inputs[frame]);
                Assert.Equal(expected[frame + 1], rollback.Save());
            }

            history.Add(rollback.Save());
        }

        // 3 種類のステートと、遷移先を予約中のフレームが、すべて検証に含まれていること。
        Assert.Equal(3, expected.Select(static x => x.Item2.CurrentStateType).Distinct().Count());
        Assert.Contains(expected, static x => x.Item2.NextStateType != null);
    }
}
