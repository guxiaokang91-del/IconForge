using System;
using System.IO;

namespace IconForge.App.Core;

public static class IconForgePaths
{
    public const string HandlerClsidString = "8F4E9A21-6C3B-4D7E-9B12-5A8F0C4E7D11";
    public const string HandlerClsidBraced = "{" + HandlerClsidString + "}";
    public const string AdsStreamName = ":IconForge";

    public static string DataDir
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IconForge");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string IconsCacheDir
    {
        get
        {
            string dir = Path.Combine(DataDir, "icons");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string PresetsDir
    {
        get
        {
            string dir = Path.Combine(DataDir, "presets");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string MappingsFile => Path.Combine(DataDir, "mappings.tsv");
    public static string ProxiesFile => Path.Combine(DataDir, "proxies.tsv");
    public static string HookedProgIdsFile => Path.Combine(DataDir, "hooked_progids.txt");
    public static string ExtAliasesFile => Path.Combine(DataDir, "ext_aliases.tsv");
    public static string RegisteredAliasExtsFile => Path.Combine(DataDir, "registered_alias_exts.txt");
    public static string TelemetryConfigFile => Path.Combine(DataDir, "telemetry.json");
    public const string AdsExtStreamName = ":IconForgeExt";

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "IconForge.exe");

    public static string? FindShellExtComHost()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "ShellExt", "IconForge.ShellExt.comhost.dll"),
            Path.Combine(AppContext.BaseDirectory, "IconForge.ShellExt.comhost.dll"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "IconForge.ShellExt", "bin", "Release", "net10.0-windows", "IconForge.ShellExt.comhost.dll")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "IconForge.ShellExt", "bin", "Debug", "net10.0-windows", "IconForge.ShellExt.comhost.dll")),
        ];

        foreach (string path in candidates)
        {
            if (File.Exists(path))
                return path;
        }
        return null;
    }
}
