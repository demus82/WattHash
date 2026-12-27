using System.Reflection;

namespace WattHash;

/// <summary>What the About tab shows (spec §7.9).</summary>
internal static class AboutInfo
{
    public const string RepoUrl = "https://github.com/demus82/WattHash";
    public const string IssuesUrl = RepoUrl + "/issues";
    public const string ContactEmail = "watthash.salute816@passinbox.com";

    /// <summary>This build's version line.</summary>
    public static string CurrentVersionText => VersionText(InformationalVersion, Environment.Version);

    /// <summary>A new e-mail to the author, with this build's name and version as its subject.</summary>
    public static string CurrentContactUrl => ContactUrl(InformationalVersion);

    private static string? InformationalVersion =>
        typeof(AboutInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    /// <summary>"Version 0.1.0 (b2a4546) · .NET 10.0.12": the commit id and the runtime make a bug report exact.</summary>
    public static string VersionText(string? informationalVersion, Version runtime) =>
        $"Version {ShortVersion(informationalVersion) ?? "unknown"} · .NET {runtime.ToString(3)}";

    /// <summary>"mailto:…?subject=WattHash 0.1.0 (b2a4546)", percent-encoded.</summary>
    public static string ContactUrl(string? informationalVersion) =>
        $"mailto:{ContactEmail}?subject={Uri.EscapeDataString($"WattHash {ShortVersion(informationalVersion)}".TrimEnd())}";

    /// <summary>"0.1.0 (b2a4546)", without the commit id when the build has none; null when the version is unknown.</summary>
    private static string? ShortVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return null;

        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        var number = plus < 0 ? informationalVersion : informationalVersion[..plus];
        var commit = plus < 0 ? "" : informationalVersion[(plus + 1)..];
        if (commit.Length > 7) commit = commit[..7];
        return commit.Length > 0 ? $"{number} ({commit})" : number;
    }

    /// <summary>GitHub's mark (the Octicons "mark-github" shape), 64 × 64 px, for the link to the repository.</summary>
    public static Image GitHubMark() => Branding.LoadImage("github-mark.png");

    /// <summary>An envelope in the same style and size (the Octicons "mail" shape), for the contact address.</summary>
    public static Image MailIcon() => Branding.LoadImage("mail.png");
}
