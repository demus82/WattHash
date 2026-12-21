using System.Reflection;

namespace WattHash.Core;

/// <summary>Identity of the app, used in the HTTP User-Agent and the UI.</summary>
public static class AppInfo
{
    public const string RepoUrl = "https://github.com/demus82/WattHash";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(AppInfo).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";

    public static string UserAgent => $"WattHash/{Version} (+{RepoUrl})";
}
