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

        internal Colony(int id, ColonySettings settings, float nestRadius)
        {
            Id = id;
            Name = settings.Name;
            ColorHex = settings.ColorHex;
            NestPosition = settings.NestPosition;
            NestRadius = nestRadius;
            SpeedMultiplier = settings.SpeedMultiplier;
            SenseMultiplier = settings.SenseMultiplier;
            ThieveryMultiplier = settings.ThieveryMultiplier;
            PushMultiplier = settings.PushMultiplier;
            Aggression = settings.Aggression;
        }

        public int Id { get; }

        public string Name { get; }

        /// <summary>Display colour as "#RRGGBB" (Unity: ColorUtility.TryParseHtmlString).</summary>
        public string ColorHex { get; }

        /// <summary>Centre of the nest, in grid units.</summary>
        public Vec2 NestPosition { get; }

        /// <summary>A carrying ant delivers its sugar once it gets within this distance of the nest centre.</summary>
        public float NestRadius { get; }

        /// <summary>See <see cref="ColonySettings.SpeedMultiplier"/>.</summary>
        public float SpeedMultiplier { get; }

        /// <summary>See <see cref="ColonySettings.SenseMultiplier"/>.</summary>
        public float SenseMultiplier { get; }

        /// <summary>See <see cref="ColonySettings.ThieveryMultiplier"/>.</summary>
        public float ThieveryMultiplier { get; }

        /// <summary>See <see cref="ColonySettings.PushMultiplier"/>.</summary>
        public float PushMultiplier { get; }

        /// <summary>See <see cref="ColonySettings.Aggression"/>.</summary>
        public float Aggression { get; }

        public IReadOnlyList<Ant> Ants => _ants;

        /// <summary>The sugar cubes stored at this nest (no particular order).</summary>
        public IReadOnlyList<Sugar> Stock => _stock;

        /// <summary>How many sugar cubes are stored at this nest.</summary>
        public int StockCount => _stock.Count;

        /// <summary>Distance from the nest centre to the furthest corner of any stored cube (0 if empty).</summary>
        public float StockExtent { get; private set; }

        internal void AddAnt(Ant ant) => _ants.Add(ant);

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

        public override string ToString() => $"{Name} colony ({_ants.Count} ants, {StockCount} sugar)";
    }
}
