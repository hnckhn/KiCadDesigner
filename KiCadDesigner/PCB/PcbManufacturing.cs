using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace KiCadDesigner.PCB;

internal sealed record FabricationResult(string Path, int? DrcFindings, int OmittedEdges);

internal sealed record DrcFinding(string Severity, string Description, string Location, string Type);

internal static class PcbManufacturing
{
    public static IReadOnlyList<string> Layers(PcbBoard board)
    {
        var layers = board.CopperStack().Select(PcbLayerInfo.Name).ToList();
        layers.AddRange(["F.Mask", "B.Mask", "F.SilkS", "B.SilkS", "Edge.Cuts", "F.Paste", "B.Paste"]);
        return layers;
    }

    public static async Task<IReadOnlyList<DrcFinding>> CheckAsync(PcbBoard board)
    {
        var workspace = Directory.CreateTempSubdirectory("GreenEncoDrc-");
        try
        {
            var path = Path.Combine(workspace.FullName, "Board.kicad_pcb");
            PcbFileIo.Save(board, path);
            PcbBoardSettings.WriteCompanions(board, path);
            return await CheckFileAsync(path, board.Zones.Count > 0);
        }
        finally
        {
            RemoveWorkspace(workspace.FullName);
        }
    }

    public static async Task<FabricationResult> ExportAsync(PcbBoard board, string directory,
        string[] layers, bool drill, bool mergeDrills, bool zip,
        bool runDrc = false, IProgress<string>? progress = null)
    {
        if (layers.Length == 0 && !drill) throw new InvalidDataException("출력할 레이어나 드릴을 선택하세요.");

        string suffix = Guid.NewGuid().ToString("N")[..8];
        string name = $"PCB-Fabrication-{DateTime.Now:yyyyMMdd-HHmmss}-{suffix}";
        var destination = Path.Combine(directory, name + (zip ? ".zip" : ""));
        var workspace = Directory.CreateTempSubdirectory("GreenEncoFabrication-");
        var staging = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".partial");
        try
        {
            var path = Path.Combine(workspace.FullName, "Board.kicad_pcb");
            progress?.Report("제조용 임시 기판 준비 중…");
            int omittedEdges = PcbFileIo.SaveFabricationCopy(board, path);
            PcbBoardSettings.WriteCompanions(board, path);
            bool hasCopperZones = board.Zones.Any(zone => zone.IsCopperZone);
            bool? outlineValid = null;
            IReadOnlyList<DrcFinding>? findings = null;
            if (layers.Length != 0 && !runDrc)
            {
                progress?.Report("Edge.Cuts 외곽선 검사 중…");
                outlineValid = await ValidateOutlineAsync(path);
            }
            bool refillInDrc = runDrc && hasCopperZones;
            if (runDrc || layers.Length != 0 && outlineValid != true)
            {
                progress?.Report(runDrc ? "KiCad DRC 및 동판 검사 중…" : "KiCad DRC로 Edge.Cuts 상세 검사 중…");
                findings = await CheckFileAsync(path, refillInDrc);
                if (layers.Length != 0 && findings.FirstOrDefault(f => f.Type == "invalid_outline") is { } outline)
                    throw new InvalidDataException($"Edge.Cuts · {outline.Description}" +
                        (outline.Location.Length == 0 ? "" : $"{Environment.NewLine}위치 {outline.Location} mm"));
            }

            var output = Directory.CreateDirectory(Path.Combine(workspace.FullName, "manufacturing")).FullName;
            bool usePlacementOrigin = PcbFileIo.ReadPlacementOrigin(board.NativeSetup, "aux_axis_origin") != default;
            if (layers.Length > 0)
            {
                bool checkZones = hasCopperZones && !refillInDrc;
                progress?.Report(checkZones ? "동판 확인 및 Gerber 플롯 중…" : "Gerber 플롯 중…");
                var args = new List<string> { "pcb", "export", "gerbers", "--layers", string.Join(",", layers),
                    "--no-protel-ext", "--output", output + Path.DirectorySeparatorChar };
                if (checkZones) args.Add("--check-zones");
                if (usePlacementOrigin) args.Add("--use-drill-file-origin");
                args.Add(path);
                await RunAsync(args);
                if (Directory.GetFiles(output, "*.gbr").Length != layers.Length)
                    throw new IOException("선택한 레이어의 Gerber 파일이 모두 생성되지 않았습니다.");
            }
            if (drill)
            {
                progress?.Report("Excellon 드릴 생성 중…");
                var args = new List<string> { "pcb", "export", "drill", "--format", "excellon",
                    "--output", output + Path.DirectorySeparatorChar };
                if (!mergeDrills) args.Add("--excellon-separate-th");
                if (usePlacementOrigin) args.AddRange(["--drill-origin", "plot"]);
                args.Add(path);
                await RunAsync(args);
                if (Directory.GetFiles(output, "*.drl").Length == 0)
                    throw new IOException("Excellon 드릴 파일이 생성되지 않았습니다.");
            }

            if (zip)
            {
                progress?.Report("결과물 ZIP 저장 중…");
                ZipFile.CreateFromDirectory(output, staging, CompressionLevel.Fastest, includeBaseDirectory: false);
                File.Move(staging, destination);
            }
            else
            {
                Directory.CreateDirectory(staging);
                foreach (var file in Directory.EnumerateFiles(output))
                    File.Copy(file, Path.Combine(staging, Path.GetFileName(file)));
                Directory.Move(staging, destination);
            }
            return new FabricationResult(destination, findings?.Count, omittedEdges);
        }
        finally
        {
            RemoveWorkspace(workspace.FullName);
            if (Directory.Exists(staging)) RemoveWorkspace(staging);
            else if (File.Exists(staging))
            {
                try { File.Delete(staging); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    // Use the same outline builder as KiCad without running the full electrical rule checks.
    // When the installed distribution has no pcbnew Python bindings, use the CLI DRC report.
    private static async Task<bool?> ValidateOutlineAsync(string path)
    {
        var binaryFolder = Path.GetDirectoryName(FindCli())!;
        var python = Path.Combine(binaryFolder, "python.exe");
        if (!File.Exists(python)) return null;
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path)!,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("""
            import pcbnew, sys
            board = pcbnew.LoadBoard(sys.argv[1])
            outline = pcbnew.SHAPE_POLY_SET()
            valid = board.GetBoardPolygonOutlines(outline, False, None, True)
            print("valid" if valid and outline.OutlineCount() and not outline.IsSelfIntersecting() else "invalid")
            """);
        start.ArgumentList.Add(path);
        try
        {
            using var process = Process.Start(start);
            if (process == null) return null;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await process.WaitForExitAsync(deadline.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                await Task.WhenAll(stdout, stderr);
                return null;
            }
            await stderr;
            if (process.ExitCode != 0) return null;
            return (await stdout).Trim() switch { "valid" => true, "invalid" => false, _ => null };
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<DrcFinding>> CheckFileAsync(string path, bool refillZones)
    {
        var report = Path.ChangeExtension(path, ".drc.json");
        var args = new List<string> { "pcb", "drc", "--format", "json", "--output", report };
        if (refillZones) args.AddRange(["--refill-zones", "--save-board"]);
        args.Add(path);
        await RunAsync(args);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report));
        var findings = new List<DrcFinding>();
        foreach (var category in new[] { "violations", "unconnected_items" })
        {
            if (!json.RootElement.TryGetProperty(category, out var group)) continue;
            foreach (var entry in group.EnumerateArray())
            {
                var location = "";
                if (entry.TryGetProperty("items", out var items) && items.GetArrayLength() > 0 &&
                    items[0].TryGetProperty("pos", out var pos))
                    location = $"{pos.GetProperty("x").GetDouble():F2}, {pos.GetProperty("y").GetDouble():F2}";
                findings.Add(new DrcFinding(entry.GetProperty("severity").GetString() ?? "",
                    entry.GetProperty("description").GetString() ?? "", location,
                    entry.GetProperty("type").GetString() ?? ""));
            }
        }
        return findings;
    }

    private static void RemoveWorkspace(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static string FindCli()
    {
        var roots = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(folder => Path.Combine(Environment.GetFolderPath(folder), "KiCad"))
            .Distinct().Where(Directory.Exists);
        var installed = roots.SelectMany(root => Directory.EnumerateDirectories(root))
            .OrderByDescending(dir => Version.TryParse(Path.GetFileName(dir), out var version) ? version : new Version())
            .Select(dir => Path.Combine(dir, "bin", "kicad-cli.exe"))
            .FirstOrDefault(File.Exists);
        return installed ?? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(dir => !string.IsNullOrWhiteSpace(dir))
            .Select(dir => Path.Combine(dir.Trim('"'), "kicad-cli.exe"))
            .FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("제조 파일 출력과 DRC에 필요한 KiCad 10의 kicad-cli.exe를 찾을 수 없습니다.");
    }

    internal static async Task RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken = default,
        string? settingsDirectory = null, string? sourceDocument = null, IProgress<string>? progress = null)
    {
        var start = new ProcessStartInfo(FindCli())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        DesignerSettings.ApplyExternalPaths(start, sourceDocument ?? start.ArgumentList.LastOrDefault(argument =>
            argument.EndsWith(".kicad_pcb", StringComparison.OrdinalIgnoreCase) ||
            argument.EndsWith(".kicad_sch", StringComparison.OrdinalIgnoreCase)));
        if (settingsDirectory != null) start.Environment["KICAD_CONFIG_HOME"] = settingsDirectory;
        if (sourceDocument != null) start.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(sourceDocument))!;
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("KiCad CLI를 시작할 수 없습니다.");
        var output = progress == null ? process.StandardOutput.ReadToEndAsync() : ReadProgressAsync(process.StandardOutput, progress);
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(cancellationToken); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            throw;
        }
        var detail = (await output + Environment.NewLine + await error).Trim();
        if (process.ExitCode != 0) throw new IOException($"KiCad CLI 오류 ({process.ExitCode}){Environment.NewLine}{detail}");
    }

    private static async Task<string> ReadProgressAsync(StreamReader reader, IProgress<string> progress)
    {
        var output = new System.Text.StringBuilder();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            output.AppendLine(line);
            if (!string.IsNullOrWhiteSpace(line)) progress.Report(line.Trim());
        }
        return output.ToString();
    }
}
