using System.Reflection;
using RfiInspector.Logging;

namespace RfiInspector.Updates;

/// <summary>
/// Reads the embedded assembly version used for update comparison and UI display.
/// </summary>
public static class AppVersion
{
    /// <summary>
    /// Display string (e.g. "0.7.0") from assembly informational / assembly version.
    /// </summary>
    public static string Display
    {
        get
        {
            var informational = Assembly
                .GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;

            if (!string.IsNullOrWhiteSpace(informational))
            {
                return ReleaseVersion.NormalizeDisplay(informational);
            }

            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null
                ? "0.0.0"
                : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    /// <summary>
    /// Parsed <see cref="Version"/> for comparisons.
    /// </summary>
    public static Version Current
    {
        get
        {
            if (ReleaseVersion.TryParse(Display, out var parsed))
            {
                return parsed;
            }

            return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
        }
    }

    /// <inheritdoc cref="ReleaseVersion.TryParse"/>
    public static bool TryParse(string? text, out Version version) =>
        ReleaseVersion.TryParse(text, out version);
}
