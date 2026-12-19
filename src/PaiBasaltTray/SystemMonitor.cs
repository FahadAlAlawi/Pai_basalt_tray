using System.Diagnostics;
using System.Globalization;

namespace PaiBasaltTray;

public sealed class GpuSample
{
    public string Name { get; init; } = "";
    public int UtilPct { get; init; }
    public int MemUsedMiB { get; init; }
    public int MemTotalMiB { get; init; }
    public int TempC { get; init; }
    public double PowerW { get; init; }
    public double PowerLimitW { get; init; }
}

public sealed class SystemSample
{
    public GpuSample? Gpu { get; init; }
    public bool HasRam { get; init; }
    public double RamUsedGiB { get; init; }
    public double RamTotalGiB { get; init; }
}

/// <summary>Мониторинг GPU (через nvidia-smi) и системной памяти.</summary>
public sealed class SystemMonitor
{
    public SystemSample Latest { get; private set; } = new();
    public event Action? Changed;

    private readonly string? _smiPath;
    private bool _busy;
    private DateTime _lastGpu = DateTime.MinValue;

    public SystemMonitor()
    {
        _smiPath = Platform.FindNvidiaSmi();
    }

    public bool HasNvidiaSmi => _smiPath != null;

    public async Task PollAsync()
    {
        if (_busy) return;
        if ((DateTime.UtcNow - _lastGpu).TotalMilliseconds < 1500) return;
        _busy = true;
        try
        {
            var ramRaw = Platform.ReadRam();
            var ram = ramRaw.HasValue ? (used: ramRaw.Value.usedGiB, total: ramRaw.Value.totalGiB) : ((double used, double total)?)null;
            var gpu = _smiPath != null ? await ReadGpuAsync(_smiPath) : null;
            _lastGpu = DateTime.UtcNow;
            Latest = new SystemSample
            {
                Gpu = gpu,
                HasRam = ram.HasValue,
                RamUsedGiB = ram?.used ?? 0,
                RamTotalGiB = ram?.total ?? 0,
            };
            Changed?.Invoke();
        }
        finally { _busy = false; }
    }

    private static async Task<GpuSample?> ReadGpuAsync(string smi)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = smi,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[]
                     {
                         "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,power.limit",
                         "--format=csv,noheader,nounits",
                     })
                psi.ArgumentList.Add(a);

            using var p = Process.Start(psi);
            if (p == null) return null;
            var output = await p.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(4));
            try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); } catch { try { p.Kill(true); } catch { } }
            var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(l => l.Trim().Length > 0);
            if (line == null) return null;
            var parts = line.Split(',').Select(s => s.Trim()).ToArray();
            if (parts.Length < 7) return null;
            double Dbl(int i) => double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
            int Num(int i) => (int)Math.Round(Dbl(i));
            return new GpuSample
            {
                Name = parts[0],
                UtilPct = Num(1),
                MemUsedMiB = Num(2),
                MemTotalMiB = Num(3),
                TempC = Num(4),
                PowerW = Dbl(5),
                PowerLimitW = Dbl(6),
            };
        }
        catch
        {
            return null;
        }
    }
}
