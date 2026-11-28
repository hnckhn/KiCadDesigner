namespace KiCadDesigner;

internal static class CanvasColors
{
    private static readonly Dictionary<string, int> Colors = new();
    private static string Settings => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "canvas-colors.json");

    public static readonly Color Paper = Color.FromArgb(249, 250, 252);
    public static readonly Color PageEdge = Color.FromArgb(166, 179, 194);

    public static Color Get(string canvas, Color fallback) =>
        Colors.TryGetValue(canvas, out var color) ? Color.FromArgb(color) : fallback;

    public static void Load()
    {
        try
        {
            if (!File.Exists(Settings)) return;
            var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(Settings));
            if (saved != null) foreach (var (key, value) in saved) Colors[key] = value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }

    public static void Set(string canvas, Color? color)
    {
        if (color.HasValue) Colors[canvas] = color.Value.ToArgb();
        else Colors.Remove(canvas);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
            File.WriteAllText(Settings, System.Text.Json.JsonSerializer.Serialize(Colors));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
