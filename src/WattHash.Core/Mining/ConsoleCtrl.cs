using static WattHash.Core.Mining.Win32;

namespace WattHash.Core.Mining;

/// <summary>
/// Sends Ctrl+C to a console process the way a user pressing Ctrl+C in its window would.
/// Pitfall: a process created while we ignore Ctrl+C inherits "ignore Ctrl+C", so
/// <see cref="MinerRunner.Start"/> takes <see cref="Gate"/> too and never launches in that window.
/// </summary>
public static class ConsoleCtrl
{
    public static readonly object Gate = new();

    public static bool SendCtrlC(int processId)
    {
        lock (Gate)
        {
            FreeConsole();
            if (!AttachConsole((uint)processId))
                return false;

            SetConsoleCtrlHandler(0, true);          // we share the console now: ignore our own Ctrl+C
            var sent = GenerateConsoleCtrlEvent(CTRL_C_EVENT, 0);
            FreeConsole();
            Thread.Sleep(500);                       // the event is delivered asynchronously; stay ignoring until it has passed
            SetConsoleCtrlHandler(0, false);
            return sent;
        }
    }
}
