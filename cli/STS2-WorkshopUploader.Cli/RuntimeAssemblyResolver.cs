using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace STS2WorkshopUploader.Cli;

internal static partial class RuntimeAssemblyResolver
{
    private const string ModAssemblyName = "STS2-WorkshopUploader";
    private const string SteamworksAssemblyName = "Steamworks.NET";

    private static int _initialized;
    private static string? _resolvedSteamDataDir;
    private static int _steamResolverAttached;

    public static void Initialize()
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0)
            return;

        AssemblyLoadContext.Default.Resolving += ResolveManagedAssembly;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += ResolveUnmanagedDll;
    }

    private static Assembly? ResolveManagedAssembly(AssemblyLoadContext context, AssemblyName name)
    {
        if (string.Equals(name.Name, ModAssemblyName, StringComparison.OrdinalIgnoreCase))
        {
            var modPath = FindModAssemblyPath();
            return modPath != null ? context.LoadFromAssemblyPath(modPath) : null;
        }

        if (string.Equals(name.Name, SteamworksAssemblyName, StringComparison.OrdinalIgnoreCase))
        {
            var steamworksPath = FindSteamworksAssemblyPath();
            if (steamworksPath == null)
                return null;

            var asm = context.LoadFromAssemblyPath(steamworksPath);
            AttachSteamNativeResolver(asm);
            return asm;
        }

        return null;
    }

    private static nint ResolveUnmanagedDll(Assembly requestingAssembly, string libraryName)
    {
        if (!IsSteamApiName(libraryName))
            return nint.Zero;

        var nativePath = FindNativeSteamLibraryPath();
        return nativePath != null && NativeLibrary.TryLoad(nativePath, out var handle)
            ? handle
            : nint.Zero;
    }

    private static void AttachSteamNativeResolver(Assembly steamworksAssembly)
    {
        if (Interlocked.Exchange(ref _steamResolverAttached, 1) != 0)
            return;

        NativeLibrary.SetDllImportResolver(steamworksAssembly, static (libraryName, _, _) =>
        {
            if (!IsSteamApiName(libraryName))
                return nint.Zero;

            var nativePath = FindNativeSteamLibraryPath();
            return nativePath != null && NativeLibrary.TryLoad(nativePath, out var handle)
                ? handle
                : nint.Zero;
        });
    }

    private static bool IsSteamApiName(string libraryName)
    {
        return libraryName.Contains("steam_api", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindModAssemblyPath()
    {
        var envOverride = Environment.GetEnvironmentVariable("STS2_WORKSHOP_UPLOADER_DLL")?.Trim();
        if (!string.IsNullOrWhiteSpace(envOverride) && File.Exists(envOverride))
            return Path.GetFullPath(envOverride);

        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, $"{ModAssemblyName}.dll"),
            Path.GetFullPath(Path.Combine(baseDir, "..", $"{ModAssemblyName}.dll"))
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindSteamworksAssemblyPath()
    {
        var local = Path.Combine(AppContext.BaseDirectory, $"{SteamworksAssemblyName}.dll");
        if (File.Exists(local))
            return local;

        foreach (var dataDir in EnumerateCandidateSts2DataDirs())
        {
            var candidate = Path.Combine(dataDir, $"{SteamworksAssemblyName}.dll");
            if (!File.Exists(candidate))
                continue;

            _resolvedSteamDataDir = dataDir;
            return candidate;
        }

        return null;
    }

    private static string? FindNativeSteamLibraryPath()
    {
        var fileName = OperatingSystem.IsWindows()
            ? "steam_api64.dll"
            : OperatingSystem.IsMacOS()
                ? "libsteam_api.dylib"
                : "libsteam_api.so";

        var local = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(local))
            return local;

        if (!string.IsNullOrWhiteSpace(_resolvedSteamDataDir))
        {
            var resolved = FindNativeInOrNearDataDir(_resolvedSteamDataDir, fileName);
            if (resolved != null)
                return resolved;
        }

        foreach (var dataDir in EnumerateCandidateSts2DataDirs())
        {
            var candidate = FindNativeInOrNearDataDir(dataDir, fileName);
            if (candidate == null)
                continue;

            _resolvedSteamDataDir = dataDir;
            return candidate;
        }

        return null;
    }

    private static string? FindNativeInOrNearDataDir(string dataDir, string fileName)
    {
        var direct = Path.Combine(dataDir, fileName);
        if (File.Exists(direct))
            return direct;

        if (!OperatingSystem.IsMacOS())
            return null;

        // Inside SlayTheSpire2.app/Contents/Resources/data_sts2_macos_* -> check Contents/Frameworks and Contents/MacOS.
        var contentsDir = Directory.GetParent(dataDir)?.Parent?.FullName;
        if (string.IsNullOrWhiteSpace(contentsDir))
            return null;

        var macCandidates = new[]
        {
            Path.Combine(contentsDir, "Frameworks", fileName),
            Path.Combine(contentsDir, "MacOS", fileName),
            Path.Combine(contentsDir, "Resources", fileName)
        };

        return macCandidates.FirstOrDefault(File.Exists);
    }

    private static string[] GetPreferredDataDirNames()
    {
        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? ["data_sts2_macos_arm64", "data_sts2_macos_universal", "data_sts2_macos_x86_64"]
                : ["data_sts2_macos_x86_64", "data_sts2_macos_universal", "data_sts2_macos_arm64"];
        }

        if (OperatingSystem.IsLinux())
            return ["data_sts2_linuxbsd_x86_64", "data_sts2_windows_x86_64"];

        return ["data_sts2_windows_x86_64", "data_sts2_linuxbsd_x86_64"];
    }

    private static IEnumerable<string> EnumerateCandidateSts2DataDirs()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dataDirNames = GetPreferredDataDirNames();

        IEnumerable<string> ExpandGameRoot(string? root)
        {
            if (string.IsNullOrWhiteSpace(root))
                yield break;

            string full;
            try
            {
                full = Path.GetFullPath(root);
            }
            catch
            {
                yield break;
            }

            if (!Directory.Exists(full))
                yield break;

            yield return full;

            foreach (var name in dataDirNames)
            {
                var sub = Path.Combine(full, name);
                if (Directory.Exists(sub))
                    yield return sub;
            }

            // macOS app bundle layouts:
            //   <Sts2Dir>/SlayTheSpire2.app/Contents/Resources/data_sts2_macos_*
            //   <Sts2Dir>/SlayTheSpire2.app/Contents/MacOS/data_sts2_macos_*
            //   or root already pointing to SlayTheSpire2.app / Contents
            var macResourcesDirs = new[]
            {
                Path.Combine(full, "SlayTheSpire2.app", "Contents", "Resources"),
                Path.Combine(full, "SlayTheSpire2.app", "Contents", "MacOS"),
                Path.Combine(full, "Contents", "Resources"),
                Path.Combine(full, "Contents", "MacOS"),
                Path.Combine(full, "Resources")
            };

            foreach (var resDir in macResourcesDirs)
            {
                if (!Directory.Exists(resDir))
                    continue;

                foreach (var name in dataDirNames)
                {
                    var sub = Path.Combine(resDir, name);
                    if (Directory.Exists(sub))
                        yield return sub;
                }
            }
        }

        IEnumerable<string> YieldUnique(IEnumerable<string> paths)
        {
            foreach (var path in paths)
                if (seen.Add(path))
                    yield return path;
        }

        var rawRoots = new List<string?>();

        var envDataDir = Environment.GetEnvironmentVariable("STS2_DATA_DIR")?.Trim();
        if (!string.IsNullOrWhiteSpace(envDataDir))
            rawRoots.Add(envDataDir);

        var envGameDir = Environment.GetEnvironmentVariable("STS2_DIR")?.Trim();
        if (!string.IsNullOrWhiteSpace(envGameDir))
            rawRoots.Add(envGameDir);

        var baseDir = AppContext.BaseDirectory;
        // Local mods/<Mod>/cli/ -> game root is ..\..\..
        rawRoots.Add(Path.Combine(baseDir, "..", "..", ".."));
        // Local mods/<Mod>/ -> game root is ..\..
        rawRoots.Add(Path.Combine(baseDir, "..", ".."));
        // macOS SlayTheSpire2.app/Contents/MacOS/mods/<Mod>/cli/ -> Contents is ..\..\..\..
        rawRoots.Add(Path.Combine(baseDir, "..", "..", "..", ".."));
        // Steam Workshop steamapps/workshop/content/2868840/<ItemId>/cli/ -> steamapps/common/Slay the Spire 2
        rawRoots.Add(Path.Combine(baseDir, "..", "..", "..", "..", "..", "common", "Slay the Spire 2"));
        rawRoots.Add(Path.Combine(baseDir, "..", "..", "..", "..", "common", "Slay the Spire 2"));

        if (OperatingSystem.IsWindows())
        {
            var uninstallLocation = TryReadWindowsSts2InstallLocation();
            if (!string.IsNullOrWhiteSpace(uninstallLocation))
                rawRoots.Add(uninstallLocation);
        }

        foreach (var library in EnumerateSteamLibraryRoots())
            rawRoots.Add(Path.Combine(library, "steamapps", "common", "Slay the Spire 2"));

        foreach (var root in rawRoots)
        foreach (var candidate in YieldUnique(ExpandGameRoot(root)))
            yield return candidate;
    }

    private static IEnumerable<string> EnumerateSteamLibraryRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (OperatingSystem.IsWindows())
        {
            var steamPath = TryReadWindowsSteamPath();
            if (!string.IsNullOrWhiteSpace(steamPath))
                roots.Add(steamPath);

            roots.Add(@"C:\Program Files (x86)\Steam");
            roots.Add(@"C:\Program Files\Steam");
        }
        else if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
                roots.Add(Path.Combine(home, "Library", "Application Support", "Steam"));
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                roots.Add(Path.Combine(home, ".local", "share", "Steam"));
                roots.Add(Path.Combine(home, ".steam", "steam"));
            }
        }

        var discovered = new List<string>();
        foreach (var root in roots.ToArray())
        {
            if (!Directory.Exists(root))
                continue;

            discovered.Add(root);
            var vdfPath = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
                continue;

            try
            {
                var text = File.ReadAllText(vdfPath);
                foreach (Match match in VdfPathRegex().Matches(text))
                {
                    var lib = match.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(lib))
                        discovered.Add(lib);
                }
            }
            catch
            {
                // Best-effort Steam library discovery.
            }
        }

        return discovered.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? TryReadWindowsSteamPath()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var value = key?.GetValue("SteamPath") as string ?? key?.GetValue("SteamExe") as string;
            if (string.IsNullOrWhiteSpace(value))
                return null;

            return value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(value)
                : value;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadWindowsSts2InstallLocation()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 2868840");
                var value = key?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
        }
        catch
        {
            // Ignore inaccessible registry views.
        }

        return null;
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPathRegex();
}
