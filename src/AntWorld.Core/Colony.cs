using System;
using System.Collections.Generic;

namespace AntWorld.Core
{
    /// <summary>
    /// A colony of ants with a nest. Sugar brought home is dropped at the free spot closest to the
    /// delivering ant, so the pile grows wherever ants arrive. Stored sugar slowly decays and disappears.
    /// Enemy ants can steal any cube from the pile.
    /// </summary>
    public sealed class Colony
    {
        private readonly List<Ant> _ants = new List<Ant>();
        private readonly List<Sugar> _stock = new List<Sugar>();

        private float _nestAreaPerAnt;
        private float _minNestRadius;
        private int _livingAntCount;

        internal Colony(int id, ColonySettings settings, float nestAreaPerAnt, float minNestRadius)
        {
            _nestAreaPerAnt = nestAreaPerAnt;
            _minNestRadius = minNestRadius;
            Id = id;
            Name = settings.Name;
            ColorHex = settings.ColorHex;
            NestPosition = settings.NestPosition;
            UpdateNestRadius();
            ApplyPersonality(settings);
        }

        internal void SetNestSizing(float nestAreaPerAnt, float minNestRadius)
        {
            _nestAreaPerAnt = nestAreaPerAnt;
            _minNestRadius = minNestRadius;
            UpdateNestRadius();
        }

        /// <summary>Copies the personality multipliers (not name, colour, nest or ant count) from settings.</summary>
        internal void ApplyPersonality(ColonySettings settings)
        {
            SpeedMultiplier = settings.SpeedMultiplier;
            SenseMultiplier = settings.SenseMultiplier;
            ThieveryMultiplier = settings.ThieveryMultiplier;
            PushMultiplier = settings.PushMultiplier;
            Aggression = settings.Aggression;
            PheromoneStrength = settings.PheromoneStrength;
            GuardFraction = settings.GuardFraction;
        }

        public int Id { get; }

        public string Name { get; }

        /// <summary>Display colour as "#RRGGBB" (Unity: ColorUtility.TryParseHtmlString).</summary>
        public string ColorHex { get; }

        /// <summary>Centre of the nest, in grid units. Chosen at random on every (re)start if RandomNestPositions is on.</summary>
        public Vec2 NestPosition { get; internal set; }

        /// <summary>
        /// A carrying ant delivers its sugar once it gets within this distance of the nest centre. The nest's
        /// area is NestAreaPerAnt x the number of living ants, so it grows and shrinks with the colony.
        /// </summary>
        public float NestRadius { get; private set; }

        /// <summary>This colony's pheromone trails, laid by ants carrying sugar home.</summary>
        public PheromoneMap Pheromones { get; internal set; } = null!;

        /// <summary>See <see cref="ColonySettings.SpeedMultiplier"/>.</summary>
        public float SpeedMultiplier { get; private set; }

        /// <summary>See <see cref="ColonySettings.SenseMultiplier"/>.</summary>
        public float SenseMultiplier { get; private set; }

        /// <summary>See <see cref="ColonySettings.ThieveryMultiplier"/>.</summary>
        public float ThieveryMultiplier { get; private set; }

        /// <summary>See <see cref="ColonySettings.PushMultiplier"/>.</summary>
        public float PushMultiplier { get; private set; }

        /// <summary>See <see cref="ColonySettings.Aggression"/>.</summary>
        public float Aggression { get; private set; }

        /// <summary>See <see cref="ColonySettings.PheromoneStrength"/>.</summary>
        public float PheromoneStrength { get; private set; }

        /// <summary>See <see cref="ColonySettings.GuardFraction"/>.</summary>
        public float GuardFraction { get; private set; }

        /// <summary>This colony's ants that are alive or still fading away after death.</summary>
        public IReadOnlyList<Ant> Ants => _ants;

        /// <summary>How many of this colony's ants are alive.</summary>
        public int LivingAntCount
        {
            get => _livingAntCount;
            internal set
            {
                _livingAntCount = value;
                UpdateNestRadius();
            }
        }

        private void UpdateNestRadius() =>
            NestRadius = MathF.Max(_minNestRadius, MathF.Sqrt(_nestAreaPerAnt * _livingAntCount / MathF.PI));

        /// <summary>No living ants and no stored sugar left to hatch more: the colony is gone for good (until a restart).</summary>
        public bool IsExtinct => LivingAntCount == 0 && StockCount == 0;

        /// <summary>The population the colony started with; new sugar is steered toward keeping it there.</summary>
        public int TargetPopulation { get; internal set; }

        /// <summary>Stored cubes that have decayed since the last newborn ant (a new ant hatches every SugarPerNewAnt).</summary>
        public int DecayedSinceLastBirth { get; internal set; }

        /// <summary>The sugar cubes stored at this nest (no particular order).</summary>
        public IReadOnlyList<Sugar> Stock => _stock;

        /// <summary>How many sugar cubes are stored at this nest.</summary>
        public int StockCount => _stock.Count;

        /// <summary>Distance from the nest centre to the furthest corner of any stored cube (0 if empty).</summary>
        public float StockExtent { get; private set; }

        internal void AddAnt(Ant ant) => _ants.Add(ant);

        internal void RemoveAnt(Ant ant) => _ants.Remove(ant);

        internal void ClearAnts() => _ants.Clear();

        internal void AddToStock(Sugar sugar, Vec2 position, float cubeSize)
        {
            sugar.CarriedBy = null;
            sugar.StoredIn = this;
            sugar.Position = position;
            _stock.Add(sugar);
            StockExtent = MathF.Max(StockExtent, CubeReach(sugar, cubeSize));
        }

        internal void RemoveFromStock(Sugar sugar, float cubeSize)
        {
            if (!_stock.Remove(sugar))
                throw new InvalidOperationException($"{sugar} is not stored at the {Name} nest.");
            sugar.StoredIn = null;

            StockExtent = 0f;
            foreach (var s in _stock)
                StockExtent = MathF.Max(StockExtent, CubeReach(s, cubeSize));
        }

        internal void ClearStock()
        {
            _stock.Clear();
            StockExtent = 0f;
        }

        private float CubeReach(Sugar sugar, float cubeSize) =>
            Vec2.Distance(sugar.Position, NestPosition) + cubeSize * 0.7072f;

        public override string ToString() => $"{Name} colony ({LivingAntCount} ants, {StockCount} sugar)";
    }
}
