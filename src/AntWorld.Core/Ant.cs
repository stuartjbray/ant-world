namespace AntWorld.Core
{
    /// <summary>What an ant is trying to do.</summary>
    public enum AntState
    {
        /// <summary>Wandering, looking for sugar.</summary>
        Searching,

        /// <summary>Carrying sugar back to its colony's nest.</summary>
        ReturningToNest,
    }

    /// <summary>
    /// A single ant agent. State is read-only from outside; only <see cref="AntSimulation"/> changes it.
    /// The same Ant instances are reused across restarts, so a view can map Id -> visual once.
    /// </summary>
    public sealed class Ant
    {
        internal Ant(int id, Colony colony)
        {
            Id = id;
            Colony = colony;
        }

        /// <summary>Stable index of this ant across all colonies (0..total-1).</summary>
        public int Id { get; }

        /// <summary>The colony this ant belongs to.</summary>
        public Colony Colony { get; }

        /// <summary>Position in grid units, within [0, GridWidth] x [0, GridHeight].</summary>
        public Vec2 Position { get; internal set; }

        /// <summary>Facing in radians (counter-clockwise from +X).</summary>
        public float Heading { get; internal set; }

        /// <summary>Unit vector the ant is facing.</summary>
        public Vec2 Direction => Vec2.FromAngle(Heading);

        /// <summary>Walking speed in grid units per second.</summary>
        public float Speed { get; internal set; }

        /// <summary>Searching for sugar or bringing it home.</summary>
        public AntState State { get; internal set; }

        /// <summary>The sugar this ant is carrying, or null.</summary>
        public Sugar? CarriedSugar { get; internal set; }

        public bool IsCarryingSugar => CarriedSugar != null;

        /// <summary>The enemy ant this one is currently shoving, or null.</summary>
        public Ant? ScuffleOpponent { get; internal set; }

        /// <summary>True while pushing and shoving an enemy ant.</summary>
        public bool IsScuffling => ScuffleOpponent != null;

        /// <summary>Seconds until a searching ant picks a new random direction.</summary>
        public float TimeUntilDirectionChange { get; internal set; }

        /// <summary>How far away this ant notices sugar and enemies (includes its colony's multiplier).</summary>
        public float SenseRadius { get; internal set; }

        /// <summary>True while an aggressive ant is heading for any enemy it can sense.</summary>
        public bool IsLookingForFight { get; internal set; }

        /// <summary>True while the ant is following a wall it bumped into, before heading for its target again.</summary>
        public bool IsFollowingWall => DetourTimeLeft > 0f;

        /// <summary>True if the other ant belongs to a different colony.</summary>
        public bool IsEnemyOf(Ant other) => other.Colony != Colony;

        // Simulation-internal state.
        internal Vec2 PushVelocity;
        internal float ScuffleTimeLeft;
        internal float EncounterCooldown;
        internal float DetourTimeLeft;
        internal int DetourSide;           // +1 / -1: which way along the wall it is following
        internal int DetourStreak;         // wall hits in quick succession; each one follows the wall for longer
        internal float TimeSinceDetour = float.MaxValue;

        public override string ToString() => $"{Colony.Name} ant {Id} @ {Position} ({State})";
    }
}
