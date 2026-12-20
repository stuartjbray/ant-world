using AntWorld.Core;

namespace AntWorld.Core.Tests;

public class AntSimulationTests
{
    private const float Frame = 1f / 60f;

    private static AntSimulation Create(int? seed = 1234) =>
        new(new SimulationSettings { Seed = seed });

    /// <summary>
    /// Red (nest at 100,250) and Blue (nest at 700,250) with a few ants and no clumsiness, walls or sugar
    /// unless asked: for precise scenario tests.
    /// </summary>
    private static AntSimulation CreateDuel(int redAnts = 1, int blueAnts = 1, float snatchChance = 0.5f,
        Action<ColonySettings>? red = null, Action<ColonySettings>? blue = null, Action<SimulationSettings>? tweak = null)
    {
        var redSettings = new ColonySettings { Name = "Red", ColorHex = "#FF0000", NestPosition = new Vec2(100, 250), AntCount = redAnts };
        var blueSettings = new ColonySettings { Name = "Blue", ColorHex = "#0000FF", NestPosition = new Vec2(700, 250), AntCount = blueAnts };
        red?.Invoke(redSettings);
        blue?.Invoke(blueSettings);

        var settings = new SimulationSettings
        {
            Seed = 5,
            Clumsiness = 0f,
            SugarSnatchChance = snatchChance,
            InitialSugarCount = 0,
            MaxGroundSugar = 0,
            WallCount = 0,
            Colonies = [redSettings, blueSettings],
        };
        tweak?.Invoke(settings);
        return new AntSimulation(settings);
    }

    // ------------------------------------------------------------------ setup

    [Fact]
    public void Defaults_FourColoniesOf50_On800x500_StartingAtTheirNests()
    {
        var sim = Create();

        Assert.Equal(800, sim.Settings.GridWidth);
        Assert.Equal(500, sim.Settings.GridHeight);
        Assert.Equal(["Red", "Blue", "Green", "Purple"], sim.Colonies.Select(c => c.Name));
        Assert.All(sim.Colonies, c => Assert.Equal(50, c.Ants.Count));
        Assert.Equal(200, sim.Ants.Count);
        Assert.Equal(Enumerable.Range(0, 200), sim.Ants.Select(a => a.Id));
        Assert.All(sim.Ants, a =>
        {
            Assert.True(Vec2.Distance(a.Position, a.Colony.NestPosition) <= sim.Settings.NestRadius + 1e-3f);
            Assert.Equal(AntState.Searching, a.State);
            Assert.False(a.IsCarryingSugar);
            Assert.False(a.IsScuffling);
        });
        Assert.All(sim.Colonies, c => Assert.Equal(0, c.StockCount));
    }

    [Fact]
    public void Defaults_ColonyPersonalities()
    {
        var sim = Create();
        var (red, blue, green, purple) = (sim.Colonies[0], sim.Colonies[1], sim.Colonies[2], sim.Colonies[3]);

        Assert.Equal(30f, sim.Settings.SenseRadius);

        Assert.True(red.ThieveryMultiplier > 1f);
        Assert.All(blue.Ants, a => Assert.Equal(14f, a.Speed, 1e-4f));
        Assert.All(red.Ants, a => Assert.Equal(10f, a.Speed, 1e-4f));
        Assert.All(green.Ants, a => Assert.Equal(48f, a.SenseRadius, 1e-4f));
        Assert.All(red.Ants, a => Assert.Equal(30f, a.SenseRadius, 1e-4f));
        Assert.True(purple.Aggression > 0f);
        Assert.True(purple.PushMultiplier > 1f);
        Assert.All(new[] { red, blue, green }, c => Assert.Equal(0f, c.Aggression));
    }

    [Fact]
    public void Defaults_SugarScatteredOnTheGround_AwayFromNestsAndWalls()
    {
        var sim = Create();

        Assert.Equal(80, sim.Sugar.Count);
        Assert.Equal(80, sim.GroundSugarCount);
        Assert.Equal(Enumerable.Range(0, 80), sim.Sugar.Select(s => s.Id));
        Assert.All(sim.Sugar, s =>
        {
            Assert.True(s.IsOnGround);
            Assert.Equal(1f, s.Freshness);
            AssertInBounds(sim, s.Position);
            Assert.All(sim.Colonies, c => Assert.True(Vec2.Distance(s.Position, c.NestPosition) >= c.NestRadius));
            Assert.True(DistanceToNearestWall(sim, s.Position) > sim.Settings.WallThickness / 2 + sim.Settings.SugarCubeSize);
        });
    }

    [Fact]
    public void Defaults_TenWigglyWalls_ClearOfNestsAndEachOther()
    {
        foreach (int seed in new[] { 1, 2, 3, 4, 5 })
        {
            var sim = Create(seed);

            Assert.Equal(10, sim.Walls.Count);
            Assert.All(sim.Walls, w =>
            {
                Assert.Equal(sim.Settings.WallThickness, w.Thickness);
                Assert.True(WallLength(w) >= sim.Settings.MinWallLength - 0.01f, $"wall {w.Id} is {WallLength(w)} long");
                Assert.True(WallLength(w) <= sim.Settings.MaxWallLength + 4f);
                Assert.All(w.Points, p =>
                {
                    AssertInBounds(sim, p);
                    Assert.All(sim.Colonies, c => Assert.True(Vec2.Distance(p, c.NestPosition) >= sim.Settings.WallNestClearance));
                });
            });

            for (int i = 0; i < sim.Walls.Count; i++)
                for (int j = i + 1; j < sim.Walls.Count; j++)
                {
                    float gap = sim.Walls[i].Points.Min(p => sim.Walls[j].Points.Min(q => Vec2.Distance(p, q)));
                    Assert.True(gap > 10f, $"seed {seed}: walls {i} and {j} are only {gap:0.0} apart");
                }
        }
    }

    [Fact]
    public void InvalidSettings_Throw()
    {
        Assert.Throws<ArgumentException>(() => new AntSimulation(new SimulationSettings { GridWidth = 0 }));
        Assert.Throws<ArgumentException>(() => new AntSimulation(new SimulationSettings
        {
            MinDirectionChangeInterval = 8, MaxDirectionChangeInterval = 4,
        }));
        Assert.Throws<ArgumentException>(() => new AntSimulation(new SimulationSettings
        {
            Colonies = [new ColonySettings { NestPosition = new Vec2(999, 0) }],
        }));
        Assert.Throws<ArgumentException>(() => new AntSimulation(new SimulationSettings { MinSugarSpawnInterval = 0 }));
        Assert.Throws<ArgumentException>(() => new AntSimulation(new SimulationSettings
        {
            Colonies = [new ColonySettings { Aggression = 2f }],
        }));
        Assert.Throws<ArgumentException>(() => new AntSimulation(new SimulationSettings { MaxWallLength = 1f }));
    }

    [Fact]
    public void Settings_AreCopied_SoLaterChangesHaveNoEffect()
    {
        var settings = new SimulationSettings();
        var sim = new AntSimulation(settings);

        settings.Colonies[0].AntCount = 1;
        settings.AntSpeed = 99;

        Assert.Equal(50, sim.Settings.Colonies[0].AntCount);
        Assert.Equal(10f, sim.Settings.AntSpeed);
    }

    // ------------------------------------------------------------------ play / stop / restart

    [Fact]
    public void NewSimulation_IsStopped_AndUpdateDoesNothing()
    {
        var sim = Create();
        var before = sim.Ants.Select(a => a.Position).ToArray();

        sim.Update(1f);

        Assert.False(sim.IsRunning);
        Assert.Equal(before, sim.Ants.Select(a => a.Position));
        Assert.Equal(0f, sim.ElapsedTime);
    }

    [Fact]
    public void Play_MovesAnts_Stop_FreezesThem()
    {
        var sim = Create();
        var start = sim.Ants.Select(a => a.Position).ToArray();

        sim.Play();
        sim.Update(0.5f);
        var afterPlay = sim.Ants.Select(a => a.Position).ToArray();
        Assert.NotEqual(start, afterPlay);

        sim.Stop();
        sim.Update(0.5f);
        Assert.Equal(afterPlay, sim.Ants.Select(a => a.Position));
    }

    [Fact]
    public void Restart_ResetsEverything_NewWalls_ReusesAnts_AndPlays()
    {
        var sim = Create(seed: null);
        var ants = sim.Ants.ToArray();
        var walls = sim.Walls.ToArray();

        sim.Play();
        RunFor(sim, 120f);
        Assert.True(sim.Colonies.Sum(c => c.StockCount) > 0, "expected some sugar to be stored in 2 minutes");

        sim.Stop();
        sim.Restart();

        Assert.True(sim.IsRunning);
        Assert.Equal(0f, sim.ElapsedTime);
        Assert.All(sim.Colonies, c => Assert.Equal(0, c.StockCount));
        Assert.All(sim.Ants, a =>
        {
            Assert.Equal(AntState.Searching, a.State);
            Assert.Null(a.CarriedSugar);
            Assert.Null(a.ScuffleOpponent);
            Assert.True(Vec2.Distance(a.Position, a.Colony.NestPosition) <= sim.Settings.NestRadius + 1e-3f);
        });
        Assert.Equal(sim.Settings.InitialSugarCount, sim.Sugar.Count);
        Assert.All(sim.Sugar, s => Assert.True(s.IsOnGround));
        Assert.Equal(ants, sim.Ants);
        Assert.NotEqual(walls[0].Points, sim.Walls[0].Points);
    }

    [Fact]
    public void FixedSeed_RestartReproducesTheSameRun()
    {
        var sim = Create(seed: 42);
        sim.Play();
        RunFor(sim, 20f);
        var firstAnts = sim.Ants.Select(a => a.Position).ToArray();
        var firstSugar = sim.Sugar.Select(s => s.Position).ToArray();
        var firstWalls = sim.Walls.SelectMany(w => w.Points).ToArray();

        sim.Restart();
        RunFor(sim, 20f);

        Assert.Equal(firstWalls, sim.Walls.SelectMany(w => w.Points));
        Assert.Equal(firstAnts, sim.Ants.Select(a => a.Position));
        Assert.Equal(firstSugar, sim.Sugar.Select(s => s.Position));
    }

    [Fact]
    public void Result_IsIndependentOfFrameRate()
    {
        var a = Create(seed: 99);
        var b = Create(seed: 99);

        for (int i = 0; i < 20 * 30; i++) a.Step(1f / 30f);
        for (int i = 0; i < 20 * 144; i++) b.Step(1f / 144f);

        Assert.Equal(a.ElapsedTime, b.ElapsedTime, 1e-3f);
        Assert.Equal(a.Ants.Select(x => x.Position), b.Ants.Select(x => x.Position));
    }

    // ------------------------------------------------------------------ movement and walls

    [Fact]
    public void Ants_StayInBounds_AndNeverInsideAWall_OverALongRun()
    {
        var sim = Create();
        sim.Play();
        float reach = sim.Settings.WallThickness / 2 + sim.Settings.AntRadius;

        for (int second = 0; second < 300; second++)
        {
            RunFor(sim, 1f);
            Assert.All(sim.Ants, a =>
            {
                AssertInBounds(sim, a.Position);
                Assert.True(DistanceToNearestWall(sim, a.Position) >= reach - 0.01f, $"ant {a.Id} is inside a wall at {a.Position}");
            });
        }
    }

    [Fact]
    public void DirectionChangeTimer_StaysWithin4To8Seconds()
    {
        var sim = Create();
        Assert.All(sim.Ants, a => Assert.InRange(a.TimeUntilDirectionChange, 4f, 8f));

        sim.Play();
        for (int frame = 0; frame < 60 * 30; frame++)
        {
            sim.Update(Frame);
            Assert.All(sim.Ants, a => Assert.InRange(a.TimeUntilDirectionChange, -Frame, 8f));
        }
    }

    [Fact]
    public void SearchingAnt_WithNothingAround_TurnsWhenTimerExpires()
    {
        var sim = CreateDuel(blueAnts: 0);
        var ant = sim.Ants[0];
        ant.Position = new Vec2(400, 250);
        float heading = ant.Heading;

        sim.Step(ant.TimeUntilDirectionChange - 0.1f);
        Assert.Equal(heading, ant.Heading, 1e-4f);

        sim.Step(0.2f);
        Assert.True(MathF.Abs(heading - ant.Heading) > 1e-3f, "expected a new random direction");
    }

    [Fact]
    public void AntWalkingIntoAWall_SlidesAlongIt_AndDoesNotCross()
    {
        var sim = CreateDuel(blueAnts: 0);
        sim.SetWalls([[new Vec2(400, 150), new Vec2(400, 350)]]);
        var ant = sim.Ants[0];
        ant.Position = new Vec2(390, 250);
        ant.Heading = 0.1f; // nearly straight at the wall

        RunFor(sim, 3f);

        Assert.True(ant.Position.X < 400f - sim.Settings.WallThickness / 2, $"crossed the wall: {ant.Position}");
        Assert.True(MathF.Abs(ant.Position.Y - 250f) > 10f, $"expected it to slide along the wall: {ant.Position}");
    }

    [Fact]
    public void CarryingAnt_FindsItsWayHome_AroundAWall()
    {
        var sim = CreateDuel(blueAnts: 0);
        // A wall between the ant and its nest (100,250), bowed toward the ant.
        sim.SetWalls([[new Vec2(300, 180), new Vec2(320, 215), new Vec2(325, 250), new Vec2(320, 285), new Vec2(300, 320)]]);
        var ant = sim.Ants[0];
        ant.Position = new Vec2(360, 250);
        sim.SpawnSugarAt(ant.Position);
        sim.Step(Frame);
        Assert.True(ant.IsCarryingSugar);

        RunFor(sim, 90f);

        Assert.Equal(1, sim.Colonies[0].StockCount);
    }

    // ------------------------------------------------------------------ sugar spawning and decay

    [Fact]
    public void Sugar_AppearsGradually_UntilTheGroundCapIsReached()
    {
        var sim = new AntSimulation(new SimulationSettings
        {
            Seed = 1, InitialSugarCount = 0, MaxGroundSugar = 30,
            MinSugarSpawnInterval = 0.5f, MaxSugarSpawnInterval = 1.5f,
            Colonies = [new ColonySettings { NestPosition = new Vec2(400, 250), AntCount = 0 }],
        });
        Assert.Empty(sim.Sugar);

        RunFor(sim, 10f);
        Assert.InRange(sim.GroundSugarCount, 6, 20); // one cube every 0.5..1.5s

        RunFor(sim, 60f);
        Assert.Equal(30, sim.GroundSugarCount);
        Assert.Equal(30, sim.Sugar.Count);
    }

    [Fact]
    public void StoredSugar_FadesOverItsLifetime_ThenDisappears_AndTheObjectIsReused()
    {
        var sim = CreateDuel(redAnts: 0, blueAnts: 0, tweak: s => s.StoredSugarLifetime = 10f);
        var red = sim.Colonies[0];
        var sugar = sim.SpawnSugarAt(Vec2.Zero);
        sim.StoreInNest(red, sugar, red.NestPosition);

        RunFor(sim, 5f);
        Assert.Equal(0.5f, sugar.Freshness, 0.02f);
        Assert.True(sugar.IsStored);

        RunFor(sim, 5.1f);
        Assert.True(sugar.IsDecayed);
        Assert.False(sugar.IsStored);
        Assert.Equal(0, red.StockCount);

        var reused = sim.SpawnSugarAt(new Vec2(400, 250));
        Assert.Same(sugar, reused);
        Assert.Equal(1f, reused.Freshness);
        Assert.True(reused.IsOnGround);
        Assert.Single(sim.Sugar);
    }

    [Fact]
    public void Sugar_OnlyDecaysWhileStored()
    {
        var sim = CreateDuel(blueAnts: 0, tweak: s => s.StoredSugarLifetime = 10f);
        var ground = sim.SpawnSugarAt(new Vec2(600, 400));
        var ant = sim.Ants[0];
        ant.Position = new Vec2(600, 100);
        var carried = sim.SpawnSugarAt(ant.Position);

        RunFor(sim, 5f);

        Assert.True(ant.IsCarryingSugar);
        Assert.Equal(1f, ground.Freshness);
        Assert.Equal(1f, carried.Freshness);
    }

    [Fact]
    public void Sugar_IsAlwaysInExactlyOnePlace()
    {
        var sim = Create(seed: 3);
        sim.Play();

        for (int second = 0; second < 300; second++)
        {
            RunFor(sim, 1f);
            int carried = sim.Ants.Count(a => a.IsCarryingSugar);
            int stored = sim.Colonies.Sum(c => c.StockCount);
            int decayed = sim.Sugar.Count(s => s.IsDecayed);
            Assert.Equal(sim.Sugar.Count, sim.GroundSugarCount + carried + stored + decayed);
            Assert.All(sim.Sugar, s => Assert.Equal(1,
                (s.IsOnGround ? 1 : 0) + (s.IsCarried ? 1 : 0) + (s.IsStored ? 1 : 0) + (s.IsDecayed ? 1 : 0)));
        }

        Assert.True(sim.Sugar.Any(s => s.IsStored && s.Freshness < 0.5f), "expected some stored sugar to be half decayed");
        Assert.True(sim.Colonies.Sum(c => c.StockCount) > 40, "expected plenty of stored sugar");
    }

    // ------------------------------------------------------------------ collecting and dropping off

    [Fact]
    public void AntNoticesSugar_PicksItUp_AndDropsItAtItsNest()
    {
        var sim = CreateDuel(blueAnts: 0);
        var ant = sim.Ants[0];
        var nest = ant.Colony;
        ant.Position = new Vec2(200, 250);
        ant.Heading = MathF.PI / 2;                       // facing up...
        var sugar = sim.SpawnSugarAt(new Vec2(220, 250)); // ...but sugar is 20 units to the right

        RunFor(sim, 5f);
        Assert.Same(sugar, ant.CarriedSugar);
        Assert.Equal(AntState.ReturningToNest, ant.State);

        RunFor(sim, 15f);
        Assert.Equal(AntState.Searching, ant.State);
        Assert.Equal([sugar], nest.Stock);
        Assert.True(Vec2.Distance(sugar.Position, nest.NestPosition) <= nest.NestRadius + 0.5f,
            "the first cube goes where the ant arrived, at the edge of the nest");
    }

    [Fact]
    public void DroppedSugar_GoesAtTheFreeSpotNearestTheAnt_WithoutOverlapping()
    {
        var sim = CreateDuel(blueAnts: 0);
        var red = sim.Colonies[0];
        var ant = sim.Ants[0];
        var existing = sim.SpawnSugarAt(Vec2.Zero);
        sim.StoreInNest(red, existing, red.NestPosition);

        // Ant right next to the existing cube, carrying sugar, inside the nest: it delivers straight away.
        ant.Position = red.NestPosition + new Vec2(1, 0);
        var sugar = sim.SpawnSugarAt(ant.Position);
        sim.Step(Frame);
        var dropFrom = ant.Position;
        sim.Step(Frame);

        Assert.Same(red, sugar.StoredIn);
        var d = sugar.Position - existing.Position;
        float separation = sim.Settings.SugarCubeSize + sim.Settings.SugarGap;
        Assert.True(MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y)) >= separation - 1e-3f, "cubes overlap");
        Assert.True(Vec2.Distance(sugar.Position, dropFrom) < separation, "should be dropped right beside the ant");
    }

    [Fact]
    public void StoredSugar_NeverOverlaps_AndPilesUpAroundTheNest()
    {
        var sim = Create(seed: 3);
        sim.Play();
        RunFor(sim, 240f);

        float separation = sim.Settings.SugarCubeSize + sim.Settings.SugarGap;
        var stored = sim.Colonies.SelectMany(c => c.Stock).ToArray();
        for (int i = 0; i < stored.Length; i++)
            for (int j = i + 1; j < stored.Length; j++)
            {
                var d = stored[i].Position - stored[j].Position;
                Assert.True(MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y)) >= separation - 1e-3f, $"{stored[i]} overlaps {stored[j]}");
            }

        Assert.All(sim.Colonies, c => Assert.All(c.Stock, s =>
            Assert.True(Vec2.Distance(s.Position, c.NestPosition) < 60f, $"{s} is far from its nest")));
    }

    // ------------------------------------------------------------------ stealing from nests

    [Fact]
    public void Ant_StealsFromAnEnemyNest_AndTakesItHome()
    {
        var sim = CreateDuel(redAnts: 1, blueAnts: 0);
        var thief = sim.Ants[0];
        var (red, blue) = (sim.Colonies[0], sim.Colonies[1]);
        var cubes = new[] { new Vec2(0, 0), new Vec2(-4, 0), new Vec2(-8, 0) }
            .Select(offset =>
            {
                var s = sim.SpawnSugarAt(Vec2.Zero);
                sim.StoreInNest(blue, s, blue.NestPosition + offset);
                return s;
            }).ToArray();

        thief.Position = blue.NestPosition + new Vec2(-25, 0); // within sense range
        thief.Heading = MathF.PI / 2;

        RunFor(sim, 4f);
        Assert.Same(cubes[2], thief.CarriedSugar); // the nearest one
        Assert.Equal(2, blue.StockCount);

        RunFor(sim, 80f); // ~600 units home
        Assert.Equal([cubes[2]], red.Stock);
    }

    [Fact]
    public void Ant_DoesNotTakeFromItsOwnNest()
    {
        var sim = CreateDuel(redAnts: 1, blueAnts: 0);
        var ant = sim.Ants[0];
        var red = sim.Colonies[0];
        sim.StoreInNest(red, sim.SpawnSugarAt(Vec2.Zero), red.NestPosition + new Vec2(5, 0));
        ant.Position = red.NestPosition;

        RunFor(sim, 5f);

        Assert.False(ant.IsCarryingSugar);
        Assert.Equal(1, red.StockCount);
    }

    [Theory]
    [InlineData(1f, false)]
    [InlineData(2f, true)]
    public void Thieves_SpotEnemyNestSugar_FromFurtherAway(float thievery, bool expectSteal)
    {
        var sim = CreateDuel(redAnts: 1, blueAnts: 0, red: c => c.ThieveryMultiplier = thievery);
        var thief = sim.Ants[0];
        var blue = sim.Colonies[1];
        var cube = sim.SpawnSugarAt(Vec2.Zero);
        sim.StoreInNest(blue, cube, blue.NestPosition);
        thief.Position = blue.NestPosition + new Vec2(0, -45); // outside 30, inside 60
        thief.Heading = MathF.PI;                              // walking past, not toward it

        RunFor(sim, 5f);

        Assert.Equal(expectSteal, thief.CarriedSugar == cube);
    }

    // ------------------------------------------------------------------ enemies

    [Fact]
    public void EnemiesThatMeet_ShoveEachOther_ThenWanderOff()
    {
        var sim = CreateDuel();
        var red = sim.Ants[0];
        var blue = sim.Ants[1];
        red.Position = new Vec2(399, 250);
        red.Heading = 0f;
        blue.Position = new Vec2(401, 250);
        blue.Heading = MathF.PI;

        sim.Step(Frame);
        Assert.Same(blue, red.ScuffleOpponent);
        Assert.Same(red, blue.ScuffleOpponent);

        RunFor(sim, sim.Settings.ScuffleDuration / 2);
        Assert.True(red.IsScuffling && blue.IsScuffling);
        Assert.True(Vec2.Distance(red.Position, blue.Position) > 2f, "they should have been pushed apart");

        RunFor(sim, sim.Settings.ScuffleDuration / 2 + Frame);
        Assert.False(red.IsScuffling);
        Assert.False(blue.IsScuffling);

        float distanceAfterScuffle = Vec2.Distance(red.Position, blue.Position);
        RunFor(sim, 2f);
        Assert.True(Vec2.Distance(red.Position, blue.Position) > distanceAfterScuffle + 20f, "they should walk away from each other");
    }

    [Fact]
    public void StrongPushers_ShoveEnemiesFurther()
    {
        var sim = CreateDuel(blue: c => c.PushMultiplier = 2f);
        var red = sim.Ants[0];
        var blue = sim.Ants[1];
        red.Position = new Vec2(399, 250);
        blue.Position = new Vec2(401, 250);
        sim.Step(Frame);
        Assert.True(red.IsScuffling);

        Assert.True(red.PushVelocity.Length > blue.PushVelocity.Length * 1.9f,
            $"red should be shoved twice as hard: red {red.PushVelocity.Length:0.0}, blue {blue.PushVelocity.Length:0.0}");
    }

    [Theory]
    [InlineData(0f, false)]
    [InlineData(1f, true)]
    public void AggressiveAnts_GoLookingForFights(float aggression, bool expectFight)
    {
        var sim = CreateDuel(red: c => c.Aggression = aggression, blue: c => c.SpeedMultiplier = 0.3f);
        var red = sim.Ants[0];
        var blue = sim.Ants[1];
        red.Position = new Vec2(400, 250);
        red.Heading = MathF.PI / 2;            // walking up, not toward the enemy
        blue.Position = new Vec2(425, 250);    // within sense range, off to the side
        blue.Heading = 0f;

        bool fought = false;
        for (int i = 0; i < 60 * 5 && !fought; i++)
        {
            sim.Step(Frame);
            fought = red.IsScuffling;
        }

        Assert.Equal(expectFight, fought);
    }

    [Fact]
    public void SameColonyAnts_DoNotScuffle()
    {
        var sim = CreateDuel(redAnts: 2, blueAnts: 0);
        sim.Ants[0].Position = new Vec2(400, 250);
        sim.Ants[1].Position = new Vec2(400.5f, 250);

        sim.Step(Frame);

        Assert.All(sim.Ants, a => Assert.False(a.IsScuffling));
    }

    [Fact]
    public void ScufflesHappen_OnlyBetweenEnemies_InADefaultRun()
    {
        var sim = Create(seed: 8);
        sim.Play();
        int scuffleStarts = 0;
        var wasScuffling = new bool[sim.Ants.Count];

        for (int frame = 0; frame < 60 * 120; frame++)
        {
            sim.Update(Frame);
            foreach (var ant in sim.Ants)
            {
                if (ant.IsScuffling && !wasScuffling[ant.Id])
                {
                    scuffleStarts++;
                    Assert.True(ant.IsEnemyOf(ant.ScuffleOpponent!));
                    Assert.Same(ant, ant.ScuffleOpponent!.ScuffleOpponent);
                }
                wasScuffling[ant.Id] = ant.IsScuffling;
            }
        }

        Assert.True(scuffleStarts > 0, "expected enemy ants to meet within 2 minutes");
    }

    // ------------------------------------------------------------------ snatching from ants

    /// <summary>Red picks up a cube, then an empty-handed blue ant bumps into it.</summary>
    private static (Ant Red, Ant Blue, Sugar Sugar) StartScuffleOverSugar(AntSimulation sim)
    {
        var red = sim.Ants[0];
        var blue = sim.Ants[1];
        red.Position = new Vec2(400, 250);
        var sugar = sim.SpawnSugarAt(red.Position);
        sim.Step(Frame);
        Assert.Same(sugar, red.CarriedSugar);

        blue.Position = red.Position + new Vec2(-1, 0);
        sim.Step(Frame);
        Assert.True(red.IsScuffling);
        Assert.Same(red, blue.ScuffleOpponent);
        return (red, blue, sugar);
    }

    [Fact]
    public void ScufflingAnt_KeepsItsSugar_WhenNotSnatched()
    {
        var sim = CreateDuel(snatchChance: 0f);
        var (red, blue, sugar) = StartScuffleOverSugar(sim);

        RunFor(sim, 1f);

        Assert.Same(sugar, red.CarriedSugar);
        Assert.False(blue.IsCarryingSugar);
    }

    [Fact]
    public void EmptyHandedEnemy_SnatchesSugar_AndTakesItToItsOwnNest()
    {
        var sim = CreateDuel(snatchChance: 1f);
        var (red, blue, sugar) = StartScuffleOverSugar(sim);

        RunFor(sim, sim.Settings.ScuffleDuration / 2);
        Assert.Same(sugar, red.CarriedSugar); // nobody lets go mid-scuffle

        RunFor(sim, sim.Settings.ScuffleDuration / 2 + Frame);
        Assert.Null(red.CarriedSugar);
        Assert.Equal(AntState.Searching, red.State);
        Assert.Same(sugar, blue.CarriedSugar);
        Assert.Equal(AntState.ReturningToNest, blue.State);

        RunFor(sim, 60f);
        Assert.Equal([sugar], sim.Colonies[1].Stock);
    }

    [Fact]
    public void Thieves_SnatchMoreOften()
    {
        // 0.5 base chance x 2 thievery = always.
        var sim = CreateDuel(snatchChance: 0.5f, blue: c => c.ThieveryMultiplier = 2f);
        var (_, blue, sugar) = StartScuffleOverSugar(sim);

        RunFor(sim, 1f);

        Assert.Same(sugar, blue.CarriedSugar);
    }

    [Fact]
    public void Thieves_ChaseEnemiesCarryingSugar()
    {
        var sim = CreateDuel(red: c => c.ThieveryMultiplier = 2f, blue: c => c.SpeedMultiplier = 0.3f);
        var red = sim.Ants[0];
        var blue = sim.Ants[1];
        blue.Position = new Vec2(420, 250);
        sim.SpawnSugarAt(blue.Position);
        red.Position = new Vec2(400, 270);
        red.Heading = MathF.PI / 2; // walking away
        sim.Step(Frame);
        Assert.True(blue.IsCarryingSugar);

        bool caught = false;
        for (int i = 0; i < 60 * 5 && !caught; i++)
        {
            sim.Step(Frame);
            caught = red.ScuffleOpponent == blue;
        }

        Assert.True(caught, "the thief should have chased down the carrier");
    }

    [Fact]
    public void NoSnatch_WhenBothAntsAreCarrying()
    {
        var sim = CreateDuel(snatchChance: 1f);
        var red = sim.Ants[0];
        var blue = sim.Ants[1];
        red.Position = new Vec2(400, 250);
        blue.Position = new Vec2(300, 250);
        var redSugar = sim.SpawnSugarAt(red.Position);
        var blueSugar = sim.SpawnSugarAt(blue.Position);
        sim.Step(Frame);

        blue.Position = red.Position + new Vec2(-1, 0);
        sim.Step(Frame);
        Assert.True(red.IsScuffling);
        RunFor(sim, 1f);

        Assert.Same(redSugar, red.CarriedSugar);
        Assert.Same(blueSugar, blue.CarriedSugar);
    }

    // ------------------------------------------------------------------ helpers

    private static void RunFor(AntSimulation sim, float seconds)
    {
        int frames = (int)MathF.Round(seconds / Frame);
        for (int i = 0; i < frames; i++)
            sim.Step(Frame);
    }

    private static void AssertInBounds(AntSimulation sim, Vec2 p)
    {
        Assert.InRange(p.X, 0f, sim.Settings.GridWidth);
        Assert.InRange(p.Y, 0f, sim.Settings.GridHeight);
    }

    private static float WallLength(Wall wall) =>
        wall.Points.Zip(wall.Points.Skip(1), Vec2.Distance).Sum();

    private static float DistanceToNearestWall(AntSimulation sim, Vec2 p)
    {
        float best = float.MaxValue;
        foreach (var wall in sim.Walls)
            for (int i = 0; i < wall.Points.Count - 1; i++)
            {
                var a = wall.Points[i];
                var ab = wall.Points[i + 1] - a;
                float t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / ab.LengthSquared, 0f, 1f);
                best = MathF.Min(best, Vec2.Distance(p, a + ab * t));
            }
        return best;
    }
}
