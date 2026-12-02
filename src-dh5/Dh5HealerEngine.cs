using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Events;
using VoK.Sdk.Helpers;
using VoK.Sdk.Properties;

namespace VoK.HealersHelper;

// Async, non-blocking DH 5 Beta engine (net10.0, x64, zero WinForms/System.Media).
// Awaits frame-marshaled SDK calls in a batched 2-wave scan outside lock(_gate), hydrates all 7
// entity properties live (LifeState, SoulStoneID, IncapBonus, Positive/Negative/Repair multipliers,
// Death_IsResurrectWarded), publishes lock-free volatile snapshots for the ImGui render thread,
// debounces disk writes off-thread (250 ms) with per-character profiles, tracks party connection
// state via eventProvider.Party, supports range/ward/heal-block/lockout-aware targetless
// InvokeHotbar & InvokeAction quick-heal/quick-raise, and handles /hh chat commands.
internal sealed class Dh5HealerEngine : IHealerEngineView, IDisposable
{
    internal const uint LifeStatePropertyId = LifeStatusEvaluator.DeathLifeStatePropertyId;
    internal const uint SoulStonePropertyId = LifeStatusEvaluator.DeathSoulStoneIdPropertyId;
    internal const uint IncapacitatedBonusPropertyId = LifeStatusEvaluator.HitPointsIncapacitatedBonusPropertyId;
    internal const uint PositiveDamageVulnerabilityPropertyId = LifeStatusEvaluator.PositiveDamageVulnerabilityPropertyId;
    internal const uint NegativeDamageVulnerabilityPropertyId = LifeStatusEvaluator.NegativeDamageVulnerabilityPropertyId;
    internal const uint RepairDamageVulnerabilityPropertyId = LifeStatusEvaluator.RepairDamageVulnerabilityPropertyId;
    internal const uint DeathIsResurrectWardedPropertyId = LifeStatusEvaluator.DeathIsResurrectWardedPropertyId;

    private static readonly uint[] HydratedEntityProps =
    [
        LifeStatePropertyId,
        SoulStonePropertyId,
        IncapacitatedBonusPropertyId,
        PositiveDamageVulnerabilityPropertyId,
        NegativeDamageVulnerabilityPropertyId,
        RepairDamageVulnerabilityPropertyId,
        DeathIsResurrectWardedPropertyId
    ];

    private const uint MbIconExclamation = 0x00000030u;
    private const uint CfUnicodeText = 13u;
    private const uint GmemMoveable = 0x0002u;
    private const uint StandardChatChannel = 0x04u;
    private const int SaveDebounceMs = 250;
    private const double ErrorLogCooldownSeconds = 30.0;
    private const double SlowScanThresholdMs = 100.0;
    private const double SlowScanLogCooldownSeconds = 30.0;
    private const double KeymapRefreshIntervalSeconds = 5.0;
    private const double HotbarMapRefreshIntervalSeconds = 2.0;
    private const int MaxErrorCooldownEntries = 64;
    private const int MaxMetadataCacheEntries = 2048;

    private const uint WeenieNameStringInfoPropertyId = 0x0000011Cu;
    private const uint WeenieNameQualifiedStringInfoPropertyId = 0x100018AAu;
    private const uint SpellPropertyId = 0x100011AFu;
    private const uint SpellMasterPropertyId = 0x100011CBu;
    private const uint UsageActionDidPropertyId = 0x10001AE9u;
    private const uint EnhancementCellFeatPropertyId = 0x10005CFDu;
    private const uint EnhancementCellFeatArrayPropertyId = 0x10005CFBu;
    private const uint FeatPropertyId = 0x10001801u;
    private const uint FeatBaseFeatPropertyId = 0x10001809u;
    private const uint FeatGrantedSpellPropertyId = 0x1000354Du;
    private const uint FeatGrantedSpellsArrayPropertyId = 0x100087D6u;
    private const uint ActionNameStringInfoPropertyId = 0x10001A56u;
    private const uint ActionIsActivePropertyId = 0x10001AE6u;
    private const uint ActionIsTogglePropertyId = 0x10001AE5u;
    private const uint ActionIsHarmfulPropertyId = 0x1000275Cu;
    private const uint EffectCanBeAppliedToTheDeadPropertyId = 0x10000FC0u;
    private const uint InventoryCanBeEquippedPropertyId = 0x100019FCu;
    private const uint SpellMetamagicFlagsPropertyId = 0x1000204Cu;
    private const uint ActionSpCostPropertyId = 0x10003BE4u;
    private const uint SpellSpCostOverridePropertyId = 0x10002078u;
    private const uint ActionCooldownDuration1PropertyId = 0x10001DCBu;
    private const uint ActionCooldownDuration2PropertyId = 0x10001DCCu;
    private const uint ActionCooldownDuration3PropertyId = 0x10001DCDu;
    private const uint ActionCooldownTimer1PropertyId = 0x10001DCAu;
    private const uint ActionCooldownTimer2PropertyId = 0x10001DC6u;
    private const uint ActionCooldownTimer3PropertyId = 0x10001DC7u;
    private const uint ScrollCooldownTimerPropertyId = 0x10001EF0u;
    private const uint WandCooldownTimerPropertyId = 0x10001EF2u;
    private const uint FeatActivationCounterNamePropertyId = 0x10002253u;
    private const uint ActionRequiredNonZeroPropId = 0x100041BDu;
    private const uint GrantedFeatArrayPropertyId = 0x10001510u;
    private const uint GrantedFeatPropertyId = 0x10001516u;
    private const uint AdvancementFeatPropertyId = 0x100012EBu;
    private const uint AdvancementFeatArrayPropertyId = 0x10002125u;
    private const uint AdvancementGrsFeatTrainedPropertyId = 0x100025BEu;
    private const uint AdvancementSpellPropertyId = 0x100012E8u;
    private const uint AdvancementSpellArrayPropertyId = 0x10001529u;
    private const uint AdvancementGrsSpellTrainedPropertyId = 0x100025BDu;
    private const uint StartingSpellPreparedEntryPropertyId = 0x10001891u;
    private const uint FeatList1PropertyId = 0x100015EFu;
    private const uint FeatList2PropertyId = 0x100015F0u;
    private const uint WeaponSetShortcutType = 18u;
    private const double ServerTimerDispatchDebounceSeconds = 0.25;
    private const double EquipHotbarPrimeWindowSeconds = 2.0;
    private const string DefaultBuildScanStatus = "Click 'Scan Build, Trees, Feats & Hotbars' to browse your character's skills.";

    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    internal sealed record KnownSpellEntry(uint Did, string Name);

    internal enum BuildAbilityCategory
    {
        Hotbar = 0,
        Spell = 1,
        Enhancement = 2,
        Feat = 3
    }

    internal sealed record BuildAbilityEntry(
        BuildAbilityCategory Category,
        string Name,
        string SourceLabel,
        int Hotbar,
        int Slot,
        uint ActionDid,
        double BaseCooldownSeconds,
        int SpCost,
        bool IsHarmful,
        bool IsToggle,
        string SearchText)
    {
        public bool IsHealingOrRaiseRelevant { get; init; }
        public ushort AllowedMetamagicMask { get; init; }
    }

    internal sealed record QuickCastReadinessSnapshot(
        QuickCastReadiness[] HealReadiness,
        QuickCastReadiness[] RaiseReadiness,
        QuickCastReadiness LegacyHealReadiness,
        QuickCastReadiness LegacyRaiseReadiness,
        double CapturedAtMono)
    {
        public static readonly QuickCastReadinessSnapshot Empty = new(
            Array.Empty<QuickCastReadiness>(),
            Array.Empty<QuickCastReadiness>(),
            new QuickCastReadiness(QuickCastReadinessState.Unconfigured),
            new QuickCastReadiness(QuickCastReadinessState.Unconfigured),
            0.0);
    }

    private readonly record struct HotkeyEvent(int VirtualKey, bool Ctrl, bool Shift, bool Alt, bool IsDown, double ReceivedAt);

    private sealed record MuteSnapshot(
        FrozenSet<ulong> Ids,
        FrozenSet<string> Names,
        string[] DisplayNames)
    {
        public static readonly MuteSnapshot Empty = new(
            FrozenSet<ulong>.Empty,
            FrozenSet<string>.Empty,
            Array.Empty<string>());
    }

    private sealed record PendingSave(Settings Settings, string? CharacterKey);

    private sealed record MemberScanObservation(
        ulong Id,
        string Name,
        int HitPoints,
        int MaxHitPoints,
        int PartySlotIndex,
        bool Connected,
        int TempHitPoints,
        int SpellPoints,
        int MaxSpellPoints,
        bool HasLiveEntity,
        int? LifeStateRaw,
        bool HasSoulstoneProperty,
        int? LiveIncapBonus,
        bool IsHealBlocked,
        bool IsRaiseWarded,
        double? DistanceMeters,
        bool IsOutOfRange,
        float? PositiveHealingMultiplier,
        float? NegativeHealingMultiplier,
        float? RepairHealingMultiplier);

    private sealed record WorldSnapshot(
        ulong? CharacterId,
        string? ServerName,
        string? SelfName,
        bool InTown,
        MemberScanObservation[] Observations,
        int? SelfSpellPoints,
        bool RestoreTargetInRange,
        bool RestoreTargetDeadNonPlayer,
        HashSet<ulong> InRangeEntityIds,
        double ScanDurationMs,
        double ServerTimestamp,
        bool SelfHydrationSucceeded,
        Dictionary<uint, double>? SelfCooldownExpiries,
        Dictionary<uint, int?>? SelfChargeObservations,
        ushort? ObservedOwnedMetamagicMask = null);

    private readonly IDdoGameDataProvider _data;
    private readonly IDdoEventProvider _events;
    private readonly SettingsStore _store;
    private readonly HealerState _state = new();
    private readonly PeopleSavedTracker _savedTracker = new();
    private readonly StreakTracker _streakTracker = new();
    private readonly ReflexTracker _reflexTracker = new();
    private readonly TargetRestoreTracker _restoreTracker = new();
    private readonly RaiseLockoutTracker _raiseLockout = new();
    private readonly QuickCastCooldownTracker _cooldownTracker = new();
    private readonly HotkeyMatcher _hotkeys = new();
    private readonly ConcurrentQueue<HotkeyEvent> _hotkeyQueue = new();
    private readonly ConcurrentDictionary<ulong, bool> _partyConnected = new();
    private readonly ConcurrentDictionary<string, long> _errorLogTimestamps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<uint, ResolvedActionMetadata> _actionMetaCache = new();
    private readonly HashSet<ulong> _mutedIds = new();
    private readonly HashSet<string> _mutedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ulong> _confirmedDeadIds = new();
    private readonly Dictionary<ulong, int> _cachedIncapBonus = new();
    private readonly Dictionary<ulong, double> _raiseLockoutMirror = new();
    private readonly Dictionary<(int Bar1, int Slot1), (double PrimedAt, long ChainToken)> _equippedHotbarPrimed = new();
    private readonly Dictionary<uint, (uint Bar0, uint Slot0)> _pluginBoundMetamagicSlots = new();
    private long _equipChainSeq;
    private int _ownedMetamagicMaskBits;
    private int _ownedMetamagicsHydrated;
    private uint[] _cachedBuildSpellDids = Array.Empty<uint>();
    internal int FollowUpEquipCastDelayMs { get; set; } = 350;
    private readonly object _gate = new();
    private readonly object _diskLock = new();
    private readonly object _logLock = new();
    private readonly Timer _timer;
    private readonly Timer _saveTimer;

    private IntPtr _gameWindow;
    private int _gamePid;
    private Settings _settings;
    private Settings _publishedSettings;
    private MuteSnapshot _muteSnapshot = MuteSnapshot.Empty;
    private FrozenDictionary<ulong, double> _raiseLockoutUntil = FrozenDictionary<ulong, double>.Empty;
    private FrozenDictionary<(int Bar1, int Slot1), uint> _hotbarDidMap = FrozenDictionary<(int Bar1, int Slot1), uint>.Empty;
    private QuickCastReadinessSnapshot _quickCastReadiness = QuickCastReadinessSnapshot.Empty;
    private BuildAbilityEntry[] _scannedBuildAbilities = Array.Empty<BuildAbilityEntry>();
    private string _buildScanStatus = DefaultBuildScanStatus;
    private int _buildScanRunning;
    private int _sessionEpoch;
    private string _raidKeymapSummary = TargetPolicy.EvaluateRaidKeymapReadiness(null).Summary;
    private string? _activeCharacterKey;
    private PendingSave? _pendingSave;
    private WatchedMemberSnapshot[] _members = Array.Empty<WatchedMemberSnapshot>();
    private HashSet<ulong> _inRangeEntityIds = new();
    private AlertBannerView _view = new(
        BannerSeverity.None,
        TrackingMode.Party,
        "",
        "",
        0,
        null,
        "",
        null,
        0,
        "Starting Healers Helper (DH 5)…",
        "Targeting ready",
        true,
        0);

    internal static readonly bool IsWineRuntime = DetectWineRuntime();

    private volatile bool _disposed;
    private volatile bool _pluginEnabledFlag = true;
    private volatile bool _hotkeyCaptureActive;
    private int _tickRunning;
    private bool _inTown;
    private int _settingsRevision;
    private ulong? _character;
    private long _characterIdBits;
    private long _lastSelfCastAtBits = BitConverter.DoubleToInt64Bits(double.NegativeInfinity);
    private long _lastScanDurationMsBits;
    private int _lastScanMemberCount;
    private bool _loggedFirstPartyScan;
    private int _lastLoggedPartyCount = -1;
    private double _lastSlowScanLogAt = -100.0;
    private double _lastKeymapRefreshAt = double.NegativeInfinity;
    private double _lastHotbarMapRefreshAt = double.NegativeInfinity;
    private int? _prevSelfSp;
    private long _lastSoundGen;
    private long _lastAutoTargetGen;
    private ulong _lastAutoTargetPlayerId;
    private double _nextAutoAllowedAt;
    private string _lastTargetStatus = "Targeting ready";
    private string? _pendingUiClipboardText;

    // Pending restore target metadata snapshot for async entity hydration on next tick.
    private ulong _pendingRestoreTargetId;
    private bool _restoreTargetInRange;
    private bool _restoreTargetDeadNonPlayer;

    internal static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    internal string Folder => _store.DirectoryPath;
    public IntPtr GameWindow => Volatile.Read(ref _gameWindow);
    public int SettingsRevision => Volatile.Read(ref _settingsRevision);
    public int PeopleSaved => Volatile.Read(ref _view).PeopleSaved;
    internal double LastScanDurationMs => BitConverter.Int64BitsToDouble(Volatile.Read(ref _lastScanDurationMsBits));
    internal int LastScanMemberCount => Volatile.Read(ref _lastScanMemberCount);
    internal string? ActiveCharacterKey => Volatile.Read(ref _activeCharacterKey);
    internal QuickCastReadinessSnapshot GetQuickCastReadinessSnapshot() => Volatile.Read(ref _quickCastReadiness);
    internal BuildAbilityEntry[] GetScannedBuildAbilities() => Volatile.Read(ref _scannedBuildAbilities);
    internal bool IsBuildScanRunning => Volatile.Read(ref _buildScanRunning) != 0;
    internal string BuildScanStatus => Volatile.Read(ref _buildScanStatus);

    public Dh5HealerEngine(IDdoGameDataProvider data, IDdoEventProvider events, string folder)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _store = new SettingsStore(folder, Log);

        IntPtr initialWindow = SafeGetGameWindowHandle(data);
        Volatile.Write(ref _gameWindow, initialWindow);
        _gamePid = ResolveGamePid(data, initialWindow);

        try
        {
            _settings = _store.Load();
        }
        catch (Exception e)
        {
            _settings = new Settings();
            Log("Settings could not be loaded; defaults in use: " + e.Message);
        }

        _settings.Validate();
        _publishedSettings = _settings;
        _pluginEnabledFlag = _settings.PluginEnabled;
        _view = _view with { PluginEnabled = _settings.PluginEnabled, PeopleSaved = _settings.PeopleSaved };

        RefreshRaidKeymapSummary();
        RefreshHotbarDidMap();
        PublishQuickCastReadinessLocked(Now);

        // Subscribe to DH 5 events (each callback becomes a no-op once disposed).
        _events.KeyDown?.AddHandler(OnSdkKeyDown);
        _events.KeyUp?.AddHandler(OnSdkKeyUp);
        _events.OnLogin?.AddHandler(_ => OnSessionReset());
        _events.OnLogout?.AddHandler(() => OnSessionReset());
        _events.OnHotbarUsage?.AddHandler(OnHotbarUsed);
        _events.OnRunScript?.AddHandler(OnRunScript);

        if (_events.Party is { } partyEvents)
        {
            partyEvents.OnMemberConnectionChanged?.AddHandler((id, connected) =>
            {
                if (!_disposed && id != 0) _partyConnected[id] = connected;
                return Task.CompletedTask;
            });
            partyEvents.OnMemberJoined?.AddHandler((id, _) =>
            {
                if (!_disposed && id != 0) _partyConnected[id] = true;
                return Task.CompletedTask;
            });
            partyEvents.OnMemberLeft?.AddHandler((id, _) =>
            {
                if (!_disposed && id != 0)
                {
                    _partyConnected.TryRemove(id, out bool _);
                    lock (_gate)
                    {
                        _confirmedDeadIds.Remove(id);
                        _cachedIncapBonus.Remove(id);
                        _raiseLockout.Clear(id);
                        if (_raiseLockoutMirror.Remove(id))
                        {
                            PublishRaiseLockoutSnapshotLocked();
                            SyncMembersRaiseLockoutLocked(Now);
                        }
                    }
                }
                return Task.CompletedTask;
            });
            partyEvents.OnDisbanded?.AddHandler(() =>
            {
                if (!_disposed)
                {
                    _partyConnected.Clear();
                    lock (_gate)
                    {
                        _confirmedDeadIds.Clear();
                        _cachedIncapBonus.Clear();
                        ResetRaiseLockoutLocked();
                    }
                }
                return Task.CompletedTask;
            });
        }

        if (_events.OnChatCommand is { } chatCommands)
        {
            bool hhRegistered = chatCommands.AddHandler("hh", OnChatCommandAsync);
            bool fullRegistered = chatCommands.AddHandler("healershelper", OnChatCommandAsync);
            Log($"Chat command registration: /hh={hhRegistered}, /healershelper={fullRegistered}");
        }

        Log($"Started v{typeof(Dh5Plugin).Assembly.GetName().Version}; DH 5 Beta (VoK.Sdk 5.3.0.0).");
        _saveTimer = new Timer(_ => FlushPendingSave(), null, Timeout.Infinite, Timeout.Infinite);
        _timer = new Timer(_ => _ = TriggerTickAsync(), null, 0, 120);
    }

    internal string? TakePendingUiClipboardText() =>
        Interlocked.Exchange(ref _pendingUiClipboardText, null);

    internal void SetHotkeyCaptureActive(bool active)
    {
        bool previous = _hotkeyCaptureActive;
        _hotkeyCaptureActive = active;
        if (active && !previous)
        {
            while (_hotkeyQueue.TryDequeue(out _)) { }
        }
    }

    private Task OnSdkKeyDown(HotKeyEventArgs args)
    {
        if (_disposed || _hotkeyCaptureActive || args is null || args.Key <= 0 || args.KeyUp || args.Win || HotkeyMatcher.IsModifierKey(args.Key))
            return Task.CompletedTask;
        if (_hotkeyQueue.Count < 128)
            _hotkeyQueue.Enqueue(new HotkeyEvent(args.Key, args.Control, args.Shift, args.Alt, true, Now));
        return Task.CompletedTask;
    }

    private Task OnSdkKeyUp(HotKeyEventArgs args)
    {
        if (_disposed || args is null || args.Key <= 0 || HotkeyMatcher.IsModifierKey(args.Key))
            return Task.CompletedTask;
        if (_hotkeyQueue.Count < 128)
            _hotkeyQueue.Enqueue(new HotkeyEvent(args.Key, args.Control, args.Shift, args.Alt, false, Now));
        return Task.CompletedTask;
    }

    private Task OnHotbarUsed(IHotbarSlot? slot)
    {
        if (_disposed || !_pluginEnabledFlag)
            return Task.CompletedTask;

        double now = Now;
        RecordSelfCast(now);

        if (slot is not null)
        {
            try
            {
                int bar1 = (int)slot.Bar + 1;
                int slot1 = (int)slot.Slot + 1;
                uint refDid = (slot.ShortcutType != WeaponSetShortcutType && slot.ReferenceDid > 0)
                    ? slot.ReferenceDid
                    : 0u;
                ResolvedActionMetadata? meta = refDid > 0 ? ResolveActionMetadata(refDid) : null;
                double cd = ResolveLocalCooldownForHotbarPress(bar1, slot1, refDid, meta);
                if (cd > 0.0)
                {
                    lock (_gate)
                    {
                        if (!_disposed)
                        {
                            _cooldownTracker.RecordLocalUse(bar1, slot1, refDid, cd, now);
                            if (meta is { ResolvedActionDid: > 0 } && meta.ResolvedActionDid != refDid)
                                _cooldownTracker.RecordLocalUse(0, 0, meta.ResolvedActionDid, cd, now);
                            PublishQuickCastReadinessLocked(now);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("hotbar-usage-cd", ex);
            }
        }

        return Task.CompletedTask;
    }

    private double ResolveLocalCooldownForHotbarPress(int bar1, int slot1, uint refDid, ResolvedActionMetadata? meta)
    {
        // Equip-required items/scrolls (Inventory_CanBeEquipped == 1) must NEVER impose a blind local
        // lockout on OnHotbarUsage because press #1 only equips into main hand without casting.
        if (meta?.RequiresEquipBeforeUse == true)
            return 0.0;

        Settings snap = ReadSettingsSnapshot();
        double overrideCd = FindMatchingEntryCooldownOverride(snap.QuickHealPriority, bar1, slot1, refDid);
        if (overrideCd <= 0.0)
            overrideCd = FindMatchingEntryCooldownOverride(snap.QuickRaisePriority, bar1, slot1, refDid);
        if (overrideCd > 0.0)
            return overrideCd;

        // When hydratable server cooldown timers exist, only apply a tiny 0.25s dispatch debounce
        // instead of a blind 6.0s BaseCooldownSeconds lockout while server timers govern readiness.
        if (meta is { CooldownTimerPropIds.Length: > 0 })
            return ServerTimerDispatchDebounceSeconds;

        return meta?.BaseCooldownSeconds ?? 0.0;
    }

    private static double FindMatchingEntryCooldownOverride(QuickCastEntry[]? entries, int bar1, int slot1, uint refDid)
    {
        if (entries is null || entries.Length == 0)
            return 0.0;

        for (int i = 0; i < entries.Length; i++)
        {
            var e = entries[i];
            if (e is null || e.CooldownSeconds <= 0.0) continue;
            if ((e.IsHotbar && e.Hotbar == bar1 && e.Slot == slot1)
                || (refDid > 0 && e.ActionDid == refDid))
            {
                return e.CooldownSeconds;
            }
        }
        return 0.0;
    }

    private Task OnRunScript(ScriptEventArgs args)
    {
        if (_disposed || !_pluginEnabledFlag || args is null || args.ScriptSourceIid == 0)
            return Task.CompletedTask;
        ulong activeChar = unchecked((ulong)Volatile.Read(ref _characterIdBits));
        if (activeChar != 0 && args.ScriptSourceIid == activeChar)
            RecordSelfCast(Now);
        return Task.CompletedTask;
    }

    private Task OnChatCommandAsync(IChatCommand command)
    {
        if (_disposed || command is null)
            return Task.CompletedTask;
        return HandleChatCommandAsync(command.Rest ?? "");
    }

    internal Task HandleChatCommandAsync(string rest)
    {
        if (_disposed)
            return Task.CompletedTask;

        string trimmed = (rest ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            PrintChat("Commands: /hh on|off | party | focus | hp <5-95> | deathhp <hp|off> | range <0-150|off> | banner | raid | theme <eberron|cannith|feywild> | heal | target | mute <name|clear> | score | reset | status");
            return Task.CompletedTask;
        }

        string[] parts = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        string sub = parts[0].ToLowerInvariant();
        string arg = parts.Length > 1 ? parts[1].Trim() : "";

        switch (sub)
        {
            case "on":
                SetPluginEnabled(true);
                PrintChat("Plugin enabled.");
                break;

            case "off":
                SetPluginEnabled(false);
                PrintChat("Plugin disabled.");
                break;

            case "party":
            {
                var s = GetSettings();
                s.Mode = TrackingMode.Party;
                SaveSettings(s);
                PrintChat($"Tracking mode: Party (Alert <= {s.HpThresholdPercent}%).");
                break;
            }

            case "focus":
            {
                bool ok = FocusCurrentTarget();
                var s = GetSettings();
                PrintChat(ok
                    ? $"Focused player: {s.FocusedPlayerName} (Single-Player mode)."
                    : "Select a player character in DDO first, then run /hh focus.");
                break;
            }

            case "hp":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct) && pct is >= 5 and <= 95)
                {
                    var s = GetSettings();
                    s.HpThresholdPercent = pct;
                    SaveSettings(s);
                    PrintChat($"Low-HP alert threshold set to {pct}%.");
                }
                else
                {
                    PrintChat("Usage: /hh hp <5-95>");
                }
                break;

            case "deathhp":
                if (string.IsNullOrEmpty(arg))
                {
                    int curDeathHp = ReadSettingsSnapshot().FallbackDeathHp;
                    string curDesc = curDeathHp == 0 ? "OFF (0)" : $"{curDeathHp} HP";
                    PrintChat($"Fallback death HP (out of entity range): {curDesc}. Usage: /hh deathhp <-5000..0|off>");
                }
                else if (SettingsInput.TryParseFallbackDeathHp(arg, out int parsedDeathHp))
                {
                    var s = GetSettings();
                    s.FallbackDeathHp = parsedDeathHp;
                    SaveSettings(s);
                    PrintChat(parsedDeathHp == 0
                        ? "Fallback death HP set to OFF (0): out-of-range allies stay Incapacitated unless Dead is confirmed."
                        : $"Fallback death HP set to {parsedDeathHp} HP (used out of entity range when LifeState/IncapBonus unavailable).");
                }
                else
                {
                    PrintChat("Usage: /hh deathhp <-5000..0|off> (e.g. /hh deathhp -200, /hh deathhp 350, or /hh deathhp off)");
                }
                break;

            case "range":
                if (string.IsNullOrEmpty(arg))
                {
                    double curRange = ReadSettingsSnapshot().MaxCastRangeMeters;
                    string rangeDesc = curRange <= 0.0
                        ? "OFF (0m)"
                        : string.Create(CultureInfo.InvariantCulture, $"{curRange:0.#}m");
                    PrintChat($"Max cast range filter: {rangeDesc}. Usage: /hh range <0-150|off>");
                }
                else if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    var s = GetSettings();
                    s.MaxCastRangeMeters = 0.0;
                    SaveSettings(s);
                    PrintChat("Max cast range filter set to OFF (0m).");
                }
                else if (SettingsInput.TryDoubleRange(arg, 0.0, Settings.MaxCastRangeLimitMeters, out double parsedRange))
                {
                    var s = GetSettings();
                    s.MaxCastRangeMeters = Math.Round(parsedRange, 1);
                    SaveSettings(s);
                    PrintChat(s.MaxCastRangeMeters <= 0.0
                        ? "Max cast range filter set to OFF (0m)."
                        : string.Create(CultureInfo.InvariantCulture, $"Max cast range filter set to {s.MaxCastRangeMeters:0.#}m."));
                }
                else
                {
                    PrintChat("Usage: /hh range <0-150|off> (e.g. /hh range 30 or /hh range off)");
                }
                break;

            case "banner":
            case "hud":
            {
                ToggleBannerHud();
                var s = ReadSettingsSnapshot();
                PrintChat($"Center alert banner: {(s.HudEnabled ? "ON" : "OFF")}.");
                break;
            }

            case "raid":
            {
                var s = GetSettings();
                s.RaidHudEnabled = !s.RaidHudEnabled;
                SaveSettings(s);
                PrintChat($"Triage Raid HUD: {(s.RaidHudEnabled ? "ON" : "OFF")}.");
                break;
            }

            case "theme":
                if (string.IsNullOrEmpty(arg))
                {
                    var cur = UiThemePalette.For(ReadSettingsSnapshot().Theme);
                    PrintChat($"Active theme: {cur.DisplayName} ({cur.Key}). Options: eberron, cannith, feywild");
                }
                else if (UiThemePalette.TryParse(arg, out UiTheme parsedTheme))
                {
                    var s = GetSettings();
                    s.Theme = parsedTheme;
                    SaveSettings(s);
                    var pal = UiThemePalette.For(parsedTheme);
                    PrintChat($"UI theme set to {pal.DisplayName} ({pal.Key}).");
                }
                else
                {
                    PrintChat("Usage: /hh theme <eberron|cannith|feywild>");
                }
                break;

            case "score":
            case "scorecard":
            {
                string card = GetChatScorecard();
                _ = CopyChatScorecard();
                PrintChat(card);
                break;
            }

            case "mute":
                if (string.IsNullOrEmpty(arg))
                {
                    var muted = GetMutedPlayerNames();
                    PrintChat(muted.Count == 0
                        ? "No muted players this session. Usage: /hh mute <name> or /hh mute clear"
                        : "Muted this session: " + string.Join(", ", muted));
                }
                else if (arg.Equals("clear", StringComparison.OrdinalIgnoreCase))
                {
                    ClearMutedPlayers();
                    PrintChat("Cleared all session mutes.");
                }
                else
                {
                    var match = GetMembers().FirstOrDefault(m => string.Equals(m.Name, arg, StringComparison.OrdinalIgnoreCase));
                    bool nowMuted = ToggleMutePlayer(match?.Id ?? 0UL, match?.Name ?? arg);
                    PrintChat(nowMuted
                        ? $"Muted '{match?.Name ?? arg}' for this session."
                        : $"Unmuted '{match?.Name ?? arg}'.");
                }
                break;

            case "unmute":
                if (string.IsNullOrEmpty(arg))
                {
                    PrintChat("Usage: /hh unmute <name>");
                }
                else
                {
                    var match = GetMembers().FirstOrDefault(m => string.Equals(m.Name, arg, StringComparison.OrdinalIgnoreCase));
                    if (IsPlayerMuted(match?.Id ?? 0UL, match?.Name ?? arg))
                    {
                        ToggleMutePlayer(match?.Id ?? 0UL, match?.Name ?? arg);
                        PrintChat($"Unmuted '{match?.Name ?? arg}'.");
                    }
                    else
                    {
                        PrintChat($"'{arg}' is not currently muted.");
                    }
                }
                break;

            case "heal":
            case "cast":
            {
                bool castOk = QuickCastCriticalNowInternal(out string summary, emitFailureChat: false);
                PrintChat(castOk ? summary : $"Quick-Cast skipped: {summary}");
                break;
            }

            case "target":
            {
                bool ok = TargetCriticalNow();
                PrintChat(ok ? $"Targeted critical ally ({_lastTargetStatus})." : $"Target Critical: {_lastTargetStatus}");
                break;
            }

            case "reset":
                ResetPeopleSaved();
                PrintChat("People Saved and healer records reset to 0.");
                break;

            case "status":
            {
                var s = ReadSettingsSnapshot();
                var muted = GetMutedPlayerNames();
                string mutedPart = muted.Count > 0 ? $" | Muted: {string.Join(", ", muted)}" : "";
                string deathHpPart = s.FallbackDeathHp == 0
                    ? "OFF"
                    : s.FallbackDeathHp.ToString(CultureInfo.InvariantCulture);
                string rangePart = s.MaxCastRangeMeters <= 0.0
                    ? "OFF"
                    : string.Create(CultureInfo.InvariantCulture, $"{s.MaxCastRangeMeters:0.#}m");
                string scanPart = string.Create(CultureInfo.InvariantCulture, $"{LastScanDurationMs:0.0}ms ({LastScanMemberCount})");
                PrintChat($"Plugin={(s.PluginEnabled ? "ON" : "OFF")} | Mode={s.Mode} | HP<={s.HpThresholdPercent}% | DeathHP={deathHpPart} | Range={rangePart} | Scan={scanPart} | Theme={UiThemePalette.For(s.Theme).Key} | Banner={(s.HudEnabled ? "ON" : "OFF")} | RaidHUD={(s.RaidHudEnabled ? "ON" : "OFF")} | {GetRaidKeymapSummary()}{mutedPart}");
                break;
            }

            default:
                PrintChat($"Unknown subcommand '{sub}'. Try /hh help");
                break;
        }

        return Task.CompletedTask;
    }

    private void PrintChat(string message)
    {
        if (_disposed || string.IsNullOrWhiteSpace(message))
            return;
        try
        {
            _data.Print($"<RGB=#E2B75B>[Healer's Helper]</RGB> {message}", StandardChatChannel);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("chat-print", ex);
        }
    }

    private void RecordSelfCast(double now) =>
        Interlocked.Exchange(ref _lastSelfCastAtBits, BitConverter.DoubleToInt64Bits(now));

    private void ClearSelfCast() =>
        Interlocked.Exchange(ref _lastSelfCastAtBits, BitConverter.DoubleToInt64Bits(double.NegativeInfinity));

    private double ReadLastSelfCast() =>
        BitConverter.Int64BitsToDouble(Volatile.Read(ref _lastSelfCastAtBits));

    private Task OnSessionReset()
    {
        if (!_disposed)
        {
            lock (_gate)
            {
                if (_disposed) return Task.CompletedTask;
                _state.Reset();
                _savedTracker.Reset();
                _streakTracker.Reset();
                _reflexTracker.Reset();
                _restoreTracker.Reset();
                ResetRaiseLockoutLocked();
                _cooldownTracker.Reset();
                Volatile.Write(ref _quickCastReadiness, QuickCastReadinessSnapshot.Empty);
                _actionMetaCache.Clear();
                ResetCharacterSessionAbilityState();
                _hotkeys.Reset();
                _partyConnected.Clear();
                _mutedIds.Clear();
                _mutedNames.Clear();
                PublishMuteSnapshotLocked();
                _confirmedDeadIds.Clear();
                _cachedIncapBonus.Clear();
                _nextAutoAllowedAt = 0;
                _character = null;
                _inTown = false;
                _pendingRestoreTargetId = 0;
                _loggedFirstPartyScan = false;
                _lastLoggedPartyCount = -1;
                Volatile.Write(ref _characterIdBits, 0L);
                ClearSelfCast();
                _prevSelfSp = null;
                _lastAutoTargetGen = 0;
                _lastAutoTargetPlayerId = 0;
                _lastSoundGen = 0;
            }
            return Task.Run(ResetToSharedProfileAfterLogout);
        }
        return Task.CompletedTask;
    }

    private void ResetToSharedProfileAfterLogout()
    {
        FlushPendingSave();
        Settings? shared = LoadSharedSettingsOffThread();
        lock (_gate)
        {
            if (_disposed) return;
            if (!_character.HasValue || _character.Value == 0 || _character.Value == ulong.MaxValue)
            {
                if (shared is not null)
                    ApplySharedSettingsAfterLogoutLocked(shared);
                else
                    Volatile.Write(ref _activeCharacterKey, null);
                EvaluateLocked(Now);
            }
        }
    }

    private Settings? LoadSharedSettingsOffThread()
    {
        lock (_diskLock)
        {
            try
            {
                return _store.Load();
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("settings-load-shared", ex);
                return null;
            }
        }
    }

    private void ApplySharedSettingsAfterLogoutLocked(Settings shared)
    {
        shared.Validate();
        Volatile.Write(ref _activeCharacterKey, null);
        _settings = shared;
        Volatile.Write(ref _publishedSettings, shared);
        _pluginEnabledFlag = shared.PluginEnabled;
        Interlocked.Increment(ref _settingsRevision);
        PublishQuickCastReadinessLocked(Now);
    }

    private void CommitSettingsLocked(Settings updated)
    {
        updated.Validate();
        _settings = updated;
        Volatile.Write(ref _publishedSettings, updated);
        _pluginEnabledFlag = updated.PluginEnabled;
        Interlocked.Increment(ref _settingsRevision);
        PublishQuickCastReadinessLocked(Now);
        ScheduleDebouncedSave(updated, Volatile.Read(ref _activeCharacterKey));
    }

    private void ScheduleDebouncedSave(Settings snapshot, string? characterKey)
    {
        Volatile.Write(ref _pendingSave, new PendingSave(snapshot, characterKey));
        if (_disposed)
            return;

        try
        {
            _saveTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Shutdown race; Dispose() flushes synchronously.
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("save-timer", ex);
        }
    }

    internal void FlushPendingSave()
    {
        lock (_diskLock)
        {
            PendingSave? pending = Interlocked.Exchange(ref _pendingSave, null);
            if (pending is null)
                return;

            try
            {
                if (!string.IsNullOrEmpty(pending.CharacterKey))
                    _store.SaveForCharacter(pending.CharacterKey, pending.Settings);
                else
                    _store.Save(pending.Settings);
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("settings-save", ex);
            }
        }
    }

    internal Settings ReadSettingsSnapshot() => Volatile.Read(ref _publishedSettings);

    public Settings GetSettings() => ReadSettingsSnapshot().Copy();

    public void SaveSettings(Settings settings)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var copy = settings.Copy();
            copy.CopyLiveStatsFrom(_settings);
            double prevMaxRange = _settings.MaxCastRangeMeters;
            bool turnedOff = _settings.PluginEnabled && !copy.PluginEnabled;
            bool pausedMode = copy.Mode == TrackingMode.Off;
            CommitSettingsLocked(copy);
            if (Math.Abs(copy.MaxCastRangeMeters - prevMaxRange) > 0.0001 && _members.Length > 0)
            {
                RecomputeMembersRangeLocked(copy.MaxCastRangeMeters);
            }
            if (turnedOff)
            {
                ResetTransientOnDisableLocked();
            }
            else
            {
                if (pausedMode)
                {
                    _savedTracker.Reset();
                    _reflexTracker.Reset();
                }

                if (!copy.RestorePreviousTargetAfterHeal || pausedMode || copy.TargetingMethod == TargetMethod.Off)
                {
                    _restoreTracker.Reset();
                    _pendingRestoreTargetId = 0;
                }
            }
            EvaluateLocked(Now);
        }
    }

    private void RecomputeMembersRangeLocked(double maxCastRangeMeters)
    {
        var current = _members;
        if (current.Length == 0)
            return;

        WatchedMemberSnapshot[]? updated = null;
        for (int i = 0; i < current.Length; i++)
        {
            var m = current[i];
            bool outOfRange = m.PartySlotIndex == 0 || !double.IsFinite(maxCastRangeMeters) || maxCastRangeMeters <= 0.0
                ? false
                : m.DistanceMeters is double dist
                    ? dist > maxCastRangeMeters
                    : !_inRangeEntityIds.Contains(m.Id);
            if (m.IsOutOfRange != outOfRange)
            {
                updated ??= (WatchedMemberSnapshot[])current.Clone();
                updated[i] = m with { IsOutOfRange = outOfRange };
            }
        }

        if (updated is not null)
            Volatile.Write(ref _members, updated);
    }

    public void SavePosition(double x, double y)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var copy = _settings.Copy();
            copy.HudX = x;
            copy.HudY = y;
            CommitSettingsLocked(copy);
        }
    }

    public void SaveBannerLayout(double x, double y, int fontSizePixels, int bannerOpacity)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var copy = _settings.Copy();
            copy.HudX = x;
            copy.HudY = y;
            copy.FontSizePixels = fontSizePixels;
            copy.BannerOpacity = bannerOpacity;
            CommitSettingsLocked(copy);
        }
    }

    public void SaveStatusPosition(double x, double y)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var copy = _settings.Copy();
            copy.StatusHudX = x;
            copy.StatusHudY = y;
            CommitSettingsLocked(copy);
        }
    }

    public void SaveRaidHudPosition(double x, double y)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var copy = _settings.Copy();
            copy.RaidHudX = x;
            copy.RaidHudY = y;
            CommitSettingsLocked(copy);
        }
    }

    public AlertBannerView View() => Volatile.Read(ref _view);

    public WatchedMemberSnapshot[] GetMembers() => Volatile.Read(ref _members);

    public void Report(string message) => Log(message);

    public void TogglePluginEnabled()
    {
        lock (_gate)
        {
            if (_disposed) return;
            SetPluginEnabledLocked(!_settings.PluginEnabled, Now);
        }
    }

    public void SetRaidHudEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || _settings.RaidHudEnabled == enabled)
                return;
            var updated = _settings.Copy();
            updated.RaidHudEnabled = enabled;
            updated.RaidHudDefaultSchemaVersion = Settings.CurrentRaidHudDefaultSchemaVersion;
            CommitSettingsLocked(updated);
        }
    }

    public void SetPluginEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed) return;
            SetPluginEnabledLocked(enabled, Now);
        }
    }

    public void ToggleBannerHud()
    {
        lock (_gate)
        {
            if (_disposed) return;
            ToggleBannerHudLocked(Now);
        }
    }

    public void ResetPeopleSaved()
    {
        lock (_gate)
        {
            if (_disposed) return;
            ResetPeopleSavedLocked(Now);
        }
    }

    private void ResetPeopleSavedLocked(double now)
    {
        var copy = _settings.Copy();
        copy.ResetLiveStats();
        CommitSettingsLocked(copy);
        if (_settings.PluginEnabled)
            _state.SetNotice("STATS RESET", "People Saved and healer records reset to 0", 1.8, now);
        EvaluateLocked(now);
    }

    public string GetChatScorecard() => HealerStats.FormatChatScorecard(ReadSettingsSnapshot());

    public bool CopyChatScorecard()
    {
        string card;
        lock (_gate)
        {
            if (_disposed) return false;
            card = HealerStats.FormatChatScorecard(_settings);
            if (_settings.PluginEnabled)
            {
                _state.SetNotice("SCORECARD COPIED", "Paste into DDO chat (/p or /raid)", 2.0, Now);
                EvaluateLocked(Now);
            }
        }

        return TryCopyTextToClipboard(card);
    }

    internal bool TryCopyTextToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        // Never invoke single-threaded ImGui.SetClipboardText off the render thread:
        // prefer Win32 clipboard directly, and fall back to a volatile handoff drained on ImGui_Render().
        if (TryCopyTextToWin32Clipboard(text))
            return true;

        Interlocked.Exchange(ref _pendingUiClipboardText, text);
        return true;
    }

    internal static bool TryCopyTextToWin32Clipboard(string text)
    {
        if (string.IsNullOrEmpty(text) || !OperatingSystem.IsWindows())
            return false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(10);
                continue;
            }

            try
            {
                if (!EmptyClipboard())
                    return false;

                byte[] bytes = System.Text.Encoding.Unicode.GetBytes(text + "\0");
                IntPtr hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)bytes.Length);
                if (hGlobal == IntPtr.Zero)
                    return false;

                IntPtr locked = GlobalLock(hGlobal);
                if (locked == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    return false;
                }

                try
                {
                    Marshal.Copy(bytes, 0, locked, bytes.Length);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }

                if (SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    return false;
                }

                // Ownership transferred to the OS clipboard on success.
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                CloseClipboard();
            }
        }

        return false;
    }

    public bool IsPlayerMuted(ulong id, string? name)
    {
        MuteSnapshot snap = Volatile.Read(ref _muteSnapshot);
        if (id != 0 && snap.Ids.Contains(id)) return true;
        if (!string.IsNullOrWhiteSpace(name) && snap.Names.Contains(name.Trim())) return true;
        return false;
    }

    public bool ToggleMutePlayer(ulong id, string? name)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            string cleanName = (name ?? "").Trim();
            if (IsPlayerMutedLocked(id, cleanName))
            {
                if (id != 0) _mutedIds.Remove(id);
                if (!string.IsNullOrEmpty(cleanName)) _mutedNames.Remove(cleanName);
                PublishMuteSnapshotLocked();
                if (_settings.PluginEnabled)
                    _state.SetNotice($"UNMUTED: {(string.IsNullOrEmpty(cleanName) ? $"ID {id}" : cleanName)}", "Alerts resumed for this player", 1.8, Now);
                EvaluateLocked(Now);
                return false;
            }

            if (id != 0) _mutedIds.Add(id);
            if (!string.IsNullOrEmpty(cleanName)) _mutedNames.Add(cleanName);
            PublishMuteSnapshotLocked();
            if (_settings.PluginEnabled)
                _state.SetNotice($"MUTED: {(string.IsNullOrEmpty(cleanName) ? $"ID {id}" : cleanName)}", "Session alerts suppressed (Pale Master / ignore)", 1.8, Now);
            EvaluateLocked(Now);
            return true;
        }
    }

    public void ClearMutedPlayers()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _mutedIds.Clear();
            _mutedNames.Clear();
            PublishMuteSnapshotLocked();
            if (_settings.PluginEnabled)
                _state.SetNotice("MUTES CLEARED", "All party members unmuted for this session", 1.8, Now);
            EvaluateLocked(Now);
        }
    }

    public IReadOnlyCollection<string> GetMutedPlayerNames() =>
        Volatile.Read(ref _muteSnapshot).DisplayNames;

    private void PublishMuteSnapshotLocked()
    {
        if (_mutedNames.Count == 0 && _mutedIds.Count == 0)
        {
            Volatile.Write(ref _muteSnapshot, MuteSnapshot.Empty);
            return;
        }

        var display = new List<string>(_mutedNames);
        foreach (ulong id in _mutedIds)
        {
            var found = _members.FirstOrDefault(m => m.Id == id);
            if (found is not null && !string.IsNullOrWhiteSpace(found.Name) && !_mutedNames.Contains(found.Name))
                display.Add(found.Name);
        }

        var snapshot = new MuteSnapshot(
            _mutedIds.ToFrozenSet(),
            _mutedNames.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            display.ToArray());
        Volatile.Write(ref _muteSnapshot, snapshot);
    }

    internal bool IsRaiseLockedOut(ulong targetId)
    {
        if (targetId == 0 || targetId == ulong.MaxValue)
            return false;

        var snap = Volatile.Read(ref _raiseLockoutUntil);
        return snap.TryGetValue(targetId, out double until) && Now < until;
    }

    internal double GetRaiseLockoutRemainingSeconds(ulong targetId)
    {
        if (targetId == 0 || targetId == ulong.MaxValue)
            return 0.0;

        var snap = Volatile.Read(ref _raiseLockoutUntil);
        if (snap.TryGetValue(targetId, out double until))
        {
            double rem = until - Now;
            return rem > 0.0 ? rem : 0.0;
        }
        return 0.0;
    }

    private void RecordRaiseAttemptLocked(ulong targetId, double now)
    {
        bool lockedOut = _raiseLockout.RecordAttempt(targetId, now);
        if (lockedOut)
        {
            double remaining = _raiseLockout.GetLockoutRemainingSeconds(targetId, now);
            _raiseLockoutMirror[targetId] = now + remaining;
            PublishRaiseLockoutSnapshotLocked();
            SyncMembersRaiseLockoutLocked(now);
        }
    }

    private void PruneRaiseLockoutLocked(WatchedMemberSnapshot[] members, double now)
    {
        _raiseLockout.PruneAndClearRevived(members, now);
        if (_raiseLockoutMirror.Count == 0)
            return;

        List<ulong>? expired = null;
        foreach (ulong id in _raiseLockoutMirror.Keys)
        {
            if (!_raiseLockout.IsLockedOut(id, now))
            {
                expired ??= new List<ulong>();
                expired.Add(id);
            }
        }

        if (expired is not null)
        {
            for (int i = 0; i < expired.Count; i++)
                _raiseLockoutMirror.Remove(expired[i]);
            PublishRaiseLockoutSnapshotLocked();
        }
    }

    private void ResetRaiseLockoutLocked()
    {
        _raiseLockout.Reset();
        if (_raiseLockoutMirror.Count > 0)
        {
            _raiseLockoutMirror.Clear();
            PublishRaiseLockoutSnapshotLocked();
            SyncMembersRaiseLockoutLocked(Now);
        }
    }

    private void SyncMembersRaiseLockoutLocked(double now)
    {
        var current = _members;
        if (current.Length == 0)
            return;

        WatchedMemberSnapshot[]? updated = null;
        for (int i = 0; i < current.Length; i++)
        {
            var m = current[i];
            bool locked = m.IsTrulyDead && _raiseLockout.IsLockedOut(m.Id, now);
            if (m.IsRaiseLockedOut != locked)
            {
                updated ??= (WatchedMemberSnapshot[])current.Clone();
                updated[i] = m with { IsRaiseLockedOut = locked };
            }
        }

        if (updated is not null)
            Volatile.Write(ref _members, updated);
    }

    private void SyncRaiseLockoutArrayInPlace(WatchedMemberSnapshot[] members, double now)
    {
        for (int i = 0; i < members.Length; i++)
        {
            var m = members[i];
            bool locked = m.IsTrulyDead && _raiseLockout.IsLockedOut(m.Id, now);
            if (m.IsRaiseLockedOut != locked)
                members[i] = m with { IsRaiseLockedOut = locked };
        }
    }

    private void PublishRaiseLockoutSnapshotLocked()
    {
        Volatile.Write(
            ref _raiseLockoutUntil,
            _raiseLockoutMirror.Count == 0
                ? FrozenDictionary<ulong, double>.Empty
                : _raiseLockoutMirror.ToFrozenDictionary());
    }

    public string GetRaidKeymapSummary() => Volatile.Read(ref _raidKeymapSummary);

    private void RefreshRaidKeymapSummary()
    {
        string summary;
        try
        {
            if (_data.Keymap is null)
            {
                summary = TargetPolicy.EvaluateRaidKeymapReadiness(null).Summary;
            }
            else
            {
                summary = TargetPolicy.EvaluateRaidKeymapReadiness(action =>
                {
                    try { return _data.Keymap.GetHotkey(action) is not null; }
                    catch (Exception ex)
                    {
                        LogErrorRateLimited("keymap-hotkey", ex);
                        return false;
                    }
                }).Summary;
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("keymap-summary", ex);
            summary = TargetPolicy.EvaluateRaidKeymapReadiness(null).Summary;
        }

        Volatile.Write(ref _raidKeymapSummary, summary);
        _lastKeymapRefreshAt = Now;
    }

    internal KnownSpellEntry[] ScanKnownSpells()
    {
        var distinctDids = new HashSet<uint>();
        CollectSpellbookDids(distinctDids, preparedSet: null);

        uint[] cachedBuildSpells = Volatile.Read(ref _cachedBuildSpellDids);
        for (int i = 0; i < cachedBuildSpells.Length; i++)
            if (cachedBuildSpells[i] != 0) distinctDids.Add(cachedBuildSpells[i]);

        // If GetSpellbooks() was empty (e.g., mid-session DH attach) and no cached build spells exist yet,
        // kick off a quick non-blocking background fetch so subsequent clicks / scans include ICharacter spells.
        if (distinctDids.Count == 0)
        {
            ulong? charId = SafeGetCurrentCharacterId();
            if (charId is > 0 and < ulong.MaxValue)
            {
                try
                {
                    Task<ICharacter?> buildTask = SafeGetCharacterBuildDataAsync(charId.Value);
                    if (buildTask.IsCompletedSuccessfully && buildTask.Result?.Properties is { } charProps)
                    {
                        var featDids = new HashSet<uint>();
                        CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
                        CollectTrainedSpellDidsFromProperties(charProps, distinctDids, depth: 0);
                        CollectGrantedSpellDidsFromFeats(featDids, distinctDids);
                        Volatile.Write(ref _cachedBuildSpellDids, distinctDids.ToArray());
                    }
                }
                catch (Exception ex)
                {
                    LogErrorRateLimited("scan-spellbooks-char", ex);
                }
            }
        }

        return BuildKnownSpellEntries(distinctDids);
    }

    internal async Task<KnownSpellEntry[]> ScanKnownSpellsAsync()
    {
        var distinctDids = new HashSet<uint>();
        CollectSpellbookDids(distinctDids, preparedSet: null);

        ulong? charId = SafeGetCurrentCharacterId();
        if (charId is > 0 and < ulong.MaxValue)
        {
            try
            {
                ICharacter? buildData = await SafeGetCharacterBuildDataAsync(charId.Value).ConfigureAwait(false);
                if (buildData?.Properties is { } charProps)
                {
                    var buildSpells = new HashSet<uint>();
                    var featDids = new HashSet<uint>();
                    CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
                    CollectTrainedSpellDidsFromProperties(charProps, buildSpells, depth: 0);
                    CollectGrantedSpellDidsFromFeats(featDids, buildSpells);
                    foreach (uint sd in buildSpells)
                        distinctDids.Add(sd);
                    Volatile.Write(ref _cachedBuildSpellDids, buildSpells.ToArray());
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("scan-spellbooks-async", ex);
            }
        }

        return BuildKnownSpellEntries(distinctDids);
    }

    private void CollectSpellbookDids(HashSet<uint> target, HashSet<uint>? preparedSet)
    {
        try
        {
            var spellbooks = _data.GetSpellbooks();
            if (spellbooks is null)
                return;

            foreach (var book in spellbooks)
            {
                if (book is null) continue;
                if (book.PreparedSpells is not null)
                {
                    foreach (uint did in book.PreparedSpells)
                    {
                        if (did != 0)
                        {
                            preparedSet?.Add(did);
                            target.Add(did);
                        }
                    }
                }
                if (book.KnownSpells is not null)
                {
                    foreach (uint did in book.KnownSpells)
                    {
                        if (did != 0)
                            target.Add(did);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-spellbooks", ex);
        }
    }

    private KnownSpellEntry[] BuildKnownSpellEntries(HashSet<uint> distinctDids)
    {
        var results = new List<KnownSpellEntry>(distinctDids.Count);
        foreach (uint did in distinctDids)
        {
            string name = ResolveWeenieSpellName(did);
            results.Add(new KnownSpellEntry(did, name));
        }

        results.Sort((a, b) =>
        {
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            return cmp != 0 ? cmp : a.Did.CompareTo(b.Did);
        });
        return results.ToArray();
    }

    private string ResolveWeenieSpellName(uint did)
    {
        ResolvedActionMetadata meta = ResolveActionMetadata(did);
        if (!string.IsNullOrWhiteSpace(meta.Name))
            return meta.Name;
        return string.Create(CultureInfo.InvariantCulture, $"Spell 0x{did:X}");
    }

    internal ResolvedActionMetadata ResolveActionMetadata(uint did)
    {
        if (did == 0)
        {
            return new ResolvedActionMetadata(0, 0, "", Array.Empty<uint>(), null, 0.0, 0, false, false, false);
        }

        if (_actionMetaCache.TryGetValue(did, out var cached))
            return cached;

        if (_actionMetaCache.Count >= MaxMetadataCacheEntries)
            _actionMetaCache.Clear();

        string resolvedName = "";
        uint resolvedActionDid = 0;
        var timerIds = new List<uint>(3);
        uint? requiredNonZeroPropId = null;
        double baseCooldownSeconds = 0.0;
        int spCost = 0;
        bool isActive = false;
        bool isToggle = false;
        bool isHarmful = false;
        bool canBeAppliedToTheDead = false;
        bool baseCanBeEquipped = false;
        bool hasUsageOrScrollTimer = false;
        ushort allowedMetamagicMask = 0;
        bool hop0PropsLoaded = false;
        bool hadError = false;

        try
        {
            uint currentDid = did;
            Span<uint> visited = stackalloc uint[7];
            int visitedCount = 0;
            bool followedUsageAction = false;
            bool followedSpellMaster = false;
            bool lockedOuterActiveFeat = false;

            static bool IsVisited(uint candidate, ReadOnlySpan<uint> seen, int count)
            {
                for (int v = 0; v < count; v++)
                {
                    if (seen[v] == candidate)
                        return true;
                }
                return false;
            }

            for (int hop = 0; hop < 6 && currentDid != 0; hop++)
            {
                if (IsVisited(currentDid, visited, visitedCount))
                    break;
                visited[visitedCount++] = currentDid;

                IPropertyCollection? props = _data.GetWeenieProperties(currentDid);
                if (props is null)
                    break;
                if (hop == 0)
                {
                    hop0PropsLoaded = true;
                    baseCanBeEquipped = TryReadBoolWeenieProp(props, InventoryCanBeEquippedPropertyId) == true;
                }

                if (string.IsNullOrEmpty(resolvedName) && TryExtractWeenieName(props, currentDid) is { Length: > 0 } extractedName)
                    resolvedName = extractedName;

                int hopSpCost = TryReadPositiveIntWeenieProp(props, SpellSpCostOverridePropertyId)
                    ?? TryReadPositiveIntWeenieProp(props, ActionSpCostPropertyId)
                    ?? 0;
                if (spCost == 0 && hopSpCost > 0)
                    spCost = hopSpCost;

                bool hopActive = TryReadBoolWeenieProp(props, ActionIsActivePropertyId) == true;
                bool hopToggle = TryReadBoolWeenieProp(props, ActionIsTogglePropertyId) == true;
                bool hopHarmful = TryReadBoolWeenieProp(props, ActionIsHarmfulPropertyId) == true;
                if (hopActive) isActive = true;
                if (hopToggle) isToggle = true;
                if (hopHarmful) isHarmful = true;

                if (TryReadBoolWeenieProp(props, EffectCanBeAppliedToTheDeadPropertyId) == true)
                    canBeAppliedToTheDead = true;

                uint? hopMetaMask = ReadPropertyIdRef(props, SpellMetamagicFlagsPropertyId);
                if (hopMetaMask is > 0)
                    allowedMetamagicMask |= unchecked((ushort)(hopMetaMask.Value & 0xFFFFu));

                double hopCd = 0.0;
                hopCd = Math.Max(hopCd, TryReadCooldownDurationWeenieProp(props, ActionCooldownDuration1PropertyId));
                hopCd = Math.Max(hopCd, TryReadCooldownDurationWeenieProp(props, ActionCooldownDuration2PropertyId));
                hopCd = Math.Max(hopCd, TryReadCooldownDurationWeenieProp(props, ActionCooldownDuration3PropertyId));
                if (hopCd > baseCooldownSeconds)
                    baseCooldownSeconds = hopCd;

                bool hopHasTimers = false;
                uint? t1 = ReadPropertyIdRef(props, ActionCooldownTimer1PropertyId);
                uint? t2 = ReadPropertyIdRef(props, ActionCooldownTimer2PropertyId);
                uint? t3 = ReadPropertyIdRef(props, ActionCooldownTimer3PropertyId);
                if (t1 is > 0 && !timerIds.Contains(t1.Value)) { timerIds.Add(t1.Value); hopHasTimers = true; }
                if (t2 is > 0 && !timerIds.Contains(t2.Value)) { timerIds.Add(t2.Value); hopHasTimers = true; }
                if (t3 is > 0 && !timerIds.Contains(t3.Value)) { timerIds.Add(t3.Value); hopHasTimers = true; }

                if (t1 is ScrollCooldownTimerPropertyId or WandCooldownTimerPropertyId
                    || t2 is ScrollCooldownTimerPropertyId or WandCooldownTimerPropertyId
                    || t3 is ScrollCooldownTimerPropertyId or WandCooldownTimerPropertyId)
                {
                    hasUsageOrScrollTimer = true;
                }

                uint? reqProp = ReadPropertyIdRef(props, FeatActivationCounterNamePropertyId)
                    ?? ReadPropertyIdRef(props, ActionRequiredNonZeroPropId);
                if (!requiredNonZeroPropId.HasValue && reqProp is > 0)
                    requiredNonZeroPropId = reqProp.Value;

                // CRITICAL: When an outer Feat/SLA already has Action_IsActive == true (e.g., Rejuvenation Cocoon,
                // Renewal, Healing Pillar, Close Wounds SLA, Curative Admixture: Heal), KEEP that outer Feat DID as
                // resolvedActionDid so SLA SpCost and SLA Timer1 are preserved while we inspect GrantedSpell ->
                // Spell_Master for SpellMetamagicFlags (0x1000204C), CanBeAppliedToTheDead (0x10000FC0), & timers!
                if (!lockedOuterActiveFeat && !followedSpellMaster)
                {
                    if (hopActive && !followedUsageAction)
                    {
                        resolvedActionDid = currentDid;
                        lockedOuterActiveFeat = true;
                    }
                    else if (followedUsageAction || hopActive || hopHasTimers || hopCd > 0.0 || hopSpCost > 0 || reqProp is > 0)
                    {
                        resolvedActionDid = currentDid;
                    }
                }

                uint nextUsageDid = ReadPropertyIdRef(props, UsageActionDidPropertyId) ?? 0u;
                if (nextUsageDid != 0 && !IsVisited(nextUsageDid, visited, visitedCount))
                {
                    hasUsageOrScrollTimer = true;
                    currentDid = nextUsageDid;
                    followedUsageAction = true;
                    continue;
                }

                uint nextSpellDid = ReadPropertyIdRef(props, SpellPropertyId) ?? 0u;
                if (nextSpellDid != 0 && !IsVisited(nextSpellDid, visited, visitedCount))
                {
                    if (resolvedActionDid == 0)
                        resolvedActionDid = currentDid;
                    currentDid = nextSpellDid;
                    followedUsageAction = true;
                    continue;
                }

                uint nextGrantedSpell = ReadPropertyIdRef(props, FeatGrantedSpellPropertyId)
                    ?? ReadFirstFeatDidFromArray(props, FeatGrantedSpellsArrayPropertyId)
                    ?? 0u;
                if (nextGrantedSpell != 0 && !IsVisited(nextGrantedSpell, visited, visitedCount))
                {
                    if (resolvedActionDid == 0 && hopActive)
                    {
                        resolvedActionDid = currentDid;
                        lockedOuterActiveFeat = true;
                    }
                    currentDid = nextGrantedSpell;
                    if (!lockedOuterActiveFeat)
                        followedUsageAction = true;
                    continue;
                }

                uint nextSpellMaster = ReadPropertyIdRef(props, SpellMasterPropertyId) ?? 0u;
                if (nextSpellMaster != 0 && !IsVisited(nextSpellMaster, visited, visitedCount))
                {
                    if (resolvedActionDid == 0)
                        resolvedActionDid = currentDid;
                    followedSpellMaster = true;
                    currentDid = nextSpellMaster;
                    continue;
                }

                uint nextBaseFeat = ReadPropertyIdRef(props, FeatBaseFeatPropertyId) ?? 0u;
                if (nextBaseFeat != 0 && !IsVisited(nextBaseFeat, visited, visitedCount))
                {
                    currentDid = nextBaseFeat;
                    continue;
                }

                uint nextDid = ReadPropertyIdRef(props, EnhancementCellFeatPropertyId)
                    ?? ReadFirstFeatDidFromArray(props, EnhancementCellFeatArrayPropertyId)
                    ?? ReadPropertyIdRef(props, FeatPropertyId)
                    ?? 0u;
                if (nextDid == 0 || IsVisited(nextDid, visited, visitedCount))
                    break;
                currentDid = nextDid;
            }
        }
        catch (Exception ex)
        {
            hadError = true;
            LogErrorRateLimited("weenie-meta", ex);
        }

        bool requiresEquipBeforeUse = baseCanBeEquipped && hasUsageOrScrollTimer;
        bool isHealingOrRaiseRelevant = HealerAbilityClassifier.IsHealingOrRaiseRelevant(resolvedName, canBeAppliedToTheDead);

        var meta = new ResolvedActionMetadata(
            did,
            resolvedActionDid != 0 ? resolvedActionDid : did,
            resolvedName,
            timerIds.Count == 0 ? Array.Empty<uint>() : timerIds.ToArray(),
            requiredNonZeroPropId,
            baseCooldownSeconds,
            spCost,
            isActive,
            isToggle,
            isHarmful)
        {
            IsHealingOrRaiseRelevant = isHealingOrRaiseRelevant,
            RequiresEquipBeforeUse = requiresEquipBeforeUse,
            AllowedMetamagicMask = allowedMetamagicMask,
            CanBeAppliedToTheDead = canBeAppliedToTheDead
        };

        if (hop0PropsLoaded && !hadError && (!string.IsNullOrEmpty(resolvedName) || _data.PropertyMaster is not null))
            _actionMetaCache[did] = meta;
        return meta;
    }

    internal string ResolveEntryDisplayName(QuickCastEntry? entry)
    {
        if (entry is null || !entry.IsConfigured)
            return "Unconfigured";

        if (!string.IsNullOrWhiteSpace(entry.Name))
            return entry.FormatLabel();

        ResolvedActionMetadata? meta = ResolveMetadataForEntry(entry);
        if (!string.IsNullOrWhiteSpace(meta?.Name))
        {
            return entry.IsHotbar
                ? string.Create(CultureInfo.InvariantCulture, $"{meta.Name} (B{entry.Hotbar}:S{entry.Slot})")
                : meta.Name;
        }

        return entry.FormatLabel();
    }

    internal ushort GetAllowedMetamagicMaskForEntry(QuickCastEntry? entry)
    {
        ResolvedActionMetadata? meta = ResolveMetadataForEntry(entry);
        return MetamagicCatalog.SupportedMaskFor(meta?.AllowedMetamagicMask ?? 0);
    }

    internal ushort OwnedMetamagicMask => unchecked((ushort)Volatile.Read(ref _ownedMetamagicMaskBits));
    internal bool OwnedMetamagicsHydrated => Volatile.Read(ref _ownedMetamagicsHydrated) != 0;

    private void MaskEffectiveMetamagics(ushort requestedOn, ushort requestedOff, out ushort effectiveOn, out ushort effectiveOff)
    {
        ushort owned = OwnedMetamagicMask;
        ushort capMask = (OwnedMetamagicsHydrated || owned != 0)
            ? owned
            : (ushort)MetamagicFlags.KnownSupportedMask;
        effectiveOn = (ushort)(requestedOn & capMask);
        effectiveOff = (ushort)(requestedOff & capMask & ~effectiveOn);
    }

    internal bool CanHealMemberWithConfiguredChain(WatchedMemberSnapshot member)
    {
        if (member is null)
            return false;
        if (member.IsTrulyDead)
            return !member.IsRaiseWarded && !member.IsRaiseLockedOut;

        Settings snap = ReadSettingsSnapshot();
        return HealerAbilityClassifier.HasCompatibleHealEntry(
            member,
            snap.GetEffectiveQuickCastChain(isRaise: false),
            ResolveEntryNameForChannel);
    }

    private bool CanHealMemberLocked(WatchedMemberSnapshot member)
    {
        if (member.IsTrulyDead)
            return !member.IsRaiseWarded && !member.IsRaiseLockedOut;

        return HealerAbilityClassifier.HasCompatibleHealEntry(
            member,
            _settings.GetEffectiveQuickCastChain(isRaise: false),
            ResolveEntryNameForChannel);
    }

    private string? ResolveEntryNameForChannel(QuickCastEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Name))
            return entry.Name;
        return ResolveMetadataForEntry(entry)?.Name;
    }

    private void ResetCharacterSessionAbilityState()
    {
        Interlocked.Increment(ref _sessionEpoch);
        Volatile.Write(ref _scannedBuildAbilities, Array.Empty<BuildAbilityEntry>());
        Volatile.Write(ref _buildScanStatus, DefaultBuildScanStatus);
        Volatile.Write(ref _hotbarDidMap, FrozenDictionary<(int Bar1, int Slot1), uint>.Empty);
        Volatile.Write(ref _cachedBuildSpellDids, Array.Empty<uint>());
        Volatile.Write(ref _ownedMetamagicMaskBits, 0);
        Volatile.Write(ref _ownedMetamagicsHydrated, 0);
        _equippedHotbarPrimed.Clear();
        _pluginBoundMetamagicSlots.Clear();
        _lastHotbarMapRefreshAt = double.NegativeInfinity;
    }

    private ResolvedActionMetadata? ResolveMetadataForEntry(QuickCastEntry? entry)
    {
        if (entry is null || !entry.IsConfigured)
            return null;

        uint lookupDid = entry.ActionDid;
        if (lookupDid == 0 && entry.IsHotbar)
        {
            var map = Volatile.Read(ref _hotbarDidMap);
            map.TryGetValue((entry.Hotbar, entry.Slot), out lookupDid);
        }

        return lookupDid > 0 ? ResolveActionMetadata(lookupDid) : null;
    }

    private void RefreshHotbarDidMap()
    {
        int startEpoch = Volatile.Read(ref _sessionEpoch);
        try
        {
            var slots = _data.GetHotbarMap();
            if (Volatile.Read(ref _sessionEpoch) != startEpoch)
                return;

            if (slots is null)
            {
                Volatile.Write(ref _hotbarDidMap, FrozenDictionary<(int Bar1, int Slot1), uint>.Empty);
                _lastHotbarMapRefreshAt = Now;
                return;
            }

            var map = new Dictionary<(int Bar1, int Slot1), uint>(64);
            foreach (var slot in slots)
            {
                if (slot is null || slot.Bar >= 20 || slot.Slot >= 10)
                    continue;
                if (slot.ShortcutType != WeaponSetShortcutType && slot.ReferenceDid > 0)
                {
                    map[((int)slot.Bar + 1, (int)slot.Slot + 1)] = slot.ReferenceDid;
                }
            }

            if (Volatile.Read(ref _sessionEpoch) == startEpoch)
            {
                Volatile.Write(
                    ref _hotbarDidMap,
                    map.Count == 0 ? FrozenDictionary<(int Bar1, int Slot1), uint>.Empty : map.ToFrozenDictionary());
                _lastHotbarMapRefreshAt = Now;
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("hotbar-map", ex);
            if (Volatile.Read(ref _sessionEpoch) == startEpoch)
                _lastHotbarMapRefreshAt = Now;
        }
    }

    private void PublishQuickCastReadinessLocked(double now)
    {
        QuickCastEntry[] healEntries = _settings.QuickHealPriority ?? Array.Empty<QuickCastEntry>();
        QuickCastEntry[] raiseEntries = _settings.QuickRaisePriority ?? Array.Empty<QuickCastEntry>();
        int? selfSp = _prevSelfSp;

        QuickCastReadiness[] healReadiness = healEntries.Length == 0
            ? Array.Empty<QuickCastReadiness>()
            : new QuickCastReadiness[healEntries.Length];
        for (int i = 0; i < healEntries.Length; i++)
        {
            var entry = healEntries[i];
            healReadiness[i] = _cooldownTracker.Evaluate(entry, ResolveMetadataForEntry(entry), selfSp, now);
        }

        QuickCastReadiness[] raiseReadiness = raiseEntries.Length == 0
            ? Array.Empty<QuickCastReadiness>()
            : new QuickCastReadiness[raiseEntries.Length];
        for (int i = 0; i < raiseEntries.Length; i++)
        {
            var entry = raiseEntries[i];
            raiseReadiness[i] = _cooldownTracker.Evaluate(entry, ResolveMetadataForEntry(entry), selfSp, now);
        }

        QuickCastReadiness legacyHeal = EvaluateLegacyQuickCastReadinessLocked(isRaise: false, selfSp, now);
        QuickCastReadiness legacyRaise = EvaluateLegacyQuickCastReadinessLocked(isRaise: true, selfSp, now);

        Volatile.Write(
            ref _quickCastReadiness,
            new QuickCastReadinessSnapshot(healReadiness, raiseReadiness, legacyHeal, legacyRaise, now));
    }

    private QuickCastReadiness EvaluateLegacyQuickCastReadinessLocked(bool isRaise, int? selfSp, double now)
    {
        int bar = isRaise ? _settings.QuickRaiseHotbar : _settings.QuickHealHotbar;
        int slot = isRaise ? _settings.QuickRaiseSlot : _settings.QuickHealSlot;
        int spellDid = isRaise ? _settings.QuickRaiseSpellDid : _settings.QuickHealSpellDid;

        QuickCastEntry? legacy = bar is >= 1 and <= 20 && slot is >= 1 and <= 10
            ? new QuickCastEntry(bar, slot, 0, "", 0.0, true)
            : (bar == 0 && spellDid > 0 ? new QuickCastEntry(0, 0, (uint)spellDid, "", 0.0, true) : null);

        if (legacy is null)
            return new QuickCastReadiness(QuickCastReadinessState.Unconfigured);

        return _cooldownTracker.Evaluate(legacy, ResolveMetadataForEntry(legacy), selfSp, now);
    }

    private static uint? ReadPropertyIdRef(IPropertyCollection props, uint propId)
    {
        // Guard each SDK accessor independently: in DH 5, GetUInt32PropertyValue returns null on
        // PropertyID-typed properties such as 0x10001DCA/0x10001DC6/0x10001DC7, while GetProperty /
        // GetProperty<IUInt32Property> / GetPropertyIdProperty expose IUInt32Property.UInt32Value.
        try
        {
            uint? pidVal = props.GetPropertyIdProperty(propId)?.UInt32Value;
            if (pidVal is > 0)
                return pidVal;
        }
        catch { }

        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is IUInt32Property u32 && u32.UInt32Value is > 0)
                return u32.UInt32Value;
            if (raw is IInt32Property i32 && i32.Int32Value is > 0)
                return unchecked((uint)i32.Int32Value.Value);
            uint? boxed = raw?.Value switch
            {
                uint u when u > 0 => u,
                int iv when iv > 0 => unchecked((uint)iv),
                _ => null
            };
            if (boxed is > 0)
                return boxed;
        }
        catch { }

        try
        {
            uint? genericVal = props.GetProperty<IUInt32Property>(propId)?.UInt32Value;
            if (genericVal is > 0)
                return genericVal;
        }
        catch { }

        try
        {
            uint? u32Val = props.GetUInt32PropertyValue(propId);
            if (u32Val is > 0)
                return u32Val;
        }
        catch { }

        try
        {
            int? i32Val = props.GetInt32PropertyValue(propId);
            if (i32Val is > 0)
                return unchecked((uint)i32Val.Value);
        }
        catch { }

        return null;
    }

    private static uint? ReadFirstFeatDidFromArray(IPropertyCollection props, uint arrayPropId)
    {
        try
        {
            IArrayProperty? arr = props.GetArrayProperty(arrayPropId);
            if (arr?.Properties is null)
                return null;

            foreach (var item in arr.Properties)
            {
                if (item is null) continue;
                uint? extracted = ExtractDidFromProperty(item);
                if (extracted is > 0)
                    return extracted;
            }
        }
        catch
        {
            // Ignore malformed array entries.
        }
        return null;
    }

    private static uint? ExtractDidFromProperty(IProperty prop)
    {
        if (prop is IUInt32Property u32 && u32.UInt32Value is > 0)
            return u32.UInt32Value;
        if (prop is IInt32Property i32 && i32.Int32Value is > 0)
            return unchecked((uint)i32.Int32Value.Value);
        if (prop is IArrayProperty nested)
        {
            uint? direct = ReadPropertyIdRef(nested, EnhancementCellFeatPropertyId)
                ?? ReadPropertyIdRef(nested, FeatPropertyId)
                ?? ReadPropertyIdRef(nested, UsageActionDidPropertyId);
            if (direct is > 0)
                return direct;
            if (nested.Properties is not null)
            {
                foreach (var child in nested.Properties)
                {
                    if (child is null) continue;
                    uint? childDid = ExtractDidFromProperty(child);
                    if (childDid is > 0)
                        return childDid;
                }
            }
        }

        return prop.Value switch
        {
            uint u when u > 0 => u,
            int iv when iv > 0 => unchecked((uint)iv),
            _ => null
        };
    }

    private static int? TryReadPositiveIntWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32 is > 0 and <= 100_000)
                return i32;
            uint? u32 = props.GetUInt32PropertyValue(propId);
            if (u32 is > 0 and <= 100_000)
                return (int)u32.Value;
            float? f = props.GetFloatPropertyValue(propId);
            if (f is > 0f and <= 100_000f && float.IsFinite(f.Value))
                return (int)Math.Round(f.Value);
            double? d = props.GetDoublePropertyValue(propId);
            if (d is > 0.0 and <= 100_000.0 && double.IsFinite(d.Value))
                return (int)Math.Round(d.Value);

            IProperty? raw = props.GetProperty(propId);
            return raw?.Value switch
            {
                int v when v is > 0 and <= 100_000 => v,
                uint uv when uv is > 0 and <= 100_000 => (int)uv,
                float fv when float.IsFinite(fv) && fv is > 0f and <= 100_000f => (int)Math.Round(fv),
                double dv when double.IsFinite(dv) && dv is > 0.0 and <= 100_000.0 => (int)Math.Round(dv),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool? TryReadBoolWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is not null)
            {
                if (raw.Value is bool bv) return bv;
                if (raw is IByteProperty bp) return bp.ByteValue != 0;
                if (raw is IInt32Property i32 && i32.Int32Value.HasValue) return i32.Int32Value.Value != 0;
                if (raw is IUInt32Property u32 && u32.UInt32Value.HasValue) return u32.UInt32Value.Value != 0;
                if (raw.Value is int iv) return iv != 0;
                if (raw.Value is uint uv) return uv != 0;
                if (raw.Value is byte btv) return btv != 0;
            }

            byte? bt = props.GetBytePropertyValue(propId);
            if (bt.HasValue)
                return bt.Value != 0;
            int? i32v = props.GetInt32PropertyValue(propId);
            if (i32v.HasValue)
                return i32v.Value != 0;
            uint? u32v = props.GetUInt32PropertyValue(propId);
            if (u32v.HasValue)
                return u32v.Value != 0;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static double TryReadCooldownDurationWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            double? d = props.GetDoublePropertyValue(propId);
            if (d.HasValue && double.IsFinite(d.Value) && d.Value is > 0.0 and <= 600.0)
                return d.Value;
            float? f = props.GetFloatPropertyValue(propId);
            if (f.HasValue && float.IsFinite(f.Value) && f.Value is > 0f and <= 600f)
                return f.Value;
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32.HasValue && i32.Value is > 0 and <= 600)
                return i32.Value;

            IProperty? raw = props.GetProperty(propId);
            return raw?.Value switch
            {
                double dv when double.IsFinite(dv) && dv is > 0.0 and <= 600.0 => dv,
                float fv when float.IsFinite(fv) && fv is > 0f and <= 600f => fv,
                int iv when iv is > 0 and <= 600 => iv,
                uint uv when uv is > 0 and <= 600 => uv,
                _ => 0.0
            };
        }
        catch
        {
            return 0.0;
        }
    }

    private string? TryExtractWeenieName(IPropertyCollection props, uint weenieId)
    {
        if (!string.IsNullOrWhiteSpace(props.Name))
            return props.Name.Trim();

        // Check explicit DDO Name (0x0000011C), Name_Qualified (0x100018AA), and ActionName (0x10001A56)
        // via both GetStringInfoProperty and GetProperty as IStringInfoProperty so scrolls/items
        // (e.g., 0x70005368 Scroll of Raise Dead, 0x700077E8 Scroll of Resurrection) always resolve cleanly.
        if (TryExtractStringInfoByPropId(props, WeenieNameStringInfoPropertyId, weenieId) is { Length: > 0 } directName)
            return directName;
        if (TryExtractStringInfoByPropId(props, WeenieNameQualifiedStringInfoPropertyId, weenieId) is { Length: > 0 } qualName)
            return qualName;
        if (TryExtractStringInfoByPropId(props, ActionNameStringInfoPropertyId, weenieId) is { Length: > 0 } actionText)
            return actionText;

        if (props.Properties is null)
            return null;

        string? fallbackString = null;
        foreach (var prop in props.Properties)
        {
            if (prop is null) continue;
            string? text = prop switch
            {
                IStringInfoProperty sip => ExtractStringInfoText(sip, weenieId, props),
                IStringProperty sp when !string.IsNullOrWhiteSpace(sp.StringValue) => sp.StringValue.Trim(),
                _ => null
            };
            if (string.IsNullOrEmpty(text))
                continue;

            string? pName = prop.PropertyName;
            if (string.Equals(pName, "Name", StringComparison.OrdinalIgnoreCase))
                return text;
            if (fallbackString is null && pName is not null && pName.Contains("Name", StringComparison.OrdinalIgnoreCase))
                fallbackString = text;
        }

        return fallbackString;
    }

    private string? TryExtractStringInfoByPropId(IPropertyCollection props, uint propId, uint weenieId)
    {
        try
        {
            if (props.GetStringInfoProperty(propId) is { } sip)
            {
                string? text = ExtractStringInfoText(sip, weenieId, props);
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
        }
        catch { }

        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is IStringInfoProperty rawSip)
            {
                string? text = ExtractStringInfoText(rawSip, weenieId, props);
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
            if (raw is IStringProperty rawSp && !string.IsNullOrWhiteSpace(rawSp.StringValue))
                return rawSp.StringValue.Trim();
            if (raw?.Value is string s && !string.IsNullOrWhiteSpace(s))
                return s.Trim();
        }
        catch { }

        return null;
    }

    private string? ExtractStringInfoText(IStringInfoProperty sip, uint weenieId, IPropertyCollection props)
    {
        if (!string.IsNullOrWhiteSpace(sip.Text))
            return sip.Text.Trim();

        try
        {
            if (_data.PropertyMaster is { } pm)
            {
                string? rendered = sip.GetText(pm, weenieId, props);
                if (!string.IsNullOrWhiteSpace(rendered))
                    return rendered.Trim();
            }
        }
        catch
        {
            // Fall through if string table resolution is unavailable.
        }

        return null;
    }

    internal void TriggerBuildAbilityScan()
    {
        if (_disposed)
            return;

        if (Interlocked.CompareExchange(ref _buildScanRunning, 1, 0) != 0)
            return;

        int startEpoch = Volatile.Read(ref _sessionEpoch);
        Volatile.Write(ref _buildScanStatus, "Scanning hotbars, spellbooks, enhancements, destinies & feats...");
        _ = Task.Run(async () =>
        {
            try
            {
                BuildAbilityEntry[] entries = await ScanBuildAbilitiesAsync().ConfigureAwait(false);
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    Volatile.Write(ref _scannedBuildAbilities, entries);
                    Volatile.Write(
                        ref _buildScanStatus,
                        entries.Length == 0
                            ? "No castable abilities found (log in to a character first)."
                            : string.Create(CultureInfo.InvariantCulture,
                                $"Scanned {entries.Length} abilities (Hotbars, Spellbooks, Trees & Feats)."));
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("build-ability-scan", ex);
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                    Volatile.Write(ref _buildScanStatus, "Ability scan failed (see healers-helper.log).");
            }
            finally
            {
                Volatile.Write(ref _buildScanRunning, 0);
            }
        });
    }

    internal async Task<BuildAbilityEntry[]> ScanBuildAbilitiesAsync()
    {
        int startEpoch = Volatile.Read(ref _sessionEpoch);
        var results = new List<BuildAbilityEntry>(128);
        var seenHotbarSlots = new HashSet<(int Bar1, int Slot1)>();
        var seenDirectActionDids = new HashSet<uint>();
        ushort discoveredOwnedMetamagics = OwnedMetamagicMask;

        // 1. Hotbar Map (preserves exact Bar/Slot for Metamagics, scrolls & clickies)
        try
        {
            var hotbarSlots = _data.GetHotbarMap();
            if (hotbarSlots is not null)
            {
                var didMap = new Dictionary<(int Bar1, int Slot1), uint>(64);
                foreach (var slot in hotbarSlots)
                {
                    if (slot is null || slot.Bar >= 20 || slot.Slot >= 10)
                        continue;

                    discoveredOwnedMetamagics |= (ushort)((slot.MetamagicsOn | slot.MetamagicsOff) & (ushort)MetamagicFlags.KnownSupportedMask);

                    int bar1 = (int)slot.Bar + 1;
                    int slot1 = (int)slot.Slot + 1;
                    if (!seenHotbarSlots.Add((bar1, slot1)))
                        continue;

                    bool isWeaponSet = slot.ShortcutType == WeaponSetShortcutType;
                    if (isWeaponSet)
                        continue;

                    uint refDid = slot.ReferenceDid;
                    if (refDid == 0 && slot.ItemIid == 0)
                        continue;

                    if (refDid > 0)
                        didMap[(bar1, slot1)] = refDid;

                    ResolvedActionMetadata? meta = refDid > 0 ? ResolveActionMetadata(refDid) : null;
                    string name = !string.IsNullOrWhiteSpace(meta?.Name)
                        ? meta.Name
                        : (slot.ItemIid != 0
                            ? string.Create(CultureInfo.InvariantCulture, $"Hotbar Item (B{bar1}S{slot1})")
                            : string.Create(CultureInfo.InvariantCulture, $"Hotbar Action 0x{refDid:X}"));
                    string sourceLabel = string.Create(CultureInfo.InvariantCulture, $"Bar {bar1} Slot {slot1}");
                    bool relevant = meta?.IsHealingOrRaiseRelevant == true
                        || HealerAbilityClassifier.IsHealingOrRaiseRelevant(name, meta?.CanBeAppliedToTheDead == true);
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Hotbar,
                        name,
                        sourceLabel,
                        bar1,
                        slot1,
                        refDid,
                        meta?.BaseCooldownSeconds ?? 0.0,
                        meta?.SpCost ?? 0,
                        meta?.IsHarmful ?? false,
                        meta?.IsToggle ?? false,
                        relevant,
                        meta?.AllowedMetamagicMask ?? 0));
                }

                if (Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    Volatile.Write(
                        ref _hotbarDidMap,
                        didMap.Count == 0 ? FrozenDictionary<(int Bar1, int Slot1), uint>.Empty : didMap.ToFrozenDictionary());
                    _lastHotbarMapRefreshAt = Now;
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-hotbar-map", ex);
        }

        // 2. Spellbooks (PreparedSpells + KnownSpells; keep outer spell DID for InvokeAction)
        var preparedSet = new HashSet<uint>();
        var spellDids = new HashSet<uint>();
        CollectSpellbookDids(spellDids, preparedSet);

        foreach (uint did in spellDids)
        {
            if (!seenDirectActionDids.Add(did))
                continue;

            ResolvedActionMetadata meta = ResolveActionMetadata(did);
            string name = !string.IsNullOrWhiteSpace(meta.Name)
                ? meta.Name
                : string.Create(CultureInfo.InvariantCulture, $"Spell 0x{did:X}");
            string sourceLabel = preparedSet.Contains(did) ? "Prepared Spell" : "Known Spell";
            results.Add(BuildAbility(
                BuildAbilityCategory.Spell,
                name,
                sourceLabel,
                0,
                0,
                did,
                meta.BaseCooldownSeconds,
                meta.SpCost,
                meta.IsHarmful,
                meta.IsToggle,
                meta.IsHealingOrRaiseRelevant,
                meta.AllowedMetamagicMask));
        }

        // 3. Enhancements, Epic Destinies, and Reaper Trees (resolve EnhancementCell -> Feat -> Action DID)
        var enhTrees = SafeGetTrees(() => _data.Enhancements);
        var destinyTrees = SafeGetTrees(() => _data.DestinyTrees);
        var reaperTrees = SafeGetTrees(() => _data.ReaperTrees);
        ScanEnhancementTreeGroup(enhTrees, "Enhancement", results, seenDirectActionDids);
        ScanEnhancementTreeGroup(destinyTrees, "Epic Destiny", results, seenDirectActionDids);
        ScanEnhancementTreeGroup(reaperTrees, "Reaper Tree", results, seenDirectActionDids);

        // 4. Character Build Spells & Active Usable Feats (ICharacter.Properties + live selfEntity.InstanceProperties)
        //    Critically harvests trained/prepared spells & feat-granted spells even when GetSpellbooks() is empty!
        try
        {
            ulong? charId = SafeGetCurrentCharacterId();
            if (charId is > 0 and < ulong.MaxValue)
            {
                Task<ICharacter?> buildDataTask = SafeGetCharacterBuildDataAsync(charId.Value);
                Task<IEntity?> selfEntityTask = SafeGetEntityAsync(charId.Value);
                await Task.WhenAll(buildDataTask, selfEntityTask).ConfigureAwait(false);

                var featDids = new HashSet<uint>();
                var buildSpellDids = new HashSet<uint>();
                if (buildDataTask.Result?.Properties is { } charProps)
                {
                    CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
                    CollectTrainedSpellDidsFromProperties(charProps, buildSpellDids, depth: 0);
                    discoveredOwnedMetamagics |= DetectOwnedMetamagicsFromPropertyCollection(charProps);
                }
                if (selfEntityTask.Result is { } selfEnt && !SafeIsDeleted(selfEnt))
                {
                    discoveredOwnedMetamagics |= DetectOwnedMetamagicsFromEntity(selfEnt);
                    if (selfEnt.InstanceProperties is { } instProps)
                    {
                        CollectFeatDidsFromProperties(instProps, featDids, depth: 0);
                        CollectTrainedSpellDidsFromProperties(instProps, buildSpellDids, depth: 0);
                    }
                }

                // Also harvest spells granted by character feats (0x1000354D & 0x100087D6).
                CollectGrantedSpellDidsFromFeats(featDids, buildSpellDids);

                if (Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    Volatile.Write(ref _cachedBuildSpellDids, buildSpellDids.Count == 0 ? Array.Empty<uint>() : buildSpellDids.ToArray());
                }

                foreach (uint spellDid in buildSpellDids)
                {
                    if (!seenDirectActionDids.Add(spellDid))
                        continue;

                    ResolvedActionMetadata meta = ResolveActionMetadata(spellDid);
                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"Spell 0x{spellDid:X}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Spell,
                        name,
                        "Trained Spell",
                        0,
                        0,
                        spellDid,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.IsHealingOrRaiseRelevant,
                        meta.AllowedMetamagicMask));
                }

                foreach (uint featDid in featDids)
                {
                    ResolvedActionMetadata meta = ResolveActionMetadata(featDid);
                    discoveredOwnedMetamagics |= InferOwnedMetamagicBitFromName(meta.Name);
                    bool isUsableActive = meta.IsActive
                        || meta.ResolvedActionDid != featDid
                        || meta.BaseCooldownSeconds > 0.0
                        || meta.CooldownTimerPropIds.Length > 0
                        || meta.SpCost > 0;
                    if (!isUsableActive || meta.ResolvedActionDid == 0)
                        continue;
                    if (!seenDirectActionDids.Add(meta.ResolvedActionDid))
                        continue;

                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"Feat 0x{meta.ResolvedActionDid:X}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Feat,
                        name,
                        "Active Feat",
                        0,
                        0,
                        meta.ResolvedActionDid,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.IsHealingOrRaiseRelevant,
                        meta.AllowedMetamagicMask));
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-build-feats", ex);
        }

        if (Volatile.Read(ref _sessionEpoch) == startEpoch && discoveredOwnedMetamagics != 0)
        {
            MergeOwnedMetamagics(discoveredOwnedMetamagics);
        }

        results.Sort((a, b) =>
        {
            int catCmp = a.Category.CompareTo(b.Category);
            if (catCmp != 0) return catCmp;
            int nameCmp = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            if (nameCmp != 0) return nameCmp;
            int hbCmp = a.Hotbar.CompareTo(b.Hotbar);
            if (hbCmp != 0) return hbCmp;
            int slCmp = a.Slot.CompareTo(b.Slot);
            return slCmp != 0 ? slCmp : a.ActionDid.CompareTo(b.ActionDid);
        });

        return results.ToArray();
    }

    private IReadOnlyCollection<IEnhancementTree>? SafeGetTrees(Func<IReadOnlyCollection<IEnhancementTree>?> getter)
    {
        try { return getter(); }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-trees", ex);
            return null;
        }
    }

    private void ScanEnhancementTreeGroup(
        IReadOnlyCollection<IEnhancementTree>? trees,
        string fallbackTreeLabel,
        List<BuildAbilityEntry> results,
        HashSet<uint> seenDirectActionDids)
    {
        if (trees is null)
            return;

        foreach (var tree in trees)
        {
            if (tree?.SelectedEnhancements is null)
                continue;

            string treeLabel = !string.IsNullOrWhiteSpace(tree.Name) ? tree.Name.Trim() : fallbackTreeLabel;
            foreach (uint enhDid in tree.SelectedEnhancements)
            {
                if (enhDid == 0) continue;

                var candidateDids = new List<uint>(2) { enhDid };
                CollectExtraEnhancementFeatDids(enhDid, candidateDids);

                for (int i = 0; i < candidateDids.Count; i++)
                {
                    uint sourceDid = candidateDids[i];
                    ResolvedActionMetadata meta = ResolveActionMetadata(sourceDid);
                    bool isUsableActive = meta.IsActive
                        || meta.ResolvedActionDid != sourceDid
                        || meta.BaseCooldownSeconds > 0.0
                        || meta.CooldownTimerPropIds.Length > 0
                        || meta.SpCost > 0;
                    if (!isUsableActive || meta.ResolvedActionDid == 0)
                        continue;
                    if (!seenDirectActionDids.Add(meta.ResolvedActionDid))
                        continue;

                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"{treeLabel} 0x{meta.ResolvedActionDid:X}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Enhancement,
                        name,
                        treeLabel,
                        0,
                        0,
                        meta.ResolvedActionDid,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.IsHealingOrRaiseRelevant,
                        meta.AllowedMetamagicMask));
                }
            }
        }
    }

    private void CollectExtraEnhancementFeatDids(uint enhDid, List<uint> target)
    {
        try
        {
            IPropertyCollection? props = _data.GetWeenieProperties(enhDid);
            if (props is null) return;
            IArrayProperty? arr = props.GetArrayProperty(EnhancementCellFeatArrayPropertyId);
            if (arr?.Properties is null) return;

            foreach (var item in arr.Properties)
            {
                if (item is null) continue;
                uint? featDid = ExtractDidFromProperty(item);
                if (featDid is > 0 && !target.Contains(featDid.Value))
                    target.Add(featDid.Value);
            }
        }
        catch
        {
            // Best-effort secondary feat array extraction.
        }
    }

    private static void CollectFeatDidsFromProperties(IPropertyCollection props, HashSet<uint> target, int depth)
    {
        if (props?.Properties is null || depth > 4)
            return;

        foreach (var prop in props.Properties)
        {
            if (prop is null) continue;
            uint pid = prop.PropertyId;

            if (pid is GrantedFeatPropertyId or AdvancementFeatPropertyId or AdvancementGrsFeatTrainedPropertyId or FeatPropertyId)
            {
                uint? did = ExtractDidFromProperty(prop);
                if (did is > 0)
                    target.Add(did.Value);
            }
            else if (pid is GrantedFeatArrayPropertyId or AdvancementFeatArrayPropertyId or FeatList1PropertyId or FeatList2PropertyId)
            {
                if (prop is IArrayProperty arr)
                {
                    CollectAllDidsInFeatArray(arr, target, depth + 1);
                }
                else
                {
                    uint? did = ExtractDidFromProperty(prop);
                    if (did is > 0)
                        target.Add(did.Value);
                }
            }
            else if (prop is IArrayProperty subArr && depth < 3)
            {
                CollectFeatDidsFromProperties(subArr, target, depth + 1);
            }
        }
    }

    private static void CollectAllDidsInFeatArray(IArrayProperty arr, HashSet<uint> target, int depth)
    {
        if (arr.Properties is null || depth > 5)
            return;

        foreach (var item in arr.Properties)
        {
            if (item is null) continue;
            if (item is IArrayProperty nested)
            {
                uint? direct = ReadPropertyIdRef(nested, GrantedFeatPropertyId)
                    ?? ReadPropertyIdRef(nested, AdvancementFeatPropertyId)
                    ?? ReadPropertyIdRef(nested, AdvancementGrsFeatTrainedPropertyId)
                    ?? ReadPropertyIdRef(nested, FeatPropertyId);
                if (direct is > 0)
                    target.Add(direct.Value);
                else
                    CollectAllDidsInFeatArray(nested, target, depth + 1);
            }
            else
            {
                uint? did = ExtractDidFromProperty(item);
                if (did is > 0)
                    target.Add(did.Value);
            }
        }
    }

    private void CollectGrantedSpellDidsFromFeats(HashSet<uint> featDids, HashSet<uint> targetSpells)
    {
        foreach (uint featDid in featDids)
        {
            try
            {
                IPropertyCollection? props = _data.GetWeenieProperties(featDid);
                if (props is null) continue;

                // Only extract standalone granted spells when the feat itself isn't already an active SLA
                // (active SLAs like Rejuvenation Cocoon / Renewal / Healing Pillar are cast via their outer Feat DID!).
                bool isActiveFeat = TryReadBoolWeenieProp(props, ActionIsActivePropertyId) == true;
                if (isActiveFeat)
                    continue;

                if (ReadPropertyIdRef(props, FeatGrantedSpellPropertyId) is > 0 and uint directSpell)
                    targetSpells.Add(directSpell);

                IArrayProperty? arr = props.GetArrayProperty(FeatGrantedSpellsArrayPropertyId);
                if (arr?.Properties is not null)
                {
                    foreach (var item in arr.Properties)
                    {
                        if (item is null) continue;
                        if (ExtractDidFromProperty(item) is > 0 and uint arrSpell)
                            targetSpells.Add(arrSpell);
                    }
                }
            }
            catch
            {
                // Best-effort feat granted spell discovery.
            }
        }
    }

    private static void CollectTrainedSpellDidsFromProperties(IPropertyCollection props, HashSet<uint> target, int depth)
    {
        if (props?.Properties is null || depth > 5)
            return;

        foreach (var prop in props.Properties)
        {
            if (prop is null) continue;
            uint pid = prop.PropertyId;

            if (pid is AdvancementSpellPropertyId or AdvancementGrsSpellTrainedPropertyId or StartingSpellPreparedEntryPropertyId)
            {
                if (prop is IArrayProperty subArr)
                {
                    CollectAllDidsInSpellArray(subArr, target, depth + 1);
                }
                else if (ExtractDidFromProperty(prop) is > 0 and uint spellDid)
                {
                    target.Add(spellDid);
                }
            }
            else if (pid == AdvancementSpellArrayPropertyId)
            {
                if (prop is IArrayProperty arr)
                    CollectAllDidsInSpellArray(arr, target, depth + 1);
                else if (ExtractDidFromProperty(prop) is > 0 and uint spellDid)
                    target.Add(spellDid);
            }
            else if (prop is IArrayProperty nested && depth < 4)
            {
                CollectTrainedSpellDidsFromProperties(nested, target, depth + 1);
            }
        }
    }

    private static void CollectAllDidsInSpellArray(IArrayProperty arr, HashSet<uint> target, int depth)
    {
        if (arr.Properties is null || depth > 6)
            return;

        foreach (var item in arr.Properties)
        {
            if (item is null) continue;
            if (item is IArrayProperty nested)
            {
                uint? direct = ReadPropertyIdRef(nested, AdvancementSpellPropertyId)
                    ?? ReadPropertyIdRef(nested, AdvancementGrsSpellTrainedPropertyId)
                    ?? ReadPropertyIdRef(nested, StartingSpellPreparedEntryPropertyId)
                    ?? ReadPropertyIdRef(nested, SpellPropertyId);
                if (direct is > 0)
                    target.Add(direct.Value);
                else
                    CollectAllDidsInSpellArray(nested, target, depth + 1);
            }
            else if (ExtractDidFromProperty(item) is > 0 and uint did)
            {
                target.Add(did);
            }
        }
    }

    private static BuildAbilityEntry BuildAbility(
        BuildAbilityCategory category,
        string name,
        string sourceLabel,
        int hotbar,
        int slot,
        uint actionDid,
        double baseCooldownSeconds,
        int spCost,
        bool isHarmful,
        bool isToggle,
        bool isHealingOrRaiseRelevant = false,
        ushort allowedMetamagicMask = 0)
    {
        string cleanName = (name ?? "").Trim();
        string cleanSource = (sourceLabel ?? "").Trim();
        string hotbarPart = hotbar > 0
            ? string.Create(CultureInfo.InvariantCulture, $" bar {hotbar} slot {slot} b{hotbar}s{slot}")
            : "";
        string didPart = actionDid > 0
            ? string.Create(CultureInfo.InvariantCulture, $" 0x{actionDid:x}")
            : "";
        string searchText = string.Concat(cleanName, " ", cleanSource, hotbarPart, didPart).ToLowerInvariant();
        return new BuildAbilityEntry(
            category,
            cleanName,
            cleanSource,
            hotbar,
            slot,
            actionDid,
            baseCooldownSeconds,
            spCost,
            isHarmful,
            isToggle,
            searchText)
        {
            IsHealingOrRaiseRelevant = isHealingOrRaiseRelevant || HealerAbilityClassifier.IsHealingOrRaiseRelevant(cleanName, false),
            AllowedMetamagicMask = allowedMetamagicMask
        };
    }

    internal static BuildAbilityEntry[] FilterBuildAbilities(
        BuildAbilityEntry[]? all,
        string? query,
        int categoryFilter,
        bool nonHarmfulOnly)
    {
        if (all is null || all.Length == 0)
            return Array.Empty<BuildAbilityEntry>();

        string trimmed = (query ?? "").Trim().ToLowerInvariant();
        string[]? tokens = string.IsNullOrEmpty(trimmed)
            ? null
            : trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var filtered = new List<BuildAbilityEntry>(Math.Min(all.Length, 128));
        for (int i = 0; i < all.Length; i++)
        {
            var item = all[i];
            if (nonHarmfulOnly && item.IsHarmful && !item.IsHealingOrRaiseRelevant)
                continue;

            if (categoryFilter > 0)
            {
                BuildAbilityCategory required = (BuildAbilityCategory)(categoryFilter - 1);
                if (item.Category != required)
                    continue;
            }

            if (tokens is not null)
            {
                bool allMatched = true;
                for (int t = 0; t < tokens.Length; t++)
                {
                    if (!item.SearchText.Contains(tokens[t], StringComparison.Ordinal))
                    {
                        allMatched = false;
                        break;
                    }
                }
                if (!allMatched)
                    continue;
            }

            filtered.Add(item);
        }

        return filtered.ToArray();
    }

    public bool FocusCurrentTarget()
    {
        lock (_gate)
        {
            if (_disposed || !_settings.PluginEnabled) return false;
            return FocusCurrentTargetLocked(Now);
        }
    }

    public bool FocusMember(WatchedMemberSnapshot member)
    {
        if (member is null || member.Id == 0)
            return false;

        lock (_gate)
        {
            if (_disposed) return false;
            var updated = _settings.Copy();
            updated.FocusedPlayerId = member.Id;
            updated.FocusedPlayerName = member.Name;
            updated.Mode = TrackingMode.SinglePlayer;
            CommitSettingsLocked(updated);
            if (_settings.PluginEnabled)
                _state.SetNotice($"WATCHING: {member.Name}", "Single-player focus active", 2.0, Now);
            EvaluateLocked(Now);
            return true;
        }
    }

    public void CycleMode()
    {
        lock (_gate)
        {
            if (_disposed || !_settings.PluginEnabled) return;
            CycleModeLocked(Now);
        }
    }

    public bool TargetCriticalNow()
    {
        lock (_gate)
        {
            if (_disposed || !_settings.PluginEnabled) return false;
            return TargetCriticalLocked(Now, bypassCooldown: true);
        }
    }

    public bool SelectMember(WatchedMemberSnapshot member)
    {
        if (member is null || member.Id == 0)
            return false;

        lock (_gate)
        {
            if (_disposed || !_settings.PluginEnabled) return false;
            return TrySelectTargetLocked(member.Id, member.Name, member.PartySlotIndex, Now, bypassCooldown: true, recordRestore: false);
        }
    }

    // Targetless DH 5 InvokeHotbar / InvokeAction Quick-Heal (living/INCAP) or Quick-Raise (DEAD)
    // without dropping the healer's current Boss or Tank hard target!
    public bool QuickCastOnMember(WatchedMemberSnapshot member, out string summary)
    {
        if (member is null || member.Id == 0 || member.Id == ulong.MaxValue)
        {
            summary = "Invalid target";
            return false;
        }

        string? skipChat = null;
        bool ok;
        lock (_gate)
        {
            if (_disposed)
            {
                summary = "Engine stopped";
                return false;
            }

            ok = QuickCastOnMemberLocked(member, Now, out summary, out skipChat);
        }

        if (!string.IsNullOrEmpty(skipChat))
            PrintChat(skipChat);
        return ok;
    }

    public bool QuickCastCriticalNow(out string summary) =>
        QuickCastCriticalNowInternal(out summary, emitFailureChat: true);

    private bool QuickCastCriticalNowInternal(out string summary, bool emitFailureChat)
    {
        string? skippedInfoChat = null;
        string? failureChat = null;
        bool ok;

        lock (_gate)
        {
            if (_disposed || !_settings.PluginEnabled)
            {
                summary = "Plugin disabled";
                return false;
            }

            double now = Now;
            WatchedMemberSnapshot? target = ResolveHighestPriorityMemberLocked(now, out List<string>? skippedReasons);
            if (skippedReasons is { Count: > 0 })
            {
                skippedInfoChat = "Skipped non-actionable allies: " + string.Join("; ", skippedReasons);
            }

            if (target is null)
            {
                summary = skippedReasons is { Count: > 0 }
                    ? string.Join("; ", skippedReasons)
                    : "No watched connected ally";
                _lastTargetStatus = summary;
                _state.SetNotice("NO QUICK-CAST TARGET", summary, 1.8, now);
                EvaluateLocked(now);
                if (emitFailureChat)
                    failureChat = $"Quick-Cast skipped: {summary}";
                ok = false;
            }
            else
            {
                ok = QuickCastOnMemberLocked(target, now, out summary, out string? castSkipChat);
                if (emitFailureChat && !string.IsNullOrEmpty(castSkipChat))
                    failureChat = castSkipChat;
            }
        }

        if (!string.IsNullOrEmpty(skippedInfoChat))
            PrintChat(skippedInfoChat);
        if (!string.IsNullOrEmpty(failureChat) && !string.Equals(failureChat, skippedInfoChat, StringComparison.Ordinal))
            PrintChat(failureChat);

        return ok;
    }

    private string? DescribeSkipReasonLocked(WatchedMemberSnapshot member, double now)
    {
        if (!member.Connected)
            return $"{member.Name} (disconnected)";

        if (member.IsOutOfRange)
        {
            string rangeText = member.DistanceMeters.HasValue
                ? string.Create(CultureInfo.InvariantCulture, $"{member.DistanceMeters.Value:0.#}m > {_settings.MaxCastRangeMeters:0.#}m")
                : string.Create(CultureInfo.InvariantCulture, $"> {_settings.MaxCastRangeMeters:0.#}m");
            return $"{member.Name} (out of range {rangeText})";
        }

        if (member.IsTrulyDead && member.IsRaiseWarded)
            return $"{member.Name} (resurrect warded)";

        if (!member.IsTrulyDead && !CanHealMemberLocked(member))
            return member.IsUndeadForm
                ? $"{member.Name} (undead / no negative heal configured)"
                : $"{member.Name} (positive heal blocked)";

        if (member.IsTrulyDead && _raiseLockout.IsLockedOut(member.Id, now))
        {
            double rem = _raiseLockout.GetLockoutRemainingSeconds(member.Id, now);
            return string.Create(CultureInfo.InvariantCulture, $"{member.Name} (raise lockout {rem:0.0}s)");
        }

        return null;
    }

    private bool QuickCastOnMemberLocked(WatchedMemberSnapshot member, double now, out string summary, out string? skipChat)
    {
        skipChat = null;

        if (DescribeSkipReasonLocked(member, now) is { } skipReason)
        {
            summary = skipReason;
            _lastTargetStatus = $"Skipped: {skipReason}";
            skipChat = $"Quick-Cast skipped: {skipReason}";
            return false;
        }

        bool isRaise = member.IsTrulyDead;
        string kind = isRaise ? "Quick-Raise" : "Quick-Heal";
        QuickCastEntry[] chain = _settings.GetEffectiveQuickCastChain(isRaise);
        if (chain.Length == 0)
        {
            QuickCastEntry[] configuredList = isRaise ? _settings.QuickRaisePriority : _settings.QuickHealPriority;
            summary = configuredList.Length > 0
                ? $"{kind} rotation has no enabled entries (enable one in Targeting & Quick-Cast)"
                : $"{kind} not configured (set Priority Rotation, Hotbar, or Spell DID in Targeting & Quick-Cast)";
            return false;
        }

        var unavailableReasons = new List<string>(chain.Length);
        var hotbarMap = Volatile.Read(ref _hotbarDidMap);

        for (int i = 0; i < chain.Length; i++)
        {
            QuickCastEntry entry = chain[i];
            if (entry is null || !entry.IsConfigured || !entry.Enabled)
                continue;

            ResolvedActionMetadata? meta = ResolveMetadataForEntry(entry);
            string label = ResolveEntryDisplayName(entry);

            // Positive / Negative (Undead) / Repair (Construct) / Universal heal channel routing.
            if (!isRaise)
            {
                HealChannel effectiveChannel = HealerAbilityClassifier.ResolveEffectiveChannel(entry, meta?.Name);
                if (!HealerAbilityClassifier.CanMemberReceiveChannel(member, effectiveChannel))
                {
                    unavailableReasons.Add($"{label} ({HealerAbilityClassifier.DescribeIncompatibility(member, effectiveChannel)})");
                    continue;
                }
            }

            QuickCastReadiness readiness = _cooldownTracker.Evaluate(entry, meta, _prevSelfSp, now);
            if (!readiness.IsReady)
            {
                unavailableReasons.Add($"{label} ({readiness.FormatBadge()})");
                continue;
            }

            MaskEffectiveMetamagics(entry.MetamagicsOn, entry.MetamagicsOff, out ushort effectiveOn, out ushort effectiveOff);
            bool hasMetamagicOverride = (effectiveOn | effectiveOff) != 0;

            bool ok = false;
            bool usedHotbarCast = false;
            int invokedBar1 = entry.Hotbar;
            int invokedSlot1 = entry.Slot;

            if (entry.IsHotbar)
            {
                if (hasMetamagicOverride)
                {
                    TrySyncHotbarSlotMetamagics((uint)(entry.Hotbar - 1), (uint)(entry.Slot - 1), effectiveOn, effectiveOff);
                }

                try
                {
                    ok = _data.InvokeHotbar((uint)(entry.Hotbar - 1), (uint)(entry.Slot - 1), member.Id);
                    usedHotbarCast = ok;
                }
                catch (Exception ex)
                {
                    LogErrorRateLimited("invoke-hotbar", ex);
                }
            }
            else if (entry.IsDirectAction)
            {
                if (hasMetamagicOverride
                    && TryResolveOrBindMetamagicHotbarSlot(entry.ActionDid, effectiveOn, effectiveOff, out uint boundBar0, out uint boundSlot0))
                {
                    try
                    {
                        ok = _data.InvokeHotbar(boundBar0, boundSlot0, member.Id);
                        usedHotbarCast = ok;
                        invokedBar1 = (int)boundBar0 + 1;
                        invokedSlot1 = (int)boundSlot0 + 1;
                    }
                    catch (Exception ex)
                    {
                        LogErrorRateLimited("invoke-hotbar-mm", ex);
                    }
                }

                if (!ok)
                {
                    try
                    {
                        _data.InvokeAction(entry.ActionDid, member.Id);
                        ok = true;
                    }
                    catch (Exception ex)
                    {
                        LogErrorRateLimited("invoke-action", ex);
                    }
                }
            }

            if (!ok)
            {
                unavailableReasons.Add($"{label} (declined)");
                continue;
            }

            RecordSelfCast(now);

            uint entryDid = entry.ActionDid > 0
                ? entry.ActionDid
                : (entry.IsHotbar && hotbarMap.TryGetValue((entry.Hotbar, entry.Slot), out uint mappedDid) ? mappedDid : 0u);

            bool requiresEquipChain = usedHotbarCast && meta?.RequiresEquipBeforeUse == true;
            if (requiresEquipChain)
            {
                var slotKey = (invokedBar1, invokedSlot1);
                bool alreadyPrimed = _equippedHotbarPrimed.TryGetValue(slotKey, out var primed)
                    && (now - primed.PrimedAt) <= EquipHotbarPrimeWindowSeconds;

                if (!alreadyPrimed)
                {
                    // Press #1 on an equippable scroll/wand only equips into main hand:
                    // do NOT record premature raise lockout or fake 6s local cooldown; instead
                    // chain a single guarded follow-up cast ~350ms later!
                    long token = Interlocked.Increment(ref _equipChainSeq);
                    _equippedHotbarPrimed[slotKey] = (now, token);
                    ScheduleEquipScrollFollowUpCast(
                        Volatile.Read(ref _sessionEpoch),
                        invokedBar1,
                        invokedSlot1,
                        member.Id,
                        isRaise,
                        entry.CooldownSeconds,
                        entryDid,
                        meta!,
                        token);

                    PublishQuickCastReadinessLocked(now);
                    string equipRank = chain.Length > 1 ? $"#{i + 1} " : "";
                    summary = $"{kind} ({equipRank}{label}) -> {member.Name} [equip+cast]";
                    _lastTargetStatus = summary;
                    if (_settings.PluginEnabled)
                    {
                        _state.SetNotice($"{kind.ToUpperInvariant()}: {member.Name}", $"{equipRank}{label} • Equipping & casting", 1.5, now);
                        EvaluateLocked(now);
                    }
                    return true;
                }

                // Manual double-tap press #2: consume primed state so pending 350ms follow-up skips cleanly.
                _equippedHotbarPrimed.Remove(slotKey);
            }

            if (isRaise)
                RecordRaiseAttemptLocked(member.Id, now);

            double cdToRecord = ResolveLocalCooldownAfterCast(entry, meta);
            if (cdToRecord > 0.0)
            {
                _cooldownTracker.RecordLocalUse(
                    usedHotbarCast ? invokedBar1 : 0,
                    usedHotbarCast ? invokedSlot1 : 0,
                    entryDid,
                    cdToRecord,
                    now);
                if (meta is { ResolvedActionDid: > 0 } && meta.ResolvedActionDid != entryDid)
                    _cooldownTracker.RecordLocalUse(0, 0, meta.ResolvedActionDid, cdToRecord, now);
            }

            PublishQuickCastReadinessLocked(now);

            string rankPrefix = chain.Length > 1 ? $"#{i + 1} " : "";
            summary = $"{kind} ({rankPrefix}{label}) -> {member.Name} [targetless]";
            _lastTargetStatus = summary;
            if (_settings.PluginEnabled)
            {
                _state.SetNotice($"{kind.ToUpperInvariant()}: {member.Name}", $"{rankPrefix}{label} • Targetless cast", 1.5, now);
                EvaluateLocked(now);
            }
            return true;
        }

        string detail = unavailableReasons.Count > 0 ? string.Join(", ", unavailableReasons) : "no ready skill";
        summary = $"{kind} unavailable: {detail}";
        _lastTargetStatus = summary;
        skipChat = $"Quick-Cast skipped: {summary}";
        if (_settings.PluginEnabled)
        {
            _state.SetNotice($"{kind.ToUpperInvariant()} UNAVAILABLE", detail, 1.5, now);
            EvaluateLocked(now);
        }
        return false;
    }

    private static double ResolveLocalCooldownAfterCast(QuickCastEntry entry, ResolvedActionMetadata? meta)
    {
        if (entry.CooldownSeconds > 0.0)
            return entry.CooldownSeconds;
        if (meta is { CooldownTimerPropIds.Length: > 0 })
            return ServerTimerDispatchDebounceSeconds;
        return meta?.BaseCooldownSeconds ?? 0.0;
    }

    private void ScheduleEquipScrollFollowUpCast(
        int startEpoch,
        int bar1,
        int slot1,
        ulong targetId,
        bool isRaise,
        double userCooldownOverride,
        uint entryDid,
        ResolvedActionMetadata meta,
        long token)
    {
        int delayMs = Math.Clamp(FollowUpEquipCastDelayMs, 10, 2000);
        uint[] timerProps = meta.CooldownTimerPropIds ?? Array.Empty<uint>();

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                if (_disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                    return;

                bool stillPending;
                lock (_gate)
                {
                    if (_disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                        return;
                    stillPending = _equippedHotbarPrimed.TryGetValue((bar1, slot1), out var p) && p.ChainToken == token;
                }
                if (!stillPending)
                    return;

                // Check if press #1 already triggered the server scroll cooldown (item was already equipped in hand).
                bool alreadyOnServerCooldown = false;
                if (timerProps.Length > 0)
                {
                    IEntity? selfEnt = await SafeGetCurrentCharacterAsync().ConfigureAwait(false);
                    if (_disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                        return;
                    if (selfEnt is not null && !SafeIsDeleted(selfEnt))
                    {
                        await SafeHydrateEntityWithStatusAsync(selfEnt, timerProps).ConfigureAwait(false);
                        double serverTs = SafeGetServerTimestamp();
                        if (serverTs > 0.0)
                        {
                            for (int i = 0; i < timerProps.Length; i++)
                            {
                                double? expiry = TryReadEntityCooldownTimerSeconds(selfEnt, timerProps[i]);
                                if (expiry.HasValue && expiry.Value > serverTs + 0.05)
                                {
                                    alreadyOnServerCooldown = true;
                                    break;
                                }
                            }
                        }
                    }
                }

                bool castSent = alreadyOnServerCooldown;
                if (!alreadyOnServerCooldown)
                {
                    // Re-verify token hasn't been consumed by a manual double-tap while awaiting hydration.
                    lock (_gate)
                    {
                        if (_disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                            return;
                        if (!_equippedHotbarPrimed.TryGetValue((bar1, slot1), out var p) || p.ChainToken != token)
                            return;
                        _equippedHotbarPrimed.Remove((bar1, slot1));
                    }

                    try
                    {
                        castSent = _data.InvokeHotbar((uint)(bar1 - 1), (uint)(slot1 - 1), targetId);
                    }
                    catch (Exception ex)
                    {
                        LogErrorRateLimited("invoke-hotbar-followup", ex);
                    }
                }
                else
                {
                    lock (_gate)
                    {
                        if (_equippedHotbarPrimed.TryGetValue((bar1, slot1), out var p) && p.ChainToken == token)
                            _equippedHotbarPrimed.Remove((bar1, slot1));
                    }
                }

                if (castSent)
                {
                    double now = Now;
                    RecordSelfCast(now);
                    lock (_gate)
                    {
                        if (_disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                            return;
                        if (isRaise)
                            RecordRaiseAttemptLocked(targetId, now);
                        double cd = userCooldownOverride > 0.0
                            ? userCooldownOverride
                            : (timerProps.Length > 0 ? ServerTimerDispatchDebounceSeconds : meta.BaseCooldownSeconds);
                        if (cd > 0.0)
                        {
                            _cooldownTracker.RecordLocalUse(bar1, slot1, entryDid, cd, now);
                            if (meta.ResolvedActionDid > 0 && meta.ResolvedActionDid != entryDid)
                                _cooldownTracker.RecordLocalUse(0, 0, meta.ResolvedActionDid, cd, now);
                        }
                        PublishQuickCastReadinessLocked(now);
                    }
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("equip-followup", ex);
            }
        });
    }

    private void TrySyncHotbarSlotMetamagics(uint bar0, uint slot0, ushort effectiveOn, ushort effectiveOff)
    {
        try
        {
            var slots = _data.GetHotbarMap();
            if (slots is null)
                return;

            IHotbarSlot? match = null;
            for (int i = 0; i < slots.Length; i++)
            {
                var s = slots[i];
                if (s is not null && s.Bar == bar0 && s.Slot == slot0)
                {
                    match = s;
                    break;
                }
            }

            if (match is null || match.ShortcutType == WeaponSetShortcutType || match.ReferenceDid == 0)
                return;

            ushort desiredOn = (ushort)((match.MetamagicsOn & ~effectiveOff) | effectiveOn);
            ushort desiredOff = (ushort)((match.MetamagicsOff & ~effectiveOn) | effectiveOff);
            if (desiredOn != match.MetamagicsOn || desiredOff != match.MetamagicsOff)
            {
                if (_data.SetHotbarShortcut(bar0, slot0, match.ShortcutType, match.ReferenceDid, desiredOn, desiredOff))
                    _lastHotbarMapRefreshAt = double.NegativeInfinity;
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("sync-hotbar-mm", ex);
        }
    }

    private bool TryResolveOrBindMetamagicHotbarSlot(
        uint actionDid,
        ushort effectiveOn,
        ushort effectiveOff,
        out uint bar0,
        out uint slot0)
    {
        bar0 = 0;
        slot0 = 0;
        if (actionDid == 0)
            return false;

        try
        {
            var slots = _data.GetHotbarMap();
            var occupied = new Dictionary<(uint Bar0, uint Slot0), IHotbarSlot>(slots?.Length ?? 0);
            ushort touchedMask = (ushort)(effectiveOn | effectiveOff);

            if (slots is not null)
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    var s = slots[i];
                    if (s is null || s.Bar >= 20 || s.Slot >= 10)
                        continue;

                    if (s.ShortcutType != 0 || s.ReferenceDid != 0 || s.ItemIid != 0)
                        occupied[(s.Bar, s.Slot)] = s;

                    // Reuse an existing matching spell/action shortcut if its metamagics already match.
                    if (s.ShortcutType == 1u
                        && s.ReferenceDid == actionDid
                        && (s.MetamagicsOn & touchedMask) == effectiveOn
                        && (s.MetamagicsOff & touchedMask) == effectiveOff)
                    {
                        bar0 = s.Bar;
                        slot0 = s.Slot;
                        return true;
                    }
                }
            }

            // Reuse a previously plugin-bound slot for this action if it's still empty or still holds this action.
            if (_pluginBoundMetamagicSlots.TryGetValue(actionDid, out var existingBound))
            {
                bool canReuse = !occupied.TryGetValue(existingBound, out var occ)
                    || (occ.ShortcutType == 1u && occ.ReferenceDid == actionDid);
                if (canReuse && _data.SetHotbarShortcut(existingBound.Bar0, existingBound.Slot0, 1u, actionDid, effectiveOn, effectiveOff))
                {
                    bar0 = existingBound.Bar0;
                    slot0 = existingBound.Slot0;
                    _lastHotbarMapRefreshAt = double.NegativeInfinity;
                    return true;
                }
                _pluginBoundMetamagicSlots.Remove(actionDid);
            }

            // Never clobber a slot bound to another plugin-managed spell earlier in the same client frame.
            HashSet<(uint Bar0, uint Slot0)>? reservedOther = null;
            if (_pluginBoundMetamagicSlots.Count > 0)
            {
                reservedOther = new HashSet<(uint Bar0, uint Slot0)>(_pluginBoundMetamagicSlots.Count);
                foreach (var kv in _pluginBoundMetamagicSlots)
                {
                    if (kv.Key != actionDid)
                        reservedOther.Add(kv.Value);
                }
            }

            // Scan backwards from Bar 20 Slot 10 (Bar 19, Slot 9 down to Bar 0, Slot 0) for a free empty slot.
            for (int b = 19; b >= 0; b--)
            {
                for (int sl = 9; sl >= 0; sl--)
                {
                    var slotCoord = ((uint)b, (uint)sl);
                    if (occupied.ContainsKey(slotCoord) || (reservedOther is not null && reservedOther.Contains(slotCoord)))
                        continue;

                    if (_data.SetHotbarShortcut((uint)b, (uint)sl, 1u, actionDid, effectiveOn, effectiveOff))
                    {
                        bar0 = (uint)b;
                        slot0 = (uint)sl;
                        _pluginBoundMetamagicSlots[actionDid] = (bar0, slot0);
                        _lastHotbarMapRefreshAt = double.NegativeInfinity;
                        return true;
                    }
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("bind-mm-hotbar", ex);
        }

        return false;
    }

    internal bool PinActionToFreeHotbarSlot(
        uint actionDid,
        ushort requestedOn,
        ushort requestedOff,
        out int bar1,
        out int slot1,
        out string statusMessage)
    {
        bar1 = 0;
        slot1 = 0;
        if (actionDid == 0)
        {
            statusMessage = "Cannot pin an unconfigured action to a hotbar slot.";
            return false;
        }

        MaskEffectiveMetamagics(requestedOn, requestedOff, out ushort effectiveOn, out ushort effectiveOff);

        lock (_gate)
        {
            if (_disposed)
            {
                statusMessage = "Engine stopped.";
                return false;
            }

            if (TryResolveOrBindMetamagicHotbarSlot(actionDid, effectiveOn, effectiveOff, out uint b0, out uint s0))
            {
                bar1 = (int)b0 + 1;
                slot1 = (int)s0 + 1;
                statusMessage = string.Create(CultureInfo.InvariantCulture, $"Pinned action to Bar {bar1} Slot {slot1}. Click Save to persist.");
                return true;
            }
        }

        statusMessage = "No free hotbar slot available (or SetHotbarShortcut declined).";
        return false;
    }

    private void MergeOwnedMetamagics(ushort mask)
    {
        if (mask == 0)
            return;
        int masked = mask & (ushort)MetamagicFlags.KnownSupportedMask;
        int initial, updated;
        do
        {
            initial = Volatile.Read(ref _ownedMetamagicMaskBits);
            updated = initial | masked;
            if (updated == initial)
                return;
        }
        while (Interlocked.CompareExchange(ref _ownedMetamagicMaskBits, updated, initial) != initial);
    }

    private ushort DetectOwnedMetamagicsFromEntity(IEntity ent)
    {
        ushort mask = 0;
        for (int i = 0; i < MetamagicCatalog.All.Length; i++)
        {
            var desc = MetamagicCatalog.All[i];
            if (TryReadSignedIntProperty(TryGetEntityProperty(ent, desc.AcquisitionPropertyId)) is > 0)
                mask |= (ushort)desc.Flag;
        }

        if (ent.InstanceProperties is { } instProps)
            mask |= DetectOwnedMetamagicsFromPropertyCollection(instProps);

        return mask;
    }

    private static ushort DetectOwnedMetamagicsFromPropertyCollection(IPropertyCollection props)
    {
        ushort mask = 0;
        for (int i = 0; i < MetamagicCatalog.All.Length; i++)
        {
            var desc = MetamagicCatalog.All[i];
            if (TryReadPositiveIntWeenieProp(props, desc.AcquisitionPropertyId) is > 0
                || TryReadBoolWeenieProp(props, desc.AcquisitionPropertyId) == true)
            {
                mask |= (ushort)desc.Flag;
            }
        }

        try
        {
            IProperty? acqRaw = props.GetProperty(MetamagicCatalog.MetamagicAcquisitionArrayPropertyId);
            if (acqRaw is IUInt32Property u32 && u32.UInt32Value is > 0)
                mask |= unchecked((ushort)(u32.UInt32Value.Value & (ushort)MetamagicFlags.KnownSupportedMask));
            else if (acqRaw is IInt32Property i32 && i32.Int32Value is > 0)
                mask |= unchecked((ushort)(i32.Int32Value.Value & (ushort)MetamagicFlags.KnownSupportedMask));
        }
        catch { }

        return mask;
    }

    private static ushort InferOwnedMetamagicBitFromName(string? featName)
    {
        if (string.IsNullOrWhiteSpace(featName))
            return 0;
        string lower = featName.Trim().ToLowerInvariant();
        if (lower.Contains("empower healing", StringComparison.Ordinal)) return (ushort)MetamagicFlags.EmpowerHeal;
        if (lower.Contains("quicken spell", StringComparison.Ordinal) || lower == "quicken") return (ushort)MetamagicFlags.Quicken;
        if (lower.Contains("maximize spell", StringComparison.Ordinal) || lower == "maximize") return (ushort)MetamagicFlags.Maximize;
        if (lower.Contains("empower spell", StringComparison.Ordinal) || lower == "empower") return (ushort)MetamagicFlags.Empower;
        if (lower.Contains("extend spell", StringComparison.Ordinal) || lower == "extend") return (ushort)MetamagicFlags.Extend;
        if (lower.Contains("enlarge spell", StringComparison.Ordinal) || lower == "enlarge") return (ushort)MetamagicFlags.Enlarge;
        if (lower.Contains("intensify spell", StringComparison.Ordinal) || lower == "intensify") return (ushort)MetamagicFlags.Intensify;
        if (lower.Contains("accelerate spell", StringComparison.Ordinal) || lower == "accelerate") return (ushort)MetamagicFlags.Accelerate;
        return 0;
    }

    private async Task TriggerTickAsync()
    {
        if (_disposed || Interlocked.CompareExchange(ref _tickRunning, 1, 0) != 0)
            return;

        try
        {
            await TickAsync().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _tickRunning, 0);
        }
    }

    internal async Task RunTickOnceForTestAsync()
    {
        if (_disposed) return;
        await TickAsync().ConfigureAwait(false);
    }

    private async Task TickAsync()
    {
        if (_disposed)
            return;

        try
        {
            double now = Now;
            Settings settingsSnapshot;
            ulong restoreIdToCheck;
            ulong? prevCharId;
            string? deferredClipboard = null;
            string? deferredChat = null;
            lock (_gate)
            {
                if (_disposed) return;
                RefreshGameWindowAndPidLocked();
                DrainHotkeysLocked(now, ref deferredClipboard, ref deferredChat);
                PollForegroundHotkeysLocked(now, ref deferredClipboard, ref deferredChat);
                CheckReflexSelfCastLocked();
                settingsSnapshot = _settings;
                restoreIdToCheck = _pendingRestoreTargetId;
                prevCharId = _character;
            }

            if (!string.IsNullOrEmpty(deferredClipboard))
            {
                _ = TryCopyTextToClipboard(deferredClipboard);
            }

            if (!string.IsNullOrEmpty(deferredChat))
            {
                PrintChat(deferredChat);
            }

            if (now - _lastKeymapRefreshAt >= KeymapRefreshIntervalSeconds)
            {
                RefreshRaidKeymapSummary();
            }

            if (now - _lastHotbarMapRefreshAt >= HotbarMapRefreshIntervalSeconds)
            {
                RefreshHotbarDidMap();
            }

            // Await all frame-marshaled DH 5 SDK calls strictly OUTSIDE lock(_gate)!
            WorldSnapshot world = await CollectWorldSnapshotAsync(settingsSnapshot, restoreIdToCheck).ConfigureAwait(false);

            // Per-character profile loading strictly OUTSIDE lock(_gate)!
            bool hasValidCharId = world.CharacterId is > 0 and < ulong.MaxValue;
            string? targetCharKey = hasValidCharId
                ? SettingsStore.BuildCharacterKey(world.ServerName, world.SelfName)
                : null;
            string? activeCharKey = Volatile.Read(ref _activeCharacterKey);
            Settings? loadedCharSettings = null;
            Settings? loadedSharedSettings = null;
            bool clearActiveCharKey = false;

            if (activeCharKey is not null
                && (!hasValidCharId || (world.CharacterId != prevCharId && targetCharKey is null)))
            {
                FlushPendingSave();
                loadedSharedSettings = LoadSharedSettingsOffThread();
                clearActiveCharKey = true;
            }
            else if (hasValidCharId && targetCharKey is not null && !string.Equals(targetCharKey, activeCharKey, StringComparison.Ordinal))
            {
                FlushPendingSave();
                lock (_diskLock)
                {
                    try
                    {
                        loadedCharSettings = _store.LoadForCharacter(targetCharKey);
                    }
                    catch (Exception ex)
                    {
                        LogErrorRateLimited("settings-load-char", ex);
                    }
                }
            }

            lock (_gate)
            {
                if (_disposed) return;
                if (clearActiveCharKey)
                {
                    if (loadedSharedSettings is not null)
                        ApplySharedSettingsAfterLogoutLocked(loadedSharedSettings);
                    else
                        Volatile.Write(ref _activeCharacterKey, null);
                }
                else if (loadedCharSettings is not null && targetCharKey is not null)
                {
                    ApplyLoadedCharacterProfileLocked(targetCharKey, loadedCharSettings);
                }

                double applyNow = Now;
                ApplyWorldSnapshotLocked(world, applyNow);
                RecordScanTelemetryLocked(world, applyNow);
                CheckReflexSelfCastLocked();
                EvaluateLocked(applyNow);
            }
        }
        catch (Exception e)
        {
            lock (_gate)
            {
                if (_disposed) return;
                Volatile.Write(ref _view, new AlertBannerView(
                    BannerSeverity.None,
                    _settings.Mode,
                    "",
                    "",
                    0,
                    null,
                    "",
                    null,
                    _view.AlertGeneration,
                    _settings.PluginEnabled ? "Game data unavailable • retrying" : "Plugin Off",
                    _lastTargetStatus,
                    _settings.PluginEnabled,
                    _settings.PeopleSaved));
            }
            LogErrorRateLimited("sdk-scan", e);
        }
    }

    private void ApplyLoadedCharacterProfileLocked(string characterKey, Settings loaded)
    {
        loaded.Validate();
        Volatile.Write(ref _activeCharacterKey, characterKey);
        _settings = loaded;
        Volatile.Write(ref _publishedSettings, loaded);
        _pluginEnabledFlag = loaded.PluginEnabled;
        Interlocked.Increment(ref _settingsRevision);
        PublishQuickCastReadinessLocked(Now);
        Log($"Loaded per-character profile '{characterKey}'.");
    }

    private void RecordScanTelemetryLocked(WorldSnapshot world, double now)
    {
        int memberCount = world.Observations.Length;
        double scanMs = world.ScanDurationMs;

        if (memberCount > 1 && !_loggedFirstPartyScan)
        {
            _loggedFirstPartyScan = true;
            _lastLoggedPartyCount = memberCount;
            Log(string.Create(CultureInfo.InvariantCulture,
                $"World scan telemetry (first party scan): {memberCount} member(s) in {scanMs:0.0} ms (2-wave batched)"));
        }
        else if (memberCount != _lastLoggedPartyCount && (_lastLoggedPartyCount >= 0 || memberCount > 0))
        {
            _lastLoggedPartyCount = memberCount;
            Log(string.Create(CultureInfo.InvariantCulture,
                $"World scan telemetry (party count changed): {memberCount} member(s) in {scanMs:0.0} ms"));
        }
        else if (scanMs > SlowScanThresholdMs && (now - _lastSlowScanLogAt) >= SlowScanLogCooldownSeconds)
        {
            _lastSlowScanLogAt = now;
            Log(string.Create(CultureInfo.InvariantCulture,
                $"Slow world scan: {memberCount} member(s) took {scanMs:0.0} ms"));
        }
    }

    private async Task<WorldSnapshot> CollectWorldSnapshotAsync(Settings settings, ulong restoreTargetId)
    {
        long scanStartTicks = Stopwatch.GetTimestamp();
        ulong? charId = SafeGetCurrentCharacterId();
        string? serverName = SafeGetServerName();
        IReadOnlyList<IPartyMember>? party = SafeGetPartyMembers();
        var inRange = new HashSet<ulong>();

        if (!charId.HasValue || charId.Value == 0 || charId.Value == ulong.MaxValue)
        {
            double emptyMs = (Stopwatch.GetTimestamp() - scanStartTicks) * 1000.0 / Stopwatch.Frequency;
            Volatile.Write(ref _lastScanDurationMsBits, BitConverter.DoubleToInt64Bits(emptyMs));
            Volatile.Write(ref _lastScanMemberCount, 0);
            return new WorldSnapshot(
                null, serverName, null, false, Array.Empty<MemberScanObservation>(),
                null, false, false, inRange, emptyMs,
                0.0, false, null, null);
        }

        ulong selfId = charId.Value;
        var partyEntries = new List<(IPartyMember Member, int Slot)>(12);
        var seenPartyIds = new HashSet<ulong> { selfId };
        bool focusMatchedByParty = settings.FocusedPlayerId == selfId;

        if (party is not null)
        {
            int slot = 0;
            foreach (var m in party)
            {
                if (m is null || m.Id == 0 || m.Id == ulong.MaxValue || !seenPartyIds.Add(m.Id))
                    continue;
                slot++;
                partyEntries.Add((m, slot));
                if ((settings.FocusedPlayerId > 0 && m.Id == settings.FocusedPlayerId)
                    || (!string.IsNullOrWhiteSpace(settings.FocusedPlayerName)
                        && string.Equals(m.Name, settings.FocusedPlayerName, StringComparison.OrdinalIgnoreCase)))
                {
                    focusMatchedByParty = true;
                }
            }
        }

        ulong externalFocusId = settings.Mode == TrackingMode.SinglePlayer
            && !focusMatchedByParty
            && settings.FocusedPlayerId > 0
            && settings.FocusedPlayerId != ulong.MaxValue
            && EntityExtensions.IsPlayer(settings.FocusedPlayerId)
            ? settings.FocusedPlayerId
            : 0UL;

        // Wave 1: start InTownAsync() and all GetEntityAsync(...) calls concurrently BEFORE awaiting!
        Task<bool> inTownTask = SafeInTownAsync();
        var entityTasks = new Dictionary<ulong, Task<IEntity?>>(partyEntries.Count + 3);
        entityTasks[selfId] = SafeGetEntityAsync(selfId);

        for (int i = 0; i < partyEntries.Count; i++)
        {
            ulong memberId = partyEntries[i].Member.Id;
            if (!entityTasks.ContainsKey(memberId))
                entityTasks[memberId] = SafeGetEntityAsync(memberId);
        }

        if (restoreTargetId > 0 && restoreTargetId < ulong.MaxValue && !entityTasks.ContainsKey(restoreTargetId))
            entityTasks[restoreTargetId] = SafeGetEntityAsync(restoreTargetId);

        if (externalFocusId > 0 && !entityTasks.ContainsKey(externalFocusId))
            entityTasks[externalFocusId] = SafeGetEntityAsync(externalFocusId);

        var wave1Tasks = new List<Task>(1 + entityTasks.Count) { inTownTask };
        foreach (var t in entityTasks.Values)
            wave1Tasks.Add(t);

        await Task.WhenAll(wave1Tasks).ConfigureAwait(false);

        bool inTown = inTownTask.Result;
        IEntity? selfEntity = entityTasks[selfId].Result;
        if (selfEntity is null)
        {
            selfEntity = await SafeGetCurrentCharacterAsync().ConfigureAwait(false);
        }

        // Wave 2: gather all distinct non-null !IsDeleted entities and hydrate all 7 properties concurrently!
        // For selfEntity only, also include distinct cooldown timer, charge, & metamagic acquisition property IDs.
        uint[] selfProps = CollectSelfQuickCastHydrationPropIds(settings, out uint[] timerPropIds, out uint[] chargePropIds, out bool hydrateMetamagics);

        var distinctEntities = new Dictionary<ulong, IEntity>(entityTasks.Count + 1);
        if (selfEntity is not null && !SafeIsDeleted(selfEntity))
            distinctEntities[selfId] = selfEntity;

        foreach (var kv in entityTasks)
        {
            IEntity? ent = kv.Value.Result;
            if (ent is not null && !SafeIsDeleted(ent) && !distinctEntities.ContainsKey(kv.Key))
                distinctEntities[kv.Key] = ent;
        }

        Task<string?>? charNameTask = string.IsNullOrWhiteSpace(SafeGetEntityName(selfEntity))
            ? SafeGetCurrentCharacterNameAsync()
            : null;

        Task<bool>? selfHydrateTask = null;
        var wave2Tasks = new List<Task>(distinctEntities.Count + (charNameTask is not null ? 1 : 0));
        foreach (var kv in distinctEntities)
        {
            if (kv.Key == selfId)
            {
                selfHydrateTask = SafeHydrateEntityWithStatusAsync(kv.Value, selfProps);
                wave2Tasks.Add(selfHydrateTask);
            }
            else
            {
                wave2Tasks.Add(SafeHydrateEntityAsync(kv.Value));
            }
        }
        if (charNameTask is not null)
            wave2Tasks.Add(charNameTask);

        if (wave2Tasks.Count > 0)
            await Task.WhenAll(wave2Tasks).ConfigureAwait(false);

        bool selfHydrationSucceeded = selfHydrateTask is not null && selfHydrateTask.Result;
        string? charName = charNameTask is not null ? charNameTask.Result : null;
        string selfEntityName = SafeGetEntityName(selfEntity);
        string selfName = !string.IsNullOrWhiteSpace(selfEntityName)
            ? selfEntityName
            : (!string.IsNullOrWhiteSpace(charName) ? charName : "Self");

        var list = new List<MemberScanObservation>(partyEntries.Count + 2);
        var seen = new HashSet<ulong>();
        int? selfSp = null;
        double serverTimestamp = 0.0;
        Dictionary<uint, double>? selfCooldownExpiries = null;
        Dictionary<uint, int?>? selfChargeObservations = null;
        ushort? observedOwnedMetamagicMask = null;

        // Re-check !IsDeleted strictly AFTER awaiting Wave 2 UpdateProperties.
        bool hasLiveSelf = selfEntity is not null && !SafeIsDeleted(selfEntity);
        LocationSample? selfLoc = SafeExtractLocation(selfId, hasLiveSelf ? selfEntity : null);

        if (hasLiveSelf)
        {
            if (hydrateMetamagics && selfHydrationSucceeded)
            {
                observedOwnedMetamagicMask = DetectOwnedMetamagicsFromEntity(selfEntity!);
            }
            if (timerPropIds.Length > 0 || chargePropIds.Length > 0)
            {
                serverTimestamp = SafeGetServerTimestamp();
                if (timerPropIds.Length > 0)
                {
                    selfCooldownExpiries = new Dictionary<uint, double>(timerPropIds.Length);
                    for (int t = 0; t < timerPropIds.Length; t++)
                    {
                        uint tid = timerPropIds[t];
                        double? expiry = TryReadEntityCooldownTimerSeconds(selfEntity!, tid);
                        selfCooldownExpiries[tid] = expiry ?? 0.0;
                    }
                }
                if (chargePropIds.Length > 0)
                {
                    selfChargeObservations = new Dictionary<uint, int?>(chargePropIds.Length);
                    for (int c = 0; c < chargePropIds.Length; c++)
                    {
                        uint cid = chargePropIds[c];
                        selfChargeObservations[cid] = TryReadSignedIntProperty(TryGetEntityProperty(selfEntity!, cid));
                    }
                }
            }

            inRange.Add(selfId);
            var hints = ReadEntityHydratedHints(selfEntity!);
            bool explicitDown = hints.LifeStateRaw is LifeStatusEvaluator.LifeStateDead or LifeStatusEvaluator.LifeStateIncapacitated
                || hints.HasSoulstoneProp;

            int hp;
            int maxHp;
            if (!selfEntity!.HitPoints_Current.HasValue && !explicitDown)
            {
                hp = 0;
                maxHp = 0;
            }
            else
            {
                hp = selfEntity.HitPoints_Current ?? 0;
                maxHp = selfEntity.HitPoints_Max ?? 0;
            }

            int tempHp = Math.Max(0, selfEntity.HitPoints_Temp ?? 0);
            int sp = Math.Max(0, selfEntity.SpellPoints_Current ?? 0);
            int maxSp = Math.Max(0, selfEntity.SpellPoints_Max ?? 0);
            var (selfDist, selfOutOfRange) = LocationDistanceCalculator.EvaluateRangeStatus(
                isSelf: true,
                hasLiveEntity: true,
                settings.MaxCastRangeMeters,
                selfLoc,
                selfLoc);
            bool isHealBlocked = LifeStatusEvaluator.IsPositiveHealBlocked(hints.PositiveHealingMultiplier);
            bool isRaiseWarded = LifeStatusEvaluator.IsRaiseWarded(hints.ResurrectWardedRaw);

            list.Add(new MemberScanObservation(
                selfId, selfName, hp, maxHp, 0, true, tempHp, sp, maxSp,
                HasLiveEntity: true, hints.LifeStateRaw, hints.HasSoulstoneProp, hints.IncapBonus,
                isHealBlocked, isRaiseWarded, selfDist, selfOutOfRange,
                hints.PositiveHealingMultiplier, hints.NegativeHealingMultiplier, hints.RepairHealingMultiplier));
            selfSp = selfEntity.SpellPoints_Current;
        }
        else
        {
            list.Add(new MemberScanObservation(
                selfId, selfName, 0, 0, 0, false, 0, 0, 0,
                HasLiveEntity: false, null, false, null,
                false, false, 0.0, false, null, null, null));
        }
        seen.Add(selfId);

        for (int i = 0; i < partyEntries.Count; i++)
        {
            var (m, slot) = partyEntries[i];
            if (!seen.Add(m.Id))
                continue;

            bool connected = _partyConnected.TryGetValue(m.Id, out bool knownConn) ? knownConn : true;
            IEntity? ent = entityTasks.TryGetValue(m.Id, out var task) ? task.Result : null;
            bool hasLiveEntity = ent is not null && !SafeIsDeleted(ent);

            EntityHydratedHints hints = default;
            if (hasLiveEntity)
            {
                inRange.Add(m.Id);
                hints = ReadEntityHydratedHints(ent!);
            }

            LocationSample? targetLoc = SafeExtractLocation(m.Id, hasLiveEntity ? ent : null);
            var (distanceMeters, isOutOfRange) = LocationDistanceCalculator.EvaluateRangeStatus(
                isSelf: false,
                hasLiveEntity,
                settings.MaxCastRangeMeters,
                selfLoc,
                targetLoc);
            bool isHealBlocked = hasLiveEntity && LifeStatusEvaluator.IsPositiveHealBlocked(hints.PositiveHealingMultiplier);
            bool isRaiseWarded = hasLiveEntity && LifeStatusEvaluator.IsRaiseWarded(hints.ResurrectWardedRaw);

            int hp = (hasLiveEntity ? ent!.HitPoints_Current : null) ?? m.HitPoints;
            int maxHp = (hasLiveEntity ? ent!.HitPoints_Max : null) ?? m.MaxHitPoints;
            int tempHp = Math.Max(0, (hasLiveEntity ? ent!.HitPoints_Temp : null) ?? 0);
            int sp = Math.Max(0, (hasLiveEntity ? ent!.SpellPoints_Current : null) ?? m.SpellPoints);
            int maxSp = Math.Max(0, (hasLiveEntity ? ent!.SpellPoints_Max : null) ?? m.MaxSpellPoints);

            string entName = hasLiveEntity ? SafeGetEntityName(ent) : "";
            string name = !string.IsNullOrWhiteSpace(m.Name)
                ? m.Name
                : (!string.IsNullOrWhiteSpace(entName) ? entName : $"Member {slot}");

            list.Add(new MemberScanObservation(
                m.Id, name, hp, maxHp, slot, connected, tempHp, sp, maxSp,
                hasLiveEntity, hints.LifeStateRaw, hints.HasSoulstoneProp, hints.IncapBonus,
                isHealBlocked, isRaiseWarded, distanceMeters, isOutOfRange,
                hints.PositiveHealingMultiplier, hints.NegativeHealingMultiplier, hints.RepairHealingMultiplier));
        }

        if (settings.Mode == TrackingMode.SinglePlayer)
        {
            IEntity? wave1FocusEnt = externalFocusId > 0 && entityTasks.TryGetValue(externalFocusId, out var focusTask)
                ? focusTask.Result
                : null;
            await TryAddExternalFocusedPlayerAsync(settings, wave1FocusEnt, selfLoc, list, seen, inRange).ConfigureAwait(false);
        }

        bool restoreInRange = false;
        bool restoreDeadNonPlayer = false;
        if (restoreTargetId > 0 && restoreTargetId < ulong.MaxValue
            && entityTasks.TryGetValue(restoreTargetId, out var restoreTask))
        {
            IEntity? restoreEnt = restoreTask.Result;
            if (restoreEnt is not null && !SafeIsDeleted(restoreEnt))
            {
                restoreInRange = true;
                inRange.Add(restoreTargetId);
                LifeState? rLife = SafeGetLifeState(restoreEnt);
                restoreDeadNonPlayer = !EntityExtensions.IsPlayer(restoreEnt)
                    && (rLife == LifeState.Dead || (restoreEnt.HitPoints_Max > 0 && restoreEnt.HitPoints_Current <= 0));
            }
        }

        double scanMs = (Stopwatch.GetTimestamp() - scanStartTicks) * 1000.0 / Stopwatch.Frequency;
        Volatile.Write(ref _lastScanDurationMsBits, BitConverter.DoubleToInt64Bits(scanMs));
        Volatile.Write(ref _lastScanMemberCount, list.Count);

        return new WorldSnapshot(
            charId,
            serverName,
            selfName,
            inTown,
            list.ToArray(),
            selfSp,
            restoreInRange,
            restoreDeadNonPlayer,
            inRange,
            scanMs,
            serverTimestamp,
            selfHydrationSucceeded,
            selfCooldownExpiries,
            selfChargeObservations,
            observedOwnedMetamagicMask);
    }

    private uint[] CollectSelfQuickCastHydrationPropIds(
        Settings settings,
        out uint[] timerPropIds,
        out uint[] chargePropIds,
        out bool hydrateMetamagics)
    {
        HashSet<uint>? timers = null;
        HashSet<uint>? charges = null;
        bool needsMetamagics = false;

        void AddForEntry(QuickCastEntry? entry)
        {
            if (entry is not null && (entry.MetamagicsOn | entry.MetamagicsOff) != 0)
                needsMetamagics = true;

            ResolvedActionMetadata? meta = ResolveMetadataForEntry(entry);
            if (meta is null) return;
            if (meta.CooldownTimerPropIds is { Length: > 0 } tids)
            {
                timers ??= new HashSet<uint>();
                for (int i = 0; i < tids.Length; i++)
                    if (tids[i] != 0) timers.Add(tids[i]);
            }
            if (meta.RequiredNonZeroPropId is uint cid && cid != 0)
            {
                charges ??= new HashSet<uint>();
                charges.Add(cid);
            }
        }

        if (settings.QuickHealPriority is { Length: > 0 } healList)
        {
            for (int i = 0; i < healList.Length; i++)
                AddForEntry(healList[i]);
        }
        if (settings.QuickRaisePriority is { Length: > 0 } raiseList)
        {
            for (int i = 0; i < raiseList.Length; i++)
                AddForEntry(raiseList[i]);
        }

        if (settings.QuickHealHotbar is >= 1 and <= 20 && settings.QuickHealSlot is >= 1 and <= 10)
            AddForEntry(new QuickCastEntry(settings.QuickHealHotbar, settings.QuickHealSlot, 0));
        else if (settings.QuickHealHotbar == 0 && settings.QuickHealSpellDid > 0)
            AddForEntry(new QuickCastEntry(0, 0, (uint)settings.QuickHealSpellDid));

        if (settings.QuickRaiseHotbar is >= 1 and <= 20 && settings.QuickRaiseSlot is >= 1 and <= 10)
            AddForEntry(new QuickCastEntry(settings.QuickRaiseHotbar, settings.QuickRaiseSlot, 0));
        else if (settings.QuickRaiseHotbar == 0 && settings.QuickRaiseSpellDid > 0)
            AddForEntry(new QuickCastEntry(0, 0, (uint)settings.QuickRaiseSpellDid));

        timerPropIds = timers is { Count: > 0 } ? timers.ToArray() : Array.Empty<uint>();
        chargePropIds = charges is { Count: > 0 } ? charges.ToArray() : Array.Empty<uint>();
        bool shouldHydrateMetamagics = needsMetamagics || Volatile.Read(ref _ownedMetamagicsHydrated) == 0;
        hydrateMetamagics = shouldHydrateMetamagics;

        if (timerPropIds.Length == 0 && chargePropIds.Length == 0 && !shouldHydrateMetamagics)
            return HydratedEntityProps;

        var combined = new HashSet<uint>(HydratedEntityProps);
        for (int i = 0; i < timerPropIds.Length; i++) combined.Add(timerPropIds[i]);
        for (int i = 0; i < chargePropIds.Length; i++) combined.Add(chargePropIds[i]);
        if (shouldHydrateMetamagics)
        {
            for (int i = 0; i < MetamagicCatalog.All.Length; i++)
                combined.Add(MetamagicCatalog.All[i].AcquisitionPropertyId);
            combined.Add(MetamagicCatalog.MetamagicAcquisitionArrayPropertyId);
        }
        return combined.ToArray();
    }

    private async Task TryAddExternalFocusedPlayerAsync(
        Settings settings,
        IEntity? wave1FocusEnt,
        LocationSample? selfLoc,
        List<MemberScanObservation> list,
        HashSet<ulong> seen,
        HashSet<ulong> inRange)
    {
        bool alreadyPresent = list.Any(m =>
            (settings.FocusedPlayerId > 0 && m.Id == settings.FocusedPlayerId) ||
            (!string.IsNullOrWhiteSpace(settings.FocusedPlayerName)
                && string.Equals(m.Name, settings.FocusedPlayerName, StringComparison.OrdinalIgnoreCase)));
        if (alreadyPresent) return;

        IEntity? ent = wave1FocusEnt;
        bool needsHydration = false;

        if ((ent is null || SafeIsDeleted(ent) || !EntityExtensions.IsPlayer(ent))
            && !string.IsNullOrWhiteSpace(settings.FocusedPlayerName))
        {
            IReadOnlyList<IEntity>? entities = await SafeGetEntitiesAsync().ConfigureAwait(false);
            if (entities is not null)
            {
                foreach (var candidate in entities)
                {
                    if (candidate is null || SafeIsDeleted(candidate) || !EntityExtensions.IsPlayer(candidate)) continue;
                    if (string.Equals(SafeGetEntityName(candidate), settings.FocusedPlayerName, StringComparison.OrdinalIgnoreCase))
                    {
                        ent = candidate;
                        needsHydration = true;
                        break;
                    }
                }
            }
        }

        if (ent is null || SafeIsDeleted(ent) || ent.InstanceId == 0 || !EntityExtensions.IsPlayer(ent))
            return;

        if (needsHydration)
        {
            await SafeHydrateEntityAsync(ent).ConfigureAwait(false);
        }

        if (SafeIsDeleted(ent) || !seen.Add(ent.InstanceId))
            return;

        inRange.Add(ent.InstanceId);
        var hints = ReadEntityHydratedHints(ent);
        bool explicitDown = hints.LifeStateRaw is LifeStatusEvaluator.LifeStateDead or LifeStatusEvaluator.LifeStateIncapacitated
            || hints.HasSoulstoneProp;

        int hp;
        int maxHp;
        if (!ent.HitPoints_Current.HasValue && !explicitDown)
        {
            hp = 0;
            maxHp = 0;
        }
        else
        {
            hp = ent.HitPoints_Current ?? 0;
            maxHp = ent.HitPoints_Max ?? 0;
        }

        int tempHp = Math.Max(0, ent.HitPoints_Temp ?? 0);
        int sp = Math.Max(0, ent.SpellPoints_Current ?? 0);
        int maxSp = Math.Max(0, ent.SpellPoints_Max ?? 0);
        LocationSample? targetLoc = SafeExtractLocation(ent.InstanceId, ent);
        var (distanceMeters, isOutOfRange) = LocationDistanceCalculator.EvaluateRangeStatus(
            isSelf: false,
            hasLiveEntity: true,
            settings.MaxCastRangeMeters,
            selfLoc,
            targetLoc);
        bool isHealBlocked = LifeStatusEvaluator.IsPositiveHealBlocked(hints.PositiveHealingMultiplier);
        bool isRaiseWarded = LifeStatusEvaluator.IsRaiseWarded(hints.ResurrectWardedRaw);
        string entName = SafeGetEntityName(ent);
        string name = !string.IsNullOrWhiteSpace(entName)
            ? entName
            : (!string.IsNullOrWhiteSpace(settings.FocusedPlayerName)
                ? settings.FocusedPlayerName
                : $"Player 0x{ent.InstanceId:X}");
        list.Add(new MemberScanObservation(
            ent.InstanceId, name, hp, maxHp, -1, true, tempHp, sp, maxSp,
            HasLiveEntity: true, hints.LifeStateRaw, hints.HasSoulstoneProp, hints.IncapBonus,
            isHealBlocked, isRaiseWarded, distanceMeters, isOutOfRange,
            hints.PositiveHealingMultiplier, hints.NegativeHealingMultiplier, hints.RepairHealingMultiplier));
    }

    private readonly record struct EntityHydratedHints(
        int? LifeStateRaw,
        bool HasSoulstoneProp,
        int? IncapBonus,
        float? PositiveHealingMultiplier,
        float? NegativeHealingMultiplier,
        float? RepairHealingMultiplier,
        int? ResurrectWardedRaw);

    private ulong? SafeGetCurrentCharacterId()
    {
        try { return _data.GetCurrentCharacterId(); }
        catch (Exception ex) { LogErrorRateLimited("get-char-id", ex); return null; }
    }

    private string? SafeGetServerName()
    {
        try { return _data.GetServerName(); }
        catch (Exception ex) { LogErrorRateLimited("get-server-name", ex); return null; }
    }

    private IReadOnlyList<IPartyMember>? SafeGetPartyMembers()
    {
        try { return _data.Party?.GetMembers(); }
        catch (Exception ex) { LogErrorRateLimited("get-party-members", ex); return null; }
    }

    private async Task<bool> SafeInTownAsync()
    {
        try { return (await _data.InTownAsync().ConfigureAwait(false)) == true; }
        catch (Exception ex) { LogErrorRateLimited("in-town", ex); return false; }
    }

    private async Task<IEntity?> SafeGetEntityAsync(ulong id)
    {
        try { return await _data.GetEntityAsync(id).ConfigureAwait(false); }
        catch (Exception ex) { LogErrorRateLimited("get-entity", ex); return null; }
    }

    private async Task<IEntity?> SafeGetCurrentCharacterAsync()
    {
        try { return await _data.GetCurrentCharacterAsync().ConfigureAwait(false); }
        catch (Exception ex) { LogErrorRateLimited("get-current-char", ex); return null; }
    }

    private async Task<string?> SafeGetCurrentCharacterNameAsync()
    {
        try { return await _data.GetCurrentCharacterNameAsync().ConfigureAwait(false); }
        catch (Exception ex) { LogErrorRateLimited("get-current-char-name", ex); return null; }
    }

    private async Task<IReadOnlyList<IEntity>?> SafeGetEntitiesAsync()
    {
        try { return await _data.GetEntitiesAsync().ConfigureAwait(false); }
        catch (Exception ex) { LogErrorRateLimited("get-entities", ex); return null; }
    }

    private async Task SafeHydrateEntityAsync(IEntity? entity)
    {
        if (entity is null || SafeIsDeleted(entity))
            return;

        try
        {
            await entity.UpdateProperties(HydratedEntityProps).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("update-props", ex);
        }
    }

    private async Task<bool> SafeHydrateEntityWithStatusAsync(IEntity? entity, uint[] propIds)
    {
        if (entity is null || SafeIsDeleted(entity))
            return false;

        try
        {
            await entity.UpdateProperties(propIds).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("update-self-props", ex);
            return false;
        }
    }

    private double SafeGetServerTimestamp()
    {
        try
        {
            double ts = _data.GetServerTimestamp();
            return double.IsFinite(ts) && ts > 0.0 ? ts : 0.0;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("server-timestamp", ex);
            return 0.0;
        }
    }

    private async Task<ICharacter?> SafeGetCharacterBuildDataAsync(ulong charId)
    {
        try { return await _data.GetCharacterBuildDataAsync(charId).ConfigureAwait(false); }
        catch (Exception ex)
        {
            LogErrorRateLimited("char-build-data", ex);
            return null;
        }
    }

    private double? TryReadDoubleProperty(IProperty? prop)
    {
        if (prop is null) return null;
        try
        {
            if (prop is IDoubleProperty dp && dp.DoubleValue is { } dv)
                return double.IsFinite(dv) ? dv : null;
            if (prop is IFloatProperty fp && fp.FloatValue is { } fv)
                return float.IsFinite(fv) ? fv : null;
            if (prop is IInt64Property i64 && i64.Int64Value is { } lv)
                return lv;
            if (prop is IInt32Property i32 && i32.Int32Value is { } iv)
                return iv;
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } uv)
                return uv;

            return prop.Value switch
            {
                double d when double.IsFinite(d) => d,
                float f when float.IsFinite(f) => f,
                long l => l,
                ulong ul => ul,
                int v => v,
                uint u => u,
                _ => null
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-double-prop", ex);
            return null;
        }
    }

    private int? TryReadSignedIntProperty(IProperty? prop)
    {
        if (prop is null) return null;
        try
        {
            if (prop is IInt32Property i32 && i32.Int32Value is { } iv)
                return iv;
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } uv)
                return uv <= int.MaxValue ? (int)uv : int.MaxValue;
            if (prop is IInt64Property i64 && i64.Int64Value is { } lv)
                return (int)Math.Clamp(lv, int.MinValue, int.MaxValue);
            if (prop is IByteProperty bp)
                return bp.ByteValue;
            if (prop is IFloatProperty fp && fp.FloatValue is { } fv && float.IsFinite(fv))
                return (int)Math.Round(fv);
            if (prop is IDoubleProperty dp && dp.DoubleValue is { } dv && double.IsFinite(dv))
                return (int)Math.Round(dv);

            return prop.Value switch
            {
                int v => v,
                uint u => u <= int.MaxValue ? (int)u : int.MaxValue,
                long l => (int)Math.Clamp(l, int.MinValue, int.MaxValue),
                byte b => b,
                short s => s,
                ushort us => us,
                float f when float.IsFinite(f) => (int)Math.Round(f),
                double d when double.IsFinite(d) => (int)Math.Round(d),
                _ => null
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-int-prop", ex);
            return null;
        }
    }

    private bool SafeIsDeleted(IEntity entity)
    {
        try { return entity.IsDeleted; }
        catch (Exception ex) { LogErrorRateLimited("entity-is-deleted", ex); return true; }
    }

    private string SafeGetEntityName(IEntity? entity)
    {
        if (entity is null) return "";
        try { return entity.Name ?? ""; }
        catch (Exception ex) { LogErrorRateLimited("entity-name", ex); return ""; }
    }

    private LocationSample? SafeExtractLocation(ulong entityId, IEntity? ent)
    {
        ILocation? loc = null;
        Vector3? entPos = null;
        if (ent is not null)
        {
            try { loc = ent.Location; }
            catch (Exception ex) { LogErrorRateLimited("entity-location", ex); }
            try { entPos = ent.Position; }
            catch (Exception ex) { LogErrorRateLimited("entity-position", ex); }
        }

        if (loc is null && entityId != 0 && entityId != ulong.MaxValue)
        {
            try { loc = _data.GetEntityLocation(entityId); }
            catch (Exception ex) { LogErrorRateLimited("provider-location", ex); }
        }

        if (loc is null)
            return null;

        try
        {
            return new LocationSample(
                loc.Region,
                loc.InstanceId,
                loc.LandblockRaw,
                loc.LandblockX,
                loc.LandblockY,
                loc.Indoors,
                loc.Position ?? entPos);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("extract-location", ex);
            return null;
        }
    }

    private LifeState? SafeGetLifeState(IEntity entity)
    {
        try { return entity.LifeState(); }
        catch (Exception ex) { LogErrorRateLimited("entity-lifestate", ex); return null; }
    }

    private EntityHydratedHints ReadEntityHydratedHints(IEntity ent)
    {
        int? lifeStateRaw = SafeGetLifeState(ent) is { } ls ? (int)ls : TryReadLifeStateProperty(ent);
        bool hasSoulstone = IsActiveSoulstoneProperty(TryGetEntityProperty(ent, SoulStonePropertyId));
        int? incapBonus = TryReadNonNegativeIntProperty(TryGetEntityProperty(ent, IncapacitatedBonusPropertyId));
        float? posMult = TryReadFloatProperty(TryGetEntityProperty(ent, PositiveDamageVulnerabilityPropertyId));
        float? negMult = TryReadFloatProperty(TryGetEntityProperty(ent, NegativeDamageVulnerabilityPropertyId));
        float? repMult = TryReadFloatProperty(TryGetEntityProperty(ent, RepairDamageVulnerabilityPropertyId));
        int? resurrectWarded = TryReadIntOrBoolProperty(TryGetEntityProperty(ent, DeathIsResurrectWardedPropertyId));
        return new EntityHydratedHints(lifeStateRaw, hasSoulstone, incapBonus, posMult, negMult, repMult, resurrectWarded);
    }

    private double? TryReadEntityCooldownTimerSeconds(IEntity ent, uint timerPropId)
    {
        if (TryReadDoubleProperty(TryGetEntityProperty(ent, timerPropId)) is { } direct)
            return direct;

        double? fromInstance = TryReadNumericFromPropertyCollection(ent.InstanceProperties, timerPropId);
        if (fromInstance.HasValue)
            return fromInstance;

        return TryReadNumericFromPropertyCollection(ent.DetailedProperties, timerPropId);
    }

    private static double? TryReadNumericFromPropertyCollection(IPropertyCollection? props, uint propId)
    {
        if (props is null) return null;

        try { if (props.GetDoublePropertyValue(propId) is double dv && double.IsFinite(dv)) return dv; } catch { }
        try { if (props.GetFloatPropertyValue(propId) is float fv && float.IsFinite(fv)) return fv; } catch { }
        try { if (props.GetInt64PropertyValue(propId) is long lv) return lv; } catch { }
        try { if (props.GetInt32PropertyValue(propId) is int iv) return iv; } catch { }
        try { if (props.GetUInt32PropertyValue(propId) is uint uv) return uv; } catch { }
        return null;
    }

    private IProperty? TryGetEntityProperty(IEntity ent, uint propertyId)
    {
        try
        {
            if (ent.GetProperty(propertyId) is { } direct)
                return direct;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("get-entity-prop", ex);
        }

        try
        {
            if (ent.InstanceProperties?.GetProperty(propertyId) is { } inst)
                return inst;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("get-entity-inst-prop", ex);
        }

        try
        {
            if (ent.DetailedProperties?.GetProperty(propertyId) is { } detail)
                return detail;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("get-entity-detail-prop", ex);
        }

        return null;
    }

    private int? TryReadLifeStateProperty(IEntity ent)
    {
        IProperty? prop = TryGetEntityProperty(ent, LifeStatePropertyId);
        if (prop is null) return null;
        try
        {
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } uv)
                return unchecked((int)uv);
            if (prop is IInt32Property i32 && i32.Int32Value is { } iv)
                return iv;
            return prop.Value switch
            {
                LifeState ls => (int)ls,
                uint v => unchecked((int)v),
                int v => v,
                _ => null
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-lifestate-prop", ex);
            return null;
        }
    }

    private bool IsActiveSoulstoneProperty(IProperty? prop)
    {
        if (prop is null) return false;
        try
        {
            if (prop is IInt64Property i64 && i64.Int64Value is { } i64v)
                return i64v != 0 && i64v != -1;
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } u32v)
                return u32v != 0 && u32v != uint.MaxValue;
            if (prop is IInt32Property i32 && i32.Int32Value is { } i32v)
                return i32v != 0 && i32v != -1;

            return prop.Value switch
            {
                ulong v => v != 0 && v != ulong.MaxValue,
                long v => v != 0 && v != -1,
                uint v => v != 0 && v != uint.MaxValue,
                int v => v != 0 && v != -1,
                _ => false
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-soulstone-prop", ex);
            return false;
        }
    }

    private int? TryReadNonNegativeIntProperty(IProperty? prop)
    {
        if (prop is null) return null;
        try
        {
            if (prop is IInt32Property i32 && i32.Int32Value is { } iv)
                return iv is >= 0 and <= 1_000_000 ? iv : null;
            if (prop is IFloatProperty fp && fp.FloatValue is { } fv && float.IsFinite(fv))
                return fv is >= 0f and <= 1_000_000f ? (int)Math.Round(fv) : null;
            if (prop is IDoubleProperty dp && dp.DoubleValue is { } dv && double.IsFinite(dv))
                return dv is >= 0.0 and <= 1_000_000.0 ? (int)Math.Round(dv) : null;
            if (prop is IInt64Property i64 && i64.Int64Value is { } lv)
                return lv is >= 0 and <= 1_000_000 ? (int)lv : null;
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } uv)
                return uv <= 1_000_000 ? (int)uv : null;

            return prop.Value switch
            {
                int v => v is >= 0 and <= 1_000_000 ? v : null,
                float f => float.IsFinite(f) && f is >= 0f and <= 1_000_000f ? (int)Math.Round(f) : null,
                double d => double.IsFinite(d) && d is >= 0.0 and <= 1_000_000.0 ? (int)Math.Round(d) : null,
                long l => l is >= 0 and <= 1_000_000 ? (int)l : null,
                uint u => u <= 1_000_000 ? (int)u : null,
                _ => null
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-incap-bonus", ex);
            return null;
        }
    }

    private float? TryReadFloatProperty(IProperty? prop)
    {
        if (prop is null) return null;
        try
        {
            if (prop is IFloatProperty fp && fp.FloatValue is { } fv)
                return float.IsFinite(fv) ? fv : null;
            if (prop is IDoubleProperty dp && dp.DoubleValue is { } dv && double.IsFinite(dv))
                return float.IsFinite((float)dv) ? (float)dv : null;
            if (prop is IInt32Property i32 && i32.Int32Value is { } iv)
                return iv;
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } uv)
                return uv;
            if (prop is IByteProperty bp)
                return bp.ByteValue;

            return prop.Value switch
            {
                float f when float.IsFinite(f) => f,
                double d when double.IsFinite(d) && float.IsFinite((float)d) => (float)d,
                int v => v,
                uint u => u,
                long lv => lv,
                byte bv => bv,
                decimal mv => (float)mv,
                _ => null
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-float-prop", ex);
            return null;
        }
    }

    private int? TryReadIntOrBoolProperty(IProperty? prop)
    {
        if (prop is null) return null;
        try
        {
            if (prop is IInt32Property i32 && i32.Int32Value is { } iv)
                return iv;
            if (prop is IUInt32Property u32 && u32.UInt32Value is { } uv)
                return uv != 0 ? 1 : 0;
            if (prop is IInt64Property i64 && i64.Int64Value is { } lv)
                return lv != 0 ? 1 : 0;
            if (prop is IByteProperty bp)
                return bp.ByteValue;

            return prop.Value switch
            {
                bool b => b ? 1 : 0,
                int v => v,
                uint u => u != 0 ? 1 : 0,
                long l => l != 0 ? 1 : 0,
                ulong ul => ul != 0 ? 1 : 0,
                byte bt => bt,
                short s => s,
                ushort us => us != 0 ? 1 : 0,
                sbyte sb => sb,
                _ => null
            };
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("read-ward-prop", ex);
            return null;
        }
    }

    private WatchedMemberSnapshot EvaluateAndTrackObservationLocked(MemberScanObservation obs, double now)
    {
        if (obs.HasLiveEntity && obs.LiveIncapBonus is >= 0)
            _cachedIncapBonus[obs.Id] = obs.LiveIncapBonus.Value;

        if (obs.HasLiveEntity
            && (obs.LifeStateRaw == LifeStatusEvaluator.LifeStateDead
                || (obs.HasSoulstoneProperty && (obs.MaxHitPoints <= 0 || obs.HitPoints <= 0))))
        {
            _confirmedDeadIds.Add(obs.Id);
        }
        else if (obs.HitPoints > 0
            || (obs.HasLiveEntity && obs.LifeStateRaw is LifeStatusEvaluator.LifeStateAlive or LifeStatusEvaluator.LifeStateIncapacitated))
        {
            _confirmedDeadIds.Remove(obs.Id);
        }

        bool wasConfirmedDead = _confirmedDeadIds.Contains(obs.Id);
        int? cachedIncapBonus = _cachedIncapBonus.TryGetValue(obs.Id, out int bonus) ? bonus : null;
        var (isDown, isTrulyDead) = LifeStatusEvaluator.EvaluateMemberLifeStatus(
            obs.Connected,
            obs.HitPoints,
            obs.MaxHitPoints,
            obs.HasLiveEntity,
            obs.LifeStateRaw,
            obs.HasSoulstoneProperty,
            wasConfirmedDead,
            cachedIncapBonus,
            _settings.FallbackDeathHp);

        bool isOutOfRange = obs.IsOutOfRange;
        if (obs.PartySlotIndex == 0 || !double.IsFinite(_settings.MaxCastRangeMeters) || _settings.MaxCastRangeMeters <= 0.0)
        {
            isOutOfRange = false;
        }
        else if (!obs.HasLiveEntity)
        {
            isOutOfRange = true;
        }
        else if (obs.DistanceMeters is double distMeters)
        {
            isOutOfRange = distMeters > _settings.MaxCastRangeMeters;
        }

        bool isRaiseLockedOut = isTrulyDead && _raiseLockout.IsLockedOut(obs.Id, now);

        return new WatchedMemberSnapshot(
            obs.Id,
            obs.Name,
            obs.HitPoints,
            obs.MaxHitPoints,
            obs.PartySlotIndex,
            obs.Connected,
            isDown,
            isTrulyDead,
            obs.TempHitPoints,
            obs.SpellPoints,
            obs.MaxSpellPoints,
            obs.IsHealBlocked,
            obs.IsRaiseWarded,
            obs.DistanceMeters,
            isOutOfRange,
            obs.PositiveHealingMultiplier,
            obs.NegativeHealingMultiplier,
            obs.RepairHealingMultiplier,
            isRaiseLockedOut);
    }

    private void PruneLifeCachesLocked(HashSet<ulong> activeIds)
    {
        if (_confirmedDeadIds.Count > 0)
        {
            foreach (ulong id in _confirmedDeadIds.Where(id => !activeIds.Contains(id)).ToArray())
                _confirmedDeadIds.Remove(id);
        }

        if (_cachedIncapBonus.Count > 0)
        {
            foreach (ulong id in _cachedIncapBonus.Keys.Where(id => !activeIds.Contains(id)).ToArray())
                _cachedIncapBonus.Remove(id);
        }
    }

    private void ApplyWorldSnapshotLocked(WorldSnapshot world, double now)
    {
        if (world.CharacterId != _character)
        {
            _state.Reset();
            _savedTracker.Reset();
            _streakTracker.Reset();
            _reflexTracker.Reset();
            _restoreTracker.Reset();
            ResetRaiseLockoutLocked();
            _cooldownTracker.Reset();
            Volatile.Write(ref _quickCastReadiness, QuickCastReadinessSnapshot.Empty);
            ResetCharacterSessionAbilityState();
            _partyConnected.Clear();
            _mutedIds.Clear();
            _mutedNames.Clear();
            PublishMuteSnapshotLocked();
            _confirmedDeadIds.Clear();
            _cachedIncapBonus.Clear();
            _nextAutoAllowedAt = 0;
            _pendingRestoreTargetId = 0;
            _character = world.CharacterId;
            _inTown = false;
            _loggedFirstPartyScan = false;
            _lastLoggedPartyCount = -1;
            Volatile.Write(ref _characterIdBits, unchecked((long)(world.CharacterId ?? 0)));
            ClearSelfCast();
            _prevSelfSp = null;
            _lastAutoTargetGen = 0;
            _lastAutoTargetPlayerId = 0;
            _lastSoundGen = 0;
        }

        _inTown = world.InTown;
        _inRangeEntityIds = world.InRangeEntityIds;
        _restoreTargetInRange = world.RestoreTargetInRange;
        _restoreTargetDeadNonPlayer = world.RestoreTargetDeadNonPlayer;

        if (!world.CharacterId.HasValue || world.CharacterId.Value == 0 || world.CharacterId.Value == ulong.MaxValue)
        {
            Volatile.Write(ref _members, Array.Empty<WatchedMemberSnapshot>());
            _savedTracker.Reset();
            _streakTracker.Reset();
            _reflexTracker.Reset();
            _restoreTracker.Reset();
            ResetRaiseLockoutLocked();
            _cooldownTracker.Reset();
            Volatile.Write(ref _quickCastReadiness, QuickCastReadinessSnapshot.Empty);
            _confirmedDeadIds.Clear();
            _cachedIncapBonus.Clear();
            _pendingRestoreTargetId = 0;
            _lastAutoTargetPlayerId = 0;
            _prevSelfSp = null;
            return;
        }

        var members = new WatchedMemberSnapshot[world.Observations.Length];
        var activeIds = new HashSet<ulong>(world.Observations.Length);
        for (int i = 0; i < world.Observations.Length; i++)
        {
            var obs = world.Observations[i];
            activeIds.Add(obs.Id);
            members[i] = EvaluateAndTrackObservationLocked(obs, now);
        }
        PruneLifeCachesLocked(activeIds);
        PruneRaiseLockoutLocked(members, now);
        SyncRaiseLockoutArrayInPlace(members, now);
        Volatile.Write(ref _members, members);
        if (_mutedIds.Count > 0)
            PublishMuteSnapshotLocked();

        if (_settings.PluginEnabled && _prevSelfSp.HasValue && world.SelfSpellPoints.HasValue && world.SelfSpellPoints.Value < _prevSelfSp.Value)
        {
            RecordSelfCast(now);
        }
        _prevSelfSp = world.SelfSpellPoints;

        if (world.ObservedOwnedMetamagicMask is ushort mmMask)
        {
            Volatile.Write(ref _ownedMetamagicsHydrated, 1);
            if (mmMask != 0)
                MergeOwnedMetamagics(mmMask);
        }

        _cooldownTracker.UpdateServerSnapshot(
            world.ServerTimestamp,
            world.SelfCooldownExpiries,
            world.SelfChargeObservations,
            world.SelfHydrationSucceeded,
            now);
        _cooldownTracker.PruneExpiredLocal(now);
        PublishQuickCastReadinessLocked(now);

        if (!_settings.PluginEnabled || _settings.Mode == TrackingMode.Off)
        {
            _savedTracker.Reset();
            return;
        }

        var watchedList = HealerState.FilterWatched(members, _settings, IsMemberMutedLocked);
        var watchedArray = watchedList.ToArray();

        var updated = _settings.Copy();
        bool settingsChanged = _streakTracker.ProcessWatched(members, watchedList, _settings.PluginEnabled, world.InTown, updated);

        var saves = _savedTracker.ProcessScanDetailed(
            watchedArray,
            _settings.PluginEnabled,
            world.InTown,
            now,
            ReadLastSelfCast(),
            _settings.SaveWindowSeconds,
            _settings.MinHealDelta,
            _settings.SelfCastWindowSeconds);

        if (saves.Count > 0)
        {
            foreach (var save in saves)
                HealerStats.ApplyClutchSave(updated, save);
            settingsChanged = true;

            if (_settings.ShowSavedNotice)
            {
                _state.SetNotice(
                    $"SAVED {saves[0].PlayerName}! (Saved: {updated.PeopleSaved})",
                    $"Streak {updated.CurrentSaveStreak} • {HealerStats.RankForSaves(updated.PeopleSaved)}",
                    2.0,
                    now);
            }
        }

        if (settingsChanged)
        {
            CommitSettingsLocked(updated);
        }
    }

    private void EvaluateLocked(double now)
    {
        WatchedMemberSnapshot[] current = _members;
        string statusLine = !_settings.PluginEnabled
            ? "Plugin Off"
            : !_character.HasValue || _character == 0
                ? "Waiting for character login"
                : "";

        AlertBannerView view = _state.Evaluate(current, _settings, now, statusLine, _lastTargetStatus, _inTown, IsMemberMutedLocked, CanHealMemberLocked);

        if (_settings.PluginEnabled
            && (view.Severity is BannerSeverity.LowHp or BannerSeverity.CriticalDown || view.AlertPlayerId.HasValue))
        {
            if (view.Severity is BannerSeverity.LowHp or BannerSeverity.CriticalDown
                && view.AlertPlayerId is { } alertId)
            {
                if (_settings.SoundOnAlert && !view.IsSoulstone && view.AlertGeneration != _lastSoundGen)
                {
                    _lastSoundGen = view.AlertGeneration;
                    PlayAlertBeep();
                }

                if (_settings.AutoTargetOnAlert
                    && !view.IsSoulstone
                    && _settings.TargetingMethod != TargetMethod.Off
                    && view.AlertGeneration != _lastAutoTargetGen
                    && IsGameForegroundOrActive())
                {
                    var target = current.FirstOrDefault(m => m.Id == alertId);
                    if (target is not null
                        && target.Connected
                        && !target.IsOutOfRange
                        && CanHealMemberLocked(target)
                        && !(target.IsTrulyDead && _raiseLockout.IsLockedOut(target.Id, now)))
                    {
                        int recoverAt = Math.Min(100, _settings.HpThresholdPercent + _settings.RecoveryHysteresisPercent);
                        bool prevHealedBypass = _lastAutoTargetPlayerId != 0
                            && _lastAutoTargetPlayerId != alertId
                            && TargetRestoreTracker.IsPreviousTargetHealedOrGone(current, _lastAutoTargetPlayerId, recoverAt);

                        bool selected = TrySelectTargetLocked(
                            target.Id,
                            target.Name,
                            target.PartySlotIndex,
                            now,
                            bypassCooldown: prevHealedBypass,
                            recordRestore: _settings.RestorePreviousTargetAfterHeal);
                        ulong currentSelected = _data.GetSelectedObjectId().GetValueOrDefault();
                        if (selected || currentSelected == target.Id)
                        {
                            _lastAutoTargetGen = view.AlertGeneration;
                            _lastAutoTargetPlayerId = target.Id;
                        }
                        view = view with { TargetingStatus = _lastTargetStatus };
                    }
                }
            }
        }
        else
        {
            ulong latestSelected = _data.GetSelectedObjectId().GetValueOrDefault();
            if (_restoreTracker.EvaluateRestore(
                    current,
                    _settings,
                    latestSelected,
                    view.Severity,
                    view.AlertPlayerId,
                    _inTown,
                    IsGameForegroundOrActive(),
                    now,
                    IsMemberMutedLocked) is { } candidate)
            {
                TryRestoreTargetLocked(candidate);
                _pendingRestoreTargetId = 0;
                view = view with { TargetingStatus = _lastTargetStatus };
            }
            else if (!_restoreTracker.IsActive)
            {
                _pendingRestoreTargetId = 0;
            }
        }

        _reflexTracker.OnAlertEvaluated(view, now);
        Volatile.Write(ref _view, view);
    }

    private bool TrySelectTargetLocked(
        ulong targetId,
        string targetName,
        int partySlotIndex,
        double now,
        bool bypassCooldown,
        bool recordRestore)
    {
        bool entityInRange = _inRangeEntityIds.Contains(targetId);
        string? partyAction = TargetPolicy.PartyActionForSlot(partySlotIndex);
        HotKeyEventArgs? hotkey = partyAction is not null ? SafeGetKeymapHotkey(partyAction) : null;
        ulong currentSelected = _data.GetSelectedObjectId().GetValueOrDefault();
        double cooldownRemaining = Math.Max(0, _nextAutoAllowedAt - now);

        TargetDecision decision = TargetPolicy.Evaluate(
            targetId,
            targetName,
            partySlotIndex,
            entityInRange,
            hotkey is not null,
            currentSelected,
            _settings.TargetingMethod,
            bypassCooldown,
            cooldownRemaining);

        _lastTargetStatus = decision.Status;
        if (decision.Action == TargetActionKind.None)
            return false;

        bool executed = false;
        if (decision.Action == TargetActionKind.SdkSelectObject)
        {
            _data.SelectObject(decision.TargetId);
            _nextAutoAllowedAt = now + _settings.AutoTargetCooldownSeconds;
            executed = true;
        }
        else if (decision.Action == TargetActionKind.PartyKeybind && hotkey is not null)
        {
            _data.SendKey(hotkey);
            _nextAutoAllowedAt = now + _settings.AutoTargetCooldownSeconds;
            executed = true;
        }

        if (executed && recordRestore)
        {
            var targetMember = _members.FirstOrDefault(m => m.Id == targetId);
            if (targetMember is not null)
            {
                RecordRestoreSwitchLocked(currentSelected, _members, targetMember, now);
            }
        }

        return executed;
    }

    private void TryRestoreTargetLocked(RestoreCandidate candidate)
    {
        ulong currentSelected = _data.GetSelectedObjectId().GetValueOrDefault();
        if (candidate.ExpectedCurrentTargetId != 0 && currentSelected != candidate.ExpectedCurrentTargetId)
        {
            _lastTargetStatus = "Restore skipped (target changed)";
            return;
        }

        bool inRange = candidate.TargetId == _pendingRestoreTargetId
            ? _restoreTargetInRange
            : _inRangeEntityIds.Contains(candidate.TargetId);
        bool deadNonPlayer = candidate.TargetId == _pendingRestoreTargetId && _restoreTargetDeadNonPlayer;

        string? partyAction = TargetPolicy.PartyActionForSlot(candidate.PartySlotIndex);
        HotKeyEventArgs? hotkey = partyAction is not null ? SafeGetKeymapHotkey(partyAction) : null;

        TargetDecision decision = TargetPolicy.EvaluateRestore(
            candidate.TargetId,
            candidate.TargetName,
            candidate.PartySlotIndex,
            inRange,
            deadNonPlayer,
            hotkey is not null,
            currentSelected,
            _settings.TargetingMethod);

        _lastTargetStatus = decision.Status;
        if (decision.Action == TargetActionKind.SdkSelectObject)
        {
            _data.SelectObject(decision.TargetId);
        }
        else if (decision.Action == TargetActionKind.PartyKeybind && hotkey is not null)
        {
            _data.SendKey(hotkey);
        }
    }

    private void RecordRestoreSwitchLocked(
        ulong priorSelected,
        WatchedMemberSnapshot[] current,
        WatchedMemberSnapshot target,
        double now)
    {
        if (priorSelected == 0 || priorSelected == ulong.MaxValue || priorSelected == target.Id)
            return;

        var priorMember = current.FirstOrDefault(m => m.Id == priorSelected);
        string priorName = priorMember?.Name ?? SafeResolveNameSync(priorSelected);
        int priorSlot = priorMember?.PartySlotIndex ?? -1;
        int recoverThreshold = Math.Min(100, _settings.HpThresholdPercent + _settings.RecoveryHysteresisPercent);
        _restoreTracker.RecordSwitch(priorSelected, priorName, priorSlot, target, recoverThreshold, now);
        if (_restoreTracker.IsActive)
        {
            _pendingRestoreTargetId = priorSelected;
        }
    }

    private string SafeResolveNameSync(ulong targetId)
    {
        var member = _members.FirstOrDefault(m => m.Id == targetId);
        if (member is not null && !string.IsNullOrWhiteSpace(member.Name))
            return member.Name;

        try
        {
            string? name = _data.GetCharacterNameFromId(targetId);
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("resolve-name-sync", ex);
        }

        return "";
    }

    private HotKeyEventArgs? SafeGetKeymapHotkey(string action)
    {
        try { return _data.Keymap?.GetHotkey(action); }
        catch (Exception ex)
        {
            LogErrorRateLimited("get-keymap-hotkey", ex);
            return null;
        }
    }

    private void DrainHotkeysLocked(double now, ref string? deferredClipboard, ref string? deferredChat)
    {
        if (_hotkeyCaptureActive)
        {
            while (_hotkeyQueue.TryDequeue(out _)) { }
            _hotkeys.ClearPollState();
            return;
        }

        while (_hotkeyQueue.TryDequeue(out var hk))
        {
            if (!hk.IsDown)
            {
                _hotkeys.ReleaseSdkKey(hk.VirtualKey);
                _hotkeys.UpdatePollKeyState(hk.VirtualKey, false);
                continue;
            }

            if (now - hk.ReceivedAt > 1.0)
                continue;

            _hotkeys.UpdatePollKeyState(hk.VirtualKey, true);
            if (_hotkeys.UpdateSdkKeyState(hk.VirtualKey, true))
                DispatchHotkeyLocked(hk.VirtualKey, hk.Ctrl, hk.Shift, hk.Alt, now, ref deferredClipboard, ref deferredChat);
        }
    }

    private void PollForegroundHotkeysLocked(double now, ref string? deferredClipboard, ref string? deferredChat)
    {
        if (!OperatingSystem.IsWindows())
            return;

        if (_hotkeyCaptureActive)
        {
            _hotkeys.ClearPollState();
            return;
        }

        if (!IsGameForeground() && !(IsWineRuntime && GetForegroundWindow() == IntPtr.Zero))
        {
            _hotkeys.ClearPollState();
            return;
        }

        if (IsKeyDown(VkLWin) || IsKeyDown(VkRWin))
            return;

        bool ctrl = IsKeyDown(VkControl);
        bool shift = IsKeyDown(VkShift);
        bool alt = IsKeyDown(VkMenu);

        Span<int> keys = stackalloc int[8];
        int count = 0;
        AddUniqueKey(keys, ref count, _settings.TogglePluginHotkey.VirtualKey);
        if (_settings.PluginEnabled)
        {
            AddUniqueKey(keys, ref count, _settings.ToggleBannerHotkey.VirtualKey);
            AddUniqueKey(keys, ref count, _settings.FocusTargetHotkey.VirtualKey);
            AddUniqueKey(keys, ref count, _settings.ToggleModeHotkey.VirtualKey);
            AddUniqueKey(keys, ref count, _settings.TargetCriticalHotkey.VirtualKey);
            AddUniqueKey(keys, ref count, _settings.QuickCastCriticalHotkey.VirtualKey);
            AddUniqueKey(keys, ref count, _settings.ResetSavedHotkey.VirtualKey);
            AddUniqueKey(keys, ref count, _settings.CopyScorecardHotkey.VirtualKey);
        }

        for (int i = 0; i < count; i++)
        {
            int vk = keys[i];
            bool down = IsKeyDown(vk);
            if (!down)
                _hotkeys.ReleaseSdkKey(vk);
            if (_hotkeys.UpdatePollKeyState(vk, down))
                DispatchHotkeyLocked(vk, ctrl, shift, alt, now, ref deferredClipboard, ref deferredChat);
        }
    }

    private static void AddUniqueKey(Span<int> keys, ref int count, int vk)
    {
        if (vk <= 0 || vk > 0xFE || HotkeyMatcher.IsModifierKey(vk)) return;
        for (int i = 0; i < count; i++)
            if (keys[i] == vk) return;
        keys[count++] = vk;
    }

    private void DispatchHotkeyLocked(int virtualKey, bool ctrl, bool shift, bool alt, double now, ref string? deferredClipboard, ref string? deferredChat)
    {
        if (_hotkeys.ShouldTrigger(_settings.TogglePluginHotkey, virtualKey, ctrl, shift, alt, now))
        {
            SetPluginEnabledLocked(!_settings.PluginEnabled, now);
            return;
        }

        if (!_settings.PluginEnabled)
            return;

        if (_hotkeys.ShouldTrigger(_settings.ToggleBannerHotkey, virtualKey, ctrl, shift, alt, now))
        {
            ToggleBannerHudLocked(now);
            return;
        }
        if (_hotkeys.ShouldTrigger(_settings.FocusTargetHotkey, virtualKey, ctrl, shift, alt, now))
        {
            FocusCurrentTargetLocked(now);
            return;
        }
        if (_hotkeys.ShouldTrigger(_settings.ToggleModeHotkey, virtualKey, ctrl, shift, alt, now))
        {
            CycleModeLocked(now);
            return;
        }
        if (_hotkeys.ShouldTrigger(_settings.TargetCriticalHotkey, virtualKey, ctrl, shift, alt, now))
        {
            TargetCriticalLocked(now, bypassCooldown: true);
            return;
        }
        if (_hotkeys.ShouldTrigger(_settings.QuickCastCriticalHotkey, virtualKey, ctrl, shift, alt, now))
        {
            WatchedMemberSnapshot? target = ResolveHighestPriorityMemberLocked(now, out List<string>? skippedReasons);
            if (target is not null)
            {
                QuickCastOnMemberLocked(target, now, out _, out string? skipChat);
                if (skippedReasons is { Count: > 0 })
                    deferredChat = "Skipped non-actionable allies: " + string.Join("; ", skippedReasons);
                else if (!string.IsNullOrEmpty(skipChat))
                    deferredChat = skipChat;
            }
            else if (skippedReasons is { Count: > 0 })
            {
                deferredChat = "Quick-Cast skipped: " + string.Join("; ", skippedReasons);
            }
            return;
        }
        if (_hotkeys.ShouldTrigger(_settings.ResetSavedHotkey, virtualKey, ctrl, shift, alt, now))
        {
            ResetPeopleSavedLocked(now);
            return;
        }
        if (_hotkeys.ShouldTrigger(_settings.CopyScorecardHotkey, virtualKey, ctrl, shift, alt, now))
        {
            deferredClipboard = HealerStats.FormatChatScorecard(_settings);
            _state.SetNotice("SCORECARD COPIED", "Paste into DDO chat (/p or /raid)", 2.0, now);
            EvaluateLocked(now);
        }
    }

    private void SetPluginEnabledLocked(bool enabled, double now)
    {
        var updated = _settings.Copy();
        updated.PluginEnabled = enabled;
        CommitSettingsLocked(updated);
        if (!updated.PluginEnabled)
        {
            ResetTransientOnDisableLocked();
        }
        else
        {
            _state.SetNotice("HEALERS HELPER: ON", "Alerts and tracking resumed", 1.8, now);
        }
        EvaluateLocked(now);
    }

    private void ToggleBannerHudLocked(double now)
    {
        var updated = _settings.Copy();
        updated.HudEnabled = !updated.HudEnabled;
        CommitSettingsLocked(updated);
        if (updated.HudEnabled && updated.PluginEnabled)
            _state.SetNotice("CENTER BANNER: ON", "Flashing center alerts enabled", 1.8, now);
        EvaluateLocked(now);
    }

    private void ResetTransientOnDisableLocked()
    {
        _state.Reset();
        _savedTracker.Reset();
        _streakTracker.Reset();
        _reflexTracker.Reset();
        _restoreTracker.Reset();
        ResetRaiseLockoutLocked();
        _pendingRestoreTargetId = 0;
        _nextAutoAllowedAt = 0;
        ClearSelfCast();
        _prevSelfSp = null;
        _lastAutoTargetGen = 0;
        _lastAutoTargetPlayerId = 0;
        _lastSoundGen = 0;
    }

    private bool FocusCurrentTargetLocked(double now)
    {
        ulong selectedId = _data.GetSelectedObjectId().GetValueOrDefault();
        if (selectedId == 0 || selectedId == ulong.MaxValue)
        {
            _state.SetNotice("NO TARGET SELECTED", "Select a player in DDO first", 2.0, now);
            EvaluateLocked(now);
            return false;
        }

        if (!EntityExtensions.IsPlayer(selectedId))
        {
            _state.SetNotice("NOT A PLAYER", "Select a player character in DDO first", 2.0, now);
            EvaluateLocked(now);
            return false;
        }

        string name = SafeResolveNameSync(selectedId);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = $"Player 0x{selectedId:X}";
        }

        var updated = _settings.Copy();
        updated.FocusedPlayerId = selectedId;
        updated.FocusedPlayerName = name;
        updated.Mode = TrackingMode.SinglePlayer;
        CommitSettingsLocked(updated);

        _state.SetNotice($"WATCHING: {name}", "Single-player focus active", 2.0, now);
        EvaluateLocked(now);
        return true;
    }

    private void CycleModeLocked(double now)
    {
        var next = _settings.Mode == TrackingMode.Party
            ? TrackingMode.SinglePlayer
            : TrackingMode.Party;

        var updated = _settings.Copy();
        updated.Mode = next;
        CommitSettingsLocked(updated);

        string primary = next == TrackingMode.Party
            ? "MODE: PARTY"
            : string.IsNullOrWhiteSpace(updated.FocusedPlayerName)
                ? "MODE: SINGLE PLAYER"
                : $"MODE: SINGLE ({updated.FocusedPlayerName})";
        string secondary = next == TrackingMode.Party
            ? "Watching self and party/raid"
            : string.IsNullOrWhiteSpace(updated.FocusedPlayerName)
                ? "Select a player and press Focus"
                : "Single-player focus active";

        _state.SetNotice(primary, secondary, 2.0, now);
        EvaluateLocked(now);
    }

    private WatchedMemberSnapshot? ResolveHighestPriorityMemberLocked(double now) =>
        ResolveHighestPriorityMemberLocked(now, out _);

    private WatchedMemberSnapshot? ResolveHighestPriorityMemberLocked(double now, out List<string>? skippedReasons)
    {
        skippedReasons = null;
        WatchedMemberSnapshot[] current = _members;
        AlertBannerView view = _state.Evaluate(current, _settings, now, targetingStatus: _lastTargetStatus, inTown: _inTown, isMuted: IsMemberMutedLocked, isHealCompatible: CanHealMemberLocked);
        var watched = HealerState.FilterWatched(current, _settings, IsMemberMutedLocked);

        bool IsEligible(WatchedMemberSnapshot m) =>
            m.Connected
            && m.Id != 0
            && !m.IsOutOfRange
            && CanHealMemberLocked(m)
            && !(m.IsTrulyDead && _raiseLockout.IsLockedOut(m.Id, now));

        for (int i = 0; i < watched.Count; i++)
        {
            var m = watched[i];
            if (!m.Connected || m.Id == 0 || IsEligible(m))
                continue;

            bool needsAttention = m.IsTrulyDead
                || m.IsIncapacitated
                || (m.MaxHitPoints > 0 && m.EffectivePercent(_settings.IncludeTempHpInThreshold) <= _settings.HpThresholdPercent);
            if (needsAttention && DescribeSkipReasonLocked(m, now) is { } reason)
            {
                skippedReasons ??= new List<string>(4);
                skippedReasons.Add(reason);
            }
        }

        WatchedMemberSnapshot? target = null;
        if (view.AlertPlayerId is { } alertId)
            target = watched.FirstOrDefault(m => m.Id == alertId && IsEligible(m));

        bool useTempHp = _settings.IncludeTempHpInThreshold;
        int threshold = _settings.HpThresholdPercent;

        int PriorityRank(WatchedMemberSnapshot m)
        {
            if (m.IsIncapacitated) return 0;
            if (!m.IsTrulyDead && m.MaxHitPoints > 0 && m.EffectivePercent(useTempHp) <= threshold) return 1;
            if (m.IsTrulyDead) return 2;
            return 3;
        }

        target ??= watched
            .Where(IsEligible)
            .OrderBy(PriorityRank)
            .ThenBy(m => m.EffectivePercent(useTempHp))
            .ThenBy(m => m.PartySlotIndex)
            .ThenBy(m => m.Id)
            .FirstOrDefault();

        if (target is null && skippedReasons is null)
        {
            for (int i = 0; i < watched.Count; i++)
            {
                var m = watched[i];
                if (!m.Connected || m.Id == 0 || IsEligible(m))
                    continue;
                if (DescribeSkipReasonLocked(m, now) is { } reason)
                {
                    skippedReasons ??= new List<string>(4);
                    skippedReasons.Add(reason);
                }
            }
        }

        return target;
    }

    private bool TargetCriticalLocked(double now, bool bypassCooldown)
    {
        WatchedMemberSnapshot? target = ResolveHighestPriorityMemberLocked(now, out List<string>? skippedReasons);
        if (target is null)
        {
            string detail = skippedReasons is { Count: > 0 }
                ? string.Join("; ", skippedReasons)
                : "No actionable party or focused player";
            _lastTargetStatus = detail;
            _state.SetNotice("NO WATCHED TARGET", detail, 2.0, now);
            EvaluateLocked(now);
            return false;
        }

        bool selected = TrySelectTargetLocked(
            target.Id,
            target.Name,
            target.PartySlotIndex,
            now,
            bypassCooldown,
            recordRestore: _settings.RestorePreviousTargetAfterHeal);
        if (selected)
            _lastAutoTargetPlayerId = target.Id;

        if (bypassCooldown)
            _state.SetNotice(selected ? $"TARGETED: {target.Name}" : "TARGET FAILED", _lastTargetStatus, 1.5, now);

        EvaluateLocked(now);
        return selected;
    }

    private void CheckReflexSelfCastLocked()
    {
        if (!_settings.PluginEnabled || _settings.Mode == TrackingMode.Off)
            return;

        double lastCast = ReadLastSelfCast();
        if (!double.IsFinite(lastCast))
            return;

        var copy = _settings.Copy();
        if (_reflexTracker.TryRecordSelfCast(lastCast, copy).HasValue)
            CommitSettingsLocked(copy);
    }

    private bool IsPlayerMutedLocked(ulong id, string? name)
    {
        if (id != 0 && _mutedIds.Contains(id)) return true;
        if (!string.IsNullOrWhiteSpace(name) && _mutedNames.Contains(name.Trim())) return true;
        return false;
    }

    private bool IsMemberMutedLocked(WatchedMemberSnapshot member) =>
        member is not null && IsPlayerMutedLocked(member.Id, member.Name);

    private void RefreshGameWindowAndPidLocked()
    {
        IntPtr latestWindow = SafeGetGameWindowHandle(_data);
        if (latestWindow != IntPtr.Zero && latestWindow != Volatile.Read(ref _gameWindow))
        {
            Volatile.Write(ref _gameWindow, latestWindow);
            int resolved = ResolveGamePid(_data, latestWindow);
            if (resolved != 0) _gamePid = resolved;
        }
        else if (_gamePid == 0)
        {
            _gamePid = ResolveGamePid(_data, Volatile.Read(ref _gameWindow));
        }
    }

    private bool IsGameForeground()
    {
        if (!OperatingSystem.IsWindows())
            return true;

        IntPtr gw = Volatile.Read(ref _gameWindow);
        int gpid = _gamePid;
        if (gw == IntPtr.Zero && gpid == 0) return false;
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (gw != IntPtr.Zero && fg == gw) return true;
        _ = GetWindowThreadProcessId(fg, out uint pid);
        return pid != 0 && gpid != 0 && pid == (uint)gpid;
    }

    private bool IsGameForegroundOrActive()
    {
        if (!OperatingSystem.IsWindows())
            return true;
        if (Volatile.Read(ref _gameWindow) == IntPtr.Zero && _gamePid == 0)
            return true;
        if (IsGameForeground())
            return true;
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return IsWineRuntime;
        _ = GetWindowThreadProcessId(fg, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    internal static bool DetectWineRuntime()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINELOADERNOEXEC"))
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX"))
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH"))
                || File.Exists(@"Z:\etc\os-release");
        }
        catch
        {
            return false;
        }
    }

    private IntPtr SafeGetGameWindowHandle(IDdoGameDataProvider data)
    {
        try { return data.GetGameWindowHandle(); }
        catch (Exception ex)
        {
            LogErrorRateLimited("game-window-handle", ex);
            return IntPtr.Zero;
        }
    }

    private int ResolveGamePid(IDdoGameDataProvider data, IntPtr gameWindow)
    {
        try
        {
            if (data.GameProcess is { HasExited: false } proc)
                return proc.Id;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("game-process-pid", ex);
        }

        if (OperatingSystem.IsWindows() && gameWindow != IntPtr.Zero)
        {
            _ = GetWindowThreadProcessId(gameWindow, out uint pid);
            if (pid != 0 && pid <= int.MaxValue) return (int)pid;
        }
        return 0;
    }

    private void PlayAlertBeep()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { _ = MessageBeep(MbIconExclamation); }
        catch (Exception ex)
        {
            LogErrorRateLimited("alert-beep", ex);
        }
    }

    private static bool IsKeyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private void LogErrorRateLimited(string category, Exception ex)
    {
        if (string.IsNullOrWhiteSpace(category) || ex is null)
            return;

        double now = Now;
        long nowBits = BitConverter.DoubleToInt64Bits(now);

        if (_errorLogTimestamps.TryGetValue(category, out long lastBits))
        {
            double last = BitConverter.Int64BitsToDouble(lastBits);
            if ((now - last) < ErrorLogCooldownSeconds)
                return;
            _errorLogTimestamps[category] = nowBits;
        }
        else
        {
            if (_errorLogTimestamps.Count >= MaxErrorCooldownEntries)
                _errorLogTimestamps.Clear();
            _errorLogTimestamps[category] = nowBits;
        }

        Log($"[WARN:{category}] {ex.GetType().Name}: {ex.Message}");
    }

    private void Log(string message)
    {
        lock (_logLock)
        {
            try
            {
                string path = Path.Combine(Folder, "healers-helper.log");
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
                    File.Move(path, path + ".previous", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch
            {
                // Avoid recursive logging failures.
            }
        }
    }

    public void Dispose()
    {
        bool shouldFlush = false;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            shouldFlush = true;
            _pluginEnabledFlag = false;
            _hotkeyCaptureActive = false;
            Interlocked.Exchange(ref _pendingUiClipboardText, null);
            _timer.Dispose();
            _saveTimer.Dispose();
            try
            {
                _events.OnChatCommand?.RemoveHandler("hh");
                _events.OnChatCommand?.RemoveHandler("healershelper");
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("remove-chat-handler", ex);
            }

            while (_hotkeyQueue.TryDequeue(out _)) { }
            _state.Reset();
            _savedTracker.Reset();
            _streakTracker.Reset();
            _reflexTracker.Reset();
            _restoreTracker.Reset();
            ResetRaiseLockoutLocked();
            _cooldownTracker.Reset();
            Volatile.Write(ref _quickCastReadiness, QuickCastReadinessSnapshot.Empty);
            ResetCharacterSessionAbilityState();
            _hotkeys.Reset();
            _partyConnected.Clear();
            _mutedIds.Clear();
            _mutedNames.Clear();
            PublishMuteSnapshotLocked();
            _confirmedDeadIds.Clear();
            _cachedIncapBonus.Clear();
            _pendingRestoreTargetId = 0;
            _lastAutoTargetPlayerId = 0;
            Volatile.Write(ref _members, Array.Empty<WatchedMemberSnapshot>());
            Volatile.Write(ref _view, new AlertBannerView(
                BannerSeverity.None,
                _settings.Mode,
                "",
                "",
                0,
                null,
                "",
                null,
                _view.AlertGeneration,
                "Stopped",
                "",
                _settings.PluginEnabled,
                _settings.PeopleSaved));
        }

        if (shouldFlush)
        {
            FlushPendingSave();
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint uType);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);
}
