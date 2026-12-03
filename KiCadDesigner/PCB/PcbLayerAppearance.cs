using System.Text.Json;

namespace KiCadDesigner.PCB;

public sealed class PcbLayerAppearance
{
    private readonly Dictionary<PcbLayer, Entry> _entries = new();
    private sealed record Entry(int? Rgb, int Opacity);
    private readonly string _settingsFile;

    public PcbLayerAppearance() : this("pcb-layer-appearance.json") { }

    internal PcbLayerAppearance(string settingsFile) => _settingsFile = settingsFile;

    private string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", _settingsFile);

    public Color BaseColor(PcbLayer layer) => _entries.GetValueOrDefault(layer)?.Rgb is int rgb
        ? Color.FromArgb(255, Color.FromArgb(rgb)) : PcbLayerInfo.Get(layer);

    public int Opacity(PcbLayer layer) => _entries.GetValueOrDefault(layer)?.Opacity ?? DefaultOpacity(layer);

    public Color Paint(PcbLayer layer) => Color.FromArgb((Opacity(layer) * 255 + 50) / 100, BaseColor(layer));

    public void SetColor(PcbLayer layer, Color color)
    {
        _entries[layer] = new Entry(color.ToArgb(), Opacity(layer));
        Save();
    }

    public void SetOpacity(PcbLayer layer, int opacity)
    {
        _entries[layer] = new Entry(_entries.GetValueOrDefault(layer)?.Rgb, Math.Clamp(opacity, 0, 100));
        Save();
    }

    public void Reset(PcbLayer layer)
    {
        _entries.Remove(layer);
        Save();
    }

    private static int DefaultOpacity(PcbLayer layer) => layer switch
    {
        PcbLayer.FMask or PcbLayer.BMask => 40,
        PcbLayer.FPaste or PcbLayer.BPaste => 90,
        _ => 100
    };

    public void Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var entries = JsonSerializer.Deserialize<Dictionary<PcbLayer, Entry>>(File.ReadAllText(SettingsPath));
            if (entries == null) return;
            foreach (var (layer, entry) in entries)
                if (Enum.IsDefined(layer) && entry != null)
                    _entries[layer] = entry with { Opacity = Math.Clamp(entry.Opacity, 0, 100) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_entries));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
