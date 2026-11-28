using System.Formats.Tar;
using System.IO.Compression;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal static class SchematicMenuIcons
{
    private static readonly Lazy<Dictionary<string, byte[]>> Installed = new(ReadInstalled);

    internal static Bitmap Create(string name, string fallback, int size = 16)
    {
        var icons = Installed.Value;
        if ((!Theme.IsLight && icons.TryGetValue($"{name}_dark_{size}", out var bytes)) ||
            icons.TryGetValue($"{name}_{size}", out bytes) ||
            (!Theme.IsLight && icons.TryGetValue(name + "_dark_16", out bytes)) ||
            icons.TryGetValue(name + "_16", out bytes))
        {
            using var stream = new MemoryStream(bytes);
            using var source = Image.FromStream(stream);
            return new Bitmap(source);
        }
        return PcbCanvas.PlacementIcon(fallback);
    }

    private static Dictionary<string, byte[]> ReadInstalled()
    {
        var icons = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(PcbManufacturing.FindCli()))!;
            string path = Path.Combine(root, "share", "kicad", "resources", "images.tar.gz");
            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var tar = new TarReader(gzip);
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.DataStream == null || !(entry.Name.EndsWith("_16.png", StringComparison.Ordinal) ||
                    entry.Name.EndsWith("_24.png", StringComparison.Ordinal))) continue;
                using var data = new MemoryStream();
                entry.DataStream.CopyTo(data);
                icons[Path.GetFileNameWithoutExtension(entry.Name)] = data.ToArray();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        return icons;
    }
}
