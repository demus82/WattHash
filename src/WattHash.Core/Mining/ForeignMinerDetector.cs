using System.Diagnostics;
using WattHash.Core.Logging;
using static WattHash.Core.Mining.Win32;

namespace WattHash.Core.Mining;

/// <summary>A miner process WattHash did not start: same exe file name as a profile, any folder.</summary>
public sealed record ForeignMiner(int ProcessId, string ExePath);

public interface IForeignMinerDetector
{
    IReadOnlyList<ForeignMiner> Find(IEnumerable<string> profileExePaths);
    Task<StopOutcome> StopAsync(ForeignMiner miner, TimeSpan cleanTimeout, CancellationToken ct = default);
}

public sealed class ForeignMinerDetector(IMinerRunner runner, TimeProvider time, ILog log) : IForeignMinerDetector
{
    public IReadOnlyList<ForeignMiner> Find(IEnumerable<string> profileExePaths)
    {
        var fileNames = profileExePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var found = new List<ForeignMiner>();
        foreach (var fileName in fileNames)
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(fileName)))
            {
                using (process)
                {
                    var path = ImagePath(process.Id);
                    if (path is null || !string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (runner.IsOwnProcess(process.Id)) continue;
                    found.Add(new ForeignMiner(process.Id, path));
                }
            }
        }
        return found;
    }

    public async Task<StopOutcome> StopAsync(ForeignMiner miner, TimeSpan cleanTimeout, CancellationToken ct = default)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(miner.ProcessId);
        }
        catch (ArgumentException)
        {
            return StopOutcome.NotRunning;
        }

        using (process)
        {
            // The pid may have been reused since Find: only stop the same program.
            if (process.HasExited || !string.Equals(ImagePath(miner.ProcessId), miner.ExePath, StringComparison.OrdinalIgnoreCase))
                return StopOutcome.NotRunning;

            var sent = await Task.Run(() => ConsoleCtrl.SendCtrlC(miner.ProcessId), ct).ConfigureAwait(false);
            if (sent)
            {
                try
                {
                    await process.WaitForExitAsync(ct).WaitAsync(cleanTimeout, time, ct).ConfigureAwait(false);
                    log.Info($"Foreign miner {miner.ProcessId} stopped cleanly");
                    return StopOutcome.Clean;
                }
                catch (TimeoutException)
                {
                }
            }

            log.Warn($"Foreign miner {miner.ProcessId} did not stop on Ctrl+C; terminating it");
            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), time, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // exited on its own meanwhile
            }
            catch (TimeoutException)
            {
                log.Error($"Foreign miner {miner.ProcessId} still running 10 s after termination");
            }
            return StopOutcome.Forced;
        }
    }

    private static unsafe string? ImagePath(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (handle == 0) return null;
        try
        {
            var buffer = stackalloc char[1024];
            uint size = 1024;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
