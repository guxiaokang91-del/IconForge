using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IconForge.App.Core;
using Microsoft.Win32;

namespace IconForge.App;

public partial class MainWindow : Window
{
    private string? _selectedTargetPath;
    private string? _selectedIconSourcePath;
    private List<CustomIconEntry> _allVaultEntries = [];
    private List<PresetIconInfo> _presets = [];

    public MainWindow(string? initialTargetPath = null)
    {
        InitializeComponent();
        Loaded += (_, _) => InitializeApp(initialTargetPath);
    }

    private void InitializeApp(string? initialTargetPath)
    {
        try
        {
            _presets = PresetIconGenerator.EnsurePresetsGenerated();
            PresetIconsList.ItemsSource = _presets;

            // Default select first sci-fi preset for instant preview
            if (_presets.Count > 0)
            {
                SelectIconSource(_presets[0].IcoPath, _presets[0].Name);
            }

            RefreshEngineStatus();
            RefreshVault();

            string? comHost = IconForgePaths.FindShellExtComHost();
            DllPathFooterText.Text = comHost != null
                ? $"COM: {System.IO.Path.GetFileName(comHost)}"
                : "COM: 未找到 DLL";

            AppendLog("IconForge HUD 初始化完成。");
            AppendLog($"数据目录: {IconForgePaths.DataDir}");

            LoadTelemetrySettingsToUi();
            _ = RunStartupTelemetryAsync();

            if (!string.IsNullOrWhiteSpace(initialTargetPath) &&
                (File.Exists(initialTargetPath) || Directory.Exists(initialTargetPath)))
            {
                LoadTargetPath(initialTargetPath);
                AppendLog($"通过启动参数载入目标: {initialTargetPath}");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"初始化警告: {ex.Message}", isError: true);
        }
    }

    // ==================== NAVIGATION & WINDOW CONTROLS ====================

    private void NavChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        PageForge.Visibility = NavForge.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageVault.Visibility = NavVault.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageEngine.Visibility = NavEngine.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavVault.IsChecked == true)
            RefreshVault();
        else if (NavEngine.IsChecked == true)
            RefreshEngineStatus();
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeBtn_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    // ==================== TARGET FILE SELECTION & DRAG-DROP ====================

    private void BrowseTargetFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要修改图标的任意文件",
            Filter = "所有文件 (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() == true)
        {
            LoadTargetPath(dlg.FileName);
        }
    }

    private void BrowseTargetFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择要修改图标的文件夹"
        };
        if (dlg.ShowDialog() == true)
        {
            LoadTargetPath(dlg.FolderName);
        }
    }

    private void TargetDropZone_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            TargetDropZone.BorderBrush = (Brush)FindResource("NeonCyanBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void TargetDropZone_DragLeave(object sender, DragEventArgs e)
    {
        TargetDropZone.BorderBrush = (Brush)FindResource("CardBorderGradient");
    }

    private void TargetDropZone_Drop(object sender, DragEventArgs e)
    {
        TargetDropZone.BorderBrush = (Brush)FindResource("CardBorderGradient");
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            LoadTargetPath(files[0]);
        }
    }

    private void LoadTargetPath(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        bool isDir = Directory.Exists(full);
        bool isFile = File.Exists(full);
        if (!isDir && !isFile)
        {
            SetStatus("目标路径不存在。", isError: true);
            return;
        }

        _selectedTargetPath = full;
        string name = System.IO.Path.GetFileName(full);
        TargetFileNameText.Text = string.IsNullOrEmpty(name) ? full : name;
        TargetFilePathText.Text = full;
        TargetDropHint.Text = $"已锁定目标：{(string.IsNullOrEmpty(name) ? full : name)}（可继续拖入新文件替换）";

        if (isDir)
        {
            TargetTypeBadge.Text = "TYPE: FOLDER";
            TargetSizeBadge.Text = "MODE: desktop.ini";
            TargetOrigExtBadge.Visibility = Visibility.Collapsed;
            ApplyAliasExtButton.IsEnabled = false;
            RestoreAliasExtButton.IsEnabled = false;
        }
        else
        {
            var fi = new FileInfo(full);
            string ext = string.IsNullOrEmpty(fi.Extension) ? "FILE" : fi.Extension.TrimStart('.').ToUpperInvariant();
            TargetTypeBadge.Text = $"TYPE: {ext}";
            TargetSizeBadge.Text = $"SIZE: {FormatBytes(fi.Length)}";

            string? origExt = ExtensionAliasService.GetOriginalExtension(full);
            if (!string.IsNullOrEmpty(origExt))
            {
                TargetOrigExtText.Text = $"原后缀: {origExt}";
                TargetOrigExtBadge.Visibility = Visibility.Visible;
                RestoreAliasExtButton.IsEnabled = true;
            }
            else
            {
                TargetOrigExtBadge.Visibility = Visibility.Collapsed;
                RestoreAliasExtButton.IsEnabled = false;
            }
            ApplyAliasExtButton.IsEnabled = true;
        }

        CurrentIconImage.Source = IcoConverter.ExtractCurrentSystemIcon(full);
        SetStatus($"已载入目标：{TargetFileNameText.Text}");
        AppendLog($"载入目标: {full}");
    }

    // ==================== CUSTOM ICON SELECTION & PRESETS ====================

    private void BrowseCustomIcon_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择自定义图标或图片",
            Filter = "图标与图片 (*.ico;*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.ico;*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() == true)
        {
            SelectIconSource(dlg.FileName, System.IO.Path.GetFileName(dlg.FileName));
        }
    }

    private void IconDropZone_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            IconDropZone.BorderBrush = (Brush)FindResource("NeonCyanBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void IconDropZone_DragLeave(object sender, DragEventArgs e)
    {
        IconDropZone.BorderBrush = new SolidColorBrush(Color.FromRgb(42, 62, 102));
    }

    private void IconDropZone_Drop(object sender, DragEventArgs e)
    {
        IconDropZone.BorderBrush = new SolidColorBrush(Color.FromRgb(42, 62, 102));
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            SelectIconSource(files[0], System.IO.Path.GetFileName(files[0]));
        }
    }

    private void PresetIcon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PresetIconInfo preset })
        {
            SelectIconSource(preset.IcoPath, $"预设 · {preset.Name}");
        }
    }

    private void SelectIconSource(string path, string displayName)
    {
        var preview = IcoConverter.TryLoadPreview(path);
        if (preview == null)
        {
            SetStatus("无法解析该图片或图标文件，请换一张 PNG / JPG / ICO。", isError: true);
            return;
        }

        _selectedIconSourcePath = path;
        NewIconPreviewImage.Source = preview;
        SelectedIconNameText.Text = displayName;
        CustomIconSourceText.Text = $"当前源：{displayName} ({path})";
        SetStatus($"已选定新图标：{displayName}");
    }

    // ==================== APPLY & RESTORE ====================

    private void ApplyIconButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedTargetPath))
        {
            SetStatus("请先拖入或选择一个目标文件。", isError: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(_selectedIconSourcePath))
        {
            SetStatus("请先选择一个自定义图标或内置预设。", isError: true);
            return;
        }

        // Auto-activate Shell COM engine for regular files if not yet registered
        bool isRegularFile = File.Exists(_selectedTargetPath) &&
                             !System.IO.Path.GetExtension(_selectedTargetPath).Equals(".lnk", StringComparison.OrdinalIgnoreCase);

        if (isRegularFile && !ShellIntegrationService.IsEngineRegistered())
        {
            var reg = ShellIntegrationService.RegisterEngine();
            AppendLog(reg.Message);
            RefreshEngineStatus();
            if (!reg.Success)
            {
                SetStatus(reg.Message, isError: true);
                return;
            }
        }

        var result = IconManagerService.ApplyCustomIcon(_selectedTargetPath, _selectedIconSourcePath);
        AppendLog(result.Message);
        SetStatus(result.Message, isError: !result.Success);

        if (result.Success)
        {
            CurrentIconImage.Source = IcoConverter.TryLoadPreview(result.CachedIcoPath)
                                      ?? IcoConverter.ExtractCurrentSystemIcon(_selectedTargetPath);
            RefreshVault();
        }
    }

    private void RestoreIconButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedTargetPath))
        {
            SetStatus("请先选择要恢复默认图标的文件。", isError: true);
            return;
        }

        var result = IconManagerService.RestoreDefaultIcon(_selectedTargetPath);
        AppendLog(result.Message);
        SetStatus(result.Message, isError: !result.Success);

        if (result.Success)
        {
            CurrentIconImage.Source = IcoConverter.ExtractCurrentSystemIcon(_selectedTargetPath);
            RefreshVault();
        }
    }

    private void ApplyAliasExt_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedTargetPath) || !File.Exists(_selectedTargetPath))
        {
            SetStatus("请先拖入或选择一个目标文件（不支持文件夹）。", isError: true);
            return;
        }

        string desiredExt = AliasExtInput.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(desiredExt))
        {
            SetStatus("请输入新的另类后缀名，例如 .aat。", isError: true);
            return;
        }

        if (!ShellIntegrationService.IsEngineRegistered())
        {
            var reg = ShellIntegrationService.RegisterEngine();
            AppendLog(reg.Message);
            RefreshEngineStatus();
        }

        var res = ExtensionAliasService.ApplyAliasExtension(_selectedTargetPath, desiredExt);
        AppendLog(res.Message);
        SetStatus(res.Message, isError: !res.Success);

        if (res.Success && !string.IsNullOrEmpty(res.NewPath))
        {
            LoadTargetPath(res.NewPath);
            RefreshVault();
        }
    }

    private void RestoreAliasExt_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedTargetPath) || !File.Exists(_selectedTargetPath))
        {
            SetStatus("请先选择已伪装后缀的目标文件。", isError: true);
            return;
        }

        var res = ExtensionAliasService.RestoreOriginalExtension(_selectedTargetPath);
        AppendLog(res.Message);
        SetStatus(res.Message, isError: !res.Success);

        if (res.Success && !string.IsNullOrEmpty(res.RestoredPath))
        {
            LoadTargetPath(res.RestoredPath);
            RefreshVault();
        }
    }

    // ==================== VAULT PAGE ====================

    private void RefreshVault()
    {
        _allVaultEntries = IconManagerService.GetAllEntries();
        VaultCountText.Text = _allVaultEntries.Count.ToString();
        ApplyVaultFilter();
    }

    private void ApplyVaultFilter()
    {
        string query = VaultSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _allVaultEntries
            : _allVaultEntries.Where(x =>
                x.FileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.TargetPath.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        VaultListControl.ItemsSource = filtered;
        VaultEmptyHint.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void VaultSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyVaultFilter();
    private void RefreshVault_Click(object sender, RoutedEventArgs e) => RefreshVault();

    private void PurgeMissing_Click(object sender, RoutedEventArgs e)
    {
        int removed = IconManagerService.PurgeMissingEntries();
        RefreshVault();
        string msg = removed > 0 ? $"已清理 {removed} 条失效路径记录。" : "所有记录的目标文件均存在，无需清理。";
        AppendLog(msg);
        SetStatus(msg);
    }

    private void VaultLocate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetStatus($"无法打开资源管理器：{ex.Message}", isError: true);
            }
        }
    }

    private void VaultEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            LoadTargetPath(path);
            NavForge.IsChecked = true;
        }
    }

    private void VaultRestore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            var res = IconManagerService.RestoreDefaultIcon(path);
            AppendLog(res.Message);
            SetStatus(res.Message, isError: !res.Success);
            RefreshVault();
        }
    }

    // ==================== SHELL ENGINE PAGE ====================

    private void RefreshEngineStatus()
    {
        bool engineOn = ShellIntegrationService.IsEngineRegistered();
        bool menuOn = ShellIntegrationService.IsContextMenuInstalled();

        EngineStatusPill.ApplyTemplate();
        if (EngineStatusPill.Template.FindName("EngineStatusDot", EngineStatusPill) is Ellipse dot)
        {
            dot.Fill = (Brush)FindResource(engineOn ? "PlasmaGreenBrush" : "AmberWarnBrush");
        }
        if (EngineStatusPill.Template.FindName("EngineStatusLabel", EngineStatusPill) is TextBlock lbl)
        {
            lbl.Text = engineOn ? "引擎在线 · HKCU" : "引擎未激活 · 点击开启";
        }

        ToggleContextMenuBtn.Content = menuOn ? "移除右键菜单" : "安装右键菜单";

        string? comHost = IconForgePaths.FindShellExtComHost();
        EngineDetailText.Text = engineOn
            ? $"状态：已激活（HKCU 无管理员权限模式）。\n核心 DLL：{comHost}"
            : $"状态：未激活。点击下方「激活引擎」即可注册到当前用户的 Windows Shell。\n核心 DLL：{comHost ?? "未找到"}";
    }

    private void EngineStatusPill_Click(object sender, RoutedEventArgs e)
    {
        if (ShellIntegrationService.IsEngineRegistered())
        {
            NavEngine.IsChecked = true;
        }
        else
        {
            RegisterEngine_Click(sender, e);
        }
    }

    private void RegisterEngine_Click(object sender, RoutedEventArgs e)
    {
        var res = ShellIntegrationService.RegisterEngine();
        AppendLog(res.Message);
        SetStatus(res.Message, isError: !res.Success);
        RefreshEngineStatus();
    }

    private void UnregisterEngine_Click(object sender, RoutedEventArgs e)
    {
        var res = ShellIntegrationService.UnregisterEngine();
        AppendLog(res.Message);
        SetStatus(res.Message, isError: !res.Success);
        RefreshEngineStatus();
    }

    private void ToggleContextMenu_Click(object sender, RoutedEventArgs e)
    {
        bool installed = ShellIntegrationService.IsContextMenuInstalled();
        var res = installed
            ? ShellIntegrationService.UninstallContextMenu()
            : ShellIntegrationService.InstallContextMenu();

        AppendLog(res.Message);
        SetStatus(res.Message, isError: !res.Success);
        RefreshEngineStatus();
    }

    private void RefreshShellCache_Click(object sender, RoutedEventArgs e)
    {
        ShellIntegrationService.RefreshAllShellIcons();
        AppendLog("已触发 SHChangeNotify(SHCNE_ASSOCCHANGED) 全局图标刷新。");
        SetStatus("已通知资源管理器刷新所有图标。");
    }

    private void RestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "重启资源管理器 (explorer.exe) 会短暂刷新任务栏并关闭当前打开的文件夹窗口，但可彻底清除顽固的系统图标缓存。\n\n是否继续？",
            "IconForge // 重启资源管理器",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm == MessageBoxResult.Yes)
        {
            AppendLog("正在重启 explorer.exe...");
            ShellIntegrationService.RestartExplorer();
            SetStatus("已重启资源管理器。");
        }
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogConsoleBox.Clear();

    private void LoadTelemetrySettingsToUi()
    {
        TelemetryConfig cfg = TelemetryService.LoadConfig();
        TelemetryEnabledCheck.IsChecked = cfg.Enabled;
        TelemetryEndpointBox.Text = cfg.Endpoint;
    }

    private async System.Threading.Tasks.Task RunStartupTelemetryAsync()
    {
        var (_, msg) = await TelemetryService.SendPingAsync();
        Dispatcher.Invoke(() => AppendLog($"[Telemetry] {msg}"));
    }

    private void TelemetryEnabledCheck_Click(object sender, RoutedEventArgs e)
    {
        TelemetryConfig cfg = TelemetryService.LoadConfig();
        cfg.Enabled = TelemetryEnabledCheck.IsChecked == true;
        TelemetryService.SaveConfig(cfg);
        string msg = cfg.Enabled ? "已开启匿名启动统计。" : "已关闭匿名启动统计。";
        AppendLog($"[Telemetry] {msg}");
        SetStatus(msg);
    }

    private async void SaveAndTestTelemetry_Click(object sender, RoutedEventArgs e)
    {
        TelemetryConfig cfg = TelemetryService.LoadConfig();
        cfg.Enabled = TelemetryEnabledCheck.IsChecked == true;
        cfg.Endpoint = TelemetryEndpointBox.Text?.Trim() ?? string.Empty;
        TelemetryService.SaveConfig(cfg);

        SetStatus("正在测试上报到 Cloudflare Worker...");
        var (ok, msg) = await TelemetryService.SendPingAsync(forceEvenIfDisabled: true);
        AppendLog($"[Telemetry] {msg}");
        SetStatus(msg, isError: !ok);
    }

    private void OpenTelemetryDashboard_Click(object sender, RoutedEventArgs e)
    {
        string endpoint = TelemetryService.NormalizeEndpoint(TelemetryEndpointBox.Text);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            SetStatus("请先填入已部署的 Cloudflare Worker 地址。", isError: true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(endpoint) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus($"无法打开统计看板：{ex.Message}", isError: true);
        }
    }

    private void OpenWebsite_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://www.srzxkj.com") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus($"无法打开官网链接：{ex.Message}", isError: true);
        }
    }

    // ==================== HELPERS ====================

    private void SetStatus(string message, bool isError = false)
    {
        StatusToastText.Text = message;
        StatusToastDot.Fill = (Brush)FindResource(isError ? "CrimsonBrush" : "PlasmaGreenBrush");
    }

    private void AppendLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        LogConsoleBox.AppendText(line);
        LogConsoleBox.ScrollToEnd();
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double val = bytes;
        int idx = 0;
        while (val >= 1024 && idx < units.Length - 1)
        {
            val /= 1024;
            idx++;
        }
        return $"{val:0.##} {units[idx]}";
    }
}
