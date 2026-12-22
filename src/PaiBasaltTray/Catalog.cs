using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

public sealed class PackFile
{
    public string FileName { get; init; } = "";
    public long Size { get; init; }
    public string? Sha256 { get; init; }
    public string Url { get; init; } = "";
    public string RepoId { get; init; } = "";
}

public sealed class CatalogModel
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Type { get; init; } = "";
    public int MaxContext { get; init; }
    public List<string> Input { get; init; } = new();
    public string? PackUrl { get; init; }
    public string RepoId { get; init; } = "";
    public List<PackFile> Packs { get; set; } = new();
    public string? Error { get; set; }

    /// <summary>Паки репозитория, относящиеся к этой модели. Репозиторий может быть общим
    /// на несколько моделей семейства (все Gemma 4 — в одной репе); если ни один файл не
    /// совпадает с именем модели, показываем весь список (как раньше).</summary>
    public IReadOnlyList<PackFile> PacksForDisplay
    {
        get
        {
            var matched = Packs.Where(p => PackMatchesModel(Id, p.FileName)).ToList();
            return matched.Count > 0 ? matched : Packs;
        }
    }

    public static bool PackMatchesModel(string id, string fileName)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var name = System.IO.Path.GetFileName(fileName);
        var dot = name.LastIndexOf('.');
        if (dot > 0) name = name[..dot];
        return name.StartsWith(id + "-", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, id, StringComparison.OrdinalIgnoreCase)
            || name.Contains(id, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class DownloadState
{
    public PackFile Pack { get; init; } = null!;
    public string TargetPath { get; init; } = "";
    public long Received;
    public long Total;
    public double Speed;
    public string Phase = "downloading"; // downloading | verifying | done | error | cancelled
    public string? Error;
    public CancellationTokenSource Cts { get; init; } = new();
    public Task? Task;
    public bool Active => Phase is "downloading" or "verifying";
    public double Percent => Total > 0 ? Math.Clamp(Received * 100.0 / Total, 0, 100) : 0;
}

/// <summary>Каталог моделей (docs/models/models.json + Hugging Face) и загрузчик .basalt-файлов.</summary>
public sealed class ModelStore
{
    private readonly AppSettings _settings;
    private readonly HttpClient _http;

    private readonly Dictionary<string, (DateTime at, List<PackFile> packs, string? error)> _packCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string CacheDir = Path.Combine(Platform.CacheDir, "hf");
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(12);

    public Dictionary<string, DownloadState> Downloads { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ModelStore(AppSettings settings, HttpClient http)
    {
        _settings = settings;
        _http = http;
    }

    // ------------------------------------------------------------------ каталог

    public async Task<(List<CatalogModel> models, string? error)> LoadCatalogAsync(string serverDir, bool refresh)
    {
        var path = Path.Combine(serverDir, "docs", "models", "models.json");
        if (!File.Exists(path))
            return (new List<CatalogModel>(), L.T("models.err.catFile", path));

        var models = new List<CatalogModel>();
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path));
            if (node?["models"] is not JsonArray arr)
                return (models, L.T("models.err.catEmpty"));

            foreach (var n in arr)
            {
                if (n is not JsonObject o) continue;
                var pack = J.S(o["pack"]);
                string repoId = "";
                if (!string.IsNullOrEmpty(pack))
                {
                    var idx = pack.IndexOf("huggingface.co/", StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0) repoId = pack[(idx + "huggingface.co/".Length)..].Trim('/');
                }
                var inputs = new List<string>();
                if (o["input"] is JsonArray ia)
                    foreach (var i in ia)
                        if (J.S(i) is { } s) inputs.Add(s);

                models.Add(new CatalogModel
                {
                    Id = J.S(o["id"]) ?? "",
                    Name = J.S(o["name"]) ?? J.S(o["id"]) ?? "",
                    Type = J.S(o["type"]) ?? "",
                    MaxContext = J.I(o["maxContext"]) ?? 0,
                    Input = inputs,
                    PackUrl = pack,
                    RepoId = repoId,
                });
            }
        }
        catch (Exception ex)
        {
            return (models, L.T("models.err.catRead", ex.Message));
        }

        var tasks = models.Where(m => !string.IsNullOrEmpty(m.RepoId)).Select(async m =>
        {
            try
            {
                var (packs, err) = await LoadPacksAsync(m.RepoId, refresh).ConfigureAwait(false);
                m.Packs = packs;
                m.Error = err;
            }
            catch (Exception ex)
            {
                m.Error = ex.Message;
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return (models, null);
    }

    private async Task<(List<PackFile> packs, string? error)> LoadPacksAsync(string repoId, bool refresh)
    {
        lock (_packCache)
        {
            if (!refresh && _packCache.TryGetValue(repoId, out var c) && DateTime.UtcNow - c.at < CacheTtl)
                return (c.packs, c.error);
        }

        var cacheFile = Path.Combine(CacheDir, repoId.Replace('/', '_').Replace('\\', '_') + ".json");
        if (!refresh)
        {
            try
            {
                if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < CacheTtl)
                {
                    var cached = ParseTree(File.ReadAllText(cacheFile), repoId);
                    if (cached.Count > 0)
                    {
                        lock (_packCache) _packCache[repoId] = (DateTime.UtcNow, cached, null);
                        return (cached, null);
                    }
                }
            }
            catch { /* устаревший/битый кэш — обновим */ }
        }

        try
        {
            using var cts = new CancellationTokenSource(25000);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://huggingface.co/api/models/{repoId}/tree/main");
            req.Headers.UserAgent.ParseAdd("BasaltTray/1.0");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var err = L.T("models.err.hfHttp", (int)resp.StatusCode);
                lock (_packCache) _packCache[repoId] = (DateTime.UtcNow, new List<PackFile>(), err);
                return (new List<PackFile>(), err);
            }
            var text = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            var packs = ParseTree(text, repoId);
            try
            {
                Directory.CreateDirectory(CacheDir);
                File.WriteAllText(cacheFile, text);
            }
            catch { }
            lock (_packCache) _packCache[repoId] = (DateTime.UtcNow, packs, null);
            return (packs, null);
        }
        catch (Exception ex)
        {
            var err = L.T("models.err.hfNoConn", ex.Message);
            lock (_packCache) _packCache[repoId] = (DateTime.UtcNow, new List<PackFile>(), err);
            return (new List<PackFile>(), err);
        }
    }

    private static List<PackFile> ParseTree(string json, string repoId)
    {
        var list = new List<PackFile>();
        try
        {
            var node = JsonNode.Parse(json);
            if (node is not JsonArray arr) return list;
            foreach (var e in arr)
            {
                if (e is not JsonObject o) continue;
                var path = J.S(o["path"]) ?? "";
                if (!path.EndsWith(".basalt", StringComparison.OrdinalIgnoreCase)) continue;
                var lfs = o["lfs"] as JsonObject;
                long size = 0;
                if (lfs?["size"] is JsonValue sv && sv.TryGetValue<long>(out var lsz)) size = lsz;
                else if (o["size"] is JsonValue sv2 && sv2.TryGetValue<long>(out var sz2)) size = sz2;
                var sha = lfs != null ? J.S(lfs["oid"]) : null;
                list.Add(new PackFile
                {
                    FileName = path,
                    Size = size,
                    Sha256 = string.IsNullOrEmpty(sha) ? null : sha,
                    RepoId = repoId,
                    Url = $"https://huggingface.co/{repoId}/resolve/main/{string.Join("/", path.Split('/').Select(Uri.EscapeDataString))}",
                });
            }
        }
        catch { }
        return list.OrderBy(p => p.Size).ToList();
    }

    // ------------------------------------------------------------------ загрузка

    public DownloadState StartDownload(PackFile pack, string modelsDir)
    {
        var target = Path.Combine(modelsDir, pack.FileName);

        lock (Downloads)
        {
            if (Downloads.TryGetValue(target, out var existing) && existing.Active)
                return existing;
            var d = new DownloadState
            {
                Pack = pack,
                TargetPath = target,
                Total = pack.Size,
                Received = File.Exists(target + ".part") ? new FileInfo(target + ".part").Length : 0,
            };
            Downloads[target] = d;
            d.Task = Task.Run(() => RunDownloadAsync(d));
            return d;
        }
    }

    public void CancelDownload(string targetPath)
    {
        DownloadState? d;
        lock (Downloads)
        {
            if (!Downloads.TryGetValue(targetPath, out d)) return;
        }
        try { d.Cts.Cancel(); } catch { }
    }

    private async Task RunDownloadAsync(DownloadState d)
    {
        var part = d.TargetPath + ".part";
        var ct = d.Cts.Token;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(d.TargetPath)!);

            long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (d.Total > 0 && existing > d.Total)
            {
                File.Delete(part);
                existing = 0;
            }

            bool alreadyComplete = d.Total > 0 && existing == d.Total;

            if (!alreadyComplete)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, d.Pack.Url);
                req.Headers.UserAgent.ParseAdd("BasaltTray/1.0");
                req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
                if (existing > 0) req.Headers.Range = new RangeHeaderValue(existing, null);

                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0 && (d.Total == 0 || existing >= d.Total))
                {
                    alreadyComplete = true; // .part уже полный
                }
                else
                {
                    bool append;
                    if (resp.StatusCode == HttpStatusCode.PartialContent) append = true;
                    else if (resp.IsSuccessStatusCode) { append = false; existing = 0; }
                    else throw new Exception($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");

                    if (d.Total <= 0)
                    {
                        var contentLen = resp.Content.Headers.ContentLength;
                        if (contentLen is > 0) d.Total = existing + contentLen.Value;
                    }

                    d.Received = existing;
                    await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    await using var fs = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
                    var buf = new byte[1 << 20];
                    var sw = Stopwatch.StartNew();
                    long winBytes = 0;
                    int n;
                    while ((n = await stream.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false)) > 0)
                    {
                        await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                        d.Received += n;
                        winBytes += n;
                        if (sw.ElapsedMilliseconds >= 500)
                        {
                            d.Speed = winBytes / sw.Elapsed.TotalSeconds;
                            sw.Restart();
                            winBytes = 0;
                        }
                    }
                    await fs.FlushAsync(ct).ConfigureAwait(false);

                    if (d.Total > 0 && d.Received < d.Total)
                        throw new Exception(L.T("models.err.dlInterrupted", d.Received, d.Total));
                }
            }

            if (!string.IsNullOrEmpty(d.Pack.Sha256))
            {
                d.Phase = "verifying";
                d.Speed = 0;
                d.Received = 0;
                var ok = await VerifySha256Async(part, d.Pack.Sha256!, d, ct).ConfigureAwait(false);
                if (!ok)
                {
                    try { File.Delete(part); } catch { }
                    throw new Exception(L.T("models.err.dlSha"));
                }
            }

            File.Move(part, d.TargetPath, overwrite: true);
            if (d.Total <= 0) d.Total = new FileInfo(d.TargetPath).Length;
            d.Received = d.Total;
            d.Speed = 0;
            d.Phase = "done";
        }
        catch (OperationCanceledException)
        {
            d.Speed = 0;
            d.Phase = "cancelled";
        }
        catch (Exception ex)
        {
            d.Speed = 0;
            d.Error = ex.Message;
            d.Phase = "error";
        }
    }

    private static async Task<bool> VerifySha256Async(string path, string expectedHex, DownloadState d, CancellationToken ct)
    {
        using var sha = SHA256.Create();
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var buf = new byte[1 << 20];
        long read = 0;
        int n;
        while ((n = await fs.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false)) > 0)
        {
            sha.TransformBlock(buf, 0, n, null, 0);
            read += n;
            d.Received = read;
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        var hex = Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
        return string.Equals(hex, expectedHex.Trim().ToLowerInvariant(), StringComparison.Ordinal);
    }

    public static string FormatBytes(double bytes)
    {
        var ci = L.Culture;
        if (bytes >= 1L << 30) return string.Format(ci, "{0:0.00} {1}", bytes / (1L << 30), L.T("unit.gb"));
        if (bytes >= 1L << 20) return string.Format(ci, "{0:0.0} {1}", bytes / (1L << 20), L.T("unit.mb"));
        if (bytes >= 1L << 10) return string.Format(ci, "{0:0.0} {1}", bytes / (1L << 10), L.T("unit.kb"));
        return string.Format(ci, "{0:0} {1}", bytes, L.T("unit.b"));
    }

    /// <summary>
    /// Рекомендованные настройки модели из каталога docs/models/models.json (поле "recommend": kv, context).
    /// Сопоставление по имени файла/алиаса с id модели: точное, затем с "-" (id-NVFP4…), затем вхождение.
    /// Возвращает null, если модели нет в каталоге или рекомендаций нет.
    /// </summary>
    public static (string? kv, int? context)? FindRecommendation(string serverDir, string modelPathOrAlias)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(serverDir)) return null;
            var path = Path.Combine(serverDir, "docs", "models", "models.json");
            if (!File.Exists(path)) return null;
            var node = JsonNode.Parse(File.ReadAllText(path));
            if (node?["models"] is not JsonArray arr) return null;

            var name = Path.GetFileNameWithoutExtension(modelPathOrAlias.Trim());
            if (name.Length == 0) return null;

            JsonObject? best = null;
            int bestScore = 0;
            foreach (var n in arr)
            {
                if (n is not JsonObject o) continue;
                var id = J.S(o["id"]) ?? "";
                if (id.Length == 0) continue;
                int score = 0;
                if (string.Equals(name, id, StringComparison.OrdinalIgnoreCase)) score = 3;
                else if (name.StartsWith(id + "-", StringComparison.OrdinalIgnoreCase)) score = 2;
                else if (name.Contains(id, StringComparison.OrdinalIgnoreCase)) score = 1;
                if (score > bestScore) { best = o; bestScore = score; }
            }
            if (best?["recommend"] is not JsonObject rec) return null;

            string? kv = null;
            if (rec["kv"] is JsonArray rk)
                foreach (var x in rk)
                    if (J.S(x) is { Length: > 0 } s) { kv = s; break; }
            int? ctx = J.I(rec["context"]);
            if (kv == null && ctx == null) return null;
            return (kv, ctx);
        }
        catch { return null; }
    }
}
