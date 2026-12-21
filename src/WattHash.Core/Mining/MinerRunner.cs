using System.ComponentModel;
using System.Runtime.InteropServices;
using WattHash.Core.Logging;
using static WattHash.Core.Mining.Win32;

namespace WattHash.Core.Mining;

/// <summary>
/// Runs the miner in its own console, inside a job object that tracks every process it starts.
/// The job has no kill-on-close limit, so a WattHash crash never kills the miner. Exit is reported
/// through the job's completion port (no polling).
/// </summary>
public sealed class MinerRunner : IMinerRunner
{
    private readonly TimeProvider _time;
    private readonly ILog _log;
    private readonly Lock _lock = new();
    private Launch? _current;

    public MinerRunner(TimeProvider time, ILog log)
    {
        _time = time;
        _log = log;
    }

    public event Action<MinerExit>? Exited;

    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return _current is { Closed: false } launch && ActiveProcesses(launch) > 0;
        }
    }

    public int? RootProcessId
    {
        get
        {
            lock (_lock)
                return _current is { Closed: false } launch ? launch.Pid : null;
        }
    }

    public bool IsOwnProcess(int processId)
    {
        lock (_lock)
        {
            if (_current is not { Closed: false } launch) return false;
            var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
            if (process == 0) return false;
            try
            {
                return IsProcessInJob(process, launch.Job, out var inJob) && inJob;
            }
            finally
            {
                CloseHandle(process);
            }
        }
    }

    public unsafe void Start(MinerLaunchSpec spec)
    {
        if (!File.Exists(spec.ExePath))
            throw new MinerStartException($"Miner program not found: {spec.ExePath}");

        lock (_lock)
        {
            if (_current is { Closed: false } running && ActiveProcesses(running) > 0)
                throw new MinerStartException("A miner is already running.");

            var startup = new STARTUPINFOW
            {
                cb = (uint)sizeof(STARTUPINFOW),
                dwFlags = STARTF_USESHOWWINDOW,
                wShowWindow = spec.WindowMode switch
                {
                    MinerWindowMode.Minimized => SW_SHOWMINNOACTIVE,
                    MinerWindowMode.Hidden => SW_HIDE,
                    _ => SW_SHOWNORMAL,
                },
            };
            var commandLine = $"\"{spec.ExePath}\" {spec.Flags}".TrimEnd() + "\0";
            var buffer = commandLine.ToCharArray();
            PROCESS_INFORMATION pi;
            bool created;
            int createError;

            lock (ConsoleCtrl.Gate)
            {
                // The child inherits "ignore Ctrl+C" from us; make sure it starts able to receive Ctrl+C.
                SetConsoleCtrlHandler(0, false);
                fixed (char* cmd = buffer)
                {
                    created = CreateProcess(spec.ExePath, cmd, 0, 0, false,
                        CREATE_NEW_CONSOLE | CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT, 0,
                        spec.WorkingDirectory, ref startup, out pi);
                }
                createError = Marshal.GetLastPInvokeError();
            }

            if (!created)
                throw new MinerStartException($"Could not start {Path.GetFileName(spec.ExePath)}: {new Win32Exception(createError).Message}");

            nint job = 0, port = 0;
            try
            {
                job = CreateJobObject(0, null);
                if (job == 0) throw Failure("CreateJobObject");
                port = CreateIoCompletionPort(-1, 0, 0, 1);
                if (port == 0) throw Failure("CreateIoCompletionPort");

                var association = new JOBOBJECT_ASSOCIATE_COMPLETION_PORT { CompletionKey = job, CompletionPort = port };
                if (!SetInformationJobObject(job, JobObjectAssociateCompletionPortInformation, &association, (uint)sizeof(JOBOBJECT_ASSOCIATE_COMPLETION_PORT)))
                    throw Failure("SetInformationJobObject");
                if (!AssignProcessToJobObject(job, pi.hProcess))
                    throw Failure("AssignProcessToJobObject");
                if (ResumeThread(pi.hThread) == uint.MaxValue)
                    throw Failure("ResumeThread");
            }
            catch (MinerStartException)
            {
                TerminateProcess(pi.hProcess, 1);
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                if (job != 0) CloseHandle(job);
                if (port != 0) CloseHandle(port);
                throw;
            }

            CloseHandle(pi.hThread);
            var launch = new Launch(job, port, pi.hProcess, (int)pi.dwProcessId);
            _current = launch;
            new Thread(() => Watch(launch)) { IsBackground = true, Name = "WattHash miner watch" }.Start();
            _log.Info($"Miner started: pid {launch.Pid}, {Path.GetFileName(spec.ExePath)}");
        }
    }

    public async Task<StopOutcome> StopAsync(TimeSpan cleanTimeout, CancellationToken ct = default)
    {
        Launch? launch;
        lock (_lock)
        {
            launch = _current;
            if (launch is null || launch.Closed) return StopOutcome.NotRunning;
            launch.StopRequested = true;
        }

        var sent = await Task.Run(() => SendCtrlCToJob(launch), ct).ConfigureAwait(false);
        if (sent)
        {
            try
            {
                await launch.Exit.Task.WaitAsync(cleanTimeout, _time, ct).ConfigureAwait(false);
                _log.Info("Miner stopped cleanly");
                return StopOutcome.Clean;
            }
            catch (TimeoutException)
            {
                _log.Warn($"Miner did not exit within {cleanTimeout.TotalSeconds:0} s of Ctrl+C; terminating it");
            }
        }
        else if (launch.Exit.Task.IsCompleted)
        {
            return StopOutcome.Clean; // it exited on its own just before the stop
        }
        else
        {
            _log.Warn("Could not send Ctrl+C to the miner; terminating it");
        }

        lock (_lock)
        {
            if (!launch.Closed) TerminateJobObject(launch.Job, 1);
        }
        try
        {
            await launch.Exit.Task.WaitAsync(TimeSpan.FromSeconds(10), _time, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _log.Error("Miner job still reported live processes 10 s after termination");
        }
        return StopOutcome.Forced;
    }

    private bool SendCtrlCToJob(Launch launch)
    {
        // Root first; if it has already exited, any live process works: they all share its console.
        foreach (var pid in ProcessIds(launch).OrderBy(p => p == launch.Pid ? 0 : 1))
        {
            if (ConsoleCtrl.SendCtrlC(pid)) return true;
        }
        return false;
    }

    private void Watch(Launch launch)
    {
        while (true)
        {
            if (!GetQueuedCompletionStatus(launch.Port, out var message, out _, out _, INFINITE))
            {
                _log.Error($"Miner watch stopped: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
                return;
            }
            if (message == JOB_OBJECT_MSG_ACTIVE_PROCESS_ZERO) break;
        }

        int? exitCode;
        lock (_lock)
        {
            exitCode = GetExitCodeProcess(launch.Process, out var code) && code != STILL_ACTIVE ? unchecked((int)code) : null;
            launch.Closed = true;
            CloseHandle(launch.Process);
            CloseHandle(launch.Job);
            CloseHandle(launch.Port);
        }

        var exit = new MinerExit(exitCode, launch.StopRequested, _time.GetUtcNow());
        _log.Info($"Miner exited: code {exitCode?.ToString() ?? "unknown"}, stop requested {exit.StopRequested}");
        try
        {
            Exited?.Invoke(exit);
        }
        catch (Exception ex)
        {
            _log.Error("Miner exit handler failed", ex);
        }
        launch.Exit.TrySetResult(exit);
    }

    private static unsafe uint ActiveProcesses(Launch launch)
    {
        JOBOBJECT_BASIC_ACCOUNTING_INFORMATION info;
        return QueryInformationJobObject(launch.Job, JobObjectBasicAccountingInformation, &info, (uint)sizeof(JOBOBJECT_BASIC_ACCOUNTING_INFORMATION), out _)
            ? info.ActiveProcesses
            : 0;
    }

    private unsafe List<int> ProcessIds(Launch launch)
    {
        const int capacity = 64;
        var result = new List<int>();
        // JOBOBJECT_BASIC_PROCESS_ID_LIST: two DWORD counts, then ULONG_PTR ids.
        var size = 2 * sizeof(uint) + capacity * sizeof(nuint);
        var buffer = stackalloc byte[size];
        lock (_lock)
        {
            if (launch.Closed) return result;
            if (!QueryInformationJobObject(launch.Job, JobObjectBasicProcessIdList, buffer, (uint)size, out _))
                return result;
        }
        var count = Math.Min(((uint*)buffer)[1], capacity);
        var ids = (nuint*)(buffer + 2 * sizeof(uint));
        for (var i = 0; i < count; i++) result.Add((int)ids[i]);
        return result;
    }

    private static MinerStartException Failure(string call) =>
        new($"Could not start the miner ({call}): {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");

    private sealed class Launch(nint job, nint port, nint process, int pid)
    {
        public nint Job { get; } = job;
        public nint Port { get; } = port;
        public nint Process { get; } = process;
        public int Pid { get; } = pid;
        public TaskCompletionSource<MinerExit> Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool StopRequested;
        public bool Closed;
    }
}
