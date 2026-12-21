using System.Diagnostics;
using CopyApp.Core.Services;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace CopyApp.Platform;

public sealed record DiscoveredApp(string ProcessName, string DisplayName, string? ExecutablePath);

/// <summary>
/// Discovers installed desktop and MSIX/Store applications on Windows so they can be seeded into the Whitelist.
/// </summary>
public sealed class InstalledAppsDiscoveryService
{
    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "copyapp", "svchost", "csrss", "smss", "wininit", "winlogon", "services", "lsass",
        "dwm", "sihost", "ctfmon", "fontdrvhost", "runtimebroker", "dllhost", "taskhostw",
        "searchindexer", "unins000", "uninstall", "setup", "msiexec", "updater", "crashpad_handler"
    };

    public Task<IReadOnlyList<DiscoveredApp>> DiscoverInstalledAppsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var discovered = new Dictionary<string, DiscoveredApp>(StringComparer.OrdinalIgnoreCase);

            AddWellKnownBuiltInApps(discovered);
            ScanUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, discovered);
            ScanUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, discovered);
            ScanUninstallRegistry(RegistryHive.CurrentUser, RegistryView.Default, discovered);
            ScanStartMenuShortcuts(discovered);
            ScanPackagedApps(discovered);
            ScanRunningGuiProcesses(discovered);

            return (IReadOnlyList<DiscoveredApp>)discovered.Values
                .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);
    }

    private static void AddWellKnownBuiltInApps(Dictionary<string, DiscoveredApp> discovered)
    {
        var defaults = new (string Proc, string Name)[]
        {
            ("notepad", "Notepad"),
            ("explorer", "File Explorer"),
            ("msedge", "Microsoft Edge"),
            ("chrome", "Google Chrome"),
            ("firefox", "Mozilla Firefox"),
            ("code", "Visual Studio Code"),
            ("winword", "Microsoft Word"),
            ("excel", "Microsoft Excel"),
            ("powerpnt", "Microsoft PowerPoint"),
            ("outlook", "Microsoft Outlook"),
            ("windowsterminal", "Windows Terminal")
        };

        foreach (var (proc, name) in defaults)
        {
            var exePath = FindInPathOrKnown(proc + ".exe");
            if (exePath is not null)
            {
                TryAdd(discovered, proc, name, exePath);
            }
        }
    }

    private static string? FindInPathOrKnown(string exeName)
    {
        var system32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exeName);
        if (File.Exists(system32))
        {
            return system32;
        }

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var inWin = Path.Combine(windowsDir, exeName);
        return File.Exists(inWin) ? inWin : null;
    }

    private static void ScanUninstallRegistry(
        RegistryHive hive,
        RegistryView view,
        Dictionary<string, DiscoveredApp> discovered)
    {
        const string uninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallKey = baseKey.OpenSubKey(uninstallSubKey);
            if (uninstallKey is null)
            {
                return;
            }

            foreach (var subKeyName in uninstallKey.GetSubKeyNames())
            {
                try
                {
                    using var appKey = uninstallKey.OpenSubKey(subKeyName);
                    if (appKey is null)
                    {
                        continue;
                    }

                    var displayName = appKey.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        continue;
                    }

                    var systemComponent = appKey.GetValue("SystemComponent");
                    if (systemComponent is int sc && sc == 1)
                    {
                        continue;
                    }

                    var exePath = ExtractExePath(appKey.GetValue("DisplayIcon") as string);
                    if (string.IsNullOrWhiteSpace(exePath))
                    {
                        var installLocation = appKey.GetValue("InstallLocation") as string;
                        exePath = FindMainExeInFolder(installLocation, displayName);
                    }

                    if (!string.IsNullOrWhiteSpace(exePath))
                    {
                        var procName = AppListEvaluator.NormalizeProcessName(exePath);
                        TryAdd(discovered, procName, displayName.Trim(), exePath);
                    }
                }
                catch
                {
                    // Skip unreadable registry entries.
                }
            }
        }
        catch
        {
            // Ignore registry access errors.
        }
    }

    private static void ScanStartMenuShortcuts(Dictionary<string, DiscoveredApp> discovered)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        Type? shellType = null;
        object? shellObj = null;
        try
        {
            shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is not null)
            {
                shellObj = Activator.CreateInstance(shellType);
            }
        }
        catch
        {
            return;
        }

        if (shellObj is null || shellType is null)
        {
            return;
        }

        try
        {
            foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r)))
            {
                IEnumerable<string> links;
                try
                {
                    links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
                }
                catch
                {
                    continue;
                }

                foreach (var lnkPath in links)
                {
                    try
                    {
                        dynamic shortcut = shellType.InvokeMember(
                            "CreateShortcut",
                            System.Reflection.BindingFlags.InvokeMethod,
                            null,
                            shellObj,
                            new object[] { lnkPath })!;

                        string? targetPath = shortcut.TargetPath as string;
                        if (string.IsNullOrWhiteSpace(targetPath) ||
                            !targetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                            !File.Exists(targetPath))
                        {
                            continue;
                        }

                        var linkName = Path.GetFileNameWithoutExtension(lnkPath);
                        if (linkName.Contains("uninstall", StringComparison.OrdinalIgnoreCase) ||
                            linkName.Contains("удалить", StringComparison.OrdinalIgnoreCase) ||
                            linkName.Contains("deinstall", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var procName = AppListEvaluator.NormalizeProcessName(targetPath);
                        TryAdd(discovered, procName, linkName, targetPath);
                    }
                    catch
                    {
                        // Ignore broken shortcut.
                    }
                }
            }
        }
        finally
        {
            if (System.Runtime.InteropServices.Marshal.IsComObject(shellObj))
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shellObj);
            }
        }
    }

    private static void ScanPackagedApps(Dictionary<string, DiscoveredApp> discovered)
    {
        try
        {
            var pm = new PackageManager();
            var packages = pm.FindPackagesForUser(string.Empty);
            foreach (var pkg in packages)
            {
                try
                {
                    if (pkg.IsFramework || pkg.IsResourcePackage || pkg.IsBundle)
                    {
                        continue;
                    }

                    var displayName = pkg.DisplayName;
                    var installPath = pkg.InstalledPath;
                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
                    {
                        continue;
                    }

                    var exePath = FindMainExeInFolder(installPath, displayName);
                    if (!string.IsNullOrWhiteSpace(exePath))
                    {
                        var procName = AppListEvaluator.NormalizeProcessName(exePath);
                        TryAdd(discovered, procName, displayName.Trim(), exePath);
                    }
                }
                catch
                {
                    // Skip inaccessible package.
                }
            }
        }
        catch
        {
            // PackageManager may not be available in all contexts.
        }
    }

    private static void ScanRunningGuiProcesses(Dictionary<string, DiscoveredApp> discovered)
    {
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.MainWindowHandle == IntPtr.Zero)
                {
                    continue;
                }

                var procName = AppListEvaluator.NormalizeProcessName(proc.ProcessName);
                string? exePath = null;
                string displayName = proc.ProcessName;
                try
                {
                    exePath = proc.MainModule?.FileName;
                    var fileDesc = proc.MainModule?.FileVersionInfo?.FileDescription;
                    if (!string.IsNullOrWhiteSpace(fileDesc))
                    {
                        displayName = fileDesc.Trim();
                    }
                }
                catch
                {
                    // Elevated processes deny MainModule access.
                }

                TryAdd(discovered, procName, displayName, exePath);
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static void TryAdd(
        Dictionary<string, DiscoveredApp> discovered,
        string procName,
        string displayName,
        string? exePath)
    {
        if (string.IsNullOrWhiteSpace(procName) || IgnoredProcesses.Contains(procName))
        {
            return;
        }

        if (procName.Contains("unins", StringComparison.OrdinalIgnoreCase) ||
            procName.Contains("setup", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!discovered.TryGetValue(procName, out var existing))
        {
            discovered[procName] = new DiscoveredApp(procName, displayName, exePath);
        }
        else if (existing.ExecutablePath is null && exePath is not null)
        {
            discovered[procName] = existing with { ExecutablePath = exePath };
        }
    }

    private static string? ExtractExePath(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var value = rawValue.Trim();
        var commaIndex = value.IndexOf(',');
        if (commaIndex > 0)
        {
            value = value[..commaIndex];
        }

        value = value.Trim().Trim('"');
        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(value))
        {
            return value;
        }

        return null;
    }

    private static string? FindMainExeInFolder(string? folder, string displayName)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        folder = folder.Trim().Trim('"');
        if (!Directory.Exists(folder))
        {
            return null;
        }

        try
        {
            var exes = Directory.GetFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f =>
                {
                    var n = Path.GetFileNameWithoutExtension(f);
                    return !n.Contains("unins", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("update", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("crash", StringComparison.OrdinalIgnoreCase);
                })
                .ToList();

            if (exes.Count == 0)
            {
                return null;
            }

            if (exes.Count == 1)
            {
                return exes[0];
            }

            var matching = exes.FirstOrDefault(f =>
                displayName.Contains(Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase));
            return matching ?? exes[0];
        }
        catch
        {
            return null;
        }
    }
}
