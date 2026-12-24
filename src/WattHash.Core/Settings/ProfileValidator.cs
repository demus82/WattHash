namespace WattHash.Core.Settings;

public enum ProfileIssue { None, ExeMissing, FlagsStartWithProgram, FlagsSpanLines }

public static class ProfileValidator
{
    /// <summary>Empty when the profile is ready to run.</summary>
    public static IReadOnlyList<ProfileIssue> Check(MinerProfile p, Func<string, bool> fileExists)
    {
        var issues = new List<ProfileIssue>();
        if (string.IsNullOrWhiteSpace(p.ExePath) || !fileExists(p.ExePath))
            issues.Add(ProfileIssue.ExeMissing);
        if (LeadingProgramLength(p.Flags) > 0)
            issues.Add(ProfileIssue.FlagsStartWithProgram);
        // The miner gets one command line: a line break would end up inside an argument. A trailing one is trimmed at launch.
        if (p.Flags.TrimEnd().AsSpan().IndexOfAny('\r', '\n') >= 0)
            issues.Add(ProfileIssue.FlagsSpanLines);
        return issues;
    }

    /// <summary>One line: each line is trimmed, empty lines are dropped, and the rest are joined with one space. Nothing else changes.</summary>
    public static string JoinLines(string flags) =>
        string.Join(' ', flags.Split(['\r', '\n']).Select(line => line.Trim()).Where(line => line.Length > 0));

    /// <summary>Drops the leading program token (as pasted from a .bat line) and the whitespace after it. Nothing else changes.</summary>
    public static string RemoveLeadingProgram(string flags)
    {
        var length = LeadingProgramLength(flags);
        return length == 0 ? flags : flags[length..].TrimStart();
    }

    /// <summary>Length of the leading whitespace plus first token when that token is a program; otherwise 0.</summary>
    private static int LeadingProgramLength(string flags)
    {
        var start = 0;
        while (start < flags.Length && char.IsWhiteSpace(flags[start])) start++;
        if (start == flags.Length) return 0;

        int end;
        string token;
        if (flags[start] == '"')
        {
            var close = flags.IndexOf('"', start + 1);
            end = close < 0 ? flags.Length : close + 1;
            token = flags[(start + 1)..(close < 0 ? flags.Length : close)];
        }
        else
        {
            end = start;
            while (end < flags.Length && !char.IsWhiteSpace(flags[end])) end++;
            token = flags[start..end];
        }

        var isProgram = token.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || token.StartsWith("%~dp0", StringComparison.OrdinalIgnoreCase);
        return isProgram ? end : 0;
    }
}
