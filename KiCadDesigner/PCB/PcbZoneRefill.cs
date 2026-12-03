using System.Diagnostics;

namespace KiCadDesigner.PCB;

internal static class PcbZoneRefill
{
    internal static async Task<PcbBoard> RunAsync(string boardContents, string? sourcePath, PcbBoard? settings = null)
    {
        var cli = FindCli();
        if (cli == null)
            throw new FileNotFoundException("동판을 다시 채우려면 --refill-zones를 지원하는 KiCad CLI가 필요합니다.");

        var directory = Directory.CreateTempSubdirectory("KiCadDesigner-zones-");
        try
        {
            string boardPath = Path.Combine(directory.FullName, sourcePath == null ? "board.kicad_pcb" : Path.GetFileName(sourcePath));
            await File.WriteAllTextAsync(boardPath, boardContents);
            if (sourcePath != null)
                foreach (string extension in new[] { ".kicad_pro", ".kicad_dru" })
                {
                    var companion = Path.ChangeExtension(sourcePath, extension);
                    if (File.Exists(companion)) File.Copy(companion, Path.ChangeExtension(boardPath, extension));
                }
            if (settings != null) PcbBoardSettings.WriteCompanions(settings, boardPath);
            var start = new ProcessStartInfo(cli) { CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = directory.FullName,
                StandardErrorEncoding = System.Text.Encoding.UTF8, StandardOutputEncoding = System.Text.Encoding.UTF8 };
            foreach (string argument in new[] { "pcb", "drc", "--refill-zones", "--save-board", "--output",
                Path.Combine(directory.FullName, "zone-refill.rpt"), boardPath }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new IOException("KiCad CLI를 시작할 수 없습니다.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var stdout = await output;
            var stderr = await errors;
            if (process.ExitCode != 0)
                throw new IOException($"KiCad CLI 동판 채우기 실패 ({process.ExitCode}){Environment.NewLine}{stderr.Trim()}{Environment.NewLine}{stdout.Trim()}");
            return PcbFileIo.Deserialize(await File.ReadAllTextAsync(boardPath));
        }
        finally
        {
            try { directory.Delete(recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string? FindCli()
    {
        var programFolders = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }.Distinct();
        foreach (var programFolder in programFolders.Where(folder => folder.Length > 0))
        {
            var root = Path.Combine(programFolder, "KiCad");
            if (!Directory.Exists(root)) continue;
            var executable = Directory.EnumerateDirectories(root)
                .OrderByDescending(path => Version.TryParse(Path.GetFileName(path), out var version) ? version : new Version())
                .Select(path => Path.Combine(path, "bin", "kicad-cli.exe")).FirstOrDefault(File.Exists);
            if (executable != null) return executable;
        }
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), "kicad-cli.exe")).FirstOrDefault(File.Exists);
    }
}
