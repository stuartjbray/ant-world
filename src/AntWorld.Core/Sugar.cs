namespace AntWorld.Core
{
    /// <summary>
    /// A sugar cube. While it exists it is in exactly one place: on the ground, carried by an ant,
    /// or stored at a colony's nest (where enemy ants can steal it).
    /// Stored sugar slowly decays (<see cref="Freshness"/> falls to 0) and then disappears; the object is
    /// later reused for newly appearing sugar, keeping its <see cref="Id"/>.
    /// </summary>
    public sealed class Sugar
    {
        private Vec2 _restingPosition;

        internal Sugar(int id)
        {
            Id = id;
        }

        /// <summary>Index of this cube in <see cref="AntSimulation.Sugar"/>.</summary>
        public int Id { get; }

        /// <summary>
        /// Centre of the cube: on the ground, at its spot in a nest's pile, or at the carrying ant's position.
        /// </summary>
        public Vec2 Position
        {
            get => CarriedBy?.Position ?? _restingPosition;
            internal set => _restingPosition = value;
        }

        /// <summary>
        /// 1 = fresh (white), falling to 0 = fully decayed (black) while stored at a nest.
        /// Decay pauses while the cube is carried or on the ground.
        /// </summary>
        public float Freshness { get; internal set; } = 1f;

        /// <summary>True once the cube has decayed away. Hide it; the object may be reused later.</summary>
        public bool IsDecayed { get; internal set; }

        /// <summary>The ant carrying this cube, or null.</summary>
        public Ant? CarriedBy { get; internal set; }

        /// <summary>The colony whose nest this cube is stored at, or null.</summary>
        public Colony? StoredIn { get; internal set; }

        public bool IsCarried => CarriedBy != null;

        public bool IsStored => StoredIn != null;

        /// <summary>Lying on the ground, free for any ant to pick up.</summary>
        public bool IsOnGround => !IsDecayed && CarriedBy == null && StoredIn == null;

        public override string ToString() =>
            IsDecayed ? $"Sugar {Id} (decayed)"
            : IsCarried ? $"Sugar {Id} carried by ant {CarriedBy!.Id}"
            : IsStored ? $"Sugar {Id} stored at {StoredIn!.Name} nest @ {Position}"
            : $"Sugar {Id} @ {Position}";
    }
}
