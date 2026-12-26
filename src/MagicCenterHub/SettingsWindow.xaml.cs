using MagicCenterHub.Models;
using MagicCenterHub.Services;
using MagicCenterHub.Utils;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Navigation;

namespace MagicCenterHub;

/// <summary>
/// 设置窗口：开机自启、外观与布局、窗口位置、硬件监控与 LED 配置
/// </summary>
public partial class SettingsWindow : Window
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Alraemon/MagicCenterHub/releases/latest";
    private const string LatestReleaseUrl = "https://github.com/Alraemon/MagicCenterHub/releases/latest";
    private static readonly HttpClient UpdateHttpClient = CreateUpdateHttpClient();

    private readonly Settings _settings;
    private readonly Action<Settings>? _onSaved;
    private readonly Action? _onPresetsChanged;
    private readonly Action<LedMode>? _onLedModeTest;
#if DEBUG
    private CheckBox? _chkDebugPrimaryWindow;
#endif
    private readonly List<ThemeOptionItemModel> _themeOptions;
    private List<PanelOrderItemModel> _panelOrderItems = new(4);
    private string _savedThemeId;
    private bool _suppressThemePreview;
    private Point _dragStartPoint;
    private bool _isDragging;
    private Point _panelDragStartPoint;
    private bool _isPanelDragging;

    /// <summary>
    /// 初始化设置窗口
    /// </summary>
    /// <param name="settings">当前配置实例</param>
    /// <param name="onSaved">保存成功后的回调</param>
    /// <param name="onPresetsChanged">预设变化后的回调（用于刷新托盘菜单）</param>
    /// <param name="onLedModeTest">LED 测试模式回调</param>
    public SettingsWindow(Settings settings, Action<Settings>? onSaved = null, Action? onPresetsChanged = null,
        Action<LedMode>? onLedModeTest = null)
    {
        InitializeComponent();
        _settings = settings;
        _onSaved = onSaved;
        _onPresetsChanged = onPresetsChanged;
        _onLedModeTest = onLedModeTest;
        Icon = IconHelper.CreateIcon("⚙", 0x00, 0xE5, 0xFF);
        _savedThemeId = ThemeService.NormalizeThemeId(settings.Theme);
        _themeOptions = BuildThemeOptionItems();
        ThemeList.ItemsSource = _themeOptions;

        Closed += Window_Closed;
        TxtAppVersion.Text = GetCurrentVersionText();
#if DEBUG
        AddDebugPrimaryWindowOption();
#endif
        LoadValues();
        LoadPresets();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        CenterOnPrimaryScreen();
    }

    private void CenterOnPrimaryScreen()
    {
        System.Windows.Forms.Screen? primary = System.Windows.Forms.Screen.PrimaryScreen;
        if (primary == null)
            return;

        System.Drawing.Rectangle area = primary.WorkingArea;
        nint handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        System.Windows.Media.Matrix transform = System.Windows.Interop.HwndSource.FromHwnd(handle)?.CompositionTarget?.TransformToDevice
            ?? System.Windows.Media.Matrix.Identity;
        double scaleX = transform.M11 > 0 ? transform.M11 : 1.0;
        double scaleY = transform.M22 > 0 ? transform.M22 : 1.0;

        Left = area.Left / scaleX + Math.Max(0, (area.Width / scaleX - Width) / 2);
        Top = area.Top / scaleY + Math.Max(0, (area.Height / scaleY - Height) / 2);
    }

#if DEBUG
    private void AddDebugPrimaryWindowOption()
    {
        _chkDebugPrimaryWindow = new CheckBox
        {
            Style = (Style)FindResource("SettingsSwitch")
        };
        System.Windows.Automation.AutomationProperties.SetName(_chkDebugPrimaryWindow, "主屏窗口模式（调试）");
        DockPanel.SetDock(_chkDebugPrimaryWindow, Dock.Right);

        Label label = new()
        {
            Content = "主屏窗口模式（Debug）",
            Style = (Style)FindResource("FieldLabel"),
            Target = _chkDebugPrimaryWindow
        };
        TextBlock description = new()
        {
            Text = "无 MagicBay 硬件时在主屏居中显示并显示在任务栏，跳过断开待机。仅 Debug 编译可见。",
            Style = (Style)FindResource("SupportingText"),
            Margin = new Thickness(0, 3, 0, 0)
        };
        StackPanel textPanel = new() { Margin = new Thickness(0, 0, 12, 0) };
        textPanel.Children.Add(label);
        textPanel.Children.Add(description);

        DockPanel row = new();
        row.Children.Add(_chkDebugPrimaryWindow);
        row.Children.Add(textPanel);

        GeneralDisplayPanel.Children.Add(new Border { Style = (Style)FindResource("RowDivider") });
        GeneralDisplayPanel.Children.Add(row);
    }
#endif

    private void Window_Closed(object? sender, EventArgs e)
    {
        // 若用户预览了其他主题但未保存直接关闭，则恢复已保存主题
        if (!string.Equals(GetSelectedThemeId(), _savedThemeId, StringComparison.OrdinalIgnoreCase))
            ThemeService.Apply(_savedThemeId);
    }

    private static List<ThemeOptionItemModel> BuildThemeOptionItems()
    {
        IReadOnlyList<ThemeOption> options = ThemeService.Options;
        List<ThemeOptionItemModel> items = new(options.Count);
        foreach (ThemeOption option in options)
        {
            ThemePalette swatchPalette = option.IsFollowSystem
                ? ThemeService.ResolvePalette(ThemeService.SystemThemeId)
                : option.Palette;
            items.Add(new ThemeOptionItemModel(option.Id, option.DisplayName, swatchPalette));
        }

        return items;
    }
    private static HttpClient CreateUpdateHttpClient()
    {
        HttpClient client = new()
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MagicCenterHub");

        return client;
    }

    private static Version CurrentVersion => NormalizeVersion(
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    private static string GetCurrentVersionText()
    {
        string? infoVersion = Assembly.GetEntryAssembly()
            ?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int metadataIndex = infoVersion.IndexOf('+');
            string clean = (metadataIndex >= 0 ? infoVersion[..metadataIndex] : infoVersion).Trim().TrimStart('v', 'V');
            if (!string.IsNullOrEmpty(clean))
                return $"v{clean}";
        }

        return FormatVersion(CurrentVersion);
    }

    private static Version NormalizeVersion(Version version)
    {
        return new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
    }

    private static string FormatVersion(Version version)
    {
        return $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
    }

    private void LoadValues()
    {
        // 开机启动
        ChkAutoStart.IsChecked = StartupService.IsEnabled();

        // 窗口置顶与小屏选项
        ChkTopMost.IsChecked = _settings.WindowTopMost;
        ChkHideHudTaskbar.IsChecked = _settings.HideHudTaskbar;
        ChkRestoreHudTaskbarOnExit.IsChecked = _settings.RestoreHudTaskbarOnExit;
        ChkBlockHudCursor.IsChecked = _settings.BlockHudCursor;
        ChkKeepWindowsOffHud.IsChecked = _settings.KeepOtherWindowsOffHud;
        ChkHudStandby.IsChecked = _settings.AutoStandbyOnHudDisconnect;
#if DEBUG
        if (_chkDebugPrimaryWindow != null)
            _chkDebugPrimaryWindow.IsChecked = _settings.DebugPrimaryWindowMode;
#endif

        // 外观主题
        _suppressThemePreview = true;
        try
        {
            string normalizedTheme = ThemeService.NormalizeThemeId(_settings.Theme);
            ThemeList.SelectedItem = _themeOptions.FirstOrDefault(
                option => string.Equals(option.Id, normalizedTheme, StringComparison.OrdinalIgnoreCase))
                ?? _themeOptions[0];
        }
        finally
        {
            _suppressThemePreview = false;
        }

        // 面板布局顺序
        LoadPanelOrder(_settings.PanelOrder);

        // 窗口位置
        if (_settings.AutoStandbyOnHudDisconnect && Application.Current.MainWindow is MainWindow { IsInStandby: false } main)
            ShowPosition(main.Left, main.Top);
        else
            ShowPosition(_settings.WindowLeft, _settings.WindowTop);

        // 采集间隔
        TxtPollInterval.Text = _settings.PollIntervalMs.ToString();
        CmbGpuIndex.SelectedIndex = Math.Clamp(_settings.GpuIndex, 0, 1);

        // 温度上限
        TxtCpuMaxTemp.Text = _settings.CpuMaxTempC.ToString("F0");
        TxtGpuMaxTemp.Text = _settings.GpuMaxTempC.ToString("F0");

        // 颜色阈值
        TxtUsageGreen.Text = _settings.ColorThresholds.UsageGreen.ToString("F0");
        TxtUsageYellow.Text = _settings.ColorThresholds.UsageYellow.ToString("F0");
        TxtTempGreen.Text = _settings.ColorThresholds.TempGreen.ToString("F0");
        TxtTempYellow.Text = _settings.ColorThresholds.TempYellow.ToString("F0");

        // LED 灯效
        ChkHideLed.IsChecked = _settings.HideLed;
        UpdateLedCardsState();
        string agentSource = string.IsNullOrWhiteSpace(_settings.AgentSource) ||
                             string.Equals(_settings.AgentSource, "claudecode", StringComparison.OrdinalIgnoreCase)
            ? "antigravity"
            : _settings.AgentSource.Trim().ToLowerInvariant();
        ComboBoxItem? matchedAgent = CmbAgentSource.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), agentSource, StringComparison.OrdinalIgnoreCase));
        CmbAgentSource.SelectedItem = matchedAgent ?? CmbAgentSource.Items.OfType<ComboBoxItem>().FirstOrDefault();
        UpdateAgentSourceHint(agentSource);
        int defaultLedMode = Math.Clamp(_settings.DefaultLedMode, 0, 19);
        CmbDefaultLedMode.SelectedIndex = defaultLedMode;
        TxtLedIdleRestore.Text = _settings.LedIdleRestoreSeconds.ToString();
    }

    private void LoadPanelOrder(IEnumerable<string>? order)
    {
        List<string> normalized = MainWindow.NormalizePanelOrder(order);
        _panelOrderItems = new List<PanelOrderItemModel>(normalized.Count);
        for (int index = 0; index < normalized.Count; index++)
        {
            string id = normalized[index];
            (string title, string description) = GetPanelDisplayInfo(id);
            _panelOrderItems.Add(new PanelOrderItemModel(id, title, description, $"第 {index + 1} 列"));
        }

        PanelOrderList.ItemsSource = null;
        PanelOrderList.ItemsSource = _panelOrderItems;
    }

    private static (string Title, string Description) GetPanelDisplayInfo(string panelId)
    {
        return panelId switch
        {
            "Cpu" => ("CPU", "处理器频率、使用率与温度"),
            "Gpu" => ("GPU", "显卡频率、使用率与温度"),
            "RamPower" => ("RAM / PWR", "内存占用与整机/电池功耗"),
            _ => ("Disk / Network", "磁盘读写与网络上传下载")
        };
    }

    private void RefreshPanelOrderLabels()
    {
        for (int index = 0; index < _panelOrderItems.Count; index++)
            _panelOrderItems[index].SlotLabel = $"第 {index + 1} 列";

        PanelOrderList.ItemsSource = null;
        PanelOrderList.ItemsSource = _panelOrderItems;
    }

    private string GetSelectedThemeId()
    {
        return ThemeList.SelectedItem is ThemeOptionItemModel selected
            ? selected.Id
            : ThemeService.CyberpunkGlassThemeId;
    }

    private void ThemeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressThemePreview || ThemeList.SelectedItem is not ThemeOptionItemModel selected)
            return;

        ThemeService.Apply(selected.Id);
        ShowStatus($"已预览主题: {selected.DisplayName}（点击保存或应用生效）");
    }

    private void ResetPanelOrder_Click(object sender, RoutedEventArgs e)
    {
        LoadPanelOrder(null);
        ShowStatus("已恢复默认区块顺序（点击保存或应用生效）");
    }

    private void PanelOrderList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _panelDragStartPoint = e.GetPosition(null);
        _isPanelDragging = false;
    }

    private void PanelOrderList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isPanelDragging)
            return;

        Point pos = e.GetPosition(null);
        Vector diff = _panelDragStartPoint - pos;
        if (Math.Abs(diff.X) <= SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) <= SystemParameters.MinimumVerticalDragDistance)
            return;

        ListBoxItem? item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (item == null)
            return;

        _isPanelDragging = true;
        DragDrop.DoDragDrop(item, item.DataContext, DragDropEffects.Move);
        _isPanelDragging = false;
    }

    private void PanelOrderList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(PanelOrderItemModel))
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void PanelOrderList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(PanelOrderItemModel)) is not PanelOrderItemModel droppedData)
            return;

        ListBoxItem? targetItem = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (targetItem?.DataContext is not PanelOrderItemModel targetData || targetData == droppedData)
            return;

        int oldIndex = _panelOrderItems.IndexOf(droppedData);
        int newIndex = _panelOrderItems.IndexOf(targetData);
        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
            return;

        _panelOrderItems.RemoveAt(oldIndex);
        _panelOrderItems.Insert(newIndex, droppedData);
        RefreshPanelOrderLabels();
        PanelOrderList.SelectedItem = droppedData;
        ShowStatus($"已调整区块顺序: {droppedData.Title}（点击保存或应用生效）");
    }

    private void ChkHideLed_Changed(object sender, RoutedEventArgs e)
    {
        UpdateLedCardsState();
    }

    private void UpdateLedCardsState()
    {
        bool enabled = ChkHideLed.IsChecked != true;
        LedBehaviorCard.IsEnabled = enabled;
        LedBehaviorCard.Opacity = enabled
            ? 1.0
            : 0.48;
        LedPreviewCard.IsEnabled = enabled;
        LedPreviewCard.Opacity = enabled
            ? 1.0
            : 0.48;
        if (!enabled)
            LedTestStatusText.Text = "已隐藏 LED 灯柱（命名管道已关闭）";
    }

    private void LoadPresets()
    {
        PresetList.ItemsSource = null;
        PresetList.ItemsSource = _settings.PositionPresets;
    }

    private bool CheckWindowPositionAvailable()
    {
        if (Application.Current.MainWindow is not MainWindow { IsInStandby: true })
            return true;

        ShowError("小屏待机中，连接后可操作窗口位置。");

        return false;
    }

    private void CapturePos_Click(object sender, RoutedEventArgs e)
    {
        if (!CheckWindowPositionAvailable())
            return;

        if (Application.Current.MainWindow is MainWindow main)
            ShowPosition(main.Left, main.Top);
    }

    private void ShowPosition(double left, double top)
    {
        if (!double.IsNaN(left))
            TxtWinLeft.Text = left.ToString("0.##");
        if (!double.IsNaN(top))
            TxtWinTop.Text = top.ToString("0.##");
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (!CheckWindowPositionAvailable())
            return;

        string name = TxtPresetName.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            ShowError("请输入预设名称");
            return;
        }

        double left = 0;
        double top = 0;
        if (Application.Current.MainWindow is MainWindow main)
        {
            left = main.Left;
            top = main.Top;
        }
        else if (double.TryParse(TxtWinLeft.Text, out double l) && double.TryParse(TxtWinTop.Text, out double t))
        {
            left = l;
            top = t;
        }

        _settings.PositionPresets.Add(new WindowPositionPreset
        {
            Name = name,
            Left = left,
            Top = top
        });

        SettingsService.Save(_settings);
        LoadPresets();
        TxtPresetName.Text = string.Empty;
        _onPresetsChanged?.Invoke();
        ShowStatus($"已保存预设: {name}");
    }

    private void GotoPreset_Click(object sender, RoutedEventArgs e)
    {
        if (!CheckWindowPositionAvailable())
            return;

        if (sender is FrameworkElement btn && btn.Tag is WindowPositionPreset preset)
        {
            if (Application.Current.MainWindow is MainWindow main)
            {
                main.MoveToPosition(preset.Left, preset.Top);
                ShowStatus($"已跳转到: {preset.Name}");
            }
        }
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement btn && btn.Tag is WindowPositionPreset preset)
        {
            _settings.PositionPresets.Remove(preset);
            SettingsService.Save(_settings);
            LoadPresets();
            _onPresetsChanged?.Invoke();
            ShowStatus($"已删除预设: {preset.Name}");
        }
    }

    private void PresetList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        _isDragging = false;
    }

    private void PresetList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDragging)
            return;

        Point pos = e.GetPosition(null);
        Vector diff = _dragStartPoint - pos;

        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            if (sender is ListBox)
            {
                ListBoxItem? item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
                if (item == null)
                    return;

                _isDragging = true;
                DragDrop.DoDragDrop(item, item.DataContext, DragDropEffects.Move);
                _isDragging = false;
            }
        }
    }

    private void PresetList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void PresetList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(WindowPositionPreset)) is not WindowPositionPreset droppedData)
            return;

        if (sender is not ListBox)
            return;

        ListBoxItem? targetItem = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (targetItem == null)
            return;

        WindowPositionPreset? targetData = targetItem.DataContext as WindowPositionPreset;
        if (targetData == null || targetData == droppedData)
            return;

        int oldIndex = _settings.PositionPresets.IndexOf(droppedData);
        int newIndex = _settings.PositionPresets.IndexOf(targetData);

        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
            return;

        _settings.PositionPresets.RemoveAt(oldIndex);
        _settings.PositionPresets.Insert(newIndex, droppedData);

        SettingsService.Save(_settings);
        LoadPresets();
        PresetList.SelectedItem = droppedData;
        _onPresetsChanged?.Invoke();
        ShowStatus($"已移动预设: {droppedData.Name}");
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T target)
                return target;

            current = current switch
            {
                FrameworkContentElement content => content.Parent ?? ContentOperations.GetParent(content),
                ContentElement content => ContentOperations.GetParent(content),
                Visual or Visual3D => VisualTreeHelper.GetParent(current),
                _ => null
            };
        }

        return null;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        Close();
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
    }

    private void RestoreDefaults_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult result = MessageBox.Show(this,
            "确定要恢复默认配置吗？当前配置将被覆盖。",
            "恢复默认",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
            return;

        Settings defaults = new();
        _settings.WindowLeft = defaults.WindowLeft;
        _settings.WindowTop = defaults.WindowTop;
        _settings.WindowTopMost = defaults.WindowTopMost;
        _settings.HideHudTaskbar = defaults.HideHudTaskbar;
        _settings.RestoreHudTaskbarOnExit = defaults.RestoreHudTaskbarOnExit;
        _settings.BlockHudCursor = defaults.BlockHudCursor;
        _settings.KeepOtherWindowsOffHud = defaults.KeepOtherWindowsOffHud;
        _settings.AutoStandbyOnHudDisconnect = defaults.AutoStandbyOnHudDisconnect;
#if DEBUG
        _settings.DebugPrimaryWindowMode = defaults.DebugPrimaryWindowMode;
#endif
        _settings.Theme = defaults.Theme;
        _settings.HideLed = defaults.HideLed;
        _settings.PanelOrder = defaults.PanelOrder;
        _settings.CpuMaxTempC = defaults.CpuMaxTempC;
        _settings.GpuMaxTempC = defaults.GpuMaxTempC;
        _settings.PollIntervalMs = defaults.PollIntervalMs;
        _settings.GpuIndex = defaults.GpuIndex;
        _settings.ColorThresholds = defaults.ColorThresholds;
        _settings.PositionPresets = defaults.PositionPresets;
        _settings.DefaultLedMode = defaults.DefaultLedMode;
        _settings.LedIdleRestoreSeconds = defaults.LedIdleRestoreSeconds;
        _settings.AgentSource = defaults.AgentSource;

        LoadValues();
        ChkAutoStart.IsChecked = false;
        LoadPresets();

        if (SaveSettings())
            ShowStatus("已恢复默认配置");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (SaveSettings())
            Close();
    }

    private bool SaveSettings()
    {
        // 开机启动
        bool autoStart = ChkAutoStart.IsChecked == true;
        if (autoStart != StartupService.IsEnabled() && !StartupService.SetEnabled(autoStart))
        {
            MessageBox.Show(
                autoStart ? "注册开机自启计划任务失败，请确认程序以管理员权限运行。" : "移除开机自启计划任务失败，请确认程序以管理员权限运行。",
                "提示",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        // 窗口置顶与小屏选项
        _settings.WindowTopMost = ChkTopMost.IsChecked == true;
        _settings.HideHudTaskbar = ChkHideHudTaskbar.IsChecked == true;
        _settings.RestoreHudTaskbarOnExit = ChkRestoreHudTaskbarOnExit.IsChecked == true;
        _settings.BlockHudCursor = ChkBlockHudCursor.IsChecked == true;
        _settings.KeepOtherWindowsOffHud = ChkKeepWindowsOffHud.IsChecked == true;
        _settings.AutoStandbyOnHudDisconnect = ChkHudStandby.IsChecked == true;
#if DEBUG
        if (_chkDebugPrimaryWindow != null)
            _settings.DebugPrimaryWindowMode = _chkDebugPrimaryWindow.IsChecked == true;
#endif

        // 外观主题与面板顺序
        _settings.Theme = GetSelectedThemeId();
        _savedThemeId = _settings.Theme;
        ThemeService.Apply(_settings.Theme);

        _settings.PanelOrder = _panelOrderItems.Select(item => item.Id).ToList();

        // 窗口位置
        if (double.TryParse(TxtWinLeft.Text, out double winLeft))
            _settings.WindowLeft = winLeft;
        if (double.TryParse(TxtWinTop.Text, out double winTop))
            _settings.WindowTop = winTop;

        // 采集间隔
        if (int.TryParse(TxtPollInterval.Text, out int pollMs) && pollMs >= 500)
            _settings.PollIntervalMs = pollMs;
        if (CmbGpuIndex.SelectedItem is ComboBoxItem selectedGpu && selectedGpu.Tag is string gpuTag && int.TryParse(gpuTag, out int gpuIndex))
            _settings.GpuIndex = Math.Clamp(gpuIndex, 0, 1);

        // 温度上限
        if (double.TryParse(TxtCpuMaxTemp.Text, out double cpuMax))
            _settings.CpuMaxTempC = cpuMax;
        if (double.TryParse(TxtGpuMaxTemp.Text, out double gpuMax))
            _settings.GpuMaxTempC = gpuMax;

        // 颜色阈值
        if (double.TryParse(TxtUsageGreen.Text, out double ug))
            _settings.ColorThresholds.UsageGreen = ug;
        if (double.TryParse(TxtUsageYellow.Text, out double uy))
            _settings.ColorThresholds.UsageYellow = uy;
        if (double.TryParse(TxtTempGreen.Text, out double tg))
            _settings.ColorThresholds.TempGreen = tg;
        if (double.TryParse(TxtTempYellow.Text, out double ty))
            _settings.ColorThresholds.TempYellow = ty;

        // LED 灯效
        _settings.HideLed = ChkHideLed.IsChecked == true;
        if (CmbAgentSource.SelectedItem is ComboBoxItem selectedAgent && selectedAgent.Tag is string agentTag)
        {
            _settings.AgentSource = agentTag;
        }
        if (CmbDefaultLedMode.SelectedItem is ComboBoxItem selectedMode && selectedMode.Tag is string tagStr && int.TryParse(tagStr, out int ledMode))
        {
            _settings.DefaultLedMode = ledMode;
        }
        if (int.TryParse(TxtLedIdleRestore.Text, out int idleSeconds) && idleSeconds >= 0)
        {
            _settings.LedIdleRestoreSeconds = idleSeconds;
        }

        SettingsService.Save(_settings);
        _onSaved?.Invoke(_settings);

        ShowStatus("已保存");

        return true;
    }

    private void ShowStatus(string message)
    {
        StatusText.Text = message;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SettingsSuccess");
    }

    private void ShowError(string message)
    {
        StatusText.Text = message;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError");
    }

    private void CmbAgentSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TxtAgentSourceHint == null)
            return;

        string source = CmbAgentSource.SelectedItem is ComboBoxItem item && item.Tag is string tag
            ? tag
            : "antigravity";
        UpdateAgentSourceHint(source);
    }

    private void UpdateAgentSourceHint(string source)
    {
        TxtAgentSourceHint.Text = string.Equals(source, "antigravity", StringComparison.OrdinalIgnoreCase)
            ? "Antigravity 灯效：未启动=全灭，待命/无错误完成=绿亮，运行中=绿闪，用户中止=黄亮，需用户介入=黄闪，发生错误=红闪。"
            : "扩展来源：通过命名管道接收 {\"ledMode\": 0-19} 或事件消息控制灯效。";
    }

    private void LedTestMode_Click(object sender, RoutedEventArgs e)
    {
        if (ChkHideLed.IsChecked == true)
            return;

        if (sender is not Button button || !int.TryParse(button.Tag?.ToString(), out int mode) || mode < 0 || mode > 19)
            return;

        _onLedModeTest?.Invoke((LedMode)mode);
        string[] modeNames =
        [
            "全灭", "同闪", "绿闪", "红闪", "黄闪", "绿亮", "红亮", "黄亮", "全亮",
            "警车", "心跳", "SOS", "呼吸", "萤火虫", "心电", "跑马", "爆闪", "太极", "HELLO", "雷达"
        ];
        LedTestStatusText.Text = $"当前：{mode} {modeNames[mode]}";
    }

    private void TabControl_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (FindAncestor<TabItem>(e.OriginalSource as DependencyObject) == null ||
            sender is not TabControl tabControl || tabControl.Items.Count == 0)
        {
            return;
        }

        int direction = e.Delta < 0 ? 1 : -1;
        int nextIndex = (tabControl.SelectedIndex + direction + tabControl.Items.Count) % tabControl.Items.Count;
        tabControl.SelectedIndex = nextIndex;
        e.Handled = true;
    }

    private void AboutBadge_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url })
            OpenUrl(url);
    }

    private void OpenLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (!BtnCheckUpdate.IsEnabled)
            return;

        BtnCheckUpdate.IsEnabled = false;
        UpdateStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SettingsNotice");
        UpdateStatusText.Text = "正在检查更新...";
        _ = CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            (Version latestVersion, string latestSuffix, string displayVersion, string releaseUrl) = await GetLatestReleaseAsync();

            string currentText = GetCurrentVersionText();
            Version currentVersion = CurrentVersion;
            string currentSuffix = string.Empty;
            if (TryParseReleaseVersion(currentText, out Version parsedCurrent, out string parsedSuffix))
            {
                currentVersion = parsedCurrent;
                currentSuffix = parsedSuffix;
            }

            if (CompareReleaseVersions(latestVersion, latestSuffix, currentVersion, currentSuffix) > 0)
            {
                UpdateStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SettingsNotice");
                UpdateStatusText.Text = $"发现新版本：{displayVersion}";
                MessageBox.Show(this,
                    $"当前版本：{currentText}\n最新版本：{displayVersion}\n\n即将打开 GitHub Release 页面。",
                    "检查更新",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                OpenUrl(releaseUrl);
            }
            else
            {
                UpdateStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SettingsSuccess");
                UpdateStatusText.Text = "当前已是最新版本，无需更新。";
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError");
            UpdateStatusText.Text = "无法完成更新检查。";
            MessageBox.Show(this, $"无法完成更新检查：{ex.Message}", "检查更新",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private static async Task<(Version Version, string Suffix, string DisplayVersion, string Url)> GetLatestReleaseAsync()
    {
        try
        {
            return await GetLatestReleaseFromApiAsync();
        }
        catch (Exception apiException)
        {
            try
            {
                return await GetLatestReleaseFromPageAsync();
            }
            catch (Exception pageException)
            {
                throw new InvalidOperationException(
                    $"GitHub API 和 Release 页面均无法访问：{pageException.Message}", apiException);
            }
        }
    }

    private static async Task<(Version Version, string Suffix, string DisplayVersion, string Url)> GetLatestReleaseFromApiAsync()
    {
        using HttpResponseMessage response = await UpdateHttpClient.GetAsync(LatestReleaseApiUrl);
        response.EnsureSuccessStatusCode();

        await using Stream responseStream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(responseStream);
        JsonElement root = document.RootElement;

        if (!root.TryGetProperty("tag_name", out JsonElement tagElement) ||
            !TryParseReleaseVersion(tagElement.GetString(), out Version latestVersion, out string latestSuffix))
        {
            throw new InvalidOperationException("GitHub Release 版本无效。");
        }

        string displayVersion = FormatReleaseTag(tagElement.GetString(), latestVersion);
        string releaseUrl = LatestReleaseUrl;
        if (root.TryGetProperty("html_url", out JsonElement urlElement) &&
            Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out Uri? parsedUrl) &&
            parsedUrl.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            releaseUrl = parsedUrl.AbsoluteUri;
        }

        return (latestVersion, latestSuffix, displayVersion, releaseUrl);
    }

    private static async Task<(Version Version, string Suffix, string DisplayVersion, string Url)> GetLatestReleaseFromPageAsync()
    {
        using HttpResponseMessage response = await UpdateHttpClient.GetAsync(
            LatestReleaseUrl, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        Uri? finalUri = response.RequestMessage?.RequestUri;
        string? tagName = finalUri?.Segments.LastOrDefault()?.Trim('/');
        string releaseUrl = finalUri?.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) == true
            ? finalUri.AbsoluteUri
            : LatestReleaseUrl;

        string pageContent = await response.Content.ReadAsStringAsync();
        if (!TryParseReleaseVersion(tagName, out Version latestVersion, out string latestSuffix))
        {
            Match tagMatch = Regex.Match(
                pageContent,
                @"/Alraemon/MagicCenterHub/releases/tag/([^""/?<]+)",
                RegexOptions.IgnoreCase);
            tagName = tagMatch.Success ? tagMatch.Groups[1].Value : null;
            releaseUrl = tagName == null
                ? releaseUrl
                : $"https://github.com/Alraemon/MagicCenterHub/releases/tag/{tagName}";
        }

        if (!TryParseReleaseVersion(tagName, out latestVersion, out latestSuffix))
            throw new InvalidOperationException("无法从 GitHub Release 页面读取版本。");

        return (latestVersion, latestSuffix, FormatReleaseTag(tagName, latestVersion), releaseUrl);
    }

    private static string FormatReleaseTag(string? tagName, Version fallbackVersion)
    {
        string? trimmed = tagName?.Trim().TrimStart('v', 'V');
        return !string.IsNullOrEmpty(trimmed) ? $"v{trimmed}" : FormatVersion(fallbackVersion);
    }

    private static int CompareReleaseVersions(Version leftVersion, string leftSuffix, Version rightVersion, string rightSuffix)
    {
        int baseComparison = leftVersion.CompareTo(rightVersion);
        if (baseComparison != 0)
            return baseComparison;

        if (string.IsNullOrEmpty(leftSuffix) && string.IsNullOrEmpty(rightSuffix))
            return 0;
        if (string.IsNullOrEmpty(leftSuffix))
            return 1;
        if (string.IsNullOrEmpty(rightSuffix))
            return -1;

        string[] leftParts = leftSuffix.Split('.');
        string[] rightParts = rightSuffix.Split('.');
        int count = Math.Min(leftParts.Length, rightParts.Length);
        for (int i = 0; i < count; i++)
        {
            bool leftIsNum = int.TryParse(leftParts[i], out int leftNum);
            bool rightIsNum = int.TryParse(rightParts[i], out int rightNum);
            int partComparison = (leftIsNum, rightIsNum) switch
            {
                (true, true) => leftNum.CompareTo(rightNum),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(leftParts[i], rightParts[i], StringComparison.OrdinalIgnoreCase)
            };
            if (partComparison != 0)
                return partComparison;
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    private static bool TryParseReleaseVersion(string? tagName, out Version version, out string suffix)
    {
        version = new Version(0, 0, 0);
        suffix = string.Empty;
        if (string.IsNullOrWhiteSpace(tagName))
            return false;

        string normalized = tagName.Trim().TrimStart('v', 'V');
        int metadataIndex = normalized.IndexOf('+');
        if (metadataIndex >= 0)
            normalized = normalized[..metadataIndex];

        int suffixIndex = normalized.IndexOf('-');
        if (suffixIndex >= 0)
        {
            suffix = normalized[(suffixIndex + 1)..];
            normalized = normalized[..suffixIndex];
        }

        if (!Version.TryParse(normalized, out Version? parsedVersion) || parsedVersion == null)
            return false;

        version = NormalizeVersion(parsedVersion);

        return true;
    }

    /// <summary>
    /// 主题选项列表视图模型
    /// </summary>
    private sealed class ThemeOptionItemModel
    {
        public ThemeOptionItemModel(string id, string displayName, ThemePalette palette)
        {
            Id = id;
            DisplayName = displayName;
            WindowSwatch = CreateBrush(palette.WindowSurface);
            PanelSwatch = CreateBrush(palette.PanelSurface);
            AccentSwatch = CreateBrush(palette.Accent);
            HealthySwatch = CreateBrush(palette.Healthy);
        }

        public string Id { get; }

        public string DisplayName { get; }

        public Brush WindowSwatch { get; }

        public Brush PanelSwatch { get; }

        public Brush AccentSwatch { get; }

        public Brush HealthySwatch { get; }

        private static SolidColorBrush CreateBrush(Color color)
        {
            SolidColorBrush brush = new(color);
            brush.Freeze();

            return brush;
        }
    }

    /// <summary>
    /// 主窗口区块排序项视图模型
    /// </summary>
    private sealed class PanelOrderItemModel
    {
        public PanelOrderItemModel(string id, string title, string description, string slotLabel)
        {
            Id = id;
            Title = title;
            Description = description;
            SlotLabel = slotLabel;
        }

        public string Id { get; }

        public string Title { get; }

        public string Description { get; }

        public string SlotLabel { get; set; }
    }
}
