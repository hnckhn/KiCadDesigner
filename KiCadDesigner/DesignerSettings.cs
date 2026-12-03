using System.Text.Json;
using System.Text.RegularExpressions;

namespace KiCadDesigner;

internal static partial class DesignerSettings
{
    internal static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenEnco", "KiCadDesigner");

    internal sealed record Preferences
    {
        public bool Accelerated { get; init; } = true;
        public bool AntiAlias { get; init; } = true;
        public bool MenuIcons { get; init; } = true;
        public bool ReverseZoom { get; init; }
        public decimal ZoomStep { get; init; } = 20;
        public int DisplayPpi { get; init; } = 96;
        public string RulerUnit { get; init; } = "mm";
        public string TextEditor { get; init; } = "";
        public string PdfViewer { get; init; } = "";
        public string ThemeMode { get; init; } = "";
        public bool PcbNetNames { get; init; } = true;
        public bool PcbLiveDrc { get; init; } = true;
        public bool PcbRemoveRouteLoops { get; init; } = true;
        public string HelpLanguage { get; init; } = "en";
        public bool RememberSession { get; init; }
        public int RecentFiles { get; init; } = 9;
        public bool BackupOnSave { get; init; }
        public bool BackupsInProject { get; init; } = true;
        public int BackupLimitMb { get; init; } = 100;
    }

    internal static Preferences Current { get; private set; } = Read("preferences.json", new Preferences());
    internal static string HelpLocale => Current.HelpLanguage == "ja" ? "ja" : "en";
    internal static string HelpUrl => $"https://docs.kicad.org/10.0/{HelpLocale}/kicad/kicad.html";
    internal static System.Drawing.Drawing2D.SmoothingMode Smoothing => Current.AntiAlias
        ? System.Drawing.Drawing2D.SmoothingMode.AntiAlias : System.Drawing.Drawing2D.SmoothingMode.None;

    internal static bool? LightTheme(Preferences preferences) => preferences.ThemeMode switch
    {
        "light" => true,
        "dark" => false,
        "system" => Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USERSoftwareMicrosoftWindowsCurrentVersionThemesPersonalize",
            "AppsUseLightTheme", 1) is not 0,
        _ => null
    };
    private static Dictionary<string, string> _paths = new(Read("paths.json", new Dictionary<string, string>()),
        StringComparer.OrdinalIgnoreCase);
    internal static IReadOnlyDictionary<string, string> Paths => _paths;
    internal static string[] ReadSession() => Read("session.json", Array.Empty<string>());
    internal static void SaveSession(IEnumerable<string> files) => Write("session.json", files.ToArray());
    internal static string[] ReadRecent() => Read("recent.json", Array.Empty<string>());

    internal static void RememberFile(string file)
    {
        int limit = Math.Clamp(Current.RecentFiles, 0, 30);
        Write("recent.json", ReadRecent().Prepend(file).Distinct(StringComparer.OrdinalIgnoreCase).Take(limit).ToArray());
    }

    internal static void BackupPreviousFile(string path)
    {
        if (!Current.BackupOnSave || !File.Exists(path)) return;
        string folder = Current.BackupsInProject
            ? Path.Combine(Path.GetDirectoryName(path)!, ".greenenco-backups")
            : Path.Combine(DirectoryPath, "backups");
        Directory.CreateDirectory(folder);
        string archive = Path.Combine(folder, $"designer-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.zip");
        try
        {
            using var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create);
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, path, Path.GetFileName(path));
            foreach (string extension in new[] { ".kicad_pro", ".kicad_dru" })
            {
                string companion = Path.ChangeExtension(path, extension);
                if (File.Exists(companion))
                    System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, companion, Path.GetFileName(companion));
            }
        }
        catch
        {
            if (File.Exists(archive)) File.Delete(archive);
            throw;
        }
        long limit = Math.Clamp(Current.BackupLimitMb, 1, 2048) * 1024L * 1024L;
        long size = 0;
        foreach (var old in new DirectoryInfo(folder).EnumerateFiles("designer-*.zip")
            .Where(file => OwnedBackupName().IsMatch(file.Name))
            .OrderByDescending(file => file.CreationTimeUtc))
        {
            size += old.Length;
            if (size > limit && old.FullName != archive) old.Delete();
        }
    }

    internal static void SavePreferences(Preferences value)
    {
        Write("preferences.json", value);
        Current = value;
    }

    internal static void SavePaths(Dictionary<string, string> value)
    {
        Write("paths.json", value);
        _paths = new(value, StringComparer.OrdinalIgnoreCase);
    }

    internal static float ZoomFactor(int delta)
    {
        float factor = 1f + (float)Math.Clamp(Current.ZoomStep, 5m, 75m) / 100f;
        return (delta > 0) != Current.ReverseZoom ? factor : 1 / factor;
    }

    internal static readonly string[] BuiltInPaths =
    [
        "KICAD10_3DMODEL_DIR", "KICAD10_3RD_PARTY", "KICAD10_DESIGN_BLOCK_DIR", "KICAD10_FOOTPRINT_DIR",
        "KICAD10_SYMBOL_DIR", "KICAD10_TEMPLATE_DIR", "KICAD_USER_TEMPLATE_DIR"
    ];

    internal static string? BuiltInPath(string name)
    {
        string documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KiCad", "10.0");
        if (name == "KICAD10_3RD_PARTY") return Path.Combine(documents, "3rdparty");
        if (name == "KICAD_USER_TEMPLATE_DIR") return Path.Combine(documents, "template");
        string? subfolder = name switch
        {
            "KICAD10_3DMODEL_DIR" => "3dmodels", "KICAD10_DESIGN_BLOCK_DIR" => "blocks",
            "KICAD10_FOOTPRINT_DIR" => "footprints", "KICAD10_SYMBOL_DIR" => "symbols",
            "KICAD10_TEMPLATE_DIR" => "template", _ => null
        };
        if (subfolder == null) return null;
        try
        {
            string binary = PCB.PcbManufacturing.FindCli();
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(binary)!, "..", "share", "kicad", subfolder));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KiCad", "10.0", "share", "kicad", subfolder);
        }
    }

    internal static string? PathValue(string name) => ExpandPath("${" + name + "}");

    internal static void ApplyExternalPaths(System.Diagnostics.ProcessStartInfo start, string? document = null)
    {
        string? project = document == null ? null : Path.GetDirectoryName(Path.GetFullPath(document));
        foreach (string name in _paths.Keys)
            if (!start.Environment.ContainsKey(name) && ExpandPath("${" + name + "}", project) is { Length: > 0 } value)
                start.Environment[name] = value;
    }

    internal static string? ExpandPath(string path, string? project = null, IReadOnlyDictionary<string, string>? variables = null)
    {
        var resolving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool valid = true;
        string Resolve(string input) => PathVariable().Replace(input, match =>
        {
            string name = match.Groups[1].Value.ToUpperInvariant();
            if (!resolving.Add(name) || resolving.Count > 32)
            {
                valid = false;
                return "";
            }
            string? value;
            if (name == "KIPRJMOD")
            {
                resolving.Remove(name);
                if (string.IsNullOrWhiteSpace(project)) valid = false;
                return project ?? "";
            }

            var values = variables ?? _paths;
            value = Environment.GetEnvironmentVariable(name) ?? values.GetValueOrDefault(name);
            if (value == null && OldVersion().Match(name) is { Success: true } old)
            {
                string current = "KICAD10_" + old.Groups[1].Value;
                value = Environment.GetEnvironmentVariable(current) ?? values.GetValueOrDefault(current) ?? BuiltInPath(current);
            }
            value ??= BuiltInPath(name);
            if (value == null) valid = false;
            var expanded = value == null ? "" : Resolve(value);
            resolving.Remove(name);
            return expanded;
        });

        string result = Resolve(path);
        return valid ? Environment.ExpandEnvironmentVariables(result) : null;
    }

    [GeneratedRegex(@"[$][{]([A-Za-z_][A-Za-z0-9_]*)[}]")]
    private static partial Regex PathVariable();
    [GeneratedRegex(@"^KICAD[0-9]+_(.+)$")]
    private static partial Regex OldVersion();
    [GeneratedRegex(@"^designer-[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9a-f]{32}[.]zip$")]
    private static partial Regex OwnedBackupName();

    private static T Read<T>(string file, T fallback)
    {
        try
        {
            string path = Path.Combine(DirectoryPath, file);
            if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? fallback;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return fallback;
    }

    private static void Write<T>(string file, T value)
    {
        Directory.CreateDirectory(DirectoryPath);
        string path = Path.Combine(DirectoryPath, file);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
