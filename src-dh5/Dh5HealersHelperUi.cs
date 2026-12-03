using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace VoK.HealersHelper;

// DH 5 Beta Dear ImGui 1.92 UI (3 shared DDO x Material Design 3 themes):
// - Always-on Center Alert Banner + Compact Status HUD via ForegroundDrawList & dynamic font sizing
// - Interactive 20s banner drag/corner-resize/wheel/Ctrl+wheel opacity & status drag
// - Optional Always-On Triage-Sorted Raid HUD (>=28px WCAG rows, TempHP gold cap, SP sliver,
//   Left-Click targetless InvokeHotbar Heal/Raise, Right-Click select/focus, Middle-Click mute)
// - 5-Tab Settings & Control Window (gated on Dh5Plugin.WindowVisible)
internal sealed class Dh5HealersHelperUi : IDisposable
{
    private const double PreviewDurationSeconds = 8.0;
    private const double EditDurationSeconds = 20.0;

    // Semantic alert colors (identical across all 3 DDO x M3 themes for preattentive consistency)
    private static readonly Vector4 EmeraldHealthy = HexToVec4(0x67, 0xDE, 0x9F, 1.00f);
    private static readonly Vector4 CrimsonAlert = HexToVec4(0xFF, 0x4D, 0x5A, 1.00f);
    private static readonly Vector4 AmberWarn = HexToVec4(0xFF, 0xAE, 0x42, 1.00f);
    private static readonly Vector4 SpectralViolet = HexToVec4(0xA8, 0x7F, 0xFB, 1.00f);

    private static readonly string[] ModeLabels = Enum.GetNames<TrackingMode>();
    private static readonly string[] TargetMethodLabels = Enum.GetNames<TargetMethod>();
    private static readonly string[] ThemeLabels =
    [
        UiThemePalette.EberronGold.DisplayName,
        UiThemePalette.CannithArcane.DisplayName,
        UiThemePalette.FeywildTwilight.DisplayName
    ];
    private static readonly string[] AbilityCategoryLabels =
    [
        "All",
        "Hotbar",
        "Spells",
        "Enhancements/Destinies",
        "Feats"
    ];

    private UiThemePalette _activePalette = UiThemePalette.EberronGold;
    private Vector4 SurfaceBase => ArgbToVec4(_activePalette.SurfaceBaseArgb, 0.96f);
    private Vector4 SurfaceContainer => ArgbToVec4(_activePalette.SurfaceContainerArgb, 0.96f);
    private Vector4 SurfaceControl => ArgbToVec4(_activePalette.SurfaceControlArgb, 1.00f);
    private Vector4 SurfaceHover => ArgbToVec4(_activePalette.SurfaceHoverArgb, 1.00f);
    private Vector4 HairlineBorder => ArgbToVec4(_activePalette.OutlineArgb, 1.00f);
    private Vector4 SovereignGold => ArgbToVec4(_activePalette.PrimaryArgb, 1.00f);
    private Vector4 SovereignGoldSoft => ArgbToVec4(_activePalette.PrimaryArgb, 0.30f);
    private Vector4 TextPrimary => ArgbToVec4(_activePalette.TextPrimaryArgb, 1.00f);
    private Vector4 TextMuted => ArgbToVec4(_activePalette.TextMutedArgb, 1.00f);

    private readonly Dh5Plugin _plugin;
    private readonly Dh5HealerEngine _engine;

    private Settings _draft;
    private int _draftRevision = -1;
    private bool _wasWindowVisible;
    private bool _draftDirty;
    private bool _pluginEnabledDirty;
    private bool _hudEnabledDirty;
    private bool _modeDirty;
    private bool _raidHudDirty;
    private bool _raidHudStyleDirty;
    private bool _positionsResetPending;
    private bool _focusEditedInDraft;
    private bool _fontOrOpacityEditedInDraft;
    private string _settingsStatus = "Changes take effect immediately on Save.";
    private int _recordingHotkeyIndex = -1;

    private double _previewStart = double.NegativeInfinity;
    private double _bannerEditUntil = double.NegativeInfinity;
    private double _statusEditUntil = double.NegativeInfinity;
    private double _alertStart;
    private long _alertGeneration = -1;
    private BannerSeverity _alertSeverity = BannerSeverity.None;

    private BannerEditDragMode _bannerDragMode;
    private Vector2 _bannerDragStartMouse;
    private Vector2 _bannerDragStartPos;
    private Vector2 _bannerDragStartSize;
    private int _bannerDragStartFont;
    private bool _bannerPreviewActive;
    private double _bannerPreviewHudX;
    private double _bannerPreviewHudY;
    private int _bannerPreviewFontSize;
    private int _bannerPreviewOpacity;

    private bool _statusDragging;
    private Vector2 _statusDragStartMouse;
    private Vector2 _statusDragStartPos;
    private bool _statusPreviewActive;
    private double _statusPreviewX;
    private double _statusPreviewY;

    // On-click Spellbook scan results for InvokeAction spell selection (never scanned on render loop).
    private const string DefaultSpellScanStatus = "Click 'Scan Spellbook' in-game to populate known/prepared spells.";
    private Dh5HealerEngine.KnownSpellEntry[] _scannedSpells = Array.Empty<Dh5HealerEngine.KnownSpellEntry>();
    private string _spellScanStatus = DefaultSpellScanStatus;

    // Searchable Build & Hotbar Ability Picker state (lock-free cached filter; scan runs off-thread).
    private string _abilitySearchQuery = "";
    private int _abilityCategoryFilter;
    private bool _abilityNonHarmfulOnly = true;
    private Dh5HealerEngine.BuildAbilityEntry[]? _lastScannedAbilitiesRef;
    private string _lastFilterQuery = "";
    private int _lastFilterCategory = -1;
    private bool _lastFilterNonHarmful = true;
    private Dh5HealerEngine.BuildAbilityEntry[] _cachedFilteredAbilities = Array.Empty<Dh5HealerEngine.BuildAbilityEntry>();
    private int _quickAddHealBar = 1;
    private int _quickAddHealSlot = 1;
    private int _quickAddRaiseBar = 1;
    private int _quickAddRaiseSlot = 2;

    // Raid HUD position tracking so ResetUi()/Settings/viewport changes apply cleanly without row clicks overwriting coords.
    private bool _hasAppliedRaidPos;
    private double _appliedRaidHudX;
    private double _appliedRaidHudY;
    private Vector2 _appliedRaidVpPos;
    private Vector2 _appliedRaidVpSize;
    private Vector2 _appliedRaidWinPos;
    private Vector2 _appliedRaidPanelSize;
    private float _lastRenderedRaidScale = -1f;

    private string? _lastCharacterKey;
    private readonly DynamicTextFitter _textFitter = new();
    private BannerSeverity _lastBannerRenderedSeverity = BannerSeverity.None;
    private int _lastBannerRenderedFontSize = -1;
    private bool _lastBannerRenderedEditing;
    private int _lastStatusRenderedColorArgb;
    private int _lastStatusRenderedFontSize = -1;
    private bool _lastStatusRenderedShowDragBox;
    private bool _disposed;

    public Dh5HealersHelperUi(Dh5Plugin plugin, Dh5HealerEngine engine)
    {
        _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _draft = _engine.GetSettings();
        _draftRevision = _engine.SettingsRevision;
        _lastCharacterKey = _engine.ActiveCharacterKey;
    }

    public void RenderFrame()
    {
        if (_disposed)
            return;

        // Drain any off-thread clipboard fallback strictly on the ImGui render thread.
        if (_engine.TakePendingUiClipboardText() is { Length: > 0 } pendingClip)
        {
            ImGui.SetClipboardText(pendingClip);
        }

        double now = Dh5HealerEngine.Now;
        var settings = _engine.ReadSettingsSnapshot();
        var view = _engine.View();
        var members = _engine.GetMembers();

        string? currentCharKey = _engine.ActiveCharacterKey;
        if (!string.Equals(currentCharKey, _lastCharacterKey, StringComparison.Ordinal))
        {
            _lastCharacterKey = currentCharKey;
            _draft = settings.Copy();
            _draftRevision = _engine.SettingsRevision;
            ClearDirtyFlags();
            _recordingHotkeyIndex = -1;
            _scannedSpells = Array.Empty<Dh5HealerEngine.KnownSpellEntry>();
            _spellScanStatus = DefaultSpellScanStatus;
            _lastScannedAbilitiesRef = null;
        }

        bool windowVisible = _plugin.WindowVisible;
        if (windowVisible && !_wasWindowVisible && !_draftDirty)
        {
            _draft = settings.Copy();
            _draftRevision = _engine.SettingsRevision;
            ClearDirtyFlags();
        }
        _wasWindowVisible = windowVisible;

        if (!windowVisible)
        {
            _recordingHotkeyIndex = -1;
        }
        else
        {
            SyncDraftWithLive(settings);
        }

        // Suppress live DH 5 hotkey dispatch while actively recording a hotkey chord.
        _engine.SetHotkeyCaptureActive(windowVisible && _recordingHotkeyIndex >= 0);

        _activePalette = UiThemePalette.For(windowVisible ? _draft.Theme : settings.Theme);

        // 1. Always-on overlays (never gated by WindowVisible so HUDs stay active during combat!)
        RenderCenterBanner(view, settings, now);
        RenderStatusHud(view, settings, now);
        if (settings.RaidHudEnabled && settings.PluginEnabled)
        {
            Settings raidRenderSettings = settings;
            if (windowVisible && _raidHudStyleDirty)
            {
                raidRenderSettings = settings.Copy();
                raidRenderSettings.RaidHudScale = _draft.RaidHudScale;
                raidRenderSettings.RaidHudOpacity = _draft.RaidHudOpacity;
            }
            RenderTriageRaidHud(members, raidRenderSettings);
        }

        // 2. Main Control & 5-Tab Settings Window (strictly gated by WindowVisible)
        if (windowVisible)
        {
            RenderMainWindow(view, settings, members, now);
            // Re-sync capture state in case recording started or stopped during this frame.
            _engine.SetHotkeyCaptureActive(_plugin.WindowVisible && _recordingHotkeyIndex >= 0);
        }
    }

    private void SyncDraftWithLive(Settings live)
    {
        int rev = _engine.SettingsRevision;
        if (rev == _draftRevision)
            return;

        if (!_draftDirty && _recordingHotkeyIndex < 0)
        {
            _draft = live.Copy();
            _draftRevision = rev;
            ClearDirtyFlags();
            return;
        }

        // Never wipe unsaved edits when background saves/streaks/HUD drags bump SettingsRevision.
        _draft.CopyLiveStatsFrom(live);
        if (!_pluginEnabledDirty) _draft.PluginEnabled = live.PluginEnabled;
        if (!_hudEnabledDirty) _draft.HudEnabled = live.HudEnabled;
        if (!_modeDirty) _draft.Mode = live.Mode;
        if (!_raidHudDirty) _draft.RaidHudEnabled = live.RaidHudEnabled;
        if (!_raidHudStyleDirty)
        {
            _draft.RaidHudScale = live.RaidHudScale;
            _draft.RaidHudOpacity = live.RaidHudOpacity;
        }
        if (!_positionsResetPending)
        {
            _draft.HudX = live.HudX;
            _draft.HudY = live.HudY;
            _draft.StatusHudX = live.StatusHudX;
            _draft.StatusHudY = live.StatusHudY;
            _draft.RaidHudX = live.RaidHudX;
            _draft.RaidHudY = live.RaidHudY;
        }
        if (!_focusEditedInDraft)
        {
            _draft.FocusedPlayerId = live.FocusedPlayerId;
            _draft.FocusedPlayerName = live.FocusedPlayerName;
        }
        if (!_fontOrOpacityEditedInDraft)
        {
            _draft.FontSizePixels = live.FontSizePixels;
            _draft.BannerOpacity = live.BannerOpacity;
        }
        _draftRevision = rev;
    }

    private void RenderCenterBanner(AlertBannerView view, Settings settings, double now)
    {
        if (view.Severity is BannerSeverity.LowHp or BannerSeverity.CriticalDown)
        {
            if (_alertGeneration != view.AlertGeneration || _alertSeverity != view.Severity)
            {
                _alertStart = now;
                _alertGeneration = view.AlertGeneration;
                _alertSeverity = view.Severity;
            }
        }
        else
        {
            _alertSeverity = view.Severity;
            _alertGeneration = view.AlertGeneration;
        }

        bool demo = now - _previewStart < PreviewDurationSeconds;
        bool editing = now < _bannerEditUntil;
        if (!editing && _bannerPreviewActive)
        {
            _engine.SaveBannerLayout(_bannerPreviewHudX, _bannerPreviewHudY, _bannerPreviewFontSize, _bannerPreviewOpacity);
            _bannerPreviewActive = false;
            _bannerDragMode = BannerEditDragMode.None;
        }

        Settings renderSettings = settings;
        if (_bannerPreviewActive)
        {
            renderSettings = settings.Copy();
            renderSettings.HudX = _bannerPreviewHudX;
            renderSettings.HudY = _bannerPreviewHudY;
            renderSettings.FontSizePixels = _bannerPreviewFontSize;
            renderSettings.BannerOpacity = _bannerPreviewOpacity;
        }

        double elapsedAlert = demo ? Math.Max(0.0, now - _previewStart) : Math.Max(0.0, now - _alertStart);
        double editRemaining = editing ? Math.Max(0.0, _bannerEditUntil - now) : 0.0;

        BannerFrame frame = BannerPresentation.Compute(view, renderSettings, demo, editing, elapsedAlert, editRemaining);
        bool modeAllowsLive = settings.PluginEnabled && settings.HudEnabled && view.Mode != TrackingMode.Off;
        if (!frame.Visible || !(demo || editing || modeAllowsLive))
        {
            if (_bannerPreviewActive)
            {
                _engine.SaveBannerLayout(_bannerPreviewHudX, _bannerPreviewHudY, _bannerPreviewFontSize, _bannerPreviewOpacity);
                _bannerPreviewActive = false;
            }
            _bannerDragMode = BannerEditDragMode.None;
            _textFitter.ResetWidth("banner");
            _lastBannerRenderedSeverity = BannerSeverity.None;
            _lastBannerRenderedFontSize = -1;
            _lastBannerRenderedEditing = false;
            return;
        }

        var viewport = ImGui.GetMainViewport();
        Vector2 vpPos = viewport.Pos;
        Vector2 vpSize = viewport.Size;
        if (vpSize.X <= 1f || vpSize.Y <= 1f)
            return;

        float baseFontSize = Math.Clamp(frame.FontSizePixels, BannerPresentation.MinFontSizePixels, BannerPresentation.MaxFontSizePixels);
        float scale = baseFontSize / 56f;
        float baseSubFontSize = Math.Clamp((float)Math.Round(baseFontSize * 0.42f), 12f, 58f);
        ImFontPtr font = ImGui.GetFont();

        string primary = string.IsNullOrWhiteSpace(frame.PrimaryText) ? " " : frame.PrimaryText;
        string secondary = frame.SecondaryText ?? "";
        bool hasSecondary = !string.IsNullOrWhiteSpace(secondary);

        Vector2 canonPrimarySize = MeasureText(font, baseFontSize, DynamicTextFitter.CanonicalizeDigits(primary));
        Vector2 canonSecondarySize = hasSecondary ? MeasureText(font, baseSubFontSize, DynamicTextFitter.CanonicalizeDigits(secondary)) : Vector2.Zero;

        float padX = Math.Clamp(28f * scale, 12f, 64f);
        float padY = Math.Clamp(16f * scale, 8f, 40f);
        float lineGap = Math.Clamp(8f * scale, 4f, 20f);
        float borderThickness = Math.Clamp(4f * scale, 2f, 8f);
        bool hasHpBar = frame.HpBarPercent.HasValue;
        float barHeight = hasHpBar ? Math.Clamp(7f * scale, 4f, 12f) : 0f;
        float barGap = hasHpBar ? Math.Clamp(6f * scale, 3f, 12f) : 0f;

        float maxBannerW = Math.Max(180f, vpSize.X - 24f);
        float maxBannerH = Math.Max(64f, vpSize.Y - 24f);
        float minWidth = Math.Min(Math.Clamp(420f * scale, 180f, 960f), maxBannerW);
        float computedIdealW = Math.Max(minWidth, Math.Max(canonPrimarySize.X, canonSecondarySize.X) + (padX * 2f));
        float clampedIdealW = Math.Min(computedIdealW, maxBannerW);

        bool resetBannerRatchet = view.Severity != _lastBannerRenderedSeverity
            || frame.FontSizePixels != _lastBannerRenderedFontSize
            || editing != _lastBannerRenderedEditing;
        float width = Math.Min(
            maxBannerW,
            _textFitter.SmoothWidth(
                "banner",
                clampedIdealW,
                now,
                shrinkDeltaThreshold: 16f,
                shrinkHoldSeconds: 1.2,
                forceReset: resetBannerRatchet));
        _lastBannerRenderedSeverity = view.Severity;
        _lastBannerRenderedFontSize = frame.FontSizePixels;
        _lastBannerRenderedEditing = editing;

        (float Width, float Height) MeasureForFit(string s, float px)
        {
            Vector2 sz = MeasureText(font, px, s);
            return (sz.X, sz.Y);
        }

        float innerAvailW = Math.Max(32f, width - (padX * 2f));
        float hpReserve = hasHpBar ? barHeight + barGap : 0f;
        float availPrimaryH = Math.Max(16f, maxBannerH - (padY * 2f) - hpReserve - (hasSecondary ? lineGap + 12f : 0f));
        FittedTextResult fittedPrimary = _textFitter.Fit(
            "banner.primary",
            primary,
            baseFontSize,
            innerAvailW,
            availPrimaryH,
            MeasureForFit);

        FittedTextResult fittedSecondary = default;
        if (hasSecondary)
        {
            float availSecondaryH = Math.Max(12f, maxBannerH - (padY * 2f) - hpReserve - fittedPrimary.MeasuredHeight - lineGap);
            fittedSecondary = _textFitter.Fit(
                "banner.secondary",
                secondary,
                baseSubFontSize,
                innerAvailW,
                availSecondaryH,
                MeasureForFit);
        }

        float height = Math.Min(
            maxBannerH,
            fittedPrimary.MeasuredHeight + (padY * 2f)
            + (hasSecondary ? fittedSecondary.MeasuredHeight + lineGap : 0f)
            + hpReserve);

        double effectiveHudX = _bannerPreviewActive ? _bannerPreviewHudX : settings.HudX;
        double effectiveHudY = _bannerPreviewActive ? _bannerPreviewHudY : settings.HudY;

        var computed = BannerPresentation.ComputePosition(
            (int)vpPos.X,
            (int)vpPos.Y,
            (int)vpSize.X,
            (int)vpSize.Y,
            (int)Math.Ceiling(width),
            (int)Math.Ceiling(height),
            effectiveHudX,
            effectiveHudY);

        Vector2 topLeft = new(computed.X, computed.Y);
        Vector2 bottomRight = new(topLeft.X + width, topLeft.Y + height);

        ImDrawListPtr dl = ImGui.GetForegroundDrawList();
        uint bgCol = ArgbToImU32(frame.BackgroundColorArgb);
        uint borderCol = ArgbToImU32(frame.BorderColorArgb);
        uint textCol = ArgbToImU32(frame.TextColorArgb);
        uint shadowCol = ArgbToImU32(unchecked((int)0xDC000000));

        dl.AddRectFilled(topLeft, bottomRight, bgCol, 6f);
        dl.AddRect(topLeft, bottomRight, borderCol, 6f, borderThickness);

        Vector2 clipMin = new(topLeft.X + borderThickness + 2f, topLeft.Y + borderThickness + 1f);
        Vector2 clipMax = new(
            Math.Max(clipMin.X + 1f, bottomRight.X - borderThickness - 2f),
            Math.Max(clipMin.Y + 1f, bottomRight.Y - borderThickness - 1f));
        dl.PushClipRect(clipMin, clipMax, true);
        try
        {
            Vector2 primaryPos = new(topLeft.X + ((width - fittedPrimary.MeasuredWidth) * 0.5f), topLeft.Y + padY);
            DrawOutlinedText(dl, font, fittedPrimary.FontSize, primaryPos, textCol, shadowCol, fittedPrimary.Text);

            if (hasSecondary)
            {
                Vector2 subPos = new(topLeft.X + ((width - fittedSecondary.MeasuredWidth) * 0.5f), primaryPos.Y + fittedPrimary.MeasuredHeight + lineGap);
                DrawOutlinedText(dl, font, fittedSecondary.FontSize, subPos, textCol, shadowCol, fittedSecondary.Text);
            }
        }
        finally
        {
            dl.PopClipRect();
        }

        if (hasHpBar)
        {
            float barLeft = topLeft.X + borderThickness + 8f;
            float barRight = bottomRight.X - borderThickness - 8f;
            float barWidth = Math.Max(20f, barRight - barLeft);
            float barBottom = bottomRight.Y - borderThickness - 4f;
            float barTop = barBottom - barHeight;
            float pct = (float)Math.Clamp(frame.HpBarPercent!.Value / 100.0, 0.0, 1.0);

            dl.AddRectFilled(new Vector2(barLeft, barTop), new Vector2(barLeft + barWidth, barBottom), ArgbToImU32(unchecked((int)0xD810131A)), 2f);

            uint fillCol = frame.IsSoulstone
                ? ArgbToImU32(unchecked((int)0xFFA87FFB))
                : pct <= 0.001f
                    ? ArgbToImU32(unchecked((int)0xFFFF3848))
                    : pct <= 0.35f
                        ? ArgbToImU32(unchecked((int)0xFFFF6E38))
                        : ArgbToImU32(unchecked((int)0xFFFFAE42));
            if (pct > 0.001f)
            {
                dl.AddRectFilled(new Vector2(barLeft, barTop), new Vector2(barLeft + (barWidth * pct), barBottom), fillCol, 2f);
            }

            if (frame.TempHitPoints > 0 && !frame.IsSoulstone)
            {
                float capW = Math.Clamp(barWidth * 0.14f, 8f, Math.Max(8f, barWidth * (1f - pct)));
                float capX = Math.Min(barLeft + barWidth - capW, barLeft + (barWidth * pct));
                dl.AddRectFilled(new Vector2(capX, barTop), new Vector2(capX + capW, barBottom), ArgbToImU32(BannerPresentation.TempHpGoldArgb), 2f);
            }
        }

        if (editing)
        {
            DrawBannerResizeGrips(dl, topLeft, bottomRight, borderThickness, _activePalette.PrimaryArgb);
            HandleBannerEditOverlay(topLeft, new Vector2(width, height), vpPos, vpSize, settings, now);
        }
    }

    private void HandleBannerEditOverlay(
        Vector2 topLeft,
        Vector2 size,
        Vector2 vpPos,
        Vector2 vpSize,
        Settings settings,
        double now)
    {
        ImGui.SetNextWindowPos(topLeft, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing;

        try
        {
            if (ImGui.Begin("##HH_BannerEditCapture", flags))
            {
                ImGui.InvisibleButton("##HH_BannerEditBtn", size);
                bool hovered = ImGui.IsItemHovered();
                var io = ImGui.GetIO();
                Vector2 mouse = io.MousePos;

                if (hovered && io.MouseWheel != 0f)
                {
                    int notches = io.MouseWheel > 0 ? 1 : -1;
                    int nextFont = _bannerPreviewActive ? _bannerPreviewFontSize : settings.FontSizePixels;
                    int nextOpacity = _bannerPreviewActive ? _bannerPreviewOpacity : settings.BannerOpacity;
                    if (io.KeyCtrl)
                        nextOpacity = Math.Clamp(nextOpacity + (notches * 10), BannerPresentation.MinBannerOpacity, BannerPresentation.MaxBannerOpacity);
                    else
                        nextFont = Math.Clamp(nextFont + (notches * 2), BannerPresentation.MinFontSizePixels, BannerPresentation.MaxFontSizePixels);

                    if (_bannerPreviewActive)
                    {
                        _bannerPreviewFontSize = nextFont;
                        _bannerPreviewOpacity = nextOpacity;
                    }
                    else
                    {
                        _engine.SaveBannerLayout(settings.HudX, settings.HudY, nextFont, nextOpacity);
                    }
                    _bannerEditUntil = Math.Max(_bannerEditUntil, now + 5.0);
                }

                if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    var mode = BannerPresentation.ClassifyEditHit(
                        (int)Math.Max(1, size.X),
                        (int)Math.Max(1, size.Y),
                        (int)(mouse.X - topLeft.X),
                        (int)(mouse.Y - topLeft.Y));
                    _bannerDragMode = mode;
                    _bannerDragStartMouse = mouse;
                    _bannerDragStartPos = topLeft;
                    _bannerDragStartSize = size;
                    _bannerDragStartFont = _bannerPreviewActive ? _bannerPreviewFontSize : settings.FontSizePixels;
                    _bannerPreviewActive = true;
                    _bannerPreviewHudX = settings.HudX;
                    _bannerPreviewHudY = settings.HudY;
                    _bannerPreviewFontSize = settings.FontSizePixels;
                    _bannerPreviewOpacity = settings.BannerOpacity;
                    _bannerEditUntil = Math.Max(_bannerEditUntil, now + 5.0);
                }

                if (_bannerDragMode != BannerEditDragMode.None)
                {
                    if (ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
                    {
                        Vector2 delta = mouse - _bannerDragStartMouse;

                        if (_bannerDragMode == BannerEditDragMode.Move)
                        {
                            float availW = Math.Max(1f, vpSize.X - size.X);
                            float availH = Math.Max(1f, vpSize.Y - size.Y);
                            _bannerPreviewHudX = Math.Clamp((_bannerDragStartPos.X + delta.X - vpPos.X) / availW, 0.0, 1.0);
                            _bannerPreviewHudY = Math.Clamp((_bannerDragStartPos.Y + delta.Y - vpPos.Y) / availH, 0.0, 1.0);
                        }
                        else
                        {
                            bool left = _bannerDragMode is BannerEditDragMode.ResizeLeft or BannerEditDragMode.ResizeTopLeft or BannerEditDragMode.ResizeBottomLeft;
                            bool right = _bannerDragMode is BannerEditDragMode.ResizeRight or BannerEditDragMode.ResizeTopRight or BannerEditDragMode.ResizeBottomRight;
                            bool top = _bannerDragMode is BannerEditDragMode.ResizeTop or BannerEditDragMode.ResizeTopLeft or BannerEditDragMode.ResizeTopRight;
                            bool bottom = _bannerDragMode is BannerEditDragMode.ResizeBottom or BannerEditDragMode.ResizeBottomLeft or BannerEditDragMode.ResizeBottomRight;

                            double rw = left ? (_bannerDragStartSize.X - delta.X) / Math.Max(1f, _bannerDragStartSize.X)
                                : right ? (_bannerDragStartSize.X + delta.X) / Math.Max(1f, _bannerDragStartSize.X)
                                : 1.0;
                            double rh = top ? (_bannerDragStartSize.Y - delta.Y) / Math.Max(1f, _bannerDragStartSize.Y)
                                : bottom ? (_bannerDragStartSize.Y + delta.Y) / Math.Max(1f, _bannerDragStartSize.Y)
                                : 1.0;
                            double ratio = (left || right) && (top || bottom) ? (rw + rh) * 0.5 : (left || right) ? rw : rh;
                            _bannerPreviewFontSize = Math.Clamp(
                                (int)Math.Round(_bannerDragStartFont * Math.Max(0.1, ratio)),
                                BannerPresentation.MinFontSizePixels,
                                BannerPresentation.MaxFontSizePixels);
                        }

                        _bannerEditUntil = Math.Max(_bannerEditUntil, now + 5.0);
                    }
                    else if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    {
                        if (_bannerPreviewActive)
                        {
                            _engine.SaveBannerLayout(_bannerPreviewHudX, _bannerPreviewHudY, _bannerPreviewFontSize, _bannerPreviewOpacity);
                            _bannerPreviewActive = false;
                        }
                        _bannerDragMode = BannerEditDragMode.None;
                    }
                }
            }
        }
        finally
        {
            ImGui.End();
        }
    }

    private void RenderStatusHud(AlertBannerView view, Settings settings, double now)
    {
        bool editing = now < _statusEditUntil;
        if (!editing && _statusPreviewActive)
        {
            _engine.SaveStatusPosition(_statusPreviewX, _statusPreviewY);
            _statusPreviewActive = false;
            _statusDragging = false;
        }

        double editRemaining = editing ? Math.Max(0.0, _statusEditUntil - now) : 0.0;
        StatusHudFrame frame = StatusHudPresentation.Compute(view, settings, editing, editRemaining);
        if (!frame.Visible)
        {
            if (_statusPreviewActive)
            {
                _engine.SaveStatusPosition(_statusPreviewX, _statusPreviewY);
                _statusPreviewActive = false;
            }
            _statusDragging = false;
            _textFitter.ResetWidth("status");
            _lastStatusRenderedFontSize = -1;
            _lastStatusRenderedColorArgb = 0;
            _lastStatusRenderedShowDragBox = false;
            return;
        }

        var viewport = ImGui.GetMainViewport();
        Vector2 vpPos = viewport.Pos;
        Vector2 vpSize = viewport.Size;
        if (vpSize.X <= 1f || vpSize.Y <= 1f)
            return;

        ImFontPtr font = ImGui.GetFont();
        float baseFontSize = Math.Clamp(frame.FontSizePixels, StatusHudPresentation.MinFontSizePixels, StatusHudPresentation.MaxFontSizePixels);
        string statusText = string.IsNullOrWhiteSpace(frame.Text) ? " " : frame.Text;
        bool hasHint = frame.ShowDragBox && !string.IsNullOrWhiteSpace(frame.DragHint);

        Vector2 canonTextSize = MeasureText(font, baseFontSize, DynamicTextFitter.CanonicalizeDigits(statusText));
        Vector2 canonHintSize = hasHint ? MeasureText(font, 11f, DynamicTextFitter.CanonicalizeDigits(frame.DragHint)) : Vector2.Zero;

        const float padX = 10f;
        const float padY = 4f;
        const float hintGap = 3f;
        float maxStatusW = Math.Max(64f, vpSize.X - 16f);
        float maxStatusH = Math.Max(24f, vpSize.Y - 16f);
        float computedIdealW = Math.Max(64f, Math.Max(canonTextSize.X, canonHintSize.X) + (padX * 2f));
        float clampedIdealW = Math.Min(computedIdealW, maxStatusW);

        bool resetStatusRatchet = frame.TextColorArgb != _lastStatusRenderedColorArgb
            || frame.FontSizePixels != _lastStatusRenderedFontSize
            || frame.ShowDragBox != _lastStatusRenderedShowDragBox;
        float width = Math.Min(
            maxStatusW,
            _textFitter.SmoothWidth(
                "status",
                clampedIdealW,
                now,
                shrinkDeltaThreshold: 16f,
                shrinkHoldSeconds: 1.2,
                forceReset: resetStatusRatchet));
        _lastStatusRenderedColorArgb = frame.TextColorArgb;
        _lastStatusRenderedFontSize = frame.FontSizePixels;
        _lastStatusRenderedShowDragBox = frame.ShowDragBox;

        (float Width, float Height) MeasureForFit(string s, float px)
        {
            Vector2 sz = MeasureText(font, px, s);
            return (sz.X, sz.Y);
        }

        float innerAvailW = Math.Max(32f, width - (padX * 2f));
        float availTextH = Math.Max(10f, maxStatusH - (padY * 2f) - (hasHint ? 11f + hintGap : 0f));
        FittedTextResult fittedText = _textFitter.Fit(
            "status.text",
            statusText,
            baseFontSize,
            innerAvailW,
            availTextH,
            MeasureForFit);

        FittedTextResult fittedHint = default;
        if (hasHint)
        {
            float availHintH = Math.Max(9f, maxStatusH - (padY * 2f) - fittedText.MeasuredHeight - hintGap);
            fittedHint = _textFitter.Fit(
                "status.hint",
                frame.DragHint,
                11f,
                innerAvailW,
                availHintH,
                MeasureForFit);
        }

        float height = Math.Min(
            maxStatusH,
            fittedText.MeasuredHeight + (padY * 2f) + (hasHint ? fittedHint.MeasuredHeight + hintGap : 0f));

        double effectiveStatusX = _statusPreviewActive ? _statusPreviewX : settings.StatusHudX;
        double effectiveStatusY = _statusPreviewActive ? _statusPreviewY : settings.StatusHudY;

        var computed = BannerPresentation.ComputePosition(
            (int)vpPos.X,
            (int)vpPos.Y,
            (int)vpSize.X,
            (int)vpSize.Y,
            (int)Math.Ceiling(width),
            (int)Math.Ceiling(height),
            effectiveStatusX,
            effectiveStatusY);

        Vector2 topLeft = new(computed.X, computed.Y);
        Vector2 bottomRight = new(topLeft.X + width, topLeft.Y + height);

        ImDrawListPtr dl = ImGui.GetForegroundDrawList();
        if (frame.ShowDragBox)
        {
            int dragBg = unchecked((int)((0xD0u << 24) | ((uint)_activePalette.SurfaceBaseArgb & 0x00FFFFFFu)));
            dl.AddRectFilled(topLeft, bottomRight, ArgbToImU32(dragBg), 4f);
            dl.AddRect(topLeft, bottomRight, ArgbToImU32(_activePalette.PrimaryArgb), 4f, 1.5f);
        }

        bool applyClip = frame.ShowDragBox || fittedText.Truncated || (hasHint && fittedHint.Truncated);
        if (applyClip)
        {
            Vector2 clipMin = frame.ShowDragBox ? new Vector2(topLeft.X + 2f, topLeft.Y + 1f) : topLeft;
            Vector2 clipMax = frame.ShowDragBox
                ? new Vector2(Math.Max(clipMin.X + 1f, bottomRight.X - 2f), Math.Max(clipMin.Y + 1f, bottomRight.Y - 1f))
                : bottomRight;
            dl.PushClipRect(clipMin, clipMax, true);
        }
        try
        {
            Vector2 textPos = new(topLeft.X + ((width - fittedText.MeasuredWidth) * 0.5f), topLeft.Y + padY);
            DrawOutlinedText(dl, font, fittedText.FontSize, textPos, ArgbToImU32(frame.TextColorArgb), ArgbToImU32(unchecked((int)0xE0000000)), fittedText.Text);

            if (hasHint)
            {
                Vector2 hintPos = new(topLeft.X + ((width - fittedHint.MeasuredWidth) * 0.5f), textPos.Y + fittedText.MeasuredHeight + hintGap);
                dl.AddText(font, fittedHint.FontSize, hintPos, ArgbToImU32(unchecked((int)0xFFDCE8F8)), fittedHint.Text);
            }
        }
        finally
        {
            if (applyClip)
                dl.PopClipRect();
        }

        if (editing)
        {
            ImGui.SetNextWindowPos(topLeft, ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
            ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground
                | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing;

            try
            {
                if (ImGui.Begin("##HH_StatusEditCapture", flags))
                {
                    ImGui.InvisibleButton("##HH_StatusEditBtn", new Vector2(width, height));
                    Vector2 mouse = ImGui.GetIO().MousePos;
                    if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    {
                        _statusDragging = true;
                        _statusDragStartMouse = mouse;
                        _statusDragStartPos = topLeft;
                        _statusPreviewActive = true;
                        _statusPreviewX = settings.StatusHudX;
                        _statusPreviewY = settings.StatusHudY;
                        _statusEditUntil = Math.Max(_statusEditUntil, now + 5.0);
                    }

                    if (_statusDragging)
                    {
                        if (ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
                        {
                            Vector2 delta = mouse - _statusDragStartMouse;
                            float availW = Math.Max(1f, vpSize.X - width);
                            float availH = Math.Max(1f, vpSize.Y - height);
                            _statusPreviewX = Math.Clamp((_statusDragStartPos.X + delta.X - vpPos.X) / availW, 0.0, 1.0);
                            _statusPreviewY = Math.Clamp((_statusDragStartPos.Y + delta.Y - vpPos.Y) / availH, 0.0, 1.0);
                            _statusEditUntil = Math.Max(_statusEditUntil, now + 5.0);
                        }
                        else if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                        {
                            if (_statusPreviewActive)
                            {
                                _engine.SaveStatusPosition(_statusPreviewX, _statusPreviewY);
                                _statusPreviewActive = false;
                            }
                            _statusDragging = false;
                        }
                    }
                }
            }
            finally
            {
                ImGui.End();
            }
        }
    }

    private void RenderTriageRaidHud(WatchedMemberSnapshot[] rawMembers, Settings settings)
    {
        var sorted = HealerState.SortForTriage(
            rawMembers,
            settings,
            m => _engine.IsPlayerMuted(m.Id, m.Name),
            m => _engine.CanHealMemberWithConfiguredChain(m));

        var viewport = ImGui.GetMainViewport();
        Vector2 vpPos = viewport.Pos;
        Vector2 vpSize = viewport.Size;
        if (vpSize.X <= 1f || vpSize.Y <= 1f)
            return;

        var style = ImGui.GetStyle();
        float titleBarH = Math.Max(24f, ImGui.GetFrameHeight());
        RaidHudLayout layout = RaidHudLayout.Compute(
            sorted.Length,
            vpSize.X,
            vpSize.Y,
            ImGui.GetFontSize(),
            style.WindowPadding.X,
            style.WindowPadding.Y,
            titleBarH,
            style.ItemSpacing.Y,
            settings.RaidHudScale,
            settings.RaidHudOpacity);

        if (Math.Abs(layout.Scale - _lastRenderedRaidScale) > 0.001f)
        {
            for (int i = 0; i < sorted.Length; i++)
            {
                string key = string.Create(CultureInfo.InvariantCulture, $"triage.{sorted[i].Id}");
                _textFitter.ResetScale(key + ".l");
                _textFitter.ResetScale(key + ".r");
            }
            _lastRenderedRaidScale = layout.Scale;
        }

        bool twoCols = layout.TwoColumns;
        float rowHeight = layout.RowHeight;
        float colGap = layout.ColumnGap;
        float cardWidth = layout.CardWidth;
        float panelWidth = layout.PanelWidth;
        float panelHeight = layout.PanelHeight;

        var computed = BannerPresentation.ComputePosition(
            (int)vpPos.X,
            (int)vpPos.Y,
            (int)vpSize.X,
            (int)vpSize.Y,
            (int)panelWidth,
            (int)panelHeight,
            settings.RaidHudX,
            settings.RaidHudY);
        Vector2 targetPos = new(computed.X, computed.Y);

        bool coordsOrViewportChanged = !_hasAppliedRaidPos
            || Math.Abs(settings.RaidHudX - _appliedRaidHudX) > 0.0005
            || Math.Abs(settings.RaidHudY - _appliedRaidHudY) > 0.0005
            || _appliedRaidVpPos != vpPos
            || _appliedRaidVpSize != vpSize
            || Math.Abs(panelWidth - _appliedRaidPanelSize.X) > 1.0f
            || Math.Abs(panelHeight - _appliedRaidPanelSize.Y) > 1.0f;

        if (coordsOrViewportChanged)
        {
            ImGui.SetNextWindowPos(targetPos, ImGuiCond.Always);
            _hasAppliedRaidPos = true;
            _appliedRaidHudX = settings.RaidHudX;
            _appliedRaidHudY = settings.RaidHudY;
            _appliedRaidVpPos = vpPos;
            _appliedRaidVpSize = vpSize;
            _appliedRaidWinPos = targetPos;
            _appliedRaidPanelSize = new Vector2(panelWidth, panelHeight);
        }

        ImGui.SetNextWindowSize(new Vector2(panelWidth, panelHeight), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(layout.EffectiveAlpha);

        PushEberronTheme();
        try
        {
            float alpha = layout.EffectiveAlpha;
            ImGui.PushStyleColor(ImGuiCol.TitleBg, new Vector4(SurfaceBase.X, SurfaceBase.Y, SurfaceBase.Z, Math.Clamp(SurfaceBase.W * alpha, 0.15f, 1f)));
            ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(SurfaceContainer.X, SurfaceContainer.Y, SurfaceContainer.Z, Math.Clamp(SurfaceContainer.W * alpha, 0.18f, 1f)));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(HairlineBorder.X, HairlineBorder.Y, HairlineBorder.Z, Math.Clamp(HairlineBorder.W * alpha, 0.15f, 1f)));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(style.ItemSpacing.X, layout.RowGap));
            try
            {
                float contentHeightNeeded = titleBarH + (style.WindowPadding.Y * 2f)
                    + (layout.Rows * rowHeight) + (Math.Max(0, layout.Rows - 1) * layout.RowGap) + 6f;
                ImGuiWindowFlags flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize
                    | ImGuiWindowFlags.NoSavedSettings;
                if (contentHeightNeeded <= panelHeight + 2f)
                    flags |= ImGuiWindowFlags.NoScrollbar;
                string title = sorted.Length > 6
                    ? $"Triage Raid ({sorted.Length})###HH_RaidHud"
                    : $"Triage Party ({sorted.Length})###HH_RaidHud";

                bool raidOpen = true;
                try
                {
                    if (ImGui.Begin(title, ref raidOpen, flags))
                    {
                        Vector2 curPos = ImGui.GetWindowPos();
                        bool actuallyMoved = Math.Abs(curPos.X - _appliedRaidWinPos.X) > 1.0f
                            || Math.Abs(curPos.Y - _appliedRaidWinPos.Y) > 1.0f;
                        if (actuallyMoved && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                        {
                            float availW = Math.Max(1f, vpSize.X - panelWidth);
                            float availH = Math.Max(1f, vpSize.Y - panelHeight);
                            double nx = Math.Clamp((curPos.X - vpPos.X) / availW, 0.0, 1.0);
                            double ny = Math.Clamp((curPos.Y - vpPos.Y) / availH, 0.0, 1.0);
                            _appliedRaidHudX = nx;
                            _appliedRaidHudY = ny;
                            _appliedRaidWinPos = curPos;
                            _engine.SaveRaidHudPosition(nx, ny);
                        }

                        if (sorted.Length == 0)
                        {
                            ImGui.TextColored(new Vector4(TextMuted.X, TextMuted.Y, TextMuted.Z, layout.TextAlpha), "Waiting for party...");
                        }
                        else
                        {
                            ImDrawListPtr dl = ImGui.GetWindowDrawList();
                            float pulse = 0.5f + (0.5f * (float)Math.Sin(Dh5HealerEngine.Now * Math.PI * 3.0)); // 1.5 Hz <= 3 Hz WCAG

                            for (int i = 0; i < sorted.Length; i++)
                            {
                                if (twoCols && (i % 2 == 1))
                                    ImGui.SameLine(0f, colGap);

                                ImGui.PushID(i);
                                try
                                {
                                    DrawTriageRow(dl, sorted[i], settings, layout, pulse);
                                }
                                finally
                                {
                                    ImGui.PopID();
                                }
                            }
                        }
                    }
                }
                finally
                {
                    ImGui.End();
                }

                if (!raidOpen)
                {
                    _engine.SetRaidHudEnabled(false);
                    if (!_raidHudDirty)
                        _draft.RaidHudEnabled = false;
                }
            }
            finally
            {
                ImGui.PopStyleVar();
                ImGui.PopStyleColor(3);
            }
        }
        finally
        {
            PopEberronTheme();
        }
    }

    private void DrawTriageRow(
        ImDrawListPtr dl,
        WatchedMemberSnapshot member,
        Settings settings,
        RaidHudLayout layout,
        float pulse)
    {
        float width = layout.CardWidth;
        float height = layout.RowHeight;
        float alpha = layout.EffectiveAlpha;
        bool muted = _engine.IsPlayerMuted(member.Id, member.Name);
        bool raiseLockedOut = member.IsTrulyDead && _engine.IsRaiseLockedOut(member.Id);
        bool warded = member.IsTrulyDead && member.IsRaiseWarded;
        bool healBlocked = !member.IsTrulyDead && !_engine.CanHealMemberWithConfiguredChain(member);
        bool outOfRange = member.IsOutOfRange;
        bool actionable = member.Connected && !outOfRange && (member.IsTrulyDead ? (!warded && !raiseLockedOut) : !healBlocked);
        bool nonActionable = muted || !actionable;
        bool low = !nonActionable && !member.IsDeadOrDown && !member.IsTrulyDead
            && member.MaxHitPoints > 0 && member.EffectivePercent(settings.IncludeTempHpInThreshold) <= settings.HpThresholdPercent;

        Vector2 topLeft = ImGui.GetCursorScreenPos();
        Vector2 bottomRight = new(topLeft.X + width, topLeft.Y + height);

        ImGui.InvisibleButton("##HH_RowBtn", new Vector2(width, height));
        bool hovered = ImGui.IsItemHovered();

        // Click-to-cast / select / mute interaction (zero target loss on Left-Click!)
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            if (!_engine.QuickCastOnMember(member, out _) && actionable)
            {
                _engine.SelectMember(member);
            }
        }
        else if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            if (ImGui.GetIO().KeyShift)
                _engine.FocusMember(member);
            else
                _engine.SelectMember(member);
        }
        else if (ImGui.IsItemClicked(ImGuiMouseButton.Middle))
        {
            _engine.ToggleMutePlayer(member.Id, member.Name);
        }

        uint cardBg = RaidHudLayout.ScalePackedAlpha(ImGui.ColorConvertFloat4ToU32(hovered ? SurfaceHover : SurfaceContainer), alpha);
        dl.AddRectFilled(topLeft, bottomRight, cardBg, 4f);

        // HP bar + Sovereign Gold TempHP shield cap
        float hpPct = member.MaxHitPoints > 0 ? (float)Math.Clamp(member.HitPoints / (double)member.MaxHitPoints, 0.0, 1.0) : 0f;
        float spStripH = member.MaxSpellPoints > 0 ? Math.Clamp(MathF.Ceiling(3f * layout.Scale), 2f, 5f) : 0f;
        float barBottom = bottomRight.Y - (member.MaxSpellPoints > 0 ? spStripH + 1f : 1f);
        float fillRight = topLeft.X + (width * hpPct);

        uint fillCol = RaidHudLayout.ScalePackedAlpha(muted || !member.Connected || outOfRange || healBlocked
            ? ArgbToImU32(unchecked((int)0x882A303C))
            : warded || raiseLockedOut
                ? ArgbToImU32(unchecked((int)0x99261C34))
                : member.IsTrulyDead
                    ? ArgbToImU32(unchecked((int)0xCC2A1538))
                    : member.IsIncapacitated
                        ? ArgbToImU32(unchecked((int)0xCC960A14))
                        : low
                            ? ArgbToImU32(unchecked((int)0xCCB84200))
                            : ArgbToImU32(unchecked((int)0x99235E42)), alpha);

        if (hpPct > 0.001f)
            dl.AddRectFilled(topLeft, new Vector2(fillRight, barBottom), fillCol, 4f);

        if (member.TempHitPoints > 0 && member.MaxHitPoints > 0 && !member.IsTrulyDead)
        {
            float thpFrac = (float)Math.Clamp(member.TempHitPoints / (double)member.MaxHitPoints, 0.04, 0.35);
            float capW = Math.Min(width * thpFrac, Math.Max(6f, width - (fillRight - topLeft.X)));
            float capX = Math.Min(bottomRight.X - capW, fillRight);
            dl.AddRectFilled(
                new Vector2(capX, topLeft.Y + 2f),
                new Vector2(capX + capW, barBottom - 2f),
                RaidHudLayout.ScalePackedAlpha(ArgbToImU32(unchecked((int)0xDDF5C542)), alpha),
                2f);
        }

        // Astral Blue SP micro-sliver along bottom of card
        if (member.MaxSpellPoints > 0)
        {
            float spPct = (float)Math.Clamp(member.SpellPoints / (double)member.MaxSpellPoints, 0.0, 1.0);
            float spTop = bottomRight.Y - spStripH;
            dl.AddRectFilled(
                new Vector2(topLeft.X + 2f, spTop),
                new Vector2(bottomRight.X - 2f, bottomRight.Y - 1f),
                RaidHudLayout.ScalePackedAlpha(ArgbToImU32(unchecked((int)0xAA10131A)), alpha));
            if (spPct > 0.001f)
            {
                dl.AddRectFilled(
                    new Vector2(topLeft.X + 2f, spTop),
                    new Vector2(topLeft.X + 2f + ((width - 4f) * spPct), bottomRight.Y - 1f),
                    RaidHudLayout.ScalePackedAlpha(ArgbToImU32(unchecked((int)0xFF4DA6FF)), alpha));
            }
        }

        // Border with calm-vs-urgent <=1.5Hz pulse for actionable Incap / Low HP only
        uint borderCol;
        float borderThick = 1f;
        if (member.IsIncapacitated && !nonActionable)
        {
            borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.25f + (0.55f * pulse), 0.28f, 1f));
            borderThick = 2f;
        }
        else if (member.IsTrulyDead && !muted && !warded && !outOfRange)
        {
            borderCol = ArgbToImU32(BannerPresentation.SoulstoneBorderArgb);
            borderThick = raiseLockedOut ? 1f : 1.5f;
        }
        else if (low)
        {
            borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.72f + (0.18f * pulse), 0.28f, 1f));
            borderThick = 1.5f;
        }
        else
        {
            borderCol = ImGui.ColorConvertFloat4ToU32(HairlineBorder);
        }
        borderCol = RaidHudLayout.ScalePackedAlpha(borderCol, alpha);
        dl.AddRect(topLeft, bottomRight, borderCol, 4f, borderThick);

        // CVD-safe badge + name + right-aligned status / HP text
        string badge = muted ? "[MUTE] "
            : !member.Connected ? "[OFF] "
            : warded ? "[WARDED] "
            : raiseLockedOut ? "[RAISING] "
            : outOfRange ? "[RANGE] "
            : healBlocked ? "[NO HEAL] "
            : member.IsTrulyDead ? "[X DEAD] "
            : member.IsIncapacitated ? "[+ INCAP] "
            : low ? "[v LOW] "
            : "";

        string leftLabel = $"{badge}{member.Name}";
        string rightLabel = warded ? "WARDED"
            : raiseLockedOut ? "RAISING"
            : outOfRange ? "OUT OF RANGE"
            : healBlocked ? "NO HEAL"
            : member.IsTrulyDead ? "RAISE"
            : member.TempHitPoints > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{member.Percent:0}% +{member.TempHitPoints}")
                : string.Create(CultureInfo.InvariantCulture, $"{member.Percent:0}%");

        uint labelCol = RaidHudLayout.ScalePackedAlpha(
            nonActionable ? ImGui.ColorConvertFloat4ToU32(TextMuted) : ImGui.ColorConvertFloat4ToU32(TextPrimary),
            layout.TextAlpha);
        ImFontPtr font = ImGui.GetFont();
        float rowPadX = Math.Clamp(7f * layout.Scale, 4f, 14f);
        float innerRowW = Math.Max(40f, width - (rowPadX * 2f));
        float centerAreaH = Math.Max(10f, barBottom - topLeft.Y);
        float availTextH = Math.Max(8f, centerAreaH - 3f);
        float baseRowFontPx = layout.BaseRowFontSize;
        string slotBaseKey = string.Create(CultureInfo.InvariantCulture, $"triage.{member.Id}");

        (float Width, float Height) MeasureForFit(string s, float px)
        {
            Vector2 sz = MeasureText(font, px, s);
            return (sz.X, sz.Y);
        }

        // Fit right-aligned status / HP readout first (capped at 44% of inner row width via canonical-digit fit),
        // then allocate all remaining space to the full badge + player name (no arbitrary 12-char chop).
        float rightMaxW = Math.Max(24f, innerRowW * 0.44f);
        FittedTextResult fittedRight = _textFitter.Fit(
            slotBaseKey + ".r",
            rightLabel,
            baseRowFontPx,
            rightMaxW,
            availTextH,
            MeasureForFit);

        float leftAvailW = Math.Max(20f, innerRowW - fittedRight.MeasuredWidth - 8f);
        FittedTextResult fittedLeft = _textFitter.Fit(
            slotBaseKey + ".l",
            leftLabel,
            baseRowFontPx,
            leftAvailW,
            availTextH,
            MeasureForFit);

        float leftY = topLeft.Y + Math.Max(1f, (centerAreaH - fittedLeft.MeasuredHeight) * 0.5f);
        float rightY = topLeft.Y + Math.Max(1f, (centerAreaH - fittedRight.MeasuredHeight) * 0.5f);

        Vector2 rowClipMin = topLeft + new Vector2(3f, 1f);
        Vector2 rowClipMax = new(
            Math.Max(rowClipMin.X + 1f, bottomRight.X - 3f),
            Math.Max(rowClipMin.Y + 1f, bottomRight.Y - 1f));
        dl.PushClipRect(rowClipMin, rowClipMax, true);
        try
        {
            dl.AddText(font, fittedLeft.FontSize, new Vector2(topLeft.X + rowPadX, leftY), labelCol, fittedLeft.Text);
            dl.AddText(font, fittedRight.FontSize, new Vector2(bottomRight.X - fittedRight.MeasuredWidth - rowPadX, rightY), labelCol, fittedRight.Text);
        }
        finally
        {
            dl.PopClipRect();
        }

        if (hovered)
        {
            string slotText = member.PartySlotIndex == 0 ? "Self" : member.PartySlotIndex > 0 ? $"Slot F{member.PartySlotIndex}" : "Focus";
            string thpLine = member.TempHitPoints > 0 ? $" (+{member.TempHitPoints} THP)" : "";
            string spLine = member.MaxSpellPoints > 0 ? $"\nSP: {member.SpellPoints}/{member.MaxSpellPoints}" : "";
            string stateLine = warded ? "Dead (Resurrect Warded — cannot raise)"
                : raiseLockedOut ? string.Create(CultureInfo.InvariantCulture, $"Dead (Raising — lockout {_engine.GetRaiseLockoutRemainingSeconds(member.Id):0.0}s)")
                : member.IsTrulyDead ? "Dead (Soulstone - Raise Dead)"
                : member.IsIncapacitated ? "Incapacitated (Healable!)"
                : !member.Connected ? "Disconnected"
                : muted ? "Muted (session)"
                : "Alive";

            string rangeLine = "";
            if (member.DistanceMeters is double dist)
            {
                rangeLine = settings.MaxCastRangeMeters > 0.0
                    ? string.Create(CultureInfo.InvariantCulture, $"\nDistance: {dist:0.#}m / {settings.MaxCastRangeMeters:0.#}m{(outOfRange ? " [OUT OF RANGE]" : "")}")
                    : string.Create(CultureInfo.InvariantCulture, $"\nDistance: {dist:0.#}m (range filter off)");
            }
            else if (outOfRange)
            {
                rangeLine = string.Create(CultureInfo.InvariantCulture, $"\nDistance: Out of entity bubble / > {settings.MaxCastRangeMeters:0.#}m [OUT OF RANGE]");
            }

            string healProfileLine = LifeStatusEvaluator.FormatHealingProfileTooltipLines(member, healBlocked);

            ImGui.SetTooltip(
                $"{member.Name} [{slotText}] — {stateLine}\nHP: {member.HitPoints}/{member.MaxHitPoints}{thpLine}{spLine}{rangeLine}{healProfileLine}\nLeft-Click: Targetless Heal/Raise • Right-Click: Select (Shift: Focus) • Middle-Click: Mute");
        }
    }

    private void RenderMainWindow(AlertBannerView view, Settings live, WatchedMemberSnapshot[] members, double now)
    {
        PushEberronTheme();
        try
        {
            float uiScale = GetUiScale();
            Vector2 vpSize = ImGui.GetMainViewport().Size;
            float initW = Math.Min(640f * uiScale, Math.Max(420f, vpSize.X - 40f));
            float initH = Math.Min(560f * uiScale, Math.Max(360f, vpSize.Y - 40f));
            ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
            bool visible = _plugin.WindowVisible;
            try
            {
                if (!ImGui.Begin("Healers Helper — Eberron Triage & Settings###HH_MainWindow", ref visible, ImGuiWindowFlags.NoCollapse))
                {
                    _plugin.WindowVisible = visible;
                    return;
                }
                _plugin.WindowVisible = visible;

                // Live status strip
                int saved = Math.Max(0, view.PeopleSaved);
                string rank = HealerStats.RankForSaves(saved);
                ImGui.TextColored(live.PluginEnabled ? EmeraldHealthy : CrimsonAlert, live.PluginEnabled ? "Plugin: ON" : "Plugin: OFF");
                ImGui.SameLine(0f, 14f);
                ImGui.TextColored(live.HudEnabled ? EmeraldHealthy : AmberWarn, live.HudEnabled ? "Banner: ON" : "Banner: OFF");
                ImGui.SameLine(0f, 14f);
                ImGui.TextColored(live.RaidHudEnabled ? EmeraldHealthy : TextMuted, live.RaidHudEnabled ? "Raid HUD: ON" : "Raid HUD: OFF");
                ImGui.SameLine(0f, 14f);
                ImGui.TextColored(SovereignGold, $"Saved: {saved} ({rank})");
                ImGui.SameLine(0f, 14f);
                double scanMs = _engine.LastScanDurationMs;
                ImGui.TextColored(scanMs > 100.0 ? AmberWarn : TextMuted, string.Create(CultureInfo.InvariantCulture, $"Scan: {scanMs:0.0}ms"));

                TextColoredWrapped(TextMuted, FormatGamificationSummary(live));
                if (!string.IsNullOrWhiteSpace(view.StatusLine))
                    TextColoredWrapped(TextPrimary, $"{view.StatusLine}  |  {view.TargetingStatus}");

                ImGui.Separator();

                // Quick action row (auto-wraps cleanly at high DPI / narrow windows)
                string pluginBtnLabel = live.PluginEnabled ? "Disable Plugin" : "Enable Plugin";
                if (ImGui.Button(pluginBtnLabel, CalcButtonSize(pluginBtnLabel)))
                {
                    _engine.TogglePluginEnabled();
                    _draft.PluginEnabled = _engine.ReadSettingsSnapshot().PluginEnabled;
                    _pluginEnabledDirty = false;
                }
                string bannerBtnLabel = live.HudEnabled ? "Banner: ON" : "Banner: OFF";
                SameLineWrapIfNeeded(bannerBtnLabel);
                if (ImGui.Button(bannerBtnLabel, CalcButtonSize(bannerBtnLabel)))
                {
                    _engine.ToggleBannerHud();
                    _draft.HudEnabled = _engine.ReadSettingsSnapshot().HudEnabled;
                    _hudEnabledDirty = false;
                }
                SameLineWrapIfNeeded("Cycle Mode");
                if (ImGui.Button("Cycle Mode", CalcButtonSize("Cycle Mode")))
                {
                    _engine.CycleMode();
                    _draft.Mode = _engine.ReadSettingsSnapshot().Mode;
                    _modeDirty = false;
                }
                SameLineWrapIfNeeded("Focus Target");
                if (ImGui.Button("Focus Target", CalcButtonSize("Focus Target"))) _engine.FocusCurrentTarget();
                SameLineWrapIfNeeded("Target Critical");
                if (ImGui.Button("Target Critical", CalcButtonSize("Target Critical"))) _engine.TargetCriticalNow();
                SameLineWrapIfNeeded("Quick-Cast");
                if (ImGui.Button("Quick-Cast", CalcButtonSize("Quick-Cast")))
                {
                    _engine.QuickCastCriticalNow(out string res);
                    _settingsStatus = res;
                }

                if (ImGui.Button("Preview Banner", CalcButtonSize("Preview Banner"))) _previewStart = now;
                SameLineWrapIfNeeded("Move / Resize Banner");
                if (ImGui.Button("Move / Resize Banner", CalcButtonSize("Move / Resize Banner"))) _bannerEditUntil = now + EditDurationSeconds;
                SameLineWrapIfNeeded("Move Status");
                if (ImGui.Button("Move Status", CalcButtonSize("Move Status"))) _statusEditUntil = now + EditDurationSeconds;
                SameLineWrapIfNeeded("Copy Chat Card");
                if (ImGui.Button("Copy Chat Card", CalcButtonSize("Copy Chat Card")))
                {
                    _engine.CopyChatScorecard();
                    _settingsStatus = "Copied ASCII scorecard to clipboard.";
                }
                SameLineWrapIfNeeded("Reset Saved");
                if (ImGui.Button("Reset Saved", CalcButtonSize("Reset Saved")))
                {
                    _engine.ResetPeopleSaved();
                    _settingsStatus = "Reset People Saved and healer records to 0.";
                }

                ImGui.Separator();

                // 5 Accent-Underlined Settings Tabs
                if (ImGui.BeginTabBar("HH_SettingsTabs"))
                {
                    try
                    {
                        if (ImGui.BeginTabItem("Triage"))
                        {
                            try { RenderTriageTab(members); }
                            finally { ImGui.EndTabItem(); }
                        }
                        if (ImGui.BeginTabItem("Saves"))
                        {
                            try { RenderSavesTab(live); }
                            finally { ImGui.EndTabItem(); }
                        }
                        if (ImGui.BeginTabItem("HUD & Colors"))
                        {
                            try { RenderHudAndColorsTab(); }
                            finally { ImGui.EndTabItem(); }
                        }
                        if (ImGui.BeginTabItem("Targeting & Quick-Cast"))
                        {
                            try { RenderTargetingAndQuickCastTab(live, now); }
                            finally { ImGui.EndTabItem(); }
                        }
                        if (ImGui.BeginTabItem("Hotkeys"))
                        {
                            try { RenderHotkeysTab(); }
                            finally { ImGui.EndTabItem(); }
                        }
                    }
                    finally
                    {
                        ImGui.EndTabBar();
                    }
                }

                ImGui.Separator();
                TextColoredWrapped(SovereignGold, _settingsStatus);

                if (ImGui.Button("Save Settings", CalcButtonSize("Save Settings", minWidth: 110f, minHeight: 28f)))
                {
                    SaveDraftSettings();
                }
                ImGui.SameLine();
                if (ImGui.Button("Revert", CalcButtonSize("Revert", minWidth: 80f, minHeight: 28f)))
                {
                    _draft = _engine.GetSettings();
                    _draftRevision = _engine.SettingsRevision;
                    ClearDirtyFlags();
                    _recordingHotkeyIndex = -1;
                    _settingsStatus = "Reverted unsaved changes.";
                }
            }
            finally
            {
                ImGui.End();
            }
        }
        finally
        {
            PopEberronTheme();
        }
    }

    private void ClearDirtyFlags()
    {
        _draftDirty = false;
        _pluginEnabledDirty = false;
        _hudEnabledDirty = false;
        _modeDirty = false;
        _raidHudDirty = false;
        _raidHudStyleDirty = false;
        _positionsResetPending = false;
        _focusEditedInDraft = false;
        _fontOrOpacityEditedInDraft = false;
    }

    private void RenderTriageTab(WatchedMemberSnapshot[] members)
    {
        bool enabled = _draft.PluginEnabled;
        if (ImGui.Checkbox("Plugin enabled (master)", ref enabled))
        {
            _draft.PluginEnabled = enabled;
            _pluginEnabledDirty = true;
            _draftDirty = true;
        }
        ImGui.SameLine(0f, 18f);
        int modeIdx = (int)_draft.Mode;
        ImGui.PushItemWidth(ScaledItemWidth(140f));
        try
        {
            if (ImGui.Combo("Tracking Mode", ref modeIdx, ModeLabels, ModeLabels.Length))
            {
                _draft.Mode = (TrackingMode)modeIdx;
                _modeDirty = true;
                _draftDirty = true;
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        bool includeSelf = _draft.IncludeSelfInPartyMode;
        if (ImGui.Checkbox("Include self in Party mode", ref includeSelf))
        {
            _draft.IncludeSelfInPartyMode = includeSelf;
            _draftDirty = true;
        }
        ImGui.SameLine(0f, 16f);
        bool suppressTown = _draft.SuppressAlertsInTown;
        if (ImGui.Checkbox("Suppress alerts in town", ref suppressTown))
        {
            _draft.SuppressAlertsInTown = suppressTown;
            _draftDirty = true;
        }

        ImGui.PushItemWidth(ScaledItemWidth(160f));
        try
        {
            int hpPct = _draft.HpThresholdPercent;
            if (ImGui.SliderInt("Alert HP %", ref hpPct, 5, 95))
            {
                _draft.HpThresholdPercent = hpPct;
                _draftDirty = true;
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        if (ImGui.CollapsingHeader("Advanced Triage"))
        {
            bool includeTempHp = _draft.IncludeTempHpInThreshold;
            if (ImGui.Checkbox("Count Temp HP in alert threshold", ref includeTempHp))
            {
                _draft.IncludeTempHpInThreshold = includeTempHp;
                _draftDirty = true;
            }

            ImGui.PushItemWidth(ScaledItemWidth(160f));
            try
            {
                int hyst = _draft.RecoveryHysteresisPercent;
                if (ImGui.SliderInt("Recovery Hysteresis %", ref hyst, 0, 20))
                {
                    _draft.RecoveryHysteresisPercent = hyst;
                    _draftDirty = true;
                }

                int deadSec = _draft.DeadAlertSeconds;
                if (ImGui.SliderInt("Dead / Soulstone Alert (s)", ref deadSec, 0, 60))
                {
                    _draft.DeadAlertSeconds = deadSec;
                    _draftDirty = true;
                }

                int maxAlert = _draft.MaxAlertSeconds;
                if (ImGui.SliderInt("Max Alert Timeout (s, 0=inf)", ref maxAlert, 0, 120))
                {
                    _draft.MaxAlertSeconds = maxAlert;
                    _draftDirty = true;
                }

                int fallbackDeathHp = _draft.FallbackDeathHp;
                if (ImGui.DragInt("Fallback Death HP (no LifeState, 0=off)", ref fallbackDeathHp, 10f, LifeStatusEvaluator.MinFallbackDeathHp, LifeStatusEvaluator.MaxFallbackDeathHp, "%d"))
                {
                    _draft.FallbackDeathHp = Math.Clamp(fallbackDeathHp, LifeStatusEvaluator.MinFallbackDeathHp, LifeStatusEvaluator.MaxFallbackDeathHp);
                    _draftDirty = true;
                }
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(
                        "Out-of-range death HP cutoff when live DDO LifeState and HitPoints_IncapacitatedBonus are unavailable.\n" +
                        "Live LifeState (Incapacitated vs Dead) ALWAYS overrides this in entity range (even at -300+ HP).\n" +
                        "Set to 0 to disable HP-only death fallback.");
                }
            }
            finally
            {
                ImGui.PopItemWidth();
            }
        }

        ImGui.Separator();
        TextColoredWrapped(SovereignGold, "Party / Raid Roster (click Mute for Pale Master undead shrouds / self-sufficient tanks):");
        var mutedNames = _engine.GetMutedPlayerNames();
        if (mutedNames.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Clear All Mutes"))
                _engine.ClearMutedPlayers();
        }

        if (members.Length == 0)
        {
            ImGui.TextColored(TextMuted, "No party or character data yet.");
            return;
        }

        for (int i = 0; i < members.Length; i++)
        {
            var m = members[i];
            ImGui.PushID(i);
            try
            {
                bool isMuted = _engine.IsPlayerMuted(m.Id, m.Name);
                bool raiseLocked = m.IsTrulyDead && _engine.IsRaiseLockedOut(m.Id);
                string slot = m.PartySlotIndex == 0 ? "Self" : m.PartySlotIndex > 0 ? $"F{m.PartySlotIndex}" : "Ext";
                string state = m.IsTrulyDead && m.IsRaiseWarded ? "WARDED"
                    : raiseLocked ? "RAISING"
                    : m.IsTrulyDead ? "DEAD (Soulstone)"
                    : m.IsIncapacitated ? "INCAP (Healable)"
                    : !m.Connected ? "OFFLINE"
                    : string.Create(CultureInfo.InvariantCulture, $"{m.Percent:0}%");
                string thp = m.TempHitPoints > 0 ? $" +{m.TempHitPoints} THP" : "";
                string tags = "";
                bool rosterHealBlocked = !m.IsTrulyDead && !_engine.CanHealMemberWithConfiguredChain(m);
                bool rosterActionable = m.Connected && !m.IsOutOfRange && (m.IsTrulyDead ? (!m.IsRaiseWarded && !raiseLocked) : !rosterHealBlocked);
                if (m.IsOutOfRange) tags += " [RANGE]";
                if (rosterHealBlocked) tags += " [NO HEAL]";
                if (isMuted) tags += " [MUTED]";

                Vector4 col = isMuted || !rosterActionable ? TextMuted
                    : m.IsTrulyDead ? SpectralViolet
                    : m.IsIncapacitated ? CrimsonAlert
                    : EmeraldHealthy;

                if (ImGui.SmallButton(isMuted ? "Unmute" : "Mute"))
                    _engine.ToggleMutePlayer(m.Id, m.Name);
                ImGui.SameLine();
                if (ImGui.SmallButton("Focus"))
                {
                    _engine.FocusMember(m);
                    _draft.Mode = TrackingMode.SinglePlayer;
                    _draft.FocusedPlayerId = m.Id;
                    _draft.FocusedPlayerName = m.Name;
                    _focusEditedInDraft = false;
                    _modeDirty = false;
                }
                ImGui.SameLine();
                ImGui.TextColored(col, $"[{slot}] {m.Name}: {m.HitPoints}/{m.MaxHitPoints}{thp} ({state}){tags}");
            }
            finally
            {
                ImGui.PopID();
            }
        }
    }

    private void RenderSavesTab(Settings live)
    {
        ImGui.PushItemWidth(ScaledItemWidth(160f));
        try
        {
            float saveWin = (float)_draft.SaveWindowSeconds;
            if (ImGui.SliderFloat("Save Window (s)", ref saveWin, 1.0f, 15.0f, "%.1f"))
            {
                _draft.SaveWindowSeconds = Math.Round(saveWin, 1);
                _draftDirty = true;
            }

            float castWin = (float)_draft.SelfCastWindowSeconds;
            if (ImGui.SliderFloat("Self-Cast Attribution Window (s)", ref castWin, 1.0f, 15.0f, "%.1f"))
            {
                _draft.SelfCastWindowSeconds = Math.Round(castWin, 1);
                _draftDirty = true;
            }

            int minHeal = _draft.MinHealDelta;
            if (ImGui.SliderInt("Min Heal Delta (HP)", ref minHeal, 1, 200))
            {
                _draft.MinHealDelta = minHeal;
                _draftDirty = true;
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        bool showNotice = _draft.ShowSavedNotice;
        if (ImGui.Checkbox("Show 'SAVED!' banner notice", ref showNotice))
        {
            _draft.ShowSavedNotice = showNotice;
            _draftDirty = true;
        }

        bool showRank = _draft.ShowRankOnStatusHud;
        if (ImGui.Checkbox("Show prestige rank on Status HUD", ref showRank))
        {
            _draft.ShowRankOnStatusHud = showRank;
            _draftDirty = true;
        }

        ImGui.Separator();
        ImGui.TextColored(SovereignGold, "Live Healer Records:");
        ImGui.Text($"People Saved: {live.PeopleSaved} ({HealerStats.RankForSaves(live.PeopleSaved)})");
        ImGui.Text($"Current Streak: {live.CurrentSaveStreak}  |  Best Streak: {live.BestSaveStreak}  |  1% Club: {live.OnePercentClubSaves}");
        if (live.ClosestCallPreHealHp > 0 && !string.IsNullOrWhiteSpace(live.ClosestCallPlayerName))
            ImGui.Text($"Closest Call: {live.ClosestCallPlayerName} at {live.ClosestCallPreHealPercent:0.#}% ({live.ClosestCallPreHealHp} HP)");
        if (live.ReflexSampleCount > 0 && live.BestReflexMs > 0)
            ImGui.Text($"Reflex: {live.AvgReflexMs} ms avg ({live.BestReflexMs} ms best, {live.ReflexSampleCount} samples)");
        if (live.BiggestOverkillSaved > 0)
            ImGui.Text($"Biggest Overkill Prevented: +{live.BiggestOverkillSaved} HP");
    }

    private void RenderHudAndColorsTab()
    {
        bool hudEnabled = _draft.HudEnabled;
        if (ImGui.Checkbox("Enable center alert banner", ref hudEnabled))
        {
            _draft.HudEnabled = hudEnabled;
            _hudEnabledDirty = true;
            _draftDirty = true;
        }
        ImGui.SameLine(0f, 16f);
        bool statusHud = _draft.StatusHudEnabled;
        if (ImGui.Checkbox("Status HUD enabled", ref statusHud))
        {
            _draft.StatusHudEnabled = statusHud;
            _draftDirty = true;
        }

        ImGui.PushItemWidth(ScaledItemWidth(240f));
        try
        {
            int themeIdx = Math.Clamp((int)_draft.Theme, 0, ThemeLabels.Length - 1);
            if (ImGui.Combo("UI Theme (DDO x M3)", ref themeIdx, ThemeLabels, ThemeLabels.Length))
            {
                _draft.Theme = (UiTheme)themeIdx;
                _activePalette = UiThemePalette.For(_draft.Theme);
                _draftDirty = true;
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        ImGui.Separator();
        ImGui.TextColored(SovereignGold, "Triage Raid HUD (Always-On Party / Raid Panel):");
        bool raidHudSectionToggle = _draft.RaidHudEnabled;
        if (ImGui.Checkbox("Show Triage Raid HUD###HH_RaidHudSectionToggle", ref raidHudSectionToggle))
        {
            _draft.RaidHudEnabled = raidHudSectionToggle;
            _raidHudDirty = true;
            _draftDirty = true;
        }
        ImGui.SameLine(0f, 12f);
        if (ImGui.SmallButton("Reset Size & Opacity"))
        {
            _draft.RaidHudScale = Settings.DefaultRaidHudScale;
            _draft.RaidHudOpacity = Settings.DefaultRaidHudOpacity;
            _raidHudStyleDirty = true;
            _draftDirty = true;
            _settingsStatus = "Triage Raid HUD size & opacity reset to defaults. Click Save to apply.";
        }

        ImGui.PushItemWidth(ScaledItemWidth(180f));
        try
        {
            float raidScale = (float)_draft.RaidHudScale;
            if (ImGui.SliderFloat("Triage HUD Scale (Size)", ref raidScale, (float)Settings.MinRaidHudScale, (float)Settings.MaxRaidHudScale, "%.2fx"))
            {
                _draft.RaidHudScale = Math.Clamp(Math.Round(raidScale, 2), Settings.MinRaidHudScale, Settings.MaxRaidHudScale);
                _raidHudStyleDirty = true;
                _draftDirty = true;
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Scales Triage Raid HUD row height, panel width, and text size smoothly (0.60x - 2.00x). Previews live; click Save to persist.");
            }

            int raidOpacityPct = SettingsInput.RaidHudOpacityToPercent(_draft.RaidHudOpacity);
            if (ImGui.SliderInt("Triage HUD Opacity", ref raidOpacityPct, Settings.MinRaidHudOpacityPercent, Settings.MaxRaidHudOpacityPercent, "%d%%"))
            {
                _draft.RaidHudOpacity = SettingsInput.RaidHudOpacityFromPercent(raidOpacityPct);
                _raidHudStyleDirty = true;
                _draftDirty = true;
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Adjusts Triage Raid HUD background, card, and border opacity (15% - 100%). Previews live; click Save to persist.");
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        ImGui.Separator();
        ImGui.TextColored(SovereignGold, "Center Alert Banner:");
        ImGui.PushItemWidth(ScaledItemWidth(160f));
        try
        {
            int fontPx = _draft.FontSizePixels;
            if (ImGui.SliderInt("Banner Font (18-140 px)", ref fontPx, 18, 140))
            {
                _draft.FontSizePixels = fontPx;
                _fontOrOpacityEditedInDraft = true;
                _draftDirty = true;
            }

            int opacity = _draft.BannerOpacity;
            if (ImGui.SliderInt("Banner Opacity (20-255)", ref opacity, 20, 255))
            {
                _draft.BannerOpacity = opacity;
                _fontOrOpacityEditedInDraft = true;
                _draftDirty = true;
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        if (ImGui.Button("Reset HUD Positions"))
        {
            _draft.HudX = 0.50;
            _draft.HudY = 0.42;
            _draft.StatusHudX = 0.50;
            _draft.StatusHudY = 0.76;
            _draft.RaidHudX = 0.02;
            _draft.RaidHudY = 0.25;
            _positionsResetPending = true;
            _draftDirty = true;
            _settingsStatus = "HUD positions reset to defaults. Click Save to apply.";
        }

        ImGui.Separator();
        if (ImGui.CollapsingHeader("Advanced Banner & Colors"))
        {
            bool flash = _draft.FlashBanner;
            if (ImGui.Checkbox("Flash banner", ref flash))
            {
                _draft.FlashBanner = flash;
                _draftDirty = true;
            }
            ImGui.SameLine(0f, 16f);
            bool hpBar = _draft.ShowBannerHpBar;
            if (ImGui.Checkbox("Show spatial HP bar strip", ref hpBar))
            {
                _draft.ShowBannerHpBar = hpBar;
                _draftDirty = true;
            }
            ImGui.SameLine(0f, 16f);
            bool sound = _draft.SoundOnAlert;
            if (ImGui.Checkbox("Sound on alert", ref sound))
            {
                _draft.SoundOnAlert = sound;
                _draftDirty = true;
            }

            ImGui.PushItemWidth(ScaledItemWidth(160f));
            try
            {
                int flashMs = _draft.FlashIntervalMs;
                if (ImGui.SliderInt("Flash Interval (ms)", ref flashMs, 100, 1000))
                {
                    _draft.FlashIntervalMs = flashMs;
                    _draftDirty = true;
                }

                int statusPx = _draft.StatusFontSizePixels;
                if (ImGui.SliderInt("Status HUD Font (9-48 px)", ref statusPx, 9, 48))
                {
                    _draft.StatusFontSizePixels = statusPx;
                    _draftDirty = true;
                }
            }
            finally
            {
                ImGui.PopItemWidth();
            }

            ImGui.TextColored(SovereignGold, "Banner Colors (6 Swatches):");
            _draft.LowHpBgHex = RenderHexColorPicker("Low HP Background", _draft.LowHpBgHex, Settings.DefaultLowHpBgHex);
            _draft.LowHpBorderHex = RenderHexColorPicker("Low HP Border", _draft.LowHpBorderHex, Settings.DefaultLowHpBorderHex);
            _draft.CriticalBgHex = RenderHexColorPicker("Critical / Incap Background", _draft.CriticalBgHex, Settings.DefaultCriticalBgHex);
            _draft.CriticalBorderHex = RenderHexColorPicker("Critical / Incap Border", _draft.CriticalBorderHex, Settings.DefaultCriticalBorderHex);
            _draft.BannerTextHex = RenderHexColorPicker("Banner Text", _draft.BannerTextHex, Settings.DefaultBannerTextHex);
            _draft.FlashAltBgHex = RenderHexColorPicker("Flash Alternate Background", _draft.FlashAltBgHex, Settings.DefaultFlashAltBgHex);

            if (ImGui.Button("Reset Colors"))
            {
                _draft.ResetBannerColors();
                _draftDirty = true;
                _settingsStatus = "Banner colors restored to defaults. Click Save to apply.";
            }
        }
    }

    private void RenderTargetingAndQuickCastTab(Settings live, double now)
    {
        bool autoTarget = _draft.AutoTargetOnAlert;
        if (ImGui.Checkbox("Auto-target critical player on alert", ref autoTarget))
        {
            _draft.AutoTargetOnAlert = autoTarget;
            _draftDirty = true;
        }

        ImGui.PushItemWidth(ScaledItemWidth(180f));
        try
        {
            float maxRange = (float)_draft.MaxCastRangeMeters;
            if (ImGui.SliderFloat("Max Cast Range (m, 0=off)", ref maxRange, 0.0f, (float)Settings.MaxCastRangeLimitMeters, "%.0f m"))
            {
                _draft.MaxCastRangeMeters = Math.Round(maxRange, 1);
                _draftDirty = true;
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(
                    "Skip alerts, auto-target, and Quick-Cast for allies beyond this range (default 30m).\n" +
                    "Set to 0 (or /hh range off) to disable distance filtering.");
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        TextColoredWrapped(SovereignGold, _engine.GetRaidKeymapSummary());

        ImGui.Separator();
        TextColoredWrapped(SovereignGold, "Priority Cooldown Quick-Cast Rotation (manual click / hotkey / /hh heal — never drops Boss/Tank target):");
        TextColoredWrapped(TextMuted, "Tries #1 -> #N in order, skipping skills on server/local cooldown, 0 charges, or low SP.");

        Dh5HealerEngine.QuickCastReadinessSnapshot readinessSnap = _engine.GetQuickCastReadinessSnapshot();

        RenderPriorityRotationSection(
            title: "Quick-Heal Priority Rotation",
            isRaise: false,
            entries: _draft.QuickHealPriority,
            liveEntries: live.QuickHealPriority,
            liveReadiness: readinessSnap.HealReadiness,
            capturedAtMono: readinessSnap.CapturedAtMono,
            now: now,
            setter: updated => _draft.QuickHealPriority = updated,
            ref _quickAddHealBar,
            ref _quickAddHealSlot);

        if (ImGui.CollapsingHeader("Quick-Raise Priority Rotation###HH_QuickRaiseRotation"))
        {
            RenderPriorityRotationSection(
                title: null,
                isRaise: true,
                entries: _draft.QuickRaisePriority,
                liveEntries: live.QuickRaisePriority,
                liveReadiness: readinessSnap.RaiseReadiness,
                capturedAtMono: readinessSnap.CapturedAtMono,
                now: now,
                setter: updated => _draft.QuickRaisePriority = updated,
                ref _quickAddRaiseBar,
                ref _quickAddRaiseSlot);
        }

        ImGui.Separator();
        RenderSearchableAbilityPicker();

        ImGui.Separator();
        if (ImGui.CollapsingHeader("Legacy Single-Slot Fallback & Advanced Targeting"))
        {
            TextColoredWrapped(TextMuted, "Used automatically when the matching Priority Rotation above is empty. Set Bar 1-20 for Hotbar mode, or Bar=0 + Spell DID for direct InvokeAction.");
            ImGui.PushItemWidth(ScaledItemWidth(130f));
            try
            {
                int healBar = _draft.QuickHealHotbar;
                if (ImGui.SliderInt("Quick-Heal Bar (0=Spell/Off, 1-20)", ref healBar, 0, 20))
                {
                    _draft.QuickHealHotbar = healBar;
                    _draftDirty = true;
                }
                ImGui.SameLine(0f, 12f);
                int healSlot = _draft.QuickHealSlot;
                if (ImGui.SliderInt("Heal Slot (1-10)", ref healSlot, 1, 10))
                {
                    _draft.QuickHealSlot = healSlot;
                    _draftDirty = true;
                }

                int raiseBar = _draft.QuickRaiseHotbar;
                if (ImGui.SliderInt("Quick-Raise Bar (0=Spell/Off, 1-20)", ref raiseBar, 0, 20))
                {
                    _draft.QuickRaiseHotbar = raiseBar;
                    _draftDirty = true;
                }
                ImGui.SameLine(0f, 12f);
                int raiseSlot = _draft.QuickRaiseSlot;
                if (ImGui.SliderInt("Raise Slot (1-10)", ref raiseSlot, 1, 10))
                {
                    _draft.QuickRaiseSlot = raiseSlot;
                    _draftDirty = true;
                }
            }
            finally
            {
                ImGui.PopItemWidth();
            }

            ImGui.Separator();
            ImGui.PushItemWidth(ScaledItemWidth(160f));
            try
            {
                int methodIdx = (int)_draft.TargetingMethod;
                if (ImGui.Combo("Targeting Method", ref methodIdx, TargetMethodLabels, TargetMethodLabels.Length))
                {
                    _draft.TargetingMethod = (TargetMethod)methodIdx;
                    _draftDirty = true;
                }

                float cd = (float)_draft.AutoTargetCooldownSeconds;
                if (ImGui.SliderFloat("Auto-Target Cooldown (s)", ref cd, 0.5f, 30.0f, "%.1f"))
                {
                    _draft.AutoTargetCooldownSeconds = Math.Round(cd, 1);
                    _draftDirty = true;
                }

                bool restore = _draft.RestorePreviousTargetAfterHeal;
                if (ImGui.Checkbox("Restore previous target once healed", ref restore))
                {
                    _draft.RestorePreviousTargetAfterHeal = restore;
                    _draftDirty = true;
                }

                float delay = (float)_draft.RestoreTargetDelaySeconds;
                if (ImGui.SliderFloat("Restore Delay (s)", ref delay, 0.0f, 5.0f, "%.1f"))
                {
                    _draft.RestoreTargetDelaySeconds = Math.Round(delay, 1);
                    _draftDirty = true;
                }
            }
            finally
            {
                ImGui.PopItemWidth();
            }

            ImGui.Separator();
            ImGui.TextColored(SovereignGold, "Direct Known Spell Mode (InvokeAction when Hotbar = 0):");
            if (ImGui.Button("Scan Spellbook", CalcButtonSize("Scan Spellbook")))
            {
                _scannedSpells = _engine.ScanKnownSpells();
                if (_scannedSpells.Length > 0)
                {
                    _spellScanStatus = $"Found {_scannedSpells.Length} known/prepared spell(s).";
                }
                else
                {
                    _spellScanStatus = "Scanning spellbook & character build...";
                    _ = _engine.ScanKnownSpellsAsync().ContinueWith(t =>
                    {
                        if (t.IsCompletedSuccessfully)
                        {
                            var found = t.Result;
                            _scannedSpells = found;
                            _spellScanStatus = found.Length > 0
                                ? $"Found {found.Length} known/prepared/trained spell(s)."
                                : "No spells returned (log into a caster character and retry).";
                        }
                    }, System.Threading.Tasks.TaskScheduler.Default);
                }
            }
            ImGui.SameLine();
            TextColoredWrapped(TextMuted, _spellScanStatus);

            ImGui.PushItemWidth(Math.Max(ScaledItemWidth(160f), CalcStepperIntWidth("2147483647")));
            try
            {
                int healDid = _draft.QuickHealSpellDid;
                if (ImGui.InputInt("Quick-Heal Spell DID (0=Off)", ref healDid))
                {
                    ApplySpellDidToDraft(_draft, isRaise: false, healDid);
                    _draftDirty = true;
                }
                if (_scannedSpells.Length > 0)
                {
                    ImGui.SameLine();
                    RenderKnownSpellPicker("##HealSpellPick", _draft.QuickHealSpellDid, did =>
                    {
                        ApplySpellDidToDraft(_draft, isRaise: false, (int)did);
                        _draftDirty = true;
                    });
                }

                int raiseDid = _draft.QuickRaiseSpellDid;
                if (ImGui.InputInt("Quick-Raise Spell DID (0=Off)", ref raiseDid))
                {
                    ApplySpellDidToDraft(_draft, isRaise: true, raiseDid);
                    _draftDirty = true;
                }
                if (_scannedSpells.Length > 0)
                {
                    ImGui.SameLine();
                    RenderKnownSpellPicker("##RaiseSpellPick", _draft.QuickRaiseSpellDid, did =>
                    {
                        ApplySpellDidToDraft(_draft, isRaise: true, (int)did);
                        _draftDirty = true;
                    });
                }
            }
            finally
            {
                ImGui.PopItemWidth();
            }
        }
    }

    private void RenderPriorityRotationSection(
        string? title,
        bool isRaise,
        QuickCastEntry[]? entries,
        QuickCastEntry[]? liveEntries,
        QuickCastReadiness[]? liveReadiness,
        double capturedAtMono,
        double now,
        Action<QuickCastEntry[]> setter,
        ref int addBar,
        ref int addSlot)
    {
        if (!string.IsNullOrEmpty(title))
            ImGui.TextColored(SovereignGold, title);

        QuickCastEntry[] list = entries ?? Array.Empty<QuickCastEntry>();
        string idScope = isRaise ? "raise_rot" : "heal_rot";

        ImGui.PushID(idScope);
        try
        {
            if (list.Length == 0)
            {
                TextColoredWrapped(TextMuted, "Empty — falls back to Legacy Hotbar / Spell DID below, or add skills from the Ability Picker.");
            }
            else
            {
                int moveUpIdx = -1;
                int moveDownIdx = -1;
                int removeIdx = -1;

                for (int i = 0; i < list.Length; i++)
                {
                    QuickCastEntry entry = list[i];
                    ImGui.PushID(i);
                    try
                    {
                        ImGui.TextColored(SovereignGold, string.Create(CultureInfo.InvariantCulture, $"#{i + 1}"));
                        ImGui.SameLine(0f, 6f);

                        bool enabled = entry.Enabled;
                        if (ImGui.Checkbox("##en", ref enabled))
                        {
                            var updated = (QuickCastEntry[])list.Clone();
                            updated[i] = entry with { Enabled = enabled };
                            setter(updated);
                            list = updated;
                            entry = updated[i];
                            _draftDirty = true;
                        }
                        ImGui.SameLine(0f, 6f);

                        QuickCastReadiness? liveStatus = FindLiveReadinessForEntry(entry, liveEntries, liveReadiness);
                        var (badgeText, badgeCol) = FormatLiveReadinessBadge(entry, liveStatus, capturedAtMono, now);
                        ImGui.TextColored(badgeCol, $"[{badgeText}]");
                        ImGui.SameLine(0f, 8f);

                        string fullDisplayName = _engine.ResolveEntryDisplayName(entry);
                        string chTag = HealerAbilityClassifier.FormatChannelTag(entry.Channel);
                        string mmText = MetamagicCatalog.FormatShortSummary(entry.MetamagicsOn, entry.MetamagicsOff);
                        float cdInputW = Math.Max(ScaledItemWidth(58f), CalcInputTextWidth("180.0"));
                        var rowStyle = ImGui.GetStyle();
                        float smallBtnPad = (rowStyle.FramePadding.X * 2f) + 6f;
                        float trailingControlsW = 0f;
                        if (!isRaise)
                        {
                            trailingControlsW += ImGui.CalcTextSize($"[{chTag}]").X + smallBtnPad + 4f;
                            trailingControlsW += ImGui.GetFrameHeight() + rowStyle.ItemInnerSpacing.X + ImGui.CalcTextSize("Self").X + 6f;
                        }
                        trailingControlsW += ImGui.CalcTextSize($"[{mmText}]").X + smallBtnPad + 6f;
                        trailingControlsW += cdInputW + 4f;
                        trailingControlsW += (ImGui.CalcTextSize("^").X + smallBtnPad) + 2f;
                        trailingControlsW += (ImGui.CalcTextSize("v").X + smallBtnPad) + 4f;
                        trailingControlsW += (ImGui.CalcTextSize("X").X + smallBtnPad) + 12f;

                        float nameAvailW = Math.Max(60f, ImGui.GetContentRegionAvail().X - trailingControlsW);
                        ImFontPtr rowFont = ImGui.GetFont();
                        float rowFontPx = Math.Max(10f, ImGui.GetFontSize());
                        string shownName = DynamicTextFitter.TruncateToFit(
                            fullDisplayName,
                            rowFontPx,
                            nameAvailW,
                            (s, px) =>
                            {
                                Vector2 sz = MeasureText(rowFont, px, s);
                                return (sz.X, sz.Y);
                            },
                            out _,
                            out _);
                        ImGui.Text(shownName);
                        if (!string.Equals(shownName, fullDisplayName, StringComparison.Ordinal) && ImGui.IsItemHovered())
                            ImGui.SetTooltip(fullDisplayName);
                        ImGui.SameLine(0f, 8f);

                        if (!isRaise)
                        {
                            if (ImGui.SmallButton($"[{chTag}]###ch_{i}"))
                            {
                                HealChannel nextCh = (HealChannel)(((int)entry.Channel + 1) % 5);
                                var updated = (QuickCastEntry[])list.Clone();
                                updated[i] = entry with { Channel = nextCh };
                                setter(updated);
                                list = updated;
                                entry = updated[i];
                                _draftDirty = true;
                            }
                            if (ImGui.IsItemHovered())
                            {
                                HealChannel effCh = HealerAbilityClassifier.ResolveEffectiveChannel(entry, _engine.ResolveEntryDisplayName(entry));
                                ImGui.SetTooltip($"Heal Channel: {entry.Channel} (effective: {effCh})\nClick to cycle Auto / Positive / Negative (Undead) / Repair (Construct) / Universal.");
                            }
                            ImGui.SameLine(0f, 4f);

                            bool selfOnly = entry.SelfOnly;
                            if (ImGui.Checkbox($"Self##self_{i}", ref selfOnly))
                            {
                                var updated = (QuickCastEntry[])list.Clone();
                                updated[i] = entry with { SelfOnly = selfOnly };
                                setter(updated);
                                list = updated;
                                entry = updated[i];
                                _draftDirty = true;
                            }
                            if (ImGui.IsItemHovered())
                            {
                                ImGui.SetTooltip("Self-only: only use this heal when YOU are the target needing healing (e.g., Primal Scream, potions). Skipped when healing other party members.");
                            }
                            ImGui.SameLine(0f, 6f);
                        }

                        bool hasMm = (entry.MetamagicsOn | entry.MetamagicsOff) != 0;
                        bool mmClicked;
                        if (hasMm)
                        {
                            ImGui.PushStyleColor(ImGuiCol.Text, SovereignGold);
                            try
                            {
                                mmClicked = ImGui.SmallButton($"[{mmText}]###mm_btn_{i}");
                            }
                            finally
                            {
                                ImGui.PopStyleColor();
                            }
                        }
                        else
                        {
                            mmClicked = ImGui.SmallButton($"[{mmText}]###mm_btn_{i}");
                        }
                        if (ImGui.IsItemHovered())
                        {
                            ImGui.SetTooltip("Configure per-spell Metamagics (Standard / Always On / Always Off) or pin direct actions to a hotbar slot.");
                        }
                        if (mmClicked)
                        {
                            ImGui.OpenPopup($"##mm_popup_{i}");
                        }

                        if (ImGui.BeginPopup($"##mm_popup_{i}"))
                        {
                            try
                            {
                                RenderMetamagicPopup(entry, updatedEntry =>
                                {
                                    var updated = (QuickCastEntry[])list.Clone();
                                    updated[i] = updatedEntry;
                                    setter(updated);
                                    list = updated;
                                    entry = updatedEntry;
                                    _draftDirty = true;
                                });
                            }
                            finally
                            {
                                ImGui.EndPopup();
                            }
                        }

                        ImGui.SameLine(0f, 6f);
                        ImGui.PushItemWidth(cdInputW);
                        try
                        {
                            float cdSec = (float)entry.CooldownSeconds;
                            if (ImGui.InputFloat("##cd", ref cdSec, 0f, 0f, "%.1f"))
                            {
                                double clamped = double.IsFinite(cdSec) ? Math.Clamp(Math.Round(cdSec, 2), 0.0, 600.0) : 0.0;
                                var updated = (QuickCastEntry[])list.Clone();
                                updated[i] = entry with { CooldownSeconds = clamped };
                                setter(updated);
                                list = updated;
                                _draftDirty = true;
                            }
                            if (ImGui.IsItemHovered())
                                ImGui.SetTooltip("CD(s) override (0 = auto-detect from DDO weenie + live server timers)");
                        }
                        finally
                        {
                            ImGui.PopItemWidth();
                        }

                        ImGui.SameLine(0f, 4f);
                        if (ImGui.SmallButton("^") && i > 0)
                            moveUpIdx = i;
                        ImGui.SameLine(0f, 2f);
                        if (ImGui.SmallButton("v") && i < list.Length - 1)
                            moveDownIdx = i;
                        ImGui.SameLine(0f, 4f);
                        if (ImGui.SmallButton("X"))
                            removeIdx = i;
                    }
                    finally
                    {
                        ImGui.PopID();
                    }
                }

                if (moveUpIdx > 0)
                {
                    var updated = (QuickCastEntry[])list.Clone();
                    (updated[moveUpIdx - 1], updated[moveUpIdx]) = (updated[moveUpIdx], updated[moveUpIdx - 1]);
                    setter(updated);
                    _draftDirty = true;
                }
                else if (moveDownIdx >= 0 && moveDownIdx < list.Length - 1)
                {
                    var updated = (QuickCastEntry[])list.Clone();
                    (updated[moveDownIdx], updated[moveDownIdx + 1]) = (updated[moveDownIdx + 1], updated[moveDownIdx]);
                    setter(updated);
                    _draftDirty = true;
                }
                else if (removeIdx >= 0 && removeIdx < list.Length)
                {
                    var updated = new QuickCastEntry[list.Length - 1];
                    for (int r = 0, w = 0; r < list.Length; r++)
                    {
                        if (r != removeIdx) updated[w++] = list[r];
                    }
                    setter(updated);
                    _draftDirty = true;
                }
            }

            if (list.Length < Settings.MaxQuickCastPriorityEntries)
            {
                float stepperW = CalcStepperIntWidth("88");
                ImGui.PushItemWidth(stepperW);
                try
                {
                    ImGui.InputInt("Bar##add_bar", ref addBar, 1, 1);
                    addBar = Math.Clamp(addBar, 1, 20);
                    ImGui.SameLine(0f, 8f);
                    ImGui.InputInt("Slot##add_slot", ref addSlot, 1, 1);
                    addSlot = Math.Clamp(addSlot, 1, 10);
                }
                finally
                {
                    ImGui.PopItemWidth();
                }

                ImGui.SameLine(0f, 8f);
                if (ImGui.SmallButton("+ Add Hotbar Slot"))
                {
                    string? slotName = !isRaise ? _engine.ResolveHotbarSlotName(addBar, addSlot) : null;
                    var added = new QuickCastEntry(addBar, addSlot, 0, "", 0.0, true)
                    {
                        SelfOnly = !isRaise && HealerAbilityClassifier.InferDefaultSelfOnly(slotName)
                    };
                    if (AddQuickCastEntryToDraft(_draft, isRaise, added, out string msg))
                        _draftDirty = true;
                    _settingsStatus = msg;
                }
            }
        }
        finally
        {
            ImGui.PopID();
        }
    }

    private void RenderMetamagicPopup(QuickCastEntry entry, Action<QuickCastEntry> onChange)
    {
        ImGui.TextColored(SovereignGold, $"Metamagics — {_engine.ResolveEntryDisplayName(entry)}");
        ImGui.Separator();

        ushort allowedMask = _engine.GetAllowedMetamagicMaskForEntry(entry);
        ushort ownedMask = _engine.OwnedMetamagicMask;
        bool ownedHydrated = _engine.OwnedMetamagicsHydrated;
        ushort curOn = entry.MetamagicsOn;
        ushort curOff = entry.MetamagicsOff;

        for (int i = 0; i < MetamagicCatalog.All.Length; i++)
        {
            var desc = MetamagicCatalog.All[i];
            ushort bit = (ushort)desc.Flag;
            if ((allowedMask & bit) == 0)
                continue;

            int state = (curOn & bit) != 0 ? 1 : ((curOff & bit) != 0 ? 2 : 0);
            bool owned = (!ownedHydrated && ownedMask == 0) || (ownedMask & bit) != 0;

            ImGui.PushID(i);
            try
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(owned ? TextPrimary : TextMuted, owned ? desc.DisplayName : $"{desc.DisplayName} (unowned)");
                ImGui.SameLine(Math.Max(140f * GetUiScale(), ImGui.CalcTextSize("Empower Healing (unowned)").X + 12f));

                if (RenderMetamagicStateButton("Std", state == 0))
                    state = 0;
                ImGui.SameLine(0f, 4f);
                if (RenderMetamagicStateButton("On", state == 1))
                    state = 1;
                ImGui.SameLine(0f, 4f);
                if (RenderMetamagicStateButton("Off", state == 2))
                    state = 2;

                ushort nextOn = (ushort)((curOn & ~bit) | (state == 1 ? bit : 0));
                ushort nextOff = (ushort)((curOff & ~bit) | (state == 2 ? bit : 0));
                if (nextOn != curOn || nextOff != curOff)
                {
                    curOn = nextOn;
                    curOff = nextOff;
                    onChange(entry with { MetamagicsOn = curOn, MetamagicsOff = curOff });
                }
            }
            finally
            {
                ImGui.PopID();
            }
        }

        if ((curOn | curOff) != 0)
        {
            ImGui.Separator();
            if (ImGui.SmallButton("Reset All to Standard"))
            {
                onChange(entry with { MetamagicsOn = 0, MetamagicsOff = 0 });
            }
        }

        if (entry.IsDirectAction)
        {
            ImGui.Separator();
            if (ImGui.SmallButton("Pin to Free Hotbar Slot"))
            {
                if (_engine.PinActionToFreeHotbarSlot(entry.ActionDid, curOn, curOff, out int bar1, out int slot1, out string msg))
                {
                    onChange(entry with { Hotbar = bar1, Slot = slot1, MetamagicsOn = curOn, MetamagicsOff = curOff });
                }
                _settingsStatus = msg;
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Binds this direct spell/SLA to a free hotbar slot (scanning backwards from Bar 20 Slot 10) with its metamagics and converts this entry to use that slot.");
            }
        }
    }

    private bool RenderMetamagicStateButton(string label, bool active)
    {
        if (active)
            ImGui.PushStyleColor(ImGuiCol.Button, SovereignGoldSoft);
        bool clicked = ImGui.SmallButton(label);
        if (active)
            ImGui.PopStyleColor();
        return clicked;
    }

    private void RenderSearchableAbilityPicker()
    {
        ImGui.TextColored(SovereignGold, "Searchable Build & Hotbar Ability Picker:");
        bool scanRunning = _engine.IsBuildScanRunning;
        string scanLabel = scanRunning ? "Scanning Build..." : "Scan Build, Trees, Feats & Hotbars";
        if (ImGui.Button(scanLabel, CalcButtonSize(scanLabel)) && !scanRunning)
        {
            _engine.TriggerBuildAbilityScan();
        }
        ImGui.SameLine(0f, 10f);
        TextColoredWrapped(scanRunning ? AmberWarn : TextMuted, _engine.BuildScanStatus);

        ImGui.PushItemWidth(ScaledItemWidth(280f));
        try
        {
            ImGui.InputTextWithHint(
                "##AbilitySearch",
                "Search 100s of skills (heal, cocoon, renewal, hands, raise)...",
                ref _abilitySearchQuery,
                128u);
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        ImGui.SameLine(0f, 10f);
        ImGui.Checkbox("Non-Harmful Only", ref _abilityNonHarmfulOnly);
        ImGui.SameLine(0f, 10f);
        ImGui.PushItemWidth(ScaledItemWidth(165f));
        try
        {
            ImGui.Combo("##AbilityCategory", ref _abilityCategoryFilter, AbilityCategoryLabels, AbilityCategoryLabels.Length);
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        Dh5HealerEngine.BuildAbilityEntry[] allAbilities = _engine.GetScannedBuildAbilities();
        if (!ReferenceEquals(allAbilities, _lastScannedAbilitiesRef)
            || !string.Equals(_abilitySearchQuery, _lastFilterQuery, StringComparison.Ordinal)
            || _abilityCategoryFilter != _lastFilterCategory
            || _abilityNonHarmfulOnly != _lastFilterNonHarmful)
        {
            _lastScannedAbilitiesRef = allAbilities;
            _lastFilterQuery = _abilitySearchQuery;
            _lastFilterCategory = _abilityCategoryFilter;
            _lastFilterNonHarmful = _abilityNonHarmfulOnly;
            _cachedFilteredAbilities = Dh5HealerEngine.FilterBuildAbilities(
                allAbilities,
                _abilitySearchQuery,
                _abilityCategoryFilter,
                _abilityNonHarmfulOnly);
        }

        Dh5HealerEngine.BuildAbilityEntry[] filtered = _cachedFilteredAbilities;
        ImGui.TextColored(
            TextMuted,
            string.Create(CultureInfo.InvariantCulture, $"Showing {filtered.Length} of {allAbilities.Length} scanned abilities"));

        float rowPitch = Math.Max(ImGui.GetFrameHeight() + 2f, ImGui.GetTextLineHeightWithSpacing() + 4f);
        float pickerChildHeight = Math.Max(160f, (rowPitch * 7.5f) + 12f);
        try
        {
            if (ImGui.BeginChild("HH_AbilityPickerList", new Vector2(0f, pickerChildHeight), ImGuiChildFlags.Borders))
            {
                if (filtered.Length == 0)
                {
                    TextColoredWrapped(
                        TextMuted,
                        allAbilities.Length == 0
                            ? "Click 'Scan Build, Trees, Feats & Hotbars' while logged in to browse your abilities."
                            : "No abilities match your search or category filter.");
                }
                else
                {
                    // Pure-managed O(1) virtualized scroll clipping (zero unsafe code; sub-pixel exact across 500+ skills).
                    float startY = ImGui.GetCursorPosY();
                    float scrollY = ImGui.GetScrollY();
                    float viewHeight = ImGui.GetWindowHeight();
                    int firstVisible = Math.Clamp((int)(scrollY / rowPitch) - 2, 0, filtered.Length);
                    int visibleCount = (int)Math.Ceiling(viewHeight / rowPitch) + 5;
                    int lastVisible = Math.Clamp(firstVisible + visibleCount, firstVisible, filtered.Length);

                    for (int i = firstVisible; i < lastVisible; i++)
                    {
                        ImGui.SetCursorPosY(startY + (i * rowPitch));
                        var ability = filtered[i];
                        ImGui.PushID(i);
                        try
                        {
                            if (ImGui.SmallButton("+ Heal"))
                            {
                                var entry = BuildQuickCastEntryFromAbility(ability, isRaise: false);
                                if (AddQuickCastEntryToDraft(_draft, isRaise: false, entry, out string msg))
                                    _draftDirty = true;
                                _settingsStatus = msg;
                            }
                            ImGui.SameLine(0f, 4f);
                            if (ImGui.SmallButton("+ Raise"))
                            {
                                var entry = BuildQuickCastEntryFromAbility(ability, isRaise: true);
                                if (AddQuickCastEntryToDraft(_draft, isRaise: true, entry, out string msg))
                                    _draftDirty = true;
                                _settingsStatus = msg;
                            }
                            ImGui.SameLine(0f, 8f);

                            Vector4 tagCol = ability.Category switch
                            {
                                Dh5HealerEngine.BuildAbilityCategory.Hotbar => SovereignGold,
                                Dh5HealerEngine.BuildAbilityCategory.Spell => EmeraldHealthy,
                                Dh5HealerEngine.BuildAbilityCategory.Enhancement => SpectralViolet,
                                _ => AmberWarn
                            };
                            ImGui.TextColored(tagCol, $"[{ability.SourceLabel}]");
                            ImGui.SameLine(0f, 6f);
                            ImGui.Text(ability.Name);

                            if (ability.BaseCooldownSeconds > 0.0 || ability.SpCost > 0 || ability.IsHarmful)
                            {
                                ImGui.SameLine(0f, 8f);
                                string metaText = FormatAbilityMetaHint(ability);
                                ImGui.TextColored(ability.IsHarmful ? CrimsonAlert : TextMuted, $"({metaText})");
                            }
                        }
                        finally
                        {
                            ImGui.PopID();
                        }
                    }

                    ImGui.SetCursorPosY(startY + (filtered.Length * rowPitch));
                    ImGui.Dummy(Vector2.Zero);
                }
            }
        }
        finally
        {
            ImGui.EndChild();
        }
    }

    private static string FormatAbilityMetaHint(Dh5HealerEngine.BuildAbilityEntry ability)
    {
        var parts = new List<string>(3);
        if (ability.BaseCooldownSeconds > 0.0)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"CD {ability.BaseCooldownSeconds:0.#}s"));
        if (ability.SpCost > 0)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{ability.SpCost} SP"));
        if (ability.IsHarmful)
            parts.Add("Harmful");
        return string.Join(" | ", parts);
    }

    private static QuickCastEntry BuildQuickCastEntryFromAbility(Dh5HealerEngine.BuildAbilityEntry ability, bool isRaise) =>
        new QuickCastEntry(
            ability.Hotbar,
            ability.Slot,
            ability.ActionDid,
            ability.Name,
            0.0,
            true)
        {
            SelfOnly = !isRaise && HealerAbilityClassifier.InferDefaultSelfOnly(ability.Name)
        }.Normalize();

    internal static bool AddQuickCastEntryToDraft(Settings draft, bool isRaise, QuickCastEntry rawEntry, out string statusMessage)
    {
        ArgumentNullException.ThrowIfNull(draft);
        QuickCastEntry entry = rawEntry.Normalize();
        string listName = isRaise ? "Quick-Raise" : "Quick-Heal";
        if (!entry.IsConfigured)
        {
            statusMessage = $"Cannot add unconfigured entry to {listName} rotation.";
            return false;
        }

        QuickCastEntry[] current = (isRaise ? draft.QuickRaisePriority : draft.QuickHealPriority) ?? Array.Empty<QuickCastEntry>();
        if (current.Length >= Settings.MaxQuickCastPriorityEntries)
        {
            statusMessage = $"{listName} rotation is full (max {Settings.MaxQuickCastPriorityEntries} entries).";
            return false;
        }

        for (int i = 0; i < current.Length; i++)
        {
            var e = current[i];
            if (e.Hotbar == entry.Hotbar && e.Slot == entry.Slot && e.ActionDid == entry.ActionDid)
            {
                statusMessage = $"'{entry.FormatLabel()}' is already in {listName} rotation (#{i + 1}).";
                return false;
            }
        }

        var updated = new QuickCastEntry[current.Length + 1];
        Array.Copy(current, updated, current.Length);
        updated[current.Length] = entry;
        if (isRaise)
            draft.QuickRaisePriority = updated;
        else
            draft.QuickHealPriority = updated;

        statusMessage = $"Added '{entry.FormatLabel()}' as #{updated.Length} in {listName} rotation. Click Save to apply.";
        return true;
    }

    private static QuickCastReadiness? FindLiveReadinessForEntry(
        QuickCastEntry entry,
        QuickCastEntry[]? liveEntries,
        QuickCastReadiness[]? liveReadiness)
    {
        if (liveEntries is null || liveReadiness is null)
            return null;

        int count = Math.Min(liveEntries.Length, liveReadiness.Length);
        for (int i = 0; i < count; i++)
        {
            var live = liveEntries[i];
            if (live.Hotbar == entry.Hotbar && live.Slot == entry.Slot && live.ActionDid == entry.ActionDid)
                return liveReadiness[i];
        }
        return null;
    }

    private (string BadgeText, Vector4 Color) FormatLiveReadinessBadge(
        QuickCastEntry entry,
        QuickCastReadiness? liveStatus,
        double capturedAtMono,
        double now)
    {
        if (!entry.Enabled)
            return ("OFF", TextMuted);

        if (liveStatus is null)
            return ("UNSAVED", SovereignGold);

        QuickCastReadiness r = liveStatus.Value;
        if (r.State == QuickCastReadinessState.OnCooldown)
        {
            double elapsed = capturedAtMono > 0.0 && now > capturedAtMono ? now - capturedAtMono : 0.0;
            double rem = Math.Max(0.0, r.CooldownRemainingSeconds - elapsed);
            if (rem <= 0.05)
                return ("READY", EmeraldHealthy);
            return (string.Create(CultureInfo.InvariantCulture, $"CD {rem:0.0}s"), AmberWarn);
        }

        return r.State switch
        {
            QuickCastReadinessState.Ready => (r.FormatBadge(), EmeraldHealthy),
            QuickCastReadinessState.NoCharges => ("0 CHG", CrimsonAlert),
            QuickCastReadinessState.LowSp => ("LOW SP", CrimsonAlert),
            QuickCastReadinessState.Disabled => ("OFF", TextMuted),
            _ => ("UNSET", TextMuted)
        };
    }

    internal static void ApplySpellDidToDraft(Settings draft, bool isRaise, int rawSpellDid)
    {
        ArgumentNullException.ThrowIfNull(draft);
        int clamped = Math.Max(0, rawSpellDid);
        if (isRaise)
        {
            draft.QuickRaiseSpellDid = clamped;
            if (clamped > 0)
                draft.QuickRaiseHotbar = 0;
        }
        else
        {
            draft.QuickHealSpellDid = clamped;
            if (clamped > 0)
                draft.QuickHealHotbar = 0;
        }
    }

    private void RenderKnownSpellPicker(string comboId, int currentDid, Action<uint> onSelect)
    {
        string preview = "Pick scanned spell...";
        for (int i = 0; i < _scannedSpells.Length; i++)
        {
            if (_scannedSpells[i].Did == (uint)Math.Max(0, currentDid))
            {
                preview = _scannedSpells[i].Name;
                break;
            }
        }

        ImGui.PushItemWidth(ScaledItemWidth(190f));
        try
        {
            if (ImGui.BeginCombo(comboId, preview))
            {
                try
                {
                    for (int i = 0; i < _scannedSpells.Length; i++)
                    {
                        var sp = _scannedSpells[i];
                        bool selected = sp.Did == (uint)Math.Max(0, currentDid);
                        string itemLabel = string.Create(CultureInfo.InvariantCulture, $"{sp.Name} (0x{sp.Did:X})###sp_{sp.Did}");
                        if (ImGui.Selectable(itemLabel, selected))
                            onSelect(sp.Did);
                        if (selected)
                            ImGui.SetItemDefaultFocus();
                    }
                }
                finally
                {
                    ImGui.EndCombo();
                }
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }
    }

    private void RenderHotkeysTab()
    {
        TextColoredWrapped(TextMuted, "Click a hotkey button, press the new key chord (Esc cancels, Backspace clears).");

        RenderHotkeyRow(0, "Toggle Plugin ON/OFF", _draft.TogglePluginHotkey, b => _draft.TogglePluginHotkey = b);
        RenderHotkeyRow(1, "Focus Current Target", _draft.FocusTargetHotkey, b => _draft.FocusTargetHotkey = b);
        RenderHotkeyRow(2, "Cycle Mode", _draft.ToggleModeHotkey, b => _draft.ToggleModeHotkey = b);
        RenderHotkeyRow(3, "Target Critical Now", _draft.TargetCriticalHotkey, b => _draft.TargetCriticalHotkey = b);
        RenderHotkeyRow(4, "Quick-Cast Critical (Targetless)", _draft.QuickCastCriticalHotkey, b => _draft.QuickCastCriticalHotkey = b);
        RenderHotkeyRow(5, "Reset People Saved", _draft.ResetSavedHotkey, b => _draft.ResetSavedHotkey = b);
        RenderHotkeyRow(6, "Copy Chat Scorecard", _draft.CopyScorecardHotkey, b => _draft.CopyScorecardHotkey = b);
        RenderHotkeyRow(7, "Toggle Center Banner", _draft.ToggleBannerHotkey, b => _draft.ToggleBannerHotkey = b);

        if (ImGui.Button("Reset Hotkey Defaults", CalcButtonSize("Reset Hotkey Defaults")))
        {
            _draft.TogglePluginHotkey = Settings.DefaultTogglePluginHotkey;
            _draft.FocusTargetHotkey = Settings.DefaultFocusTargetHotkey;
            _draft.ToggleModeHotkey = Settings.DefaultToggleModeHotkey;
            _draft.TargetCriticalHotkey = Settings.DefaultTargetCriticalHotkey;
            _draft.QuickCastCriticalHotkey = HotkeyBinding.Empty;
            _draft.ResetSavedHotkey = HotkeyBinding.Empty;
            _draft.CopyScorecardHotkey = HotkeyBinding.Empty;
            _draft.ToggleBannerHotkey = HotkeyBinding.Empty;
            _recordingHotkeyIndex = -1;
            _draftDirty = true;
            _settingsStatus = "Hotkeys restored to defaults. Click Save to apply.";
        }

        ImGui.Separator();
        ImGui.TextColored(SovereignGold, "In-Game Chat Commands (/hh or /healershelper):");
        TextColoredWrapped(TextMuted, "/hh on|off  •  /hh party  •  /hh focus  •  /hh hp <pct>  •  /hh deathhp <hp|off>  •  /hh range <m|off>");
        TextColoredWrapped(TextMuted, "/hh banner  •  /hh raid  •  /hh raidscale <0.6-2.0>  •  /hh raidopacity <15-100>  •  /hh theme <eberron|cannith|feywild>  •  /hh heal  •  /hh target  •  /hh mute <name|clear>  •  /hh score");
    }

    private void RenderHotkeyRow(int index, string label, HotkeyBinding current, Action<HotkeyBinding> setter)
    {
        bool recording = _recordingHotkeyIndex == index;
        string buttonText = recording ? "Press keys... (Esc cancels)" : current.Format();
        float uiScale = GetUiScale();
        float labelColOffset = Math.Max(230f * uiScale, ImGui.CalcTextSize("Quick-Cast Critical (Targetless)").X + 18f);
        Vector2 hotkeyBtnSize = CalcButtonSize(buttonText, minWidth: 180f);
        Vector2 clearBtnSize = CalcButtonSize("Clear");

        ImGui.AlignTextToFramePadding();
        ImGui.Text(label);
        ImGui.SameLine(labelColOffset);
        if (ImGui.Button($"{buttonText}###hk_{index}", new Vector2(hotkeyBtnSize.X, 0f)))
        {
            _recordingHotkeyIndex = recording ? -1 : index;
        }
        ImGui.SameLine();
        if (ImGui.Button($"Clear###hk_clear_{index}", new Vector2(clearBtnSize.X, 0f)))
        {
            setter(HotkeyBinding.Empty);
            _draftDirty = true;
            if (recording) _recordingHotkeyIndex = -1;
        }

        if (recording)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            {
                _recordingHotkeyIndex = -1;
            }
            else if (ImGui.IsKeyPressed(ImGuiKey.Backspace, false) && !ImGui.GetIO().KeyCtrl && !ImGui.GetIO().KeyShift && !ImGui.GetIO().KeyAlt)
            {
                setter(HotkeyBinding.Empty);
                _draftDirty = true;
                _recordingHotkeyIndex = -1;
            }
            else if (TryCaptureImGuiHotkey(out var captured))
            {
                setter(captured);
                _draftDirty = true;
                _recordingHotkeyIndex = -1;
            }
        }
    }

    private void SaveDraftSettings()
    {
        var allHotkeys = new (string Name, HotkeyBinding Binding)[]
        {
            ("Toggle Plugin ON/OFF", _draft.TogglePluginHotkey),
            ("Focus Current Target", _draft.FocusTargetHotkey),
            ("Cycle Mode", _draft.ToggleModeHotkey),
            ("Target Critical Now", _draft.TargetCriticalHotkey),
            ("Quick-Cast Critical", _draft.QuickCastCriticalHotkey),
            ("Reset People Saved", _draft.ResetSavedHotkey),
            ("Copy Chat Scorecard", _draft.CopyScorecardHotkey),
            ("Toggle Center Banner", _draft.ToggleBannerHotkey)
        };

        var seen = new Dictionary<HotkeyBinding, string>(allHotkeys.Length);
        foreach (var (name, binding) in allHotkeys)
        {
            if (binding.IsEmpty) continue;
            if (seen.TryGetValue(binding, out string? existing))
            {
                _settingsStatus = $"Duplicate hotkey '{binding.Format()}' on '{existing}' and '{name}'. Not saved.";
                return;
            }
            seen[binding] = name;
        }

        // Preserve live stats, HUD coordinates, focus target, wheel-edited font/opacity, and untouched toggles.
        var live = _engine.ReadSettingsSnapshot();
        var toSave = _draft.Copy();
        toSave.CopyLiveStatsFrom(live);
        toSave.PluginEnabled = _pluginEnabledDirty ? _draft.PluginEnabled : live.PluginEnabled;
        toSave.HudEnabled = _hudEnabledDirty ? _draft.HudEnabled : live.HudEnabled;
        toSave.Mode = _modeDirty ? _draft.Mode : live.Mode;
        toSave.RaidHudEnabled = _raidHudDirty ? _draft.RaidHudEnabled : live.RaidHudEnabled;
        if (!_raidHudStyleDirty)
        {
            toSave.RaidHudScale = live.RaidHudScale;
            toSave.RaidHudOpacity = live.RaidHudOpacity;
        }
        if (!_positionsResetPending)
        {
            toSave.HudX = live.HudX;
            toSave.HudY = live.HudY;
            toSave.StatusHudX = live.StatusHudX;
            toSave.StatusHudY = live.StatusHudY;
            toSave.RaidHudX = live.RaidHudX;
            toSave.RaidHudY = live.RaidHudY;
        }
        if (!_focusEditedInDraft)
        {
            toSave.FocusedPlayerId = live.FocusedPlayerId;
            toSave.FocusedPlayerName = live.FocusedPlayerName;
        }
        if (!_fontOrOpacityEditedInDraft)
        {
            toSave.FontSizePixels = live.FontSizePixels;
            toSave.BannerOpacity = live.BannerOpacity;
        }

        _engine.SaveSettings(toSave);
        _draft = _engine.GetSettings();
        _draftRevision = _engine.SettingsRevision;
        ClearDirtyFlags();
        _recordingHotkeyIndex = -1;
        _settingsStatus = "Settings saved.";
    }

    private string RenderHexColorPicker(string label, string currentHex, string fallbackHex)
    {
        string clean = Settings.NormalizeHexColor(currentHex, fallbackHex);
        Settings.TryParseHexRgb(clean, out int r, out int g, out int b);
        Vector3 col = new(r / 255f, g / 255f, b / 255f);
        ImGui.PushItemWidth(ScaledItemWidth(180f));
        try
        {
            // Use ### so dynamic hex text does not mutate ImGuiID mid-drag!
            if (ImGui.ColorEdit3($"{label} ({clean})###hex_{label}", ref col))
            {
                int nr = Math.Clamp((int)Math.Round(col.X * 255f), 0, 255);
                int ng = Math.Clamp((int)Math.Round(col.Y * 255f), 0, 255);
                int nb = Math.Clamp((int)Math.Round(col.Z * 255f), 0, 255);
                clean = string.Create(CultureInfo.InvariantCulture, $"#{nr:X2}{ng:X2}{nb:X2}");
                _draftDirty = true;
            }
        }
        finally
        {
            ImGui.PopItemWidth();
        }
        return clean;
    }

    private static bool TryCaptureImGuiHotkey(out HotkeyBinding binding)
    {
        var io = ImGui.GetIO();
        bool ctrl = io.KeyCtrl;
        bool shift = io.KeyShift;
        bool alt = io.KeyAlt;

        for (int i = 0; i < 26; i++)
        {
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey.A + i), false))
            {
                binding = new HotkeyBinding(0x41 + i, ctrl, shift, alt);
                return true;
            }
        }
        for (int i = 0; i < 10; i++)
        {
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey._0 + i), false))
            {
                binding = new HotkeyBinding(0x30 + i, ctrl, shift, alt);
                return true;
            }
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey.Keypad0 + i), false))
            {
                binding = new HotkeyBinding(0x60 + i, ctrl, shift, alt);
                return true;
            }
        }
        for (int i = 0; i < 12; i++)
        {
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey.F1 + i), false))
            {
                binding = new HotkeyBinding(0x70 + i, ctrl, shift, alt);
                return true;
            }
        }

        (ImGuiKey Key, int Vk)[] extras =
        [
            (ImGuiKey.Space, 0x20), (ImGuiKey.Insert, 0x2D), (ImGuiKey.Delete, 0x2E),
            (ImGuiKey.Home, 0x24), (ImGuiKey.End, 0x23), (ImGuiKey.PageUp, 0x21), (ImGuiKey.PageDown, 0x22),
            (ImGuiKey.Semicolon, 0xBA), (ImGuiKey.Equal, 0xBB), (ImGuiKey.Comma, 0xBC),
            (ImGuiKey.Minus, 0xBD), (ImGuiKey.Period, 0xBE), (ImGuiKey.Slash, 0xBF),
            (ImGuiKey.GraveAccent, 0xC0), (ImGuiKey.LeftBracket, 0xDB), (ImGuiKey.Backslash, 0xDC),
            (ImGuiKey.RightBracket, 0xDD), (ImGuiKey.Apostrophe, 0xDE)
        ];

        foreach (var (key, vk) in extras)
        {
            if (ImGui.IsKeyPressed(key, false))
            {
                binding = new HotkeyBinding(vk, ctrl, shift, alt);
                return true;
            }
        }

        binding = HotkeyBinding.Empty;
        return false;
    }

    private static string FormatGamificationSummary(Settings s)
    {
        var parts = new List<string>(4)
        {
            string.Create(CultureInfo.InvariantCulture, $"Streak: {s.CurrentSaveStreak} (Best {s.BestSaveStreak})"),
            string.Create(CultureInfo.InvariantCulture, $"1% Club: {s.OnePercentClubSaves}")
        };
        if (s.ClosestCallPreHealHp > 0 && !string.IsNullOrWhiteSpace(s.ClosestCallPlayerName))
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Closest: {s.ClosestCallPlayerName} {s.ClosestCallPreHealPercent:0.#}% ({s.ClosestCallPreHealHp} HP)"));
        parts.Add(s.ReflexSampleCount > 0 && s.BestReflexMs > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Reflex: {s.AvgReflexMs}ms avg ({s.BestReflexMs}ms best)")
            : "Reflex: --");
        return string.Join("  |  ", parts);
    }

    private static void DrawBannerResizeGrips(ImDrawListPtr dl, Vector2 tl, Vector2 br, float borderThickness, int gripArgb)
    {
        float inset = borderThickness + 4f;
        float arm = Math.Clamp(Math.Min(br.X - tl.X, br.Y - tl.Y) / 5f, 10f, 18f);
        uint col = ArgbToImU32(gripArgb);

        dl.AddLine(new Vector2(tl.X + inset, tl.Y + inset + arm), new Vector2(tl.X + inset, tl.Y + inset), col, 2.5f);
        dl.AddLine(new Vector2(tl.X + inset, tl.Y + inset), new Vector2(tl.X + inset + arm, tl.Y + inset), col, 2.5f);

        dl.AddLine(new Vector2(br.X - inset - arm, tl.Y + inset), new Vector2(br.X - inset, tl.Y + inset), col, 2.5f);
        dl.AddLine(new Vector2(br.X - inset, tl.Y + inset), new Vector2(br.X - inset, tl.Y + inset + arm), col, 2.5f);

        dl.AddLine(new Vector2(tl.X + inset, br.Y - inset - arm), new Vector2(tl.X + inset, br.Y - inset), col, 2.5f);
        dl.AddLine(new Vector2(tl.X + inset, br.Y - inset), new Vector2(tl.X + inset + arm, br.Y - inset), col, 2.5f);

        dl.AddLine(new Vector2(br.X - inset - arm, br.Y - inset), new Vector2(br.X - inset, br.Y - inset), col, 2.5f);
        dl.AddLine(new Vector2(br.X - inset, br.Y - inset - arm), new Vector2(br.X - inset, br.Y - inset), col, 2.5f);
    }

    private static Vector2 MeasureText(ImFontPtr font, float pixelSize, string text)
    {
        float size = Math.Max(1f, pixelSize);
        if (string.IsNullOrEmpty(text))
            return new Vector2(0f, size);

        // Dear ImGui 1.92: CalcTextSizeA measures at raw pixelSize, matching dl.AddText 1.000:1 at every DPI.
        return font.CalcTextSizeA(size, float.MaxValue, 0f, text);
    }

    private static float GetUiScale() => Math.Clamp(ImGui.GetFontSize() / 13f, 1.0f, 1.85f);

    private static float ScaledItemWidth(float baseWidth)
    {
        float scaled = baseWidth * GetUiScale();
        float avail = ImGui.GetContentRegionAvail().X;
        return avail > 80f ? Math.Min(scaled, Math.Max(64f, avail * 0.65f)) : scaled;
    }

    private static float CalcStepperIntWidth(string sampleDigits)
    {
        var style = ImGui.GetStyle();
        return MathF.Ceiling(
            ImGui.CalcTextSize(sampleDigits).X
            + (ImGui.GetFrameHeight() * 2f)
            + (style.ItemInnerSpacing.X * 2f)
            + (style.FramePadding.X * 2f)
            + 14f);
    }

    private static float CalcInputTextWidth(string sampleText)
    {
        var style = ImGui.GetStyle();
        return MathF.Ceiling(
            ImGui.CalcTextSize(sampleText).X
            + (style.FramePadding.X * 2f)
            + 14f);
    }

    private static Vector2 CalcButtonSize(string label, float minWidth = 0f, float minHeight = 0f)
    {
        var style = ImGui.GetStyle();
        Vector2 textSize = ImGui.CalcTextSize(label);
        float w = Math.Max(minWidth * GetUiScale(), MathF.Ceiling(textSize.X + (style.FramePadding.X * 2f) + 10f));
        float h = Math.Max(minHeight, MathF.Ceiling(Math.Max(ImGui.GetFrameHeight(), textSize.Y + (style.FramePadding.Y * 2f))));
        return new Vector2(w, h);
    }

    private static void SameLineWrapIfNeeded(string nextButtonLabel)
    {
        var style = ImGui.GetStyle();
        float nextW = CalcButtonSize(nextButtonLabel).X;
        float lastItemMaxX = ImGui.GetItemRectMax().X;
        float contentMaxX = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (lastItemMaxX + style.ItemSpacing.X + nextW <= contentMaxX)
            ImGui.SameLine();
    }

    private static void TextColoredWrapped(Vector4 color, string text)
    {
        ImGui.PushTextWrapPos(0f);
        try
        {
            ImGui.TextColored(color, text);
        }
        finally
        {
            ImGui.PopTextWrapPos();
        }
    }

    private static void DrawOutlinedText(ImDrawListPtr dl, ImFontPtr font, float size, Vector2 pos, uint col, uint shadowCol, string text)
    {
        float o = Math.Clamp(size * 0.045f, 1f, 3f);
        dl.AddText(font, size, new Vector2(pos.X - o, pos.Y), shadowCol, text);
        dl.AddText(font, size, new Vector2(pos.X + o, pos.Y), shadowCol, text);
        dl.AddText(font, size, new Vector2(pos.X, pos.Y - o), shadowCol, text);
        dl.AddText(font, size, new Vector2(pos.X, pos.Y + o), shadowCol, text);
        dl.AddText(font, size, pos, col, text);
    }

    private void PushEberronTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg, SurfaceBase);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, SurfaceContainer);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, SurfaceBase);
        ImGui.PushStyleColor(ImGuiCol.Border, HairlineBorder);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, SurfaceContainer);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, SurfaceControl);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, SurfaceHover);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, SurfaceBase);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, SurfaceContainer);
        ImGui.PushStyleColor(ImGuiCol.Button, SurfaceControl);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, SurfaceHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, SovereignGoldSoft);
        ImGui.PushStyleColor(ImGuiCol.Header, SurfaceControl);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, SurfaceHover);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, SovereignGoldSoft);
        ImGui.PushStyleColor(ImGuiCol.Tab, SurfaceContainer);
        ImGui.PushStyleColor(ImGuiCol.TabHovered, SurfaceHover);
        ImGui.PushStyleColor(ImGuiCol.TabSelected, SurfaceControl);
        ImGui.PushStyleColor(ImGuiCol.TabSelectedOverline, SovereignGold);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, SovereignGold);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, SovereignGold);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, SovereignGold);
        ImGui.PushStyleColor(ImGuiCol.Text, TextPrimary);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.TabBarOverlineSize, 2f);
    }

    private static void PopEberronTheme()
    {
        ImGui.PopStyleVar(4);
        ImGui.PopStyleColor(23);
    }

    private static Vector4 HexToVec4(byte r, byte g, byte b, float a) =>
        new(r / 255f, g / 255f, b / 255f, a);

    private static Vector4 ArgbToVec4(int argb, float alphaOverride)
    {
        uint u = unchecked((uint)argb);
        float r = ((u >> 16) & 0xFFu) / 255f;
        float g = ((u >> 8) & 0xFFu) / 255f;
        float b = (u & 0xFFu) / 255f;
        return new Vector4(r, g, b, alphaOverride);
    }

    // Converts 0xAARRGGBB into Dear ImGui's packed 0xAABBGGRR format.
    private static uint ArgbToImU32(int argb)
    {
        uint u = unchecked((uint)argb);
        uint a = (u >> 24) & 0xFFu;
        uint r = (u >> 16) & 0xFFu;
        uint g = (u >> 8) & 0xFFu;
        uint b = u & 0xFFu;
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    public void Dispose()
    {
        _disposed = true;
        _recordingHotkeyIndex = -1;
        _engine.SetHotkeyCaptureActive(false);
    }
}
