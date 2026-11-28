using System.Globalization;
using System.Text.Json;

namespace KiCadDesigner.PCB;

internal sealed record PcbThreeDimensionalCamera(string Side, float X, float Y, float Z, float Zoom,
    PointF Pan, bool Perspective)
{
    internal static readonly PcbThreeDimensionalCamera Default = new("top", -33, 0, 25, 0.84f, PointF.Empty, false);
}

internal static class PcbThreeDimensionalRender
{
    internal sealed class PreviewWorkspace : IDisposable
    {
        internal readonly DirectoryInfo Directory = System.IO.Directory.CreateTempSubdirectory("GreenEnco3D-");
        internal string? BoardText;
        internal string? Preferences;

        public void Dispose() => RemoveWorkspace(Directory);
    }

    internal static string Snapshot(PcbBoard board, string? originalPath)
    {
        string text = PcbFileIo.Serialize(board);
        if (originalPath == null || !text.Contains("(model ", StringComparison.Ordinal)) return text;
        string directory = Path.GetDirectoryName(Path.GetFullPath(originalPath))!;
        string? modelRoot = DesignerSettings.ExpandPath("${KICAD10_3DMODEL_DIR}", directory);
        if (!Directory.Exists(modelRoot))
        {
            string? install = Path.GetDirectoryName(Path.GetDirectoryName(PcbManufacturing.FindCli()));
            if (install != null) modelRoot = Path.Combine(install, "share", "kicad", "3dmodels");
        }
        var root = PcbFileIo.ParseDocument(text);
        bool changed = false;
        foreach (var footprint in root.Children.Where(node => node.Name == "footprint"))
        {
            foreach (var model in footprint.Children.Where(node => node.Name == "model" && node.RawAtoms.Count > 0))
            {
                string original = model.StrAt(0);
                string? resolved = DesignerSettings.ExpandPath(original, directory);
                int end = original.IndexOf('}');
                if (!File.Exists(resolved) && modelRoot != null && original.StartsWith("${", StringComparison.Ordinal) &&
                    end >= 2 && end + 1 < original.Length)
                {
                    string variable = original[2..end];
                    if (variable == "KISYS3DMOD" || (variable.StartsWith("KICAD", StringComparison.Ordinal) &&
                        variable.EndsWith("_3DMODEL_DIR", StringComparison.Ordinal)))
                    {
                        resolved = Path.Combine(modelRoot, original[(end + 1)..].TrimStart('/', '\\'));
                    }
                }
                if (string.IsNullOrWhiteSpace(resolved)) continue;
                if (!Path.IsPathRooted(resolved)) resolved = Path.Combine(directory, resolved);
                if (!File.Exists(resolved) && Path.GetExtension(resolved).Equals(".wrl", StringComparison.OrdinalIgnoreCase))
                    resolved = Path.ChangeExtension(resolved, ".step");
                if (!File.Exists(resolved)) continue;
                string absolute = Path.GetFullPath(resolved).Replace('\\', '/');
                if (absolute == original) continue;
                model.RawAtoms[0] = PcbFileIo.Quote(absolute);
                changed = true;
            }
        }
        return changed ? root.Serialize() : text;
    }

    internal static async Task<Bitmap> RenderAsync(string board, string? originalPath, PcbThreeDimensionalCamera camera,
        string[] layers, IReadOnlyDictionary<string, Color> colors, Size size, bool high, bool floor,
        bool stackupColors, CancellationToken token, PreviewWorkspace? preview = null, IProgress<string>? progress = null)
    {
        var workspace = preview?.Directory ?? Directory.CreateTempSubdirectory("GreenEnco3D-");
        try
        {
            string input = Path.Combine(workspace.FullName, "Board.kicad_pcb");
            string output = Path.Combine(workspace.FullName, "View.png");
            if (preview == null || !ReferenceEquals(preview.BoardText, board))
            {
                if (preview != null) preview.BoardText = null;
                await File.WriteAllTextAsync(input, board, token);
                if (preview != null) preview.BoardText = board;
            }
            string config = Directory.CreateDirectory(Path.Combine(workspace.FullName, "10.0")).FullName;
            var preferences = new
            {
                meta = new { version = 5 },
                use_stackup_colors = stackupColors,
                layer_presets = new[]
                {
                    new { name = "GreenEncoView", layers, colors = colors.Select(pair => new
                        { layer = pair.Key, color = $"rgb({pair.Value.R}, {pair.Value.G}, {pair.Value.B})" }).ToArray() }
                }
            };
            string serialized = JsonSerializer.Serialize(preferences);
            if (preview == null || preview.Preferences != serialized)
            {
                if (preview != null) preview.Preferences = null;
                await File.WriteAllTextAsync(Path.Combine(config, "3d_viewer.json"), serialized, token);
                if (preview != null) preview.Preferences = serialized;
            }
            var arguments = new List<string>
            {
                "pcb", "render", "--preset", "GreenEncoView", "--width", size.Width.ToString(CultureInfo.InvariantCulture),
                "--height", size.Height.ToString(CultureInfo.InvariantCulture), "--background", "transparent",
                "--quality", high ? "high" : "basic", "--side", camera.Side,
                "--rotate", FormattableString.Invariant($"{camera.X:0.##},{camera.Y:0.##},{camera.Z:0.##}"),
                "--zoom", camera.Zoom.ToString("0.####", CultureInfo.InvariantCulture), "-o", output
            };
            if (camera.Perspective) arguments.Add("--perspective");
            if (floor) arguments.Add("--floor");
            if (stackupColors) arguments.Add("--use-board-stackup-colors");
            arguments.Add(input);
            if (File.Exists(output)) File.Delete(output);
            await PcbManufacturing.RunAsync(arguments, token, workspace.FullName, originalPath, progress);
            token.ThrowIfCancellationRequested();
            using var image = Image.FromFile(output);
            return new Bitmap(image);
        }
        finally
        {
            if (preview == null) RemoveWorkspace(workspace);
        }
    }

    private static void RemoveWorkspace(DirectoryInfo workspace)
    {
        try { workspace.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
