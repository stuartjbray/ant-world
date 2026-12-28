# Ant World

Four ant colonies, each with its own personality, forage for clusters of sugar among wiggly walls. Ants carrying sugar lay pheromone trails in their colony's colour, and their nestmates follow them. They pile the sugar at their nests, steal from each other and fight when they meet. Fights wear ants down until they die. Decaying sugar at a nest hatches new ants, and nests grow and shrink with their colonies. Written as an engine-agnostic C# library so it can be plugged into Unity later.

| Project | Purpose |
|---|---|
| `src/AntWorld.Core` | The library. `netstandard2.1`, C# 9, no dependencies, so it is Unity-compatible. |
| `src/AntWorld.Web` | The website: the library compiled to WebAssembly (Blazor), drawn on a canvas. |
| `src/Shared` | The settings panel's fields and save format, compiled into both the website and the viewer. |
| `src/AntWorld.Viewer` | Temporary WinForms viewer with Play / Stop / Restart and a speed slider. Unity will replace it. |
| `tests/AntWorld.Core.Tests` | xunit tests for the simulation rules. |

## Run

```
dotnet run --project src/AntWorld.Web      # website, at http://localhost:5080
dotnet run --project src/AntWorld.Viewer   # desktop viewer
dotnet test
```

## Publish the website

```
dotnet publish src/AntWorld.Web -c Release -o publish
```

Upload everything in `publish/wwwroot` to any static host (GitHub Pages, Cloudflare Pages, itch.io). No server code is needed, and it works from a subfolder. On GitHub Pages, add an empty `.nojekyll` file beside `index.html`, or the `_framework` folder won't be served. Opening `index.html` straight from disk doesn't work; it has to come from a web server.

For a faster simulation and a larger download, compile ahead of time. This needs the build tools once, from an administrator terminal: `dotnet workload install wasm-tools-net10`. Then add `-p:RunAOTCompilation=true` to the publish command.

If a device can't keep up with the chosen speed, the page stays smooth, the simulation runs slower, and the toolbar shows the speed it is reaching.

## Behaviour (defaults in `SimulationSettings`)

**World**
- 800 wide × 500 deep. Positions are continuous floats with +Y up. The viewer draws 1 pixel per unit.
- Ants bounce off the world edges.

**Colonies**

Each colony starts with 50 ants. Each start or restart places the nests at random, at least `NestSpacing` (200) apart and 40 units in from the edges (`RandomNestPositions`; set it to false to use each colony's `NestPosition`). Ants start scattered at random anywhere in the world, clear of walls (`RandomStartPositions`; set it to false to start them in their nests). Because the colonies start mixed together, there is a big brawl in the first minute, and numbers recover through hatching over the next few minutes. Every colony picks fights (`Aggression = 0.35`). Personalities are set in `ColonySettings`, where 1 means normal:

| Colony | Personality | Settings |
|---|---|---|
| Red | Thieves: snatch sugar from enemy ants far more often, chase enemies carrying sugar, and spot sugar at enemy nests from twice as far away | `ThieveryMultiplier = 2` |
| Blue | Fast | `SpeedMultiplier = 1.4` |
| Green | Keen senses: notice sugar and enemies from further away | `SenseMultiplier = 1.6` |
| Purple | Very aggressive: usually looking for a fight, heading for any enemy they sense, and shove and hurt twice as hard | `Aggression = 0.8`, `PushMultiplier = 2` |

**Sensing**
- Ants notice sugar and enemies within `SenseRadius`, which is 30 units before colony multipliers.
- Priorities while searching: an enemy to fight or rob, then visible sugar, then the colony's trail, then wandering.

**Walls**
- Each start or restart tries to place 30 thin, wiggly, impassable walls at random, each 120–420 units long. Usually 26–27 fit. A wall stops growing when it would bend too far or come near another wall, so most are 120–300 long.
- Walls keep clear of nests and of each other, and never curl round on themselves, so ants can't get trapped.
- An ant that bumps into a wall follows it for a moment, then heads for its target again. If it hits the wall again soon after, it keeps going the same way round, for longer each time.

**Nests**
- A nest's area is `NestAreaPerAnt` (2π) × its living ants, so the nest grows and shrinks with the colony. That is radius 10 at 50 ants, and never smaller than `MinNestRadius` (5).

**Sugar**
- Sugar comes in clusters of 5–10 cubes (`MinSugarClusterSize`, `MaxSugarClusterSize`). An ant carries one cube, so a cluster takes several trips.
- 80 cubes are scattered in clusters at the start.
- Cluster sites favour spots far from nests. Each site is the best of `SugarSpotCandidates` (4) random spots, taking the one furthest from its nearest nest.
- A new cluster appears every 3–8 s while fewer than 100 cubes are on the ground. A cluster that would go over the cap is made smaller. Population feedback changes this rate (see **Population** below).

**Pheromone trails**
- Each colony has a `PheromoneMap`: a grid of 4-unit cells (`PheromoneCellSize`) holding trail strength.
- An ant that picks up or snatches sugar lays its colony's pheromone all the way home. Its trail starts at full strength and weakens on the way (`PheromoneTrailFade`, 15 s), so a trail is strongest at the sugar.
- Laid pheromone evaporates (`PheromoneLifetime`, 60 s). This must be slower than the trail fade, or the older sugar end would have evaporated more and the trail would point at the nest instead.
- A searching ant that sees no sugar or target smells for its own colony's pheromone `PheromoneSenseDistance` away. Each smell takes the strongest cell in a 3×3 patch, so a thin, wobbly trail isn't missed. Enemy trails are ignored.
- Not yet on a trail, the ant smells all round (16 directions) and turns toward the strongest smell, preferring directions away from its nest by up to 40%. New sugar spawns far from nests, so this sends it along the trail toward the food.
- Once following, it smells only in a fan ahead of the way it chose to go, so it tracks along the trail without doubling back.
- When nothing ahead smells any more and there is no sugar, the trail has ended. The ant wanders off and ignores trails for 8 s; otherwise ants would circle stale trail ends until they evaporate.

**Searching**
- An ant wanders and picks a new random direction every 4–8 s.
- When it senses sugar, it stumbles toward it and picks it up on contact. That sugar can be on the ground or stored at an enemy nest.

**Dropping off**
- A carrying ant stumbles home, laying its trail.
- At the nest it drops the cube at the free spot closest to itself, never overlapping other sugar. Piles grow on the side where ants arrive.

**Decay**
- Sugar stored at a nest fades from white to black over `StoredSugarLifetime` (120 s), then disappears, making room for more.
- Decay pauses while a cube is carried, so stolen sugar keeps the decay it already had.

**Scuffles**
- When enemies come within 5 units, both lean in and shove each other for 0.8 s.
- Then each walks off roughly away from the other and ignores enemies for 1.5 s.

**Snatching**
- If exactly one ant in a scuffle was carrying sugar, the other may snatch it. The chance is `SugarSnatchChance` (0.4) × the thief's `ThieveryMultiplier`.

**Health and death**
- Ants start with `AntMaxHealth` (100) health. At the end of every scuffle each ant loses `FightDamage` (25) × the opponent colony's `PushMultiplier`. That is 4 fights to die, or 2 against Purple.
- An ant at 0 health dies where it stands. Its body leaves a fresh sugar cube on the ground, and it drops any cube it was carrying.
- Dead ants lie still and fade away over `DeadAntFadeTime` (3 s). Other ants ignore them.

**Births**
- Each time 5 cubes (`SugarPerNewAnt`) have decayed at a nest, a new full-health ant hatches there.

**Population**
- New ground sugar keeps the colonies near their starting size. The spawn rate is multiplied by 1 + `PopulationFeedback` (4) × (1 − living ants ÷ starting ants), clamped to 0…`MaxSugarSpawnBoost` (4). So when ants are scarce, sugar appears faster and the ground cap rises with it. With 25% too many ants, no sugar appears at all.
- This feedback favours no colony, so colonies compete for the same sugar. One that falls behind gathers less, hatches fewer ants and can die out. `Colony.IsExtinct` means no living ants and no stored sugar left to hatch more.
- In six 60-minute test runs, the first colony died out after 14–53 minutes, and usually one or two survivors remained after an hour. Purple, which hits twice as hard, survived every time.

**Clumsiness**
- Every ant's heading wobbles at random (`Clumsiness`), and its turning speed is limited (`TurnRate`).

**Controls**
- `Play()` / `Stop()` resume and pause.
- `Restart()` creates new walls, brings every colony back to its starting size at full health (scattered at random again), empties the nests, clears the trails, scatters fresh sugar and plays.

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
    private readonly List<Transform> _nests = new List<Transform>();

    void Start()
    {
        _sim = new AntSimulation(new SimulationSettings());

        foreach (var colony in _sim.Colonies)
        {
            var nest = Instantiate(nestPrefab, transform);
            nest.transform.localPosition = ToUnity(colony.NestPosition);
            Tint(nest, colony.ColorHex);
            _nests.Add(nest.transform);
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

        // Nests grow and shrink with their colony (scale a unit-diameter prefab).
        foreach (var colony in _sim.Colonies)
            _nests[colony.Id].localScale = Vector3.one * (colony.NestRadius * 2f);

        // Trails: colony.Pheromones[x, y] for x < Width, y < Height, each cell CellSize units, +Y up.
        // Copy into a Texture2D per colony (or one blended texture) and stretch it over the world.

        // Ants[i].Id == i. The list grows when more ants are alive (or fading) at once than ever before.
        // Faded-away ants are hidden and their objects reused for newborns, possibly of another colony.
        while (_ants.Count < _sim.Ants.Count)
            _ants.Add(Instantiate(antPrefab, transform).transform);
        foreach (var ant in _sim.Ants)
        {
            var t = _ants[ant.Id];
            t.gameObject.SetActive(!ant.IsGone);
            if (ant.IsGone) continue;
            t.localPosition = ToUnity(ant.Position);
            t.localRotation = Quaternion.Euler(0f, 0f, ant.Heading * Mathf.Rad2Deg);
            Tint(t.gameObject, ant.Colony.ColorHex, ant.Visibility); // Visibility falls to 0 as a dead ant fades
            // ant.Health, IsAlive, IsScuffling, IsCarryingSugar, IsLookingForFight, IsFollowingWall are there for animations.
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

    static void Tint(GameObject go, string hex, float alpha = 1f)
    {
        if (ColorUtility.TryParseHtmlString(hex, out var color))
        {
            color.a = alpha;
            go.GetComponentInChildren<SpriteRenderer>().color = color;
        }
    }

    // Hook these up to UI buttons.
    public void Play() => _sim.Play();
    public void Stop() => _sim.Stop();
    public void Restart() { _sim.Restart(); BuildWalls(); } // walls are new after a restart
}
```

`Colony` objects and their `Id`s stay the same for the simulation's lifetime. `Ant` objects are never discarded. A faded-away ant's object (and `Id`) is reused for a newborn, which may belong to a different colony, so read `ant.Colony` every frame. Walls are replaced on every restart.
