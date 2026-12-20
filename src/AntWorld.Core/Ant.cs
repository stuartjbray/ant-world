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
    /// Ant objects are pooled: once a dead ant has faded away (<see cref="IsGone"/>) the object is reused for
    /// a newborn ant, possibly of another colony, keeping its <see cref="Id"/>. A view can map Id -> visual once,
    /// but should re-read <see cref="Colony"/> each frame.
    /// </summary>
    public sealed class Ant
    {
        internal Ant(int id, Colony colony)
        {
            Id = id;
            Colony = colony;
        }

        /// <summary>Index of this ant in <see cref="AntSimulation.Ants"/>.</summary>
        public int Id { get; }

        /// <summary>The colony this ant belongs to. Can change when a faded-away ant object is reused.</summary>
        public Colony Colony { get; internal set; }

        /// <summary>Hit points, from <see cref="SimulationSettings.AntMaxHealth"/> down to 0. Each fight takes some away.</summary>
        public float Health { get; internal set; }

        /// <summary>False once the ant has died. Dead ants lie still, fading away, and take no part in anything.</summary>
        public bool IsAlive { get; internal set; } = true;

        /// <summary>1 while alive; falls to 0 as a dead ant fades away. Use it as the ant's opacity.</summary>
        public float Visibility { get; internal set; } = 1f;

        /// <summary>True once a dead ant has faded away completely. Hide it; the object may be reused later.</summary>
        public bool IsGone => !IsAlive && Visibility <= 0f;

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

        /// <summary>True for a guard: it stays by its nest and attacks enemies that come near.</summary>
        public bool IsGuard { get; internal set; }

        /// <summary>True while an aggressive ant is heading for any enemy it can sense.</summary>
        public bool IsLookingForFight { get; internal set; }

        /// <summary>True while a searching ant is following its colony's pheromone trail toward sugar.</summary>
        public bool IsFollowingTrail { get; internal set; }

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
        internal Vec2 WallNormal;          // away from the wall being followed, at the last contact
        internal float TimeSinceWallContact;
        internal float WallClearTimeLeft;
        internal float SenseTimeLeft;       // seconds until a trail-less ant next sniffs all round for a trail
        internal Vec2 TrailAnchor;          // where the ant was at the last trail-progress check
        internal float TrailAnchorTime;     // seconds since then   // a carrying ant keeps going straight past a wall end for this long before turning home
        internal float TrailIgnoreTime;    // after a trail led nowhere, ignore trails for a while
        internal float TrailStrength;
        internal float TrailHeading;       // the way along the trail a following ant chose to go      // pheromone laid per second while carrying; fades on the way home

        public override string ToString() =>
            IsAlive ? $"{Colony.Name} ant {Id} @ {Position} ({State}, {Health:0} hp)"
            : IsGone ? $"{Colony.Name} ant {Id} (gone)"
            : $"{Colony.Name} ant {Id} @ {Position} (dead)";
    }
}
