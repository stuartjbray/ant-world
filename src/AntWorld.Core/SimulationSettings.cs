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

        /// <summary>
        /// Nest centre in grid units. Ants bring sugar back to it and new ants hatch there.
        /// Ignored while <see cref="SimulationSettings.RandomNestPositions"/> is on.
        /// </summary>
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
        public float Aggression { get; set; } = 0.35f;

        /// <summary>
        /// Multiplies how much pheromone these ants lay when carrying sugar home. Stronger trails last
        /// longer and can be smelt further along, so more ants find the sugar. 0 = lays no trail.
        /// </summary>
        public float PheromoneStrength { get; set; } = 1f;

        /// <summary>
        /// 0..1: share of the ants that stay home as guards. Guards circle the nest, never collect sugar,
        /// and attack any enemy that comes near it.
        /// </summary>
        public float GuardFraction { get; set; } = 0.1f;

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
        /// Default: a pheromone test - four colonies of 50 ants, identical except for PheromoneStrength,
        /// from Red (weak) to Purple (strong).
        /// </summary>
        // public List<ColonySettings> Colonies { get; set; } = new List<ColonySettings>
        // {
        //     new ColonySettings { Name = "Red", ColorHex = "#E5484D", NestPosition = new Vec2(150f, 375f), AntCount = 50, PheromoneStrength = 0.25f },
        //     new ColonySettings { Name = "Blue", ColorHex = "#3E7BFA", NestPosition = new Vec2(650f, 375f), AntCount = 50, PheromoneStrength = 0.75f },
        //     new ColonySettings { Name = "Green", ColorHex = "#30A46C", NestPosition = new Vec2(150f, 125f), AntCount = 50, PheromoneStrength = 1.5f },
        //     new ColonySettings { Name = "Purple", ColorHex = "#9B5DE5", NestPosition = new Vec2(650f, 125f), AntCount = 50, PheromoneStrength = 3f },
        // };

        // Previous colony personalities, kept for later:
        // /// <summary>
        // /// The colonies. Ants of different colonies are enemies.
        // /// Default: four colonies of 50 ants (nests placed at random unless RandomNestPositions is off). All of them pick fights (Aggression 0.35);
        // /// Purple far more often.
        // /// </summary>
        public List<ColonySettings> Colonies { get; set; } = new List<ColonySettings>
        {
            // Thieves: snatch sugar from enemies far more often, and spot enemy stores from further away.
            new ColonySettings { Name = "Red", ColorHex = "#E5484D", NestPosition = new Vec2(150f, 375f), AntCount = 50, ThieveryMultiplier = 3f },
            // Fast.
            new ColonySettings { Name = "Blue", ColorHex = "#3E7BFA", NestPosition = new Vec2(650f, 375f), AntCount = 50, SpeedMultiplier = 1.8f },
            // Keen senses.
            new ColonySettings { Name = "Green", ColorHex = "#30A46C", NestPosition = new Vec2(150f, 125f), AntCount = 50, SenseMultiplier = 4.0f },
            // Very aggressive: go looking for fights most of the time, shove and hurt enemies twice as hard.
            new ColonySettings { Name = "Purple", ColorHex = "#9B5DE5", NestPosition = new Vec2(650f, 125f), AntCount = 50, Aggression = 0.6f, PushMultiplier = 1.5f },
        };

        /// <summary>
        /// Nest area per living ant, in square grid units: a nest's area is this x its ant count, so it grows
        /// and shrinks with the colony. Default 2 pi gives radius 10 at 50 ants. Carrying ants deliver once inside.
        /// </summary>
        public float NestAreaPerAnt { get; set; } = 2f * MathF.PI;

        /// <summary>Smallest a nest's radius gets, however few ants it has.</summary>
        public float MinNestRadius { get; set; } = 5f;

        /// <summary>
        /// True: on (re)start ants are scattered at random anywhere in the world (clear of walls).
        /// False: they start inside their nests.
        /// </summary>
        public bool RandomStartPositions { get; set; } = true;

        /// <summary>True: every (re)start places the nests at random, at least NestSpacing apart. False: use NestPosition.</summary>
        public bool RandomNestPositions { get; set; } = true;

        /// <summary>Smallest distance between two randomly placed nests (relaxed if they won't fit).</summary>
        public float NestSpacing { get; set; } = 200f;

        /// <summary>How far outside the nest's edge guards circle.</summary>
        public float GuardOrbitDistance { get; set; } = 15f;

        /// <summary>Guards attack enemies within their sense radius that are no further than this beyond their orbit.</summary>
        public float GuardChaseRange { get; set; } = 40f;

        /// <summary>
        /// When an ant is born or dies, and the colony's share of guards differs from its GuardFraction by more than
        /// this (0..1), one ant changes role: the idle forager nearest the nest becomes a guard, or the guard
        /// furthest from it goes foraging.
        /// </summary>
        public float GuardRoleTolerance { get; set; } = 0.05f;

        // ---- Movement ----

        /// <summary>Ant walking speed in grid units per second.</summary>
        public float AntSpeed { get; set; } = 20f;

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
        public float SenseRadius { get; set; } = 60f;

        /// <summary>Ant body radius, used for bumping into walls.</summary>
        public float AntRadius { get; set; } = 1.5f;

        // ---- Sugar ----

        /// <summary>Sugar cubes scattered on the ground at the start, in clusters (the last may be smaller).</summary>
        public int InitialSugarCount { get; set; } = 80;

        /// <summary>
        /// New sugar stops appearing while this many cubes are lying on the ground; a cluster that would go
        /// over is made smaller.
        /// </summary>
        public int MaxGroundSugar { get; set; } = 100;

        /// <summary>Fewest cubes in a sugar cluster. Each ant carries one cube, so a cluster takes many trips.</summary>
        public int MinSugarClusterSize { get; set; } = 5;

        /// <summary>Most cubes in a sugar cluster.</summary>
        public int MaxSugarClusterSize { get; set; } = 10;

        /// <summary>Minimum seconds between new sugar clusters appearing at random spots.</summary>
        public float MinSugarSpawnInterval { get; set; } = 3f;

        /// <summary>Maximum seconds between new sugar clusters appearing at random spots.</summary>
        public float MaxSugarSpawnInterval { get; set; } = 8f;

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
        public float EncounterRadius { get; set; } = 10f;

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
        public float EncounterCooldown { get; set; } = 1.5f;

        // ---- Pheromones ----

        /// <summary>Edge length of a pheromone grid cell, in grid units.</summary>
        public float PheromoneCellSize { get; set; } = 4f;

        /// <summary>Pheromone an ant lays per second just after picking up sugar. 0 = no trails.</summary>
        public float PheromoneDepositRate { get; set; } = 1f;

        /// <summary>
        /// Seconds over which a carrying ant's trail weakens (e-folding) on its way home. The trail is
        /// therefore strongest at the sugar, so ants climbing it are led to the food rather than to the nest.
        /// Keep it well below PheromoneLifetime: the older (sugar) end has evaporated for longer, which works
        /// against this, and with equal values a trail is flat.
        /// </summary>
        public float PheromoneTrailFade { get; set; } = 45f;

        /// <summary>Seconds for laid pheromone to evaporate (e-folding).</summary>
        public float PheromoneLifetime { get; set; } = 75f;

        /// <summary>How far ahead (in all directions) a searching ant smells for its colony's trail.</summary>
        public float PheromoneSenseDistance { get; set; } = 20f;

        /// <summary>Weakest pheromone an ant notices; weaker cells evaporate to nothing.</summary>
        public float PheromoneThreshold { get; set; } = 0.01f;

        /// <summary>Strongest a single cell can get.</summary>
        public float PheromoneMax { get; set; } = 10f;

        // ---- Health, death and birth ----

        /// <summary>Health a newborn (or restarted) ant has.</summary>
        public float AntMaxHealth { get; set; } = 100f;

        /// <summary>
        /// Health each ant loses at the end of a scuffle, times the opponent colony's PushMultiplier.
        /// An ant at 0 health dies, drops a sugar cube (plus any it was carrying) and fades away.
        /// </summary>
        public float FightDamage { get; set; } = 25f;

        /// <summary>Seconds a dead ant takes to fade away.</summary>
        public float DeadAntFadeTime { get; set; } = 3f;

        /// <summary>
        /// A new ant hatches at a colony's nest each time this many cubes of sugar have decayed there.
        /// 0 = no births.
        /// </summary>
        public int SugarPerNewAnt { get; set; } = 2;

        /// <summary>
        /// How strongly new ground sugar responds to population. The spawn rate is multiplied by
        /// 1 + feedback x (1 - living ants / starting ants), clamped to [0, MaxSugarSpawnBoost]; so fewer ants
        /// means more sugar, and too many means none. This keeps the total steady but does not favour any colony,
        /// so colonies compete and can die out. 0 = no feedback.
        /// </summary>
        public float PopulationFeedback { get; set; } = 4f;

        /// <summary>Upper limit on the sugar spawn rate (and ground sugar cap) multiplier from PopulationFeedback.</summary>
        public float MaxSugarSpawnBoost { get; set; } = 4f;

        /// <summary>
        /// New sugar clusters go at the best of this many random spots: the one furthest from any nest.
        /// 1 = anywhere; higher = sugar further from nests, so ants must travel for it.
        /// </summary>
        public int SugarSpotCandidates { get; set; } = 4;

        // ---- Walls ----

        /// <summary>Number of thin, wiggly, impassable walls placed at random on each (re)start.</summary>
        public int WallCount { get; set; } = 40;

        /// <summary>Shortest wall, in grid units.</summary>
        public float MinWallLength { get; set; } = 50f;

        /// <summary>Longest wall, in grid units.</summary>
        public float MaxWallLength { get; set; } = 100f;

        /// <summary>Wall thickness in grid units.</summary>
        public float WallThickness { get; set; } = 2f;

        /// <summary>How much walls bend: random change in direction per 4-unit segment, in radians.</summary>
        public float WallWiggliness { get; set; } = 0.05f;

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
                Require(colony.PheromoneStrength >= 0f, nameof(ColonySettings.PheromoneStrength), $"of colony '{colony.Name}' cannot be negative");
                Require(colony.GuardFraction >= 0f && colony.GuardFraction <= 1f, nameof(ColonySettings.GuardFraction), $"of colony '{colony.Name}' must be between 0 and 1");
                Require(colony.Aggression >= 0f && colony.Aggression <= 1f, nameof(ColonySettings.Aggression), $"of colony '{colony.Name}' must be between 0 and 1");
            }
            Require(NestAreaPerAnt >= 0f, nameof(NestAreaPerAnt), "cannot be negative");
            Require(MinNestRadius > 0f, nameof(MinNestRadius), "must be positive");
            Require(GuardOrbitDistance >= 0f, nameof(GuardOrbitDistance), "cannot be negative");
            Require(GuardChaseRange >= 0f, nameof(GuardChaseRange), "cannot be negative");
            Require(GuardRoleTolerance >= 0f && GuardRoleTolerance <= 1f, nameof(GuardRoleTolerance), "must be between 0 and 1");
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
            Require(MinSugarClusterSize >= 1, nameof(MinSugarClusterSize), "must be at least 1");
            Require(MaxSugarClusterSize >= MinSugarClusterSize, nameof(MaxSugarClusterSize), "must be >= MinSugarClusterSize");
            Require(PheromoneCellSize > 0f, nameof(PheromoneCellSize), "must be positive");
            Require(PheromoneDepositRate >= 0f, nameof(PheromoneDepositRate), "cannot be negative");
            Require(PheromoneTrailFade > 0f, nameof(PheromoneTrailFade), "must be positive");
            Require(PheromoneLifetime > 0f, nameof(PheromoneLifetime), "must be positive");
            Require(PheromoneLifetime > PheromoneTrailFade, nameof(PheromoneLifetime), "must be greater than PheromoneTrailFade, or trails point at the nest instead of the sugar");
            Require(PheromoneSenseDistance > 0f, nameof(PheromoneSenseDistance), "must be positive");
            Require(PheromoneThreshold > 0f, nameof(PheromoneThreshold), "must be positive");
            Require(PheromoneMax > 0f, nameof(PheromoneMax), "must be positive");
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
            Require(AntMaxHealth > 0f, nameof(AntMaxHealth), "must be positive");
            Require(FightDamage >= 0f, nameof(FightDamage), "cannot be negative");
            Require(DeadAntFadeTime >= 0f, nameof(DeadAntFadeTime), "cannot be negative");
            Require(SugarPerNewAnt >= 0, nameof(SugarPerNewAnt), "cannot be negative");
            Require(PopulationFeedback >= 0f, nameof(PopulationFeedback), "cannot be negative");
            Require(MaxSugarSpawnBoost >= 1f, nameof(MaxSugarSpawnBoost), "must be at least 1");
            Require(SugarSpotCandidates >= 1, nameof(SugarSpotCandidates), "must be at least 1");
            Require(NestSpacing >= 0f, nameof(NestSpacing), "cannot be negative");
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
