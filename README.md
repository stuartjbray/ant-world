# Ant World

Four ant colonies, each with its own personality, forage for sugar among wiggly walls. They pile the sugar at their nests, steal from each other and scuffle when they meet. Written as an engine-agnostic C# library so it can be plugged into Unity later.

| Project | Purpose |
|---|---|
| `src/AntWorld.Core` | The library. `netstandard2.1`, C# 9, no dependencies, so it is Unity-compatible. |
| `src/AntWorld.Viewer` | Temporary WinForms viewer with Play / Stop / Restart and a speed slider. Unity will replace it. |
| `tests/AntWorld.Core.Tests` | xunit tests for the simulation rules. |

## Run

```
dotnet run --project src/AntWorld.Viewer
dotnet test
```

## Behaviour (defaults in `SimulationSettings`)

**World**
- 800 wide × 500 deep. Positions are continuous floats with +Y up. The viewer draws 1 pixel per unit.
- Ants bounce off the world edges.

**Colonies**

Each colony has 50 ants and a nest near one corner. Ants start inside their nest. Personalities are set in `ColonySettings`, where 1 means normal:

| Colony | Personality | Settings |
|---|---|---|
| Red | Thieves: snatch sugar from enemy ants far more often, chase enemies carrying sugar, and spot sugar at enemy nests from twice as far away | `ThieveryMultiplier = 2` |
| Blue | Fast | `SpeedMultiplier = 1.4` |
| Green | Keen senses: notice sugar and enemies from further away | `SenseMultiplier = 1.6` |
| Purple | Aggressive: often go looking for a fight and head for any enemy they sense, and shove twice as hard | `Aggression = 0.5`, `PushMultiplier = 2` |

**Sensing**
- Ants notice sugar and enemies within `SenseRadius`, which is 30 units before colony multipliers.

**Walls**
- Each start or restart places 10 thin, wiggly, impassable walls at random, each 40–140 units long.
- Walls keep clear of nests and of each other, and never curl round on themselves, so ants can't get trapped.
- An ant that bumps into a wall follows it for a moment, then heads for its target again. If it hits the wall again soon after, it keeps going the same way round, for longer each time.

**Sugar**
- 80 cubes are scattered at the start.
- More appear at random spots every 0.3–1.2 s while fewer than 100 are on the ground.

**Searching**
- An ant wanders and picks a new random direction every 4–8 s.
- When it senses sugar, it stumbles toward it and picks it up on contact. That sugar can be on the ground or stored at an enemy nest.

**Dropping off**
- A carrying ant stumbles home.
- At the nest it drops the cube at the free spot closest to itself, never overlapping other sugar. Piles grow on the side where ants arrive.

**Decay**
- Sugar stored at a nest fades from white to black over `StoredSugarLifetime` (120 s), then disappears, making room for more.
- Decay pauses while a cube is carried, so stolen sugar keeps the decay it already had.

**Scuffles**
- When enemies come within 5 units, both lean in and shove each other for 0.8 s.
- Then each walks off roughly away from the other and ignores enemies for 2.5 s.

**Snatching**
- If exactly one ant in a scuffle was carrying sugar, the other may snatch it. The chance is `SugarSnatchChance` (0.4) × the thief's `ThieveryMultiplier`.

**Clumsiness**
- Every ant's heading wobbles at random (`Clumsiness`), and its turning speed is limited (`TurnRate`).

**Controls**
- `Play()` / `Stop()` resume and pause.
- `Restart()` creates new walls, puts the ants back at their nests, empties the nests, scatters fresh sugar and plays.

**Time step**
- The simulation runs in fixed 1/60 s steps inside, so results don't depend on frame rate.
- If `Seed` is set, every restart replays the same run, walls included.

## Using it in Unity

Build `AntWorld.Core` and copy `AntWorld.Core.dll` into `Assets/Plugins/`, or copy the `.cs` files into `Assets/Scripts/`. Then:

```csharp
using System.Collections.Generic;
using System.Linq;
using AntWorld.Core;
using UnityEngine;

public class AntWorldBehaviour : MonoBehaviour
{
    public GameObject antPrefab, sugarPrefab, nestPrefab;
    public LineRenderer wallPrefab;
    private AntSimulation _sim;
    private readonly List<Transform> _ants = new List<Transform>();
    private readonly List<SpriteRenderer> _sugar = new List<SpriteRenderer>();
    private readonly List<LineRenderer> _walls = new List<LineRenderer>();

    void Start()
    {
        _sim = new AntSimulation(new SimulationSettings());

        foreach (var colony in _sim.Colonies)
        {
            var nest = Instantiate(nestPrefab, transform);
            nest.transform.localPosition = ToUnity(colony.NestPosition);
            Tint(nest, colony.ColorHex);
        }
        foreach (var ant in _sim.Ants)
        {
            var go = Instantiate(antPrefab, transform);
            Tint(go, ant.Colony.ColorHex);
            _ants.Add(go.transform);
        }
        BuildWalls();
        _sim.Play();
    }

    void BuildWalls()
    {
        foreach (var line in _walls) Destroy(line.gameObject);
        _walls.Clear();
        foreach (var wall in _sim.Walls)
        {
            var line = Instantiate(wallPrefab, transform);
            line.useWorldSpace = false;
            line.widthMultiplier = wall.Thickness;
            line.positionCount = wall.Points.Count;
            line.SetPositions(wall.Points.Select(ToUnity).ToArray());
            _walls.Add(line);
        }
    }

    void Update()
    {
        _sim.Update(Time.deltaTime);

        foreach (var ant in _sim.Ants)
        {
            var t = _ants[ant.Id];
            t.localPosition = ToUnity(ant.Position);
            t.localRotation = Quaternion.Euler(0f, 0f, ant.Heading * Mathf.Rad2Deg);
            // ant.IsScuffling, IsCarryingSugar, IsLookingForFight, IsFollowingWall are there for animations.
        }

        // Sugar[i].Id == i. The list grows when more cubes exist at once than ever before. Decayed cubes
        // are hidden and their objects reused for new sugar. Restart resets the list.
        while (_sugar.Count < _sim.Sugar.Count)
            _sugar.Add(Instantiate(sugarPrefab, transform).GetComponent<SpriteRenderer>());
        for (int i = 0; i < _sugar.Count; i++)
        {
            bool visible = i < _sim.Sugar.Count && !_sim.Sugar[i].IsDecayed;
            _sugar[i].gameObject.SetActive(visible);
            if (!visible) continue;
            var sugar = _sim.Sugar[i];
            _sugar[i].transform.localPosition = ToUnity(sugar.Position); // ground, nest pile, or its carrier
            _sugar[i].color = Color.Lerp(Color.black, Color.white, sugar.Freshness);
        }
    }

    static Vector3 ToUnity(Vec2 p) => new Vector3(p.X, p.Y, 0f);

    static void Tint(GameObject go, string hex)
    {
        if (ColorUtility.TryParseHtmlString(hex, out var color))
            go.GetComponentInChildren<SpriteRenderer>().color = color;
    }

    // Hook these up to UI buttons.
    public void Play() => _sim.Play();
    public void Stop() => _sim.Stop();
    public void Restart() { _sim.Restart(); BuildWalls(); } // walls are new after a restart
}
```

`Ant` and `Colony` objects, and their `Id`s, stay the same across restarts. Walls are replaced on every restart.
