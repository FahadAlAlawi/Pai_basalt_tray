using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PaiBasaltTray;

public sealed class PyDepsResult
{
    public bool HasPython { get; set; }
    public string PythonVersion { get; set; } = "";
    public string SourceLabel { get; set; } = "";
    public List<string> Missing { get; } = new();
    public List<string> Wrong { get; } = new();
    public int Total { get; set; }
    public bool Ok => HasPython && Missing.Count == 0 && Wrong.Count == 0;

    /// <summary>Короткое описание проблемы для сообщений (что именно не так).</summary>
    public string ProblemSummary =>
        !HasPython ? "" :
        Missing.Count > 0 ? string.Join(", ", Missing) :
        string.Join("; ", Wrong);
}

/// <summary>
/// Python-окружение сервера Basalt-RTX40. Зависимости из pyproject.toml/uv.lock ставятся в .venv официальной
/// командой `uv sync` (uv при необходимости скачивается с GitHub), запасной вариант — `python -m venv .venv` + pip.
/// </summary>
public static class PythonEnv
{
    private static readonly (string Pip, string Import)[] FallbackDeps =
    {
        ("numpy", "numpy"), ("jinja2", "jinja2"), ("markupsafe", "markupsafe"), ("regex", "regex"),
        ("pyyaml", "yaml"), ("tqdm", "tqdm"), ("pillow", "PIL"), ("pypdf", "pypdf"), ("psutil", "psutil"),
    };

    public static string VenvDir(string serverDir) => Path.Combine(serverDir, ".venv");

    public static string VenvPython(string serverDir) => Platform.IsWindows
        ? Path.Combine(serverDir, ".venv", "Scripts", "python.exe")
        : Path.Combine(serverDir, ".venv", "bin", "python");

    public static bool HasVenv(string serverDir) => !string.IsNullOrWhiteSpace(serverDir) && File.Exists(VenvPython(serverDir));

    // ------------------------------------------------------------------ зависимости из pyproject.toml

    /// <summary>Список зависимостей из секции dependencies = [...] файла pyproject.toml (имя pip, модуль, версия).</summary>
    public static List<(string Pip, string Import, string? Version)> ReadDeps(string serverDir)
    {
        var list = new List<(string, string, string?)>();
        try
        {
            var pp = Path.Combine(serverDir ?? "", "pyproject.toml");
            if (!File.Exists(pp)) return list;
            var text = File.ReadAllText(pp);
            var sec = Regex.Match(text, @"dependencies\s*=\s*\[(.*?)\]", RegexOptions.Singleline);
            if (!sec.Success) return list;
            foreach (Match m in Regex.Matches(sec.Groups[1].Value, "\"([A-Za-z0-9_.\\-]+)\\s*(?:==\\s*([^\"\\s]+))?\""))
            {
                var pip = m.Groups[1].Value;
                var ver = m.Groups[2].Success ? m.Groups[2].Value : null;
                list.Add((pip, ImportName(pip), string.IsNullOrWhiteSpace(ver) ? null : ver));
            }
        }
        catch { }
        return list;
    }

    private static string ImportName(string pip)
    {
        foreach (var d in FallbackDeps)
            if (string.Equals(d.Pip, pip, StringComparison.OrdinalIgnoreCase)) return d.Import;
        return pip.Replace('-', '_');
    }

    // ------------------------------------------------------------------ проверка

    /// <summary>Проверяет, что у сервера есть окружение с нужными пакетами (.venv или подходящий системный Python 3.12+).</summary>
    public static async Task<PyDepsResult> CheckAsync(string serverDir, string pythonDir)
    {
        var res = new PyDepsResult();
        var deps = ReadDeps(serverDir);
        if (deps.Count == 0) deps = FallbackDeps.Select(d => (d.Pip, d.Import, (string?)null)).ToList();
        res.Total = deps.Count;

        string exe = "";
        bool venv = false;
        if (HasVenv(serverDir))
        {
            exe = VenvPython(serverDir);
            venv = true;
        }
        else
        {
            foreach (var dir in new[] { pythonDir, Platform.DetectPythonDir() ?? "" })
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var ver = Platform.GetPythonVersion(dir);
                if (ver != null && Platform.IsPython312Plus(ver))
                {
                    exe = Platform.ResolvePythonExe(dir);
                    res.PythonVersion = ver;
                    break;
                }
            }
        }
        if (exe.Length == 0 || !File.Exists(exe)) return res;

        if (res.PythonVersion.Length == 0)
        {
            var v = Platform.GetPythonVersion(exe);
            res.PythonVersion = v ?? "";
            if (v == null || !Platform.IsPython312Plus(v)) return res;
        }
        res.HasPython = true;
        res.SourceLabel = venv ? $".venv · Python {res.PythonVersion}" : $"Python {res.PythonVersion} · {Path.GetDirectoryName(exe)}";

        var (_, output) = await RunAsync(exe, new[] { "-c", BuildCheckScript(deps) }, serverDir, null, null, CancellationToken.None, 30);
        var missing = ParseList(output, "PBT_MISSING=");
        var wrong = ParseList(output, "PBT_WRONG=");
        if (missing == null)
        {
            // проверку выполнить не удалось — считаем, что пакетов нет
            res.Missing.AddRange(deps.Select(d => d.Pip));
        }
        else
        {
            res.Missing.AddRange(missing.Where(s => s.Length > 0));
            if (wrong != null) res.Wrong.AddRange(wrong.Where(s => s.Length > 0));
        }
        return res;
    }

    private static string BuildCheckScript(List<(string Pip, string Import, string? Version)> deps)
    {
        var sb = new StringBuilder();
        sb.Append("import importlib, importlib.metadata as md\n");
        sb.Append("deps=[");
        foreach (var d in deps) sb.Append($"('{d.Pip}','{d.Import}','{(d.Version ?? "")}'),");
        sb.Append("]\n");
        sb.Append("missing=[]\nwrong=[]\n");
        sb.Append("for name,imp,ver in deps:\n");
        sb.Append(" try:\n");
        sb.Append("  importlib.import_module(imp)\n");
        sb.Append("  v=md.version(name)\n");
        sb.Append("  if ver and v!=ver:\n   wrong.append(name+' '+v+' (need '+ver+')')\n");
        sb.Append(" except Exception:\n");
        sb.Append("  missing.append(name)\n");
        sb.Append("print('PBT_MISSING='+','.join(missing))\n");
        sb.Append("print('PBT_WRONG='+','.join(wrong))\n");
        return sb.ToString();
    }

    private static List<string>? ParseList(string output, string prefix)
    {
        foreach (var raw in (output ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = line[prefix.Length..].Trim();
            return rest.Length == 0 ? new List<string>() : rest.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }
        return null;
    }

    // ------------------------------------------------------------------ установка

    /// <summary>Ставит зависимости сервера: сначала `uv sync` (uv находится или скачивается), затем запасной venv + pip.</summary>
    public static async Task<(bool ok, string? error)> InstallAsync(HttpClient http, string serverDir, string pythonDir, Action<string>? report, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(serverDir) || !Directory.Exists(serverDir))
            return (false, L.T("check.pydepsNeedBasalt"));
        var deps = ReadDeps(serverDir);
        if (deps.Count == 0) deps = FallbackDeps.Select(d => (d.Pip, d.Import, (string?)null)).ToList();
        string? lastErr = null;

        // 1) официальный путь: uv sync — создаёт .venv рядом с pyproject.toml / uv.lock
        try
        {
            var uv = await EnsureUvAsync(http, report, ct);
            report?.Invoke(L.T("check.pydepsWorking"));
            var (code, output) = await RunAsync(uv, new[] { "sync", "--no-progress", "--color", "never" }, serverDir, pythonDir, report, ct, 900);
            if (code == 0)
            {
                var chk = await CheckAsync(serverDir, pythonDir);
                if (chk.Ok) return (true, null);
                lastErr = chk.ProblemSummary;
            }
            else lastErr = Tail(output, 3);
        }
        catch (OperationCanceledException) { return (false, "cancelled"); }
        catch (Exception ex) { lastErr = ex.Message; }

        // 2) запасной путь без uv: python -m venv .venv + pip install версий из pyproject.toml
        try
        {
            string sysPy = "";
            foreach (var dir in new[] { pythonDir, Platform.DetectPythonDir() ?? "" })
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var ver = Platform.GetPythonVersion(dir);
                if (ver != null && Platform.IsPython312Plus(ver)) { sysPy = Platform.ResolvePythonExe(dir); break; }
            }
            if (sysPy.Length == 0)
                return (false, (lastErr != null ? lastErr + " · " : "") + L.T("check.pydepsNeedPython"));

            var venv = VenvDir(serverDir);
            try { if (Directory.Exists(venv)) Directory.Delete(venv, true); } catch { }
            report?.Invoke(L.T("check.pydepsVenvWorking"));
            var (vc, vout) = await RunAsync(sysPy, new[] { "-m", "venv", ".venv" }, serverDir, null, null, ct, 180);
            var vpy = VenvPython(serverDir);
            if (vc != 0 || !File.Exists(vpy)) return (false, Tail(vout, 3) is { Length: > 0 } s ? s : (lastErr ?? "venv failed"));

            var pipArgs = new List<string> { "-m", "pip", "install", "--disable-pip-version-check", "--no-input" };
            foreach (var d in deps) pipArgs.Add(string.IsNullOrEmpty(d.Version) ? d.Pip : d.Pip + "==" + d.Version);
            report?.Invoke(L.T("check.pydepsWorking"));
            var (pc, pout) = await RunAsync(vpy, pipArgs, serverDir, null, report, ct, 900);
            if (pc != 0) return (false, Tail(pout, 3) is { Length: > 0 } s ? s : (lastErr ?? "pip failed"));

            var chk2 = await CheckAsync(serverDir, pythonDir);
            if (chk2.Ok) return (true, null);
            return (false, chk2.ProblemSummary is { Length: > 0 } s2 ? s2 : (lastErr ?? "packages missing"));
        }
        catch (OperationCanceledException) { return (false, "cancelled"); }
        catch (Exception ex) { return (false, ex.Message); }
    }

    // ------------------------------------------------------------------ uv

    public static string? FindUv()
    {
        var name = Platform.IsWindows ? "uv.exe" : "uv";
        var cached = Path.Combine(Platform.CacheDir, "uv", name);
        var cands = new List<string> { cached };
        foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            cands.Add(Path.Combine(part, name));
        if (Platform.IsWindows)
        {
            var home = Platform.HomeDir;
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            cands.Add(Path.Combine(home, ".local", "bin", name));
            cands.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", name));
            cands.Add(Path.Combine(home, ".cargo", "bin", name));
            var cargo = Environment.GetEnvironmentVariable("CARGO_HOME");
            if (!string.IsNullOrWhiteSpace(cargo)) cands.Add(Path.Combine(cargo, "bin", name));
            cands.Add(Path.Combine(local, "Programs", "uv", name));
        }
        else
        {
            var home = Platform.HomeDir;
            cands.Add(Path.Combine(home, ".local", "bin", name));
            cands.Add(Path.Combine(home, ".cargo", "bin", name));
            cands.Add(Path.Combine(home, ".local", "share", "uv", name));
            cands.Add("/usr/local/bin/uv");
            cands.Add("/usr/bin/uv");
        }
        return cands.FirstOrDefault(File.Exists);
    }

    private static string UvAssetSuffix()
    {
        var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        if (Platform.IsWindows)
            return arm ? "uv-aarch64-pc-windows-msvc.zip" : "uv-x86_64-pc-windows-msvc.zip";
        return arm ? "uv-aarch64-unknown-linux-gnu.tar.gz" : "uv-x86_64-unknown-linux-gnu.tar.gz";
    }

    /// <summary>Возвращает путь к uv: установленный в системе или скачанный с GitHub в кэш приложения.</summary>
    public static async Task<string> EnsureUvAsync(HttpClient http, Action<string>? report, CancellationToken ct)
    {
        var existing = FindUv();
        if (existing != null) return existing;

        var suffix = UvAssetSuffix();
        report?.Invoke(L.T("check.pydepsUvWorking"));
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/astral-sh/uv/releases/latest");
        req.Headers.UserAgent.ParseAdd("PaiBasaltTray/1.0");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) throw new Exception($"GitHub API: HTTP {(int)resp.StatusCode}");
        var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject;
        string url = "", name = "", sha = "";
        if (node?["assets"] is JsonArray arr)
        {
            foreach (var a in arr.OfType<JsonObject>())
            {
                var n = J.S(a["name"]) ?? "";
                if (!n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                url = J.S(a["browser_download_url"]) ?? "";
                name = n;
                var digest = J.S(a["digest"]) ?? "";
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = digest[7..];
                break;
            }
        }
        if (url.Length == 0) throw new Exception("uv asset not found");

        var tmp = Path.Combine(Path.GetTempPath(), "PaiBasaltTray", "uv", string.IsNullOrEmpty(name) ? "uv-download" : name);
        Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
        using (var r2 = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            r2.EnsureSuccessStatusCode();
            var total = r2.Content.Headers.ContentLength ?? 0;
            await using var src = await r2.Content.ReadAsStreamAsync(ct);
            await using var fs = File.Create(tmp);
            var buf = new byte[1 << 20];
            long got = 0; int n;
            var sw = Stopwatch.StartNew();
            long last = -1000;
            while ((n = await src.ReadAsync(buf.AsMemory(0, buf.Length), ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                got += n;
                if (sw.ElapsedMilliseconds - last >= 350)
                {
                    last = sw.ElapsedMilliseconds;
                    report?.Invoke(L.T("check.pydepsUvWorking") + $" {ModelStore.FormatBytes(got)}" + (total > 0 ? " / " + ModelStore.FormatBytes(total) : ""));
                }
            }
        }
        if (sha.Length > 0)
        {
            var actual = await Sha256Async(tmp, ct);
            if (!string.Equals(actual, sha, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(tmp); } catch { }
                throw new Exception("uv: SHA-256 mismatch");
            }
        }

        var outDir = Path.Combine(Platform.CacheDir, "uv");
        Directory.CreateDirectory(outDir);
        var target = Path.Combine(outDir, Platform.IsWindows ? "uv.exe" : "uv");
        if (tmp.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(tmp);
            var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.Name, "uv.exe", StringComparison.OrdinalIgnoreCase))
                ?? throw new Exception("uv.exe not found in archive");
            entry.ExtractToFile(target, overwrite: true);
        }
        else
        {
            using var fs = File.OpenRead(tmp);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            TarEntry? e; bool done = false;
            while ((e = tar.GetNextEntry()) is not null)
            {
                var rel = e.Name.Replace('\\', '/').TrimStart('.', '/');
                if (e.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile
                    && string.Equals(Path.GetFileName(rel), "uv", StringComparison.Ordinal))
                {
                    var dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    e.ExtractToFile(target, overwrite: true);
                    done = true;
                    break;
                }
            }
            if (!done) throw new Exception("uv binary not found in archive");
            Platform.MakeExecutable(target);
        }
        try { File.Delete(tmp); } catch { }
        if (!File.Exists(target)) throw new Exception("uv extract failed");
        return target;
    }

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        using var sha = SHA256.Create();
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var buf = new byte[1 << 20];
        int n;
        while ((n = await fs.ReadAsync(buf.AsMemory(0, buf.Length), ct)) > 0)
            sha.TransformBlock(buf, 0, n, null, 0);
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
    }

    // ------------------------------------------------------------------ запуск процессов

    private static async Task<(int code, string output)> RunAsync(string exe, IEnumerable<string> args, string workDir, string? pythonDir, Action<string>? report, CancellationToken ct, int timeoutSec)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = string.IsNullOrWhiteSpace(workDir) ? Environment.CurrentDirectory : workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (!string.IsNullOrWhiteSpace(pythonDir))
        {
            var dir = File.Exists(pythonDir) ? Path.GetDirectoryName(pythonDir) ?? "" : pythonDir;
            if (dir.Length > 0) psi.Environment["PATH"] = dir + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
        }
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUNBUFFERED"] = "1";

        using var proc = new Process { StartInfo = psi };
        var sb = new StringBuilder();
        var sw = Stopwatch.StartNew();
        long lastReport = -1000;
        void OnLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            var clean = line.Trim();
            lock (sb) sb.AppendLine(clean);
            if (report != null && sw.ElapsedMilliseconds - lastReport >= 350)
            {
                lastReport = sw.ElapsedMilliseconds;
                var l = clean.Length > 110 ? clean[..110] + "…" : clean;
                try { report(l); } catch { }
            }
        }
        proc.OutputDataReceived += (_, e) => OnLine(e.Data);
        proc.ErrorDataReceived += (_, e) => OnLine(e.Data);
        try
        {
            if (!proc.Start()) return (-1, "failed to start " + exe);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
        }
        catch (Exception ex) { return (-1, ex.Message); }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, timeoutSec)));
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            return (-1, "timeout");
        }
        try { proc.WaitForExit(); } catch { } // дождаться асинхронного чтения вывода
        string text;
        lock (sb) text = sb.ToString();
        return (proc.ExitCode, text);
    }

    private static string Tail(string? text, int lines)
    {
        var arr = (text ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var s = string.Join(" | ", arr.TakeLast(lines));
        return s.Length > 300 ? s[..300] + "…" : s;
    }
}
