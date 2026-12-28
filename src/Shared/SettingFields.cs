using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntWorld.Core;

namespace AntWorld.Shared;

/// <summary>
/// The settings a settings panel offers, with their labels and ranges, and the JSON format they are saved in.
/// Compiled into both the desktop viewer and the website, so the two stay in step and can read each other's files.
/// </summary>
internal static class SettingFields
{
    /// <summary>One editable setting. Bool settings are shown as a check box and use 0 / 1.</summary>
    public sealed record Field(
        string Section, string Name, string Label, decimal Min, decimal Max, decimal Step, int Decimals,
        Func<object, float> Get, Action<object, float> Set, bool IsBool = false, string Note = "");

    public const string OnRestart = "Applies on Restart.";
    public const string RestartsNow = "Changing this restarts the simulation.";

    /// <summary>A float / int / bool property, by name, with a label made from the name.</summary>
    private static Field P<T>(string section, string name, decimal min, decimal max, decimal step, int decimals, string note = "")
    {
        var prop = typeof(T).GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                   ?? throw new ArgumentException($"No property {typeof(T).Name}.{name}");
        Func<object, float> get;
        Action<object, float> set;
        bool isBool = prop.PropertyType == typeof(bool);
        if (isBool)
        {
            get = o => (bool)prop.GetValue(o)! ? 1f : 0f;
            set = (o, v) => prop.SetValue(o, v >= 0.5f);
        }
        else if (prop.PropertyType == typeof(int))
        {
            get = o => (int)prop.GetValue(o)!;
            set = (o, v) => prop.SetValue(o, (int)MathF.Round(v));
        }
        else
        {
            get = o => (float)prop.GetValue(o)!;
            set = (o, v) => prop.SetValue(o, v);
        }
        return new Field(section, name, Words(name), min, max, step, decimals, get, set, isBool, note);
    }

    /// <summary>"MinWallLength" -> "Min wall length".</summary>
    private static string Words(string name)
    {
        var s = string.Concat(name.Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + char.ToLower(ch) : ch.ToString()));
        return s;
    }

    public static readonly Field[] ColonyFields =
    [
        P<ColonySettings>("Movement", nameof(ColonySettings.SpeedMultiplier), 0m, 5m, 0.1m, 2),
        P<ColonySettings>("Movement", nameof(ColonySettings.SenseMultiplier), 0m, 10m, 0.1m, 2),
        P<ColonySettings>("Fighting", nameof(ColonySettings.Aggression), 0m, 1m, 0.05m, 2),
        P<ColonySettings>("Fighting", nameof(ColonySettings.PushMultiplier), 0m, 5m, 0.1m, 2),
        P<ColonySettings>("Fighting", nameof(ColonySettings.ThieveryMultiplier), 0m, 10m, 0.1m, 2),
        P<ColonySettings>("Guards", nameof(ColonySettings.GuardFraction), 0m, 1m, 0.05m, 2),
        P<ColonySettings>("Pheromones", nameof(ColonySettings.PheromoneStrength), 0m, 10m, 0.05m, 2),
        P<ColonySettings>("Population", nameof(ColonySettings.AntCount), 0m, 1000m, 5m, 0, OnRestart),
    ];

    public static readonly Field[] WorldFields =
    [
        P<SimulationSettings>("World", nameof(SimulationSettings.GridWidth), 100m, 4000m, 50m, 0, RestartsNow),
        P<SimulationSettings>("World", nameof(SimulationSettings.GridHeight), 100m, 4000m, 50m, 0, RestartsNow),
        P<SimulationSettings>("World", nameof(SimulationSettings.RandomStartPositions), 0m, 1m, 1m, 0, OnRestart),
        P<SimulationSettings>("World", nameof(SimulationSettings.RandomNestPositions), 0m, 1m, 1m, 0, OnRestart),
        P<SimulationSettings>("World", nameof(SimulationSettings.NestSpacing), 0m, 1000m, 10m, 0, OnRestart),
        P<SimulationSettings>("World", nameof(SimulationSettings.NestAreaPerAnt), 0m, 200m, 0.5m, 2),
        P<SimulationSettings>("World", nameof(SimulationSettings.MinNestRadius), 1m, 100m, 1m, 1),

        P<SimulationSettings>("Walls", nameof(SimulationSettings.WallCount), 0m, 500m, 1m, 0, OnRestart),
        P<SimulationSettings>("Walls", nameof(SimulationSettings.MinWallLength), 1m, 2000m, 5m, 0, OnRestart),
        P<SimulationSettings>("Walls", nameof(SimulationSettings.MaxWallLength), 1m, 2000m, 5m, 0, OnRestart),
        P<SimulationSettings>("Walls", nameof(SimulationSettings.WallThickness), 0.5m, 50m, 0.5m, 1, OnRestart),
        P<SimulationSettings>("Walls", nameof(SimulationSettings.WallWiggliness), 0m, 2m, 0.01m, 2, OnRestart),
        P<SimulationSettings>("Walls", nameof(SimulationSettings.WallNestClearance), 0m, 500m, 5m, 0, OnRestart),

        P<SimulationSettings>("Movement", nameof(SimulationSettings.AntSpeed), 0m, 200m, 1m, 1),
        P<SimulationSettings>("Movement", nameof(SimulationSettings.SenseRadius), 0m, 500m, 5m, 0),
        P<SimulationSettings>("Movement", nameof(SimulationSettings.TurnRate), 0.1m, 30m, 0.5m, 1),
        P<SimulationSettings>("Movement", nameof(SimulationSettings.Clumsiness), 0m, 5m, 0.05m, 2),
        P<SimulationSettings>("Movement", nameof(SimulationSettings.MinDirectionChangeInterval), 0.1m, 60m, 0.5m, 1),
        P<SimulationSettings>("Movement", nameof(SimulationSettings.MaxDirectionChangeInterval), 0.1m, 60m, 0.5m, 1),
        P<SimulationSettings>("Movement", nameof(SimulationSettings.AntRadius), 0m, 10m, 0.5m, 1),

        P<SimulationSettings>("Guards", nameof(SimulationSettings.GuardOrbitDistance), 0m, 200m, 1m, 0),
        P<SimulationSettings>("Guards", nameof(SimulationSettings.GuardChaseRange), 0m, 500m, 5m, 0),
        P<SimulationSettings>("Guards", nameof(SimulationSettings.GuardRoleTolerance), 0m, 1m, 0.01m, 2),

        P<SimulationSettings>("Sugar", nameof(SimulationSettings.InitialSugarCount), 0m, 2000m, 10m, 0, OnRestart),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.MaxGroundSugar), 0m, 2000m, 10m, 0),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.MinSugarClusterSize), 1m, 100m, 1m, 0),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.MaxSugarClusterSize), 1m, 100m, 1m, 0),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.MinSugarSpawnInterval), 0.1m, 120m, 0.5m, 1),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.MaxSugarSpawnInterval), 0.1m, 120m, 0.5m, 1),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.SugarSpotCandidates), 1m, 20m, 1m, 0),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.StoredSugarLifetime), 0m, 1000m, 10m, 0),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.SugarCubeSize), 0.5m, 20m, 0.5m, 1),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.SugarGap), 0m, 10m, 0.5m, 1),
        P<SimulationSettings>("Sugar", nameof(SimulationSettings.PickupRadius), 0.1m, 20m, 0.5m, 1),

        P<SimulationSettings>("Fights", nameof(SimulationSettings.EncounterRadius), 0m, 100m, 1m, 1),
        P<SimulationSettings>("Fights", nameof(SimulationSettings.FightDamage), 0m, 1000m, 5m, 0),
        P<SimulationSettings>("Fights", nameof(SimulationSettings.ScuffleDuration), 0.05m, 10m, 0.1m, 2),
        P<SimulationSettings>("Fights", nameof(SimulationSettings.EncounterCooldown), 0m, 30m, 0.5m, 1),
        P<SimulationSettings>("Fights", nameof(SimulationSettings.SugarSnatchChance), 0m, 1m, 0.05m, 2),
        P<SimulationSettings>("Fights", nameof(SimulationSettings.PushStrength), 0m, 200m, 1m, 0),
        P<SimulationSettings>("Fights", nameof(SimulationSettings.PushDamping), 0m, 50m, 0.5m, 1),

        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneDepositRate), 0m, 20m, 0.1m, 2),
        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneTrailFade), 1m, 1000m, 5m, 0),
        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneLifetime), 1m, 1000m, 5m, 0),
        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneSenseDistance), 1m, 200m, 1m, 0),
        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneThreshold), 0.001m, 1m, 0.005m, 3),
        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneMax), 0.1m, 1000m, 1m, 1),
        P<SimulationSettings>("Pheromones", nameof(SimulationSettings.PheromoneCellSize), 1m, 50m, 1m, 1, RestartsNow),

        P<SimulationSettings>("Health and births", nameof(SimulationSettings.AntMaxHealth), 1m, 10000m, 10m, 0),
        P<SimulationSettings>("Health and births", nameof(SimulationSettings.DeadAntFadeTime), 0m, 60m, 0.5m, 1),
        P<SimulationSettings>("Health and births", nameof(SimulationSettings.SugarPerNewAnt), 0m, 100m, 1m, 0),
        P<SimulationSettings>("Health and births", nameof(SimulationSettings.PopulationFeedback), 0m, 50m, 0.5m, 1),
        P<SimulationSettings>("Health and births", nameof(SimulationSettings.MaxSugarSpawnBoost), 1m, 50m, 0.5m, 1),

        P<SimulationSettings>("Simulation", nameof(SimulationSettings.FixedTimeStep), 0.001m, 0.2m, 0.001m, 4),
        new("Simulation", nameof(SimulationSettings.Seed), "Seed (-1 = random)", -1m, 1000000m, 1m, 0,
            o => ((SimulationSettings)o).Seed ?? -1, (o, v) => ((SimulationSettings)o).Seed = v < 0 ? null : (int)v, Note: OnRestart),
    ];

    // ------------------------------------------------------------------ save / load

    /// <summary>All world and colony settings as JSON.</summary>
    public static string ToJson(AntSimulation simulation)
    {
        var root = new JsonObject
        {
            ["World"] = ToJson(WorldFields, simulation.Settings),
            ["Colonies"] = new JsonArray(simulation.Settings.Colonies.Select(c =>
            {
                var obj = ToJson(ColonyFields, c);
                obj["Name"] = c.Name;
                return (JsonNode)obj;
            }).ToArray()),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Applies saved settings, matching colonies by name. Returns how many colonies were in the file.</summary>
    public static int ApplyJson(string json, AntSimulation simulation)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Not a settings file.");

        if (root["World"] is JsonObject world)
        {
            var settings = simulation.Settings.Clone();
            FromJson(WorldFields, world, settings);
            simulation.UpdateSettings(settings);
        }

        int loaded = 0;
        if (root["Colonies"] is JsonArray colonies)
        {
            for (int i = 0; i < simulation.Colonies.Count; i++)
            {
                var entry = colonies.OfType<JsonObject>()
                    .FirstOrDefault(o => (string?)o["Name"] == simulation.Colonies[i].Name);
                if (entry == null) continue;
                var settings = simulation.Settings.Colonies[i].Clone();
                FromJson(ColonyFields, entry, settings);
                simulation.UpdateColonySettings(i, settings);
                loaded++;
            }
        }
        return loaded;
    }

    private static JsonObject ToJson(Field[] fields, object target)
    {
        var obj = new JsonObject();
        foreach (var field in fields)
            obj[field.Name] = field.Get(target);
        return obj;
    }

    private static void FromJson(Field[] fields, JsonObject obj, object target)
    {
        foreach (var field in fields)
            if (obj[field.Name] is JsonValue value && value.TryGetValue(out float v))
                field.Set(target, Math.Clamp(v, (float)field.Min, (float)field.Max));
    }
}
