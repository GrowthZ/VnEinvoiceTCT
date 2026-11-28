using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace VnEinvoice.Desktop;

/// <summary>
/// Checks the release feed once per start, downloads a newer version in the background and applies it
/// either on "Khởi động lại để cập nhật" or silently after the app exits. Does nothing when the app
/// was not installed by Setup.exe (zip copy, dev build).
/// </summary>
public sealed class AppUpdater
{
    public const string ReleaseRepo = "https://github.com/GrowthZ/VnEinvoiceTCT";
    // Points the feed at a folder or URL instead of GitHub Releases (testing, LAN mirror).
    public const string SourceOverrideVariable = "VNEINVOICE_UPDATE_SOURCE";

    private readonly UpdateManager? manager;
    private VelopackAsset? pending;
    private bool restarting;

    public AppUpdater()
    {
        try
        {
            var overrideSource = Environment.GetEnvironmentVariable(SourceOverrideVariable);
            IUpdateSource source = string.IsNullOrWhiteSpace(overrideSource) ? new GithubSource(ReleaseRepo, null, false)
                : overrideSource.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? new SimpleWebSource(overrideSource)
                : new SimpleFileSource(new DirectoryInfo(overrideSource));
            manager = new UpdateManager(source);
        }
        catch (Exception ex) { ErrorLog.Write(ex); }
    }

    public static string CurrentVersionText
    {
        get
        {
            var version = typeof(AppUpdater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            var plus = version.IndexOf('+');
            return plus > 0 ? version[..plus] : version;
        }
    }

    public bool IsInstalled => manager?.IsInstalled == true;

    /// <summary>Returns the version that is downloaded and ready to apply, or null.</summary>
    public async Task<string?> PrepareAsync()
    {
        if (manager is null || !manager.IsInstalled) return null;
        try
        {
            if (manager.UpdatePendingRestart is { } staged) { pending = staged; return staged.Version.ToString(); }
            var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info is null) return null;
            await manager.DownloadUpdatesAsync(info).ConfigureAwait(false);
            pending = info.TargetFullRelease;
            return pending.Version.ToString();
        }
        catch (Exception ex)
        {
            // Offline, GitHub rate limit, proxy: try again next start; the app keeps working.
            ErrorLog.Write(ex);
            return null;
        }
    }

    public void RestartNow()
    {
        if (manager is null || pending is null) return;
        restarting = true;
        manager.ApplyUpdatesAndRestart(pending);
    }

    /// <summary>Called from App.OnExit: installs the downloaded version after this process ends.</summary>
    public void ApplyOnExit()
    {
        if (manager is null || pending is null || restarting) return;
        try { manager.WaitExitThenApplyUpdates(pending, silent: true, restart: false); }
        catch (Exception ex) { ErrorLog.Write(ex); }
    }
}
