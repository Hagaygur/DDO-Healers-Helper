using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace VoK.HealersHelper;

internal sealed class Settings
{
    public const string DefaultLowHpBgHex = "#B84200";
    public const string DefaultLowHpBorderHex = "#FFE066";
    public const string DefaultCriticalBgHex = "#960A14";
    public const string DefaultCriticalBorderHex = "#FFD644";
    public const string DefaultBannerTextHex = "#FFFFFF";
    public const string DefaultFlashAltBgHex = "#0A0A0E";
    public const double DefaultMaxCastRangeMeters = 30.0;
    public const double MaxCastRangeLimitMeters = 150.0;
    public const int MaxQuickCastPriorityEntries = 16;
    public const int CurrentRaidHudDefaultSchemaVersion = 1;
    public const double DefaultRaidHudScale = 1.0;
    public const double MinRaidHudScale = 0.60;
    public const double MaxRaidHudScale = 2.00;
    public const int DefaultRaidHudOpacity = 224;
    public const int MinRaidHudOpacity = 38;
    public const int MaxRaidHudOpacity = 255;
    public const int MinRaidHudOpacityPercent = 15;
    public const int MaxRaidHudOpacityPercent = 100;

    public static readonly HotkeyBinding DefaultTogglePluginHotkey = new(0x4B, true, true, false);
    public static readonly HotkeyBinding DefaultFocusTargetHotkey = new(0x48, true, true, false);
    public static readonly HotkeyBinding DefaultToggleModeHotkey = new(0x4A, true, true, false);
    public static readonly HotkeyBinding DefaultTargetCriticalHotkey = new(0x54, true, true, false);

    public bool PluginEnabled { get; set; } = true;
    public TrackingMode Mode { get; set; } = TrackingMode.Party;
    public bool IncludeSelfInPartyMode { get; set; } = true;
    public bool IncludeTempHpInThreshold { get; set; } = false;
    public bool SuppressAlertsInTown { get; set; } = false;
    public ulong FocusedPlayerId { get; set; }
    public string FocusedPlayerName { get; set; } = "";
    public int HpThresholdPercent { get; set; } = 50;
    public int RecoveryHysteresisPercent { get; set; } = 3;
    public int DeadAlertSeconds { get; set; } = 6;
    public int FallbackDeathHp { get; set; } = LifeStatusEvaluator.DefaultFallbackDeathHp;
    public int MaxAlertSeconds { get; set; } = 0;
    public int FontSizePixels { get; set; } = 56;
    public int BannerOpacity { get; set; } = 235;
    public bool FlashBanner { get; set; } = true;
    public bool ShowBannerHpBar { get; set; } = true;
    public int FlashIntervalMs { get; set; } = 250;
    public bool SoundOnAlert { get; set; } = false;
    public bool HudEnabled { get; set; } = true;
    public bool ExcludeFromCapture { get; set; } = true;
    public double HudX { get; set; } = 0.50;
    public double HudY { get; set; } = 0.42;
    public string LowHpBgHex { get; set; } = DefaultLowHpBgHex;
    public string LowHpBorderHex { get; set; } = DefaultLowHpBorderHex;
    public string CriticalBgHex { get; set; } = DefaultCriticalBgHex;
    public string CriticalBorderHex { get; set; } = DefaultCriticalBorderHex;
    public string BannerTextHex { get; set; } = DefaultBannerTextHex;
    public string FlashAltBgHex { get; set; } = DefaultFlashAltBgHex;
    public bool StatusHudEnabled { get; set; } = true;
    public bool ShowRankOnStatusHud { get; set; } = true;
    public int StatusFontSizePixels { get; set; } = 14;
    public double StatusHudX { get; set; } = 0.50;
    public double StatusHudY { get; set; } = 0.76;
    public UiTheme Theme { get; set; } = UiTheme.EberronGold;

    // DH 5 Beta Triage Raid HUD & Targetless Quick-Cast (ignored cleanly in DH 4)
    public bool RaidHudEnabled { get; set; } = true;
    public int RaidHudDefaultSchemaVersion { get; set; } = 0;
    public double RaidHudX { get; set; } = 0.02;
    public double RaidHudY { get; set; } = 0.25;
    public double RaidHudScale { get; set; } = DefaultRaidHudScale;
    public int RaidHudOpacity { get; set; } = DefaultRaidHudOpacity;
    public int QuickHealHotbar { get; set; } = 0;
    public int QuickHealSlot { get; set; } = 1;
    public int QuickRaiseHotbar { get; set; } = 0;
    public int QuickRaiseSlot { get; set; } = 1;
    public double MaxCastRangeMeters { get; set; } = DefaultMaxCastRangeMeters;
    public int QuickHealSpellDid { get; set; } = 0;
    public int QuickRaiseSpellDid { get; set; } = 0;
    public QuickCastEntry[] QuickHealPriority { get; set; } = Array.Empty<QuickCastEntry>();
    public QuickCastEntry[] QuickRaisePriority { get; set; } = Array.Empty<QuickCastEntry>();

    // Clutch save tuning
    public double SaveWindowSeconds { get; set; } = 5.0;
    public double SelfCastWindowSeconds { get; set; } = 3.5;
    public int MinHealDelta { get; set; } = 5;
    public bool ShowSavedNotice { get; set; } = true;

    // Persisted live gamification stats (reset together via ResetLiveStats)
    public int PeopleSaved { get; set; }
    public int CurrentSaveStreak { get; set; }
    public int BestSaveStreak { get; set; }
    public string ClosestCallPlayerName { get; set; } = "";
    public double ClosestCallPreHealPercent { get; set; }
    public int ClosestCallPreHealHp { get; set; }
    public int BiggestOverkillSaved { get; set; }
    public int OnePercentClubSaves { get; set; }
    public int BestReflexMs { get; set; }
    public int AvgReflexMs { get; set; }
    public int ReflexSampleCount { get; set; }

    public bool AutoTargetOnAlert { get; set; } = true;
    public TargetMethod TargetingMethod { get; set; } = TargetMethod.Auto;
    public double AutoTargetCooldownSeconds { get; set; } = 3.0;
    public bool RestorePreviousTargetAfterHeal { get; set; } = true;
    public double RestoreTargetDelaySeconds { get; set; } = 0.2;
    public HotkeyBinding TogglePluginHotkey { get; set; } = DefaultTogglePluginHotkey;
    public HotkeyBinding ToggleBannerHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding FocusTargetHotkey { get; set; } = DefaultFocusTargetHotkey;
    public HotkeyBinding ToggleModeHotkey { get; set; } = DefaultToggleModeHotkey;
    public HotkeyBinding TargetCriticalHotkey { get; set; } = DefaultTargetCriticalHotkey;
    public HotkeyBinding QuickCastCriticalHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding ResetSavedHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CopyScorecardHotkey { get; set; } = HotkeyBinding.Empty;

    public Settings Copy()
    {
        var copy = new Settings
        {
            PluginEnabled = PluginEnabled,
            Mode = Mode,
            IncludeSelfInPartyMode = IncludeSelfInPartyMode,
            IncludeTempHpInThreshold = IncludeTempHpInThreshold,
            SuppressAlertsInTown = SuppressAlertsInTown,
            FocusedPlayerId = FocusedPlayerId,
            FocusedPlayerName = FocusedPlayerName,
            HpThresholdPercent = HpThresholdPercent,
            RecoveryHysteresisPercent = RecoveryHysteresisPercent,
            DeadAlertSeconds = DeadAlertSeconds,
            FallbackDeathHp = FallbackDeathHp,
            MaxAlertSeconds = MaxAlertSeconds,
            FontSizePixels = FontSizePixels,
            BannerOpacity = BannerOpacity,
            FlashBanner = FlashBanner,
            ShowBannerHpBar = ShowBannerHpBar,
            FlashIntervalMs = FlashIntervalMs,
            SoundOnAlert = SoundOnAlert,
            HudEnabled = HudEnabled,
            ExcludeFromCapture = ExcludeFromCapture,
            HudX = HudX,
            HudY = HudY,
            LowHpBgHex = NormalizeHexColor(LowHpBgHex, DefaultLowHpBgHex),
            LowHpBorderHex = NormalizeHexColor(LowHpBorderHex, DefaultLowHpBorderHex),
            CriticalBgHex = NormalizeHexColor(CriticalBgHex, DefaultCriticalBgHex),
            CriticalBorderHex = NormalizeHexColor(CriticalBorderHex, DefaultCriticalBorderHex),
            BannerTextHex = NormalizeHexColor(BannerTextHex, DefaultBannerTextHex),
            FlashAltBgHex = NormalizeHexColor(FlashAltBgHex, DefaultFlashAltBgHex),
            StatusHudEnabled = StatusHudEnabled,
            ShowRankOnStatusHud = ShowRankOnStatusHud,
            StatusFontSizePixels = StatusFontSizePixels,
            StatusHudX = StatusHudX,
            StatusHudY = StatusHudY,
            Theme = Theme,
            RaidHudEnabled = RaidHudEnabled,
            RaidHudDefaultSchemaVersion = RaidHudDefaultSchemaVersion,
            RaidHudX = RaidHudX,
            RaidHudY = RaidHudY,
            RaidHudScale = RaidHudScale,
            RaidHudOpacity = RaidHudOpacity,
            QuickHealHotbar = QuickHealHotbar,
            QuickHealSlot = QuickHealSlot,
            QuickRaiseHotbar = QuickRaiseHotbar,
            QuickRaiseSlot = QuickRaiseSlot,
            MaxCastRangeMeters = MaxCastRangeMeters,
            QuickHealSpellDid = QuickHealSpellDid,
            QuickRaiseSpellDid = QuickRaiseSpellDid,
            QuickHealPriority = CloneQuickCastEntries(QuickHealPriority),
            QuickRaisePriority = CloneQuickCastEntries(QuickRaisePriority),
            SaveWindowSeconds = SaveWindowSeconds,
            SelfCastWindowSeconds = SelfCastWindowSeconds,
            MinHealDelta = MinHealDelta,
            ShowSavedNotice = ShowSavedNotice,
            AutoTargetOnAlert = AutoTargetOnAlert,
            TargetingMethod = TargetingMethod,
            AutoTargetCooldownSeconds = AutoTargetCooldownSeconds,
            RestorePreviousTargetAfterHeal = RestorePreviousTargetAfterHeal,
            RestoreTargetDelaySeconds = RestoreTargetDelaySeconds,
            TogglePluginHotkey = NormalizeHotkey(TogglePluginHotkey),
            ToggleBannerHotkey = NormalizeHotkey(ToggleBannerHotkey),
            FocusTargetHotkey = NormalizeHotkey(FocusTargetHotkey),
            ToggleModeHotkey = NormalizeHotkey(ToggleModeHotkey),
            TargetCriticalHotkey = NormalizeHotkey(TargetCriticalHotkey),
            QuickCastCriticalHotkey = NormalizeHotkey(QuickCastCriticalHotkey),
            ResetSavedHotkey = NormalizeHotkey(ResetSavedHotkey),
            CopyScorecardHotkey = NormalizeHotkey(CopyScorecardHotkey)
        };
        copy.CopyLiveStatsFrom(this);
        return copy;
    }

    public void CopyLiveStatsFrom(Settings live)
    {
        ArgumentNullException.ThrowIfNull(live);
        PeopleSaved = live.PeopleSaved;
        CurrentSaveStreak = live.CurrentSaveStreak;
        BestSaveStreak = live.BestSaveStreak;
        ClosestCallPlayerName = live.ClosestCallPlayerName ?? "";
        ClosestCallPreHealPercent = live.ClosestCallPreHealPercent;
        ClosestCallPreHealHp = live.ClosestCallPreHealHp;
        BiggestOverkillSaved = live.BiggestOverkillSaved;
        OnePercentClubSaves = live.OnePercentClubSaves;
        BestReflexMs = live.BestReflexMs;
        AvgReflexMs = live.AvgReflexMs;
        ReflexSampleCount = live.ReflexSampleCount;
    }

    public void ResetLiveStats()
    {
        PeopleSaved = 0;
        CurrentSaveStreak = 0;
        BestSaveStreak = 0;
        ClosestCallPlayerName = "";
        ClosestCallPreHealPercent = 0.0;
        ClosestCallPreHealHp = 0;
        BiggestOverkillSaved = 0;
        OnePercentClubSaves = 0;
        BestReflexMs = 0;
        AvgReflexMs = 0;
        ReflexSampleCount = 0;
    }

    public void ResetBannerColors()
    {
        LowHpBgHex = DefaultLowHpBgHex;
        LowHpBorderHex = DefaultLowHpBorderHex;
        CriticalBgHex = DefaultCriticalBgHex;
        CriticalBorderHex = DefaultCriticalBorderHex;
        BannerTextHex = DefaultBannerTextHex;
        FlashAltBgHex = DefaultFlashAltBgHex;
    }

    public void Validate()
    {
        if (!Enum.IsDefined(Mode)) Mode = TrackingMode.Party;
        if (!Enum.IsDefined(TargetingMethod)) TargetingMethod = TargetMethod.Auto;
        if (!Enum.IsDefined(Theme)) Theme = UiTheme.EberronGold;
        FocusedPlayerName = (FocusedPlayerName ?? "").Trim();
        HpThresholdPercent = Math.Clamp(HpThresholdPercent, 5, 95);
        RecoveryHysteresisPercent = Math.Clamp(RecoveryHysteresisPercent, 0, 20);
        DeadAlertSeconds = Math.Clamp(DeadAlertSeconds, 0, 60);
        FallbackDeathHp = Math.Clamp(FallbackDeathHp, LifeStatusEvaluator.MinFallbackDeathHp, LifeStatusEvaluator.MaxFallbackDeathHp);
        MaxAlertSeconds = Math.Clamp(MaxAlertSeconds, 0, 120);
        FontSizePixels = Math.Clamp(FontSizePixels, 18, 140);
        BannerOpacity = Math.Clamp(BannerOpacity, 20, 255);
        FlashIntervalMs = Math.Clamp(FlashIntervalMs, 100, 1000);
        HudX = double.IsFinite(HudX) ? Math.Clamp(HudX, 0.0, 1.0) : 0.50;
        HudY = double.IsFinite(HudY) ? Math.Clamp(HudY, 0.0, 1.0) : 0.42;
        LowHpBgHex = NormalizeHexColor(LowHpBgHex, DefaultLowHpBgHex);
        LowHpBorderHex = NormalizeHexColor(LowHpBorderHex, DefaultLowHpBorderHex);
        CriticalBgHex = NormalizeHexColor(CriticalBgHex, DefaultCriticalBgHex);
        CriticalBorderHex = NormalizeHexColor(CriticalBorderHex, DefaultCriticalBorderHex);
        BannerTextHex = NormalizeHexColor(BannerTextHex, DefaultBannerTextHex);
        FlashAltBgHex = NormalizeHexColor(FlashAltBgHex, DefaultFlashAltBgHex);
        StatusFontSizePixels = Math.Clamp(StatusFontSizePixels, 9, 48);
        StatusHudX = double.IsFinite(StatusHudX) ? Math.Clamp(StatusHudX, 0.0, 1.0) : 0.50;
        StatusHudY = double.IsFinite(StatusHudY) ? Math.Clamp(StatusHudY, 0.0, 1.0) : 0.76;
        RaidHudDefaultSchemaVersion = Math.Max(0, RaidHudDefaultSchemaVersion);
        RaidHudX = double.IsFinite(RaidHudX) ? Math.Clamp(RaidHudX, 0.0, 1.0) : 0.02;
        RaidHudY = double.IsFinite(RaidHudY) ? Math.Clamp(RaidHudY, 0.0, 1.0) : 0.25;
        RaidHudScale = double.IsFinite(RaidHudScale)
            ? Math.Clamp(Math.Round(RaidHudScale, 2), MinRaidHudScale, MaxRaidHudScale)
            : DefaultRaidHudScale;
        RaidHudOpacity = Math.Clamp(RaidHudOpacity, MinRaidHudOpacity, MaxRaidHudOpacity);
        QuickHealHotbar = Math.Clamp(QuickHealHotbar, 0, 20);
        QuickHealSlot = Math.Clamp(QuickHealSlot, 1, 10);
        QuickRaiseHotbar = Math.Clamp(QuickRaiseHotbar, 0, 20);
        QuickRaiseSlot = Math.Clamp(QuickRaiseSlot, 1, 10);
        MaxCastRangeMeters = double.IsFinite(MaxCastRangeMeters)
            ? Math.Clamp(MaxCastRangeMeters, 0.0, MaxCastRangeLimitMeters)
            : DefaultMaxCastRangeMeters;
        QuickHealSpellDid = Math.Max(0, QuickHealSpellDid);
        QuickRaiseSpellDid = Math.Max(0, QuickRaiseSpellDid);
        QuickHealPriority = NormalizeQuickCastEntries(QuickHealPriority);
        QuickRaisePriority = NormalizeQuickCastEntries(QuickRaisePriority);

        SaveWindowSeconds = double.IsFinite(SaveWindowSeconds)
            ? Math.Clamp(SaveWindowSeconds, 1.0, 15.0)
            : 5.0;
        SelfCastWindowSeconds = double.IsFinite(SelfCastWindowSeconds)
            ? Math.Clamp(SelfCastWindowSeconds, 1.0, 15.0)
            : 3.5;
        MinHealDelta = Math.Clamp(MinHealDelta, 1, 200);

        PeopleSaved = Math.Max(0, PeopleSaved);
        CurrentSaveStreak = Math.Max(0, CurrentSaveStreak);
        BestSaveStreak = Math.Max(Math.Max(0, BestSaveStreak), CurrentSaveStreak);

        ClosestCallPlayerName = (ClosestCallPlayerName ?? "").Trim();
        ClosestCallPreHealHp = Math.Max(0, ClosestCallPreHealHp);
        if (ClosestCallPreHealHp <= 0 || string.IsNullOrWhiteSpace(ClosestCallPlayerName))
        {
            ClosestCallPlayerName = "";
            ClosestCallPreHealPercent = 0.0;
            ClosestCallPreHealHp = 0;
        }
        else
        {
            ClosestCallPreHealPercent = double.IsFinite(ClosestCallPreHealPercent)
                ? Math.Clamp(ClosestCallPreHealPercent, 0.0, 100.0)
                : 0.0;
        }

        BiggestOverkillSaved = Math.Max(0, BiggestOverkillSaved);
        OnePercentClubSaves = Math.Max(0, OnePercentClubSaves);
        ReflexSampleCount = Math.Max(0, ReflexSampleCount);
        if (ReflexSampleCount <= 0)
        {
            BestReflexMs = 0;
            AvgReflexMs = 0;
        }
        else
        {
            BestReflexMs = Math.Clamp(BestReflexMs, 0, 10000);
            AvgReflexMs = Math.Clamp(AvgReflexMs, 0, 10000);
        }

        AutoTargetCooldownSeconds = double.IsFinite(AutoTargetCooldownSeconds)
            ? Math.Clamp(AutoTargetCooldownSeconds, 0.5, 30.0)
            : 3.0;
        RestoreTargetDelaySeconds = double.IsFinite(RestoreTargetDelaySeconds)
            ? Math.Clamp(RestoreTargetDelaySeconds, 0.0, 5.0)
            : 0.2;
        TogglePluginHotkey = NormalizeHotkey(TogglePluginHotkey);
        ToggleBannerHotkey = NormalizeHotkey(ToggleBannerHotkey);
        FocusTargetHotkey = NormalizeHotkey(FocusTargetHotkey);
        ToggleModeHotkey = NormalizeHotkey(ToggleModeHotkey);
        TargetCriticalHotkey = NormalizeHotkey(TargetCriticalHotkey);
        QuickCastCriticalHotkey = NormalizeHotkey(QuickCastCriticalHotkey);
        ResetSavedHotkey = NormalizeHotkey(ResetSavedHotkey);
        CopyScorecardHotkey = NormalizeHotkey(CopyScorecardHotkey);
    }

    public static string NormalizeHexColor(string? value, string fallback)
    {
        if (TryParseHexRgb(value, out int r, out int g, out int b))
        {
            return string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{b:X2}");
        }

        return TryParseHexRgb(fallback, out int fr, out int fg, out int fb)
            ? string.Create(CultureInfo.InvariantCulture, $"#{fr:X2}{fg:X2}{fb:X2}")
            : "#FFFFFF";
    }

    public static bool TryParseHexRgb(string? value, out int r, out int g, out int b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        ReadOnlySpan<char> span = value.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#')
            span = span[1..];

        if (span.Length == 3)
        {
            if (!TryHexNibble(span[0], out int rn)
                || !TryHexNibble(span[1], out int gn)
                || !TryHexNibble(span[2], out int bn))
            {
                return false;
            }

            r = (rn << 4) | rn;
            g = (gn << 4) | gn;
            b = (bn << 4) | bn;
            return true;
        }

        if (span.Length == 6
            && int.TryParse(span[0..2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out r)
            && int.TryParse(span[2..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out g)
            && int.TryParse(span[4..6], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out b))
        {
            return true;
        }

        r = g = b = 0;
        return false;
    }

    private static bool TryHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9') { value = c - '0'; return true; }
        if (c is >= 'a' and <= 'f') { value = c - 'a' + 10; return true; }
        if (c is >= 'A' and <= 'F') { value = c - 'A' + 10; return true; }
        value = 0;
        return false;
    }

    public QuickCastEntry[] GetEffectiveQuickCastChain(bool isRaise)
    {
        QuickCastEntry[] configured = isRaise ? QuickRaisePriority : QuickHealPriority;
        if (configured is { Length: > 0 })
        {
            var enabled = new System.Collections.Generic.List<QuickCastEntry>(configured.Length);
            for (int i = 0; i < configured.Length; i++)
            {
                var entry = configured[i];
                if (entry is null) continue;
                var norm = entry.Normalize();
                if (norm.Enabled && norm.IsConfigured)
                    enabled.Add(norm);
            }
            return enabled.Count > 0 ? enabled.ToArray() : Array.Empty<QuickCastEntry>();
        }

        int bar = isRaise ? QuickRaiseHotbar : QuickHealHotbar;
        int slot = isRaise ? QuickRaiseSlot : QuickHealSlot;
        int did = isRaise ? QuickRaiseSpellDid : QuickHealSpellDid;

        if (bar is >= 1 and <= 20 && slot is >= 1 and <= 10)
            return [new QuickCastEntry(bar, slot, 0u, "", 0.0, true)];

        if (bar == 0 && did > 0)
            return [new QuickCastEntry(0, 0, (uint)did, "", 0.0, true)];

        return Array.Empty<QuickCastEntry>();
    }

    private static QuickCastEntry[] CloneQuickCastEntries(QuickCastEntry[]? source)
    {
        if (source is null || source.Length == 0)
            return Array.Empty<QuickCastEntry>();

        var result = new QuickCastEntry[source.Length];
        for (int i = 0; i < source.Length; i++)
            result[i] = source[i] is null ? new QuickCastEntry(0, 0, 0u) : source[i] with { };
        return result;
    }

    private static QuickCastEntry[] NormalizeQuickCastEntries(QuickCastEntry[]? source)
    {
        if (source is null || source.Length == 0)
            return Array.Empty<QuickCastEntry>();

        var list = new System.Collections.Generic.List<QuickCastEntry>(Math.Min(source.Length, MaxQuickCastPriorityEntries));
        for (int i = 0; i < source.Length && list.Count < MaxQuickCastPriorityEntries; i++)
        {
            var item = source[i];
            if (item is null) continue;
            var norm = item.Normalize();
            if (norm.IsConfigured)
                list.Add(norm);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<QuickCastEntry>();
    }

    private static HotkeyBinding NormalizeHotkey(HotkeyBinding? binding) =>
        binding is null || binding.VirtualKey <= 0 || binding.VirtualKey > 0xFE || HotkeyMatcher.IsModifierKey(binding.VirtualKey)
            ? HotkeyBinding.Empty
            : binding with { };
}

internal sealed class SettingsStore
{
    private const int MaxKeySegmentLength = 64;
    private static long _tempSequence;
    private readonly Action<string>? _onWarning;

    public string DirectoryPath { get; }
    public string ConfigPath => Path.Combine(DirectoryPath, "healers-helper.json");
    public string CharactersDirectory => Path.Combine(DirectoryPath, "characters");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public SettingsStore(string directory)
        : this(directory, null)
    {
    }

    public SettingsStore(string directory, Action<string>? onWarning)
    {
        DirectoryPath = directory;
        _onWarning = onWarning;
        Directory.CreateDirectory(directory);
    }

    public static string? BuildCharacterKey(string? serverName, string? characterName)
    {
        string trimmedName = (characterName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmedName) || IsPlaceholderCharacterName(trimmedName))
            return null;

        string charPart = SanitizeFilenameSegment(trimmedName);
        if (string.IsNullOrEmpty(charPart))
            return null;

        string serverPart = SanitizeFilenameSegment(serverName);
        if (string.IsNullOrEmpty(serverPart))
            serverPart = "default";

        return $"{serverPart}_{charPart}";
    }

    public string GetCharacterConfigPath(string characterKey)
    {
        string safeKey = SanitizeFilenameSegment(characterKey, MaxKeySegmentLength * 2 + 1);
        if (string.IsNullOrEmpty(safeKey))
            throw new ArgumentException("Character key must contain at least one safe filename character.", nameof(characterKey));

        return Path.Combine(CharactersDirectory, safeKey + ".json");
    }

    public Settings Load()
    {
        if (!File.Exists(ConfigPath))
        {
            var defaults = CreateFreshDefaults();
            Save(defaults);
            return defaults;
        }

        return LoadExistingOrRecover(ConfigPath);
    }

    internal Settings? TryLoadExisting() =>
        File.Exists(ConfigPath) ? LoadExistingOrRecover(ConfigPath) : null;

    public void Save(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SaveToPath(ConfigPath, settings);
    }

    public Settings LoadForCharacter(string characterKey)
    {
        string charPath = GetCharacterConfigPath(characterKey);
        Settings shared = Load();
        if (File.Exists(charPath))
        {
            Settings loaded = LoadExistingOrRecover(charPath);
            loaded.Theme = shared.Theme;
            loaded.Validate();
            return loaded;
        }

        Settings seeded = shared.Copy();
        if (seeded.RaidHudDefaultSchemaVersion < Settings.CurrentRaidHudDefaultSchemaVersion)
            seeded.RaidHudDefaultSchemaVersion = Settings.CurrentRaidHudDefaultSchemaVersion;
        seeded.Validate();
        SaveToPath(charPath, seeded);
        return seeded;
    }

    public void SaveForCharacter(string characterKey, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string charPath = GetCharacterConfigPath(characterKey);
        SaveToPath(charPath, settings);

        if (File.Exists(ConfigPath))
        {
            Settings shared = LoadExistingOrRecover(ConfigPath);
            if (shared.Theme != settings.Theme)
            {
                shared.Theme = settings.Theme;
                SaveToPath(ConfigPath, shared);
            }
        }
        else
        {
            var shared = CreateFreshDefaults();
            shared.Theme = settings.Theme;
            SaveToPath(ConfigPath, shared);
        }
    }

    private static Settings CreateFreshDefaults()
    {
        var fresh = new Settings
        {
            RaidHudEnabled = true,
            RaidHudDefaultSchemaVersion = Settings.CurrentRaidHudDefaultSchemaVersion
        };
        fresh.Validate();
        return fresh;
    }

    private Settings LoadExistingOrRecover(string targetPath)
    {
        try
        {
            string raw = File.ReadAllText(targetPath);
            var settings = JsonSerializer.Deserialize<Settings>(raw, Json);
            if (settings is not null)
            {
                bool migrated = false;
                if (settings.RaidHudDefaultSchemaVersion < Settings.CurrentRaidHudDefaultSchemaVersion)
                {
                    settings.RaidHudEnabled = true;
                    settings.RaidHudDefaultSchemaVersion = Settings.CurrentRaidHudDefaultSchemaVersion;
                    migrated = true;
                }
                settings.Validate();
                if (migrated)
                {
                    try { SaveToPath(targetPath, settings); }
                    catch { /* Best-effort persist one-time Raid HUD default migration. */ }
                }
                return settings;
            }
        }
        catch (JsonException)
        {
            // Corrupt JSON: preserve backup below and return fresh defaults.
        }

        string backupPath = BackupCorruptFile(targetPath);
        _onWarning?.Invoke(
            $"Corrupt settings file '{Path.GetFileName(targetPath)}' backed up to '{Path.GetFileName(backupPath)}'; loaded defaults.");
        return CreateFreshDefaults();
    }

    private static void SaveToPath(string targetPath, Settings settings)
    {
        if (settings.RaidHudDefaultSchemaVersion < Settings.CurrentRaidHudDefaultSchemaVersion)
            settings.RaidHudDefaultSchemaVersion = Settings.CurrentRaidHudDefaultSchemaVersion;
        settings.Validate();
        string? parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        long seq = Interlocked.Increment(ref _tempSequence);
        string temporary = string.Create(
            CultureInfo.InvariantCulture,
            $"{targetPath}.{Environment.ProcessId}.{seq}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Json));
            File.Move(temporary, targetPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch
            {
                // Best-effort cleanup of temp file.
            }
            throw;
        }
    }

    private static string BackupCorruptFile(string targetPath)
    {
        string backupPath = targetPath + ".corrupt";
        if (File.Exists(backupPath))
        {
            backupPath = string.Create(
                CultureInfo.InvariantCulture,
                $"{targetPath}.{Environment.ProcessId}.corrupt");
            while (File.Exists(backupPath))
            {
                long seq = Interlocked.Increment(ref _tempSequence);
                backupPath = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{targetPath}.{Environment.ProcessId}.{seq}.corrupt");
            }
        }

        try
        {
            File.Move(targetPath, backupPath, overwrite: false);
        }
        catch (IOException) when (File.Exists(targetPath))
        {
            long seq = Interlocked.Increment(ref _tempSequence);
            backupPath = string.Create(
                CultureInfo.InvariantCulture,
                $"{targetPath}.{Environment.ProcessId}.{seq}.corrupt");
            File.Move(targetPath, backupPath, overwrite: false);
        }

        return backupPath;
    }

    private static bool IsPlaceholderCharacterName(string trimmedName) =>
        string.Equals(trimmedName, "Self", StringComparison.OrdinalIgnoreCase)
        || trimmedName.StartsWith("Player 0x", StringComparison.OrdinalIgnoreCase)
        || trimmedName.StartsWith("Member ", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeFilenameSegment(string? raw, int maxLength = MaxKeySegmentLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var sb = new StringBuilder(Math.Min(raw.Length, maxLength));
        bool lastUnderscore = false;
        foreach (char c in raw.Trim())
        {
            bool safe = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-';

            if (safe)
            {
                sb.Append(c);
                lastUnderscore = false;
            }
            else if (!lastUnderscore && sb.Length > 0)
            {
                sb.Append('_');
                lastUnderscore = true;
            }

            if (sb.Length >= maxLength)
                break;
        }

        int end = sb.Length;
        while (end > 0 && sb[end - 1] == '_')
            end--;

        int start = 0;
        while (start < end && (sb[start] == '_' || sb[start] == '-'))
            start++;

        return start < end ? sb.ToString(start, end - start) : "";
    }
}

internal static class SettingsInput
{
    public static bool TryFontSize(string text, out int value) =>
        TryIntRange(text, 18, 140, out value);

    public static bool TryStatusFontSize(string text, out int value) =>
        TryIntRange(text, 9, 48, out value);

    public static bool TryRaidHudScale(string text, out double value)
    {
        if (!TryDoubleRange(text, Settings.MinRaidHudScale, Settings.MaxRaidHudScale, out double parsed))
        {
            value = Settings.DefaultRaidHudScale;
            return false;
        }
        value = Math.Clamp(Math.Round(parsed, 2), Settings.MinRaidHudScale, Settings.MaxRaidHudScale);
        return true;
    }

    public static bool TryRaidHudOpacityPercent(string text, out int opacityByte)
    {
        string trimmed = (text ?? "").Trim().TrimEnd('%').Trim();
        if (!TryIntRange(trimmed, Settings.MinRaidHudOpacityPercent, Settings.MaxRaidHudOpacityPercent, out int pct))
        {
            opacityByte = Settings.DefaultRaidHudOpacity;
            return false;
        }
        opacityByte = RaidHudOpacityFromPercent(pct);
        return true;
    }

    public static int RaidHudOpacityToPercent(int opacityByte)
    {
        int clamped = Math.Clamp(opacityByte, Settings.MinRaidHudOpacity, Settings.MaxRaidHudOpacity);
        return Math.Clamp(
            (int)Math.Round(clamped * 100.0 / Settings.MaxRaidHudOpacity),
            Settings.MinRaidHudOpacityPercent,
            Settings.MaxRaidHudOpacityPercent);
    }

    public static int RaidHudOpacityFromPercent(int percent)
    {
        int clampedPct = Math.Clamp(percent, Settings.MinRaidHudOpacityPercent, Settings.MaxRaidHudOpacityPercent);
        return Math.Clamp(
            (int)Math.Round(clampedPct * (Settings.MaxRaidHudOpacity / 100.0)),
            Settings.MinRaidHudOpacity,
            Settings.MaxRaidHudOpacity);
    }

    public static bool TryParseFallbackDeathHp(string? text, out int value)
    {
        value = 0;
        string trimmed = (text ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed))
            return false;

        if (string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
        {
            value = 0;
            return true;
        }

        if (!long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
            return false;

        if (parsed == 0)
        {
            value = 0;
            return true;
        }

        long normalized = parsed > 0 ? -parsed : parsed;
        value = (int)Math.Clamp(normalized, LifeStatusEvaluator.MinFallbackDeathHp, LifeStatusEvaluator.MaxFallbackDeathHp);
        return true;
    }

    public static bool TryIntRange(string text, int min, int max, out int value) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
        && value >= min && value <= max;

    public static bool TryDoubleRange(string text, double min, double max, out double value) =>
        double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value) && value >= min && value <= max;
}
