using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

public enum ServerPhase { Stopped, Starting, Running, Stopping, Error }

public sealed class ModelInfo
{
    public string Id { get; init; } = "";
    public string Status { get; init; } = "unloaded"; // loaded | loading | unloaded | failed
    public bool Asleep { get; init; }
    public int? ContextLength { get; init; }
    public string? Error { get; init; }
    public bool IsLoaded => Status == "loaded";
}

/// <summary>Снимок состояния сервера, обновляется опросом раз в секунду.</summary>
public sealed class ServerSnapshot
{
    public ServerPhase Phase { get; init; } = ServerPhase.Stopped;
    public bool HttpUp { get; init; }
    public string? Model { get; init; }
    public bool Loaded { get; init; }
    public bool Loading { get; init; }
    public double? LoadPercent { get; init; }
    public string? SwapFrom { get; init; }
    public string? SwapTo { get; init; }
    public string? SwapPhase { get; init; }
    public double SwapElapsed { get; init; }
    public int SwapWaiting { get; init; }
    public bool Paused { get; init; }
    public bool Busy { get; init; }
    public string? ActivityPhase { get; init; }
    public double? TokPerSec { get; init; }
    public int Generated { get; init; }
    public int PromptTokens { get; init; }
    public double ElapsedS { get; init; }
    public IReadOnlyList<ModelInfo> Models { get; init; } = Array.Empty<ModelInfo>();
    public string? Error { get; init; }
    public int? ExitCode { get; init; }
    public bool OwnProcess { get; init; }
    public int? Pid { get; init; }
    public DateTime? StartedAt { get; init; }

    public ModelInfo? CurrentModelInfo => Models.FirstOrDefault(m => string.Equals(m.Id, Model, StringComparison.OrdinalIgnoreCase));
    public bool Asleep => CurrentModelInfo?.Asleep ?? false;
    public bool AnyLoading => Loading || Models.Any(m => m.Status == "loading");

    public ModelInfo? FindModel(string id) =>
        Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Управление процессом сервера Basalt-RTX40 и опрос его HTTP-API.</summary>
public sealed class ServerController
{
    private readonly AppSettings _settings;
    private readonly Func<BasaltConfig> _config;
    private readonly BasaltApi _api = new();
    private readonly SynchronizationContext _ui;

    private Process? _proc;
    private bool _expectedStop;
    private bool _stopping;
    private bool _polling;
    private StreamWriter? _logWriter;
    private readonly object _logLock = new();

    private ServerPhase _phase = ServerPhase.Stopped;
    private string? _lastError;
    private int? _exitCode;
    private DateTime? _startedAt;
    private DateTime _startingSince = default;
    private int _restartAttempts;
    private DateTime _restartWindowStart = DateTime.MinValue;

    private string? _keyCache;
    private DateTime _keyStamp;

    public ServerSnapshot Snapshot { get; private set; } = new();

    /// <summary>HTTP-клиент управляющего API (для чата и других прямых запросов к серверу).</summary>
    public BasaltApi Api => _api;

    /// <summary>Состояние обновилось (вызывается в UI-потоке).</summary>
    public event Action? Changed;

    /// <summary>Сервер неожиданно завершился (вызывается в UI-потоке).</summary>
    public event Action<string>? Crashed;

    public ServerController(AppSettings settings, SynchronizationContext ui, Func<BasaltConfig> config)
    {
        _settings = settings;
        _ui = ui;
        _config = config;
    }

    /// <summary>Новый случайный API-ключ (64 hex-символа).</summary>
    public static string NewApiKey() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    public string? ReadKey()
    {
        try
        {
            var p = _settings.KeyFile;
            if (!File.Exists(p)) { _keyCache = null; return null; }
            var w = File.GetLastWriteTimeUtc(p);
            if (_keyCache == null || w != _keyStamp)
            {
                _keyCache = File.ReadLines(p).FirstOrDefault()?.Trim();
                _keyStamp = w;
            }
            return _keyCache;
        }
        catch { return null; }
    }

    public BasaltApi.Target Target()
    {
        var cfg = _config();
        return new BasaltApi.Target(cfg.BaseUrl, ReadKey());
    }

    private bool ProcAlive()
    {
        var p = _proc;
        if (p == null) return false;
        try { return !p.HasExited; } catch { return false; }
    }

    private static bool SafeHasExited(Process p)
    {
        try { return p.HasExited; } catch { return true; }
    }

    private int? SafePid()
    {
        try { return _proc?.Id; } catch { return null; }
    }

    private void AppendLog(string line)
    {
        lock (_logLock)
        {
            try { _logWriter?.WriteLine(line); } catch { /* файл журнала недоступен */ }
        }
    }

    private void CleanupWriter()
    {
        lock (_logLock)
        {
            try { _logWriter?.Flush(); _logWriter?.Dispose(); } catch { }
            _logWriter = null;
        }
    }

    // ------------------------------------------------------------------ старт / стоп

    public async Task<(bool ok, string? error)> StartAsync()
    {
        if (ProcAlive()) return (true, null);

        // сервер уже запущен (например, вручную) — просто подхватываем
        if (await _api.GetAsync(Target(), "/health", 700) != null)
        {
            _phase = ServerPhase.Running;
            await PollAsync();
            return (true, null);
        }

        var exe = _settings.ExePath;
        var cfg = _settings.ConfigFile;
        var key = _settings.KeyFile;

        if (string.IsNullOrEmpty(_settings.ServerDir) || !File.Exists(exe))
            return (false, L.T("srv.err.noExe", exe));
        if (!File.Exists(cfg))
            return (false, L.T("srv.err.noConfig", cfg));
        // Basalt-RTX40 отказывается стартовать с пустым списком моделей — говорим об этом прямо
        if (_config().Models.Count == 0)
            return (false, L.T("srv.err.noModels"));

        // Python-пакеты сервера (.venv или системный Python 3.12+): без них сервер упадёт при загрузке модели
        try
        {
            var deps = await PythonEnv.CheckAsync(_settings.ServerDir, _settings.EffectivePythonDir());
            if (!deps.Ok)
                return (false, L.T("srv.err.noDeps", deps.HasPython ? deps.ProblemSummary : L.T("check.pydepsNeedPython")));
        }
        catch { /* проверка окружения не должна мешать запуску */ }

        if (!File.Exists(key))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(key)!);
                File.WriteAllText(key, NewApiKey() + "\n");
                _keyCache = null;
            }
            catch (Exception ex)
            {
                return (false, L.T("srv.err.key", ex.Message));
            }
        }

        var logPath = _settings.LogFile;
        try
        {
            var logDir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(logDir)) Directory.CreateDirectory(logDir);
        }
        catch { }

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = _settings.ServerDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("serve");
        psi.ArgumentList.Add("--config");
        psi.ArgumentList.Add(cfg);
        psi.ArgumentList.Add("--api-key-file");
        psi.ArgumentList.Add(key);

        var pyDir = _settings.EffectivePythonDir();
        if (!string.IsNullOrEmpty(pyDir))
            psi.Environment["PATH"] = pyDir + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUNBUFFERED"] = "1";

        try
        {
            lock (_logLock)
            {
                _logWriter = new StreamWriter(
                    new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                    new UTF8Encoding(false)) { AutoFlush = true };
            }
            AppendLog($"[tray] запуск сервера: {exe} serve --config \"{cfg}\" ({DateTime.Now:yyyy-MM-dd HH:mm:ss})");

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) AppendLog(e.Data); };
            proc.Exited += (s, e) =>
            {
                int code = -1;
                try { code = proc.ExitCode; } catch { }
                _ui.Post(_ => OnProcessExited(proc, code), null);
            };

            _expectedStop = false;
            _stopping = false;
            _lastError = null;
            _exitCode = null;
            _restartAttempts = 0;
            _startingSince = DateTime.UtcNow;

            if (!proc.Start())
            {
                CleanupWriter();
                return (false, L.T("srv.err.noProc"));
            }
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            _proc = proc;
            _phase = ServerPhase.Starting;
            _startedAt = DateTime.Now;
            await PollAsync();
            return (true, null);
        }
        catch (Exception ex)
        {
            CleanupWriter();
            return (false, L.T("srv.err.start", ex.Message));
        }
    }

    public async Task StopAsync()
    {
        if (_stopping) return;
        _stopping = true;
        _expectedStop = true;
        try
        {
            var t = Target();
            bool httpUp = await _api.GetAsync(t, "/health", 1200) != null;
            if (httpUp)
            {
                AppendLog("[tray] остановка сервера (POST /shutdown)…");
                await _api.PostAsync(t, "/shutdown", new { }, 5000);
                var deadline = DateTime.UtcNow.AddSeconds(45);
                while (DateTime.UtcNow < deadline)
                {
                    bool alive = _proc != null ? !SafeHasExited(_proc) : await _api.GetAsync(t, "/health", 600) != null;
                    if (!alive) break;
                    await Task.Delay(350);
                }
            }

            var p = _proc;
            if (p != null && !SafeHasExited(p))
            {
                AppendLog("[tray] принудительное завершение процесса…");
                try { p.Kill(entireProcessTree: true); } catch { }
                try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
            }
            CleanupWriter();
            AppendLog($"[tray] сервер остановлен ({DateTime.Now:HH:mm:ss})");
        }
        finally
        {
            var p = _proc;
            _proc = null;
            try { p?.Dispose(); } catch { }
            _phase = ServerPhase.Stopped;
            _lastError = null;
            _exitCode = null;
            _stopping = false;
            _expectedStop = false;
            _startingSince = default;
            await PollAsync();
        }
    }

    public async Task RestartAsync()
    {
        await StopAsync();
        await StartAsync();
    }

    // ------------------------------------------------------------------ события процесса

    private void OnProcessExited(Process proc, int code)
    {
        if (!ReferenceEquals(_proc, proc)) return;

        CleanupWriter();
        AppendLog($"[tray] процесс сервера завершился, код {code} ({DateTime.Now:HH:mm:ss})");

        if (_expectedStop || _stopping)
        {
            _phase = ServerPhase.Stopped;
            _proc = null;
            _ = PollAsync();
            return;
        }

        _phase = ServerPhase.Error;
        _exitCode = code;
        _lastError = code != 0 ? L.T("srv.err.exitCode", code) : L.T("srv.err.exited");
        _proc = null;
        try { proc.Dispose(); } catch { }

        Crashed?.Invoke(_lastError);
        _ = PollAsync();
        if (_settings.AutoRestartOnCrash) _ = ScheduleRestartAsync();
    }

    private async Task ScheduleRestartAsync()
    {
        var now = DateTime.UtcNow;
        if ((now - _restartWindowStart).TotalMinutes > 10)
        {
            _restartWindowStart = now;
            _restartAttempts = 0;
        }
        if (_restartAttempts >= 3)
        {
            AppendLog("[tray] автоперезапуск остановлен: слишком много попыток подряд");
            return;
        }
        _restartAttempts++;
        await Task.Delay(3000);
        if (_phase == ServerPhase.Error && !ProcAlive() && !_stopping)
        {
            AppendLog("[tray] автоперезапуск сервера…");
            await StartAsync();
        }
    }

    // ------------------------------------------------------------------ опрос

    public async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var t = Target();
            var health = await _api.GetAsync(t, "/health", 1200);
            JsonNode? models = null, status = null;
            if (health != null)
            {
                models = await _api.GetAsync(t, "/v1/models", 1500);
                status = await _api.GetAsync(t, "/status", 1200);
            }

            var modelList = new List<ModelInfo>();
            if (models is JsonObject mo && mo["data"] is JsonArray arr)
            {
                foreach (var n in arr)
                {
                    if (n is not JsonObject o) continue;
                    modelList.Add(new ModelInfo
                    {
                        Id = J.S(o["id"]) ?? "",
                        Status = J.S(o["status"]?["value"]) ?? "unloaded",
                        Asleep = J.B(o["asleep"]) ?? false,
                        ContextLength = J.I(o["context_length"]) ?? J.I(o["meta"]?["n_ctx"]),
                        Error = J.S(o["status"]?["error"]),
                    });
                }
            }

            bool busy = false;
            string? activity = null;
            double? tokPerSec = null;
            int generated = 0, promptTokens = 0;
            double elapsed = 0;
            if (status is JsonObject st)
            {
                busy = J.B(st["busy"]) ?? false;
                activity = J.S(st["phase"]);
                tokPerSec = J.D(st["tokens_per_s"]);
                generated = J.I(st["generated"]) ?? 0;
                promptTokens = J.I(st["prompt_tokens"]) ?? 0;
                elapsed = J.D(st["elapsed_s"]) ?? 0;
            }

            bool procAlive = ProcAlive();
            if (_stopping) _phase = ServerPhase.Stopping;
            else if (health != null)
            {
                if (_phase == ServerPhase.Error) { _lastError = null; _exitCode = null; }
                _phase = ServerPhase.Running;
                _startingSince = default;
            }
            else if (procAlive)
            {
                _phase = ServerPhase.Starting;
                if (_startingSince == default) _startingSince = DateTime.UtcNow;
                else if ((DateTime.UtcNow - _startingSince).TotalSeconds > 240)
                {
                    _phase = ServerPhase.Error;
                    _lastError = L.T("srv.err.noHttp");
                }
            }
            else if (_phase == ServerPhase.Error) { /* остаётся ошибкой до следующего запуска */ }
            else _phase = ServerPhase.Stopped;

            var swap = health?["swap"] as JsonObject;
            Snapshot = new ServerSnapshot
            {
                Phase = _phase,
                HttpUp = health != null,
                Model = health != null ? J.S(health["model"]) : null,
                Loaded = health != null && (J.B(health["loaded"]) ?? false),
                Loading = health != null && (J.B(health["loading"]) ?? false),
                LoadPercent = health != null ? J.D(health["percent"]) : null,
                Paused = health != null && (J.B(health["paused"]) ?? false),
                SwapFrom = swap != null ? J.S(swap["from"]) : null,
                SwapTo = swap != null ? J.S(swap["to"]) : null,
                SwapPhase = swap != null ? J.S(swap["phase"]) : null,
                SwapElapsed = swap != null ? (J.D(swap["elapsed_s"]) ?? 0) : 0,
                SwapWaiting = swap != null ? (J.I(swap["waiting"]) ?? 0) : 0,
                Busy = busy,
                ActivityPhase = activity,
                TokPerSec = tokPerSec,
                Generated = generated,
                PromptTokens = promptTokens,
                ElapsedS = elapsed,
                Models = modelList,
                Error = _lastError,
                ExitCode = _exitCode,
                OwnProcess = procAlive,
                Pid = procAlive ? SafePid() : null,
                StartedAt = procAlive ? _startedAt : null,
            };
            Changed?.Invoke();
        }
        finally { _polling = false; }
    }

    // ------------------------------------------------------------------ управление моделями

    public Task<ApiResult> LoadModelAsync(string id) =>
        _api.PostAsync(Target(), "/v1/load", new { model = id }, 3600_000);

    public Task<ApiResult> UnloadModelAsync(string id) =>
        _api.PostAsync(Target(), "/v1/unload", new { model = id }, 120_000);

    public Task<ApiResult> SleepModelAsync(string id) =>
        _api.PostAsync(Target(), "/sleep", new { model = id }, 180_000);

    public Task<ApiResult> WakeModelAsync(string id) =>
        _api.PostAsync(Target(), "/wake", new { model = id }, 180_000);

    public Task<ApiResult> PauseAsync() =>
        _api.PostAsync(Target(), "/pause", new { }, 15_000);

    public Task<ApiResult> ResumeAsync() =>
        _api.PostAsync(Target(), "/wake", new { }, 15_000);
}
