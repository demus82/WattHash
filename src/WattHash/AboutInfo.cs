using System.Reflection;

namespace WattHash;

/// <summary>What the About tab shows (spec §7.9).</summary>
internal static class AboutInfo
{
    public const string RepoUrl = "https://github.com/demus82/WattHash";
    public const string IssuesUrl = RepoUrl + "/issues";

    /// <summary>This build's version line.</summary>
    public static string CurrentVersionText =>
        VersionText(typeof(AboutInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, Environment.Version);

    /// <summary>"Version 0.1.0 (b2a4546) · .NET 10.0.12": the commit id and the runtime make a bug report exact.</summary>
    public static string VersionText(string? informationalVersion, Version runtime)
    {
        var dotnet = $".NET {runtime.ToString(3)}";
        if (string.IsNullOrWhiteSpace(informationalVersion)) return $"Version unknown · {dotnet}";

        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        var number = plus < 0 ? informationalVersion : informationalVersion[..plus];
        var commit = plus < 0 ? "" : informationalVersion[(plus + 1)..];
        if (commit.Length > 7) commit = commit[..7];
        return commit.Length > 0 ? $"Version {number} ({commit}) · {dotnet}" : $"Version {number} · {dotnet}";
    }

    /// <summary>GitHub's mark (the Octicons "mark-github" shape), 64 × 64 px, for the link to the repository.</summary>
    public static Image GitHubMark()
    {
        using var stream = typeof(AboutInfo).Assembly.GetManifestResourceStream("WattHash.github-mark.png")
            ?? throw new InvalidOperationException("The GitHub mark is missing from the build.");
        using var image = Image.FromStream(stream);
        return new Bitmap(image);   // a copy, so the stream can close
    }
}
