namespace RfiInspector.Logging;

/// <summary>
/// Parses app / git-tag version strings for update comparison.
/// </summary>
public static class ReleaseVersion
{
    /// <summary>
    /// Parses "0.7.0", "v0.7.0", or InformationalVersion values with +metadata / -prerelease.
    /// </summary>
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = StripMetadata(text.Trim());
        if (cleaned.Length > 0 && (cleaned[0] == 'v' || cleaned[0] == 'V'))
        {
            cleaned = cleaned[1..];
        }

        return Version.TryParse(cleaned, out version!);
    }

    /// <summary>
    /// Normalizes a version or tag to a display string without a leading v (e.g. "0.7.0").
    /// </summary>
    public static string NormalizeDisplay(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "0.0.0";
        }

        if (TryParse(text, out var version))
        {
            return $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
        }

        return StripMetadata(text.Trim()).TrimStart('v', 'V');
    }

    public static string StripMetadata(string value)
    {
        int plus = value.IndexOf('+');
        if (plus >= 0)
        {
            value = value[..plus];
        }

        int dash = value.IndexOf('-');
        if (dash >= 0)
        {
            value = value[..dash];
        }

        return value;
    }
}
