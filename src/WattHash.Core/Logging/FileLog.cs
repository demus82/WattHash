using System.Globalization;

namespace WattHash.Core.Logging;

/// <summary>Plain daily text log: logs/watthash-yyyy-MM-dd.log (local date).</summary>
public sealed class FileLog : ILog
{
    private const string Prefix = "watthash-";
    private readonly string _logsDir;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    public FileLog(string logsDir, TimeProvider time)
    {
        _logsDir = logsDir;
        _time = time;
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message} — {ex.GetType().Name}: {ex.Message}");

    public void PruneOlderThan(TimeSpan age)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var cutoff = today.AddDays(-(int)Math.Ceiling(age.TotalDays));
        foreach (var file in Directory.EnumerateFiles(_logsDir, Prefix + "*.log"))
        {
            var datePart = Path.GetFileNameWithoutExtension(file)[Prefix.Length..];
            if (DateOnly.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date < cutoff)
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void Write(string level, string message)
    {
        var now = _time.GetLocalNow();
        var line = $"{now:HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
        var file = Path.Combine(_logsDir, $"{Prefix}{now:yyyy-MM-dd}.log");
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_logsDir);
                File.AppendAllText(file, line);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
