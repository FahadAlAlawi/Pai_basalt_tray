using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

/// <summary>Вызовы служебных команд basalt.exe (config check и т.п.).</summary>
public static class BasaltCli
{
    public static async Task<(bool ok, string[] errors, string raw)> ConfigCheckAsync(string serverDir, string pythonDir, string configPath)
    {
        var exe = Platform.BasaltExePath(serverDir);
        if (!File.Exists(exe))
            return (false, new[] { L.T("cli.noExe") }, "");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = serverDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("config");
            psi.ArgumentList.Add("check");
            psi.ArgumentList.Add(configPath);
            psi.ArgumentList.Add("--json");
            if (!string.IsNullOrEmpty(pythonDir))
                psi.Environment["PATH"] = pythonDir + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            using var p = Process.Start(psi);
            if (p == null) return (false, new[] { L.T("cli.startFail") }, "");
            var stdout = await p.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(40));
            var stderr = await p.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
            try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); } catch { try { p.Kill(true); } catch { } }

            var raw = stdout + (stderr.Length > 0 ? "\n" + stderr : "");
            var errors = new List<string>();
            bool ok = p.HasExited && p.ExitCode == 0;
            try
            {
                var node = JsonNode.Parse(stdout);
                if (node is JsonObject o)
                {
                    ok = J.B(o["ok"]) ?? false;
                    if (o["errors"] is JsonArray arr)
                    {
                        foreach (var e in arr)
                        {
                            if (e is JsonObject eo)
                            {
                                var path = J.S(eo["path"]);
                                var msg = J.S(eo["message"]) ?? L.T("common.error");
                                errors.Add(string.IsNullOrEmpty(path) ? msg : $"{path}: {msg}");
                            }
                        }
                    }
                }
            }
            catch
            {
                if (!ok)
                {
                    var first = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
                    errors.Add(first ?? L.T("cli.checkFail"));
                }
            }
            return (ok, errors.ToArray(), raw);
        }
        catch (Exception ex)
        {
            return (false, new[] { L.T("cli.checkErr", ex.Message) }, "");
        }
    }
}
