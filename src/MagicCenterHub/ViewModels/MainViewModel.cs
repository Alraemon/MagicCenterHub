using MagicCenterHub.Effects;
using MagicCenterHub.Models;
using MagicCenterHub.Services;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace MagicCenterHub.ViewModels;

/// <summary>
/// 主窗口 ViewModel，负责硬件数据绑定、LED 灯效控制、hook 消息处理
/// </summary>
public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PropertyChangedEventArgs> PropertyChangedArgs = new();

    private readonly Settings _settings;
    private Brush _healthyBrush;
    private Brush _warningBrush;
    private Brush _criticalBrush;
    private Brush _mutedBrush;
    private Brush _acBadgeBorderBrush;
    private Brush _batteryBadgeBrush;
    private Brush _batteryBadgeBorderBrush;
    private Color _accentCyanColor;
    private Color _accentVioletColor;
    private Color _accentSkyColor;
    private Color _healthyColor;
    private Color _warningColor;
    private Color _netDownColor;
    private double _titleGlowOpacity;
    private double _metricGlowOpacity;
    private double _badgeGlowOpacity;
    private double _subMetricGlowOpacity;
    private bool _hasHardwareData;
    private HardwareData _hwData = new();
    private LedMode _currentLedMode = LedMode.BothOff;
    private ILedEffect _ledEffect;
    private DateTime _ledStartTime = DateTime.Now;
    private DispatcherTimer? _ledIdleTimer;
    private DispatcherTimer? _antigravityWatchTimer;
    private DispatcherTimer? _antigravityPostInvocationTimer;
    private bool _antigravityRunning;
    private bool _antigravityHasHookState;
    private LedMode? _antigravityLatchedMode;
    private bool _antigravityLatchedByTimeout;
    private DateTime? _ledPausedAt;
    private bool _resumeIdleTimer;

    // LED 颜色
    private Color _ledGreen = Colors.Black;

    private Color _ledRed = Colors.Black;
    private Color _ledYellow = Colors.Black;

    // CPU
    private string _cpuUsageText = "N/A";

    private string _cpuNameText = string.Empty;
    private string _cpuFreqText = "N/A";
    private string _cpuTempText = "N/A";
    private double _cpuUsagePercent;
    private double _cpuTempPercent;
    private Brush _cpuUsageColor = Brushes.Transparent;
    private Brush _cpuTempColor = Brushes.Transparent;
    private Brush _cpuUsageBarColor = Brushes.Transparent;
    private Brush _cpuTempBarColor = Brushes.Transparent;

    // GPU
    private string _gpuUsageText = "N/A";

    private string _gpuNameText = string.Empty;
    private string _gpuFreqText = "N/A";
    private string _gpuTempText = "N/A";
    private double _gpuUsagePercent;
    private double _gpuTempPercent;
    private Brush _gpuUsageColor = Brushes.Transparent;
    private Brush _gpuTempColor = Brushes.Transparent;
    private Brush _gpuUsageBarColor = Brushes.Transparent;
    private Brush _gpuTempBarColor = Brushes.Transparent;

    // 主机
    private string _memoryText = "N/A";

    private string _batteryText = "N/A";
    private string _powerHeaderText = "RAM / PWR";
    private string _powerLabelText = "功耗 · PWR";
    private string _powerSourceBadgeText = "电池供电";
    private Brush _powerSourceBadgeColor = Brushes.Transparent;
    private Brush _powerSourceBadgeBorderColor = Brushes.Transparent;
    private double _memoryPercent;
    private double _batteryPercent;
    private Brush _memoryColor = Brushes.Transparent;
    private Brush _batteryColor = Brushes.Transparent;
    private Brush _memoryBarColor = Brushes.Transparent;
    private Brush _batteryBarColor = Brushes.Transparent;

    // 磁盘
    private string _diskReadText = "N/A";

    private string _diskWriteText = "N/A";

    // 网络
    private string _netUpText = "N/A";

    private string _netDownText = "N/A";

    // Agent 来源展示
    private bool _isAntigravitySource = true;
    private string _agentSourceDisplayName = "Antigravity";

    /// <summary>
    /// 属性变化事件
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 初始化 ViewModel
    /// </summary>
    public MainViewModel(Settings settings)
    {
        _settings = settings;

        ThemePalette palette = ThemeService.CurrentPalette;
        _healthyBrush = CreateFrozenBrush(palette.Healthy);
        _warningBrush = CreateFrozenBrush(palette.Warning);
        _criticalBrush = CreateFrozenBrush(palette.Critical);
        _mutedBrush = CreateFrozenBrush(palette.TextMuted);
        _acBadgeBorderBrush = CreateFrozenBrush(Color.FromArgb(0x44, palette.Healthy.R, palette.Healthy.G, palette.Healthy.B));
        _batteryBadgeBrush = CreateFrozenBrush(palette.AccentWarm);
        _batteryBadgeBorderBrush = CreateFrozenBrush(Color.FromArgb(0x44, palette.AccentWarm.R, palette.AccentWarm.G, palette.AccentWarm.B));
        ApplyThemeVisuals(palette);
        ResetDefaultBrushes();

        ThemeService.ThemeChanged += OnThemeChanged;

        // 应用默认灯效
        LedMode defaultMode = (LedMode)settings.DefaultLedMode;
        if (settings.DefaultLedMode >= 0 && settings.DefaultLedMode <= 19)
        {
            _currentLedMode = defaultMode;
        }
        _ledEffect = LedEffectFactory.Create(_currentLedMode);

        // 初始化空闲恢复定时器
        _ledIdleTimer = new DispatcherTimer();
        _ledIdleTimer.Tick += OnLedIdleTimeout;

        // 初始化 Antigravity 进程检测定时器
        _antigravityWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _antigravityWatchTimer.Tick += (_, _) => UpdateAntigravityPresence();
        _antigravityWatchTimer.Start();

        // PostInvocation 后 5 秒、PreInvocation 后 60 秒未收到下一事件时，兜底视为中止/中断并锁存黄灯常亮
        _antigravityPostInvocationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _antigravityPostInvocationTimer.Tick += OnAntigravityPostInvocationTimeout;

        RefreshAgentSourceState();
    }

    /// <summary>
    /// 当前生效的 Agent 来源（未配置或旧版 claudecode 值统一回退到 antigravity，保留扩展能力）
    /// </summary>
    private string ResolveAgentSource()
    {
        string raw = _settings.AgentSource?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw) || string.Equals(raw, "claudecode", StringComparison.OrdinalIgnoreCase))
            return "antigravity";

        return raw.ToLowerInvariant();
    }

    /// <summary>
    /// 当前是否使用 Antigravity 作为 Agent 来源
    /// </summary>
    private bool IsAntigravityMode =>
        string.Equals(ResolveAgentSource(), "antigravity", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 当设置中的 Agent 来源变更时立即刷新灯效状态
    /// </summary>
    public void RefreshAgentSourceState()
    {
        _antigravityPostInvocationTimer?.Stop();
        _antigravityHasHookState = false;
        _antigravityLatchedMode = null;
        _antigravityLatchedByTimeout = false;
        IsAntigravitySource = IsAntigravityMode;
        AgentSourceDisplayName = IsAntigravityMode ? "Antigravity" : ResolveAgentSource();
        if (IsAntigravityMode)
        {
            _antigravityRunning = IsAntigravityProcessRunning();
            SetLedModeInternal(_antigravityRunning ? LedMode.GreenOn : LedMode.BothOff);
        }
        else
        {
            LedMode defaultMode = _settings.DefaultLedMode >= 0 && _settings.DefaultLedMode <= 19
                ? (LedMode)_settings.DefaultLedMode
                : LedMode.BothOff;
            SetLedModeInternal(defaultMode);
        }
    }

    private void UpdateAntigravityPresence()
    {
        if (!IsAntigravityMode)
            return;

        bool running = IsAntigravityProcessRunning();
        if (!running)
        {
            _antigravityPostInvocationTimer?.Stop();
            _antigravityRunning = false;
            _antigravityHasHookState = false;
            _antigravityLatchedMode = null;
            _antigravityLatchedByTimeout = false;
            if (_currentLedMode != LedMode.BothOff)
                SetLedModeInternal(LedMode.BothOff);
            return;
        }

        if (!_antigravityRunning || (!_antigravityHasHookState && _currentLedMode != LedMode.GreenOn))
        {
            _antigravityRunning = true;
            _antigravityHasHookState = false;
            SetLedModeInternal(LedMode.GreenOn);
        }
    }

    private static bool IsAntigravityProcessRunning()
    {
        // 同时检测 Antigravity 桌面客户端 (Antigravity.exe) 与 VSCode 插件/CLI 后端 (agy.exe)
        return IsAnyProcessRunning("Antigravity") || IsAnyProcessRunning("agy");
    }

    private static bool IsAnyProcessRunning(string processName)
    {
        Process[] processes = [];
        try
        {
            processes = Process.GetProcessesByName(processName);
            return processes.Length > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            foreach (Process proc in processes)
                proc.Dispose();
        }
    }

    private void SetLedModeInternal(LedMode mode)
    {
        _currentLedMode = mode;
        _ledEffect = LedEffectFactory.Create(mode);
        _ledStartTime = _ledPausedAt ?? DateTime.Now;
        _ledIdleTimer?.Stop();
    }

    private void OnThemeChanged(ThemePalette palette)
    {
        _healthyBrush = CreateFrozenBrush(palette.Healthy);
        _warningBrush = CreateFrozenBrush(palette.Warning);
        _criticalBrush = CreateFrozenBrush(palette.Critical);
        _mutedBrush = CreateFrozenBrush(palette.TextMuted);
        _acBadgeBorderBrush = CreateFrozenBrush(Color.FromArgb(0x44, palette.Healthy.R, palette.Healthy.G, palette.Healthy.B));
        _batteryBadgeBrush = CreateFrozenBrush(palette.AccentWarm);
        _batteryBadgeBorderBrush = CreateFrozenBrush(Color.FromArgb(0x44, palette.AccentWarm.R, palette.AccentWarm.G, palette.AccentWarm.B));
        ApplyThemeVisuals(palette);

        if (_hasHardwareData)
            UpdateHardwareData(_hwData);
        else
            ResetDefaultBrushes();
    }

    private void ApplyThemeVisuals(ThemePalette palette)
    {
        AccentCyanColor = palette.Accent;
        AccentVioletColor = palette.AccentSecondary;
        AccentSkyColor = palette.AccentTertiary;
        HealthyColor = palette.Healthy;
        WarningColor = palette.Warning;
        NetDownColor = palette.NetDown;
        double scale = palette.GlowScale;
        TitleGlowOpacity = 0.58 * scale;
        MetricGlowOpacity = 0.48 * scale;
        BadgeGlowOpacity = 0.45 * scale;
        SubMetricGlowOpacity = 0.46 * scale;
    }

    private void ResetDefaultBrushes()
    {
        CpuUsageColor = _healthyBrush;
        CpuTempColor = _healthyBrush;
        CpuUsageBarColor = _healthyBrush;
        CpuTempBarColor = _healthyBrush;
        GpuUsageColor = _healthyBrush;
        GpuTempColor = _healthyBrush;
        GpuUsageBarColor = _healthyBrush;
        GpuTempBarColor = _healthyBrush;
        MemoryColor = _healthyBrush;
        BatteryColor = _healthyBrush;
        MemoryBarColor = _healthyBrush;
        BatteryBarColor = _healthyBrush;
        PowerSourceBadgeColor = _batteryBadgeBrush;
        PowerSourceBadgeBorderColor = _batteryBadgeBorderBrush;
    }

    /// <summary>
    /// 更新硬件数据并刷新所有绑定属性
    /// </summary>
    public void UpdateHardwareData(HardwareData data)
    {
        _hwData = data;
        _hasHardwareData = true;
        CpuNameText = data.CpuName;

        if (data.CpuUsageValid) // CPU
        {
            CpuUsageText = $"{data.CpuUsage:F1}%";
            CpuUsagePercent = data.CpuUsage;
            CpuUsageColor = GetBrushForValue(data.CpuUsage, _settings.ColorThresholds.UsageGreen, _settings.ColorThresholds.UsageYellow);
            CpuUsageBarColor = CpuUsageColor;
        }
        else
        {
            CpuUsageText = "N/A";
            CpuUsagePercent = 0;
            CpuUsageColor = _mutedBrush;
            CpuUsageBarColor = Brushes.Transparent;
        }

        if (data.CpuFreqValid) // CPU 频率
            CpuFreqText = $"{data.CpuFreqMHz:F0} MHz";
        else
            CpuFreqText = "N/A";

        if (data.CpuTempValid)
        {
            CpuTempText = $"{data.CpuTemp:F0}°C";
            CpuTempPercent = _settings.CpuMaxTempC > 0 ? data.CpuTemp / _settings.CpuMaxTempC * 100 : 0;
            CpuTempColor = GetBrushForValue(data.CpuTemp, _settings.ColorThresholds.TempGreen, _settings.ColorThresholds.TempYellow);
            CpuTempBarColor = CpuTempColor;
        }
        else
        {
            CpuTempText = "N/A";
            CpuTempPercent = 0;
            CpuTempColor = _mutedBrush;
            CpuTempBarColor = Brushes.Transparent;
        }

        GpuNameText = data.GpuName;

        if (data.GpuInactive) // GPU 非活动状态（如独显休眠）
        {
            GpuUsageText = "非活动状态";
            GpuUsagePercent = 0;
            GpuUsageColor = _mutedBrush;
            GpuUsageBarColor = Brushes.Transparent;
            GpuFreqText = "";
            GpuTempText = "N/A";
            GpuTempPercent = 0;
            GpuTempColor = _mutedBrush;
            GpuTempBarColor = Brushes.Transparent;
        }
        else
        {
            if (data.GpuUsageValid) // GPU
            {
                GpuUsageText = $"{data.GpuUsage:F1}%";
                GpuUsagePercent = data.GpuUsage;
                GpuUsageColor = GetBrushForValue(data.GpuUsage, _settings.ColorThresholds.UsageGreen, _settings.ColorThresholds.UsageYellow);
                GpuUsageBarColor = GpuUsageColor;
            }
            else
            {
                GpuUsageText = "N/A";
                GpuUsagePercent = 0;
                GpuUsageColor = _mutedBrush;
                GpuUsageBarColor = Brushes.Transparent;
            }

            if (data.GpuFreqValid) // GPU 频率
                GpuFreqText = $"{data.GpuFreqMHz:F0} MHz";
            else
                GpuFreqText = "N/A";

            if (data.GpuTempValid)
            {
                GpuTempText = $"{data.GpuTemp:F0}°C";
                GpuTempPercent = _settings.GpuMaxTempC > 0 ? data.GpuTemp / _settings.GpuMaxTempC * 100 : 0;
                GpuTempColor = GetBrushForValue(data.GpuTemp, _settings.ColorThresholds.TempGreen, _settings.ColorThresholds.TempYellow);
                GpuTempBarColor = GpuTempColor;
            }
            else
            {
                GpuTempText = "N/A";
                GpuTempPercent = 0;
                GpuTempColor = _mutedBrush;
                GpuTempBarColor = Brushes.Transparent;
            }
        }

        if (data.MemoryValid && data.MemoryTotalGB > 0) // 内存
        {
            double memPercent = data.MemoryUsedGB / data.MemoryTotalGB * 100;
            MemoryText = $"{data.MemoryUsedGB:F1} GB";
            MemoryPercent = memPercent;
            MemoryColor = GetBrushForValue(MemoryPercent, 75, 95);
            MemoryBarColor = MemoryColor;
        }
        else if (data.MemoryValid)
        {
            // 只有百分比，没有总量
            MemoryText = $"{data.MemoryUsedGB:F1}%";
            MemoryPercent = data.MemoryUsedGB;
            MemoryColor = GetBrushForValue(MemoryPercent, 75, 95);
            MemoryBarColor = MemoryColor;
        }
        else
        {
            MemoryText = "N/A";
            MemoryPercent = 0;
            MemoryColor = _mutedBrush;
            MemoryBarColor = Brushes.Transparent;
        }

        if (data.IsAcPower)
        {
            PowerHeaderText = "RAM / PWR";
            PowerLabelText = "功耗 · PWR";
            PowerSourceBadgeText = "电源适配器已接入";
            PowerSourceBadgeColor = _healthyBrush;
            PowerSourceBadgeBorderColor = _acBadgeBorderBrush;

            if (data.SystemPowerValid)
            {
                BatteryText = $"{data.SystemWatt:F2} W";
                BatteryPercent = Math.Min(data.SystemWatt / 245 * 100, 100);
                BatteryColor = GetBrushForValue(data.SystemWatt, 120, 170);
                BatteryBarColor = BatteryColor;
            }
            else
            {
                BatteryText = "N/A";
                BatteryPercent = 0;
                BatteryColor = _mutedBrush;
                BatteryBarColor = Brushes.Transparent;
            }
        }
        else
        {
            PowerHeaderText = "RAM / BATT";
            PowerLabelText = "功耗 · BATT";
            PowerSourceBadgeText = "电池供电";
            PowerSourceBadgeColor = _batteryBadgeBrush;
            PowerSourceBadgeBorderColor = _batteryBadgeBorderBrush;

            if (data.BatteryValid)
            {
                BatteryText = $"{data.BatteryWatt:F2} W";
                BatteryPercent = Math.Min(data.BatteryWatt / 245 * 100, 100);
                BatteryColor = GetBrushForValue(data.BatteryWatt, 30, 60);
                BatteryBarColor = BatteryColor;
            }
            else
            {
                BatteryText = "N/A";
                BatteryPercent = 0;
                BatteryColor = _mutedBrush;
                BatteryBarColor = Brushes.Transparent;
            }
        }

        // 磁盘
        DiskReadText = data.DiskValid ? FormatBytesPerSec(data.DiskReadBps) : "N/A";
        DiskWriteText = data.DiskValid ? FormatBytesPerSec(data.DiskWriteBps) : "N/A";

        // 网络
        NetUpText = data.NetValid ? FormatBytesPerSec(data.NetUpBps) : "N/A";
        NetDownText = data.NetValid ? FormatBytesPerSec(data.NetDownBps) : "N/A";
    }

    /// <summary>
    /// 切换 LED 灯效模式
    /// </summary>
    public void SetLedMode(LedMode mode)
    {
        _currentLedMode = mode;
        _ledEffect = LedEffectFactory.Create(mode);
        _ledStartTime = _ledPausedAt ?? DateTime.Now;
        ResetLedIdleTimer();
    }

    /// <summary>
    /// 重置 LED 空闲恢复定时器
    /// </summary>
    private void ResetLedIdleTimer()
    {
        if (_ledIdleTimer == null)
            return;

        _ledIdleTimer.Stop();
        if (_ledPausedAt.HasValue)
        {
            _resumeIdleTimer = true;
            return;
        }

        if (_settings.LedIdleRestoreSeconds <= 0)
            return;

        TimeSpan remaining = TimeSpan.FromSeconds(_settings.LedIdleRestoreSeconds) - (DateTime.Now - _ledStartTime);
        _ledIdleTimer.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        _ledIdleTimer.Start();
    }

    internal void PauseLed()
    {
        _ledPausedAt = DateTime.Now;
        _resumeIdleTimer = _ledIdleTimer?.IsEnabled == true;
        _ledIdleTimer?.Stop();
    }

    internal void ResumeLed()
    {
        if (_ledPausedAt is not DateTime pausedAt)
            return;

        _ledStartTime += DateTime.Now - pausedAt;
        _ledPausedAt = null;
        if (_resumeIdleTimer)
            ResetLedIdleTimer();
    }

    /// <summary>
    /// LED 空闲超时，恢复为默认灯效（Antigravity 模式：运行中恢复绿灯常亮，未运行恢复全灭）
    /// </summary>
    private void OnLedIdleTimeout(object? sender, EventArgs e)
    {
        _ledIdleTimer?.Stop();

        if (IsAntigravityMode)
        {
            _antigravityPostInvocationTimer?.Stop();
            _antigravityHasHookState = false;
            _antigravityLatchedMode = null;
            _antigravityLatchedByTimeout = false;
            _antigravityRunning = IsAntigravityProcessRunning();
            SetLedModeInternal(_antigravityRunning ? LedMode.GreenOn : LedMode.BothOff);
            return;
        }

        LedMode defaultMode = (LedMode)_settings.DefaultLedMode;
        if (_settings.DefaultLedMode >= 0 && _settings.DefaultLedMode <= 19)
        {
            _currentLedMode = defaultMode;
            _ledEffect = LedEffectFactory.Create(defaultMode);
            _ledStartTime = DateTime.Now;
        }
    }

    /// <summary>
    /// 更新 LED 灯效帧（每帧调用，由 CompositionTarget.Rendering 驱动）
    /// </summary>
    public void UpdateLed()
    {
        long elapsedMs = (long)(DateTime.Now - _ledStartTime).TotalMilliseconds;
        LedColor color = _ledEffect.Update(elapsedMs);
        LedGreen = color.Green;
        LedRed = color.Red;
        LedYellow = color.Yellow;
    }

    private void OnAntigravityPostInvocationTimeout(object? sender, EventArgs e)
    {
        _antigravityPostInvocationTimer?.Stop();

        if (!IsAntigravityMode || _antigravityLatchedMode == LedMode.RedFlash)
            return;

        _antigravityLatchedMode = LedMode.YellowOn;
        _antigravityLatchedByTimeout = true;
        SetLedMode(LedMode.YellowOn);
    }

    /// <summary>
    /// 处理命名管道 hook 消息：按当前选择的 Agent 来源映射灯效
    /// </summary>
    public void HandleHookMessage(HookMessage msg)
    {
        string activeSource = ResolveAgentSource();

        // 消息带 agent 标识时仅响应当前选中的来源；不带 agent 时兼容旧协议
        if (!string.IsNullOrWhiteSpace(msg.Agent) &&
            !string.Equals(msg.Agent.Trim(), activeSource, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (activeSource == "antigravity" && !string.IsNullOrWhiteSpace(msg.Event))
        {
            _antigravityPostInvocationTimer?.Stop();
            _antigravityRunning = true;
            _antigravityHasHookState = true;

            // 若此前仅因超时兜底进入黄灯常亮，收到任意非 Stop 事件即表明会话已恢复运行，立即解除锁存
            bool clearTimeoutLatch = _antigravityLatchedByTimeout &&
                                     !string.Equals(msg.Event, "Stop", StringComparison.OrdinalIgnoreCase);

            // 新会话或新一轮用户消息开始（PreInvocation 且 invocationNum == 0）时解除错误/中止锁存
            bool isNewTurn = string.Equals(msg.Event, "SessionStart", StringComparison.OrdinalIgnoreCase) ||
                             (string.Equals(msg.Event, "PreInvocation", StringComparison.OrdinalIgnoreCase) && msg.InvocationNum == 0);
            if (isNewTurn || clearTimeoutLatch)
            {
                _antigravityLatchedMode = null;
                _antigravityLatchedByTimeout = false;
            }

            LedMode nextMode = MapAntigravityEventToLedMode(msg);
            if (nextMode == LedMode.RedFlash)
            {
                _antigravityLatchedMode = LedMode.RedFlash;
                _antigravityLatchedByTimeout = false;
            }
            else if ((nextMode == LedMode.YellowFlash || nextMode == LedMode.YellowOn) &&
                     string.Equals(msg.Event, "Stop", StringComparison.OrdinalIgnoreCase) &&
                     _antigravityLatchedMode != LedMode.RedFlash)
            {
                _antigravityLatchedMode = nextMode;
                _antigravityLatchedByTimeout = false;
            }

            if (_antigravityLatchedMode is LedMode latchedMode)
            {
                if (_currentLedMode != latchedMode)
                    SetLedMode(latchedMode);
                else
                    ResetLedIdleTimer();
                return;
            }

            SetLedMode(nextMode);

            if (string.Equals(msg.Event, "PostInvocation", StringComparison.OrdinalIgnoreCase))
            {
                if (_antigravityPostInvocationTimer is not null)
                {
                    _antigravityPostInvocationTimer.Interval = TimeSpan.FromSeconds(5);
                    _antigravityPostInvocationTimer.Start();
                }
            }
            else if (string.Equals(msg.Event, "PreInvocation", StringComparison.OrdinalIgnoreCase))
            {
                if (_antigravityPostInvocationTimer is not null)
                {
                    _antigravityPostInvocationTimer.Interval = TimeSpan.FromSeconds(60);
                    _antigravityPostInvocationTimer.Start();
                }
            }
            return;
        }

        if (msg.HasLedMode && msg.LedMode >= 0 && msg.LedMode <= 19)
            SetLedMode((LedMode)msg.LedMode);
        else
            SetLedMode(LedMode.Taichi);
    }

    /// <summary>
    /// Antigravity 生命周期事件 → LED 灯效映射
    /// 绿闪：正在运行；绿亮：无错误完成；黄亮：用户中止；黄闪：需要用户介入；红闪：发生错误
    /// </summary>
    private static LedMode MapAntigravityEventToLedMode(HookMessage msg)
    {
        return msg.Event switch
        {
            "SessionStart" or "PreInvocation" or "PostInvocation" => LedMode.GreenFlash,
            "PreToolUse" => string.Equals(msg.ToolName, "ask_question", StringComparison.OrdinalIgnoreCase)
                ? LedMode.YellowFlash
                : LedMode.GreenFlash,
            "PostToolUse" => !string.IsNullOrWhiteSpace(msg.Error)
                ? LedMode.RedFlash
                : LedMode.GreenFlash,
            "Stop" => !string.IsNullOrWhiteSpace(msg.Error)
                ? LedMode.RedFlash
                : msg.TerminationReason?.ToUpperInvariant() switch
                {
                    "ERROR" => LedMode.RedFlash,
                    "USER_CANCELED" => LedMode.YellowOn,
                    "MAX_INVOCATIONS" or "MAX_FORCED_INVOCATIONS" or "MAX_TOKEN_BUDGET_EXCEEDED" => LedMode.YellowFlash,
                    _ => LedMode.GreenOn
                },
            _ => msg.HasLedMode && msg.LedMode >= 0 && msg.LedMode <= 19
                ? (LedMode)msg.LedMode
                : LedMode.GreenFlash
        };
    }

    private static string FormatBytesPerSec(double bps)
    {
        if (bps < 1024)
            return $"{bps:F0} B/s";
        if (bps < 1024 * 1024)
            return $"{bps / 1024:F1} KB/s";

        return $"{bps / (1024 * 1024):F1} MB/s";
    }

    private Brush GetBrushForValue(double value, double greenThreshold, double yellowThreshold)
    {
        if (value < greenThreshold)
            return _healthyBrush;
        if (value < yellowThreshold)
            return _warningBrush;

        return _criticalBrush;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        SolidColorBrush brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void SetProperty<T>(ref T field, T value, string name)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        PropertyChanged?.Invoke(this, PropertyChangedArgs.GetOrAdd(
            name, static propertyName => new PropertyChangedEventArgs(propertyName)));
    }

    /// <summary>
    /// 绿灯当前颜色
    /// </summary>
    public Color LedGreen
    {
        get => _ledGreen;
        set => SetProperty(ref _ledGreen, value, nameof(LedGreen));
    }

    /// <summary>
    /// 红灯当前颜色
    /// </summary>
    public Color LedRed
    {
        get => _ledRed;
        set => SetProperty(ref _ledRed, value, nameof(LedRed));
    }

    /// <summary>
    /// 黄灯当前颜色
    /// </summary>
    public Color LedYellow
    {
        get => _ledYellow;
        set => SetProperty(ref _ledYellow, value, nameof(LedYellow));
    }

    /// <summary>
    /// CPU 使用率文本
    /// </summary>
    public string CpuUsageText
    {
        get => _cpuUsageText;
        set => SetProperty(ref _cpuUsageText, value, nameof(CpuUsageText));
    }

    /// <summary>
    /// CPU 型号名称文本
    /// </summary>
    public string CpuNameText
    {
        get => _cpuNameText;
        set => SetProperty(ref _cpuNameText, value, nameof(CpuNameText));
    }

    /// <summary>
    /// CPU 频率文本
    /// </summary>
    public string CpuFreqText
    {
        get => _cpuFreqText;
        set => SetProperty(ref _cpuFreqText, value, nameof(CpuFreqText));
    }

    /// <summary>
    /// CPU 温度文本
    /// </summary>
    public string CpuTempText
    {
        get => _cpuTempText;
        set => SetProperty(ref _cpuTempText, value, nameof(CpuTempText));
    }

    /// <summary>
    /// CPU 使用率百分比（0-100）
    /// </summary>
    public double CpuUsagePercent
    {
        get => _cpuUsagePercent;
        set => SetProperty(ref _cpuUsagePercent, value, nameof(CpuUsagePercent));
    }

    /// <summary>
    /// CPU 温度百分比（进度条用）
    /// </summary>
    public double CpuTempPercent
    {
        get => _cpuTempPercent;
        set => SetProperty(ref _cpuTempPercent, value, nameof(CpuTempPercent));
    }

    /// <summary>
    /// CPU 使用率文本颜色
    /// </summary>
    public Brush CpuUsageColor
    {
        get => _cpuUsageColor;
        set => SetProperty(ref _cpuUsageColor, value, nameof(CpuUsageColor));
    }

    /// <summary>
    /// CPU 温度文本颜色
    /// </summary>
    public Brush CpuTempColor
    {
        get => _cpuTempColor;
        set => SetProperty(ref _cpuTempColor, value, nameof(CpuTempColor));
    }

    /// <summary>
    /// CPU 使用率进度条颜色
    /// </summary>
    public Brush CpuUsageBarColor
    {
        get => _cpuUsageBarColor;
        set => SetProperty(ref _cpuUsageBarColor, value, nameof(CpuUsageBarColor));
    }

    /// <summary>
    /// CPU 温度进度条颜色
    /// </summary>
    public Brush CpuTempBarColor
    {
        get => _cpuTempBarColor;
        set => SetProperty(ref _cpuTempBarColor, value, nameof(CpuTempBarColor));
    }

    /// <summary>
    /// GPU 使用率文本
    /// </summary>
    public string GpuUsageText
    {
        get => _gpuUsageText;
        set => SetProperty(ref _gpuUsageText, value, nameof(GpuUsageText));
    }

    /// <summary>
    /// GPU 型号名称文本
    /// </summary>
    public string GpuNameText
    {
        get => _gpuNameText;
        set => SetProperty(ref _gpuNameText, value, nameof(GpuNameText));
    }

    /// <summary>
    /// GPU 频率文本
    /// </summary>
    public string GpuFreqText
    {
        get => _gpuFreqText;
        set => SetProperty(ref _gpuFreqText, value, nameof(GpuFreqText));
    }

    /// <summary>
    /// GPU 温度文本
    /// </summary>
    public string GpuTempText
    {
        get => _gpuTempText;
        set => SetProperty(ref _gpuTempText, value, nameof(GpuTempText));
    }

    /// <summary>
    /// GPU 使用率百分比（0-100）
    /// </summary>
    public double GpuUsagePercent
    {
        get => _gpuUsagePercent;
        set => SetProperty(ref _gpuUsagePercent, value, nameof(GpuUsagePercent));
    }

    /// <summary>
    /// GPU 温度百分比（进度条用）
    /// </summary>
    public double GpuTempPercent
    {
        get => _gpuTempPercent;
        set => SetProperty(ref _gpuTempPercent, value, nameof(GpuTempPercent));
    }

    /// <summary>
    /// GPU 使用率文本颜色
    /// </summary>
    public Brush GpuUsageColor
    {
        get => _gpuUsageColor;
        set => SetProperty(ref _gpuUsageColor, value, nameof(GpuUsageColor));
    }

    /// <summary>
    /// GPU 温度文本颜色
    /// </summary>
    public Brush GpuTempColor
    {
        get => _gpuTempColor;
        set => SetProperty(ref _gpuTempColor, value, nameof(GpuTempColor));
    }

    /// <summary>
    /// GPU 使用率进度条颜色
    /// </summary>
    public Brush GpuUsageBarColor
    {
        get => _gpuUsageBarColor;
        set => SetProperty(ref _gpuUsageBarColor, value, nameof(GpuUsageBarColor));
    }

    /// <summary>
    /// GPU 温度进度条颜色
    /// </summary>
    public Brush GpuTempBarColor
    {
        get => _gpuTempBarColor;
        set => SetProperty(ref _gpuTempBarColor, value, nameof(GpuTempBarColor));
    }

    /// <summary>
    /// 内存使用文本
    /// </summary>
    public string MemoryText
    {
        get => _memoryText;
        set => SetProperty(ref _memoryText, value, nameof(MemoryText));
    }

    /// <summary>
    /// 功耗文本（插电时为整机功耗，离电时为电池功率）
    /// </summary>
    public string BatteryText
    {
        get => _batteryText;
        set => SetProperty(ref _batteryText, value, nameof(BatteryText));
    }

    /// <summary>
    /// 内存/功耗卡片标题（插电时 RAM / PWR，离电时 RAM / BATT）
    /// </summary>
    public string PowerHeaderText
    {
        get => _powerHeaderText;
        set => SetProperty(ref _powerHeaderText, value, nameof(PowerHeaderText));
    }

    /// <summary>
    /// 功耗标签文本（插电时 功耗 · PWR，离电时 功耗 · BATT）
    /// </summary>
    public string PowerLabelText
    {
        get => _powerLabelText;
        set => SetProperty(ref _powerLabelText, value, nameof(PowerLabelText));
    }

    /// <summary>
    /// 右上角电源状态徽章文本
    /// </summary>
    public string PowerSourceBadgeText
    {
        get => _powerSourceBadgeText;
        set => SetProperty(ref _powerSourceBadgeText, value, nameof(PowerSourceBadgeText));
    }

    /// <summary>
    /// 右上角电源状态徽章文字颜色
    /// </summary>
    public Brush PowerSourceBadgeColor
    {
        get => _powerSourceBadgeColor;
        set => SetProperty(ref _powerSourceBadgeColor, value, nameof(PowerSourceBadgeColor));
    }

    /// <summary>
    /// 右上角电源状态徽章边框颜色
    /// </summary>
    public Brush PowerSourceBadgeBorderColor
    {
        get => _powerSourceBadgeBorderColor;
        set => SetProperty(ref _powerSourceBadgeBorderColor, value, nameof(PowerSourceBadgeBorderColor));
    }

    /// <summary>
    /// 内存使用百分比
    /// </summary>
    public double MemoryPercent
    {
        get => _memoryPercent;
        set => SetProperty(ref _memoryPercent, value, nameof(MemoryPercent));
    }

    /// <summary>
    /// 电池百分比
    /// </summary>
    public double BatteryPercent
    {
        get => _batteryPercent;
        set => SetProperty(ref _batteryPercent, value, nameof(BatteryPercent));
    }

    /// <summary>
    /// 内存文本颜色
    /// </summary>
    public Brush MemoryColor
    {
        get => _memoryColor;
        set => SetProperty(ref _memoryColor, value, nameof(MemoryColor));
    }

    /// <summary>
    /// 电池文本颜色
    /// </summary>
    public Brush BatteryColor
    {
        get => _batteryColor;
        set => SetProperty(ref _batteryColor, value, nameof(BatteryColor));
    }

    /// <summary>
    /// 内存进度条颜色
    /// </summary>
    public Brush MemoryBarColor
    {
        get => _memoryBarColor;
        set => SetProperty(ref _memoryBarColor, value, nameof(MemoryBarColor));
    }

    /// <summary>
    /// 电池进度条颜色
    /// </summary>
    public Brush BatteryBarColor
    {
        get => _batteryBarColor;
        set => SetProperty(ref _batteryBarColor, value, nameof(BatteryBarColor));
    }

    /// <summary>
    /// 磁盘读取速度文本
    /// </summary>
    public string DiskReadText
    {
        get => _diskReadText;
        set => SetProperty(ref _diskReadText, value, nameof(DiskReadText));
    }

    /// <summary>
    /// 磁盘写入速度文本
    /// </summary>
    public string DiskWriteText
    {
        get => _diskWriteText;
        set => SetProperty(ref _diskWriteText, value, nameof(DiskWriteText));
    }

    /// <summary>
    /// 网络上传速度文本
    /// </summary>
    public string NetUpText
    {
        get => _netUpText;
        set => SetProperty(ref _netUpText, value, nameof(NetUpText));
    }

    /// <summary>
    /// 网络下载速度文本
    /// </summary>
    public string NetDownText
    {
        get => _netDownText;
        set => SetProperty(ref _netDownText, value, nameof(NetDownText));
    }

    /// <summary>
    /// 当前 Agent 来源是否为 Antigravity
    /// </summary>
    public bool IsAntigravitySource
    {
        get => _isAntigravitySource;
        set => SetProperty(ref _isAntigravitySource, value, nameof(IsAntigravitySource));
    }

    /// <summary>
    /// 当前 Agent 来源显示名称
    /// </summary>
    public string AgentSourceDisplayName
    {
        get => _agentSourceDisplayName;
        set => SetProperty(ref _agentSourceDisplayName, value, nameof(AgentSourceDisplayName));
    }

    /// <summary>主题主强调色（用于发光效果绑定）</summary>
    public Color AccentCyanColor
    {
        get => _accentCyanColor;
        set => SetProperty(ref _accentCyanColor, value, nameof(AccentCyanColor));
    }

    /// <summary>主题次强调色（用于发光效果绑定）</summary>
    public Color AccentVioletColor
    {
        get => _accentVioletColor;
        set => SetProperty(ref _accentVioletColor, value, nameof(AccentVioletColor));
    }

    /// <summary>主题第三强调色（用于发光效果绑定）</summary>
    public Color AccentSkyColor
    {
        get => _accentSkyColor;
        set => SetProperty(ref _accentSkyColor, value, nameof(AccentSkyColor));
    }

    /// <summary>主题健康色（用于发光效果绑定）</summary>
    public Color HealthyColor
    {
        get => _healthyColor;
        set => SetProperty(ref _healthyColor, value, nameof(HealthyColor));
    }

    /// <summary>主题警告色（用于发光效果绑定）</summary>
    public Color WarningColor
    {
        get => _warningColor;
        set => SetProperty(ref _warningColor, value, nameof(WarningColor));
    }

    /// <summary>主题网络下载色（用于发光效果绑定）</summary>
    public Color NetDownColor
    {
        get => _netDownColor;
        set => SetProperty(ref _netDownColor, value, nameof(NetDownColor));
    }

    /// <summary>卡片标题发光强度</summary>
    public double TitleGlowOpacity
    {
        get => _titleGlowOpacity;
        set => SetProperty(ref _titleGlowOpacity, value, nameof(TitleGlowOpacity));
    }

    /// <summary>指标数值发光强度</summary>
    public double MetricGlowOpacity
    {
        get => _metricGlowOpacity;
        set => SetProperty(ref _metricGlowOpacity, value, nameof(MetricGlowOpacity));
    }

    /// <summary>徽章发光强度</summary>
    public double BadgeGlowOpacity
    {
        get => _badgeGlowOpacity;
        set => SetProperty(ref _badgeGlowOpacity, value, nameof(BadgeGlowOpacity));
    }

    /// <summary>子卡片数值发光强度</summary>
    public double SubMetricGlowOpacity
    {
        get => _subMetricGlowOpacity;
        set => SetProperty(ref _subMetricGlowOpacity, value, nameof(SubMetricGlowOpacity));
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        ThemeService.ThemeChanged -= OnThemeChanged;
        _antigravityPostInvocationTimer?.Stop();
        _antigravityPostInvocationTimer = null;
        _antigravityWatchTimer?.Stop();
        _antigravityWatchTimer = null;
        _ledIdleTimer?.Stop();
        _ledIdleTimer = null;
    }
}