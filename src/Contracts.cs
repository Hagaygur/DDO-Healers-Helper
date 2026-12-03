using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace VoK.HealersHelper;

public enum TrackingMode
{
    Party = 0,
    SinglePlayer = 1,
    Off = 2
}

public enum TargetMethod
{
    Off = 0,
    Auto = 1,
    SdkSelectOnly = 2,
    PartyKeyOnly = 3
}

public enum BannerSeverity
{
    None = 0,
    Notice = 1,
    LowHp = 2,
    CriticalDown = 3
}

public sealed record HotkeyBinding(int VirtualKey, bool Ctrl, bool Shift, bool Alt)
{
    public static readonly HotkeyBinding Empty = new(0, false, false, false);

    public bool IsEmpty => VirtualKey <= 0;

    public string Format()
    {
        if (IsEmpty) return "None";
        var parts = new List<string>(4);
        if (Ctrl) parts.Add("Ctrl");
        if (Shift) parts.Add("Shift");
        if (Alt) parts.Add("Alt");
        parts.Add(FormatVirtualKey(VirtualKey));
        return string.Join("+", parts);
    }

    private static string FormatVirtualKey(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (vk is >= 0x60 and <= 0x69) return $"Num{vk - 0x60}";
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => string.Create(CultureInfo.InvariantCulture, $"VK_0x{vk:X2}")
        };
    }
}

public enum HealChannel
{
    Auto = 0,
    Positive = 1,
    Negative = 2,
    Repair = 3,
    Universal = 4
}

[Flags]
public enum MetamagicFlags : ushort
{
    None = 0x0000,
    Extend = 0x0001,
    Empower = 0x0002,
    EmpowerHeal = 0x0004,
    Maximize = 0x0008,
    Quicken = 0x0010,
    Enlarge = 0x0080,
    Intensify = 0x0100,
    Accelerate = 0x0800,
    KnownSupportedMask = Extend | Empower | EmpowerHeal | Maximize | Quicken | Enlarge | Intensify | Accelerate,
    DefaultHealingMask = Quicken | EmpowerHeal | Maximize | Empower | Enlarge | Accelerate
}

internal readonly record struct MetamagicDescriptor(
    MetamagicFlags Flag,
    string DisplayName,
    string ShortCode,
    uint AcquisitionPropertyId);

internal static class MetamagicCatalog
{
    public const uint MetamagicAcquisitionArrayPropertyId = 0x10001856u;

    public static readonly MetamagicDescriptor[] All =
    [
        new(MetamagicFlags.Quicken, "Quicken", "Qck", 0x1000203Eu),
        new(MetamagicFlags.EmpowerHeal, "Empower Healing", "EmpH", 0x100022E8u),
        new(MetamagicFlags.Maximize, "Maximize", "Max", 0x10002043u),
        new(MetamagicFlags.Empower, "Empower", "Emp", 0x10002046u),
        new(MetamagicFlags.Intensify, "Intensify", "Int", 0x1000A7ACu),
        new(MetamagicFlags.Enlarge, "Enlarge", "Enl", 0x10002049u),
        new(MetamagicFlags.Extend, "Extend", "Ext", 0x1000203Du),
        new(MetamagicFlags.Accelerate, "Accelerate", "Acc", 0x1000BED2u)
    ];

    public static ushort SupportedMaskFor(ushort allowedMask)
    {
        ushort filtered = (ushort)(allowedMask & (ushort)MetamagicFlags.KnownSupportedMask);
        return filtered != 0 ? filtered : (ushort)MetamagicFlags.DefaultHealingMask;
    }

    public static string FormatShortSummary(ushort onMask, ushort offMask)
    {
        if (onMask == 0 && offMask == 0)
            return "MM";

        var parts = new List<string>(4);
        for (int i = 0; i < All.Length; i++)
        {
            ushort bit = (ushort)All[i].Flag;
            if ((onMask & bit) != 0)
                parts.Add("+" + All[i].ShortCode);
            else if ((offMask & bit) != 0)
                parts.Add("-" + All[i].ShortCode);
        }
        return parts.Count > 0 ? string.Join(",", parts) : "MM";
    }
}

public sealed record QuickCastEntry(
    int Hotbar,
    int Slot,
    uint ActionDid,
    string Name = "",
    double CooldownSeconds = 0.0,
    bool Enabled = true)
{
    public ushort MetamagicsOn { get; init; }
    public ushort MetamagicsOff { get; init; }
    public HealChannel Channel { get; init; } = HealChannel.Auto;
    public bool SelfOnly { get; init; } = false;

    public bool IsHotbar => Hotbar is >= 1 and <= 20 && Slot is >= 1 and <= 10;
    public bool IsDirectAction => !IsHotbar && ActionDid > 0;
    public bool IsConfigured => IsHotbar || IsDirectAction;

    public QuickCastEntry Normalize()
    {
        int hb = Math.Clamp(Hotbar, 0, 20);
        int sl = hb > 0 ? Math.Clamp(Slot, 1, 10) : Math.Clamp(Slot, 0, 10);
        double cd = double.IsFinite(CooldownSeconds)
            ? Math.Clamp(Math.Round(CooldownSeconds, 2), 0.0, 600.0)
            : 0.0;
        string cleanName = (Name ?? "").Trim();
        if (cleanName.Length > 80)
            cleanName = cleanName[..80];
        ushort cleanOn = (ushort)(MetamagicsOn & (ushort)MetamagicFlags.KnownSupportedMask);
        ushort cleanOff = (ushort)(MetamagicsOff & (ushort)MetamagicFlags.KnownSupportedMask & ~cleanOn);
        HealChannel cleanChannel = Enum.IsDefined(Channel) ? Channel : HealChannel.Auto;
        return new QuickCastEntry(hb, sl, ActionDid, cleanName, cd, Enabled)
        {
            MetamagicsOn = cleanOn,
            MetamagicsOff = cleanOff,
            Channel = cleanChannel,
            SelfOnly = SelfOnly
        };
    }

    public string FormatLabel()
    {
        if (IsHotbar)
        {
            return string.IsNullOrWhiteSpace(Name)
                ? string.Create(CultureInfo.InvariantCulture, $"Bar {Hotbar} Slot {Slot}")
                : string.Create(CultureInfo.InvariantCulture, $"{Name} (B{Hotbar}S{Slot})");
        }

        if (ActionDid > 0)
        {
            return string.IsNullOrWhiteSpace(Name)
                ? string.Create(CultureInfo.InvariantCulture, $"Action 0x{ActionDid:X}")
                : Name;
        }

        return string.IsNullOrWhiteSpace(Name) ? "Unconfigured" : Name;
    }
}

internal enum QuickCastReadinessState
{
    Ready = 0,
    OnCooldown = 1,
    NoCharges = 2,
    LowSp = 3,
    Disabled = 4,
    Unconfigured = 5
}

internal readonly record struct QuickCastReadiness(
    QuickCastReadinessState State,
    double CooldownRemainingSeconds = 0.0,
    int? RemainingCharges = null,
    int? RequiredSp = null)
{
    public bool IsReady => State == QuickCastReadinessState.Ready;

    public string FormatBadge() => State switch
    {
        QuickCastReadinessState.Ready => RemainingCharges is int chg
            ? string.Create(CultureInfo.InvariantCulture, $"READY ({chg})")
            : "READY",
        QuickCastReadinessState.OnCooldown => string.Create(CultureInfo.InvariantCulture, $"CD {CooldownRemainingSeconds:0.0}s"),
        QuickCastReadinessState.NoCharges => "0 CHG",
        QuickCastReadinessState.LowSp => "LOW SP",
        QuickCastReadinessState.Disabled => "OFF",
        _ => "UNSET"
    };
}

internal sealed record ResolvedActionMetadata(
    uint InputDid,
    uint ResolvedActionDid,
    string Name,
    uint[] CooldownTimerPropIds,
    uint? RequiredNonZeroPropId,
    double BaseCooldownSeconds,
    int SpCost,
    bool IsActive,
    bool IsToggle,
    bool IsHarmful)
{
    public bool IsHealingOrRaiseRelevant { get; init; }
    public bool RequiresEquipBeforeUse { get; init; }
    public ushort AllowedMetamagicMask { get; init; }
    public bool CanBeAppliedToTheDead { get; init; }
}

internal static class HealerAbilityClassifier
{
    private static readonly string[] SubstringKeywords =
    [
        "cure",
        "heal",
        "cocoon",
        "renewal",
        "repair",
        "reconstruct",
        "inflict",
        "negative energy",
        "death aura",
        "raise",
        "resurrect",
        "panacea",
        "wounds",
        "pillar",
        "admixture",
        "wholeness",
        "scroll of",
        "spring to summer",
        "unyielding sovereignty",
        "positive energy",
        "primal scream",
        "potion",
        "elixir",
        "oil of",
        "second wind",
        "shining through",
        "blood tribute",
        "eternal flask"
    ];

    private static readonly string[] WordKeywords =
    [
        "harm",
        "hands",
        "blood"
    ];

    public static bool IsHealingOrRaiseRelevant(string? name, bool canBeAppliedToTheDead)
    {
        if (canBeAppliedToTheDead)
            return true;

        if (string.IsNullOrWhiteSpace(name))
            return false;

        string lower = name.Trim().ToLowerInvariant();
        for (int i = 0; i < SubstringKeywords.Length; i++)
        {
            if (lower.Contains(SubstringKeywords[i], StringComparison.Ordinal))
                return true;
        }

        for (int i = 0; i < WordKeywords.Length; i++)
        {
            if (ContainsWholeWord(lower, WordKeywords[i]))
                return true;
        }

        return false;
    }

    public static HealChannel InferAutoHealChannel(string? abilityName)
    {
        if (string.IsNullOrWhiteSpace(abilityName))
            return HealChannel.Positive;

        string lower = abilityName.Trim().ToLowerInvariant();
        if (lower.Contains("reconstruct", StringComparison.Ordinal)
            || lower.Contains("repair systems", StringComparison.Ordinal)
            || lower.Contains("curative admixture: repair", StringComparison.Ordinal)
            || ContainsWholeWord(lower, "repair")
            || lower.StartsWith("repair ", StringComparison.Ordinal))
        {
            return HealChannel.Repair;
        }

        if (lower.Contains("curative admixture: inflict", StringComparison.Ordinal)
            || lower.Contains("inflict", StringComparison.Ordinal)
            || lower.Contains("negative energy", StringComparison.Ordinal)
            || lower.Contains("death aura", StringComparison.Ordinal)
            || ContainsWholeWord(lower, "harm"))
        {
            return HealChannel.Negative;
        }

        return HealChannel.Positive;
    }

    public static HealChannel ResolveEffectiveChannel(QuickCastEntry entry, string? resolvedName = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Channel != HealChannel.Auto && Enum.IsDefined(entry.Channel))
            return entry.Channel;

        string? lookupName = !string.IsNullOrWhiteSpace(entry.Name) ? entry.Name : resolvedName;
        return InferAutoHealChannel(lookupName);
    }

    public static bool CanMemberReceiveChannel(WatchedMemberSnapshot member, HealChannel effectiveChannel)
    {
        ArgumentNullException.ThrowIfNull(member);
        return effectiveChannel switch
        {
            HealChannel.Positive => !member.IsHealBlocked
                && !LifeStatusEvaluator.IsPositiveHealBlocked(member.PositiveHealingMultiplier),
            HealChannel.Negative => member.NegativeHealingMultiplier is float neg
                && float.IsFinite(neg)
                && neg > LifeStatusEvaluator.HealBlockMultiplierThreshold,
            HealChannel.Repair => member.IsConstructRepairable,
            HealChannel.Universal => true,
            _ => !member.IsHealBlocked
                && !LifeStatusEvaluator.IsPositiveHealBlocked(member.PositiveHealingMultiplier)
        };
    }

    public static bool InferDefaultSelfOnly(string? abilityName)
    {
        if (string.IsNullOrWhiteSpace(abilityName))
            return false;

        string lower = abilityName.Trim().ToLowerInvariant();
        if (lower.Contains("primal scream", StringComparison.Ordinal)
            || lower.Contains("second wind", StringComparison.Ordinal)
            || lower.Contains("blood tribute", StringComparison.Ordinal)
            || lower.Contains("shining through", StringComparison.Ordinal)
            || lower.Contains("wholeness of body", StringComparison.Ordinal)
            || lower.Contains("wholeness of spirit", StringComparison.Ordinal)
            || lower.Contains("eternal flask", StringComparison.Ordinal)
            || lower.Contains("oil of ", StringComparison.Ordinal)
            || lower.StartsWith("drink ", StringComparison.Ordinal)
            || ContainsWholeWord(lower, "potion")
            || ContainsWholeWord(lower, "elixir"))
        {
            return true;
        }

        return false;
    }

    public static bool CanEntryTargetMember(
        QuickCastEntry entry,
        WatchedMemberSnapshot member,
        ulong? selfCharacterId = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(member);

        if (!entry.SelfOnly)
            return true;

        return member.IsSelf
            || (selfCharacterId is > 0 and < ulong.MaxValue && member.Id == selfCharacterId.Value);
    }

    public static bool HasOnlySelfOnlyHeals(
        WatchedMemberSnapshot member,
        QuickCastEntry[]? healChain,
        ulong? selfCharacterId = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (healChain is null || healChain.Length == 0)
            return false;

        bool anyEnabled = false;
        for (int i = 0; i < healChain.Length; i++)
        {
            var entry = healChain[i];
            if (entry is null || !entry.Enabled || !entry.IsConfigured)
                continue;
            anyEnabled = true;
            if (CanEntryTargetMember(entry, member, selfCharacterId))
                return false;
        }

        return anyEnabled;
    }

    public static bool HasCompatibleHealEntry(
        WatchedMemberSnapshot member,
        QuickCastEntry[]? healChain,
        Func<QuickCastEntry, string?>? nameResolver = null,
        ulong? selfCharacterId = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (healChain is null || healChain.Length == 0)
            return CanMemberReceiveChannel(member, HealChannel.Positive);

        bool anyEnabled = false;
        for (int i = 0; i < healChain.Length; i++)
        {
            var entry = healChain[i];
            if (entry is null || !entry.Enabled || !entry.IsConfigured)
                continue;
            anyEnabled = true;
            if (!CanEntryTargetMember(entry, member, selfCharacterId))
                continue;
            HealChannel effective = ResolveEffectiveChannel(entry, nameResolver?.Invoke(entry));
            if (CanMemberReceiveChannel(member, effective))
                return true;
        }

        return !anyEnabled && CanMemberReceiveChannel(member, HealChannel.Positive);
    }

    public static string FormatChannelTag(HealChannel channel) => channel switch
    {
        HealChannel.Auto => "Auto",
        HealChannel.Positive => "Pos",
        HealChannel.Negative => "Neg",
        HealChannel.Repair => "Rep",
        HealChannel.Universal => "All",
        _ => "Auto"
    };

    public static string DescribeIncompatibility(WatchedMemberSnapshot member, HealChannel effectiveChannel) =>
        effectiveChannel switch
        {
            HealChannel.Positive => member.IsUndeadForm ? "target undead (positive blocked)" : "target heal-blocked",
            HealChannel.Negative => member.IsUndeadForm ? "negative heal blocked" : "target living",
            HealChannel.Repair => "target non-construct",
            _ => "incompatible"
        };

    private static bool ContainsWholeWord(string lowerText, string word)
    {
        int idx = 0;
        while ((idx = lowerText.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
        {
            bool leftOk = idx == 0 || !char.IsLetterOrDigit(lowerText[idx - 1]);
            int after = idx + word.Length;
            bool rightOk = after >= lowerText.Length || !char.IsLetterOrDigit(lowerText[after]);
            if (leftOk && rightOk)
                return true;
            idx += word.Length;
        }
        return false;
    }
}

// Pure portable cooldown, charge, and SP readiness tracker shared by DH 5 engine & unit tests.
internal sealed class QuickCastCooldownTracker
{
    private const double ServerCooldownEpsilonSeconds = 0.05;
    private const double MaxServerProjectionSeconds = 5.0;

    private readonly Dictionary<(int Bar1, int Slot1), double> _localHotbarUntil = new();
    private readonly Dictionary<uint, double> _localActionUntil = new();
    private readonly Dictionary<uint, double> _serverTimerExpiry = new();
    private readonly Dictionary<uint, int> _chargeValues = new();
    private readonly Dictionary<(int Bar1, int Slot1), int> _hotbarItemCharges = new();
    private readonly HashSet<uint> _everPositiveChargeProps = new();

    private double _lastServerTimestamp;
    private double _lastServerSampleMono;

    public void RecordLocalUse(int hotbar1, int slot1, uint actionDid, double cooldownSeconds, double now)
    {
        if (!double.IsFinite(cooldownSeconds) || cooldownSeconds <= 0.0 || !double.IsFinite(now))
            return;

        double clampedCd = Math.Clamp(cooldownSeconds, 0.05, 600.0);
        double until = now + clampedCd;

        if (hotbar1 is >= 1 and <= 20 && slot1 is >= 1 and <= 10)
        {
            var key = (hotbar1, slot1);
            if (!_localHotbarUntil.TryGetValue(key, out double existing) || until > existing)
                _localHotbarUntil[key] = until;
        }

        if (actionDid > 0)
        {
            if (!_localActionUntil.TryGetValue(actionDid, out double existing) || until > existing)
                _localActionUntil[actionDid] = until;
        }
    }

    public void UpdateServerSnapshot(
        double serverTimestamp,
        IReadOnlyDictionary<uint, double>? timerExpiries,
        IReadOnlyDictionary<uint, int?>? chargeObservations,
        bool hydrationSucceeded,
        double now,
        IReadOnlyDictionary<(int Bar1, int Slot1), int?>? hotbarItemCharges = null)
    {
        if (double.IsFinite(serverTimestamp) && serverTimestamp > 0.0)
        {
            _lastServerTimestamp = serverTimestamp;
            _lastServerSampleMono = double.IsFinite(now) ? now : 0.0;
        }

        if (timerExpiries is not null)
        {
            foreach (var kv in timerExpiries)
            {
                if (kv.Key == 0) continue;
                if (double.IsFinite(kv.Value) && kv.Value > 0.0)
                    _serverTimerExpiry[kv.Key] = kv.Value;
                else
                    _serverTimerExpiry.Remove(kv.Key);
            }
        }

        if (chargeObservations is not null)
        {
            foreach (var kv in chargeObservations)
            {
                if (kv.Key == 0) continue;
                if (kv.Value is int count)
                {
                    _chargeValues[kv.Key] = count;
                    if (count > 0)
                        _everPositiveChargeProps.Add(kv.Key);
                }
                else if (hydrationSucceeded && _everPositiveChargeProps.Contains(kv.Key))
                {
                    _chargeValues[kv.Key] = 0;
                }
            }
        }

        if (hotbarItemCharges is not null)
        {
            _hotbarItemCharges.Clear();
            foreach (var kv in hotbarItemCharges)
            {
                if (kv.Key.Bar1 is >= 1 and <= 20 && kv.Key.Slot1 is >= 1 and <= 10 && kv.Value is int itemCount)
                {
                    _hotbarItemCharges[kv.Key] = itemCount;
                }
            }
        }
    }

    public QuickCastReadiness Evaluate(
        QuickCastEntry entry,
        ResolvedActionMetadata? meta,
        int? currentSelfSp,
        double now)
    {
        if (entry is null || !entry.IsConfigured)
            return new QuickCastReadiness(QuickCastReadinessState.Unconfigured);

        if (!entry.Enabled)
            return new QuickCastReadiness(QuickCastReadinessState.Disabled);

        double remainingCd = 0.0;
        if (double.IsFinite(now))
        {
            if (entry.IsHotbar
                && _localHotbarUntil.TryGetValue((entry.Hotbar, entry.Slot), out double hbUntil)
                && hbUntil > now)
            {
                remainingCd = Math.Max(remainingCd, hbUntil - now);
            }

            uint effectiveActionDid = (entry.IsHotbar && meta is { InputDid: > 0 })
                ? meta.InputDid
                : entry.ActionDid;

            if (effectiveActionDid > 0
                && _localActionUntil.TryGetValue(effectiveActionDid, out double actUntil)
                && actUntil > now)
            {
                remainingCd = Math.Max(remainingCd, actUntil - now);
            }

            if (meta is { ResolvedActionDid: > 0 }
                && meta.ResolvedActionDid != effectiveActionDid
                && _localActionUntil.TryGetValue(meta.ResolvedActionDid, out double resUntil)
                && resUntil > now)
            {
                remainingCd = Math.Max(remainingCd, resUntil - now);
            }

            if (meta?.CooldownTimerPropIds is { Length: > 0 } timerIds && _lastServerTimestamp > 0.0)
            {
                double elapsedSinceSample = now > _lastServerSampleMono
                    ? Math.Min(now - _lastServerSampleMono, MaxServerProjectionSeconds)
                    : 0.0;
                double serverNow = _lastServerTimestamp + elapsedSinceSample;

                for (int i = 0; i < timerIds.Length; i++)
                {
                    uint tid = timerIds[i];
                    if (tid != 0 && _serverTimerExpiry.TryGetValue(tid, out double expiry) && expiry > serverNow + ServerCooldownEpsilonSeconds)
                    {
                        remainingCd = Math.Max(remainingCd, expiry - serverNow);
                    }
                }
            }
        }

        int? observedCharges = null;
        if (meta?.RequiredNonZeroPropId is uint chargePropId && chargePropId != 0
            && _chargeValues.TryGetValue(chargePropId, out int chg))
        {
            observedCharges = chg;
            if (chg <= 0)
            {
                return new QuickCastReadiness(
                    QuickCastReadinessState.NoCharges,
                    remainingCd > ServerCooldownEpsilonSeconds ? remainingCd : 0.0,
                    0,
                    meta.SpCost > 0 ? meta.SpCost : null);
            }
        }

        if (entry.IsHotbar && _hotbarItemCharges.TryGetValue((entry.Hotbar, entry.Slot), out int itemCharges))
        {
            observedCharges = observedCharges.HasValue ? Math.Min(observedCharges.Value, itemCharges) : itemCharges;
            if (itemCharges <= 0)
            {
                return new QuickCastReadiness(
                    QuickCastReadinessState.NoCharges,
                    remainingCd > ServerCooldownEpsilonSeconds ? remainingCd : 0.0,
                    0,
                    meta is { SpCost: > 0 } ? meta.SpCost : null);
            }
        }

        if (remainingCd > ServerCooldownEpsilonSeconds)
        {
            return new QuickCastReadiness(
                QuickCastReadinessState.OnCooldown,
                remainingCd,
                observedCharges,
                meta is { SpCost: > 0 } ? meta.SpCost : null);
        }

        if (meta is { SpCost: > 0 } && currentSelfSp is int sp && sp < meta.SpCost)
        {
            return new QuickCastReadiness(
                QuickCastReadinessState.LowSp,
                0.0,
                observedCharges,
                meta.SpCost);
        }

        return new QuickCastReadiness(
            QuickCastReadinessState.Ready,
            0.0,
            observedCharges,
            meta is { SpCost: > 0 } ? meta.SpCost : null);
    }

    public void PruneExpiredLocal(double now)
    {
        if (!double.IsFinite(now))
            return;

        if (_localHotbarUntil.Count > 0)
        {
            List<(int, int)>? stale = null;
            foreach (var kv in _localHotbarUntil)
            {
                if (now >= kv.Value)
                {
                    stale ??= new List<(int, int)>();
                    stale.Add(kv.Key);
                }
            }
            if (stale is not null)
            {
                for (int i = 0; i < stale.Count; i++)
                    _localHotbarUntil.Remove(stale[i]);
            }
        }

        if (_localActionUntil.Count > 0)
        {
            List<uint>? stale = null;
            foreach (var kv in _localActionUntil)
            {
                if (now >= kv.Value)
                {
                    stale ??= new List<uint>();
                    stale.Add(kv.Key);
                }
            }
            if (stale is not null)
            {
                for (int i = 0; i < stale.Count; i++)
                    _localActionUntil.Remove(stale[i]);
            }
        }
    }

    public void ClearHotbarSlot(int bar1, int slot1)
    {
        if (bar1 is < 1 or > 20 || slot1 is < 1 or > 10)
            return;
        var key = (bar1, slot1);
        _hotbarItemCharges.Remove(key);
        _localHotbarUntil.Remove(key);
    }

    public void Reset()
    {
        _localHotbarUntil.Clear();
        _localActionUntil.Clear();
        _serverTimerExpiry.Clear();
        _chargeValues.Clear();
        _hotbarItemCharges.Clear();
        _everPositiveChargeProps.Clear();
        _lastServerTimestamp = 0.0;
        _lastServerSampleMono = 0.0;
    }
}

internal sealed record WatchedMemberSnapshot(
    ulong Id,
    string Name,
    int HitPoints,
    int MaxHitPoints,
    int PartySlotIndex,
    bool Connected,
    bool IsDeadOrDown,
    bool IsTrulyDead = false,
    int TempHitPoints = 0,
    int SpellPoints = 0,
    int MaxSpellPoints = 0,
    bool IsHealBlocked = false,
    bool IsRaiseWarded = false,
    double? DistanceMeters = null,
    bool IsOutOfRange = false,
    float? PositiveHealingMultiplier = null,
    float? NegativeHealingMultiplier = null,
    float? RepairHealingMultiplier = null,
    bool IsRaiseLockedOut = false)
{
    public bool? ExplicitUndeadForm { get; init; }
    public float? BasePositiveHealingMultiplier { get; init; }
    public int? PositiveHealingAmp { get; init; }
    public int? NegativeHealingAmp { get; init; }
    public int? RepairHealingAmp { get; init; }

    public bool IsSelf => PartySlotIndex == 0;

    public double Percent => MaxHitPoints > 0
        ? Math.Clamp(HitPoints * 100.0 / MaxHitPoints, -999, 100)
        : 100;

    public bool IsIncapacitated => (IsDeadOrDown || (MaxHitPoints > 0 && HitPoints <= 0)) && !IsTrulyDead;

    public bool IsUndeadForm =>
        ExplicitUndeadForm
        ?? ((IsHealBlocked || LifeStatusEvaluator.IsPositiveHealBlocked(PositiveHealingMultiplier))
            && NegativeHealingMultiplier is float neg
            && float.IsFinite(neg)
            && neg > LifeStatusEvaluator.HealBlockMultiplierThreshold);

    public bool IsConstructRepairable =>
        RepairHealingMultiplier is float rep
        && float.IsFinite(rep)
        && rep > LifeStatusEvaluator.HealBlockMultiplierThreshold;

    public bool IsActionableTarget =>
        Connected && !IsOutOfRange && (IsTrulyDead ? (!IsRaiseWarded && !IsRaiseLockedOut) : !IsHealBlocked);

    public double EffectivePercent(bool includeTempHp)
    {
        if (!includeTempHp || TempHitPoints <= 0 || HitPoints <= 0 || IsDeadOrDown || MaxHitPoints <= 0)
            return Percent;

        return Math.Clamp(((long)HitPoints + TempHitPoints) * 100.0 / MaxHitPoints, -999, 100);
    }
}

// Pure deterministic life/death status evaluation shared by DH 4, DH 5, and unit tests.
// In DDO, unconscious range scales well past -10 HP via Diehard, feats, enhancements,
// Epic Past Lives, and gear. Authoritative live LifeState (Incapacitated vs Dead) always
// takes precedence when in entity range; out-of-bubble fallback uses sticky confirmed-dead
// tracking, cached HitPoints_IncapacitatedBonus (-10 - bonus), or configurable FallbackDeathHp.
internal static class LifeStatusEvaluator
{
    public const int LifeStateUndef = 0;
    public const int LifeStateDead = 2;
    public const int LifeStateIncapacitated = 3;
    public const int LifeStateAlive = 4;

    public const uint DeathLifeStatePropertyId = 0x10000E0Cu;
    public const uint DeathSoulStoneIdPropertyId = 0x10001868u;
    public const uint HitPointsIncapacitatedBonusPropertyId = 0x10008250u;
    public const uint PositiveDamageVulnerabilityPropertyId = 0x10000B60u;
    public const uint NegativeDamageVulnerabilityPropertyId = 0x10000B5Cu;
    public const uint RepairDamageVulnerabilityPropertyId = 0x10001CDEu;
    public const uint HealingAmplificationPositivePropertyId = 0x10009A46u;
    public const uint HealingAmplificationNegativePropertyId = 0x10009A47u;
    public const uint HealingAmplificationRepairPropertyId = 0x10009A45u;
    public const uint CreatureGenusPropertyId = 0x10000ABCu;
    public const uint NegativeNoReductionPropertyId = 0x1000BB5Cu;
    public const uint DeathIsResurrectWardedPropertyId = 0x1000CD04u;

    // Creature_Genus Bitfield64 masks (bit = 1UL << ((int)enumVal - 1)):
    // Undead (11 -> 0x400) | Undead_Former_LivingConstruct (37 -> 0x10_0000_0000) | Undead_Former_Humanoid (39 -> 0x40_0000_0000)
    public const ulong UndeadGenusMask = 0x00000050_00000400UL;
    // Construct (20 -> 0x8_0000) | LivingConstruct (36 -> 0x8_0000_0000)
    public const ulong ConstructGenusMask = 0x00000008_00080000UL;

    public const float HealBlockMultiplierThreshold = 0.001f;

    public const int DefaultFallbackDeathHp = -200;
    public const int MinFallbackDeathHp = -5000;
    public const int MaxFallbackDeathHp = 0;

    internal readonly record struct HealingProfile(
        bool IsUndeadForm,
        bool IsHealBlocked,
        float? PositiveHealingMultiplier,
        float? NegativeHealingMultiplier,
        float? RepairHealingMultiplier,
        float? BasePositiveHealingMultiplier,
        int? PositiveHealingAmp,
        int? NegativeHealingAmp,
        int? RepairHealingAmp);

    public static float ComputeAmpFactor(int ampRating) =>
        MathF.Max(0.0f, 1.0f + (ampRating / 100.0f));

    internal static HealingProfile EvaluateHealingProfile(
        float? posVulnRaw,
        float? negVulnRaw,
        float? repVulnRaw,
        int? posAmpRaw,
        int? negAmpRaw,
        int? repAmpRaw,
        ulong? creatureGenusRaw,
        int? negativeNoReductionRaw,
        bool isSelf = false)
    {
        bool hasPosVuln = posVulnRaw is float pvCheck && float.IsFinite(pvCheck);
        bool hasNegVuln = negVulnRaw is float nvCheck && float.IsFinite(nvCheck);
        bool hasRepVuln = repVulnRaw is float rvCheck && float.IsFinite(rvCheck);
        bool hasAnyDynamicSignal = isSelf
            || hasPosVuln
            || hasNegVuln
            || hasRepVuln
            || posAmpRaw.HasValue
            || negAmpRaw.HasValue
            || repAmpRaw.HasValue
            || creatureGenusRaw.HasValue
            || negativeNoReductionRaw.HasValue;

        bool hasUndeadGenus = creatureGenusRaw is ulong g && (g & UndeadGenusMask) != 0UL;
        bool hasConstructGenus = creatureGenusRaw is ulong cg && (cg & ConstructGenusMask) != 0UL;
        bool negFlipsToHeal = hasNegVuln && negVulnRaw!.Value < -HealBlockMultiplierThreshold;
        bool negBlockedToDamage = negativeNoReductionRaw is int nnr && nnr != 0;
        bool isUndeadForm = hasUndeadGenus || negFlipsToHeal;

        // Base Player weenie (0x79000054) defines Positive_DamageVulnerability = 1.0f; unmodified living
        // fleshies omit 0x10000B60 from InstanceProperties while Humanoid Traits writes 0x10001CDE = 0.0f.
        // Once any dynamic healing/amp/genus signal is present (or on local self), default absent posVuln to 1.0f.
        float? posBase = hasPosVuln ? MathF.Max(0.0f, posVulnRaw!.Value) : null;
        float? posEff = posBase.HasValue
            ? posBase.Value * ComputeAmpFactor(posAmpRaw ?? 0)
            : (hasAnyDynamicSignal ? 1.0f * ComputeAmpFactor(posAmpRaw ?? 0) : null);
        bool isHealBlocked = IsPositiveHealBlocked(posEff);

        float? negEff;
        if (negBlockedToDamage)
        {
            negEff = 0.0f;
        }
        else if (negFlipsToHeal)
        {
            negEff = (-negVulnRaw!.Value) * ComputeAmpFactor(negAmpRaw ?? 0);
        }
        else if (hasUndeadGenus)
        {
            if (hasNegVuln && MathF.Abs(negVulnRaw!.Value) <= HealBlockMultiplierThreshold)
                negEff = 0.0f;
            else
                negEff = 1.0f * ComputeAmpFactor(negAmpRaw ?? 0);
        }
        else if (hasAnyDynamicSignal)
        {
            // Living non-undead: unmodified (+1.0f) or positive Negative_DamageVulnerability is Negative DAMAGE, NOT healing.
            negEff = 0.0f;
        }
        else
        {
            negEff = null;
        }

        float? repEff;
        if (hasRepVuln)
        {
            repEff = MathF.Max(0.0f, repVulnRaw!.Value) * ComputeAmpFactor(repAmpRaw ?? 0);
        }
        else if (hasConstructGenus && !isUndeadForm)
        {
            repEff = 1.0f * ComputeAmpFactor(repAmpRaw ?? 0);
        }
        else
        {
            repEff = null;
        }

        return new HealingProfile(
            isUndeadForm,
            isHealBlocked,
            posEff,
            negEff,
            repEff,
            posBase,
            posAmpRaw,
            negAmpRaw,
            repAmpRaw);
    }

    public static string FormatHealingProfileTooltipLines(WatchedMemberSnapshot member, bool healBlockedByRouting)
    {
        ArgumentNullException.ThrowIfNull(member);

        var sb = new System.Text.StringBuilder(160);
        if (member.IsUndeadForm)
        {
            bool negWorks = member.NegativeHealingMultiplier is float nm && float.IsFinite(nm) && nm > HealBlockMultiplierThreshold;
            if (member.IsHealBlocked)
            {
                sb.Append(negWorks
                    ? "\nForm: Undead (Positive blocked — Negative healing works)"
                    : "\nForm: Undead (Positive & Negative healing blocked)");
            }
            else if (member.BasePositiveHealingMultiplier is float bp && float.IsFinite(bp) && bp > HealBlockMultiplierThreshold && bp < 0.999f)
            {
                sb.Append(negWorks
                    ? string.Create(CultureInfo.InvariantCulture, $"\nForm: Undead (Negative heals; Positive {bp * 100f:0}% base)")
                    : string.Create(CultureInfo.InvariantCulture, $"\nForm: Undead (Negative blocked; Positive {bp * 100f:0}% base)"));
            }
            else
            {
                sb.Append(negWorks
                    ? "\nForm: Undead (Negative healing works)"
                    : "\nForm: Undead (Negative healing blocked)");
            }
        }
        else if (member.IsHealBlocked)
        {
            sb.Append("\nHeal Block: Positive healing blocked (0% multiplier)");
        }
        else if (healBlockedByRouting)
        {
            sb.Append(member.IsSelf
                ? "\nHeal Routing: No compatible heal configured for your channel"
                : "\nHeal Routing: No compatible ally heal configured (e.g., Self-only or wrong channel)");
        }

        if (member.IsConstructRepairable)
            sb.Append("\nConstruct: Repair healing supported");

        var parts = new List<string>(3);
        if (member.PositiveHealingMultiplier is float posM && float.IsFinite(posM))
            parts.Add(FormatChannelMultiplier("Pos", posM, member.PositiveHealingAmp));
        if (member.NegativeHealingMultiplier is float negM && float.IsFinite(negM))
            parts.Add(FormatChannelMultiplier("Neg", negM, member.NegativeHealingAmp));
        if (member.RepairHealingMultiplier is float repM && float.IsFinite(repM))
            parts.Add(FormatChannelMultiplier("Repair", repM, member.RepairHealingAmp));

        if (parts.Count > 0)
        {
            sb.Append("\nHealing: ");
            sb.Append(string.Join(", ", parts));
        }

        return sb.ToString();
    }

    private static string FormatChannelMultiplier(string label, float mult, int? amp)
    {
        string baseText = string.Create(CultureInfo.InvariantCulture, $"{label} {mult:0.##}x");
        if (amp is int a && a != 0 && (mult > HealBlockMultiplierThreshold || a < 0))
        {
            string sign = a > 0 ? "+" : "";
            return string.Create(CultureInfo.InvariantCulture, $"{baseText} ({sign}{a} amp)");
        }
        return baseText;
    }

    public static bool IsPositiveHealBlocked(float? positiveHealingMultiplier) =>
        positiveHealingMultiplier is float mult
        && float.IsFinite(mult)
        && mult <= HealBlockMultiplierThreshold;

    public static bool IsRaiseWarded(int? resurrectWardedRaw) =>
        resurrectWardedRaw is int raw && raw != 0;

    public static (bool IsDown, bool IsTrulyDead) EvaluateMemberLifeStatus(
        bool connected,
        int hp,
        int maxHp,
        bool hasLiveEntity,
        int? entityLifeStateRaw,
        bool hasSoulstoneProperty,
        bool wasConfirmedDead,
        int? cachedIncapBonus,
        int fallbackDeathHp)
    {
        if (!connected)
            return (false, false);

        if (hasLiveEntity && entityLifeStateRaw is int rawLifeState)
        {
            switch (rawLifeState)
            {
                case LifeStateDead:
                    return (true, true);
                case LifeStateIncapacitated:
                    return (true, false);
                case LifeStateAlive:
                    return (maxHp > 0 && hp <= 0, false);
            }
        }

        if (hasLiveEntity && hasSoulstoneProperty && (maxHp <= 0 || hp <= 0))
            return (true, true);

        if (maxHp <= 0 || hp > 0)
            return (false, false);

        if (wasConfirmedDead)
            return (true, true);

        if (cachedIncapBonus is >= 0)
        {
            long deathCutoff = -10L - cachedIncapBonus.Value;
            return (true, hp <= deathCutoff);
        }

        if (fallbackDeathHp < 0)
            return (true, hp <= fallbackDeathHp);

        return (true, false);
    }
}

internal sealed record LocationSample(
    byte Region,
    uint InstanceId,
    uint LandblockRaw,
    byte LandblockX,
    byte LandblockY,
    bool Indoors,
    Vector3? Position);

// Pure portable DDO world-space distance & cast-range evaluation (160m landblock stride).
internal static class LocationDistanceCalculator
{
    public const float LandblockSizeMeters = 160.0f;

    public static Vector3 ToWorldPosition(LocationSample location, Vector3 position) =>
        new(
            LandblockSizeMeters * location.LandblockX + position.X,
            LandblockSizeMeters * location.LandblockY + position.Y,
            position.Z);

    public static bool TryComputeDistanceMeters(
        LocationSample? selfLoc,
        LocationSample? targetLoc,
        out double distanceMeters)
    {
        distanceMeters = 0.0;
        if (selfLoc?.Position is not Vector3 selfPos || targetLoc?.Position is not Vector3 targetPos)
            return false;

        if (!IsFinite(selfPos) || !IsFinite(targetPos))
            return false;

        if (selfLoc.Region != targetLoc.Region)
            return false;

        if (selfLoc.InstanceId != 0 && targetLoc.InstanceId != 0 && selfLoc.InstanceId != targetLoc.InstanceId)
            return false;

        Vector3 selfWorld = ToWorldPosition(selfLoc, selfPos);
        Vector3 targetWorld = ToWorldPosition(targetLoc, targetPos);
        double dx = (double)targetWorld.X - selfWorld.X;
        double dy = (double)targetWorld.Y - selfWorld.Y;
        double dz = (double)targetWorld.Z - selfWorld.Z;
        double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (!double.IsFinite(dist))
            return false;

        distanceMeters = dist;
        return true;
    }

    public static (double? DistanceMeters, bool IsOutOfRange) EvaluateRangeStatus(
        bool isSelf,
        bool hasLiveEntity,
        double maxCastRangeMeters,
        LocationSample? selfLoc,
        LocationSample? targetLoc)
    {
        if (isSelf)
            return (0.0, false);

        bool hasDist = TryComputeDistanceMeters(selfLoc, targetLoc, out double dist);
        if (!double.IsFinite(maxCastRangeMeters) || maxCastRangeMeters <= 0.0)
            return (hasDist ? dist : null, false);

        if (!hasLiveEntity)
            return (null, true);

        if (hasDist)
            return (dist, dist > maxCastRangeMeters);

        if (selfLoc is { Position: not null } && targetLoc is null)
            return (null, true);

        return (null, false);
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

// Prevents rapid double-raise waste on the same soulstone: allows 2 attempts within
// BurstWindowSeconds (1.2s); on the 2nd attempt within 1.2s (or while locked), locks
// out that target until now + LockoutSeconds (4.5s).
internal sealed class RaiseLockoutTracker
{
    public const double BurstWindowSeconds = 1.2;
    public const double LockoutSeconds = 4.5;

    private readonly record struct TargetLockout(double LastAttemptAt, double LockedUntil);
    private readonly Dictionary<ulong, TargetLockout> _entries = new();

    public bool IsLockedOut(ulong targetId, double now)
    {
        if (targetId == 0 || targetId == ulong.MaxValue || !double.IsFinite(now))
            return false;

        return _entries.TryGetValue(targetId, out var entry) && now < entry.LockedUntil;
    }

    public double GetLockoutRemainingSeconds(ulong targetId, double now)
    {
        if (targetId == 0 || targetId == ulong.MaxValue || !double.IsFinite(now))
            return 0.0;

        if (_entries.TryGetValue(targetId, out var entry) && now < entry.LockedUntil)
            return entry.LockedUntil - now;

        return 0.0;
    }

    public bool RecordAttempt(ulong targetId, double now)
    {
        if (targetId == 0 || targetId == ulong.MaxValue || !double.IsFinite(now))
            return false;

        if (_entries.TryGetValue(targetId, out var existing))
        {
            bool currentlyLocked = now < existing.LockedUntil;
            bool withinBurst = now >= existing.LastAttemptAt && (now - existing.LastAttemptAt) <= BurstWindowSeconds;
            if (currentlyLocked || withinBurst)
            {
                _entries[targetId] = new TargetLockout(now, now + LockoutSeconds);
                return true;
            }
        }

        _entries[targetId] = new TargetLockout(now, double.NegativeInfinity);
        return false;
    }

    public void Clear(ulong targetId)
    {
        if (targetId != 0 && targetId != ulong.MaxValue)
            _entries.Remove(targetId);
    }

    public void PruneAndClearRevived(IReadOnlyList<WatchedMemberSnapshot>? members, double now)
    {
        if (_entries.Count == 0)
            return;

        Dictionary<ulong, WatchedMemberSnapshot>? byId = null;
        if (members is not null)
        {
            byId = new Dictionary<ulong, WatchedMemberSnapshot>(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m is not null && m.Id != 0)
                    byId[m.Id] = m;
            }
        }

        List<ulong>? toRemove = null;
        foreach (var kv in _entries)
        {
            ulong id = kv.Key;
            TargetLockout entry = kv.Value;

            bool expired = double.IsFinite(now)
                && now >= entry.LockedUntil
                && (now < entry.LastAttemptAt || (now - entry.LastAttemptAt) > BurstWindowSeconds);

            bool remove = expired;
            if (!remove && byId is not null)
            {
                if (!byId.TryGetValue(id, out var member))
                {
                    remove = true;
                }
                else if (!member.IsTrulyDead && !member.IsDeadOrDown && member.HitPoints > 0)
                {
                    remove = true;
                }
            }

            if (remove)
            {
                toRemove ??= new List<ulong>();
                toRemove.Add(id);
            }
        }

        if (toRemove is not null)
        {
            for (int i = 0; i < toRemove.Count; i++)
                _entries.Remove(toRemove[i]);
        }
    }

    public void Reset() => _entries.Clear();
}

internal sealed record AlertBannerView(
    BannerSeverity Severity,
    TrackingMode Mode,
    string PrimaryText,
    string SecondaryText,
    int LowMemberCount,
    ulong? AlertPlayerId,
    string AlertPlayerName,
    double? AlertPercent,
    long AlertGeneration,
    string StatusLine,
    string TargetingStatus,
    bool PluginEnabled = true,
    int PeopleSaved = 0)
{
    public bool IsSoulstone { get; init; }
    public int AlertTempHitPoints { get; init; }
    public double? AlertEffectivePercent { get; init; }
}

internal interface IHealerEngineView
{
    IntPtr GameWindow { get; }
    int SettingsRevision { get; }
    int PeopleSaved { get; }
    Settings GetSettings();
    void SaveSettings(Settings settings);
    void SavePosition(double x, double y);
    void SaveBannerLayout(double x, double y, int fontSizePixels, int bannerOpacity);
    void SaveStatusPosition(double x, double y);
    AlertBannerView View();
    WatchedMemberSnapshot[] GetMembers();
    void TogglePluginEnabled();
    void ToggleBannerHud();
    void ResetPeopleSaved();
    string GetChatScorecard();
    bool CopyChatScorecard();
    bool FocusCurrentTarget();
    void CycleMode();
    bool TargetCriticalNow();
    void Report(string message);
    bool IsPlayerMuted(ulong id, string? name) => false;
    bool ToggleMutePlayer(ulong id, string? name) => false;
    void ClearMutedPlayers() { }
    IReadOnlyCollection<string> GetMutedPlayerNames() => Array.Empty<string>();
    string GetRaidKeymapSummary() => "Raid F-keys (7-12): offline (SDK SelectObject handles all 12)";
}

internal enum TargetActionKind
{
    None = 0,
    SdkSelectObject = 1,
    PartyKeybind = 2
}

internal sealed record TargetDecision(
    TargetActionKind Action,
    ulong TargetId,
    int PartySlotIndex,
    string PartyActionName,
    string Status);

// Pure portable decision rules for target selection so both TargetSelector and
// cross-platform unit tests evaluate the exact same validation & cooldown logic.
internal static class TargetPolicy
{
    public static string? PartyActionForSlot(int partySlotIndex) => partySlotIndex switch
    {
        0 => "TARGET_SELF_KEY",
        >= 1 and <= 12 => string.Create(CultureInfo.InvariantCulture, $"TARGET_FELLOW_{partySlotIndex}_KEY"),
        _ => null
    };

    public static (int BoundCount, int TotalCount, string Summary) EvaluateRaidKeymapReadiness(Func<string, bool>? isActionBound)
    {
        const int total = 6; // Slots 7..12
        if (isActionBound is null)
            return (0, total, "Raid F-keys (7-12): offline (SDK SelectObject handles all 12)");

        int bound = 0;
        for (int slot = 7; slot <= 12; slot++)
        {
            string action = PartyActionForSlot(slot)!;
            if (isActionBound(action))
                bound++;
        }

        string summary = bound == total
            ? $"Raid F-keys (7-12): {bound}/{total} bound (full keymap fallback ready)"
            : string.Create(CultureInfo.InvariantCulture,
                $"Raid F-keys (7-12): {bound}/{total} bound (SDK SelectObject covers out-of-keymap slots in range)");
        return (bound, total, summary);
    }

    public static TargetDecision Evaluate(
        ulong targetId,
        string targetName,
        int partySlotIndex,
        bool entityInRange,
        bool partyKeyBound,
        ulong currentSelectedId,
        TargetMethod method,
        bool bypassCooldown,
        double cooldownRemainingSeconds)
    {
        if (method == TargetMethod.Off)
            return new(TargetActionKind.None, 0, partySlotIndex, "", "Targeting off");

        if (targetId == 0 || targetId == ulong.MaxValue)
            return new(TargetActionKind.None, 0, partySlotIndex, "", "No valid target ID");

        if (currentSelectedId == targetId)
            return new(TargetActionKind.None, targetId, partySlotIndex, "", $"Already targeting {targetName}");

        if (!bypassCooldown && cooldownRemainingSeconds > 0)
            return new(TargetActionKind.None, targetId, partySlotIndex, "",
                string.Create(CultureInfo.InvariantCulture, $"Cooldown ({cooldownRemainingSeconds:0.0}s)"));

        string? actionName = PartyActionForSlot(partySlotIndex);

        switch (method)
        {
            case TargetMethod.SdkSelectOnly:
                if (!entityInRange)
                    return new(TargetActionKind.None, targetId, partySlotIndex, "", $"{targetName} out of entity range");
                return new(TargetActionKind.SdkSelectObject, targetId, partySlotIndex, "",
                    $"Selected {targetName} (SDK)");

            case TargetMethod.PartyKeyOnly:
                if (actionName is null)
                    return new(TargetActionKind.None, targetId, partySlotIndex, "", $"No party key slot for {targetName}");
                if (!partyKeyBound)
                    return new(TargetActionKind.None, targetId, partySlotIndex, actionName,
                        $"{actionName} unbound in ddo.keymap");
                return new(TargetActionKind.PartyKeybind, targetId, partySlotIndex, actionName,
                    $"Selected {targetName} ({actionName})");

            case TargetMethod.Auto:
                if (entityInRange)
                    return new(TargetActionKind.SdkSelectObject, targetId, partySlotIndex, "",
                        $"Selected {targetName} (SDK)");
                if (actionName is not null && partyKeyBound)
                    return new(TargetActionKind.PartyKeybind, targetId, partySlotIndex, actionName,
                        $"Selected {targetName} ({actionName})");
                string reason = actionName is null
                    ? $"{targetName} out of entity range"
                    : $"{targetName} out of range ({actionName} unbound)";
                return new(TargetActionKind.None, targetId, partySlotIndex, actionName ?? "", reason);

            default:
                return new(TargetActionKind.None, 0, partySlotIndex, "", "Targeting off");
        }
    }

    public static TargetDecision EvaluateRestore(
        ulong targetId,
        string targetName,
        int partySlotIndex,
        bool entityInRange,
        bool isDeadNonPlayer,
        bool partyKeyBound,
        ulong currentSelectedId,
        TargetMethod method)
    {
        if (method == TargetMethod.Off)
            return new(TargetActionKind.None, 0, partySlotIndex, "", "Targeting off");

        if (targetId == 0 || targetId == ulong.MaxValue)
            return new(TargetActionKind.None, 0, partySlotIndex, "", "No valid target ID");

        string displayName = string.IsNullOrWhiteSpace(targetName) ? "previous target" : targetName;

        if (currentSelectedId == targetId)
            return new(TargetActionKind.None, targetId, partySlotIndex, "", $"Already targeting {displayName}");

        if (isDeadNonPlayer)
            return new(TargetActionKind.None, targetId, partySlotIndex, "", $"Original target {displayName} is dead");

        string? actionName = PartyActionForSlot(partySlotIndex);

        switch (method)
        {
            case TargetMethod.SdkSelectOnly:
                if (entityInRange)
                    return new(TargetActionKind.SdkSelectObject, targetId, partySlotIndex, "", $"Restored target: {displayName}");
                return new(TargetActionKind.None, targetId, partySlotIndex, "", $"Original target {displayName} unavailable");

            case TargetMethod.PartyKeyOnly:
                if (actionName is not null && partyKeyBound)
                    return new(TargetActionKind.PartyKeybind, targetId, partySlotIndex, actionName,
                        $"Restored target: {displayName} ({actionName})");
                return new(TargetActionKind.None, targetId, partySlotIndex, actionName ?? "",
                    $"Original target {displayName} unavailable");

            case TargetMethod.Auto:
                if (entityInRange)
                    return new(TargetActionKind.SdkSelectObject, targetId, partySlotIndex, "", $"Restored target: {displayName}");
                if (actionName is not null && partyKeyBound)
                    return new(TargetActionKind.PartyKeybind, targetId, partySlotIndex, actionName,
                        $"Restored target: {displayName} ({actionName})");
                return new(TargetActionKind.None, targetId, partySlotIndex, actionName ?? "",
                    $"Original target {displayName} unavailable");

            default:
                return new(TargetActionKind.None, 0, partySlotIndex, "", "Targeting off");
        }
    }
}
