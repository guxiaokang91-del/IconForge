using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace IconForge.App.Core;

public static class ExtensionAliasService
{
    private static readonly HashSet<string> ExtensionStrictTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".rdp", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
        ".lnk", ".url", ".msi", ".reg", ".bat", ".cmd", ".ps1", ".vbs", ".wsf", ".msc"
    };

    public static string? GetOriginalExtension(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        string? fromAds = TryReadAds(filePath, IconForgePaths.AdsExtStreamName);
        if (!string.IsNullOrWhiteSpace(fromAds))
            return NormalizeExt(fromAds);

        var map = LoadAliases();
        string full = SafeFullPath(filePath);
        if (map.TryGetValue(full, out string? orig))
            return NormalizeExt(orig);

        return null;
    }

    public static (bool Success, string Message, string? NewPath) ApplyAliasExtension(string filePath, string rawNewExt)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (false, "目标文件不存在（后缀伪装仅适用于文件）。", null);

        string newExt = NormalizeExt(rawNewExt);
        if (string.IsNullOrEmpty(newExt) || newExt.Length < 2 || newExt.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return (false, "请输入合法的新后缀名，例如 .aat 或 aat。", null);

        string fullOldPath = Path.GetFullPath(filePath);
        string currentExt = Path.GetExtension(fullOldPath);

        if (currentExt.Equals(newExt, StringComparison.OrdinalIgnoreCase))
            return (false, $"当前文件已经是 {newExt} 后缀了。", null);

        // Preserve the true original extension if this file was already aliased before
        string originalExt = GetOriginalExtension(fullOldPath) ?? currentExt;
        if (string.IsNullOrEmpty(originalExt))
            return (false, "原文件没有后缀名，无法记录原打开方式。", null);

        string dir = Path.GetDirectoryName(fullOldPath)!;
        string baseName = Path.GetFileNameWithoutExtension(fullOldPath);
        string fullNewPath = Path.Combine(dir, baseName + newExt);

        if (File.Exists(fullNewPath))
            return (false, $"同目录下已存在同名文件：{Path.GetFileName(fullNewPath)}", null);

        try
        {
            // 1. Register the custom alias extension in HKCU so Explorer uses our IconHandler & --open launcher
            RegisterAliasExtensionInRegistry(newExt);

            // 2. Rename the file on disk (NTFS ADS streams move automatically with the file!)
            File.Move(fullOldPath, fullNewPath);

            // 3. Record original extension in NTFS ADS + ext_aliases.tsv
            TryWriteAds(fullNewPath, IconForgePaths.AdsExtStreamName, originalExt);
            var aliases = LoadAliases();
            aliases.Remove(fullOldPath);
            aliases[fullNewPath] = originalExt;
            SaveAliases(aliases);

            // 4. Migrate custom icon mapping (mappings.tsv) from old path to new path
            IconManagerService.MigrateMappingPath(fullOldPath, fullNewPath);

            ShellIntegrationService.NotifyFileChanged(fullNewPath);
            ShellIntegrationService.RefreshAllShellIcons();

            return (true, $"已将后缀伪装为 {newExt}（双击仍按 {originalExt} 原样打开）", fullNewPath);
        }
        catch (Exception ex)
        {
            return (false, $"后缀伪装失败：{ex.Message}", null);
        }
    }

    public static (bool Success, string Message, string? RestoredPath) RestoreOriginalExtension(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (false, "目标文件不存在。", null);

        string fullCurrent = Path.GetFullPath(filePath);
        string? originalExt = GetOriginalExtension(fullCurrent);
        if (string.IsNullOrEmpty(originalExt))
            return (false, "该文件没有后缀伪装记录。", null);

        string dir = Path.GetDirectoryName(fullCurrent)!;
        string baseName = Path.GetFileNameWithoutExtension(fullCurrent);
        string restoredPath = Path.Combine(dir, baseName + originalExt);

        if (!fullCurrent.Equals(restoredPath, StringComparison.OrdinalIgnoreCase) && File.Exists(restoredPath))
            return (false, $"同目录下已存在 {Path.GetFileName(restoredPath)}，无法还原。", null);

        try
        {
            if (!fullCurrent.Equals(restoredPath, StringComparison.OrdinalIgnoreCase))
            {
                File.Move(fullCurrent, restoredPath);
            }

            TryDeleteAds(restoredPath, IconForgePaths.AdsExtStreamName);
            var aliases = LoadAliases();
            aliases.Remove(fullCurrent);
            aliases.Remove(restoredPath);
            SaveAliases(aliases);

            IconManagerService.MigrateMappingPath(fullCurrent, restoredPath);

            ShellIntegrationService.NotifyFileChanged(restoredPath);
            ShellIntegrationService.RefreshAllShellIcons();

            return (true, $"已还原原后缀名：{Path.GetFileName(restoredPath)}", restoredPath);
        }
        catch (Exception ex)
        {
            return (false, $"还原后缀失败：{ex.Message}", null);
        }
    }

    /// <summary>
    /// Headless handler invoked by Windows Explorer when double-clicking an aliased file:
    /// IconForge.exe --open "G:\Dfat.aat"
    /// </summary>
    public static int OpenAliasedFileHeadless(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return 1;

        string fullPath = Path.GetFullPath(filePath);
        string? origExt = GetOriginalExtension(fullPath);

        if (string.IsNullOrEmpty(origExt))
        {
            // No record found -> open Windows "Open With" dialog so user isn't stuck
            try
            {
                Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL \"{fullPath}\"")
                {
                    UseShellExecute = false
                });
            }
            catch { }
            return 0;
        }

        // Strategy A: For non-strict types (like .txt, .jpg, .mp4, .pdf), invoke the original command directly
        // so edits save straight back to the aliased file without any temp copy!
        if (!ExtensionStrictTypes.Contains(origExt))
        {
            if (TryLaunchViaOriginalCommand(origExt, fullPath))
                return 0;
        }

        // Strategy B: For extension-strict types (like .rdp -> mstsc.exe, .docx -> Word) or UWP apps,
        // create a seamless temp bridge file with the original extension, open natively, and sync edits back.
        LaunchViaTempBridge(fullPath, origExt);
        return 0;
    }

    public static void RegisterAliasExtensionInRegistry(string ext)
    {
        string normExt = NormalizeExt(ext);
        if (string.IsNullOrEmpty(normExt)) return;

        string progId = "IconForge.Alias." + normExt.TrimStart('.');
        string exePath = IconForgePaths.ExecutablePath;

        using (RegistryKey extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{normExt}"))
        {
            extKey.SetValue(null, progId);
        }

        using (RegistryKey progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
        {
            progKey.SetValue(null, $"IconForge 伪装文件 ({normExt})");
        }

        using (RegistryKey iconHandlerKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\ShellEx\IconHandler"))
        {
            iconHandlerKey.SetValue(null, IconForgePaths.HandlerClsidBraced);
        }

        using (RegistryKey openCmdKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\shell\open\command"))
        {
            openCmdKey.SetValue(null, $"\"{exePath}\" --open \"%1\"");
        }

        RecordRegisteredAliasExt(normExt);
    }

    public static void CleanupAllRegisteredAliasExtensions()
    {
        var exts = LoadRegisteredAliasExts();
        foreach (string ext in exts)
        {
            string normExt = NormalizeExt(ext);
            if (string.IsNullOrEmpty(normExt)) continue;
            string progId = "IconForge.Alias." + normExt.TrimStart('.');
            try
            {
                using (RegistryKey? extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{normExt}"))
                {
                    if (string.Equals(extKey?.GetValue(null) as string, progId, StringComparison.OrdinalIgnoreCase))
                    {
                        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{normExt}", throwOnMissingSubKey: false);
                    }
                }
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{progId}", throwOnMissingSubKey: false);
            }
            catch { }
        }

        try
        {
            if (File.Exists(IconForgePaths.RegisteredAliasExtsFile))
                File.Delete(IconForgePaths.RegisteredAliasExtsFile);
        }
        catch { }
    }

    private static bool TryLaunchViaOriginalCommand(string origExt, string targetFilePath)
    {
        string? cmdTemplate = QueryAssocCommand(origExt);
        if (string.IsNullOrWhiteSpace(cmdTemplate))
            return false;

        // Avoid infinite recursion if it somehow points back to IconForge
        if (cmdTemplate.Contains("IconForge", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            (string exe, string args) = ExpandCommandTemplate(cmdTemplate, targetFilePath);
            if (string.IsNullOrWhiteSpace(exe))
                return false;

            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(targetFilePath) ?? string.Empty,
                UseShellExecute = false
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void LaunchViaTempBridge(string originalAliasedFile, string origExt)
    {
        string bridgeDir = Path.Combine(Path.GetTempPath(), "IconForgeOpen", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(bridgeDir);

        string baseName = Path.GetFileNameWithoutExtension(originalAliasedFile);
        string bridgeFile = Path.Combine(bridgeDir, baseName + origExt);

        File.Copy(originalAliasedFile, bridgeFile, overwrite: true);
        DateTime initialWriteUtc = File.GetLastWriteTimeUtc(bridgeFile);

        Process? proc = null;
        try
        {
            proc = Process.Start(new ProcessStartInfo
            {
                FileName = bridgeFile,
                WorkingDirectory = Path.GetDirectoryName(originalAliasedFile) ?? bridgeDir,
                UseShellExecute = true
            });
        }
        catch
        {
            CleanupBridge(bridgeDir);
            return;
        }

        if (proc != null)
        {
            try
            {
                proc.WaitForExit();
            }
            catch { }

            // Small grace period for file handles to flush
            Thread.Sleep(400);

            try
            {
                if (File.Exists(bridgeFile) && File.GetLastWriteTimeUtc(bridgeFile) > initialWriteUtc)
                {
                    // Sync edits back to the aliased file while preserving its ADS streams
                    byte[] updated = File.ReadAllBytes(bridgeFile);
                    File.WriteAllBytes(originalAliasedFile, updated);
                }
            }
            catch { }

            CleanupBridge(bridgeDir);
        }
    }

    private static void CleanupBridge(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch { }
    }

    private static string? QueryAssocCommand(string ext)
    {
        uint pcchOut = 0;
        AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_COMMAND, ext, "open", null, ref pcchOut);
        if (pcchOut == 0)
            return null;

        var sb = new StringBuilder((int)pcchOut);
        int hr = AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_COMMAND, ext, "open", sb, ref pcchOut);
        return hr == 0 ? sb.ToString() : null;
    }

    private static (string Exe, string Args) ExpandCommandTemplate(string template, string filePath)
    {
        string expanded = Environment.ExpandEnvironmentVariables(template.Trim());
        string exe;
        string rawArgs;

        if (expanded.StartsWith('"'))
        {
            int endQuote = expanded.IndexOf('"', 1);
            if (endQuote <= 1) return (string.Empty, string.Empty);
            exe = expanded[1..endQuote];
            rawArgs = expanded[(endQuote + 1)..].Trim();
        }
        else
        {
            int space = expanded.IndexOf(' ');
            if (space < 0)
            {
                exe = expanded;
                rawArgs = string.Empty;
            }
            else
            {
                exe = expanded[..space];
                rawArgs = expanded[(space + 1)..].Trim();
            }
        }

        string args;
        if (rawArgs.Contains("\"%1\""))
            args = rawArgs.Replace("\"%1\"", $"\"{filePath}\"");
        else if (rawArgs.Contains("\"%L\""))
            args = rawArgs.Replace("\"%L\"", $"\"{filePath}\"");
        else if (rawArgs.Contains("%1"))
            args = rawArgs.Replace("%1", $"\"{filePath}\"");
        else if (rawArgs.Contains("%L"))
            args = rawArgs.Replace("%L", $"\"{filePath}\"");
        else
            args = string.IsNullOrEmpty(rawArgs) ? $"\"{filePath}\"" : $"{rawArgs} \"{filePath}\"";

        return (exe, args);
    }

    public static string NormalizeExt(string ext)
    {
        string trimmed = ext.Trim();
        if (string.IsNullOrEmpty(trimmed)) return string.Empty;
        return trimmed.StartsWith('.') ? trimmed.ToLowerInvariant() : "." + trimmed.ToLowerInvariant();
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    private static Dictionary<string, string> LoadAliases()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(IconForgePaths.ExtAliasesFile)) return map;
        try
        {
            foreach (string line in File.ReadAllLines(IconForgePaths.ExtAliasesFile, Encoding.UTF8))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0 || tab >= line.Length - 1) continue;
                map[line[..tab].Trim()] = line[(tab + 1)..].Trim();
            }
        }
        catch { }
        return map;
    }

    private static void SaveAliases(Dictionary<string, string> map)
    {
        File.WriteAllLines(IconForgePaths.ExtAliasesFile, map.Select(kv => $"{kv.Key}\t{kv.Value}"), Encoding.UTF8);
    }

    private static void RecordRegisteredAliasExt(string ext)
    {
        try
        {
            var set = LoadRegisteredAliasExts();
            if (set.Add(ext))
                File.WriteAllLines(IconForgePaths.RegisteredAliasExtsFile, set, Encoding.UTF8);
        }
        catch { }
    }

    private static HashSet<string> LoadRegisteredAliasExts()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(IconForgePaths.RegisteredAliasExtsFile)) return set;
        try
        {
            foreach (string line in File.ReadAllLines(IconForgePaths.RegisteredAliasExtsFile, Encoding.UTF8))
            {
                string t = line.Trim();
                if (!string.IsNullOrEmpty(t)) set.Add(t);
            }
        }
        catch { }
        return set;
    }

    private static bool TryWriteAds(string filePath, string streamSuffix, string value)
    {
        try
        {
            using SafeFileHandle handle = CreateFileW(
                filePath + streamSuffix,
                GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                CREATE_ALWAYS,
                FILE_ATTRIBUTE_NORMAL,
                IntPtr.Zero);
            if (handle.IsInvalid) return false;
            byte[] data = Encoding.UTF8.GetBytes(value);
            return WriteFile(handle, data, (uint)data.Length, out _, IntPtr.Zero);
        }
        catch { return false; }
    }

    private static string? TryReadAds(string filePath, string streamSuffix)
    {
        try
        {
            using SafeFileHandle handle = CreateFileW(
                filePath + streamSuffix,
                GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                IntPtr.Zero);
            if (handle.IsInvalid) return null;
            byte[] buf = new byte[256];
            if (!ReadFile(handle, buf, (uint)buf.Length, out uint read, IntPtr.Zero) || read == 0)
                return null;
            return Encoding.UTF8.GetString(buf, 0, (int)read).Trim();
        }
        catch { return null; }
    }

    private static void TryDeleteAds(string filePath, string streamSuffix)
    {
        try { DeleteFileW(filePath + streamSuffix); } catch { }
    }

    private const uint ASSOCF_NONE = 0;
    private const uint ASSOCSTR_COMMAND = 1;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(
        uint flags,
        uint str,
        string pszAssoc,
        string? pszExtra,
        [Out] StringBuilder? pszOut,
        ref uint pcchOut);

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint CREATE_ALWAYS = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(SafeFileHandle hFile, [Out] byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFileW(string lpFileName);
}
