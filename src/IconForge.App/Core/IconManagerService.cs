using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace IconForge.App.Core;

public sealed class CustomIconEntry
{
    public required string TargetPath { get; init; }
    public required string FileName { get; init; }
    public required string TargetKind { get; init; }
    public required string CachedIcoPath { get; init; }
    public required bool TargetExists { get; init; }
    public BitmapSource? Preview { get; init; }
}

public static class IconManagerService
{
    public static (bool Success, string Message, string? CachedIcoPath) ApplyCustomIcon(string targetPath, string sourceIconPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return (false, "请先选择目标文件或文件夹。", null);

        string fullTarget = Path.GetFullPath(targetPath);
        bool isDirectory = Directory.Exists(fullTarget);
        bool isFile = File.Exists(fullTarget);

        if (!isDirectory && !isFile)
            return (false, "目标路径不存在。", null);

        try
        {
            string cachedIco = IcoConverter.ImportAsCachedIco(sourceIconPath);
            string extraNote = string.Empty;

            if (isDirectory)
            {
                ApplyFolderIcon(fullTarget, cachedIco);
                extraNote = "（原生 desktop.ini 模式）";
            }
            else if (Path.GetExtension(fullTarget).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                ApplyShortcutIcon(fullTarget, cachedIco);
                extraNote = "（原生快捷方式模式）";
            }
            else
            {
                bool adsOk = TryWriteAds(fullTarget, cachedIco);
                string? progIdNote = ShellIntegrationService.EnsureProgIdHandlerRegistered(fullTarget);
                extraNote = adsOk ? "（NTFS ADS + 映射表双保险）" : "（映射表模式）";
                if (!string.IsNullOrEmpty(progIdNote))
                    extraNote += $" · {progIdNote}";
            }

            UpsertMapping(fullTarget, cachedIco);
            ShellIntegrationService.NotifyFileChanged(fullTarget);
            ShellIntegrationService.RefreshAllShellIcons();

            return (true, $"已成功应用自定义图标 {extraNote}", cachedIco);
        }
        catch (Exception ex)
        {
            return (false, $"应用图标失败：{ex.Message}", null);
        }
    }

    public static (bool Success, string Message) RestoreDefaultIcon(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return (false, "未指定目标路径。");

        string fullTarget = Path.GetFullPath(targetPath);
        try
        {
            if (Directory.Exists(fullTarget))
            {
                RestoreFolderIcon(fullTarget);
            }
            else if (File.Exists(fullTarget))
            {
                if (Path.GetExtension(fullTarget).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    RestoreShortcutIcon(fullTarget);
                }
                else
                {
                    TryDeleteAds(fullTarget);
                }
            }

            RemoveMapping(fullTarget);
            ShellIntegrationService.NotifyFileChanged(fullTarget);
            ShellIntegrationService.RefreshAllShellIcons();
            return (true, $"已恢复默认图标：{Path.GetFileName(fullTarget)}");
        }
        catch (Exception ex)
        {
            return (false, $"恢复默认图标失败：{ex.Message}");
        }
    }

    public static List<CustomIconEntry> GetAllEntries()
    {
        var map = LoadMappings();
        var list = new List<CustomIconEntry>(map.Count);

        foreach (var kv in map.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            string target = kv.Key;
            string ico = kv.Value;
            bool isDir = Directory.Exists(target);
            bool exists = isDir || File.Exists(target);
            string kind = isDir
                ? "FOLDER"
                : string.IsNullOrEmpty(Path.GetExtension(target))
                    ? "FILE"
                    : Path.GetExtension(target).TrimStart('.').ToUpperInvariant();

            if (!isDir && exists)
            {
                string? origExt = ExtensionAliasService.GetOriginalExtension(target);
                if (!string.IsNullOrEmpty(origExt))
                    kind = $"{kind} ← {origExt.TrimStart('.').ToUpperInvariant()}";
            }

            list.Add(new CustomIconEntry
            {
                TargetPath = target,
                FileName = Path.GetFileName(target) is { Length: > 0 } name ? name : target,
                TargetKind = kind,
                CachedIcoPath = ico,
                TargetExists = exists,
                Preview = IcoConverter.TryLoadPreview(ico)
            });
        }

        return list;
    }

    public static void MigrateMappingPath(string oldPath, string newPath)
    {
        var map = LoadMappings();
        if (map.TryGetValue(oldPath, out string? ico))
        {
            map.Remove(oldPath);
            map[newPath] = ico;
            SaveMappings(map);
        }
    }

    public static int PurgeMissingEntries()
    {
        var map = LoadMappings();
        var missing = map.Keys.Where(k => !File.Exists(k) && !Directory.Exists(k)).ToList();
        foreach (string key in missing)
            map.Remove(key);
        if (missing.Count > 0)
            SaveMappings(map);
        return missing.Count;
    }

    private static void ApplyFolderIcon(string folderPath, string icoPath)
    {
        string iniPath = Path.Combine(folderPath, "desktop.ini");
        if (File.Exists(iniPath))
        {
            File.SetAttributes(iniPath, FileAttributes.Normal);
        }

        string content = $"[.ShellClassInfo]\r\nIconResource={icoPath},0\r\nIconFile={icoPath}\r\nIconIndex=0\r\n";
        File.WriteAllText(iniPath, content, Encoding.Unicode);
        File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System);

        FileAttributes dirAttrs = File.GetAttributes(folderPath);
        File.SetAttributes(folderPath, dirAttrs | FileAttributes.ReadOnly);
    }

    private static void RestoreFolderIcon(string folderPath)
    {
        string iniPath = Path.Combine(folderPath, "desktop.ini");
        if (File.Exists(iniPath))
        {
            File.SetAttributes(iniPath, FileAttributes.Normal);
            File.Delete(iniPath);
        }

        FileAttributes dirAttrs = File.GetAttributes(folderPath);
        File.SetAttributes(folderPath, dirAttrs & ~FileAttributes.ReadOnly);
    }

    private static void ApplyShortcutIcon(string lnkPath, string icoPath)
    {
        var link = (IShellLinkW)new ShellLinkCoClass();
        var persist = (IPersistFileCom)link;
        persist.Load(lnkPath, 2); // STGM_READWRITE
        link.SetIconLocation(icoPath, 0);
        persist.Save(lnkPath, true);
        Marshal.ReleaseComObject(link);
    }

    private static void RestoreShortcutIcon(string lnkPath)
    {
        var link = (IShellLinkW)new ShellLinkCoClass();
        var persist = (IPersistFileCom)link;
        persist.Load(lnkPath, 2);
        link.SetIconLocation(string.Empty, 0);
        persist.Save(lnkPath, true);
        Marshal.ReleaseComObject(link);
    }

    private static Dictionary<string, string> LoadMappings()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(IconForgePaths.MappingsFile))
            return map;

        try
        {
            foreach (string line in File.ReadAllLines(IconForgePaths.MappingsFile, Encoding.UTF8))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0 || tab >= line.Length - 1) continue;
                string target = line[..tab].Trim();
                string ico = line[(tab + 1)..].Trim();
                if (!string.IsNullOrEmpty(target) && !string.IsNullOrEmpty(ico))
                    map[target] = ico;
            }
        }
        catch { }

        return map;
    }

    private static void UpsertMapping(string targetPath, string icoPath)
    {
        var map = LoadMappings();
        map[targetPath] = icoPath;
        SaveMappings(map);
    }

    private static void RemoveMapping(string targetPath)
    {
        var map = LoadMappings();
        if (map.Remove(targetPath))
            SaveMappings(map);
    }

    private static void SaveMappings(Dictionary<string, string> map)
    {
        var lines = map.Select(kv => $"{kv.Key}\t{kv.Value}");
        File.WriteAllLines(IconForgePaths.MappingsFile, lines, Encoding.UTF8);
    }

    private static bool TryWriteAds(string filePath, string icoPath)
    {
        try
        {
            string streamPath = filePath + IconForgePaths.AdsStreamName;
            using SafeFileHandle handle = CreateFileW(
                streamPath,
                GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                CREATE_ALWAYS,
                FILE_ATTRIBUTE_NORMAL,
                IntPtr.Zero);

            if (handle.IsInvalid)
                return false;

            byte[] data = Encoding.UTF8.GetBytes(icoPath);
            return WriteFile(handle, data, (uint)data.Length, out _, IntPtr.Zero);
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteAds(string filePath)
    {
        try
        {
            DeleteFileW(filePath + IconForgePaths.AdsStreamName);
        }
        catch { }
    }

    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint CREATE_ALWAYS = 2;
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
    private static extern bool WriteFile(
        SafeFileHandle hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFileW(string lpFileName);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out ushort pwHotkey);
        void SetHotkey(ushort wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFileCom
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
