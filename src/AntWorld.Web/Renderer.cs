using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AntWorld.Web;

/// <summary>The functions in wwwroot/js/renderer.js.</summary>
[SupportedOSPlatform("browser")]
internal static partial class Renderer
{
    private const string Module = "renderer";

    public static Task LoadAsync() => JSHost.ImportAsync(Module, "../js/renderer.js");

    /// <summary>Attaches to the canvas and calls <paramref name="onFrame"/>(milliseconds) before every repaint.</summary>
    [JSImport("start", Module)]
    public static partial void Start(string canvasId, [JSMarshalAs<JSType.Function<JSType.Number>>] Action<double> onFrame);

    [JSImport("setColonies", Module)]
    public static partial void SetColonies(string[] labels, string[] colors);

    /// <summary>Walls as floats: for each wall its thickness, point count, then x, y pairs.</summary>
    [JSImport("setWalls", Module)]
    public static partial void SetWalls([JSMarshalAs<JSType.MemoryView>] Span<byte> floats);

    /// <summary>Trails as RGBA pixels, one per pheromone cell, top row first.</summary>
    [JSImport("setTrails", Module)]
    public static partial void SetTrails([JSMarshalAs<JSType.MemoryView>] Span<byte> rgba, int width, int height, double cellSize);

    /// <summary>Draws one frame from the floats packed by <see cref="SimulationRunner"/>.</summary>
    [JSImport("draw", Module)]
    public static partial void Draw([JSMarshalAs<JSType.MemoryView>] Span<byte> floats);

    [JSImport("save", Module)]
    public static partial bool Save(string text);

    [JSImport("load", Module)]
    public static partial string? Load();

    [JSImport("download", Module)]
    public static partial void Download(string fileName, string text);
}
