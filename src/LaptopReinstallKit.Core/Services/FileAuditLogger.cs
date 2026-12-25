using System.Text;

namespace LaptopReinstallKit.Core.Services;

public sealed class FileAuditLogger : IDisposable
{
    private readonly object _sync = new();
    private readonly StreamWriter _writer;
    private readonly Action<string>? _downstream;

    public FileAuditLogger(string logsRoot, string runId, Action<string>? downstream = null)
    {
        Directory.CreateDirectory(logsRoot);
        LogFilePath = Path.Combine(logsRoot, $"{DateTime.Now:yyyyMMdd-HHmmss}_{SanitizeFileName(runId)}.log");
        _writer = new StreamWriter(LogFilePath, append: true, Encoding.UTF8) { AutoFlush = true };
        _downstream = downstream;
    }

    public string LogFilePath { get; }

    public void Write(string message)
    {
        var stamped = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
        lock (_sync)
        {
            _writer.WriteLine(stamped);
        }

        _downstream?.Invoke(message);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _writer.Dispose();
        }
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
