using System.IO;

namespace Quickey.App.Services;

/// <summary>
/// MorfPop's own files (settings, license, usage, log) live in %AppData%\MorfPop, outside the
/// install folder. The installer replaces the install folder wholesale, so data kept there was
/// lost on reinstall, and an Explorer window open on it (e.g. "Open log folder") made Setup fail
/// with "Failed to remove existing application directory".
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MorfPop");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Usage => Path.Combine(Root, "usage.json");
    public static string License => Path.Combine(Root, "license.bin");

    /// <summary>Where versions up to 0.1.9 kept their data, inside the install folder.</summary>
    private static string LegacyRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quickey", "Data");

    /// <summary>
    /// Copies data from the old location the first time a newer version runs. The old folder is
    /// left for the installer to remove; nothing here may stop MorfPop from starting.
    /// </summary>
    public static void MigrateFromLegacyLocation()
    {
        try
        {
            if (!Directory.Exists(LegacyRoot))
                return;
            Directory.CreateDirectory(Root);
            foreach (var file in Directory.GetFiles(LegacyRoot))
            {
                var destination = Path.Combine(Root, Path.GetFileName(file));
                if (!File.Exists(destination))
                    File.Copy(file, destination);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Where the app kept its data while it was called Quickey (0.1.10 to 0.2.x).</summary>
    private static string QuickeyRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Quickey");

    /// <summary>True when this start copied settings over from Quickey, so they still need applying to the registry.</summary>
    public static bool MigratedFromQuickey { get; private set; }

    /// <summary>
    /// Carries a Quickey user's settings, usage and Pro license over to MorfPop the first time it runs,
    /// and retires Quickey's menu item, startup entry and running process so the two don't both
    /// answer a drag. The Quickey folder is left in place; nothing here may stop MorfPop from starting.
    /// </summary>
    public static void MigrateFromQuickey()
    {
        try
        {
            if (!Directory.Exists(QuickeyRoot))
                return;
            if (!File.Exists(Settings))
            {
                Directory.CreateDirectory(Root);
                foreach (var name in new[] { "settings.json", "usage.json", "license.bin" })
                {
                    var source = Path.Combine(QuickeyRoot, name);
                    var destination = Path.Combine(Root, name);
                    if (File.Exists(source) && !File.Exists(destination))
                        File.Copy(source, destination);
                }
                MigratedFromQuickey = File.Exists(Settings);
            }
            Shell.ShellIntegration.RemoveLegacyQuickeyEntries();
            StopQuickey();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void StopQuickey()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var other in System.Diagnostics.Process.GetProcessesByName("Quickey"))
        {
            using (other)
            {
                if (other.SessionId != self.SessionId)
                    continue;
                try
                {
                    other.Kill();
                    other.WaitForExit(3000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }
        }
    }
}
