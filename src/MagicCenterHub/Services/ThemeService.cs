using MagicCenterHub.Models;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;

namespace MagicCenterHub.Services;

/// <summary>
/// 管理统一的外观主题与配色切换（以 Cyberpunk Glass 为默认主题，所有主题共享同一套玻璃卡片布局与视觉元素）
/// </summary>
public static class ThemeService
{
    /// <summary>
    /// 默认赛博朋克玻璃主题标识
    /// </summary>
    public const string CyberpunkGlassThemeId = "CyberpunkGlass";

    /// <summary>
    /// 跟随系统主题标识
    /// </summary>
    public const string SystemThemeId = "System";

    /// <summary>
    /// 浅色主题标识
    /// </summary>
    public const string LightThemeId = "Light";

    /// <summary>
    /// 默认深色主题标识
    /// </summary>
    public const string DefaultDarkThemeId = "DefaultDark";

    private static readonly ThemePalette CyberpunkGlassPalette = CreatePalette(
        isDark: true,
        windowSurface: "#070B18", panelSurface: "#111932", panelSurfaceAlt: "#101933", panelBorder: "#384B6E",
        textPrimary: "#F8FAFC", textSecondary: "#B2C2D8", textMuted: "#8FA3BE", trackSurface: "#050914",
        accent: "#00E5FF", accentSecondary: "#C084FC", accentTertiary: "#38BDF8", accentWarm: "#FBBF24",
        accentHover: "#5CEEFF", onAccent: "#04131B",
        healthy: "#22F5A8", warning: "#FFC845", critical: "#FF4D79", netDown: "#38BDF8",
        settingsCanvas: "#080B18", settingsSurface: "#10172C", settingsLine: "#2D3B55",
        settingsInputLine: "#3E7DD3FC", settingsHover: "#1B2742", settingsSelected: "#123447", link: "#38BDF8",
        bloomPrimary: "#00E5FF", bloomSecondary: "#8B5CF6", bloomTertiary: "#EC4899",
        scanlineAlpha: 0x0C, glowScale: 1.0);

    private static readonly ThemePalette LightPalette = CreatePalette(
        isDark: false,
        windowSurface: "#EEF2F6", panelSurface: "#FFFFFF", panelSurfaceAlt: "#F6F8FB", panelBorder: "#D0D9E2",
        textPrimary: "#1A222C", textSecondary: "#52606E", textMuted: "#6B7A8A", trackSurface: "#DCE3EB",
        accent: "#0E8A8A", accentSecondary: "#7C3AED", accentTertiary: "#0284C7", accentWarm: "#D97706",
        accentHover: "#0B7272", onAccent: "#FFFFFF",
        healthy: "#1F8A4C", warning: "#C77700", critical: "#CC2E43", netDown: "#0284C7",
        settingsCanvas: "#F3F6F9", settingsSurface: "#FFFFFF", settingsLine: "#D8E0E8",
        settingsInputLine: "#B8C4D0", settingsHover: "#EAF0F5", settingsSelected: "#DDF2F2", link: "#0969DA",
        bloomPrimary: "#0E8A8A", bloomSecondary: "#7C3AED", bloomTertiary: "#0284C7",
        scanlineAlpha: 0x00, glowScale: 0.0);

    private static readonly ThemePalette DefaultDarkPalette = CreatePalette(
        isDark: true,
        windowSurface: "#171A20", panelSurface: "#20242C", panelSurfaceAlt: "#272C35", panelBorder: "#38424D",
        textPrimary: "#F2F5F7", textSecondary: "#A9B4BF", textMuted: "#7E8D9B", trackSurface: "#303740",
        accent: "#7DD4D4", accentSecondary: "#A78BFA", accentTertiary: "#50D0C0", accentWarm: "#F0A840",
        accentHover: "#9AE8E1", onAccent: "#102727",
        healthy: "#6FCF6F", warning: "#F0A840", critical: "#E04050", netDown: "#50D0C0",
        settingsCanvas: "#13161A", settingsSurface: "#1C2128", settingsLine: "#343D49",
        settingsInputLine: "#4C5867", settingsHover: "#29323D", settingsSelected: "#253E40", link: "#78C4FF",
        bloomPrimary: "#7DD4D4", bloomSecondary: "#7C6AE6", bloomTertiary: "#50D0C0",
        scanlineAlpha: 0x07, glowScale: 0.75);

    private static readonly IReadOnlyList<ThemeOption> OptionList = BuildOptions();
    private static readonly Dictionary<string, ThemeOption> OptionMap = BuildOptionMap(OptionList);

    private static string _currentThemeId = CyberpunkGlassThemeId;
    private static ThemePalette _currentPalette = CyberpunkGlassPalette;
    private static bool _trackingSystemTheme;

    /// <summary>
    /// 主题应用完成后触发
    /// </summary>
    public static event Action<ThemePalette>? ThemeChanged;

    /// <summary>
    /// 所有内置外观主题选项
    /// </summary>
    public static IReadOnlyList<ThemeOption> Options => OptionList;

    /// <summary>
    /// 当前生效色板
    /// </summary>
    public static ThemePalette CurrentPalette => _currentPalette;

    /// <summary>
    /// 应用指定外观主题
    /// </summary>
    public static void Apply(string? themeId)
    {
        _currentThemeId = NormalizeThemeId(themeId);
        ThemePalette palette = ResolvePalette(_currentThemeId);
        ApplyPalette(palette);
    }

    /// <summary>
    /// 规范化主题标识
    /// </summary>
    public static string NormalizeThemeId(string? themeId)
    {
        if (!string.IsNullOrWhiteSpace(themeId) && OptionMap.TryGetValue(themeId, out ThemeOption? option))
            return option.Id;

        return CyberpunkGlassThemeId;
    }

    /// <summary>
    /// 获取指定主题标识对应的实际色板
    /// </summary>
    public static ThemePalette ResolvePalette(string? themeId)
    {
        string normalized = NormalizeThemeId(themeId);
        if (normalized == SystemThemeId)
        {
            return IsSystemDarkMode()
                ? CyberpunkGlassPalette
                : LightPalette;
        }

        return OptionMap[normalized].Palette;
    }

    /// <summary>
    /// 开始监听 Windows 系统深浅色切换
    /// </summary>
    public static void StartSystemThemeTracking()
    {
        if (_trackingSystemTheme)
            return;

        _trackingSystemTheme = true;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    /// <summary>
    /// 停止监听 Windows 系统深浅色切换
    /// </summary>
    public static void StopSystemThemeTracking()
    {
        if (!_trackingSystemTheme)
            return;

        _trackingSystemTheme = false;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    /// <summary>
    /// 检测 Windows 应用主题是否为深色模式
    /// </summary>
    public static bool IsSystemDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? value = key?.GetValue("AppsUseLightTheme");

            return value is int intValue && intValue == 0;
        }
        catch
        {
            return true;
        }
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_currentThemeId != SystemThemeId)
            return;

        Application? app = Application.Current;
        if (app == null)
            return;

        _ = app.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_currentThemeId == SystemThemeId)
                Apply(_currentThemeId);
        }));
    }

    private static void ApplyPalette(ThemePalette palette)
    {
        _currentPalette = palette;
        ResourceDictionary? resources = Application.Current?.Resources;
        if (resources != null)
        {
            bool dark = palette.IsDark;
            Color white = Colors.White;
            Color black = Colors.Black;

            // Core semantic brushes (shared)
            SetBrush(resources, "WindowSurface", palette.WindowSurface);
            SetBrush(resources, "PanelSurface", palette.PanelSurface);
            SetBrush(resources, "PanelSurfaceAlt", palette.PanelSurfaceAlt);
            SetBrush(resources, "PanelBorder", palette.PanelBorder);
            SetBrush(resources, "TextPrimary", palette.TextPrimary);
            SetBrush(resources, "TextSecondary", palette.TextSecondary);
            SetBrush(resources, "TextMuted", palette.TextMuted);
            SetBrush(resources, "TrackSurface", WithAlpha(palette.TrackSurface, dark ? (byte)0x88 : (byte)0xFF));
            SetBrush(resources, "Accent", palette.Accent);
            SetBrush(resources, "AccentCyan", palette.Accent);
            SetBrush(resources, "AccentViolet", palette.AccentSecondary);
            SetBrush(resources, "AccentSky", palette.AccentTertiary);
            SetBrush(resources, "AccentAmber", palette.AccentWarm);
            SetBrush(resources, "Healthy", palette.Healthy);
            SetBrush(resources, "Warning", palette.Warning);
            SetBrush(resources, "Critical", palette.Critical);
            SetBrush(resources, "NetDownBrush", palette.NetDown);

            // Main window layered glass & ambient brushes
            Color winMid = Blend(palette.WindowSurface, palette.BloomSecondary, dark ? 0.08 : 0.03);
            Color winEnd = Blend(palette.WindowSurface, palette.BloomTertiary, dark ? 0.09 : 0.04);
            resources["WindowGlassBg"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.WindowSurface, 0xFF), 0),
                (WithAlpha(winMid, 0xFF), 0.52),
                (WithAlpha(winEnd, 0xFF), 1));

            resources["WindowOuterBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.Accent, dark ? (byte)0x88 : (byte)0x66), 0),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x55 : (byte)0x44), 0.48),
                (WithAlpha(palette.BloomTertiary, dark ? (byte)0x66 : (byte)0x44), 1));

            resources["PanelGlassBg"] = CreateLinear(new Point(0, 0), new Point(0, 1),
                (WithAlpha(palette.PanelSurface, dark ? (byte)0xB2 : (byte)0xE8), 0),
                (WithAlpha(palette.PanelSurface, dark ? (byte)0x88 : (byte)0xDA), 0.55),
                (WithAlpha(Blend(palette.PanelSurface, palette.BloomSecondary, dark ? 0.09 : 0.03), dark ? (byte)0x96 : (byte)0xE0), 1));

            resources["PanelGlassSubBg"] = CreateLinear(new Point(0, 0), new Point(0, 1),
                (WithAlpha(palette.PanelSurfaceAlt, dark ? (byte)0xAE : (byte)0xEA), 0),
                (WithAlpha(palette.PanelSurfaceAlt, dark ? (byte)0x8A : (byte)0xDC), 1));

            resources["LedRailGlassBg"] = CreateLinear(new Point(0, 0), new Point(0, 1),
                (WithAlpha(palette.PanelSurface, dark ? (byte)0xAA : (byte)0xE6), 0),
                (WithAlpha(palette.WindowSurface, dark ? (byte)0x8C : (byte)0xD8), 1));

            // Card borders with subtle specular gradients
            Color neutralEdge = dark ? WithAlpha(white, 0x2A) : WithAlpha(palette.PanelBorder, 0xCC);
            resources["CyanCardBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.Accent, dark ? (byte)0x68 : (byte)0x7A), 0),
                (neutralEdge, 0.35),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x32 : (byte)0x48), 1));

            resources["VioletCardBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x68 : (byte)0x7A), 0),
                (neutralEdge, 0.35),
                (WithAlpha(palette.BloomTertiary, dark ? (byte)0x32 : (byte)0x48), 1));

            resources["AmberCardBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.AccentTertiary, dark ? (byte)0x62 : (byte)0x7A), 0),
                (neutralEdge, 0.35),
                (WithAlpha(palette.AccentWarm, dark ? (byte)0x3E : (byte)0x55), 1));

            resources["SubCardBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.Accent, dark ? (byte)0x50 : (byte)0x66), 0),
                (neutralEdge, 0.4),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x32 : (byte)0x44), 1));

            // Specular top highlights
            resources["TopSpecularLine"] = CreateLinear(new Point(0, 0), new Point(1, 0),
                (WithAlpha(white, 0x00), 0),
                (WithAlpha(palette.Accent, dark ? (byte)0x55 : (byte)0x40), 0.25),
                (WithAlpha(white, dark ? (byte)0x66 : (byte)0x88), 0.5),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x44 : (byte)0x35), 0.78),
                (WithAlpha(white, 0x00), 1));

            resources["CardSpecularCyan"] = CreateLinear(new Point(0, 0), new Point(1, 0),
                (WithAlpha(palette.Accent, 0x00), 0),
                (WithAlpha(palette.Accent, dark ? (byte)0x78 : (byte)0x66), 0.22),
                (WithAlpha(white, dark ? (byte)0x40 : (byte)0x55), 0.55),
                (WithAlpha(palette.Accent, 0x00), 1));

            resources["CardSpecularViolet"] = CreateLinear(new Point(0, 0), new Point(1, 0),
                (WithAlpha(palette.AccentSecondary, 0x00), 0),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x78 : (byte)0x66), 0.22),
                (WithAlpha(white, dark ? (byte)0x40 : (byte)0x55), 0.55),
                (WithAlpha(palette.BloomTertiary, 0x00), 1));

            resources["CardSpecularAmber"] = CreateLinear(new Point(0, 0), new Point(1, 0),
                (WithAlpha(palette.AccentTertiary, 0x00), 0),
                (WithAlpha(palette.AccentTertiary, dark ? (byte)0x70 : (byte)0x60), 0.22),
                (WithAlpha(palette.AccentWarm, dark ? (byte)0x44 : (byte)0x48), 0.65),
                (WithAlpha(palette.AccentWarm, 0x00), 1));

            // Ambient light blooms
            resources["BloomCyan"] = CreateRadial(new Point(0.14, 0.12), 0.34, 0.85,
                (WithAlpha(palette.BloomPrimary, dark ? (byte)0x34 : (byte)0x16), 0),
                (WithAlpha(palette.BloomPrimary, dark ? (byte)0x14 : (byte)0x08), 0.45),
                (WithAlpha(palette.BloomPrimary, 0x00), 1));

            resources["BloomViolet"] = CreateRadial(new Point(0.58, 0.88), 0.38, 0.92,
                (WithAlpha(palette.BloomSecondary, dark ? (byte)0x34 : (byte)0x12), 0),
                (WithAlpha(palette.BloomSecondary, dark ? (byte)0x14 : (byte)0x06), 0.5),
                (WithAlpha(palette.BloomSecondary, 0x00), 1));

            resources["BloomMagenta"] = CreateRadial(new Point(0.94, 0.18), 0.28, 0.82,
                (WithAlpha(palette.BloomTertiary, dark ? (byte)0x26 : (byte)0x10), 0),
                (WithAlpha(palette.BloomTertiary, dark ? (byte)0x0C : (byte)0x04), 0.48),
                (WithAlpha(palette.BloomTertiary, 0x00), 1));

            // Scanline overlay & segmented progress bar cutlines
            resources["ScanlineBrush"] = CreateTileBrush(4, 4, "M0,0 L4,0 L4,1 L0,1 Z",
                WithAlpha(dark ? white : black, palette.ScanlineAlpha));
            resources["BarSegmentMask"] = CreateTileBrush(12, 12, "M9.5,0 L12,0 L12,12 L9.5,12 Z",
                WithAlpha(palette.WindowSurface, dark ? (byte)0xB8 : (byte)0x90));

            // Reticles, icon chips, badges, dividers
            SetBrush(resources, "ReticlePrimary", WithAlpha(palette.Accent, dark ? (byte)0xAA : (byte)0x88));
            SetBrush(resources, "ReticleSecondary", WithAlpha(palette.AccentSecondary, dark ? (byte)0x88 : (byte)0x77));
            SetBrush(resources, "ReticleTertiary", WithAlpha(palette.BloomTertiary, dark ? (byte)0x88 : (byte)0x77));
            SetBrush(resources, "ReticleTertiaryWarm", WithAlpha(palette.AccentWarm, dark ? (byte)0x88 : (byte)0x77));
            SetBrush(resources, "ReticleAccentSky", WithAlpha(palette.AccentTertiary, dark ? (byte)0x88 : (byte)0x77));

            SetBrush(resources, "IconChipCyanBg", WithAlpha(palette.Accent, dark ? (byte)0x22 : (byte)0x1C));
            SetBrush(resources, "IconChipCyanBorder", WithAlpha(palette.Accent, dark ? (byte)0x52 : (byte)0x4D));
            SetBrush(resources, "IconChipVioletBg", WithAlpha(palette.AccentSecondary, dark ? (byte)0x22 : (byte)0x1C));
            SetBrush(resources, "IconChipVioletBorder", WithAlpha(palette.AccentSecondary, dark ? (byte)0x52 : (byte)0x4D));
            SetBrush(resources, "IconChipSkyBg", WithAlpha(palette.AccentTertiary, dark ? (byte)0x22 : (byte)0x1C));
            SetBrush(resources, "IconChipSkyBorder", WithAlpha(palette.AccentTertiary, dark ? (byte)0x52 : (byte)0x4D));
            SetBrush(resources, "IconChipHealthyBg", WithAlpha(palette.Healthy, dark ? (byte)0x22 : (byte)0x1C));
            SetBrush(resources, "IconChipHealthyBorder", WithAlpha(palette.Healthy, dark ? (byte)0x48 : (byte)0x45));

            SetBrush(resources, "BadgeBg", WithAlpha(dark ? palette.WindowSurface : palette.PanelSurfaceAlt, dark ? (byte)0x66 : (byte)0xCC));
            SetBrush(resources, "BadgeBorder", WithAlpha(dark ? white : palette.PanelBorder, dark ? (byte)0x38 : (byte)0xAA));
            SetBrush(resources, "BadgeCpuBorder", WithAlpha(palette.Accent, dark ? (byte)0x44 : (byte)0x55));
            SetBrush(resources, "BadgeGpuBorder", WithAlpha(palette.AccentSecondary, dark ? (byte)0x44 : (byte)0x55));
            SetBrush(resources, "CardDivider", WithAlpha(dark ? white : palette.PanelBorder, dark ? (byte)0x22 : (byte)0x88));
            SetBrush(resources, "ProgressBorder", WithAlpha(dark ? white : palette.PanelBorder, dark ? (byte)0x2A : (byte)0x99));
            SetBrush(resources, "BarTopGlint", WithAlpha(white, dark ? (byte)0x4E : (byte)0x60));
            SetBrush(resources, "BarRightTip", WithAlpha(white, dark ? (byte)0xD8 : (byte)0x80));

            // Keep agent badge dark-tinted even on Light theme so the white Antigravity wordmark stays crisp
            SetBrush(resources, "AgentBadgeBg", dark
                ? WithAlpha(palette.WindowSurface, 0x7A)
                : Color.FromRgb(0x1E, 0x26, 0x33));
            SetBrush(resources, "AgentBadgeBorder", dark
                ? WithAlpha(white, 0x2E)
                : Color.FromArgb(0x44, 0x00, 0x00, 0x00));
            SetBrush(resources, "AgentBadgeText", Color.FromRgb(0xE8, 0xEE, 0xF8));

            // Settings window resources (legacy + cyberpunk glass keys)
            SetBrush(resources, "SettingsCanvas", palette.SettingsCanvas);
            SetBrush(resources, "SettingsSurface", palette.SettingsSurface);
            SetBrush(resources, "SettingsLine", WithAlpha(dark ? white : palette.SettingsLine, dark ? (byte)0x2C : (byte)0xFF));
            SetBrush(resources, "SettingsInputLine", palette.SettingsInputLine);
            SetBrush(resources, "SettingsText", palette.TextPrimary);
            SetBrush(resources, "SettingsMuted", palette.TextSecondary);
            SetBrush(resources, "SettingsAccent", palette.Accent);
            SetBrush(resources, "SettingsAccentHover", palette.AccentHover);
            SetBrush(resources, "SettingsAccentViolet", palette.AccentSecondary);
            SetBrush(resources, "SettingsSelected", WithAlpha(palette.Accent, dark ? (byte)0x2C : (byte)0x22));
            SetBrush(resources, "SettingsSelectedBorder", WithAlpha(palette.Accent, dark ? (byte)0x4D : (byte)0x66));
            SetBrush(resources, "SettingsHover", WithAlpha(dark ? white : palette.SettingsHover, dark ? (byte)0x1F : (byte)0xFF));
            SetBrush(resources, "SettingsSuccess", palette.Healthy);
            SetBrush(resources, "SettingsError", palette.Critical);
            SetBrush(resources, "SettingsNotice", palette.Warning);
            SetBrush(resources, "SettingsOnAccent", palette.OnAccent);
            SetBrush(resources, "SettingsLink", palette.Link);
            SetBrush(resources, "SettingsDeclarationBadgeSurface", palette.DeclarationBadgeSurface);

            Color sMid = Blend(palette.SettingsCanvas, palette.BloomSecondary, dark ? 0.06 : 0.02);
            Color sEnd = Blend(palette.SettingsCanvas, palette.BloomTertiary, dark ? 0.07 : 0.03);
            resources["SettingsCanvasGradient"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.SettingsCanvas, 0xFF), 0),
                (WithAlpha(sMid, 0xFF), 0.52),
                (WithAlpha(sEnd, 0xFF), 1));

            resources["SettingsWindowBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.Accent, dark ? (byte)0x88 : (byte)0x66), 0),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x55 : (byte)0x40), 0.5),
                (WithAlpha(palette.BloomTertiary, dark ? (byte)0x66 : (byte)0x44), 1));

            resources["SettingsChromeGlass"] = CreateLinear(new Point(0, 0), new Point(1, 0),
                (WithAlpha(palette.SettingsSurface, dark ? (byte)0xCC : (byte)0xF0), 0),
                (WithAlpha(Blend(palette.SettingsSurface, palette.BloomSecondary, dark ? 0.06 : 0.02), dark ? (byte)0xC4 : (byte)0xEC), 1));

            resources["SettingsSidebarGlass"] = CreateLinear(new Point(0, 0), new Point(0, 1),
                (WithAlpha(palette.SettingsSurface, dark ? (byte)0xAA : (byte)0xEC), 0),
                (WithAlpha(Blend(palette.SettingsSurface, palette.BloomSecondary, dark ? 0.06 : 0.02), dark ? (byte)0x98 : (byte)0xE4), 1));

            resources["SettingsCardGlass"] = CreateLinear(new Point(0, 0), new Point(0, 1),
                (WithAlpha(palette.SettingsSurface, dark ? (byte)0xA4 : (byte)0xF2), 0),
                (WithAlpha(Blend(palette.SettingsSurface, palette.SettingsCanvas, dark ? 0.35 : 0.15), dark ? (byte)0x86 : (byte)0xEC), 1));

            resources["SettingsCardBorder"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.Accent, dark ? (byte)0x52 : (byte)0x55), 0),
                (WithAlpha(dark ? white : palette.SettingsLine, dark ? (byte)0x22 : (byte)0xCC), 0.38),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x30 : (byte)0x3D), 1));

            resources["SettingsSpecularTop"] = CreateLinear(new Point(0, 0), new Point(1, 0),
                (WithAlpha(palette.Accent, 0x00), 0),
                (WithAlpha(palette.Accent, dark ? (byte)0x66 : (byte)0x48), 0.22),
                (WithAlpha(white, dark ? (byte)0x44 : (byte)0x66), 0.52),
                (WithAlpha(palette.AccentSecondary, dark ? (byte)0x44 : (byte)0x36), 0.82),
                (WithAlpha(palette.BloomTertiary, 0x00), 1));

            resources["SettingsPrimaryBtnFill"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.Accent, 0xFF), 0),
                (WithAlpha(palette.AccentTertiary, 0xFF), 1));

            resources["SettingsPrimaryBtnHover"] = CreateLinear(new Point(0, 0), new Point(1, 1),
                (WithAlpha(palette.AccentHover, 0xFF), 0),
                (WithAlpha(Blend(palette.AccentTertiary, white, 0.22), 0xFF), 1));

            SetBrush(resources, "SettingsPrimaryBtnBorder", WithAlpha(dark ? white : palette.AccentHover, dark ? (byte)0x66 : (byte)0xCC));
            SetBrush(resources, "SettingsPrimaryBtnHoverBorder", dark ? white : palette.AccentHover);

            resources["SettingsBloomCyan"] = CreateRadial(new Point(0.08, 0.06), 0.46, 0.5,
                (WithAlpha(palette.BloomPrimary, dark ? (byte)0x2B : (byte)0x14), 0),
                (WithAlpha(palette.BloomPrimary, dark ? (byte)0x10 : (byte)0x06), 0.5),
                (WithAlpha(palette.BloomPrimary, 0x00), 1));

            resources["SettingsBloomViolet"] = CreateRadial(new Point(0.88, 0.82), 0.55, 0.55,
                (WithAlpha(palette.BloomSecondary, dark ? (byte)0x2D : (byte)0x10), 0),
                (WithAlpha(palette.BloomSecondary, dark ? (byte)0x12 : (byte)0x05), 0.52),
                (WithAlpha(palette.BloomSecondary, 0x00), 1));

            resources["SettingsBloomMagenta"] = CreateRadial(new Point(0.92, 0.12), 0.38, 0.4,
                (WithAlpha(palette.BloomTertiary, dark ? (byte)0x1C : (byte)0x0C), 0),
                (WithAlpha(palette.BloomTertiary, 0x00), 1));

            resources["SettingsScanlines"] = CreateTileBrush(4, 4, "M0,0 L4,0 L4,1 L0,1 Z",
                WithAlpha(dark ? white : black, (byte)(palette.ScanlineAlpha * 2 / 3)));

            SetBrush(resources, "SettingsInputFill", dark ? WithAlpha(palette.SettingsCanvas, 0x8A) : WithAlpha(white, 0xEE));
            SetBrush(resources, "SettingsInputFocusFill", dark ? WithAlpha(Blend(palette.SettingsSurface, palette.Accent, 0.06), 0xB8) : white);
            SetBrush(resources, "SettingsPopupFill", dark ? WithAlpha(palette.SettingsSurface, 0xF5) : white);
            SetBrush(resources, "SettingsButtonFill", dark ? WithAlpha(palette.SettingsSurface, 0x92) : WithAlpha(white, 0xE8));
            SetBrush(resources, "SettingsButtonHoverFill", WithAlpha(palette.Accent, dark ? (byte)0x30 : (byte)0x1E));
            SetBrush(resources, "SettingsLedButtonFill", dark ? WithAlpha(palette.SettingsCanvas, 0x7A) : WithAlpha(palette.SettingsHover, 0xB0));
            SetBrush(resources, "SettingsLedButtonBorder", WithAlpha(dark ? white : palette.SettingsLine, dark ? (byte)0x2C : (byte)0xFF));
            SetBrush(resources, "SettingsChipBg", WithAlpha(palette.Accent, dark ? (byte)0x24 : (byte)0x1A));
            SetBrush(resources, "SettingsChipBorder", WithAlpha(palette.Accent, dark ? (byte)0x5E : (byte)0x55));
            SetBrush(resources, "SettingsBadgeVioletBg", WithAlpha(palette.AccentSecondary, dark ? (byte)0x24 : (byte)0x18));
            SetBrush(resources, "SettingsBadgeVioletBorder", WithAlpha(palette.AccentSecondary, dark ? (byte)0x52 : (byte)0x4D));
            SetBrush(resources, "SettingsSwitchTrack", dark ? WithAlpha(palette.SettingsCanvas, 0x80) : palette.SettingsHover);
            SetBrush(resources, "SettingsThumbBg", palette.TextSecondary);
            SetBrush(resources, "SettingsPresetItemBg", dark ? WithAlpha(palette.SettingsCanvas, 0x7A) : WithAlpha(palette.SettingsCanvas, 0xCC));
            SetBrush(resources, "SettingsPresetItemBorder", WithAlpha(dark ? white : palette.SettingsLine, dark ? (byte)0x26 : (byte)0xCC));
            SetBrush(resources, "SettingsPresetItemHoverBorder", WithAlpha(palette.Accent, dark ? (byte)0x55 : (byte)0x88));
            SetBrush(resources, "SettingsRowDivider", WithAlpha(dark ? white : palette.SettingsLine, dark ? (byte)0x20 : (byte)0xCC));
            SetBrush(resources, "SettingsScrollbarThumb", WithAlpha(palette.AccentTertiary, dark ? (byte)0x40 : (byte)0x55));
            SetBrush(resources, "SettingsCloseHoverBg", WithAlpha(palette.Critical, 0x38));
            SetBrush(resources, "SettingsCloseHoverBorder", WithAlpha(palette.Critical, 0x88));
            SetBrush(resources, "SettingsCloseHoverFg", dark ? Color.FromRgb(0xFF, 0xB3, 0xC6) : palette.Critical);

            // Tray menu resources
            SetBrush(resources, "TrayMenuSurface", dark ? WithAlpha(palette.SettingsSurface, 0xF5) : palette.SettingsSurface);
            SetBrush(resources, "TrayMenuBorder", WithAlpha(palette.SettingsLine, 0xFF));
            SetBrush(resources, "TrayMenuHover", palette.SettingsHover);
            SetBrush(resources, "TrayMenuSeparator", WithAlpha(dark ? white : palette.SettingsLine, dark ? (byte)0x24 : (byte)0xFF));
            SetBrush(resources, "TrayMenuText", palette.TextPrimary);
            SetBrush(resources, "TrayMenuMuted", palette.TextSecondary);
        }

        ThemeChanged?.Invoke(palette);
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        resources[key] = brush;
    }

    private static LinearGradientBrush CreateLinear(Point start, Point end, params (Color Color, double Offset)[] stops)
    {
        LinearGradientBrush brush = new() { StartPoint = start, EndPoint = end };
        foreach ((Color color, double offset) in stops)
            brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }

    private static RadialGradientBrush CreateRadial(Point center, double radiusX, double radiusY, params (Color Color, double Offset)[] stops)
    {
        RadialGradientBrush brush = new()
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = radiusX,
            RadiusY = radiusY
        };
        foreach ((Color color, double offset) in stops)
            brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }

    private static DrawingBrush CreateTileBrush(double width, double height, string pathData, Color color)
    {
        SolidColorBrush fill = new(color);
        fill.Freeze();
        GeometryDrawing drawing = new(fill, null, Geometry.Parse(pathData));
        drawing.Freeze();
        DrawingBrush brush = new(drawing)
        {
            TileMode = TileMode.Tile,
            Viewbox = new Rect(0, 0, width, height),
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, width, height),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private static Color WithAlpha(Color color, byte alpha)
    {
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private static Color Blend(Color a, Color b, double ratio)
    {
        double t = Math.Clamp(ratio, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static Dictionary<string, ThemeOption> BuildOptionMap(IReadOnlyList<ThemeOption> options)
    {
        Dictionary<string, ThemeOption> map = new(options.Count, StringComparer.OrdinalIgnoreCase);
        foreach (ThemeOption option in options)
            map[option.Id] = option;

        return map;
    }

    private static Color Parse(string hex)
    {
        return (Color)ColorConverter.ConvertFromString(hex);
    }

    private static ThemePalette CreatePalette(
        bool isDark,
        string windowSurface,
        string panelSurface,
        string panelSurfaceAlt,
        string panelBorder,
        string textPrimary,
        string textSecondary,
        string textMuted,
        string trackSurface,
        string accent,
        string accentSecondary,
        string accentTertiary,
        string accentWarm,
        string accentHover,
        string onAccent,
        string healthy,
        string warning,
        string critical,
        string netDown,
        string settingsCanvas,
        string settingsSurface,
        string settingsLine,
        string settingsInputLine,
        string settingsHover,
        string settingsSelected,
        string link,
        string bloomPrimary,
        string bloomSecondary,
        string bloomTertiary,
        byte scanlineAlpha = 0x08,
        double glowScale = 0.72)
    {
        return new ThemePalette
        {
            IsDark = isDark,
            WindowSurface = Parse(windowSurface),
            PanelSurface = Parse(panelSurface),
            PanelSurfaceAlt = Parse(panelSurfaceAlt),
            PanelBorder = Parse(panelBorder),
            TextPrimary = Parse(textPrimary),
            TextSecondary = Parse(textSecondary),
            TextMuted = Parse(textMuted),
            TrackSurface = Parse(trackSurface),
            Accent = Parse(accent),
            AccentSecondary = Parse(accentSecondary),
            AccentTertiary = Parse(accentTertiary),
            AccentWarm = Parse(accentWarm),
            AccentHover = Parse(accentHover),
            OnAccent = Parse(onAccent),
            Healthy = Parse(healthy),
            Warning = Parse(warning),
            Critical = Parse(critical),
            NetDown = Parse(netDown),
            SettingsCanvas = Parse(settingsCanvas),
            SettingsSurface = Parse(settingsSurface),
            SettingsLine = Parse(settingsLine),
            SettingsInputLine = Parse(settingsInputLine),
            SettingsHover = Parse(settingsHover),
            SettingsSelected = Parse(settingsSelected),
            Link = Parse(link),
            DeclarationBadgeSurface = isDark
                ? Colors.Transparent
                : Parse("#232A34"),
            BloomPrimary = Parse(bloomPrimary),
            BloomSecondary = Parse(bloomSecondary),
            BloomTertiary = Parse(bloomTertiary),
            ScanlineAlpha = scanlineAlpha,
            GlowScale = glowScale
        };
    }

    private static IReadOnlyList<ThemeOption> BuildOptions()
    {
        return new List<ThemeOption>(15)
        {
            new()
            {
                Id = CyberpunkGlassThemeId,
                DisplayName = "Cyberpunk Glass (默认)",
                Palette = CyberpunkGlassPalette
            },
            new()
            {
                Id = SystemThemeId,
                DisplayName = "跟随系统",
                IsFollowSystem = true,
                Palette = CyberpunkGlassPalette
            },
            new()
            {
                Id = LightThemeId,
                DisplayName = "浅色",
                Palette = LightPalette
            },
            new()
            {
                Id = DefaultDarkThemeId,
                DisplayName = "Default Dark",
                Palette = DefaultDarkPalette
            },
            new()
            {
                Id = "LegacyDark",
                DisplayName = "Legacy Dark",
                Palette = CreatePalette(
                    true, "#121214", "#1B1B1E", "#232327", "#34343A",
                    "#EAEAEA", "#A8A8B0", "#75757E", "#2E2E34",
                    "#62C6C6", "#9D8CFF", "#4EC9B0", "#E6A23C",
                    "#82D8D8", "#102020",
                    "#66CC66", "#E6A23C", "#E0485A", "#4EC9B0",
                    "#111113", "#1A1A1D", "#303036", "#484852", "#26262B", "#1F3436", "#6CB6FF",
                    "#62C6C6", "#7B6CE6", "#E0485A", 0x06, 0.65)
            },
            new()
            {
                Id = "Catppuccin",
                DisplayName = "Catppuccin",
                Palette = CreatePalette(
                    true, "#1E1E2E", "#24273A", "#313244", "#45475A",
                    "#CDD6F4", "#A6ADC8", "#7F849C", "#313244",
                    "#89B4FA", "#CBA6F7", "#94E2D5", "#F9E2AF",
                    "#B4BEFE", "#11111B",
                    "#A6E3A1", "#F9E2AF", "#F38BA8", "#94E2D5",
                    "#181825", "#1E1E2E", "#313244", "#45475A", "#313244", "#2B3654", "#89B4FA",
                    "#89B4FA", "#CBA6F7", "#F38BA8", 0x07, 0.7)
            },
            new()
            {
                Id = "Dracula",
                DisplayName = "Dracula",
                Palette = CreatePalette(
                    true, "#21222C", "#282A36", "#313444", "#44475A",
                    "#F8F8F2", "#B8C0D8", "#7B86B8", "#3B3E52",
                    "#BD93F9", "#FF79C6", "#8BE9FD", "#FFB86C",
                    "#D1B3FF", "#1E1F29",
                    "#50FA7B", "#FFB86C", "#FF5555", "#8BE9FD",
                    "#1D1E26", "#282A36", "#44475A", "#5A5F7A", "#343746", "#3D3254", "#8BE9FD",
                    "#BD93F9", "#FF79C6", "#8BE9FD", 0x09, 0.85)
            },
            new()
            {
                Id = "Everforest",
                DisplayName = "Everforest",
                Palette = CreatePalette(
                    true, "#272E33", "#2E383C", "#374145", "#495156",
                    "#D3C6AA", "#9DA9A0", "#7A8478", "#3C4841",
                    "#A7C080", "#D699B6", "#7FBBB3", "#DBBC7F",
                    "#BED698", "#1E2326",
                    "#A7C080", "#DBBC7F", "#E67E80", "#83C092",
                    "#232A2E", "#2D353B", "#475258", "#56635F", "#343F44", "#3B4A3D", "#7FBBB3",
                    "#A7C080", "#7FBBB3", "#D699B6", 0x06, 0.55)
            },
            new()
            {
                Id = "GruvboxMaterial",
                DisplayName = "Gruvbox Material",
                Palette = CreatePalette(
                    true, "#1D2021", "#282828", "#32302F", "#504945",
                    "#D4BE98", "#A89984", "#8C7F72", "#3C3836",
                    "#D8A657", "#D3869B", "#7DAEA3", "#E78A4E",
                    "#E6BA73", "#1D2021",
                    "#A9B665", "#E78A4E", "#EA6962", "#89B482",
                    "#1B1D1E", "#282828", "#45403D", "#5A524C", "#353230", "#45392B", "#7DAEA3",
                    "#D8A657", "#D3869B", "#EA6962", 0x06, 0.58)
            },
            new()
            {
                Id = "Monokai",
                DisplayName = "Monokai",
                Palette = CreatePalette(
                    true, "#1E1F1C", "#272822", "#30312A", "#49483E",
                    "#F8F8F2", "#B5B5A6", "#8B8773", "#3E3D32",
                    "#A6E22E", "#AE81FF", "#66D9EF", "#FD971F",
                    "#C0F25C", "#1E1F1C",
                    "#A6E22E", "#FD971F", "#F92672", "#66D9EF",
                    "#1B1C18", "#272822", "#434238", "#5B5A4D", "#34352D", "#3B4227", "#66D9EF",
                    "#A6E22E", "#AE81FF", "#F92672", 0x08, 0.78)
            },
            new()
            {
                Id = "Nord",
                DisplayName = "Nord",
                Palette = CreatePalette(
                    true, "#242933", "#2E3440", "#3B4252", "#4C566A",
                    "#ECEFF4", "#B8C2D1", "#8B97AB", "#434C5E",
                    "#88C0D0", "#B48EAD", "#81A1C1", "#EBCB8B",
                    "#9FD2E0", "#1E232B",
                    "#A3BE8C", "#EBCB8B", "#BF616A", "#8FBCBB",
                    "#20252E", "#2E3440", "#434C5E", "#566178", "#3B4252", "#334754", "#88C0D0",
                    "#88C0D0", "#B48EAD", "#81A1C1", 0x06, 0.62)
            },
            new()
            {
                Id = "OneDarkPro",
                DisplayName = "One Dark Pro",
                Palette = CreatePalette(
                    true, "#21252B", "#282C34", "#2F343E", "#3E4451",
                    "#ABB2BF", "#8B93A3", "#6E7685", "#3A3F4B",
                    "#61AFEF", "#C678DD", "#56B6C2", "#E5C07B",
                    "#82C2F7", "#1B1F24",
                    "#98C379", "#E5C07B", "#E06C75", "#56B6C2",
                    "#1D2026", "#282C34", "#3B404C", "#4F5666", "#323842", "#273B4F", "#61AFEF",
                    "#61AFEF", "#C678DD", "#E06C75", 0x07, 0.72)
            },
            new()
            {
                Id = "TokyoNight",
                DisplayName = "Tokyo Night",
                Palette = CreatePalette(
                    true, "#16161E", "#1A1B26", "#24283B", "#3B4261",
                    "#C0CAF5", "#9AA5CE", "#737EB8", "#292E42",
                    "#7AA2F7", "#BB9AF7", "#7DCFFF", "#E0AF68",
                    "#9AB9FF", "#15161E",
                    "#9ECE6A", "#E0AF68", "#F7768E", "#7DCFFF",
                    "#13141C", "#1A1B26", "#2F3549", "#444C69", "#24283B", "#263354", "#7DCFFF",
                    "#7AA2F7", "#BB9AF7", "#F7768E", 0x09, 0.88)
            },
            new()
            {
                Id = "SolarizedDark",
                DisplayName = "Solarized Dark",
                Palette = CreatePalette(
                    true, "#00212B", "#002B36", "#073642", "#204C58",
                    "#93A1A1", "#839496", "#657B83", "#0E424F",
                    "#2AA198", "#6C71C4", "#268BD2", "#B58900",
                    "#3FC0B6", "#00212B",
                    "#859900", "#B58900", "#DC322F", "#268BD2",
                    "#001E26", "#073642", "#1B4B57", "#2F616E", "#0E4250", "#0E4E52", "#268BD2",
                    "#2AA198", "#6C71C4", "#268BD2", 0x06, 0.62)
            },
            new()
            {
                Id = "Vesper",
                DisplayName = "Vesper",
                Palette = CreatePalette(
                    true, "#101010", "#161616", "#1E1E1E", "#2E2E2E",
                    "#F2F2F2", "#A0A0A0", "#7D7D7D", "#262626",
                    "#FFC799", "#99FFE4", "#99FFE4", "#FFC799",
                    "#FFD8B8", "#101010",
                    "#99FFE4", "#FFC799", "#FF8080", "#99FFE4",
                    "#0C0C0C", "#161616", "#2A2A2A", "#3F3F3F", "#222222", "#33281E", "#FFC799",
                    "#FFC799", "#99FFE4", "#FF8080", 0x06, 0.7)
            }
        };
    }
}
