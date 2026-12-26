using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PaiBasaltTray;

/// <summary>Дефолты сэмплинга из .basalt-пака: секция meta → gguf_kv (general.sampling.*) и имя модели.</summary>
public sealed class ModelPackInfo
{
    public string? DisplayName { get; set; }
    public double? Temperature { get; set; }
    public double? TopP { get; set; }
    public int? TopK { get; set; }
    public double? MinP { get; set; }
    public double? RepetitionPenalty { get; set; }
    public int? PenaltyLastN { get; set; }

    public bool HasSampling =>
        Temperature.HasValue || TopP.HasValue || TopK.HasValue ||
        MinP.HasValue || RepetitionPenalty.HasValue || PenaltyLastN.HasValue;
}

/// <summary>Читает шапку .basalt-пака (формат include/basalt/core/model_format.hpp, версии 2 и 3) и первые 1 МиБ
/// JSON-секции meta, где лежит gguf_kv с general.sampling.* — тех же ключей, что Basalt берёт как дефолты модели.</summary>
public static class ModelMeta
{
    private const int MetaProbeBytes = 1 << 20;

    // ENTRY: name[64] offset u64 bytes u64 sha256[32] part u8 pad[15] = 128 байт; HEADER = 64 байта.
    private const int HeaderBytes = 64, EntryBytes = 128;

    private static readonly Regex SamplingRx = new(
        "\"general\\.sampling\\.(temp|top_p|top_k|min_p|penalty_repeat|penalty_last_n)\"\\s*:\\s*(-?[0-9][0-9.eE+\\-]*)",
        RegexOptions.CultureInvariant);

    private static readonly Regex GeneralNameRx = new(
        "\"general\\.name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.CultureInvariant);

    private static readonly Regex TopNameRx = new(
        "\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.CultureInvariant);

    public static ModelPackInfo? TryRead(string? path)
    {
        try
        {
            path = (path ?? "").Trim();
            if (path.Length == 0 || !File.Exists(path)) return null;

            var hdr = new byte[HeaderBytes];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Read(hdr, 0, HeaderBytes) != HeaderBytes) return null;
            }
            if (!hdr.AsSpan(0, 8).SequenceEqual("BASALTMF"u8)) return null;
            uint version = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(8));
            if (version != 2 && version != 3) return null;
            uint nSections = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(12));
            if (nSections == 0 || nSections > 400) return null;

            var table = new byte[nSections * EntryBytes];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Position = HeaderBytes;
                int got = 0;
                while (got < table.Length)
                {
                    int k = fs.Read(table, got, table.Length - got);
                    if (k <= 0) return null;
                    got += k;
                }
            }

            ulong metaOff = 0, metaSize = 0;
            int metaPart = 0;
            bool found = false;
            for (int i = 0; i < nSections; i++)
            {
                var e = table.AsSpan(i * EntryBytes, EntryBytes);
                int nl = e[..64].IndexOf((byte)0);
                string name = Encoding.ASCII.GetString(e[..(nl < 0 ? 64 : nl)]);
                if (name != "meta") continue;
                metaOff = BinaryPrimitives.ReadUInt64LittleEndian(e[64..]);
                metaSize = BinaryPrimitives.ReadUInt64LittleEndian(e[72..]);
                metaPart = e[112];
                found = true;
                break;
            }
            if (!found || metaSize == 0) return null;

            string src = path;
            if (metaPart > 0)
            {
                const string first = "-01.basalt";
                if (!path.EndsWith(first, StringComparison.OrdinalIgnoreCase)) return null;
                src = path[..^first.Length] + "-" + (metaPart + 1).ToString("00", CultureInfo.InvariantCulture) + ".basalt";
                if (!File.Exists(src)) return null;
            }

            int probe = (int)Math.Min(metaSize, (ulong)MetaProbeBytes);
            var buf = new byte[probe];
            int read = 0;
            using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Position = (long)metaOff;
                while (read < probe)
                {
                    int k = fs.Read(buf, read, probe - read);
                    if (k <= 0) break;
                    read += k;
                }
            }
            if (read == 0) return null;
            string text = Encoding.UTF8.GetString(buf, 0, read);

            var info = new ModelPackInfo();
            foreach (Match m in SamplingRx.Matches(text))
            {
                if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v)) continue;
                switch (m.Groups[1].Value)
                {
                    case "temp": info.Temperature = Math.Round(v, 4); break;
                    case "top_p": info.TopP = Math.Round(v, 4); break;
                    case "top_k": info.TopK = (int)Math.Round(v); break;
                    case "min_p": info.MinP = Math.Round(v, 4); break;
                    case "penalty_repeat": info.RepetitionPenalty = Math.Round(v, 4); break;
                    case "penalty_last_n": info.PenaltyLastN = (int)Math.Round(v); break;
                }
            }

            var nm = GeneralNameRx.Match(text);
            if (!nm.Success) nm = TopNameRx.Match(text, 0, Math.Min(text.Length, 4096)); // верхнеуровневый "name" в начале meta
            if (nm.Success)
            {
                try { info.DisplayName = JsonSerializer.Deserialize<string>("\"" + nm.Groups[1].Value + "\""); }
                catch { info.DisplayName = nm.Groups[1].Value; }
            }
            return info;
        }
        catch
        {
            return null;
        }
    }
}
