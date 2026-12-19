using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PaiBasaltTray;

/// <summary>Всё, что различается между Windows и Linux: пути, автозапуск, Python, nvidia-smi, память, релизные ассеты.</summary>
public static class Platform
{
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsLinux => OperatingSystem.IsLinux();

    // ---------------------------------------------------------------- пути

    public static string ExeName => IsWindows ? "basalt.exe" : "basalt";

    public static string BasaltExePath(string? serverDir) =>
        string.IsNullOrEmpty(serverDir) ? "" : Path.Combine(serverDir, "bin", ExeName);

    public static string HomeDir => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string XdgDir(string envVar, string fallbackRelative)
    {
        var v = Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(v)) return v!;
        return Path.Combine(HomeDir, fallbackRelative);
    }

    /// <summary>Папка настроек приложения.</summary>
    public static string ConfigDir => IsWindows
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PaiBasaltTray")
        : Path.Combine(XdgDir("XDG_CONFIG_HOME", ".config"), "pai-basalt-tray");

    /// <summary>Папка кэша (каталог Hugging Face и т.п.).</summary>
    public static string CacheDir => IsWindows
        ? Path.Combine(ConfigDir, "cache")
        : Path.Combine(XdgDir("XDG_CACHE_HOME", ".cache"), "pai-basalt-tray");

    public static string AutostartDir => IsWindows
        ? ""
        : Path.Combine(XdgDir("XDG_CONFIG_HOME", ".config"), "autostart");

    /// <summary>Куда по умолчанию скачивать/распаковывать сам Basalt-RTX40.</summary>
    public static string DefaultInstallParentDir => IsWindows
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
        : Path.Combine(HomeDir, "Applications");

    public static string DefaultModelsDir()
    {
        var candidates = IsWindows
            ? new[] { @"D:\models", @"C:\models" }
            : new[] { Path.Combine(HomeDir, "models"), "/models" };
        foreach (var c in candidates)
            if (Directory.Exists(c)) return c;
        // диска D: нет (или папок ещё нет) — не предлагаем несуществующий диск
        if (IsWindows && !Directory.Exists(@"D:\"))
            return Path.Combine(HomeDir, "models");
        return candidates[0];
    }

    // ---------------------------------------------------------------- Python

    public static bool PythonExists(string? path) => ResolvePythonExe(path).Length > 0;

    /// <summary>Путь к исполняемому файлу Python для папки (или самого файла); "" если не найден.</summary>
    public static string ResolvePythonExe(string? pythonDir)
    {
        if (string.IsNullOrWhiteSpace(pythonDir)) return "";
        try
        {
            if (File.Exists(pythonDir))
            {
                var name = Path.GetFileName(pythonDir).ToLowerInvariant();
                return name.StartsWith("python") ? pythonDir : "";
            }
            if (!Directory.Exists(pythonDir)) return "";
            var exe = Path.Combine(pythonDir, IsWindows ? "python.exe" : "python3");
            if (File.Exists(exe)) return exe;
            var pattern = IsWindows ? "python3*.exe" : "python3*";
            return Directory.EnumerateFiles(pythonDir, pattern).OrderByDescending(x => x).FirstOrDefault() ?? "";
        }
        catch { return ""; }
    }

    /// <summary>Basalt-RTX40 требует Python 3.12 или новее.</summary>
    public static bool IsPython312Plus(string ver)
    {
        var parts = ver.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            && int.TryParse(parts[0], out var maj)
            && int.TryParse(parts[1], out var min)
            && (maj > 3 || (maj == 3 && min >= 12));
    }

    /// <summary>Папка с python (из настроек или автопоиск). На Linux — папка бинарника python3.</summary>
    public static string? DetectPythonDir()
    {
        var candidates = new List<string>();
        if (IsWindows)
        {
            foreach (var c in new[] { @"C:\Python314", @"C:\Python313", @"C:\Python312", @"C:\Python311", @"C:\Python310" })
                if (File.Exists(Path.Combine(c, "python.exe"))) candidates.Add(c);
            try
            {
                var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
                if (Directory.Exists(local))
                    candidates.AddRange(Directory.GetDirectories(local).Where(d => File.Exists(Path.Combine(d, "python.exe"))));
            }
            catch { }
        }
        // python в PATH (кроме заглушки WindowsApps)
        try
        {
            var envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var part in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsWindows)
                {
                    if (File.Exists(Path.Combine(part, "python.exe"))) candidates.Add(part);
                }
                else
                {
                    if (File.Exists(Path.Combine(part, "python3"))) candidates.Add(part);
                }
            }
        }
        catch { }
        if (!IsWindows)
        {
            foreach (var c in new[] { "/usr/bin", "/usr/local/bin", "/opt/conda/bin", "/usr/local/python/bin" })
                if (File.Exists(Path.Combine(c, "python3"))) candidates.Add(c);
        }
        return candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(d => System.Version.TryParse(Path.GetFileName(d).Replace("Python", "").Trim(), out var v) ? v : new System.Version(0, 0))
            .FirstOrDefault();
    }

    /// <summary>Версия Python из найденного интерпретатора ("3.12.4") или null.</summary>
    public static string? GetPythonVersion(string pythonDir)
    {
        if (!PythonExists(pythonDir)) return null;
        try
        {
            var exe = ResolvePythonExe(pythonDir);
            if (exe.Length == 0) return null;
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("--version");
            using var p = Process.Start(psi);
            if (p == null) return null;
            var text = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Trim();
            try { p.WaitForExit(3000); } catch { }
            var m = Regex.Match(text, @"(\d+\.\d+(\.\d+)?)");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------- автозапуск

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "PaiBasaltTray";

    public static void ApplyAutoStart(bool enable)
    {
        try
        {
            if (IsWindows)
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key == null) return;
                if (enable)
                {
                    var exe = Environment.ProcessPath ?? "";
                    key.SetValue(RunValue, $"\"{exe}\" --minimized");
                }
                else key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
            else
            {
                var file = Path.Combine(AutostartDir, "pai-basalt-tray.desktop");
                if (enable)
                {
                    Directory.CreateDirectory(AutostartDir);
                    var exe = Environment.ProcessPath ?? "PaiBasaltTray";
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine("[Desktop Entry]");
                    sb.AppendLine("Type=Application");
                    sb.AppendLine("Name=Pai Basalt Tray");
                    sb.AppendLine("Comment=Tray controller for the Basalt-RTX40 LLM server");
                    sb.AppendLine($"Exec=\"{exe}\" --minimized");
                    sb.AppendLine("Icon=pai-basalt-tray");
                    sb.AppendLine("Terminal=false");
                    sb.AppendLine("X-GNOME-Autostart-enabled=true");
                    File.WriteAllText(file, sb.ToString());
                }
                else if (File.Exists(file)) File.Delete(file);
            }
        }
        catch { /* автозапуск не критичен */ }
    }

    // ---------------------------------------------------------------- nvidia-smi

    public static string? FindNvidiaSmi()
    {
        var candidates = new List<string>();
        if (IsWindows)
        {
            var root = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            candidates.Add(Path.Combine(root, "System32", "nvidia-smi.exe"));
            candidates.Add(@"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe");
        }
        else
        {
            candidates.Add("/usr/bin/nvidia-smi");
            candidates.Add("/usr/local/bin/nvidia-smi");
            candidates.Add("/usr/local/nvidia/bin/nvidia-smi");
        }
        candidates.AddRange(PathCandidates(IsWindows ? "nvidia-smi.exe" : "nvidia-smi"));
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string? FindInPath(string fileName) => PathCandidates(fileName).FirstOrDefault();

    /// <summary>
    /// Ищет библиотеку cuBLAS 13 (cublas64_13.dll / libcublas.so.13): bin сервера, CUDA_PATH/CUDA_HOME, PATH,
    /// типовые места установки CUDA Toolkit 13. Возвращает путь к найденному файлу или null.
    /// </summary>
    public static string? FindCudaLibrary(string? serverBinDir = null)
    {
        var win = IsWindows;
        var libName = win ? "cublas64_13.dll" : "libcublas.so.13";
        var cands = new List<string>();
        if (!string.IsNullOrEmpty(serverBinDir))
            foreach (var n in win ? new[] { libName, "cublasLt64_13.dll" } : new[] { libName, "libcublasLt.so.13" })
                cands.Add(Path.Combine(serverBinDir, n));

        var cudaPath = Environment.GetEnvironmentVariable("CUDA_PATH");
        if (string.IsNullOrWhiteSpace(cudaPath)) cudaPath = Environment.GetEnvironmentVariable("CUDA_HOME");
        if (!string.IsNullOrWhiteSpace(cudaPath))
        {
            if (win) { cands.Add(Path.Combine(cudaPath, "bin", "x64", libName)); cands.Add(Path.Combine(cudaPath, "bin", libName)); }
            else { cands.Add(Path.Combine(cudaPath, "lib64", libName)); cands.Add(Path.Combine(cudaPath, "targets", "x86_64-linux", "lib", libName)); }
        }
        foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            cands.Add(Path.Combine(part, libName));
        if (!win)
            foreach (var part in (Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                cands.Add(Path.Combine(part, libName));

        try
        {
            if (win)
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA GPU Computing Toolkit", "CUDA");
                if (Directory.Exists(root))
                    foreach (var dir in Directory.GetDirectories(root, "v13*"))
                    {
                        cands.Add(Path.Combine(dir, "bin", "x64", libName));
                        cands.Add(Path.Combine(dir, "bin", libName));
                    }
            }
            else
            {
                foreach (var dir in new[] { "/usr/local/cuda/lib64", "/usr/local/cuda-13/lib64", "/usr/lib/x86_64-linux-gnu", "/usr/lib/aarch64-linux-gnu", "/usr/lib64" })
                    cands.Add(Path.Combine(dir, libName));
                if (Directory.Exists("/usr/local"))
                    foreach (var dir in Directory.GetDirectories("/usr/local", "cuda-13*"))
                        cands.Add(Path.Combine(dir, "lib64", libName));
            }
        }
        catch { }
        return cands.FirstOrDefault(File.Exists);
    }

    private static IEnumerable<string> PathCandidates(string fileName)
    {
        var result = new List<string>();
        try
        {
            foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var p = Path.Combine(part, fileName);
                if (File.Exists(p)) result.Add(p);
            }
        }
        catch { }
        return result;
    }

    // ---------------------------------------------------------------- RAM

    public static (double usedGiB, double totalGiB)? ReadRam()
    {
        try
        {
            if (IsWindows) return ReadRamWindows();
            return ReadRamLinux();
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private static (double usedGiB, double totalGiB)? ReadRamWindows()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return null;
        double total = m.ullTotalPhys / 1073741824.0;
        double used = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
        return (used, total);
    }

    private static (double usedGiB, double totalGiB)? ReadRamLinux()
    {
        if (!File.Exists("/proc/meminfo")) return null;
        double totalKb = 0, availKb = 0;
        foreach (var line in File.ReadLines("/proc/meminfo"))
        {
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) totalKb = ParseKb(line);
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) availKb = ParseKb(line);
        }
        if (totalKb <= 0) return null;
        return ((totalKb - availKb) / 1048576.0, totalKb / 1048576.0);
    }

    private static double ParseKb(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    // ---------------------------------------------------------------- поиск папки сервера

    public static string? FindServerDir()
    {
        var roots = new List<string>();
        if (IsWindows)
        {
            foreach (var d in DriveInfo.GetDrives())
                if (d.IsReady && d.DriveType == DriveType.Fixed) roots.Add(d.RootDirectory.FullName);
        }
        else
        {
            roots.Add(HomeDir);
            foreach (var r in new[] { "/opt", "/srv", "/mnt", "/media", "/usr/local", "/home" })
                if (Directory.Exists(r)) roots.Add(r);
        }

        var best = (ver: new System.Version(0, 0), path: (string?)null);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var d in dirs)
            {
                var name = Path.GetFileName(d);
                if (!name.Contains("basalt", StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(BasaltExePath(d))) continue;
                var v = AppSettings.ParseVersion(name);
                if (v == null) continue;
                if (v > best.ver) best = (v, d);
            }
        }
        return best.path;
    }

    // ---------------------------------------------------------------- релизы и права

    /// <summary>Окончание имени ассета релиза для этой платформы.</summary>
    public static string ReleaseAssetSuffix()
    {
        if (IsWindows) return "-windows-x64.zip";
        var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        return arm ? "-linux-arm64.tar.gz" : "-linux-x64.tar.gz";
    }

    public static bool IsExecutable(string path)
    {
        if (IsWindows) return File.Exists(path);
        try
        {
            var mode = File.GetUnixFileMode(path);
            return (mode & UnixFileMode.UserExecute) != 0;
        }
        catch { return File.Exists(path); }
    }

    public static void MakeExecutable(string path)
    {
        if (IsWindows) return;
        try
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch { }
    }
}
