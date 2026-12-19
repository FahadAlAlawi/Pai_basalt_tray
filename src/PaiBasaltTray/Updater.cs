using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

public sealed class ReleaseAsset
{
    public string Name { get; init; } = "";
    public long Size { get; init; }
    public string? Sha256 { get; init; }
    public string Url { get; init; } = "";
}

public sealed class ReleaseInfo
{
    public string Tag { get; init; } = "";
    public string Version { get; init; } = "";
    public string Name { get; init; } = "";
    public string Body { get; init; } = "";
    public DateTime PublishedAt { get; init; }
    public string HtmlUrl { get; init; } = "";
    public ReleaseAsset? Asset { get; init; }
}

public sealed class UpdateProgress
{
    public string Stage { get; init; } = "";
    public double Percent { get; init; }     // 0..100, отрицательное = неопределённый прогресс
    public string Message { get; init; } = "";
}

/// <summary>Проверка релизов на GitHub и загрузка/распаковка обновлений Basalt-RTX40.</summary>
public sealed class Updater
{
    public const string Repo = "FahadAlAlawi/Basalt-RTX40";

    private readonly HttpClient _http;

    public ReleaseInfo? Latest { get; private set; }
    public DateTime? LastCheckedUtc { get; private set; }
    public string? LastError { get; private set; }

    public Updater(HttpClient http) => _http = http;

    public async Task<ReleaseInfo?> CheckAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(20000);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            req.Headers.UserAgent.ParseAdd("BasaltTray/1.0");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                LastError = L.T("upd.err.ghHttp", (int)resp.StatusCode);
                return null;
            }
            var text = await resp.Content.ReadAsStringAsync(cts.Token);
            var node = JsonNode.Parse(text) as JsonObject;
            if (node == null) { LastError = L.T("upd.err.ghEmpty"); return null; }

            var tag = J.S(node["tag_name"]) ?? "";
            var version = AppSettings.DetectVersion(tag);
            var published = DateTime.TryParse(J.S(node["published_at"]), out var dt) ? dt.ToLocalTime() : DateTime.MinValue;

            ReleaseAsset? asset = null;
            if (node["assets"] is JsonArray assets)
            {
                foreach (var a in assets)
                {
                    if (a is not JsonObject ao) continue;
                    var name = J.S(ao["name"]) ?? "";
                    if (!name.EndsWith(Platform.ReleaseAssetSuffix(), StringComparison.OrdinalIgnoreCase)) continue;
                    var digest = J.S(ao["digest"]) ?? "";
                    var sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
                    long size = 0;
                    if (ao["size"] is JsonValue sv && sv.TryGetValue<long>(out var l)) size = l;
                    asset = new ReleaseAsset
                    {
                        Name = name,
                        Size = size,
                        Sha256 = sha,
                        Url = J.S(ao["browser_download_url"]) ?? "",
                    };
                    break;
                }
            }

            Latest = new ReleaseInfo
            {
                Tag = tag,
                Version = version,
                Name = J.S(node["name"]) ?? tag,
                Body = J.S(node["body"]) ?? "",
                PublishedAt = published,
                HtmlUrl = J.S(node["html_url"]) ?? "",
                Asset = asset,
            };
            LastCheckedUtc = DateTime.UtcNow;
            LastError = null;
            return Latest;
        }
        catch (Exception ex)
        {
            LastError = L.T("upd.err.ghNoConn", ex.Message);
            return null;
        }
    }

    public static bool IsNewer(string latestVersion, string installedVersion)
    {
        var a = AppSettings.ParseVersion(latestVersion);
        var b = AppSettings.ParseVersion(installedVersion);
        if (a == null) return false;
        if (b == null) return true;
        return a > b;
    }

    /// <summary>Скачать zip релиза во временную папку, проверить SHA-256.</summary>
    public async Task<string> DownloadAsync(ReleaseAsset asset, string destZip, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destZip)!);
        var part = destZip + ".part";
        try { if (File.Exists(part)) File.Delete(part); } catch { }

        using var req = new HttpRequestMessage(HttpMethod.Get, asset.Url);
        req.Headers.UserAgent.ParseAdd("BasaltTray/1.0");
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw new Exception(L.T("upd.err.http", (int)resp.StatusCode, resp.ReasonPhrase ?? ""));

        long total = resp.Content.Headers.ContentLength ?? asset.Size;
        long received = 0;
        var sw = Stopwatch.StartNew();
        long winBytes = 0;
        var lastReport = TimeSpan.Zero;

        progress.Report(new UpdateProgress { Stage = "download", Percent = 0, Message = L.T("updprog.download", ModelStore.FormatBytes(0), ModelStore.FormatBytes(total)) });

        await using (var stream = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            var buf = new byte[1 << 20];
            int n;
            while ((n = await stream.ReadAsync(buf.AsMemory(0, buf.Length), ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                received += n;
                winBytes += n;
                if (sw.Elapsed - lastReport >= TimeSpan.FromMilliseconds(250))
                {
                    lastReport = sw.Elapsed;
                    double speed = winBytes / sw.Elapsed.TotalSeconds;
                    double pct = total > 0 ? received * 100.0 / total : -1;
                    string eta = speed > 0 && total > 0 ? L.T("updprog.eta", FormatEta((total - received) / speed)) : "";
                    progress.Report(new UpdateProgress
                    {
                        Stage = "download",
                        Percent = pct,
                        Message = L.T("updprog.downloading", ModelStore.FormatBytes(received), ModelStore.FormatBytes(total), ModelStore.FormatBytes(speed), eta),
                    });
                }
            }
        }

        if (total > 0 && received < total)
            throw new Exception(L.T("upd.err.interrupted", ModelStore.FormatBytes(received), ModelStore.FormatBytes(total)));

        if (!string.IsNullOrEmpty(asset.Sha256))
        {
            progress.Report(new UpdateProgress { Stage = "verify", Percent = -1, Message = L.T("updprog.verify") });
            var actual = await ComputeSha256Async(part, ct);
            if (!string.Equals(actual, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(part); } catch { }
                throw new Exception(L.T("upd.err.sha"));
            }
        }

        File.Move(part, destZip, overwrite: true);
        return destZip;
    }

    /// <summary>Распаковать архив релиза (.zip или .tar.gz) в parentDir; вернуть путь к папке с bin/basalt.</summary>
    public static async Task<string> ExtractAsync(string archivePath, string parentDir, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return await ExtractZipAsync(archivePath, parentDir, progress, ct);
        return await ExtractTarGzAsync(archivePath, parentDir, progress, ct);
    }

    private static async Task<string> ExtractZipAsync(string zipPath, string parentDir, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        parentDir = Path.GetFullPath(parentDir);
        using var zip = ZipFile.OpenRead(zipPath);
        var fileEntries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        if (fileEntries.Count == 0) throw new Exception(L.T("upd.err.empty"));

        // общий корневой каталог внутри архива?
        string? root = null;
        var first = fileEntries[0].FullName.Replace('\\', '/');
        var slash = first.IndexOf('/');
        if (slash > 0)
        {
            var candidate = first[..slash];
            bool all = fileEntries.All(e => e.FullName.Replace('\\', '/').StartsWith(candidate + "/", StringComparison.Ordinal));
            if (all) root = candidate;
        }
        // префикс для проверки «путь внутри parentDir» (корректно и для корня диска вида D:\)
        var parentFull = Path.GetFullPath(parentDir);
        var parentPrefix = parentFull.EndsWith(Path.DirectorySeparatorChar) ? parentFull : parentFull + Path.DirectorySeparatorChar;

        var targetDir = root != null
            ? Path.Combine(parentFull, root)
            : Path.Combine(parentFull, Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(zipPath)));
        targetDir = Path.GetFullPath(targetDir);

        if (!targetDir.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
            throw new Exception(L.T("upd.err.badZip"));
        if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
            throw new Exception(L.T("upd.err.exists", targetDir));

        long total = zip.Entries.Sum(e => e.Length);
        long done = 0;
        int count = 0;
        var lastReport = Stopwatch.StartNew();
        progress.Report(new UpdateProgress { Stage = "extract", Percent = 0, Message = L.T("updprog.extract") });

        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var rel = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrEmpty(rel)) continue;
            var dest = Path.GetFullPath(Path.Combine(parentFull, rel));
            if (!dest.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
                throw new Exception(L.T("upd.err.zipSlip", rel));

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            var dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            await Task.Run(() => entry.ExtractToFile(dest, overwrite: true), ct);
            done += entry.Length;
            count++;
            if (lastReport.ElapsedMilliseconds >= 200)
            {
                lastReport.Restart();
                progress.Report(new UpdateProgress
                {
                    Stage = "extract",
                    Percent = total > 0 ? done * 100.0 / total : -1,
                    Message = L.T("updprog.extractProgress", ModelStore.FormatBytes(done), ModelStore.FormatBytes(total), count),
                });
            }
        }

        var binDir = Path.Combine(targetDir, "bin");
        if (Directory.Exists(binDir))
            foreach (var f in Directory.GetFiles(binDir)) Platform.MakeExecutable(f);
        var exe = Platform.BasaltExePath(targetDir);
        if (!File.Exists(exe))
            throw new Exception(L.T("upd.err.noExe"));
        return targetDir;
    }

    /// <summary>Распаковка Linux-архива релиза (.tar.gz) с прогрессом; права +x на bin/*.</summary>
    private static async Task<string> ExtractTarGzAsync(string archivePath, string parentDir, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        var parentFull = Path.GetFullPath(parentDir);
        var parentPrefix = parentFull.EndsWith(Path.DirectorySeparatorChar) ? parentFull : parentFull + Path.DirectorySeparatorChar;

        // первый проход: корневая папка и суммарный размер
        string? root = null;
        long total = 0;
        await Task.Run(() =>
        {
            using var fs = File.OpenRead(archivePath);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            TarEntry? e;
            while ((e = tar.GetNextEntry()) is not null)
            {
                var rel = e.Name.Replace('\\', '/').TrimStart('.', '/');
                if (rel.Length == 0 || rel.EndsWith('/')) continue;
                if (root == null)
                {
                    var slash = rel.IndexOf('/');
                    root = slash > 0 ? rel[..slash] : "";
                }
                if (e.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile)
                    total += e.Length;
            }
        }, ct);

        var targetDir = root is { Length: > 0 }
            ? Path.Combine(parentFull, root)
            : Path.Combine(parentFull, Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(archivePath)));
        targetDir = Path.GetFullPath(targetDir);
        if (!targetDir.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
            throw new Exception(L.T("upd.err.badZip"));
        if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
            throw new Exception(L.T("upd.err.exists", targetDir));

        long done = 0;
        int count = 0;
        var lastReport = Stopwatch.StartNew();
        progress.Report(new UpdateProgress { Stage = "extract", Percent = 0, Message = L.T("updprog.extract") });

        using (var fs = File.OpenRead(archivePath))
        using (var gz = new GZipStream(fs, CompressionMode.Decompress))
        using (var tar = new TarReader(gz))
        {
            TarEntry? e;
            while ((e = tar.GetNextEntry()) is not null)
            {
                ct.ThrowIfCancellationRequested();
                var rel = e.Name.Replace('\\', '/').TrimStart('.', '/');
                if (rel.Length == 0) continue;
                var dest = Path.GetFullPath(Path.Combine(parentFull, rel));
                if (!dest.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new Exception(L.T("upd.err.zipSlip", rel));

                if (e.EntryType == TarEntryType.Directory || rel.EndsWith('/'))
                {
                    Directory.CreateDirectory(dest);
                    continue;
                }
                if (e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile))
                    continue; // ссылки и прочее пропускаем

                var dir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                await Task.Run(() => e.ExtractToFile(dest, overwrite: true), ct);
                done += e.Length;
                count++;
                if (lastReport.ElapsedMilliseconds >= 200)
                {
                    lastReport.Restart();
                    progress.Report(new UpdateProgress
                    {
                        Stage = "extract",
                        Percent = total > 0 ? done * 100.0 / total : -1,
                        Message = L.T("updprog.extractProgress", ModelStore.FormatBytes(done), ModelStore.FormatBytes(total), count),
                    });
                }
            }
        }

        var binDir = Path.Combine(targetDir, "bin");
        if (Directory.Exists(binDir))
            foreach (var f in Directory.GetFiles(binDir)) Platform.MakeExecutable(f);
        var exe = Platform.BasaltExePath(targetDir);
        if (!File.Exists(exe))
            throw new Exception(L.T("upd.err.noExe"));
        return targetDir;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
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

    private static string FormatEta(double seconds)
    {
        if (seconds < 60) return L.T("updprog.etaS", seconds);
        if (seconds < 3600) return L.T("updprog.etaMS", seconds / 60, seconds % 60);
        return L.T("updprog.etaHM", seconds / 3600, (seconds % 3600) / 60);
    }
}
