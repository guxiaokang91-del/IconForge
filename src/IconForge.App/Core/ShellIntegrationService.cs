using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace IconForge.App.Core;

public static class ShellIntegrationService
{
    private const string ClsidRegPath = @"Software\Classes\CLSID\" + IconForgePaths.HandlerClsidBraced;
    private const string StarIconHandlerRegPath = @"Software\Classes\*\ShellEx\IconHandler";
    private const string FileContextMenuRegPath = @"Software\Classes\*\shell\IconForge";
    private const string DirContextMenuRegPath = @"Software\Classes\Directory\shell\IconForge";

    public static bool IsEngineRegistered()
    {
        try
        {
            using RegistryKey? clsidKey = Registry.CurrentUser.OpenSubKey(ClsidRegPath + @"\InprocServer32");
            string? dllPath = clsidKey?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return false;

            using RegistryKey? handlerKey = Registry.CurrentUser.OpenSubKey(StarIconHandlerRegPath);
            string? clsidVal = handlerKey?.GetValue(null) as string;
            return string.Equals(clsidVal, IconForgePaths.HandlerClsidBraced, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static (bool Success, string Message) RegisterEngine()
    {
        string? comHost = IconForgePaths.FindShellExtComHost();
        if (string.IsNullOrEmpty(comHost))
            return (false, "未找到 IconForge.ShellExt.comhost.dll，请先重新编译项目。");

        try
        {
            // 1. Register COM CLSID under HKCU (no admin required)
            using (RegistryKey clsidKey = Registry.CurrentUser.CreateSubKey(ClsidRegPath))
            {
                clsidKey.SetValue(null, "IconForge Shell Icon Handler");
            }

            using (RegistryKey inprocKey = Registry.CurrentUser.CreateSubKey(ClsidRegPath + @"\InprocServer32"))
            {
                inprocKey.SetValue(null, comHost);
                inprocKey.SetValue("ThreadingModel", "Apartment");
            }

            // 2. Register as universal "*" IconHandler under HKCU
            using (RegistryKey handlerKey = Registry.CurrentUser.CreateSubKey(StarIconHandlerRegPath))
            {
                handlerKey.SetValue(null, IconForgePaths.HandlerClsidBraced);
            }

            // 3. Re-hook any already customized file types' ProgIDs
            EnsureAllMappedProgIdsRegistered();

            RefreshAllShellIcons();
            return (true, $"Shell 图标引擎已激活：{comHost}");
        }
        catch (Exception ex)
        {
            return (false, $"注册引擎失败：{ex.Message}");
        }
    }

    public static (bool Success, string Message) UnregisterEngine()
    {
        try
        {
            // Restore any proxied ProgID handlers and alias extensions first
            RestoreAllProxiedHandlers();
            ExtensionAliasService.CleanupAllRegisteredAliasExtensions();

            // Remove * IconHandler if it points to us
            using (RegistryKey? handlerKey = Registry.CurrentUser.OpenSubKey(StarIconHandlerRegPath))
            {
                string? current = handlerKey?.GetValue(null) as string;
                if (string.Equals(current, IconForgePaths.HandlerClsidBraced, StringComparison.OrdinalIgnoreCase))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(StarIconHandlerRegPath, throwOnMissingSubKey: false);
                }
            }

            Registry.CurrentUser.DeleteSubKeyTree(ClsidRegPath, throwOnMissingSubKey: false);
            RefreshAllShellIcons();
            return (true, "Shell 图标引擎已安全卸载，并恢复了所有原有注册表项。");
        }
        catch (Exception ex)
        {
            return (false, $"卸载引擎失败：{ex.Message}");
        }
    }

    public static bool IsContextMenuInstalled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(FileContextMenuRegPath);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static (bool Success, string Message) InstallContextMenu()
    {
        try
        {
            string exePath = IconForgePaths.ExecutablePath;
            string command = $"\"{exePath}\" \"%1\"";
            string? iconPath = FindAppMenuIcon();

            WriteMenuEntry(FileContextMenuRegPath, "使用 IconForge 自定义图标", command, iconPath);
            WriteMenuEntry(DirContextMenuRegPath, "使用 IconForge 自定义图标", command, iconPath);
            return (true, "已添加 Windows 右键菜单（支持任意文件与文件夹）。");
        }
        catch (Exception ex)
        {
            return (false, $"添加右键菜单失败：{ex.Message}");
        }
    }

    public static (bool Success, string Message) UninstallContextMenu()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(FileContextMenuRegPath, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(DirContextMenuRegPath, throwOnMissingSubKey: false);
            return (true, "已移除 Windows 右键菜单。");
        }
        catch (Exception ex)
        {
            return (false, $"移除右键菜单失败：{ex.Message}");
        }
    }

    /// <summary>
    /// Registers IconForge as the IconHandler on the target file's active ProgID (under HKCU),
    /// because Windows Explorer stops at ProgID\DefaultIcon and never falls back to *\ShellEx\IconHandler.
    /// If the ProgID already had another IconHandler CLSID, records it in proxies.tsv for seamless delegation.
    /// </summary>
    public static string? EnsureProgIdHandlerRegistered(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(ext) || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            string? progId = ResolveActiveProgId(ext);
            string targetClassKey = !string.IsNullOrWhiteSpace(progId) ? progId : ext;

            // Check if this ProgID already has a different IconHandler CLSID -> record for proxy delegation
            string? existingClsid = null;
            using (RegistryKey? existingKey = Registry.ClassesRoot.OpenSubKey($@"{targetClassKey}\ShellEx\IconHandler"))
            {
                existingClsid = existingKey?.GetValue(null) as string;
            }

            bool isProxying = false;
            if (!string.IsNullOrWhiteSpace(existingClsid) &&
                !string.Equals(existingClsid, IconForgePaths.HandlerClsidBraced, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(existingClsid, out Guid parsedClsid))
            {
                var proxies = LoadProxies();
                proxies[ext] = (parsedClsid.ToString("B"), targetClassKey);
                SaveProxies(proxies);
                isProxying = true;
            }

            // Register our IconHandler on HKCU\Software\Classes\<ProgID>\ShellEx\IconHandler
            string hkcuPath = $@"Software\Classes\{targetClassKey}\ShellEx\IconHandler";
            using (RegistryKey hkcuOverride = Registry.CurrentUser.CreateSubKey(hkcuPath))
            {
                hkcuOverride.SetValue(null, IconForgePaths.HandlerClsidBraced);
            }

            RecordHookedProgId(targetClassKey);

            // Also hook the HKCR\<ext> default ProgID if UserChoice pointed to a different ProgID
            using (RegistryKey? extKey = Registry.ClassesRoot.OpenSubKey(ext))
            {
                string? fallbackProgId = extKey?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(fallbackProgId) &&
                    !fallbackProgId.Equals(targetClassKey, StringComparison.OrdinalIgnoreCase))
                {
                    using RegistryKey fbOverride = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{fallbackProgId}\ShellEx\IconHandler");
                    fbOverride.SetValue(null, IconForgePaths.HandlerClsidBraced);
                    RecordHookedProgId(fallbackProgId);
                }
            }

            return isProxying
                ? $"已挂载 {targetClassKey}（代理转发模式）"
                : $"已挂载 {targetClassKey}";
        }
        catch
        {
            return null;
        }
    }

    public static void EnsureAllMappedProgIdsRegistered()
    {
        if (!File.Exists(IconForgePaths.MappingsFile))
            return;

        try
        {
            foreach (string line in File.ReadAllLines(IconForgePaths.MappingsFile, Encoding.UTF8))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                string target = line[..tab].Trim();
                if (!string.IsNullOrEmpty(target) && File.Exists(target))
                {
                    EnsureProgIdHandlerRegistered(target);
                }
            }
        }
        catch { }
    }

    private static string? ResolveActiveProgId(string ext)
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

    private static void RecordHookedProgId(string progId)
    {
        try
        {
            var set = LoadHookedProgIds();
            if (set.Add(progId))
            {
                File.WriteAllLines(IconForgePaths.HookedProgIdsFile, set, Encoding.UTF8);
            }
        }
        catch { }
    }

    private static HashSet<string> LoadHookedProgIds()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(IconForgePaths.HookedProgIdsFile))
            return set;

        try
        {
            foreach (string line in File.ReadAllLines(IconForgePaths.HookedProgIdsFile, Encoding.UTF8))
            {
                string trimmed = line.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                    set.Add(trimmed);
            }
        }
        catch { }
        return set;
    }

    private static void RestoreAllProxiedHandlers()
    {
        var progIdsToClean = LoadHookedProgIds();
        var proxies = LoadProxies();
        foreach (var kv in proxies)
        {
            if (!string.IsNullOrWhiteSpace(kv.Value.ProgId))
                progIdsToClean.Add(kv.Value.ProgId);
        }

        foreach (string progId in progIdsToClean)
        {
            try
            {
                string regPath = $@"Software\Classes\{progId}\ShellEx\IconHandler";
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(regPath);
                string? val = key?.GetValue(null) as string;
                if (string.Equals(val, IconForgePaths.HandlerClsidBraced, StringComparison.OrdinalIgnoreCase))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(regPath, throwOnMissingSubKey: false);
                }
            }
            catch { }
        }

        try
        {
            if (File.Exists(IconForgePaths.ProxiesFile))
                File.Delete(IconForgePaths.ProxiesFile);
            if (File.Exists(IconForgePaths.HookedProgIdsFile))
                File.Delete(IconForgePaths.HookedProgIdsFile);
        }
        catch { }
    }

    private static Dictionary<string, (string Clsid, string ProgId)> LoadProxies()
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(IconForgePaths.ProxiesFile)) return map;

        try
        {
            foreach (string line in File.ReadAllLines(IconForgePaths.ProxiesFile, Encoding.UTF8))
            {
                string[] parts = line.Split('\t');
                if (parts.Length >= 2)
                {
                    string progId = parts.Length >= 3 ? parts[2].Trim() : string.Empty;
                    map[parts[0].Trim()] = (parts[1].Trim(), progId);
                }
            }
        }
        catch { }
        return map;
    }

    private static void SaveProxies(Dictionary<string, (string Clsid, string ProgId)> map)
    {
        var lines = new List<string>();
        foreach (var kv in map)
            lines.Add($"{kv.Key}\t{kv.Value.Clsid}\t{kv.Value.ProgId}");
        File.WriteAllLines(IconForgePaths.ProxiesFile, lines, Encoding.UTF8);
    }

    private static void WriteMenuEntry(string regPath, string label, string command, string? iconPath)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(regPath);
        key.SetValue(null, label);
        if (!string.IsNullOrEmpty(iconPath))
            key.SetValue("Icon", iconPath);

        using RegistryKey cmdKey = key.CreateSubKey("command");
        cmdKey.SetValue(null, command);
    }

    private static string? FindAppMenuIcon()
    {
        string presetCore = Path.Combine(IconForgePaths.PresetsDir, "cyber-core.ico");
        return File.Exists(presetCore) ? presetCore : IconForgePaths.ExecutablePath;
    }

    public static void NotifyFileChanged(string path)
    {
        try
        {
            SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSH, path, IntPtr.Zero);
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSH, dir, IntPtr.Zero);
        }
        catch { }
    }

    public static void RefreshAllShellIcons()
    {
        try
        {
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSH, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
    }

    public static void RestartExplorer()
    {
        foreach (Process p in Process.GetProcessesByName("explorer"))
        {
            try { p.Kill(); } catch { }
        }
        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
    }

    private const uint SHCNE_UPDATEITEM = 0x00002000;
    private const uint SHCNE_UPDATEDIR = 0x00001000;
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_FLUSH = 0x1000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, string? dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
