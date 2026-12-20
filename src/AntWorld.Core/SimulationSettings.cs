using System;
using System.Collections.Generic;
using System.Linq;

namespace AntWorld.Core
{
    /// <summary>Configuration for one colony.</summary>
    public sealed class ColonySettings
    {
        public string Name { get; set; } = "Colony";

        /// <summary>Display colour as "#RRGGBB".</summary>
        public string ColorHex { get; set; } = "#FFFFFF";

        /// <summary>Nest centre in grid units. Ants start around it and bring sugar back to it.</summary>
        public Vec2 NestPosition { get; set; }

        public int AntCount { get; set; } = 50;

        // ---- Personality (1 = normal) ----

        /// <summary>Multiplies the ants' walking speed.</summary>
        public float SpeedMultiplier { get; set; } = 1f;

        /// <summary>Multiplies how far the ants notice sugar and enemies.</summary>
        public float SenseMultiplier { get; set; } = 1f;

        /// <summary>
        /// Multiplies the chance of snatching sugar from an enemy ant in a scuffle, and how far away the ants
        /// notice sugar stored at enemy nests.
        /// </summary>
        public float ThieveryMultiplier { get; set; } = 1f;

        /// <summary>Multiplies how hard these ants shove enemies in a scuffle.</summary>
        public float PushMultiplier { get; set; } = 1f;

        /// <summary>
        /// 0..1: chance, each time an ant picks a new wander direction, that it goes looking for a fight
        /// and heads for any enemy it can sense. 0 = never seeks fights.
        /// </summary>
        public float Aggression { get; set; } = 0f;

        public ColonySettings Clone() => (ColonySettings)MemberwiseClone();
    }

    /// <summary>
    /// Configuration for an <see cref="AntSimulation"/>. The simulation takes a copy on construction,
    /// so changing this object afterwards has no effect on an existing simulation.
    /// </summary>
    public sealed class SimulationSettings
    {
        // ---- World ----

        /// <summary>Width of the world in grid units.</summary>
        public int GridWidth { get; set; } = 800;

        /// <summary>Height of the world in grid units.</summary>
        public int GridHeight { get; set; } = 500;

        /// <summary>
        /// The colonies. Ants of different colonies are enemies.
        /// Default: four colonies of 50 ants, one near each corner.
        /// </summary>
        public List<ColonySettings> Colonies { get; set; } = new List<ColonySettings>
        {
            // Thieves: snatch sugar from enemies far more often, and spot enemy stores from further away.
            new ColonySettings { Name = "Red", ColorHex = "#E5484D", NestPosition = new Vec2(150f, 375f), AntCount = 50, ThieveryMultiplier = 2f },
            // Fast.
            new ColonySettings { Name = "Blue", ColorHex = "#3E7BFA", NestPosition = new Vec2(650f, 375f), AntCount = 50, SpeedMultiplier = 1.4f },
            // Keen senses.
            new ColonySettings { Name = "Green", ColorHex = "#30A46C", NestPosition = new Vec2(150f, 125f), AntCount = 50, SenseMultiplier = 1.6f },
            // Aggressive: go looking for fights and shove enemies twice as hard.
            new ColonySettings { Name = "Purple", ColorHex = "#9B5DE5", NestPosition = new Vec2(650f, 125f), AntCount = 50, Aggression = 0.5f, PushMultiplier = 2f },
        };

        /// <summary>Radius of each nest in grid units. Carrying ants deliver once inside it.</summary>
        public float NestRadius { get; set; } = 10f;

        // ---- Movement ----

        /// <summary>Ant walking speed in grid units per second.</summary>
        public float AntSpeed { get; set; } = 10f;

        /// <summary>Minimum seconds between random direction changes while searching.</summary>
        public float MinDirectionChangeInterval { get; set; } = 4f;

        /// <summary>Maximum seconds between random direction changes while searching.</summary>
        public float MaxDirectionChangeInterval { get; set; } = 8f;

        /// <summary>
        /// How much an ant's heading wobbles randomly, in radians per sqrt(second).
        /// 0 = walks perfectly straight; higher = more stumbling.
        /// </summary>
        public float Clumsiness { get; set; } = 0.7f;

        /// <summary>Maximum turning speed when steering toward sugar or home, in radians per second.</summary>
        public float TurnRate { get; set; } = 6f;

        /// <summary>How far away an ant notices sugar and enemies (before colony multipliers).</summary>
        public float SenseRadius { get; set; } = 30f;

        /// <summary>Ant body radius, used for bumping into walls.</summary>
        public float AntRadius { get; set; } = 1.5f;

        // ---- Sugar ----

        /// <summary>Sugar cubes scattered on the ground at the start.</summary>
        public int InitialSugarCount { get; set; } = 80;

        /// <summary>New sugar stops appearing while this many cubes are lying on the ground.</summary>
        public int MaxGroundSugar { get; set; } = 100;

        /// <summary>Minimum seconds between new sugar cubes appearing at random spots.</summary>
        public float MinSugarSpawnInterval { get; set; } = 0.3f;

        /// <summary>Maximum seconds between new sugar cubes appearing at random spots.</summary>
        public float MaxSugarSpawnInterval { get; set; } = 1.2f;

        /// <summary>Edge length of a sugar cube in grid units.</summary>
        public float SugarCubeSize { get; set; } = 3f;

        /// <summary>Minimum gap between cubes stored at a nest.</summary>
        public float SugarGap { get; set; } = 1f;

        /// <summary>
        /// Seconds for sugar stored at a nest to decay completely (fresh white to black) and disappear,
        /// making room for new sugar. 0 = stored sugar never decays.
        /// </summary>
        public float StoredSugarLifetime { get; set; } = 120f;

        /// <summary>How close an ant must get to a sugar cube to pick it up.</summary>
        public float PickupRadius { get; set; } = 2f;

        // ---- Enemy encounters ----

        /// <summary>Enemy ants closer than this start a scuffle.</summary>
        public float EncounterRadius { get; set; } = 5f;

        /// <summary>Speed (units/s) of the shove ants give each other. It decays quickly.</summary>
        public float PushStrength { get; set; } = 15f;

        /// <summary>How quickly a shove decays, per second.</summary>
        public float PushDamping { get; set; } = 6f;

        /// <summary>Seconds two enemies push each other before wandering off.</summary>
        public float ScuffleDuration { get; set; } = 0.8f;

        /// <summary>
        /// When a scuffle ends and only one of the two ants is carrying sugar, the chance (0..1) that
        /// the empty-handed ant snatches it and takes it home (before the thief colony's ThieveryMultiplier).
        /// </summary>
        public float SugarSnatchChance { get; set; } = 0.4f;

        /// <summary>Seconds after a scuffle during which an ant ignores enemies.</summary>
        public float EncounterCooldown { get; set; } = 2.5f;

        // ---- Walls ----

        /// <summary>Number of thin, wiggly, impassable walls placed at random on each (re)start.</summary>
        public int WallCount { get; set; } = 10;

        /// <summary>Shortest wall, in grid units.</summary>
        public float MinWallLength { get; set; } = 40f;

        /// <summary>Longest wall, in grid units.</summary>
        public float MaxWallLength { get; set; } = 140f;

        /// <summary>Wall thickness in grid units.</summary>
        public float WallThickness { get; set; } = 2f;

        /// <summary>How much walls bend: random change in direction per 4-unit segment, in radians.</summary>
        public float WallWiggliness { get; set; } = 0.2f;

        /// <summary>Walls are kept at least this far from every nest centre.</summary>
        public float WallNestClearance { get; set; } = 50f;

        // ---- Simulation ----

        /// <summary>
        /// Internal fixed step in seconds. Update(deltaTime) runs as many of these as fit, so results don't
        /// depend on frame rate.
        /// </summary>
        public float FixedTimeStep { get; set; } = 1f / 60f;

        /// <summary>
        /// Optional RNG seed. When set, every Restart reproduces the exact same run.
        /// When null, each Restart produces a new random layout.
        /// </summary>
        public int? Seed { get; set; }

        /// <summary>Deep copy (colonies included).</summary>
        public SimulationSettings Clone()
        {
            var copy = (SimulationSettings)MemberwiseClone();
            copy.Colonies = Colonies.Select(c => c.Clone()).ToList();
            return copy;
        }

        /// <summary>Throws <see cref="ArgumentException"/> if any value is invalid.</summary>
        public void Validate()
        {
            Require(GridWidth > 0, nameof(GridWidth), "must be positive");
            Require(GridHeight > 0, nameof(GridHeight), "must be positive");
            Require(Colonies != null, nameof(Colonies), "cannot be null");
            foreach (var colony in Colonies!)
            {
                Require(colony != null, nameof(Colonies), "cannot contain null");
                Require(colony!.AntCount >= 0, nameof(ColonySettings.AntCount), $"of colony '{colony.Name}' cannot be negative");
                Require(colony.NestPosition.X >= 0 && colony.NestPosition.X <= GridWidth &&
                        colony.NestPosition.Y >= 0 && colony.NestPosition.Y <= GridHeight,
                    nameof(ColonySettings.NestPosition), $"of colony '{colony.Name}' must be inside the grid");
                Require(colony.SpeedMultiplier >= 0f, nameof(ColonySettings.SpeedMultiplier), $"of colony '{colony.Name}' cannot be negative");
                Require(colony.SenseMultiplier >= 0f, nameof(ColonySettings.SenseMultiplier), $"of colony '{colony.Name}' cannot be negative");
                Require(colony.ThieveryMultiplier >= 0f, nameof(ColonySettings.ThieveryMultiplier), $"of colony '{colony.Name}' cannot be negative");
                Require(colony.PushMultiplier >= 0f, nameof(ColonySettings.PushMultiplier), $"of colony '{colony.Name}' cannot be negative");
                Require(colony.Aggression >= 0f && colony.Aggression <= 1f, nameof(ColonySettings.Aggression), $"of colony '{colony.Name}' must be between 0 and 1");
            }
            Require(NestRadius > 0f, nameof(NestRadius), "must be positive");
            Require(AntSpeed >= 0f, nameof(AntSpeed), "cannot be negative");
            Require(MinDirectionChangeInterval > 0f, nameof(MinDirectionChangeInterval), "must be positive");
            Require(MaxDirectionChangeInterval >= MinDirectionChangeInterval, nameof(MaxDirectionChangeInterval),
                "must be >= MinDirectionChangeInterval");
            Require(Clumsiness >= 0f, nameof(Clumsiness), "cannot be negative");
            Require(TurnRate > 0f, nameof(TurnRate), "must be positive");
            Require(InitialSugarCount >= 0, nameof(InitialSugarCount), "cannot be negative");
            Require(MaxGroundSugar >= 0, nameof(MaxGroundSugar), "cannot be negative");
            Require(MinSugarSpawnInterval > 0f, nameof(MinSugarSpawnInterval), "must be positive");
            Require(MaxSugarSpawnInterval >= MinSugarSpawnInterval, nameof(MaxSugarSpawnInterval),
                "must be >= MinSugarSpawnInterval");
            Require(SugarCubeSize > 0f, nameof(SugarCubeSize), "must be positive");
            Require(SugarGap >= 0f, nameof(SugarGap), "cannot be negative");
            Require(StoredSugarLifetime >= 0f, nameof(StoredSugarLifetime), "cannot be negative");
            Require(SenseRadius >= 0f, nameof(SenseRadius), "cannot be negative");
            Require(AntRadius >= 0f, nameof(AntRadius), "cannot be negative");
            Require(PickupRadius > 0f, nameof(PickupRadius), "must be positive");
            Require(EncounterRadius >= 0f, nameof(EncounterRadius), "cannot be negative");
            Require(PushStrength >= 0f, nameof(PushStrength), "cannot be negative");
            Require(PushDamping >= 0f, nameof(PushDamping), "cannot be negative");
            Require(ScuffleDuration > 0f, nameof(ScuffleDuration), "must be positive");
            Require(SugarSnatchChance >= 0f && SugarSnatchChance <= 1f, nameof(SugarSnatchChance), "must be between 0 and 1");
            Require(EncounterCooldown >= 0f, nameof(EncounterCooldown), "cannot be negative");
            Require(WallCount >= 0, nameof(WallCount), "cannot be negative");
            Require(MinWallLength > 0f, nameof(MinWallLength), "must be positive");
            Require(MaxWallLength >= MinWallLength, nameof(MaxWallLength), "must be >= MinWallLength");
            Require(WallThickness > 0f, nameof(WallThickness), "must be positive");
            Require(WallWiggliness >= 0f, nameof(WallWiggliness), "cannot be negative");
            Require(WallNestClearance >= 0f, nameof(WallNestClearance), "cannot be negative");
            Require(FixedTimeStep > 0f, nameof(FixedTimeStep), "must be positive");
        }

        private static void Require(bool condition, string name, string message)
        {
            if (!condition) throw new ArgumentException($"{name} {message}.", name);
        }
    }
}
