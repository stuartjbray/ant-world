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
    ///    Aggressive colonies sometimes go looking for a fight instead and head for the nearest enemy.
    ///  - ReturningToNest: stumbles home and drops the cube at the free spot nearest to itself
    ///    (never overlapping other sugar), then heads out again.
    ///  - Meeting an enemy: both ants stop, lean in and shove each other for a moment, then walk off
    ///    roughly away from each other and ignore enemies for a short cooldown. If only one of them was
    ///    carrying sugar, the other may snatch it and take it home instead.
    ///  - Walls: ants can't pass through. On bumping into one they follow it for a moment, then try again.
    /// Clumsiness comes from a random wobble on the heading plus a limited turn rate.
    /// New sugar appears at random spots while fewer than MaxGroundSugar cubes are on the ground.
    /// Sugar stored at a nest slowly decays and disappears, making room for more.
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
        private const float WallSegmentLength = 4f;     // walls are built from segments this long
        private const float WallEdgeMargin = 15f;       // walls stay this far inside the world edges
        private const float WallGap = 15f;              // walls keep this far from each other and from themselves,
                                                        // so they never cross or curl into pockets ants can't escape
        private const float MaxWallTurn = MathF.PI * 1.1f; // total bend allowed along one wall (no spirals)
        private const float DropSearchStep = 0.5f;      // resolution when searching for a free spot to drop sugar

        private static readonly float Sqrt3 = MathF.Sqrt(3f);

        private readonly Colony[] _colonies;
        private readonly Ant[] _ants;
        private readonly List<Sugar> _sugar = new List<Sugar>();          // every cube object, indexed by Id
        private readonly List<Sugar> _groundSugar = new List<Sugar>();    // cubes lying on the ground
        private readonly Stack<Sugar> _decayedSugar = new Stack<Sugar>(); // decayed cubes, reused for new sugar
        private readonly List<Wall> _walls = new List<Wall>();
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
            var ants = new List<Ant>();
            for (int c = 0; c < _colonies.Length; c++)
            {
                var colony = new Colony(c, Settings.Colonies[c], Settings.NestRadius);
                for (int n = 0; n < Settings.Colonies[c].AntCount; n++)
                {
                    var ant = new Ant(ants.Count, colony);
                    colony.AddAnt(ant);
                    ants.Add(ant);
                }
                _colonies[c] = colony;
            }
            _ants = ants.ToArray();

            Reset();
        }

        /// <summary>A copy of the settings this simulation was created with.</summary>
        public SimulationSettings Settings { get; }

        /// <summary>All colonies. Stable for the simulation's lifetime.</summary>
        public IReadOnlyList<Colony> Colonies => _colonies;

        /// <summary>All ants of all colonies, indexed by <see cref="Ant.Id"/>. Stable for the simulation's lifetime.</summary>
        public IReadOnlyList<Ant> Ants => _ants;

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

            GenerateWalls();

            foreach (var colony in _colonies)
                colony.ClearStock();

            foreach (var ant in _ants)
            {
                // Start inside the nest, facing outwards.
                float angle = RandomAngle();
                float distance = MathF.Sqrt(RandomFloat()) * Settings.NestRadius;
                ant.Position = ClampToWorld(ant.Colony.NestPosition + Vec2.FromAngle(angle) * distance);
                ant.Heading = angle;
                ant.Speed = Settings.AntSpeed * ant.Colony.SpeedMultiplier;
                ant.SenseRadius = Settings.SenseRadius * ant.Colony.SenseMultiplier;
                ant.State = AntState.Searching;
                ant.CarriedSugar = null;
                ant.ScuffleOpponent = null;
                ant.ScuffleTimeLeft = 0f;
                ant.EncounterCooldown = 0f;
                ant.DetourTimeLeft = 0f;
                ant.DetourSide = 0;
                ant.DetourStreak = 0;
                ant.TimeSinceDetour = float.MaxValue;
                ant.PushVelocity = Vec2.Zero;
                ant.TimeUntilDirectionChange = RandomDirectionInterval();
                ant.IsLookingForFight = RandomFloat() < ant.Colony.Aggression;
            }

            _sugar.Clear();
            _groundSugar.Clear();
            _decayedSugar.Clear();
            for (int i = 0; i < Settings.InitialSugarCount; i++)
                SpawnSugarAt(RandomSugarSpot());
            _timeUntilSugarSpawn = RandomSugarSpawnInterval();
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

            foreach (var ant in _ants)
                UpdateAnt(ant, h);

            StartNewScuffles();
            ElapsedTime += h;
        }

        private void SpawnSugarOverTime(float h)
        {
            _timeUntilSugarSpawn -= h;
            if (_timeUntilSugarSpawn > 0f) return;

            _timeUntilSugarSpawn = RandomSugarSpawnInterval();
            if (_groundSugar.Count < Settings.MaxGroundSugar)
                SpawnSugarAt(RandomSugarSpot());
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
                        MaybeSnatchSugar(ant, opponent);
                    EndScuffle(ant);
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

            Wobble(ant, h);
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

            // While following a wall, keep doing that rather than steering straight back into it.
            if (ant.IsFollowingWall) return;

            float? targetAngle = null;
            if (ant.State == AntState.ReturningToNest)
            {
                targetAngle = (ant.Colony.NestPosition - ant.Position).Angle;
            }
            else
            {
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
            }

            if (targetAngle.HasValue)
                ant.Heading = TurnTowards(ant.Heading, targetAngle.Value, Settings.TurnRate * h);
            else if (timerExpired)
                ant.Heading = RandomAngle();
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
                    if (!wall.TryGetClosestPoint(position, reach, out var closest, out float dSq)) continue;
                    hit = true;

                    var normal = dSq > 1e-10f ? (position - closest) * (1f / MathF.Sqrt(dSq)) : -Vec2.FromAngle(ant.Heading);
                    position = closest + normal * reach;

                    // Cancel any shove into the wall.
                    float pushIn = Dot(ant.PushVelocity, normal);
                    if (pushIn < 0f)
                        ant.PushVelocity -= normal * pushIn;

                    var direction = Vec2.FromAngle(ant.Heading);
                    float into = Dot(direction, normal);
                    if (into >= 0f) continue; // already moving away from the wall

                    if (ant.IsScuffling)
                    {
                        // Just slide; scuffling ants don't go wall-following.
                        ant.Heading = (direction - normal * into).Angle;
                        continue;
                    }

                    if (!ant.IsFollowingWall)
                    {
                        // Hit again soon after the last detour: keep going the same way round, for longer.
                        bool repeat = ant.TimeSinceDetour < WallStreakWindow && ant.DetourSide != 0;
                        if (repeat)
                        {
                            ant.DetourStreak = Math.Min(ant.DetourStreak + 1, MaxWallStreak);
                        }
                        else
                        {
                            // Fresh hit: slide whichever way is closer to where it was heading.
                            ant.DetourStreak = 0;
                            var slide = direction - normal * into;
                            ant.DetourSide = slide.LengthSquared < 0.04f
                                ? (RandomFloat() < 0.5f ? 1 : -1)
                                : (normal.X * slide.Y - normal.Y * slide.X >= 0f ? 1 : -1);
                        }
                        ant.DetourTimeLeft = RandomRange(MinWallFollowTime, MaxWallFollowTime) * (1 + ant.DetourStreak);
                        ant.TimeSinceDetour = 0f;
                    }

                    // Slide along the wall on the chosen side (normal rotated by +/-90 degrees).
                    var along = ant.DetourSide >= 0 ? new Vec2(-normal.Y, normal.X) : new Vec2(normal.Y, -normal.X);
                    ant.Heading = along.Angle;
                }
                if (!hit) break;
            }

            ant.Position = ClampToWorld(position);
        }

        private void HandleSugar(Ant ant)
        {
            if (ant.State == AntState.Searching)
            {
                var sugar = FindSugar(ant, Settings.PickupRadius, Settings.PickupRadius);
                if (sugar == null) return;

                if (sugar.StoredIn != null)
                    sugar.StoredIn.RemoveFromStock(sugar, Settings.SugarCubeSize); // stealing from an enemy nest
                else
                    _groundSugar.Remove(sugar);

                sugar.CarriedBy = ant;
                ant.CarriedSugar = sugar;
                ant.State = AntState.ReturningToNest;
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

        private bool CanEngage(Ant ant) => !ant.IsScuffling && ant.EncounterCooldown <= 0f;

        private void StartNewScuffles()
        {
            if (_colonies.Length < 2 || Settings.EncounterRadius <= 0f) return;

            float radiusSq = Sq(Settings.EncounterRadius);
            for (int i = 0; i < _ants.Length; i++)
            {
                var a = _ants[i];
                if (!CanEngage(a)) continue;

                for (int j = i + 1; j < _ants.Length; j++)
                {
                    var b = _ants[j];
                    if (!a.IsEnemyOf(b) || !CanEngage(b)) continue;
                    if (Vec2.DistanceSquared(a.Position, b.Position) > radiusSq) continue;

                    StartScuffle(a, b);
                    break;
                }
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
        }

        private void EndScuffle(Ant ant)
        {
            var opponent = ant.ScuffleOpponent!;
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
            foreach (var sugar in _groundSugar)
            {
                float dSq = Vec2.DistanceSquared(ant.Position, sugar.Position);
                if (dSq <= groundSq && dSq < bestSq)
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
                    if (dSq <= storeSq && dSq < bestSq)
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
            foreach (var other in _ants)
            {
                if (!ant.IsEnemyOf(other) || other.IsScuffling) continue;
                if (carryingOnly && !other.IsCarryingSugar) continue;
                float dSq = Vec2.DistanceSquared(ant.Position, other.Position);
                if (dSq <= bestSq)
                {
                    bestSq = dSq;
                    nearest = other;
                }
            }
            return nearest;
        }

        private bool NearAWall(Vec2 p, float distance)
        {
            foreach (var wall in _walls)
                if (wall.IsWithin(p, distance))
                    return true;
            return false;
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
