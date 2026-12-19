using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

/// <summary>
/// Общие библиотеки FFmpeg для видео-входа Basalt-RTX40.
/// На Windows это DLL (avcodec*, avformat*, avutil*, swresample*, swscale*) в папке bin сервера.
/// Их можно скачать заранее — тогда они складываются в staging-папку и копируются в bin,
/// как только папка Basalt-RTX40 появится.
/// </summary>
public static class Ffmpeg
{
    private const string ApiUrl = "https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest";

    /// <summary>Куда складывается скачанный FFmpeg, пока папка Basalt-RTX40 ещё не выбрана.</summary>
    public static string StagingDir => Path.Combine(Platform.CacheDir, "ffmpeg");

    /// <summary>Есть ли в папке библиотеки FFmpeg (avformat + avcodec).</summary>
    public static bool HasDlls(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
        try
        {
            var files = Directory.GetFiles(dir, "*.dll").Select(Path.GetFileName).ToList();
            return files.Any(f => f != null && f.StartsWith("avformat", StringComparison.OrdinalIgnoreCase))
                && files.Any(f => f != null && f.StartsWith("avcodec", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    /// <summary>Скачать shared-сборку FFmpeg (BtbN, LGPL) и распаковать нужные DLL в targetDir.</summary>
    public static async Task DownloadAsync(HttpClient http, string targetDir, Action<string>? report = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
        req.Headers.UserAgent.ParseAdd("PaiBasaltTray/1.0");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) throw new Exception($"GitHub API: HTTP {(int)resp.StatusCode}");
        var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject;
        string url = "", name = "";
        if (node?["assets"] is JsonArray arr)
        {
            foreach (var a in arr.OfType<JsonObject>())
            {
                var n = J.S(a["name"]) ?? "";
                if (n.EndsWith("win64-lgpl-shared.zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = J.S(a["browser_download_url"]) ?? "";
                    name = n;
                    break;
                }
            }
        }
        if (url.Length == 0) throw new Exception("FFmpeg asset not found");

        var tmpZip = Path.Combine(Path.GetTempPath(), "PaiBasaltTray", name);
        Directory.CreateDirectory(Path.GetDirectoryName(tmpZip)!);
        using (var r2 = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            r2.EnsureSuccessStatusCode();
            var total = r2.Content.Headers.ContentLength ?? 0;
            await using var src = await r2.Content.ReadAsStreamAsync(ct);
            await using var fs = File.Create(tmpZip);
            var buf = new byte[1 << 20];
            long got = 0;
            int n;
            var sw = Stopwatch.StartNew();
            long last = 0;
            while ((n = await src.ReadAsync(buf.AsMemory(0, buf.Length), ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                got += n;
                if (sw.ElapsedMilliseconds - last > 250)
                {
                    last = sw.ElapsedMilliseconds;
                    report?.Invoke(ModelStore.FormatBytes(got) + (total > 0 ? " / " + ModelStore.FormatBytes(total) : ""));
                }
            }
        }

        Directory.CreateDirectory(targetDir);
        using (var zip = ZipFile.OpenRead(tmpZip))
        {
            foreach (var e in zip.Entries)
            {
                var full = e.FullName.Replace('\\', '/');
                if (!full.Contains("/bin/") || !full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                var fileName = Path.GetFileName(full);
                if (!(fileName.StartsWith("av", StringComparison.OrdinalIgnoreCase) || fileName.StartsWith("sw", StringComparison.OrdinalIgnoreCase))) continue;
                e.ExtractToFile(Path.Combine(targetDir, fileName), overwrite: true);
            }
        }
        try { File.Delete(tmpZip); } catch { }
    }

    /// <summary>Скопировать подготовленные DLL из staging в bin сервера; staging после успешного копирования удаляется.</summary>
    public static bool CopyStagedTo(string? binDir)
    {
        if (string.IsNullOrWhiteSpace(binDir) || !HasDlls(StagingDir)) return false;
        try
        {
            Directory.CreateDirectory(binDir);
            foreach (var f in Directory.GetFiles(StagingDir, "*.dll"))
            {
                var dst = Path.Combine(binDir, Path.GetFileName(f));
                if (!File.Exists(dst)) File.Copy(f, dst);
            }
            if (HasDlls(binDir))
            {
                try { Directory.Delete(StagingDir, recursive: true); } catch { }
                return true;
            }
        }
        catch { }
        return false;
    }
}
