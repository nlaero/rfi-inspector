using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using RfiInspector.Logging;
using Velopack;
using Velopack.Sources;

namespace RfiInspector.Updates;

public enum UpdateAvailability
{
    /// <summary>Running from a Velopack install and no newer release exists.</summary>
    UpToDate,

    /// <summary>A newer GitHub Release is available (download/apply when installed).</summary>
    UpdateAvailable,

    /// <summary>Not a Velopack install — version was checked via the GitHub API only.</summary>
    UpdateAvailableNotInstalled,

    /// <summary>Dev / unpackaged run and already at or beyond the latest release tag.</summary>
    UpToDateNotInstalled,

    /// <summary>Network or API failure.</summary>
    CheckFailed,
}

public sealed record UpdateCheckResult(
    UpdateAvailability Availability,
    string CurrentVersion,
    string? LatestVersion,
    string? Message,
    UpdateInfo? VelopackUpdate);

/// <summary>
/// Checks GitHub Releases for a newer RFI Inspector build and applies Velopack updates when installed.
/// </summary>
public sealed class UpdateService
{
    public const string GitHubRepoUrl = "https://github.com/nlaero/rfi-inspector";
    public const string ReleasesPageUrl = "https://github.com/nlaero/rfi-inspector/releases/latest";
    private const string GitHubLatestApi = "https://api.github.com/repos/nlaero/rfi-inspector/releases/latest";

    private readonly UpdateManager? _manager;
    private readonly Func<CancellationToken, Task<(bool Ok, string? Tag, string? Error)>> _fetchLatestTag;

    public UpdateService()
        : this(CreateDefaultManager(), FetchLatestTagAsync)
    {
    }

    internal UpdateService(
        UpdateManager? manager,
        Func<CancellationToken, Task<(bool Ok, string? Tag, string? Error)>> fetchLatestTag)
    {
        _manager = manager;
        _fetchLatestTag = fetchLatestTag ?? throw new ArgumentNullException(nameof(fetchLatestTag));
    }

    public bool IsInstalled => _manager?.IsInstalled == true;

    public string CurrentVersionDisplay => AppVersion.Display;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        string current = AppVersion.Display;

        if (_manager is { IsInstalled: true })
        {
            try
            {
                UpdateInfo? info = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
                if (info is null)
                {
                    return new UpdateCheckResult(
                        UpdateAvailability.UpToDate,
                        current,
                        current,
                        $"RFI Inspector {current} is up to date.",
                        null);
                }

                string latest = info.TargetFullRelease.Version.ToString() ?? current;
                return new UpdateCheckResult(
                    UpdateAvailability.UpdateAvailable,
                    current,
                    latest,
                    $"Version {latest} is available (you have {current}).",
                    info);
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult(
                    UpdateAvailability.CheckFailed,
                    current,
                    null,
                    $"Update check failed: {ex.Message}",
                    null);
            }
        }

        var (ok, tag, error) = await _fetchLatestTag(cancellationToken).ConfigureAwait(false);
        if (!ok)
        {
            return new UpdateCheckResult(
                UpdateAvailability.CheckFailed,
                current,
                null,
                error ?? "Update check failed.",
                null);
        }

        if (!ReleaseVersion.TryParse(tag, out var latestVersion))
        {
            return new UpdateCheckResult(
                UpdateAvailability.CheckFailed,
                current,
                tag,
                $"Could not parse latest release tag '{tag}'.",
                null);
        }

        var currentVersion = AppVersion.Current;
        string latestDisplay = ReleaseVersion.NormalizeDisplay(tag);
        if (latestVersion > currentVersion)
        {
            return new UpdateCheckResult(
                UpdateAvailability.UpdateAvailableNotInstalled,
                current,
                latestDisplay,
                $"Version {latestDisplay} is available (you have {current}). Install from GitHub Releases to update.",
                null);
        }

        return new UpdateCheckResult(
            UpdateAvailability.UpToDateNotInstalled,
            current,
            latestDisplay,
            $"RFI Inspector {current} is up to date (not running from the installer).",
            null);
    }

    public async Task DownloadAndApplyAsync(UpdateInfo update, CancellationToken cancellationToken = default)
    {
        if (_manager is not { IsInstalled: true })
        {
            throw new InvalidOperationException("Self-update requires a Velopack-installed build.");
        }

        await _manager.DownloadUpdatesAsync(update, progress: null, cancelToken: cancellationToken)
            .ConfigureAwait(false);
        _manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
    }

    private static UpdateManager? CreateDefaultManager()
    {
        try
        {
            var source = new GithubSource(GitHubRepoUrl, accessToken: null, prerelease: false);
            return new UpdateManager(source);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(bool Ok, string? Tag, string? Error)> FetchLatestTagAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RfiInspector", AppVersion.Display));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await http.GetAsync(GitHubLatestApi, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return (true, AppVersion.Display, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                return (false, null, $"GitHub Releases API returned {(int)response.StatusCode}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("tag_name", out var tagEl))
            {
                return (false, null, "GitHub release JSON missing tag_name.");
            }

            string? tag = tagEl.GetString();
            if (string.IsNullOrWhiteSpace(tag))
            {
                return (false, null, "GitHub release tag_name was empty.");
            }

            return (true, tag, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, null, $"Update check failed: {ex.Message}");
        }
    }
}
