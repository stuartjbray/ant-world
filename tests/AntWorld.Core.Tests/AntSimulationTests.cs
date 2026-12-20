using AntWorld.Core;

namespace AntWorld.Core.Tests;

public class AntSimulationTests
{
    private const float Frame = 1f / 60f;

    private static AntSimulation Create(int? seed = 1234) =>
        new(new SimulationSettings { Seed = seed });

    /// <summary>
    /// Red (nest at 100,250) and Blue (nest at 700,250) with a few ants starting at their nests, and no clumsiness,
    /// aggression, walls or sugar unless asked: for precise scenario tests.
    /// </summary>
    private static AntSimulation CreateDuel(int redAnts = 1, int blueAnts = 1, float snatchChance = 0.5f,
        Action<ColonySettings>? red = null, Action<ColonySettings>? blue = null, Action<SimulationSettings>? tweak = null)
    {
        var redSettings = new ColonySettings { Name = "Red", ColorHex = "#FF0000", NestPosition = new Vec2(100, 250), AntCount = redAnts, Aggression = 0f };
        var blueSettings = new ColonySettings { Name = "Blue", ColorHex = "#0000FF", NestPosition = new Vec2(700, 250), AntCount = blueAnts, Aggression = 0f };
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
            RandomStartPositions = false,
            RandomNestPositions = false,
            Colonies = [redSettings, blueSettings],
            // Pinned values the scenarios were written for, independent of the tuned defaults.
            AntSpeed = 10f, SenseRadius = 30f, EncounterRadius = 5f, WallThickness = 2f,
            PheromoneTrailFade = 15f, PheromoneLifetime = 60f, PheromoneSenseDistance = 10f, PheromoneMax = 5f,
            SugarPerNewAnt = 5,
        };
        tweak?.Invoke(settings);
        return new AntSimulation(settings);
    }

    // ------------------------------------------------------------------ setup

    [Fact]
    public void Defaults_FourColoniesOf50_On800x500_ScatteredAtRandom()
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
            AssertInBounds(sim, a.Position);
            Assert.True(DistanceToNearestWall(sim, a.Position) > sim.Settings.WallThickness / 2 + sim.Settings.AntRadius);
            Assert.Equal(AntState.Searching, a.State);
            Assert.False(a.IsCarryingSugar);
            Assert.False(a.IsScuffling);
        });
        Assert.All(sim.Colonies, c => Assert.Equal(0, c.StockCount));
        Assert.All(sim.Colonies, c => Assert.Equal(10f, c.NestRadius, 1e-3f));

        // Scattered, not huddled at the nests: every colony has ants in every quarter of the world.
        Assert.All(sim.Colonies, c =>
        {
            var quarters = c.Ants.Select(a => (a.Position.X > 400, a.Position.Y > 250)).Distinct().Count();
            Assert.Equal(4, quarters);
        });
    }

    [Fact]
    public void AntsCanStartAtTheirNests()
    {
        var sim = new AntSimulation(new SimulationSettings { Seed = 1, RandomStartPositions = false });
        Assert.All(sim.Ants, a => Assert.True(Vec2.Distance(a.Position, a.Colony.NestPosition) <= a.Colony.NestRadius + 1e-3f));
    }

    [Fact]
    public void Defaults_ColonyPersonalities()
    {
        var sim = Create();
        var (red, blue, green, purple) = (sim.Colonies[0], sim.Colonies[1], sim.Colonies[2], sim.Colonies[3]);

        float speed = sim.Settings.AntSpeed, sense = sim.Settings.SenseRadius;

        Assert.True(red.ThieveryMultiplier > 1f);
        Assert.All(blue.Ants, a => Assert.Equal(speed * 1.4f, a.Speed, 1e-3f));
        Assert.All(red.Ants, a => Assert.Equal(speed, a.Speed, 1e-4f));
        Assert.All(green.Ants, a => Assert.Equal(sense * green.SenseMultiplier, a.SenseRadius, 1e-3f));
        Assert.True(green.SenseMultiplier > 1f);
        Assert.All(red.Ants, a => Assert.Equal(sense, a.SenseRadius, 1e-4f));
        Assert.True(purple.PushMultiplier > 1f);
        Assert.All(new[] { red, blue, green }, c => Assert.InRange(c.Aggression, 0.01f, purple.Aggression - 0.01f));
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
    public void Defaults_UpToThirtyLongWigglyWalls_ClearOfNestsAndEachOther()
    {
        foreach (int seed in new[] { 1, 2, 3, 4, 5 })
        {
            var sim = Create(seed);

            Assert.InRange(sim.Walls.Count, sim.Settings.WallCount * 3 / 4, sim.Settings.WallCount); // long walls don't always all fit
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
        Assert.Equal(new SimulationSettings().AntSpeed, sim.Settings.AntSpeed);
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
            Assert.Equal(sim.Settings.AntMaxHealth, a.Health);
        });
        Assert.Equal(sim.Settings.InitialSugarCount, sim.Sugar.Count);
        Assert.All(sim.Colonies, c => Assert.Equal(0f, CountPheromone(c.Pheromones)));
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
    public void SugarClusters_AppearGradually_UntilTheGroundCapIsReached()
    {
        var sim = new AntSimulation(new SimulationSettings
        {
            Seed = 1, InitialSugarCount = 0, MaxGroundSugar = 30,
            MinSugarSpawnInterval = 3f, MaxSugarSpawnInterval = 5f,
            Colonies = [new ColonySettings { NestPosition = new Vec2(400, 250), AntCount = 0 }],
        });
        Assert.Empty(sim.Sugar);

        RunFor(sim, 10f);
        Assert.InRange(sim.GroundSugarCount, 10, 29); // 2 or 3 clusters of 5..10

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
        // No trails: otherwise the robbed ant follows its own fresh trail, meets the thief again and steals it back.
        var sim = CreateDuel(snatchChance: 1f, tweak: s => s.PheromoneDepositRate = 0f);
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

    // ------------------------------------------------------------------ health, death and birth

    /// <summary>Puts the duel's red and blue ants face to face and lets them fight it out.</summary>
    private static void Fight(AntSimulation sim, Ant red, Ant blue)
    {
        red.Position = new Vec2(399, 250);
        blue.Position = new Vec2(401, 250);
        sim.Step(Frame);
        Assert.True(red.IsScuffling);
        RunFor(sim, sim.Settings.ScuffleDuration + Frame);
    }

    [Fact]
    public void Fights_CostBothAntsHealth_ScaledByTheOpponentsPush()
    {
        var sim = CreateDuel(blue: c => c.PushMultiplier = 2f);
        var (red, blue) = (sim.Ants[0], sim.Ants[1]);
        Assert.Equal(100f, red.Health);

        Fight(sim, red, blue);

        Assert.Equal(100f - 2f * sim.Settings.FightDamage, red.Health, 1e-3f);
        Assert.Equal(100f - sim.Settings.FightDamage, blue.Health, 1e-3f);
        Assert.True(red.IsAlive && blue.IsAlive);
    }

    [Fact]
    public void AntOutOfHealth_Dies_DropsASugar_FadesAway_AndItsObjectIsReusedForANewborn()
    {
        var sim = CreateDuel();
        var (red, blue) = (sim.Ants[0], sim.Ants[1]);
        var redColony = red.Colony;
        red.Health = 10f;

        Fight(sim, red, blue);

        Assert.False(red.IsAlive);
        Assert.False(red.IsScuffling);
        Assert.False(blue.IsScuffling);
        Assert.True(blue.IsAlive);
        Assert.Equal(0, redColony.LivingAntCount);
        Assert.Equal(1, sim.LivingAntCount);
        var dropped = Assert.Single(sim.Sugar);
        Assert.True(dropped.IsOnGround);
        Assert.True(Vec2.Distance(dropped.Position, red.Position) < 0.01f);

        // Lies still, fading, ignored by enemies.
        var body = red.Position;
        blue.Position = body + new Vec2(1, 0);
        RunFor(sim, sim.Settings.EncounterCooldown + 0.1f);
        Assert.Equal(body, red.Position);
        Assert.False(blue.IsScuffling);
        Assert.InRange(red.Visibility, 0.01f, 0.99f);
        Assert.Contains(red, redColony.Ants);

        RunFor(sim, sim.Settings.DeadAntFadeTime);
        Assert.True(red.IsGone);
        Assert.DoesNotContain(red, redColony.Ants);

        var newborn = sim.HatchAnt(redColony);
        Assert.Same(red, newborn);
        Assert.True(newborn.IsAlive);
        Assert.Equal(sim.Settings.AntMaxHealth, newborn.Health);
        Assert.Equal(1f, newborn.Visibility);
        Assert.Equal(2, sim.Ants.Count);
    }

    [Fact]
    public void AntDyingWhileCarrying_DropsItsCargoAndABodySugar()
    {
        var sim = CreateDuel(snatchChance: 0f);
        var (red, blue) = (sim.Ants[0], sim.Ants[1]);
        var cargo = sim.SpawnSugarAt(red.Position);
        sim.Step(Frame);
        Assert.Same(cargo, red.CarriedSugar);
        red.Health = 1f;

        Fight(sim, red, blue);

        Assert.False(red.IsAlive);
        Assert.Null(red.CarriedSugar);
        Assert.True(cargo.IsOnGround);
        Assert.Equal(2, sim.GroundSugarCount);
    }

    [Fact]
    public void ANewAntHatches_EachTimeFiveCubesDecayAtTheNest()
    {
        var sim = CreateDuel(redAnts: 0, blueAnts: 0, tweak: s => s.StoredSugarLifetime = 10f);
        var red = sim.Colonies[0];
        void Store(int count)
        {
            for (int i = 0; i < count; i++)
                sim.StoreInNest(red, sim.SpawnSugarAt(Vec2.Zero), red.NestPosition + new Vec2(i * 5, 0));
        }

        Store(4);
        RunFor(sim, 10.1f);
        Assert.Equal(0, red.LivingAntCount);
        Assert.Equal(4, red.DecayedSinceLastBirth);

        Store(1);
        RunFor(sim, 10.1f);
        var ant = Assert.Single(sim.Ants);
        Assert.Same(red, ant.Colony);
        Assert.True(ant.IsAlive);
        Assert.True(Vec2.Distance(ant.Position, red.NestPosition) <= red.NestRadius + 2f);
        Assert.Equal(0, red.DecayedSinceLastBirth);

        Store(10);
        RunFor(sim, 10.1f);
        Assert.Equal(3, red.LivingAntCount);
    }

    [Fact]
    public void SugarSpawnRate_RisesWhenAntsAreScarce_AndStopsWhenThereAreTooMany()
    {
        var sim = Create();
        Assert.Equal(1f, sim.SugarSpawnBoost);

        foreach (var ant in sim.Ants.Take(50)) sim.Kill(ant);
        Assert.Equal(150, sim.LivingAntCount);
        Assert.Equal(2f, sim.SugarSpawnBoost, 1e-3f);

        for (int i = 0; i < 100; i++) sim.HatchAnt(sim.Colonies[1]);
        Assert.Equal(250, sim.LivingAntCount);
        Assert.Equal(0f, sim.SugarSpawnBoost);

        int ground = sim.GroundSugarCount;
        RunFor(sim, 3f);
        Assert.True(sim.GroundSugarCount <= ground, "no new sugar should appear while overpopulated");
    }

    [Fact]
    public void Restart_BringsBackTheStartingPopulation()
    {
        var sim = Create();
        foreach (var ant in sim.Ants.Take(30)) sim.Kill(ant);
        for (int i = 0; i < 10; i++) sim.HatchAnt(sim.Colonies[3]);
        Assert.Equal(210, sim.Ants.Count);

        sim.Restart();

        Assert.All(sim.Colonies, c => Assert.Equal(50, c.LivingAntCount));
        Assert.All(sim.Colonies, c => Assert.Equal(50, c.Ants.Count));
        Assert.All(sim.Ants.Take(200), a => Assert.True(a.IsAlive && a.Health == sim.Settings.AntMaxHealth));
        Assert.All(sim.Ants.Skip(200), a => Assert.True(a.IsGone));
        Assert.Equal(new[] { 0, 1, 2, 3 }, sim.Ants.Take(200).Select(a => a.Colony.Id).Distinct());
    }

    [Fact]
    public void NestArea_IsProportionalToTheLivingAntCount()
    {
        var sim = Create();
        var red = sim.Colonies[0];
        float areaPerAnt = sim.Settings.NestAreaPerAnt;
        Assert.Equal(50 * areaPerAnt, MathF.PI * red.NestRadius * red.NestRadius, 0.01f);

        foreach (var ant in red.Ants.Take(25).ToArray()) sim.Kill(ant);
        Assert.Equal(25 * areaPerAnt, MathF.PI * red.NestRadius * red.NestRadius, 0.01f);

        for (int i = 0; i < 75; i++) sim.HatchAnt(red);
        Assert.Equal(100 * areaPerAnt, MathF.PI * red.NestRadius * red.NestRadius, 0.01f);

        foreach (var ant in red.Ants.Where(a => a.IsAlive).ToArray()) sim.Kill(ant);
        Assert.Equal(sim.Settings.MinNestRadius, red.NestRadius);
    }

    // ------------------------------------------------------------------ sugar clusters and pheromones

    [Fact]
    public void Sugar_AppearsInClustersOfFiveToTen()
    {
        var sim = Create();
        float spacing = sim.Settings.SugarCubeSize + sim.Settings.SugarGap;

        // Group cubes that are within a few cube widths of each other.
        var groups = new List<List<Sugar>>();
        foreach (var cube in sim.Sugar)
        {
            var near = groups.Where(g => g.Any(o => Vec2.Distance(o.Position, cube.Position) < spacing * 4f)).ToList();
            var merged = near.SelectMany(g => g).Append(cube).ToList();
            groups.RemoveAll(near.Contains);
            groups.Add(merged);
        }

        Assert.All(groups, g => Assert.True(g.Count >= 2, "no cube should be on its own"));
        Assert.True(groups.Average(g => g.Count) >= 5.0); // clusters favour the same far-from-nest areas, so some merge
        Assert.All(sim.Sugar, a => Assert.All(sim.Sugar.Where(b => b != a), b =>
            Assert.True(MathF.Abs(a.Position.X - b.Position.X) >= spacing - 1e-3f ||
                        MathF.Abs(a.Position.Y - b.Position.Y) >= spacing - 1e-3f, "cubes should not overlap")));
    }

    [Fact]
    public void SpawnSugarCluster_PlacesFiveToTenCubes_OrFewerIfCapped()
    {
        var sim = CreateDuel(redAnts: 0, blueAnts: 0);
        int placed = sim.SpawnSugarCluster(new Vec2(400, 250));
        Assert.InRange(placed, 5, 10);
        Assert.All(sim.Sugar, s => Assert.True(Vec2.Distance(s.Position, new Vec2(400, 250)) < 20f));

        Assert.Equal(3, sim.SpawnSugarCluster(new Vec2(200, 100), maxCubes: 3));
    }

    [Fact]
    public void CarryingAnt_LaysATrailInItsColour_StrongestWhereItFoundTheSugar()
    {
        var sim = CreateDuel(blueAnts: 0);
        var ant = sim.Ants[0];
        var red = ant.Colony;
        ant.Position = new Vec2(300, 250);
        sim.SpawnSugarAt(ant.Position);
        sim.Step(Frame);
        Assert.True(ant.IsCarryingSugar);

        RunFor(sim, 15f); // walking home along y = 250
        Assert.True(ant.IsCarryingSugar);

        var map = red.Pheromones;
        float nearSugar = map.Sample(new Vec2(296, 250));
        float halfway = map.Sample(ant.Position + new Vec2(4, 0));
        Assert.True(nearSugar > 0f);
        Assert.True(halfway > 0f);
        Assert.True(nearSugar > halfway * 1.5f, $"trail should be stronger at the sugar: {nearSugar} vs {halfway}");
        Assert.Equal(0f, CountPheromone(sim.Colonies[1].Pheromones));
        Assert.Equal(0f, map.Sample(new Vec2(300, 300))); // only where it walked

        // It evaporates.
        float before = CountPheromone(map);
        ant.Position = new Vec2(100, 250); // deliver, so it stops laying
        RunFor(sim, sim.Settings.PheromoneLifetime);
        Assert.True(CountPheromone(map) < before * 0.5f);
    }

    [Fact]
    public void SearchingAnts_FollowTheirOwnTrail_TowardTheSugar_ButNotAnEnemysTrail()
    {
        // A red ant carries sugar from (500,250) home to (100,250), laying a trail.
        var sim = CreateDuel(redAnts: 2, blueAnts: 1, tweak: s => s.EncounterRadius = 0f);
        var (layer, follower, blue) = (sim.Ants[0], sim.Ants[1], sim.Ants[2]);
        layer.Position = new Vec2(500, 250);
        sim.SpawnSugarAt(layer.Position);
        follower.Position = new Vec2(300, 400);
        blue.Position = new Vec2(700, 400);
        sim.Step(Frame);
        RunFor(sim, 20f);
        Assert.True(layer.IsCarryingSugar);

        // Put a red and a blue ant on the trail, facing home: red turns around and follows it out to the sugar end.
        follower.Position = new Vec2(340, 250);
        follower.Heading = MathF.PI;
        blue.Position = new Vec2(360, 250);
        blue.Heading = MathF.PI;
        sim.Step(Frame);
        Assert.True(follower.IsFollowingTrail);
        Assert.False(blue.IsFollowingTrail);

        RunFor(sim, 12f);
        Assert.True(follower.Position.X > 390f, $"red follower should have climbed the trail, at {follower.Position}");
        Assert.True(MathF.Abs(follower.Position.Y - 250f) < 20f, $"and stayed on it, at {follower.Position}");
    }

    [Fact]
    public void AntsLeaveAStaleTrailAlone_OnceItLedNowhere()
    {
        var sim = CreateDuel(redAnts: 2, blueAnts: 0);
        var (layer, follower) = (sim.Ants[0], sim.Ants[1]);
        layer.Position = new Vec2(500, 250);
        sim.SpawnSugarAt(layer.Position); // the only cube: the trail leads to an empty spot
        follower.Position = new Vec2(300, 450);
        sim.Step(Frame);
        RunFor(sim, 20f);

        follower.Position = new Vec2(360, 250);
        follower.Heading = 0f;
        bool followed = false, gaveUp = false;
        for (int i = 0; i < 60 * 30 && !gaveUp; i++)
        {
            sim.Step(Frame);
            followed |= follower.IsFollowingTrail;
            gaveUp = followed && follower.TrailIgnoreTime > 0f;
        }
        Assert.True(gaveUp, "should give up on the trail at its empty end");

        RunFor(sim, 5f);
        Assert.False(follower.IsFollowingTrail);
    }

    private static float CountPheromone(PheromoneMap map)
    {
        float total = 0f;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                total += map[x, y];
        return total;
    }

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
