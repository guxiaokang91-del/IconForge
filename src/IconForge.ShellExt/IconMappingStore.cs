using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace IconForge.ShellExt;

internal static class IconMappingStore
{
    private const string AdsStreamName = ":IconForge";
    private static readonly object SyncLock = new();

    private static DateTime _lastMappingsWriteUtc = DateTime.MinValue;
    private static Dictionary<string, string> _mappings = new(StringComparer.OrdinalIgnoreCase);

    private static DateTime _lastProxiesWriteUtc = DateTime.MinValue;
    private static Dictionary<string, Guid> _proxies = new(StringComparer.OrdinalIgnoreCase);

    private static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IconForge");

    private static string MappingsFile => Path.Combine(DataDir, "mappings.tsv");
    private static string ProxiesFile => Path.Combine(DataDir, "proxies.tsv");

    public static string? ResolveCustomIcon(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        // Layer 1: NTFS Alternate Data Stream (survives rename & same-volume move)
        string? adsIcon = TryReadAds(filePath);
        if (!string.IsNullOrEmpty(adsIcon) && File.Exists(adsIcon))
            return adsIcon;

        // Layer 2: Cached TSV mapping table (supports FAT32/exFAT/network drives)
        EnsureMappingsLoaded();
        string normalized = NormalizePath(filePath);
        lock (SyncLock)
        {
            if (_mappings.TryGetValue(normalized, out string? mappedIcon) &&
                !string.IsNullOrEmpty(mappedIcon) &&
                File.Exists(mappedIcon))
            {
                return mappedIcon;
            }
        }

        return null;
    }

    public static Guid? ResolveProxyHandler(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(ext))
            return null;

        EnsureProxiesLoaded();
        lock (SyncLock)
        {
            if (_proxies.TryGetValue(ext, out Guid clsid))
                return clsid;
        }
        return null;
    }

    /// <summary>
    /// Resolves the original DefaultIcon (path + index) for non-customized files
    /// when IconForge is hooked onto their ProgID\ShellEx\IconHandler.
    /// </summary>
    public static (string Path, int Index)? ResolveDefaultIconFromRegistry(string filePath)
    {
        try
        {
            string ext = Path.GetExtension(filePath);
            if (string.IsNullOrEmpty(ext))
                return null;

            string? progId = ResolveProgId(ext);
            string? rawDefaultIcon = null;

            if (!string.IsNullOrEmpty(progId))
            {
                using RegistryKey? key = Registry.ClassesRoot.OpenSubKey($@"{progId}\DefaultIcon");
                rawDefaultIcon = key?.GetValue(null) as string;
            }

            if (string.IsNullOrWhiteSpace(rawDefaultIcon))
            {
                using RegistryKey? extKey = Registry.ClassesRoot.OpenSubKey($@"{ext}\DefaultIcon");
                rawDefaultIcon = extKey?.GetValue(null) as string;
            }

            if (string.IsNullOrWhiteSpace(rawDefaultIcon))
                return null;

            return ParseIconLocation(rawDefaultIcon, filePath);
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveProgId(string ext)
    {
        try
        {
            using RegistryKey? ucKey = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice");
            string? ucProgId = ucKey?.GetValue("ProgId") as string;
            if (!string.IsNullOrWhiteSpace(ucProgId))
                return ucProgId;
        }
        catch { }

        try
        {
            using RegistryKey? extKey = Registry.ClassesRoot.OpenSubKey(ext);
            return extKey?.GetValue(null) as string;
        }
        catch
        {
            return null;
        }
    }

    private static (string Path, int Index)? ParseIconLocation(string raw, string targetFilePath)
    {
        string expanded = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (string.IsNullOrEmpty(expanded))
            return null;

        int index = 0;
        string pathPart = expanded;

        int lastComma = expanded.LastIndexOf(',');
        if (lastComma > 0)
        {
            string idxStr = expanded[(lastComma + 1)..].Trim();
            if (int.TryParse(idxStr, out int parsedIdx))
            {
                index = parsedIdx;
                pathPart = expanded[..lastComma].Trim();
            }
        }

        pathPart = pathPart.Trim('"').Trim();
        if (pathPart == "%1")
            return (targetFilePath, index);

        if (string.IsNullOrEmpty(pathPart))
            return null;

        return (pathPart, index);
    }

    private static void EnsureMappingsLoaded()
    {
        try
        {
            string path = MappingsFile;
            if (!File.Exists(path))
            {
                lock (SyncLock)
                {
                    if (_mappings.Count > 0) _mappings.Clear();
                    _lastMappingsWriteUtc = DateTime.MinValue;
                }
                return;
            }

            DateTime writeUtc = File.GetLastWriteTimeUtc(path);
            lock (SyncLock)
            {
                if (writeUtc == _lastMappingsWriteUtc)
                    return;

                var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0 || tab >= line.Length - 1) continue;
                    string target = NormalizePath(line[..tab]);
                    string ico = line[(tab + 1)..].Trim();
                    if (!string.IsNullOrEmpty(target) && !string.IsNullOrEmpty(ico))
                        next[target] = ico;
                }

                _mappings = next;
                _lastMappingsWriteUtc = writeUtc;
            }
        }
        catch
        {
            // Never crash Explorer
        }
    }

    private static void EnsureProxiesLoaded()
    {
        try
        {
            string path = ProxiesFile;
            if (!File.Exists(path))
            {
                lock (SyncLock)
                {
                    if (_proxies.Count > 0) _proxies.Clear();
                    _lastProxiesWriteUtc = DateTime.MinValue;
                }
                return;
            }

            DateTime writeUtc = File.GetLastWriteTimeUtc(path);
            lock (SyncLock)
            {
                if (writeUtc == _lastProxiesWriteUtc)
                    return;

                var next = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0 || tab >= line.Length - 1) continue;
                    string ext = line[..tab].Trim();
                    string guidStr = line[(tab + 1)..].Trim();
                    if (Guid.TryParse(guidStr, out Guid clsid))
                        next[ext] = clsid;
                }

                _proxies = next;
                _lastProxiesWriteUtc = writeUtc;
            }
        }
        catch
        {
            // Never crash Explorer
        }
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    private static string? TryReadAds(string filePath)
    {
        try
        {
            string streamPath = filePath + AdsStreamName;
            using SafeFileHandle handle = CreateFileW(
                streamPath,
                GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                IntPtr.Zero);

            if (handle.IsInvalid)
                return null;

            byte[] buffer = new byte[2048];
            if (!ReadFile(handle, buffer, (uint)buffer.Length, out uint bytesRead, IntPtr.Zero) || bytesRead == 0)
                return null;

            return Encoding.UTF8.GetString(buffer, 0, (int)bytesRead).Trim();
        }
        catch
        {
            return null;
        }
    }

    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(
        SafeFileHandle hFile,
        [Out] byte[] lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        IntPtr lpOverlapped);
}
