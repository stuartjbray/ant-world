using System;
using System.Collections.Generic;

namespace AntWorld.Core
{
    /// <summary>
    /// Owns the colonies, ants, sugar and walls and advances them over time. Engine-agnostic: call
    /// <see cref="Update"/> once per frame with the frame's delta time (e.g. Unity's Time.deltaTime)
    /// and read <see cref="Ants"/>, <see cref="Sugar"/>, <see cref="Colonies"/> and <see cref="Walls"/> to render.
    ///
    /// Behaviour per ant:
    ///  - Searching: wanders, picking a new random direction every few seconds. Notices sugar within its
    ///    SenseRadius - on the ground, or stored at an enemy nest - and stumbles toward it; picks it up on contact.
    ///    Smelling its own colony's pheromone trail, it follows the trail toward its stronger (sugar) end.
    ///    Aggressive colonies sometimes go looking for a fight instead and head for the nearest enemy.
    ///  - ReturningToNest: stumbles home laying a pheromone trail in its colony's colour (strongest at the sugar,
    ///    weakening on the way), and drops the cube at the free spot nearest to itself, then heads out again.
    ///  - Meeting an enemy: both ants stop, lean in and shove each other for a moment, then walk off
    ///    roughly away from each other and ignore enemies for a short cooldown. If only one of them was
    ///    carrying sugar, the other may snatch it and take it home instead. Each fight costs both ants health;
    ///    an ant that runs out dies, drops a sugar cube (and any it carried) and fades away.
    ///  - Walls: ants can't pass through. On bumping into one they follow it for a moment, then try again.
    /// Clumsiness comes from a random wobble on the heading plus a limited turn rate.
    /// New sugar appears in clusters of several cubes, preferring spots far from the nests, while fewer than
    /// MaxGroundSugar cubes are on the ground. Nests are placed at random and grow and shrink with their colony.
    /// Sugar stored at a nest slowly decays and disappears, making room for more. Every SugarPerNewAnt cubes
    /// that decay at a nest hatch a new ant there. New ground sugar appears faster when ants are scarce, slower
    /// (or not at all) when there are too many. That keeps the total steady but favours no colony, so a colony can die out.
    /// </summary>
    public sealed class AntSimulation
    {
        private const float TwoPi = MathF.PI * 2f;
        private const float ScuffleLeanFactor = 0.5f;   // fraction of walking speed used to lean into the opponent
        private const float ShovesPerSecond = 4f;       // average extra shoves during a scuffle
        private const float WanderOffSpread = 0.8f;     // radians either side of "directly away" after a scuffle
        private const float TurnAroundSpread = 0.6f;    // radians either side of "back the way I came" after delivery
        private const float EdgeMargin = 2f;            // keep spawned sugar this far from the world edges
        private const float MinWallFollowTime = 1f;     // seconds an ant follows a wall after bumping into it...
        private const float MaxWallFollowTime = 2.5f;   // ...before heading for its target again
        private const float WallStreakWindow = 3f;      // hitting a wall again within this many seconds of the last
                                                        // detour keeps the same side and follows it for longer
        private const int MaxWallStreak = 6;
        private const float ReturningWallFollowLimit = 30f; // carrying ants follow until home is clear; this is a safety cap
        private const float WallTouchMargin = 2f;   // a wall-following ant within this much of touching still counts as on the wall, and lines up with it
        private const float WallLostDistance = 2f;  // a wall-following ant stops once it has walked this far without touching the wall
        private const float WallExitDot = 0.2f;
        private const float WallEndOvershoot = 8f;
        private const float SenseInterval = 0.1f; // seconds between a trail-less ant's sniffs all round for a trail (staggered across ants)
        private const float TrailProgressTime = 4f;      // an ant following a trail that hasn't got this many seconds...
        private const float TrailProgressDistance = 20f; // ...this far from where it was is circling: it gets bored  // how far a carrying ant walks on past a wall end before turning home, so it clears the tip     // a carrying ant leaves the wall once home is this far on the open side of it
        private const float WallSegmentLength = 4f;     // walls are built from segments this long
        private const float WallEdgeMargin = 15f;       // walls stay this far inside the world edges
        private const float WallGap = 15f;              // walls keep this far from each other and from themselves,
                                                        // so they never cross or curl into pockets ants can't escape
        private const float MaxWallTurn = MathF.PI * 1.1f; // total bend allowed along one wall (no spirals)
        private const float DropSearchStep = 0.5f;      // resolution when searching for a free spot to drop sugar
        private const int TrailSenseDirections = 16;   // directions an ant smells in when looking for a trail
        private const float TrailOutwardBias = 0.4f;    // preference for trail directions leading away from the nest
        private static readonly float[] TrailFanAngles = { 0f, -0.35f, 0.35f, -0.75f, 0.75f }; // smelling ahead while following
        private const float TrailBoredomTime = 8f;      // seconds a trail that led nowhere puts an ant off trails
        private const float NestEdgeMargin = 40f;       // random nests stay this far inside the world edges

        private static readonly float Sqrt3 = MathF.Sqrt(3f);

        private readonly Colony[] _colonies;
        private readonly List<Ant> _ants = new List<Ant>();            // every ant object, indexed by Id
        private readonly Stack<Ant> _goneAnts = new Stack<Ant>();         // faded-away ants, reused for newborns
        private readonly List<Sugar> _sugar = new List<Sugar>();          // every cube object, indexed by Id
        private readonly List<Sugar> _groundSugar = new List<Sugar>();    // cubes lying on the ground
        private readonly Stack<Sugar> _decayedSugar = new Stack<Sugar>(); // decayed cubes, reused for new sugar
        private readonly List<Wall> _walls = new List<Wall>();

        // Spatial lookups, rebuilt each tick, so ants only check what's near them.
        private const float GridCellSize = 32f;
        private SpatialGrid<Ant> _antGrid = null!;     // living ants, as of the end of the last tick
        private SpatialGrid<Sugar> _sugarGrid = null!; // ground sugar, as of the start of this tick
        private readonly List<Ant> _nearAnts = new List<Ant>();
        private readonly List<Sugar> _nearSugar = new List<Sugar>();
        private readonly Random _seedSource;
        private Random _random;
        private double _accumulator;
        private float _timeUntilSugarSpawn;

        public AntSimulation() : this(new SimulationSettings()) { }

        public AntSimulation(SimulationSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            settings.Validate();
            Settings = settings.Clone();

            _seedSource = Settings.Seed.HasValue ? new Random(Settings.Seed.Value) : new Random();
            _random = _seedSource;

            _colonies = new Colony[Settings.Colonies.Count];
            for (int c = 0; c < _colonies.Length; c++)
            {
                var colony = new Colony(c, Settings.Colonies[c], Settings.NestAreaPerAnt, Settings.MinNestRadius);
                colony.TargetPopulation = Settings.Colonies[c].AntCount;
                colony.Pheromones = new PheromoneMap(Settings.GridWidth, Settings.GridHeight, Settings.PheromoneCellSize);
                for (int n = 0; n < Settings.Colonies[c].AntCount; n++)
                    _ants.Add(new Ant(_ants.Count, colony));
                _colonies[c] = colony;
            }

            Reset();
        }

        /// <summary>A copy of the settings this simulation was created with.</summary>
        public SimulationSettings Settings { get; private set; }

        /// <summary>All colonies. Stable for the simulation's lifetime.</summary>
        public IReadOnlyList<Colony> Colonies => _colonies;

        /// <summary>
        /// Every ant object, indexed by <see cref="Ant.Id"/>, including dead and faded-away ones (check
        /// <see cref="Ant.IsAlive"/> and <see cref="Ant.IsGone"/>). Faded-away ants are reused for newborns, so the
        /// list only grows when more ants exist at once than ever before. Objects are never discarded.
        /// </summary>
        public IReadOnlyList<Ant> Ants => _ants;

        /// <summary>Number of living ants across all colonies.</summary>
        public int LivingAntCount
        {
            get
            {
                int count = 0;
                foreach (var colony in _colonies) count += colony.LivingAntCount;
                return count;
            }
        }

        /// <summary>
        /// Every sugar cube object, indexed by <see cref="AntWorld.Core.Sugar.Id"/>, including decayed ones
        /// (check <see cref="AntWorld.Core.Sugar.IsDecayed"/>). Decayed cubes are reused for new sugar, so the
        /// list only grows when more cubes exist at once than ever before. <see cref="Restart"/> resets it.
        /// </summary>
        public IReadOnlyList<Sugar> Sugar => _sugar;

        /// <summary>Number of sugar cubes lying on the ground.</summary>
        public int GroundSugarCount => _groundSugar.Count;

        /// <summary>The walls. Regenerated at random on every <see cref="Restart"/>.</summary>
        public IReadOnlyList<Wall> Walls => _walls;

        /// <summary>True while playing; <see cref="Update"/> does nothing while stopped.</summary>
        public bool IsRunning { get; private set; }

        /// <summary>Simulated seconds since the last restart.</summary>
        public float ElapsedTime { get; private set; }

        /// <summary>Starts or resumes the simulation.</summary>
        public void Play() => IsRunning = true;

        /// <summary>Pauses the simulation; everything stays where it is.</summary>
        public void Stop() => IsRunning = false;

        /// <summary>
        /// New random walls, ants back at their nests, nest stores emptied, fresh sugar scattered; then plays.
        /// </summary>
        public void Restart()
        {
            Reset();
            Play();
        }

        /// <summary>
        /// Advances the simulation by <paramref name="deltaTime"/> seconds if it is running.
        /// Call once per frame.
        /// </summary>
        public void Update(float deltaTime)
        {
            if (!IsRunning) return;
            Step(deltaTime);
        }

        /// <summary>
        /// Advances the simulation by <paramref name="deltaTime"/> seconds regardless of play state,
        /// in fixed steps of <see cref="SimulationSettings.FixedTimeStep"/>. Leftover time carries over to the next call.
        /// </summary>
        public void Step(float deltaTime)
        {
            if (deltaTime <= 0f) return;

            float h = Settings.FixedTimeStep;
            _accumulator += deltaTime;
            // The tolerance stops float rounding (e.g. 30 x 1/30) from losing a whole step.
            while (_accumulator >= h - 1e-6)
            {
                _accumulator -= h;
                Tick(h);
            }
        }

        // ------------------------------------------------------------------ setup

        private void Reset()
        {
            IsRunning = false;
            ElapsedTime = 0f;
            _accumulator = 0;

            // With a fixed seed the RNG is recreated so every restart replays the same run.
            _random = Settings.Seed.HasValue ? new Random(Settings.Seed.Value) : new Random(_seedSource.Next());

            if (Settings.RandomNestPositions)
                PlaceNestsAtRandom();
            GenerateWalls();

            foreach (var colony in _colonies)
            {
                colony.ClearStock();
                colony.ClearAnts();
                colony.LivingAntCount = 0;
                colony.DecayedSinceLastBirth = 0;
                colony.Pheromones.Clear();
            }

            // The first ants go back to their original colonies; any extra objects (from births) are put away.
            _goneAnts.Clear();
            int id = 0;
            foreach (var colony in _colonies)
            {
                colony.TargetPopulation = Settings.Colonies[colony.Id].AntCount; // may have been changed live
                for (int n = 0; n < colony.TargetPopulation; n++)
                {
                    if (id == _ants.Count) _ants.Add(new Ant(id, colony));
                    BringToLife(_ants[id++], colony, atNest: !Settings.RandomStartPositions);
                }
            }
            for (int i = _ants.Count - 1; i >= id; i--)
            {
                var ant = _ants[i];
                ant.IsAlive = false;
                ant.Visibility = 0f;
                ant.CarriedSugar = null;
                ant.ScuffleOpponent = null;
                _goneAnts.Push(ant);
            }

            _sugar.Clear();
            _groundSugar.Clear();
            _decayedSugar.Clear();
            while (_groundSugar.Count < Settings.InitialSugarCount)
            {
                int placed = SpawnSugarCluster(NewSugarSpot(), Settings.InitialSugarCount - _groundSugar.Count);
                if (placed == 0) break;
            }
            _timeUntilSugarSpawn = RandomSugarSpawnInterval();

            _antGrid = new SpatialGrid<Ant>(Settings.GridWidth, Settings.GridHeight, GridCellSize);
            _sugarGrid = new SpatialGrid<Sugar>(Settings.GridWidth, Settings.GridHeight, GridCellSize);
            BuildAntGrid();
            BuildSugarGrid();
        }

        private void BuildAntGrid()
        {
            _antGrid.Clear();
            foreach (var ant in _ants)
                if (ant.IsAlive)
                    _antGrid.Add(ant, ant.Position);
        }

        private void BuildSugarGrid()
        {
            _sugarGrid.Clear();
            foreach (var sugar in _groundSugar)
                _sugarGrid.Add(sugar, sugar.Position);
        }

        /// <summary>
        /// Makes <paramref name="ant"/> a fresh, healthy member of <paramref name="colony"/>: inside its nest
        /// facing outwards, or at a random spot facing a random way.
        /// </summary>
        private void BringToLife(Ant ant, Colony colony, bool atNest)
        {
            ant.Colony = colony;
            colony.AddAnt(ant);
            colony.LivingAntCount++;

            float angle = RandomAngle();
            if (atNest)
            {
                float distance = MathF.Sqrt(RandomFloat()) * colony.NestRadius;
                ant.Position = ClampToWorld(colony.NestPosition + Vec2.FromAngle(angle) * distance);
            }
            else
            {
                ant.Position = RandomAntSpot();
            }
            ant.Heading = angle;
            ant.IsFollowingTrail = false;
            ant.TrailIgnoreTime = 0f;
            ant.TrailStrength = 0f;
            ant.Speed = Settings.AntSpeed * colony.SpeedMultiplier;
            ant.SenseRadius = Settings.SenseRadius * colony.SenseMultiplier;
            ant.Health = Settings.AntMaxHealth;
            ant.IsAlive = true;
            ant.Visibility = 1f;
            ant.State = AntState.Searching;
            ant.CarriedSugar = null;
            ant.ScuffleOpponent = null;
            ant.ScuffleTimeLeft = 0f;
            ant.EncounterCooldown = 0f;
            ant.DetourTimeLeft = 0f;
            ant.DetourSide = 0;
            ant.DetourStreak = 0;
            ant.TimeSinceDetour = float.MaxValue;
            ant.TimeSinceWallContact = 0f;
            ant.WallClearTimeLeft = 0f;
            ant.SenseTimeLeft = RandomFloat() * SenseInterval;
            ant.PushVelocity = Vec2.Zero;
            ant.TimeUntilDirectionChange = RandomDirectionInterval();
            ant.IsLookingForFight = RandomFloat() < colony.Aggression;
            ant.IsGuard = RandomFloat() < colony.GuardFraction;
        }

        /// <summary>
        /// Changes a colony's settings while the simulation runs (e.g. from a settings panel). Personality
        /// multipliers take effect immediately, for living ants too; AntCount and NestPosition take effect on the
        /// next Restart. Name and colour are kept. Throws ArgumentException if the values are invalid.
        /// </summary>
        public void UpdateColonySettings(int colonyIndex, ColonySettings settings)
        {
            if (colonyIndex < 0 || colonyIndex >= _colonies.Length) throw new ArgumentOutOfRangeException(nameof(colonyIndex));
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            var copy = settings.Clone();
            copy.Name = Settings.Colonies[colonyIndex].Name;
            copy.ColorHex = Settings.Colonies[colonyIndex].ColorHex;
            var check = Settings.Clone();
            check.Colonies[colonyIndex] = copy;
            check.Validate();

            Settings.Colonies[colonyIndex] = copy;
            var colony = _colonies[colonyIndex];
            colony.ApplyPersonality(copy);
            foreach (var ant in colony.Ants)
            {
                ant.Speed = Settings.AntSpeed * colony.SpeedMultiplier;
                ant.SenseRadius = Settings.SenseRadius * colony.SenseMultiplier;
            }
            RebalanceGuards(colony);
        }

        /// <summary>
        /// Moves the colony's share of guards toward its GuardFraction. Births and deaths call this with
        /// <paramref name="tolerance"/> = GuardRoleTolerance and one change, so an ant switches role only once the
        /// share has drifted too far; a settings change calls it with no tolerance to correct at once.
        /// </summary>
        private void RebalanceGuards(Colony colony, float tolerance = 0f, int maxChanges = int.MaxValue)
        {
            int living = 0, guards = 0;
            foreach (var ant in colony.Ants)
            {
                if (!ant.IsAlive) continue;
                living++;
                if (ant.IsGuard) guards++;
            }
            if (living == 0) return;
            if (MathF.Abs((float)guards / living - colony.GuardFraction) <= tolerance) return;

            int wanted = (int)MathF.Round(living * colony.GuardFraction);
            for (int change = 0; change < maxChanges && guards != wanted; change++)
            {
                // Promote the idle forager nearest the nest; stand down the guard furthest from it.
                bool promote = guards < wanted;
                Ant? pick = null;
                float pickDistance = 0f;
                foreach (var ant in colony.Ants)
                {
                    if (!ant.IsAlive || ant.IsGuard != !promote) continue;
                    if (promote && (ant.State != AntState.Searching || ant.CarriedSugar != null)) continue;
                    float d = Vec2.DistanceSquared(ant.Position, colony.NestPosition);
                    if (pick == null || (promote ? d < pickDistance : d > pickDistance)) { pick = ant; pickDistance = d; }
                }
                if (pick == null) break;
                pick.IsGuard = promote;
                guards += promote ? 1 : -1;
            }
        }

        /// <summary>
        /// Changes the world settings (everything except the colonies, which keep their current values: use
        /// UpdateColonySettings for those) while the simulation runs. Most take effect at once; walls, nest placement,
        /// start positions and initial sugar apply on the next Restart. Changing the grid size or pheromone cell size
        /// restarts the simulation. Throws ArgumentException if the values are invalid.
        /// </summary>
        public void UpdateSettings(SimulationSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            var copy = settings.Clone();
            copy.Colonies = Settings.Colonies.ConvertAll(c => c.Clone());
            copy.Validate();

            bool restart = copy.GridWidth != Settings.GridWidth || copy.GridHeight != Settings.GridHeight ||
                           copy.PheromoneCellSize != Settings.PheromoneCellSize;
            Settings = copy;

            foreach (var colony in _colonies)
            {
                colony.SetNestSizing(Settings.NestAreaPerAnt, Settings.MinNestRadius);
                foreach (var ant in colony.Ants)
                {
                    ant.Speed = Settings.AntSpeed * colony.SpeedMultiplier;
                    ant.SenseRadius = Settings.SenseRadius * colony.SenseMultiplier;
                }
            }

            if (restart)
            {
                bool wasRunning = IsRunning;
                foreach (var colony in _colonies)
                    colony.Pheromones = new PheromoneMap(Settings.GridWidth, Settings.GridHeight, Settings.PheromoneCellSize);
                Reset();
                if (wasRunning) Play();
            }
        }

        /// <summary>A new ant hatches at the colony's nest, reusing a faded-away ant object if there is one.</summary>
        internal Ant HatchAnt(Colony colony)
        {
            Ant ant;
            if (_goneAnts.Count > 0)
            {
                ant = _goneAnts.Pop();
            }
            else
            {
                ant = new Ant(_ants.Count, colony);
                _ants.Add(ant);
            }
            BringToLife(ant, colony, atNest: true);
            RebalanceGuards(colony, Settings.GuardRoleTolerance, maxChanges: 1);
            return ant;
        }

        /// <summary>
        /// The ant dies where it stands: it drops any sugar it was carrying, its body leaves a fresh sugar cube,
        /// and it starts fading away.
        /// </summary>
        internal void Kill(Ant ant)
        {
            if (!ant.IsAlive) return;

            ant.IsAlive = false;
            ant.Health = 0f;
            ant.Visibility = 1f;
            ant.Colony.LivingAntCount--;
            RebalanceGuards(ant.Colony, Settings.GuardRoleTolerance, maxChanges: 1);
            ant.ScuffleOpponent = null;
            ant.ScuffleTimeLeft = 0f;
            ant.PushVelocity = Vec2.Zero;
            ant.DetourTimeLeft = 0f;
            ant.IsLookingForFight = false;
            ant.State = AntState.Searching;

            var dropAt = ant.Position;
            if (ant.CarriedSugar is { } carried)
            {
                ant.CarriedSugar = null;
                carried.CarriedBy = null;
                carried.Position = ant.Position;
                _groundSugar.Add(carried);

                // Put the body's cube beside the dropped one, unless that would be in a wall.
                var beside = ClampToWorld(ant.Position + Vec2.FromAngle(RandomAngle()) * (Settings.SugarCubeSize + Settings.SugarGap));
                if (!NearAWall(beside, Settings.WallThickness / 2f + Settings.SugarCubeSize * 0.71f))
                    dropAt = beside;
            }
            SpawnSugarAt(dropAt);
        }

        /// <summary>Puts a sugar cube on the ground, reusing a decayed cube object if there is one.</summary>
        internal Sugar SpawnSugarAt(Vec2 position)
        {
            Sugar sugar;
            if (_decayedSugar.Count > 0)
            {
                sugar = _decayedSugar.Pop();
            }
            else
            {
                sugar = new Sugar(_sugar.Count);
                _sugar.Add(sugar);
            }

            sugar.IsDecayed = false;
            sugar.Freshness = 1f;
            sugar.CarriedBy = null;
            sugar.StoredIn = null;
            sugar.Position = position;
            _groundSugar.Add(sugar);
            return sugar;
        }

        /// <summary>Moves a cube from the ground straight into a colony's store, at the given spot.</summary>
        internal void StoreInNest(Colony colony, Sugar sugar, Vec2 position)
        {
            _groundSugar.Remove(sugar);
            colony.AddToStock(sugar, position, Settings.SugarCubeSize);
        }

        /// <summary>Replaces the random walls (for tests and custom maps).</summary>
        internal void SetWalls(IEnumerable<IReadOnlyList<Vec2>> walls)
        {
            _walls.Clear();
            foreach (var points in walls)
                _walls.Add(new Wall(_walls.Count, points, Settings.WallThickness));
        }

        private void GenerateWalls()
        {
            _walls.Clear();
            for (int i = 0; i < Settings.WallCount; i++)
            {
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    var points = TryGrowWall();
                    if ((points.Count - 1) * WallSegmentLength >= Settings.MinWallLength)
                    {
                        _walls.Add(new Wall(_walls.Count, points, Settings.WallThickness));
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Grows a wiggly line from a random start: the direction drifts by a randomly changing curvature,
        /// which gives smooth S-bends. Stops early at the world margin, near a nest, near another wall,
        /// near an earlier part of itself, or once it has bent too far (so it can't curl into a trap).
        /// </summary>
        private List<Vec2> TryGrowWall()
        {
            var points = new List<Vec2>();
            var start = new Vec2(
                RandomRange(WallEdgeMargin, Settings.GridWidth - WallEdgeMargin),
                RandomRange(WallEdgeMargin, Settings.GridHeight - WallEdgeMargin));
            if (TooCloseToANest(start) || NearAWall(start, WallGap)) return points;

            points.Add(start);
            float heading = RandomAngle();
            float curvature = 0f;
            float totalTurn = 0f;
            float maxCurvature = Settings.WallWiggliness * 2f;
            float targetLength = RandomRange(Settings.MinWallLength, Settings.MaxWallLength);
            int recentPoints = (int)MathF.Ceiling(WallGap / WallSegmentLength) + 1; // neighbours that are naturally close

            for (float length = 0f; length < targetLength; length += WallSegmentLength)
            {
                curvature = Clamp(curvature * 0.9f + RandomRange(-Settings.WallWiggliness, Settings.WallWiggliness),
                    -maxCurvature, maxCurvature);
                heading += curvature;
                totalTurn += curvature;
                if (MathF.Abs(totalTurn) > MaxWallTurn) break;

                var next = points[points.Count - 1] + Vec2.FromAngle(heading) * WallSegmentLength;

                bool outside = next.X < WallEdgeMargin || next.X > Settings.GridWidth - WallEdgeMargin ||
                               next.Y < WallEdgeMargin || next.Y > Settings.GridHeight - WallEdgeMargin;
                if (outside || TooCloseToANest(next) || NearAWall(next, WallGap)) break;

                bool nearItself = false;
                for (int i = 0; i < points.Count - recentPoints && !nearItself; i++)
                    nearItself = Vec2.DistanceSquared(next, points[i]) < Sq(WallGap);
                if (nearItself) break;

                points.Add(next);
            }
            return points;
        }

        private bool TooCloseToANest(Vec2 p)
        {
            foreach (var colony in _colonies)
                if (Vec2.DistanceSquared(p, colony.NestPosition) < Sq(Settings.WallNestClearance))
                    return true;
            return false;
        }

        // ------------------------------------------------------------------ simulation step

        private void Tick(float h)
        {
            SpawnSugarOverTime(h);
            DecayStoredSugar(h);
            FadeDeadAnts(h);
            EvaporatePheromones(h);
            BuildSugarGrid();

            // Births can add ants to the list mid-tick; newborns wait for the next tick.
            for (int i = 0, count = _ants.Count; i < count; i++)
            {
                if (_ants[i].IsAlive)
                    UpdateAnt(_ants[i], h);
            }

            BuildAntGrid();
            StartNewScuffles();
            ElapsedTime += h;
        }

        private void SpawnSugarOverTime(float h)
        {
            // Fewer ants than at the start -> sugar appears faster; more -> slower, or not at all.
            float boost = SugarSpawnBoost;
            _timeUntilSugarSpawn -= h * boost;
            if (_timeUntilSugarSpawn > 0f) return;

            _timeUntilSugarSpawn = RandomSugarSpawnInterval();
            int room = (int)(Settings.MaxGroundSugar * MathF.Max(1f, boost)) - _groundSugar.Count;
            if (room > 0)
                SpawnSugarCluster(NewSugarSpot(), room);
        }

        /// <summary>
        /// Scatters a cluster of MinSugarClusterSize..MaxSugarClusterSize cubes (at most <paramref name="maxCubes"/>)
        /// close together around <paramref name="center"/>, not overlapping each other or walls.
        /// Returns how many were placed.
        /// </summary>
        internal int SpawnSugarCluster(Vec2 center, int maxCubes = int.MaxValue)
        {
            int target = Math.Min(maxCubes, Settings.MinSugarClusterSize +
                _random.Next(Settings.MaxSugarClusterSize - Settings.MinSugarClusterSize + 1));
            float spacing = Settings.SugarCubeSize + Settings.SugarGap;
            float wallClearance = Settings.WallThickness / 2f + Settings.SugarCubeSize + Settings.AntRadius;
            var placed = new List<Vec2>(target);

            for (int attempt = 0; attempt < target * 30 && placed.Count < target; attempt++)
            {
                // The area searched grows with the cluster, so cubes pack loosely around the centre.
                float radius = spacing * (0.6f * MathF.Sqrt(placed.Count + 1) + attempt * 0.02f);
                var p = placed.Count == 0 && attempt == 0
                    ? center
                    : center + Vec2.FromAngle(RandomAngle()) * (MathF.Sqrt(RandomFloat()) * radius);

                if (p.X < EdgeMargin || p.X > Settings.GridWidth - EdgeMargin ||
                    p.Y < EdgeMargin || p.Y > Settings.GridHeight - EdgeMargin) continue;
                if (NearAWall(p, wallClearance)) continue;

                bool overlaps = false;
                foreach (var q in placed)
                    if (MathF.Abs(q.X - p.X) < spacing && MathF.Abs(q.Y - p.Y) < spacing) { overlaps = true; break; }
                foreach (var g in _groundSugar)
                {
                    if (overlaps) break;
                    overlaps = MathF.Abs(g.Position.X - p.X) < spacing && MathF.Abs(g.Position.Y - p.Y) < spacing;
                }
                if (overlaps) continue;

                placed.Add(p);
            }

            foreach (var p in placed)
                SpawnSugarAt(p);
            return placed.Count;
        }

        private void EvaporatePheromones(float h)
        {
            float factor = MathF.Exp(-h / Settings.PheromoneLifetime);
            foreach (var colony in _colonies)
                colony.Pheromones.Evaporate(factor, Settings.PheromoneThreshold * 0.5f);
        }

        /// <summary>A carrying ant marks the ground it walks over; its trail weakens the further it gets from the sugar.</summary>
        private void LayPheromone(Ant ant, float h)
        {
            float rate = Settings.PheromoneDepositRate * ant.Colony.PheromoneStrength;
            if (rate <= 0f) return;
            ant.Colony.Pheromones.Deposit(ant.Position, rate * ant.TrailStrength * h, Settings.PheromoneMax);
            ant.TrailStrength *= MathF.Exp(-h / Settings.PheromoneTrailFade);
        }

        /// <summary>
        /// Where the colony's trail leads, or null if there's none to follow.
        /// Not yet on a trail: smells all round and heads for the strongest smell, preferring directions that
        /// lead away from the nest (new sugar spawns far from nests), which turns the ant onto the trail.
        /// Already following: smells only in a forward fan, so it keeps going along the trail rather than
        /// turning back; when nothing ahead smells any more, the trail has ended.
        /// Each smell takes the strongest cell in a 3x3 patch, so a thin, wobbly trail isn't missed.
        /// </summary>
        private float? TrailDirection(Ant ant, bool following)
        {
            var map = ant.Colony.Pheromones;
            var awayFromNest = (ant.Position - ant.Colony.NestPosition).Normalized;
            float bestScore = 0f;
            float? best = null;

            // While following, the fan points the way the ant chose to go along the trail, not the way it happens to
            // face mid-turn; otherwise a freshly turned ant smells the trail behind it and doubles back.
            int count = following ? TrailFanAngles.Length : TrailSenseDirections;
            for (int k = 0; k < count; k++)
            {
                float angle = (following ? ant.TrailHeading : ant.Heading) + (following ? TrailFanAngles[k] : k * TwoPi / TrailSenseDirections);
                var dir = Vec2.FromAngle(angle);
                var sample = ant.Position + dir * Settings.PheromoneSenseDistance;
                float v = map.SampleNearby(sample);
                if (v < Settings.PheromoneThreshold) continue;
                float score = v * (1f + TrailOutwardBias * Dot(dir, awayFromNest));
                if (score > bestScore && CanSee(ant.Position, sample)) // no smelling through walls
                {
                    bestScore = score;
                    best = angle;
                }
            }
            return best;
        }

        /// <summary>
        /// Multiplier on the sugar spawn rate from population feedback: 1 at the starting population, higher when
        /// ants are scarce, lower (down to 0) when there are too many.
        /// </summary>
        public float SugarSpawnBoost
        {
            get
            {
                int target = 0;
                foreach (var colony in _colonies) target += colony.TargetPopulation;
                if (target == 0 || Settings.PopulationFeedback <= 0f) return 1f;

                float ratio = (float)LivingAntCount / target;
                return Clamp(1f + Settings.PopulationFeedback * (1f - ratio), 0f, Settings.MaxSugarSpawnBoost);
            }
        }

        /// <summary>A cluster site: of a few random clear spots, the one furthest from its nearest nest.</summary>
        private Vec2 NewSugarSpot()
        {
            Vec2 best = default;
            float bestDistSq = -1f;
            for (int k = 0; k < Settings.SugarSpotCandidates; k++)
            {
                var spot = RandomSugarSpot();
                float nearest = float.MaxValue;
                foreach (var colony in _colonies)
                    nearest = MathF.Min(nearest, Vec2.DistanceSquared(spot, colony.NestPosition));
                if (nearest > bestDistSq)
                {
                    bestDistSq = nearest;
                    best = spot;
                }
            }
            return best;
        }

        /// <summary>
        /// Scatters the nests at random, at least NestSpacing apart and away from the edges. If they won't fit,
        /// the spacing is relaxed bit by bit.
        /// </summary>
        private void PlaceNestsAtRandom()
        {
            float margin = MathF.Min(NestEdgeMargin, MathF.Min(Settings.GridWidth, Settings.GridHeight) / 4f);
            float spacing = Settings.NestSpacing;
            for (int c = 0; c < _colonies.Length; c++)
            {
                Vec2 spot = default;
                for (int attempt = 0; ; attempt++)
                {
                    if (attempt > 0 && attempt % 50 == 0) spacing *= 0.9f;
                    spot = new Vec2(RandomRange(margin, Settings.GridWidth - margin), RandomRange(margin, Settings.GridHeight - margin));
                    bool clear = true;
                    for (int other = 0; other < c && clear; other++)
                        clear = Vec2.DistanceSquared(spot, _colonies[other].NestPosition) >= Sq(spacing);
                    if (clear || attempt > 2000) break;
                }
                _colonies[c].NestPosition = spot;
            }
        }

        private void FadeDeadAnts(float h)
        {
            foreach (var ant in _ants)
            {
                if (ant.IsAlive || ant.Visibility <= 0f) continue;

                ant.Visibility = Settings.DeadAntFadeTime > 0f ? ant.Visibility - h / Settings.DeadAntFadeTime : 0f;
                if (ant.Visibility <= 0f)
                {
                    ant.Visibility = 0f;
                    ant.Colony.RemoveAnt(ant);
                    _goneAnts.Push(ant);
                }
            }
        }

        private void DecayStoredSugar(float h)
        {
            if (Settings.StoredSugarLifetime <= 0f) return;

            float decay = h / Settings.StoredSugarLifetime;
            foreach (var colony in _colonies)
            {
                var stock = colony.Stock;
                for (int i = stock.Count - 1; i >= 0; i--)
                {
                    var sugar = stock[i];
                    sugar.Freshness -= decay;
                    if (sugar.Freshness <= 0f)
                    {
                        sugar.Freshness = 0f;
                        colony.RemoveFromStock(sugar, Settings.SugarCubeSize);
                        sugar.IsDecayed = true;
                        _decayedSugar.Push(sugar);

                        if (Settings.SugarPerNewAnt > 0 && ++colony.DecayedSinceLastBirth >= Settings.SugarPerNewAnt)
                        {
                            colony.DecayedSinceLastBirth = 0;
                            HatchAnt(colony);
                        }
                    }
                }
            }
        }

        private void UpdateAnt(Ant ant, float h)
        {
            if (ant.EncounterCooldown > 0f)
                ant.EncounterCooldown = MathF.Max(0f, ant.EncounterCooldown - h);
            if (ant.DetourTimeLeft > 0f)
                ant.DetourTimeLeft = MathF.Max(0f, ant.DetourTimeLeft - h);
            else if (ant.TimeSinceDetour < float.MaxValue)
                ant.TimeSinceDetour += h;

            float walkSpeed = ant.Speed;

            if (ant.IsScuffling)
            {
                var opponent = ant.ScuffleOpponent!;
                ant.ScuffleTimeLeft -= h;
                if (ant.ScuffleTimeLeft <= 0f)
                {
                    // Both ants finish on the same tick; whichever is updated first settles the pair.
                    if (opponent.ScuffleOpponent == ant)
                        SettleFight(ant, opponent);
                    if (!ant.IsAlive) return;
                    EndScuffle(ant, opponent);
                }
                else
                {
                    // Lean into the opponent and trade the odd shove; the shoves push them apart,
                    // leaning brings them back together, which gives a back-and-forth jostle.
                    ant.Heading = (opponent.Position - ant.Position).Angle;
                    walkSpeed *= ScuffleLeanFactor;
                    if (ant.Id < opponent.Id && RandomFloat() < ShovesPerSecond * h)
                        Shove(ant, opponent, Settings.PushStrength * RandomRange(0.4f, 0.8f));
                }
            }

            if (!ant.IsScuffling)
                Steer(ant, h);

            if (ant.State == AntState.ReturningToNest)
                LayPheromone(ant, h);

            if (!ant.IsFollowingWall)
                Wobble(ant, h); // a wall-following ant is guided by the wall
            Move(ant, walkSpeed, h);
            CollideWithWalls(ant);

            if (!ant.IsScuffling)
                HandleSugar(ant);
        }

        /// <summary>Chooses where a (non-scuffling) ant wants to go.</summary>
        private void Steer(Ant ant, float h)
        {
            ant.TimeUntilDirectionChange -= h;
            bool timerExpired = ant.TimeUntilDirectionChange <= 0f;
            if (timerExpired)
            {
                ant.TimeUntilDirectionChange = RandomDirectionInterval();
                ant.IsLookingForFight = RandomFloat() < ant.Colony.Aggression;
            }

            bool wasFollowingTrail = ant.IsFollowingTrail;
            ant.IsFollowingTrail = false;
            if (ant.TrailIgnoreTime > 0f)
                ant.TrailIgnoreTime -= h;

            // While following a wall, slide along it rather than steering straight back into it. Stop once off
            // the wall, or, when carrying sugar, as soon as home lies on the open side of it.
            if (ant.IsFollowingWall)
            {
                ant.TimeSinceWallContact += h;
                bool lost = ant.TimeSinceWallContact * ant.Speed > WallLostDistance;
                bool homeIsClear = ant.State == AntState.ReturningToNest &&
                    Dot((ant.Colony.NestPosition - ant.Position).Normalized, ant.WallNormal) > WallExitDot;
                if (!lost && !homeIsClear) return;
                ant.DetourTimeLeft = 0f;
            }

            if (ant.WallClearTimeLeft > 0f)
            {
                ant.WallClearTimeLeft -= h;
                if (ant.State == AntState.ReturningToNest) return;
            }

            if (ant.IsGuard && ant.State == AntState.Searching)
            {
                ant.Heading = TurnTowards(ant.Heading, GuardDirection(ant), Settings.TurnRate * h);
                return;
            }

            float? targetAngle = null;
            if (ant.State == AntState.ReturningToNest)
            {
                targetAngle = (ant.Colony.NestPosition - ant.Position).Angle;
            }
            else
            {
                ant.SenseTimeLeft -= h;
                targetAngle = Sense(ant, wasFollowingTrail, h);
            }

            if (targetAngle.HasValue)
                ant.Heading = TurnTowards(ant.Heading, targetAngle.Value, Settings.TurnRate * h);
            else if (timerExpired)
                ant.Heading = RandomAngle();
        }

        /// <summary>Chooses what a searching ant goes for: an enemy, sugar, its colony's trail, or nothing (wander).</summary>
        private float? Sense(Ant ant, bool wasFollowingTrail, float h)
        {
            float? targetAngle = null;
            if (ant.EncounterCooldown <= 0f)
            {
                // Aggressive ants looking for a fight go for any enemy; thieves go for enemies carrying sugar.
                Ant? enemy = null;
                if (ant.IsLookingForFight)
                    enemy = NearestEnemy(ant, ant.SenseRadius, carryingOnly: false);
                if (enemy == null && ant.Colony.ThieveryMultiplier > 1f)
                    enemy = NearestEnemy(ant, ant.SenseRadius * (ant.Colony.ThieveryMultiplier - 1f), carryingOnly: true);
                if (enemy != null)
                    targetAngle = (enemy.Position - ant.Position).Angle;
            }

            if (!targetAngle.HasValue)
            {
                var sugar = FindSugar(ant, ant.SenseRadius, ant.SenseRadius * ant.Colony.ThieveryMultiplier);
                if (sugar != null)
                    targetAngle = (sugar.Position - ant.Position).Angle;
            }

            // Sniffing all round for a trail to join is the costly part, so an ant not yet on one only does it every
            // SenseInterval (staggered across ants). Once on a trail it checks ahead every tick.
            bool sniff = wasFollowingTrail || ant.SenseTimeLeft <= 0f;
            if (!wasFollowingTrail && ant.SenseTimeLeft <= 0f)
                ant.SenseTimeLeft = SenseInterval;
            if (!targetAngle.HasValue && ant.TrailIgnoreTime <= 0f && sniff)
            {
                targetAngle = TrailDirection(ant, wasFollowingTrail);
                ant.IsFollowingTrail = targetAngle.HasValue;
                if (targetAngle.HasValue)
                    ant.TrailHeading = targetAngle.Value;

                // Circling on a blob of trail without getting anywhere: give up on it too.
                if (targetAngle.HasValue)
                {
                    if (!wasFollowingTrail) { ant.TrailAnchor = ant.Position; ant.TrailAnchorTime = 0f; }
                    ant.TrailAnchorTime += h;
                    if (ant.TrailAnchorTime >= TrailProgressTime)
                    {
                        bool stuck = Vec2.DistanceSquared(ant.Position, ant.TrailAnchor) < Sq(TrailProgressDistance);
                        ant.TrailAnchor = ant.Position;
                        ant.TrailAnchorTime = 0f;
                        if (stuck)
                        {
                            targetAngle = null;
                            ant.IsFollowingTrail = false;
                            ant.TrailIgnoreTime = 2f * TrailBoredomTime;
                            ant.Heading = RandomAngle();
                            ant.TimeUntilDirectionChange = RandomDirectionInterval();
                        }
                    }
                }

                // Reached the end of the trail and there's no sugar: it's stale. Wander off and ignore
                // trails for a while, rather than circling the empty spot until the trail evaporates.
                if (wasFollowingTrail && !targetAngle.HasValue)
                {
                    ant.TrailIgnoreTime = TrailBoredomTime;
                    ant.Heading = RandomAngle();
                    ant.TimeUntilDirectionChange = RandomDirectionInterval();
                }
            }
            return targetAngle;
        }

        /// <summary>A guard heads for an enemy near its nest, otherwise circles the nest.</summary>
        private float GuardDirection(Ant ant)
        {
            var nest = ant.Colony.NestPosition;
            float orbit = ant.Colony.NestRadius + Settings.GuardOrbitDistance;

            if (ant.EncounterCooldown <= 0f)
            {
                var enemy = NearestEnemy(ant, ant.SenseRadius, carryingOnly: false);
                if (enemy != null && Vec2.Distance(enemy.Position, nest) <= orbit + Settings.GuardChaseRange)
                    return (enemy.Position - ant.Position).Angle;
            }

            // Anticlockwise along the orbit, turning in or out to correct the distance.
            var offset = ant.Position - nest;
            float distance = offset.Length;
            if (distance < 1e-3f) return RandomAngle();
            return offset.Angle + MathF.PI / 2f + MathF.Atan((distance - orbit) / 10f);
        }

        /// <summary>Random heading wobble: a random walk on the angle, independent of step size.</summary>
        private void Wobble(Ant ant, float h)
        {
            if (Settings.Clumsiness <= 0f) return;
            float noise = (RandomFloat() * 2f - 1f) * Sqrt3; // uniform with variance 1
            ant.Heading = WrapAngle(ant.Heading + noise * Settings.Clumsiness * MathF.Sqrt(h));
        }

        /// <summary>Walks along the heading, adds any shove, and bounces off the world edges.</summary>
        private void Move(Ant ant, float walkSpeed, float h)
        {
            var velocity = Vec2.FromAngle(ant.Heading) * walkSpeed + ant.PushVelocity;
            float x = ant.Position.X + velocity.X * h;
            float y = ant.Position.Y + velocity.Y * h;
            float heading = ant.Heading;
            float pushX = ant.PushVelocity.X;
            float pushY = ant.PushVelocity.Y;
            float width = Settings.GridWidth;
            float height = Settings.GridHeight;

            if (x < 0f) { x = -x; heading = MathF.PI - heading; pushX = -pushX; }
            else if (x > width) { x = 2f * width - x; heading = MathF.PI - heading; pushX = -pushX; }

            if (y < 0f) { y = -y; heading = -heading; pushY = -pushY; }
            else if (y > height) { y = 2f * height - y; heading = -heading; pushY = -pushY; }

            ant.Position = ClampToWorld(new Vec2(x, y));
            ant.Heading = WrapAngle(heading);
            ant.PushVelocity = new Vec2(pushX, pushY) * MathF.Exp(-Settings.PushDamping * h);
        }

        /// <summary>
        /// Pushes the ant out of any wall it overlaps and turns it to slide along the wall, then has it
        /// follow the wall for a moment before heading for its target again.
        /// </summary>
        private void CollideWithWalls(Ant ant)
        {
            if (_walls.Count == 0) return;

            float reach = Settings.WallThickness / 2f + Settings.AntRadius;
            var position = ant.Position;

            // A few passes handle being wedged where two walls cross.
            for (int pass = 0; pass < 3; pass++)
            {
                bool hit = false;
                foreach (var wall in _walls)
                {
                    float touch = ant.IsFollowingWall && pass == 0 ? reach + WallTouchMargin : reach;
                    if (!wall.TryGetClosestPoint(position, touch, out var closest, out float dSq, out bool atEnd)) continue;

                    if (dSq > reach * reach)
                    {
                        // Following, and just clear of the wall: still on it. Line up with it so gentle bends are followed.
                        if (atEnd) { LeaveWallEnd(ant, (position - closest).Normalized); continue; }
                        var off = (position - closest).Normalized;
                        ant.WallNormal = off;
                        ant.TimeSinceWallContact = 0f;
                        ant.Heading = (ant.DetourSide >= 0 ? new Vec2(-off.Y, off.X) : new Vec2(off.Y, -off.X)).Angle;
                        continue;
                    }
                    hit = true;

                    var normal = dSq > 1e-10f ? (position - closest) * (1f / MathF.Sqrt(dSq)) : -Vec2.FromAngle(ant.Heading);
                    position = closest + normal * reach;

                    // Cancel any shove into the wall.
                    float pushIn = Dot(ant.PushVelocity, normal);
                    if (pushIn < 0f)
                        ant.PushVelocity -= normal * pushIn;

                    var direction = Vec2.FromAngle(ant.Heading);
                    float into = Dot(direction, normal);
                    if (ant.IsFollowingWall)
                    {
                        ant.WallNormal = normal;
                        ant.TimeSinceWallContact = 0f;
                    }
                    if (into >= 0f) continue; // already moving away from the wall

                    if (ant.IsScuffling)
                    {
                        // Just slide; scuffling ants don't go wall-following.
                        ant.Heading = (direction - normal * into).Angle;
                        continue;
                    }

                    if (atEnd)
                    {
                        // The end of a wall: no point following it. Slide off and carry on (see LeaveWallEnd).
                        ant.Heading = (direction - normal * into).Angle;
                        LeaveWallEnd(ant, normal);
                        continue;
                    }

                    if (!ant.IsFollowingWall)
                    {
                        // Hit again soon after the last detour: keep going the same way round, for longer.
                        // (A carrying ant always picks the side toward home instead.)
                        bool repeat = ant.TimeSinceDetour < WallStreakWindow && ant.DetourSide != 0 &&
                                      ant.State != AntState.ReturningToNest;
                        if (repeat)
                        {
                            ant.DetourStreak = Math.Min(ant.DetourStreak + 1, MaxWallStreak);
                        }
                        else
                        {
                            // Fresh hit: slide whichever way is closer to where it wants to go (home, if carrying).
                            ant.DetourStreak = 0;
                            var goal = ant.State == AntState.ReturningToNest
                                ? (HomewardWallEnd(wall, position, ant.Colony.NestPosition) - position).Normalized
                                : direction;
                            var slide = goal - normal * Dot(goal, normal);
                            ant.DetourSide = slide.LengthSquared < 0.04f
                                ? (RandomFloat() < 0.5f ? 1 : -1)
                                : (normal.X * slide.Y - normal.Y * slide.X >= 0f ? 1 : -1);
                        }
                        ant.DetourTimeLeft = ant.State == AntState.ReturningToNest
                            ? ReturningWallFollowLimit
                            : RandomRange(MinWallFollowTime, MaxWallFollowTime) * (1 + ant.DetourStreak);
                        ant.TimeSinceDetour = 0f;
                        ant.WallNormal = normal;
                        ant.TimeSinceWallContact = 0f;
                    }

                    // Slide along the wall on the chosen side (normal rotated by +/-90 degrees).
                    var along = ant.DetourSide >= 0 ? new Vec2(-normal.Y, normal.X) : new Vec2(normal.Y, -normal.X);
                    ant.Heading = along.Angle;
                }
                if (!hit) break;
            }

            ant.Position = ClampToWorld(position);
        }

        /// <summary>The end of the wall that makes the shorter way home: to the end, then straight to the nest.</summary>
        private static Vec2 HomewardWallEnd(Wall wall, Vec2 position, Vec2 nest)
        {
            var a = wall.Points[0];
            var b = wall.Points[wall.Points.Count - 1];
            float viaA = Vec2.Distance(position, a) + Vec2.Distance(a, nest);
            float viaB = Vec2.Distance(position, b) + Vec2.Distance(b, nest);
            return viaA <= viaB ? a : b;
        }

        /// <summary>
        /// At the end of a wall an ant stops following it: a wandering ant heads off in a random direction away from
        /// the wall; a carrying ant goes back to heading straight for home (Steer turns it).
        /// </summary>
        private void LeaveWallEnd(Ant ant, Vec2 awayFromWall)
        {
            bool wasFollowing = ant.IsFollowingWall;
            ant.DetourTimeLeft = 0f;
            if (ant.State == AntState.ReturningToNest && wasFollowing && ant.Speed > 0f)
                ant.WallClearTimeLeft = WallEndOvershoot / ant.Speed;
            if (ant.State == AntState.Searching && (wasFollowing || ant.TimeSinceDetour > WallStreakWindow))
            {
                ant.Heading = awayFromWall.Angle + RandomRange(-1.2f, 1.2f);
                ant.TimeUntilDirectionChange = RandomDirectionInterval();
            }
        }

        private void HandleSugar(Ant ant)
        {
            if (ant.State == AntState.Searching)
            {
                if (ant.IsGuard) return; // guards stay on duty
                var sugar = FindSugar(ant, Settings.PickupRadius, Settings.PickupRadius);
                if (sugar == null) return;

                if (sugar.StoredIn != null)
                    sugar.StoredIn.RemoveFromStock(sugar, Settings.SugarCubeSize); // stealing from an enemy nest
                else
                    _groundSugar.Remove(sugar);

                sugar.CarriedBy = ant;
                ant.CarriedSugar = sugar;
                ant.State = AntState.ReturningToNest;
                ant.TrailStrength = 1f;
                ant.DetourTimeLeft = 0f;
            }
            else if (Vec2.DistanceSquared(ant.Position, ant.Colony.NestPosition) <= Sq(ant.Colony.NestRadius))
            {
                DeliverSugar(ant);
            }
        }

        private void DeliverSugar(Ant ant)
        {
            var spot = FindFreeSpotForSugar(ant.Position, ant.Colony.NestPosition);
            ant.Colony.AddToStock(ant.CarriedSugar!, spot, Settings.SugarCubeSize);
            ant.CarriedSugar = null;
            ant.State = AntState.Searching;
            ant.Heading = WrapAngle(ant.Heading + MathF.PI + RandomRange(-TurnAroundSpread, TurnAroundSpread));
            ant.TimeUntilDirectionChange = RandomDirectionInterval();
        }

        /// <summary>
        /// The free spot closest to <paramref name="near"/> where a cube overlaps no stored sugar and no wall.
        /// Searches outward in rings; among equally close spots it takes the one nearest the nest,
        /// so piles stay compact.
        /// </summary>
        private Vec2 FindFreeSpotForSugar(Vec2 near, Vec2 nest)
        {
            if (IsFreeForStoredSugar(near)) return near;

            float maxRadius = MathF.Max(Settings.GridWidth, Settings.GridHeight);
            for (float r = DropSearchStep; r <= maxRadius; r += DropSearchStep)
            {
                int samples = Math.Max(8, (int)MathF.Ceiling(TwoPi * r / DropSearchStep));
                Vec2? best = null;
                float bestToNest = float.MaxValue;
                for (int k = 0; k < samples; k++)
                {
                    var candidate = near + Vec2.FromAngle(k * TwoPi / samples) * r;
                    if (!IsFreeForStoredSugar(candidate)) continue;
                    float toNest = Vec2.DistanceSquared(candidate, nest);
                    if (toNest < bestToNest)
                    {
                        bestToNest = toNest;
                        best = candidate;
                    }
                }
                if (best.HasValue) return best.Value;
            }
            return near;
        }

        private bool IsFreeForStoredSugar(Vec2 p)
        {
            float half = Settings.SugarCubeSize / 2f;
            if (p.X < half || p.X > Settings.GridWidth - half || p.Y < half || p.Y > Settings.GridHeight - half)
                return false;

            float separation = Settings.SugarCubeSize + Settings.SugarGap;
            foreach (var colony in _colonies)
            {
                if (colony.StockCount == 0) continue;
                if (Vec2.DistanceSquared(p, colony.NestPosition) > Sq(colony.StockExtent + separation)) continue;
                foreach (var cube in colony.Stock)
                {
                    if (MathF.Abs(cube.Position.X - p.X) < separation && MathF.Abs(cube.Position.Y - p.Y) < separation)
                        return false;
                }
            }

            return !NearAWall(p, Settings.WallThickness / 2f + Settings.SugarCubeSize * 0.71f);
        }

        // ------------------------------------------------------------------ enemy encounters

        private bool CanEngage(Ant ant) => ant.IsAlive && !ant.IsScuffling && ant.EncounterCooldown <= 0f;

        private void StartNewScuffles()
        {
            if (_colonies.Length < 2 || Settings.EncounterRadius <= 0f) return;

            // Each ant pairs with the lowest-numbered later enemy in range (same result as checking every pair).
            float radiusSq = Sq(Settings.EncounterRadius);
            for (int i = 0; i < _ants.Count; i++)
            {
                var a = _ants[i];
                if (!CanEngage(a)) continue;

                _antGrid.Query(a.Position, Settings.EncounterRadius, _nearAnts);
                Ant? partner = null;
                foreach (var b in _nearAnts)
                {
                    if (b.Id <= a.Id || (partner != null && b.Id >= partner.Id)) continue;
                    if (!a.IsEnemyOf(b) || !CanEngage(b)) continue;
                    if (Vec2.DistanceSquared(a.Position, b.Position) > radiusSq) continue;
                    partner = b;
                }
                if (partner != null)
                    StartScuffle(a, partner);
            }
        }

        private void StartScuffle(Ant a, Ant b)
        {
            a.ScuffleOpponent = b;
            b.ScuffleOpponent = a;
            a.ScuffleTimeLeft = Settings.ScuffleDuration;
            b.ScuffleTimeLeft = Settings.ScuffleDuration;
            a.IsLookingForFight = false;
            b.IsLookingForFight = false;
            Shove(a, b, Settings.PushStrength);
        }

        /// <summary>Pushes two ants apart along the line between them; each pushes with its colony's strength.</summary>
        private void Shove(Ant a, Ant b, float strength)
        {
            var apart = (b.Position - a.Position).Normalized;
            if (apart == Vec2.Zero)
                apart = Vec2.FromAngle(RandomAngle());

            a.PushVelocity -= apart * (strength * b.Colony.PushMultiplier);
            b.PushVelocity += apart * (strength * a.Colony.PushMultiplier);
        }

        /// <summary>End of a scuffle: maybe a snatch, then both ants are hurt (by the other's push strength).</summary>
        private void SettleFight(Ant a, Ant b)
        {
            MaybeSnatchSugar(a, b);

            a.Health -= Settings.FightDamage * b.Colony.PushMultiplier;
            b.Health -= Settings.FightDamage * a.Colony.PushMultiplier;
            if (a.Health <= 0f) Kill(a);
            if (b.Health <= 0f) Kill(b);
        }

        /// <summary>If exactly one of the two is carrying sugar, the other may grab it.</summary>
        private void MaybeSnatchSugar(Ant a, Ant b)
        {
            if (a.IsCarryingSugar == b.IsCarryingSugar) return;

            var (victim, thief) = a.IsCarryingSugar ? (a, b) : (b, a);
            float chance = MathF.Min(1f, Settings.SugarSnatchChance * thief.Colony.ThieveryMultiplier);
            if (RandomFloat() >= chance) return;

            var sugar = victim.CarriedSugar!;
            victim.CarriedSugar = null;
            victim.State = AntState.Searching;

            sugar.CarriedBy = thief;
            thief.CarriedSugar = sugar;
            thief.State = AntState.ReturningToNest;
            thief.TrailStrength = 1f;
        }

        private void EndScuffle(Ant ant, Ant opponent)
        {
            var away = ant.Position - opponent.Position;
            float awayAngle = away.LengthSquared > 1e-8f ? away.Angle : RandomAngle();

            ant.ScuffleOpponent = null;
            ant.ScuffleTimeLeft = 0f;
            ant.EncounterCooldown = Settings.EncounterCooldown;
            ant.IsLookingForFight = false;
            ant.Heading = WrapAngle(awayAngle + RandomRange(-WanderOffSpread, WanderOffSpread));
            ant.TimeUntilDirectionChange = RandomDirectionInterval();
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// Nearest sugar the ant could take: any cube on the ground within <paramref name="groundRadius"/>,
        /// or any cube stored at an enemy nest within <paramref name="enemyStoreRadius"/>.
        /// Its own colony's store is off limits.
        /// </summary>
        private Sugar? FindSugar(Ant ant, float groundRadius, float enemyStoreRadius)
        {
            Sugar? nearest = null;
            float bestSq = float.MaxValue;

            float groundSq = Sq(groundRadius);
            _sugarGrid.Query(ant.Position, groundRadius, _nearSugar);
            foreach (var sugar in _nearSugar)
            {
                if (sugar.CarriedBy != null || sugar.StoredIn != null || sugar.IsDecayed) continue; // taken earlier this tick
                float dSq = Vec2.DistanceSquared(ant.Position, sugar.Position);
                if (dSq <= groundSq && dSq < bestSq && (groundRadius <= Settings.PickupRadius || CanSee(ant.Position, sugar.Position)))
                {
                    bestSq = dSq;
                    nearest = sugar;
                }
            }

            float storeSq = Sq(enemyStoreRadius);
            foreach (var colony in _colonies)
            {
                if (colony == ant.Colony || colony.StockCount == 0) continue;
                if (Vec2.DistanceSquared(ant.Position, colony.NestPosition) > Sq(enemyStoreRadius + colony.StockExtent)) continue;

                foreach (var sugar in colony.Stock)
                {
                    float dSq = Vec2.DistanceSquared(ant.Position, sugar.Position);
                    if (dSq <= storeSq && dSq < bestSq && (enemyStoreRadius <= Settings.PickupRadius || CanSee(ant.Position, sugar.Position)))
                    {
                        bestSq = dSq;
                        nearest = sugar;
                    }
                }
            }

            return nearest;
        }

        private Ant? NearestEnemy(Ant ant, float radius, bool carryingOnly)
        {
            Ant? nearest = null;
            float bestSq = Sq(radius);
            _antGrid.Query(ant.Position, radius, _nearAnts);
            foreach (var other in _nearAnts)
            {
                if (!other.IsAlive || !ant.IsEnemyOf(other) || other.IsScuffling) continue;
                if (carryingOnly && !other.IsCarryingSugar) continue;
                float dSq = Vec2.DistanceSquared(ant.Position, other.Position);
                if (dSq <= bestSq && CanSee(ant.Position, other.Position))
                {
                    bestSq = dSq;
                    nearest = other;
                }
            }
            return nearest;
        }

        /// <summary>Ants can't sense sugar or enemies through walls.</summary>
        private bool CanSee(Vec2 from, Vec2 to)
        {
            foreach (var wall in _walls)
                if (wall.Blocks(from, to))
                    return false;
            return true;
        }

        private bool NearAWall(Vec2 p, float distance)
        {
            foreach (var wall in _walls)
                if (wall.IsWithin(p, distance))
                    return true;
            return false;
        }

        /// <summary>A random spot anywhere in the world where an ant doesn't touch a wall.</summary>
        private Vec2 RandomAntSpot()
        {
            float clearance = Settings.WallThickness / 2f + Settings.AntRadius + 1f;
            Vec2 spot = default;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                spot = new Vec2(RandomFloat() * Settings.GridWidth, RandomFloat() * Settings.GridHeight);
                if (!NearAWall(spot, clearance)) break;
            }
            return spot;
        }

        /// <summary>A random spot away from the edges, walls, and every nest and its stored sugar.</summary>
        private Vec2 RandomSugarSpot()
        {
            float minX = MathF.Min(EdgeMargin, Settings.GridWidth / 2f);
            float minY = MathF.Min(EdgeMargin, Settings.GridHeight / 2f);
            float wallClearance = Settings.WallThickness / 2f + Settings.SugarCubeSize + Settings.AntRadius;

            Vec2 spot = default;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                spot = new Vec2(
                    RandomRange(minX, Settings.GridWidth - minX),
                    RandomRange(minY, Settings.GridHeight - minY));

                bool clear = !NearAWall(spot, wallClearance);
                foreach (var colony in _colonies)
                {
                    if (!clear) break;
                    float keepAway = MathF.Max(colony.NestRadius * 2f, colony.StockExtent + Settings.SugarCubeSize * 2f);
                    if (Vec2.DistanceSquared(spot, colony.NestPosition) < Sq(keepAway))
                        clear = false;
                }
                if (clear) break;
            }
            return spot;
        }

        private Vec2 ClampToWorld(Vec2 p) =>
            new Vec2(Clamp(p.X, 0f, Settings.GridWidth), Clamp(p.Y, 0f, Settings.GridHeight));

        private float RandomFloat() => (float)_random.NextDouble();

        private float RandomRange(float min, float max) => min + RandomFloat() * (max - min);

        private float RandomAngle() => RandomFloat() * TwoPi;

        private float RandomDirectionInterval() =>
            RandomRange(Settings.MinDirectionChangeInterval, Settings.MaxDirectionChangeInterval);

        private float RandomSugarSpawnInterval() =>
            RandomRange(Settings.MinSugarSpawnInterval, Settings.MaxSugarSpawnInterval);

        private static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

        private static float TurnTowards(float current, float target, float maxDelta)
        {
            float delta = WrapAngle(target - current);
            return WrapAngle(current + Clamp(delta, -maxDelta, maxDelta));
        }

        /// <summary>Wraps an angle into [-PI, PI).</summary>
        private static float WrapAngle(float radians)
        {
            radians = (radians + MathF.PI) % TwoPi;
            if (radians < 0f) radians += TwoPi;
            return radians - MathF.PI;
        }

        private static float Sq(float v) => v * v;

        private static float Clamp(float value, float min, float max) =>
            value < min ? min : value > max ? max : value;
    }
}
