using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VoK.HealersHelper;

internal static class Program
{
    private static int _count;

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception("FAILED: " + name);
        ++_count;
        Console.WriteLine("PASS " + name);
    }

    private static void Main(string[] args)
    {
        TestPartyThresholdPrioritizationAndTieBreaking();
        TestRecoveryHysteresis();
        TestDeadAndIncapacitatedTimeoutAndSuppression();
        TestSinglePlayerAndSoloAndOffAndMasterToggle();
        TestExtendedAlertConfigurability();
        TestPeopleSavedTracker();
        TestGamificationStreakClosestCallReflexRanksAndScorecard();
        TestHotkeyMatcherAndDeduplication();
        TestTargetPolicyRules();
        TestTargetRestoreTracker();
        TestSettingsValidationPersistenceAndFonts();
        TestBannerPresentationAndPositioning();
        TestStatusHudPresentation();
        TestThreeStateTriageTempHpMuteAndRaidKeymap();
        TestLifeStatusEvaluatorAndFallbackDeathHp();
        TestUiThemePalettesAndStage2Settings();
        TestOfflineSettingsEngineView();
        TestHealingAffinityHealBlockAndRaiseWard();
        TestLocationDistanceAndCastRangeEvaluation();
        TestActionableTriageAndSortForTriage();
        TestRaiseLockoutTracker();
        TestV160SettingsAndHardenedPerCharacterSettingsStore();
        TestQuickCastPriorityRotationAndCooldownTracker();
        TestDynamicTextFitterAndSmoothWidth();
        TestRaidHudSchemaMigrationMetamagicsAndHealChannels();
        TestRaidHudScaleOpacityAndSelfOnlyQuickHeals();
        TestHealingAmplificationSignedNegativeAndTooltipFormatting();

        Console.WriteLine($"{_count} checks passed.");
        if (_count < 35) throw new Exception($"Expected >= 35 assertions, ran {_count}");
        if (args.Length == 2 && args[0] == "--contracts") ContractSnapshot.Write(args[1]);
    }

    private static void TestPartyThresholdPrioritizationAndTieBreaking()
    {
        var state = new HealerState();
        var settings = new Settings { HpThresholdPercent = 50, RecoveryHysteresisPercent = 3 };

        var healthy = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 180, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Alice", 102, 200, 1, true, false)
        };
        var idle = state.Evaluate(healthy, settings, 1.0);
        Assert(idle.Severity == BannerSeverity.None && idle.LowMemberCount == 0, "healthy party produces no alert");

        var twoLow = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Alice", 90, 200, 1, true, false),  // 45%
            new WatchedMemberSnapshot(3, "Bob", 40, 200, 2, true, false)     // 20%
        };
        var lowView = state.Evaluate(twoLow, settings, 2.0);
        long gen1 = lowView.AlertGeneration;
        Assert(lowView.Severity == BannerSeverity.LowHp, "low HP member triggers LowHp severity");
        Assert(lowView.AlertPlayerId == 3 && lowView.AlertPlayerName == "Bob", "lowest HP percent member prioritized");
        Assert(lowView.LowMemberCount == 2, "LowMemberCount counts all active low members");
        Assert(lowView.PrimaryText == "HEAL Bob (20%)", "exact primary percent formatting");
        Assert(lowView.SecondaryText == "40/200 HP • 2 low", "secondary text includes HP ratio and low count");

        Assert(state.Evaluate(twoLow, settings, 2.2).AlertGeneration == gen1, "AlertGeneration unchanged across ticks of same alert");
        var switchedLow = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false),  // 10%
            new WatchedMemberSnapshot(3, "Bob", 40, 200, 2, true, false)     // 20%
        };
        long gen2 = state.Evaluate(switchedLow, settings, 2.4).AlertGeneration;
        Assert(gen2 == gen1 + 1, "AlertGeneration increments when prioritized low player changes");

        var tieSelfVsParty = new[]
        {
            new WatchedMemberSnapshot(10, "Alice", 60, 200, 1, true, false),
            new WatchedMemberSnapshot(20, "Self", 60, 200, 0, true, false)
        };
        Assert(state.Evaluate(tieSelfVsParty, settings, 2.6).AlertPlayerId == 20, "equal HP% tie breaks by lower PartySlotIndex");

        var tieSameSlot = new[]
        {
            new WatchedMemberSnapshot(55, "CloneB", 60, 200, 1, true, false),
            new WatchedMemberSnapshot(12, "CloneA", 60, 200, 1, true, false)
        };
        Assert(state.Evaluate(tieSameSlot, settings, 2.8).AlertPlayerId == 12, "equal HP% and slot tie breaks by lower Id");

        var withNullAndDup = new WatchedMemberSnapshot[]
        {
            null!,
            new(2, "Alice", 50, 200, 1, true, false),
            new(2, "Alice", 50, 200, 1, true, false)
        };
        var dedupView = state.Evaluate(withNullAndDup, settings, 2.9);
        Assert(dedupView.LowMemberCount == 1 && dedupView.AlertPlayerId == 2, "Evaluate ignores null entries and deduplicates member IDs");

        var offline = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Alice", 10, 200, 1, false, false)
        };
        Assert(state.Evaluate(offline, settings, 3.0).Severity == BannerSeverity.None, "disconnected member does not trigger alert");
    }

    private static void TestRecoveryHysteresis()
    {
        var state = new HealerState();
        var settings = new Settings { HpThresholdPercent = 50, RecoveryHysteresisPercent = 3 };

        var at52 = new[] { new WatchedMemberSnapshot(2, "Alice", 104, 200, 1, true, false) };
        Assert(state.Evaluate(at52, settings, 10.0).Severity == BannerSeverity.None, "52% above 50% threshold does not trigger initially");

        var at50 = new[] { new WatchedMemberSnapshot(2, "Alice", 100, 200, 1, true, false) };
        Assert(state.Evaluate(at50, settings, 11.0).Severity == BannerSeverity.LowHp, "50% triggers alert at threshold boundary");
        Assert(state.Evaluate(at52, settings, 12.0).Severity == BannerSeverity.LowHp, "hysteresis keeps alert active at 52% below 53% recovery");

        var at53 = new[] { new WatchedMemberSnapshot(2, "Alice", 106, 200, 1, true, false) };
        Assert(state.Evaluate(at53, settings, 13.0).Severity == BannerSeverity.None, "alert clears once HP reaches threshold + hysteresis (53%)");
        Assert(state.Evaluate(at52, settings, 14.0).Severity == BannerSeverity.None, "after recovery, 52% does not re-trigger until <= 50%");
    }

    private static void TestDeadAndIncapacitatedTimeoutAndSuppression()
    {
        var state = new HealerState();
        var settings = new Settings { HpThresholdPercent = 50, DeadAlertSeconds = 6 };

        var mixed = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Tank", -8, 200, 1, true, true),
            new WatchedMemberSnapshot(3, "Rogue", 40, 200, 2, true, false)
        };
        var crit = state.Evaluate(mixed, settings, 100.0);
        Assert(crit.Severity == BannerSeverity.CriticalDown && crit.AlertPlayerId == 2, "CriticalDown prioritizes incapacitated negative HP over LowHp");
        Assert(crit.PrimaryText == "DOWN: Tank" && crit.SecondaryText.Contains("CRITICAL"), "CriticalDown banner text formatted");
        Assert(state.Evaluate(mixed, settings, 105.9).Severity == BannerSeverity.CriticalDown, "CriticalDown remains active before DeadAlertSeconds elapses");

        var afterTimeout = state.Evaluate(mixed, settings, 106.0);
        Assert(afterTimeout.Severity == BannerSeverity.LowHp && afterTimeout.AlertPlayerId == 3, "dead alert times out after DeadAlertSeconds allowing LowHp to surface");

        var tankStillDown = new[] { new WatchedMemberSnapshot(2, "Tank", 0, 200, 1, true, false) };
        Assert(state.Evaluate(tankStillDown, settings, 120.0).Severity == BannerSeverity.None, "0-HP dead member stays suppressed after timeout");

        var tankAlive = new[] { new WatchedMemberSnapshot(2, "Tank", 150, 200, 1, true, false) };
        Assert(state.Evaluate(tankAlive, settings, 121.0).Severity == BannerSeverity.None, "alive HP > 0 clears dead suppression");
        var tankDownAgain = new[] { new WatchedMemberSnapshot(2, "Tank", -3, 200, 1, true, true) };
        Assert(state.Evaluate(tankDownAgain, settings, 122.0).Severity == BannerSeverity.CriticalDown, "member dying again after raise alerts again");

        var noMaxDown = new[] { new WatchedMemberSnapshot(9, "Ghost", 0, 0, 1, true, true) };
        var noMaxView = new HealerState().Evaluate(noMaxDown, settings, 10.0);
        Assert(noMaxView.Severity == BannerSeverity.CriticalDown && noMaxView.SecondaryText.Contains("Incapacitated / Dead"),
            "IsDeadOrDown with MaxHitPoints==0 formats Incapacitated / Dead");

        var zeroState = new HealerState();
        var zeroSettings = new Settings { DeadAlertSeconds = 0 };
        Assert(zeroState.Evaluate(tankDownAgain, zeroSettings, 10.0).Severity == BannerSeverity.None, "DeadAlertSeconds = 0 suppresses dead alert immediately");
    }

    private static void TestSinglePlayerAndSoloAndOffAndMasterToggle()
    {
        var state = new HealerState();
        var party = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 30, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Tank", 160, 200, 1, true, false),
            new WatchedMemberSnapshot(3, "Wizard", 10, 200, 2, true, true)
        };

        var byId = new Settings { Mode = TrackingMode.SinglePlayer, FocusedPlayerId = 2, FocusedPlayerName = "Tank" };
        Assert(state.Evaluate(party, byId, 1.0).Severity == BannerSeverity.None, "SinglePlayer focus by ID ignores other low/dead party members");

        var byName = new Settings { Mode = TrackingMode.SinglePlayer, FocusedPlayerId = 0, FocusedPlayerName = "wizard" };
        var wizAlert = state.Evaluate(party, byName, 2.0);
        Assert(wizAlert.Severity == BannerSeverity.CriticalDown && wizAlert.AlertPlayerId == 3, "SinglePlayer focus matches by case-insensitive name");

        var solo = new[] { new WatchedMemberSnapshot(1, "Self", 40, 200, 0, true, false) };
        var partyMode = new Settings { Mode = TrackingMode.Party, HpThresholdPercent = 50 };
        var selfAlert = state.Evaluate(solo, partyMode, 3.0);
        Assert(selfAlert.Severity == BannerSeverity.LowHp && selfAlert.AlertPlayerId == 1, "Party mode tracks solo self-HP");

        var offMode = new Settings { Mode = TrackingMode.Off };
        var offView = state.Evaluate(party, offMode, 4.0);
        Assert(offView.Severity == BannerSeverity.None && offView.StatusLine == "Tracking Off", "Off mode stays silent");

        state.SetNotice("MODE: PARTY", "Watching self and party/raid", 2.0, 5.0);
        Assert(state.Evaluate(solo, partyMode, 5.2).Severity == BannerSeverity.LowHp, "active LowHp alert overrides active Notice");
        var notice = state.Evaluate(new[] { new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false) }, partyMode, 5.5);
        Assert(notice.Severity == BannerSeverity.Notice && notice.PrimaryText == "MODE: PARTY", "Notice surfaces while idle");
        var expiredNotice = state.Evaluate(new[] { new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false) }, partyMode, 7.5);
        Assert(expiredNotice.Severity == BannerSeverity.None, "Notice clears after duration expires");

        state.SetNotice("SAVED Alice! (Saved: 1)", "Clutch heal", 2.0, 8.0);
        var masterOff = new Settings { PluginEnabled = false, Mode = TrackingMode.Party, PeopleSaved = 4 };
        var masterOffView = state.Evaluate(party, masterOff, 8.5);
        Assert(masterOffView.Severity == BannerSeverity.None && !masterOffView.PluginEnabled && masterOffView.PeopleSaved == 4 && masterOffView.StatusLine == "Plugin Off",
            "master PluginEnabled=false silences alerts and notices while preserving PeopleSaved count");
    }

    private static void TestExtendedAlertConfigurability()
    {
        // 1. IncludeSelfInPartyMode = false skips slot 0 in Party while keeping party allies, yet allows focusing Self in SinglePlayer.
        var state = new HealerState();
        var members = new[]
        {
            new WatchedMemberSnapshot(1, "Self", 20, 200, 0, true, false),
            new WatchedMemberSnapshot(2, "Ally", 80, 200, 1, true, false)
        };
        var excludeSelfParty = new Settings { Mode = TrackingMode.Party, IncludeSelfInPartyMode = false, HpThresholdPercent = 50 };
        var view = state.Evaluate(members, excludeSelfParty, 10.0);
        Assert(view.Severity == BannerSeverity.LowHp && view.AlertPlayerId == 2 && view.LowMemberCount == 1,
            "IncludeSelfInPartyMode=false skips slot 0 Self in Party mode while alerting on low Ally");

        var focusSelf = new Settings { Mode = TrackingMode.SinglePlayer, IncludeSelfInPartyMode = false, FocusedPlayerId = 1, FocusedPlayerName = "Self" };
        Assert(state.Evaluate(members, focusSelf, 11.0).AlertPlayerId == 1,
            "IncludeSelfInPartyMode=false still allows explicitly focusing Self in SinglePlayer mode");

        // 2. SuppressAlertsInTown = true pauses LowHp/CriticalDown in town while preserving Notice.
        var townState = new HealerState();
        var townSettings = new Settings { Mode = TrackingMode.Party, SuppressAlertsInTown = true };
        var critMembers = new[] { new WatchedMemberSnapshot(2, "Ally", -4, 200, 1, true, true) };
        var inTownIdle = townState.Evaluate(critMembers, townSettings, 20.0, inTown: true);
        Assert(inTownIdle.Severity == BannerSeverity.None && inTownIdle.StatusLine == "In Town (alerts paused)",
            "SuppressAlertsInTown=true suppresses alerts when inTown=true");
        townState.SetNotice("SCORECARD COPIED", "Paste into chat", 2.0, 20.5);
        Assert(townState.Evaluate(critMembers, townSettings, 21.0, inTown: true).Severity == BannerSeverity.Notice,
            "SuppressAlertsInTown=true still displays user Notice overlays in town");
        Assert(townState.Evaluate(critMembers, townSettings, 25.0, inTown: false).Severity == BannerSeverity.CriticalDown,
            "SuppressAlertsInTown=true resumes alerts immediately outside town");

        // 3. MaxAlertSeconds times out persistent LowHp, surfaces next low ally, prevents re-spam below hysteresis, escalates on CriticalDown, and re-arms after recovery.
        var maxState = new HealerState();
        var maxSettings = new Settings { HpThresholdPercent = 50, RecoveryHysteresisPercent = 3, MaxAlertSeconds = 4, DeadAlertSeconds = 6 };
        var aliceLow = new[] { new WatchedMemberSnapshot(2, "Alice", 40, 200, 1, true, false) };
        Assert(maxState.Evaluate(aliceLow, maxSettings, 100.0).Severity == BannerSeverity.LowHp, "MaxAlertSeconds starts LowHp alert");
        Assert(maxState.Evaluate(aliceLow, maxSettings, 103.9).Severity == BannerSeverity.LowHp, "MaxAlertSeconds keeps LowHp before timeout");

        var twoWithBob = new[]
        {
            new WatchedMemberSnapshot(2, "Alice", 40, 200, 1, true, false), // timed out at 104.0
            new WatchedMemberSnapshot(3, "Bob", 80, 200, 2, true, false)    // fresh low at 104.0
        };
        var surfacedBob = maxState.Evaluate(twoWithBob, maxSettings, 104.0);
        Assert(surfacedBob.Severity == BannerSeverity.LowHp && surfacedBob.AlertPlayerId == 3 && surfacedBob.LowMemberCount == 1,
            "MaxAlertSeconds suppresses timed-out LowHp member and surfaces next low ally");

        // Fluctuating below hysteresis (52% < 53%) stays latched and suppressed without re-spamming.
        var alice52 = new[] { new WatchedMemberSnapshot(2, "Alice", 104, 200, 1, true, false) };
        Assert(maxState.Evaluate(alice52, maxSettings, 105.0).Severity == BannerSeverity.None,
            "MaxAlertSeconds does not re-trigger while hovering below recovery hysteresis");

        // Escalating to CriticalDown immediately alerts despite prior LowHp timeout!
        var aliceDown = new[] { new WatchedMemberSnapshot(2, "Alice", -2, 200, 1, true, true) };
        Assert(maxState.Evaluate(aliceDown, maxSettings, 106.0).Severity == BannerSeverity.CriticalDown,
            "CriticalDown overrides prior MaxAlertSeconds LowHp timeout");

        // Full recovery above hysteresis (>= 53%) re-arms LowHp for future drops.
        var aliceHealthy = new[] { new WatchedMemberSnapshot(2, "Alice", 150, 200, 1, true, false) };
        Assert(maxState.Evaluate(aliceHealthy, maxSettings, 107.0).Severity == BannerSeverity.None, "healed above hysteresis clears MaxAlertSeconds latch");
        Assert(maxState.Evaluate(aliceLow, maxSettings, 108.0).Severity == BannerSeverity.LowHp, "subsequent drop re-triggers fresh LowHp alert");
    }

    private static void TestPeopleSavedTracker()
    {
        var tracker = new PeopleSavedTracker();

        var s1 = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false) }, true, false, 10.0, 9.5);
        Assert(s1.Count == 0, "first observation does not count save");

        var s2 = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 120, 200, 1, true, false) }, true, false, 11.0, 9.5);
        Assert(s2.Count == 0, "heal itself does not count save before damage");
        var s3 = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 40, 200, 1, true, false) }, true, false, 15.5, 9.5);
        Assert(s3.Count == 1 && s3[0] == "Alice", "hit > PreHealHp within 5s leaving player alive counts 1 save");

        var s4 = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 10, 200, 1, true, false) }, true, false, 15.8, 9.5);
        Assert(s4.Count == 0, "consumed heal window cannot double-count a second hit");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 70, 200, 1, true, false) }, true, false, 20.0, 19.5);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 150, 200, 1, true, false) }, true, false, 21.0, 20.5);
        var sChain = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 60, 200, 1, true, false) }, true, false, 25.5, 20.5);
        Assert(sChain.Count == 1, "chained heals preserve lowest PreHealHp floor and extend 5s window");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false) }, true, false, 26.0, 25.8);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 100, 200, 1, true, false) }, true, false, 26.5, 26.2);
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 80, 200, 1, true, false) }, true, false, 27.0, 26.2).Count == 0,
            "damageTaken == PreHealHp (20 == 20) does not count save yet");
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 79, 200, 1, true, false) }, true, false, 27.2, 26.2).Count == 1,
            "cumulative multi-hit damage across ticks (20 + 1 > 20) counts save");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 15, 200, 1, true, false) }, true, false, 30.0, 29.0);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 120, 200, 1, true, false) }, true, false, 31.0, 30.5);
        var sExpired = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false) }, true, false, 36.1, 30.5);
        Assert(sExpired.Count == 0, "expired heal window (> 5.0s) does not count save");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 15, 200, 1, true, false) }, true, false, 40.0, 39.5);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 100, 200, 1, true, false) }, true, false, 41.0, 40.0);
        var sDied = tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", -5, 200, 1, true, true) }, true, false, 42.0, 40.0);
        Assert(sDied.Count == 0, "lethal hit leaving HP <= 0 does not count save");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 15, 200, 1, true, false) }, true, false, 43.0, 42.8);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 100, 200, 1, true, false) }, true, false, 43.5, 43.2);
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 10, 200, 1, true, true) }, true, false, 44.0, 43.2).Count == 0,
            "IsDeadOrDown == true even with HitPoints > 0 rejects save and clears window");

        var gearTracker = new PeopleSavedTracker();
        gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 1000, 1000, 1, true, false) }, true, false, 10.0, 9.9);
        gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 1400, 1400, 1, true, false) }, true, false, 10.5, 10.4);
        Assert(gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 300, 1400, 1, true, false) }, true, false, 11.0, 10.4).Count == 0,
            "pure MaxHP gear/buff increase does not open a clutch heal window");

        gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 150, 1400, 1, true, false) }, true, false, 20.0, 19.9);
        gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 1400, 1400, 1, true, false) }, true, false, 20.5, 20.4);
        Assert(gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 1000, 1000, 1, true, false) }, true, false, 21.0, 20.4).Count == 0,
            "Rage/CON MaxHP drop (1400/1400 -> 1000/1000) does not falsely count as enemy damage save");
        Assert(gearTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Barb", 800, 1000, 1, true, false) }, true, false, 22.0, 20.4).Count == 1,
            "real 200 damage after Rage drop still counts against active 150 PreHealHp window");

        var overflowTracker = new PeopleSavedTracker();
        overflowTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Tank", int.MinValue, 500, 1, true, true) }, true, false, 1.0, 0.9);
        Assert(overflowTracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Tank", 250, 500, 1, true, false) }, true, false, 1.5, 1.4).Count == 0,
            "extreme int.MinValue recovery does not overflow signed int delta");

        // Custom SaveWindowSeconds (10s), SelfCastWindowSeconds (8s), and MinHealDelta (50) honored.
        var customTracker = new PeopleSavedTracker();
        customTracker.ProcessScanDetailed(new[] { new WatchedMemberSnapshot(2, "Tank", 30, 300, 1, true, false) }, true, false, 1.0, 0.5, 10.0, 50, 8.0);
        customTracker.ProcessScanDetailed(new[] { new WatchedMemberSnapshot(2, "Tank", 60, 300, 1, true, false) }, true, false, 7.0, 0.5, 10.0, 50, 8.0); // +30 < 50 rejected
        Assert(customTracker.ProcessScanDetailed(new[] { new WatchedMemberSnapshot(2, "Tank", 10, 300, 1, true, false) }, true, false, 8.0, 0.5, 10.0, 50, 8.0).Count == 0,
            "custom MinHealDelta=50 rejects +30 heal");

        customTracker.ProcessScanDetailed(new[] { new WatchedMemberSnapshot(2, "Tank", 250, 300, 1, true, false) }, true, false, 8.2, 0.5, 10.0, 50, 8.0); // 7.7s <= 8.0s cast window, +240 >= 50
        var customSaved = customTracker.ProcessScanDetailed(new[] { new WatchedMemberSnapshot(2, "Tank", 50, 300, 1, true, false) }, true, false, 17.5, 0.5, 10.0, 50, 8.0); // +9.3s <= 10.0s save window
        Assert(customSaved.Count == 1 && customSaved[0].OverkillSaved == 190,
            "custom SelfCastWindowSeconds=8s and SaveWindowSeconds=10s honored with exact OverkillSaved");

        tracker.Reset();
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false) }, true, false, 50.0, 40.0);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 120, 200, 1, true, false) }, true, false, 51.0, 40.0);
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 30, 200, 1, true, false) }, true, false, 52.0, 40.0).Count == 0,
            "heal without recent self cast (> 3.5s) does not open heal window");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 34, 200, 1, true, false) }, true, false, 60.0, 59.8);
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 10, 200, 1, true, false) }, true, false, 61.0, 59.8).Count == 0,
            "regen < MinHealDelta (5) does not open heal window");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 15, 200, 1, true, false) }, true, false, 70.0, 69.9);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 150, 200, 1, true, false) }, true, false, 70.5, 70.4);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 150, 200, 1, true, false) }, true, true, 71.0, 70.4);
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false) }, true, false, 72.0, 70.4).Count == 0,
            "entering town clears active heal window");

        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 15, 200, 1, true, false) }, true, false, 80.0, 79.5);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 150, 200, 1, true, false) }, true, false, 81.0, 80.5);
        tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 150, 200, 1, true, false) }, false, false, 81.5, 80.5);
        Assert(tracker.ProcessScan(new[] { new WatchedMemberSnapshot(2, "Alice", 20, 200, 1, true, false) }, true, false, 82.0, 80.5).Count == 0,
            "turning plugin OFF clears active PeopleSaved heal windows");
    }

    private static void TestGamificationStreakClosestCallReflexRanksAndScorecard()
    {
        // 1. Streak & True Death vs Incapacitated vs Corpse Bubble vs Town
        var stats = new Settings();
        var streak = new StreakTracker();

        HealerStats.ApplyClutchSave(stats, new ClutchSaveEvent(2, "Tank", 11, 200, 5.5, 80));
        HealerStats.ApplyClutchSave(stats, new ClutchSaveEvent(3, "Rogue", 10, 200, 5.0, 140));
        Assert(stats.PeopleSaved == 2 && stats.CurrentSaveStreak == 2 && stats.BestSaveStreak == 2,
            "saves increment PeopleSaved, CurrentSaveStreak, and BestSaveStreak");
        Assert(stats.OnePercentClubSaves == 1 && stats.BiggestOverkillSaved == 140,
            "5.0% boundary counts for 1% Club while 5.5% does not, and BiggestOverkillSaved updates");
        Assert(stats.ClosestCallPlayerName == "Rogue" && stats.ClosestCallPreHealHp == 10 && Math.Abs(stats.ClosestCallPreHealPercent - 5.0) < 0.01,
            "ClosestCall selects lower PreHealPercent (5.0% < 5.5%)");

        // Equal percent tie-break by lower PreHealHp (5/100 = 5.0% vs 10/200 = 5.0%).
        HealerStats.ApplyClutchSave(stats, new ClutchSaveEvent(4, "Wizard", 5, 100, 5.0, 90));
        Assert(stats.ClosestCallPlayerName == "Wizard" && stats.ClosestCallPreHealHp == 5 && stats.OnePercentClubSaves == 2,
            "ClosestCall breaks equal PreHealPercent tie by lower PreHealHp");

        // Incapacitated (-5 HP, IsDeadOrDown = true, IsTrulyDead = false) does NOT reset streak!
        var incapParty = new[] { new WatchedMemberSnapshot(2, "Tank", -5, 200, 1, true, IsDeadOrDown: true, IsTrulyDead: false) };
        Assert(!streak.ProcessWatched(incapParty, incapParty, true, false, stats) && stats.CurrentSaveStreak == 3,
            "healable LifeState.Incapacitated (-5 HP) never resets CurrentSaveStreak");

        // True death (LifeState.Dead -> IsTrulyDead = true) resets CurrentSaveStreak to 0 while keeping BestSaveStreak == 3.
        var deadParty = new[] { new WatchedMemberSnapshot(2, "Tank", -15, 200, 1, true, IsDeadOrDown: true, IsTrulyDead: true) };
        Assert(streak.ProcessWatched(deadParty, deadParty, true, false, stats) && stats.CurrentSaveStreak == 0 && stats.BestSaveStreak == 3,
            "IsTrulyDead resets CurrentSaveStreak to 0 while preserving BestSaveStreak");

        // Subsequent save brings streak to 1; corpse staying dead (and leaving/re-entering entity bubble at <= 0 HP) does NOT re-reset!
        HealerStats.ApplyClutchSave(stats, new ClutchSaveEvent(3, "Rogue", 2, 200, 1.0, 200));
        Assert(stats.CurrentSaveStreak == 1 && stats.OnePercentClubSaves == 3 && stats.ClosestCallPlayerName == "Rogue", "1.0% save updates streak and ClosestCall");

        var corpseOutBubble = new[] { new WatchedMemberSnapshot(2, "Tank", -15, 200, 1, true, IsDeadOrDown: true, IsTrulyDead: false) };
        streak.ProcessWatched(corpseOutBubble, corpseOutBubble, true, false, stats);
        streak.ProcessWatched(deadParty, deadParty, true, false, stats);
        Assert(stats.CurrentSaveStreak == 1, "unrevived corpse leaving/re-entering entity bubble does not re-reset streak");

        // Revival (HP > 0 and alive) re-arms death tracking so dying a second time resets streak again.
        var revived = new[] { new WatchedMemberSnapshot(2, "Tank", 150, 200, 1, true, false, false) };
        streak.ProcessWatched(revived, revived, true, false, stats);
        Assert(streak.ProcessWatched(deadParty, deadParty, true, false, stats) && stats.CurrentSaveStreak == 0,
            "revived ally dying again resets CurrentSaveStreak");

        // Town `/death` latches corpse without wiping active streak.
        HealerStats.ApplyClutchSave(stats, new ClutchSaveEvent(4, "Wizard", 15, 100, 15.0, 50));
        var townCorpse = new[] { new WatchedMemberSnapshot(4, "Wizard", 0, 100, 2, true, true, IsTrulyDead: true) };
        Assert(!streak.ProcessWatched(townCorpse, townCorpse, true, inTown: true, stats) && stats.CurrentSaveStreak == 1,
            "death in town latches corpse without resetting active streak");

        // 2. Reflex Timer ([50..10000ms], sub-50ms ignored without burning alert, >10000ms rejected, single sample per AlertGeneration)
        var reflex = new ReflexTracker();
        var reflexSettings = new Settings();
        var alertGen1 = new AlertBannerView(BannerSeverity.LowHp, TrackingMode.Party, "HEAL Tank (20%)", "40/200 HP", 1, 2, "Tank", 20, 1, "", "");

        reflex.OnAlertEvaluated(alertGen1, 100.0);
        Assert(reflex.TryRecordSelfCast(100.03, reflexSettings) is null && reflexSettings.ReflexSampleCount == 0,
            "sub-50ms pre-cast (30ms) ignored without consuming active alert");
        Assert(reflex.TryRecordSelfCast(100.05, reflexSettings) == 50 && reflexSettings.BestReflexMs == 50 && reflexSettings.AvgReflexMs == 50 && reflexSettings.ReflexSampleCount == 1,
            "50ms boundary reflex sample recorded");
        Assert(reflex.TryRecordSelfCast(100.40, reflexSettings) is null && reflexSettings.ReflexSampleCount == 1,
            "second cast during same AlertGeneration does not double-count");

        var alertGen2 = alertGen1 with { AlertGeneration = 2 };
        reflex.OnAlertEvaluated(alertGen2, 200.0);
        Assert(reflex.TryRecordSelfCast(210.0, reflexSettings) == 10000 && reflexSettings.BestReflexMs == 50 && reflexSettings.AvgReflexMs == 5025 && reflexSettings.ReflexSampleCount == 2,
            "10000ms upper boundary recorded and running average computed accurately");

        var alertGen3 = alertGen1 with { AlertGeneration = 3 };
        reflex.OnAlertEvaluated(alertGen3, 300.0);
        Assert(reflex.TryRecordSelfCast(310.01, reflexSettings) is null && reflexSettings.ReflexSampleCount == 2,
            "> 10000ms late cast rejected");

        reflexSettings.PeopleSaved = 9;
        reflexSettings.CurrentSaveStreak = 4;
        reflexSettings.BestSaveStreak = 7;
        reflexSettings.ClosestCallPlayerName = "Tank";
        reflexSettings.ClosestCallPreHealHp = 3;
        reflexSettings.ClosestCallPreHealPercent = 1.5;
        reflexSettings.BiggestOverkillSaved = 250;
        reflexSettings.OnePercentClubSaves = 2;
        reflexSettings.ResetLiveStats();
        Assert(reflexSettings.PeopleSaved == 0 && reflexSettings.CurrentSaveStreak == 0 && reflexSettings.BestSaveStreak == 0
               && reflexSettings.ClosestCallPlayerName == "" && reflexSettings.ClosestCallPreHealHp == 0 && reflexSettings.ClosestCallPreHealPercent == 0.0
               && reflexSettings.BiggestOverkillSaved == 0 && reflexSettings.OnePercentClubSaves == 0
               && reflexSettings.BestReflexMs == 0 && reflexSettings.AvgReflexMs == 0 && reflexSettings.ReflexSampleCount == 0,
            "ResetLiveStats clears all 11 persisted gamification fields");

        // 3. All 8 Prestige Rank boundaries
        Assert(HealerStats.RankForSaves(0) == "Initiate"
               && HealerStats.RankForSaves(1) == "Field Medic" && HealerStats.RankForSaves(4) == "Field Medic"
               && HealerStats.RankForSaves(5) == "Combat Healer" && HealerStats.RankForSaves(14) == "Combat Healer"
               && HealerStats.RankForSaves(15) == "Lifeweaver" && HealerStats.RankForSaves(29) == "Lifeweaver"
               && HealerStats.RankForSaves(30) == "Beacon of Hope" && HealerStats.RankForSaves(59) == "Beacon of Hope"
               && HealerStats.RankForSaves(60) == "Soulguard" && HealerStats.RankForSaves(99) == "Soulguard"
               && HealerStats.RankForSaves(100) == "Reaper's Bane" && HealerStats.RankForSaves(249) == "Reaper's Bane"
               && HealerStats.RankForSaves(250) == "Immortal Anchor",
            "all 8 RankForSaves prestige tier boundaries match spec");

        // 4. Pure printable ASCII Chat Scorecard (fresh, realistic, and adversarial int.MaxValue + Unicode/newlines)
        static bool IsValidScorecard(string s) =>
            s.Length is >= 1 and <= HealerStats.MaxScorecardLength
            && !s.Contains('\n') && !s.Contains('\r')
            && s.All(c => c is >= (char)0x20 and <= (char)0x7E);

        string freshCard = HealerStats.FormatChatScorecard(new Settings());
        Assert(IsValidScorecard(freshCard) && freshCard.Contains("Initiate: 0 saved"), "fresh scorecard is valid printable ASCII <= 185 chars");

        string richCard = HealerStats.FormatChatScorecard(stats);
        Assert(IsValidScorecard(richCard) && richCard.Contains("1% Club:") && richCard.Contains("Closest: Rogue"),
            "populated scorecard includes 1% Club and Closest Call in pure ASCII <= 185 chars");

        string adversarialCard = HealerStats.FormatChatScorecard(new Settings
        {
            PeopleSaved = int.MaxValue,
            CurrentSaveStreak = int.MaxValue,
            BestSaveStreak = int.MaxValue,
            OnePercentClubSaves = int.MaxValue,
            ClosestCallPlayerName = "🔥\r\n" + new string('Z', 90) + " — • ‘Tank’",
            ClosestCallPreHealPercent = 99.99,
            ClosestCallPreHealHp = int.MaxValue,
            BestReflexMs = 9999,
            AvgReflexMs = 9999,
            ReflexSampleCount = int.MaxValue,
            BiggestOverkillSaved = int.MaxValue
        });
        Assert(IsValidScorecard(adversarialCard), $"adversarial scorecard stays pure printable ASCII <= 185 chars (len={adversarialCard.Length})");
    }

    private static void TestHotkeyMatcherAndDeduplication()
    {
        var matcher = new HotkeyMatcher(0.25);
        var togglePlugin = new HotkeyBinding(0x4B, true, true, false);
        var focus = new HotkeyBinding(0x48, true, true, false);
        var toggle = new HotkeyBinding(0x4A, true, true, false);
        var critical = new HotkeyBinding(0x54, true, true, false);

        Assert(togglePlugin.Format() == "Ctrl+Shift+K", "Ctrl+Shift+K format");
        Assert(focus.Format() == "Ctrl+Shift+H", "Ctrl+Shift+H format");
        Assert(toggle.Format() == "Ctrl+Shift+J", "Ctrl+Shift+J format");
        Assert(critical.Format() == "Ctrl+Shift+T", "Ctrl+Shift+T format");
        Assert(new HotkeyBinding(0x70, false, false, true).Format() == "Alt+F1"
               && new HotkeyBinding(0x7B, true, false, false).Format() == "Ctrl+F12"
               && new HotkeyBinding(0x35, true, false, false).Format() == "Ctrl+5"
               && new HotkeyBinding(0x63, false, true, false).Format() == "Shift+Num3",
            "Format supports function keys, digits, and numpad keys");
        Assert(HotkeyBinding.Empty.Format() == "None", "Empty hotkey formats as None");

        Assert(HotkeyMatcher.Matches(focus, 0x48, true, true, false), "exact chord matches");
        Assert(!HotkeyMatcher.Matches(focus, 0x48, true, false, false), "missing Shift modifier rejected");
        Assert(!HotkeyMatcher.Matches(focus, 0x48, true, true, true), "extra Alt modifier rejected");
        Assert(!HotkeyMatcher.Matches(HotkeyBinding.Empty, 0x48, true, true, false), "empty binding never matches");
        Assert(HotkeyMatcher.IsModifierKey(0x11) && HotkeyMatcher.IsModifierKey(0x5B) && !HotkeyMatcher.Matches(new HotkeyBinding(0x11, true, false, false), 0x11, true, false, false),
            "modifier and Win virtual keys rejected");

        Assert(matcher.ShouldTrigger(togglePlugin, 0x4B, true, true, false, 10.0), "first TogglePlugin hotkey trigger succeeds");
        Assert(!matcher.ShouldTrigger(togglePlugin, 0x4B, true, true, false, 10.10), "duplicate trigger within 250ms deduplicated");
        Assert(matcher.ShouldTrigger(togglePlugin, 0x4B, true, true, false, 10.26), "trigger after 250ms dedupe window succeeds");

        Assert(matcher.UpdatePollKeyState(0x48, true), "poll rising edge returns true");
        Assert(!matcher.UpdatePollKeyState(0x48, true), "held key in poll does not re-fire");
        Assert(!matcher.UpdatePollKeyState(0x48, false), "key release clears held state");
        Assert(matcher.UpdatePollKeyState(0x48, true), "pressing again after release triggers rising edge");

        Assert(matcher.UpdateSdkKeyState(0x4B, true), "SDK KeyDown rising edge accepted");
        Assert(!matcher.UpdateSdkKeyState(0x4B, true), "SDK auto-repeat while held suppressed");
        matcher.ReleaseSdkKey(0x4B);
        Assert(matcher.UpdateSdkKeyState(0x4B, true), "SDK KeyUp allows subsequent press");
    }

    private static void TestTargetPolicyRules()
    {
        Assert(TargetPolicy.PartyActionForSlot(0) == "TARGET_SELF_KEY", "slot 0 maps to TARGET_SELF_KEY");
        Assert(TargetPolicy.PartyActionForSlot(1) == "TARGET_FELLOW_1_KEY", "slot 1 maps to TARGET_FELLOW_1_KEY");
        Assert(TargetPolicy.PartyActionForSlot(12) == "TARGET_FELLOW_12_KEY", "slot 12 maps to TARGET_FELLOW_12_KEY");
        Assert(TargetPolicy.PartyActionForSlot(13) is null && TargetPolicy.PartyActionForSlot(-1) is null, "slot -1 and > 12 have no party action");

        Assert(TargetPolicy.Evaluate(42, "Alice", 1, true, true, 0, TargetMethod.Off, true, 0).Action == TargetActionKind.None,
            "TargetMethod.Off always returns None");
        Assert(TargetPolicy.Evaluate(0, "Invalid", 1, true, true, 0, TargetMethod.Auto, true, 0).Action == TargetActionKind.None,
            "target ID 0 rejected");
        Assert(TargetPolicy.Evaluate(ulong.MaxValue, "Invalid", 1, true, true, 0, TargetMethod.Auto, true, 0).Action == TargetActionKind.None,
            "target ID ulong.MaxValue rejected");
        Assert(TargetPolicy.Evaluate(42, "Alice", 1, true, true, 42, TargetMethod.Auto, true, 0).Action == TargetActionKind.None,
            "already selected target skipped");
        Assert(TargetPolicy.Evaluate(42, "Alice", 1, true, true, 0, TargetMethod.Auto, false, 1.5).Action == TargetActionKind.None,
            "cooldown blocks non-bypassed auto-targeting");
        Assert(TargetPolicy.Evaluate(42, "Alice", 1, true, true, 0, TargetMethod.Auto, true, 1.5).Action == TargetActionKind.SdkSelectObject,
            "bypassCooldown overrides remaining cooldown");
        Assert(TargetPolicy.Evaluate(42, "Alice", 1, false, false, 0, TargetMethod.SdkSelectOnly, true, 0).Action == TargetActionKind.None,
            "missing/deleted entity rejected in SdkSelectOnly");
        Assert(TargetPolicy.Evaluate(42, "Alice", 1, false, true, 0, TargetMethod.Auto, false, 0).Action == TargetActionKind.PartyKeybind,
            "Auto falls back to bound party keybind when entity out of range");
        Assert(TargetPolicy.Evaluate(42, "Alice", 7, false, false, 0, TargetMethod.PartyKeyOnly, true, 0).Action == TargetActionKind.None,
            "unbound party key slot rejected in PartyKeyOnly");
        Assert(TargetPolicy.Evaluate(99, "Outsider", -1, false, true, 0, TargetMethod.PartyKeyOnly, true, 0).Action == TargetActionKind.None
               && TargetPolicy.Evaluate(99, "Outsider", -1, false, true, 0, TargetMethod.Auto, true, 0).Action == TargetActionKind.None,
            "external focused player (slot -1) out of range has no party key fallback");

        // TargetPolicy.EvaluateRestore rules (cooldown-free, dead-corpse rejection, SDK & party fallback)
        Assert(TargetPolicy.EvaluateRestore(900, "Boss", -1, true, false, false, 2, TargetMethod.Off) is { Action: TargetActionKind.None, Status: "Targeting off" },
            "EvaluateRestore rejects TargetMethod.Off");
        Assert(TargetPolicy.EvaluateRestore(0, "Boss", -1, true, false, false, 2, TargetMethod.Auto) is { Action: TargetActionKind.None, Status: "No valid target ID" }
               && TargetPolicy.EvaluateRestore(ulong.MaxValue, "Boss", -1, true, false, false, 2, TargetMethod.Auto) is { Action: TargetActionKind.None, Status: "No valid target ID" },
            "EvaluateRestore rejects 0 and ulong.MaxValue target IDs");
        Assert(TargetPolicy.EvaluateRestore(900, "Boss", -1, true, false, false, 900, TargetMethod.Auto) is { Action: TargetActionKind.None, Status: "Already targeting Boss" },
            "EvaluateRestore skips already-selected target");
        Assert(TargetPolicy.EvaluateRestore(900, "Boss", -1, true, isDeadNonPlayer: true, false, 2, TargetMethod.Auto) is { Action: TargetActionKind.None, Status: "Original target Boss is dead" },
            "EvaluateRestore rejects dead non-player monster corpse");
        Assert(TargetPolicy.EvaluateRestore(900, "Boss", -1, true, isDeadNonPlayer: false, false, 2, TargetMethod.Auto) is { Action: TargetActionKind.SdkSelectObject, TargetId: 900, Status: "Restored target: Boss" }
               && TargetPolicy.Evaluate(900, "Boss", -1, true, false, 2, TargetMethod.Auto, bypassCooldown: false, cooldownRemainingSeconds: 2.5).Action == TargetActionKind.None,
            "EvaluateRestore selects live entity via SDK immediately without cooldown gating");
        Assert(TargetPolicy.EvaluateRestore(900, "   ", -1, true, false, false, 2, TargetMethod.Auto).Status == "Restored target: previous target",
            "EvaluateRestore falls back to 'previous target' when name is blank");
        Assert(TargetPolicy.EvaluateRestore(42, "Tank", 1, entityInRange: false, isDeadNonPlayer: false, partyKeyBound: true, currentSelectedId: 2, TargetMethod.Auto)
               is { Action: TargetActionKind.PartyKeybind, PartyActionName: "TARGET_FELLOW_1_KEY", Status: "Restored target: Tank (TARGET_FELLOW_1_KEY)" },
            "EvaluateRestore falls back to bound party keybind when ally entity is out of range");
        Assert(TargetPolicy.EvaluateRestore(42, "Tank", 1, entityInRange: false, isDeadNonPlayer: false, partyKeyBound: true, currentSelectedId: 2, TargetMethod.SdkSelectOnly)
               is { Action: TargetActionKind.None, Status: "Original target Tank unavailable" },
            "EvaluateRestore honors SdkSelectOnly when entity is out of range");
        Assert(TargetPolicy.EvaluateRestore(42, "Tank", 2, entityInRange: true, isDeadNonPlayer: false, partyKeyBound: true, currentSelectedId: 3, TargetMethod.PartyKeyOnly)
               is { Action: TargetActionKind.PartyKeybind, PartyActionName: "TARGET_FELLOW_2_KEY", Status: "Restored target: Tank (TARGET_FELLOW_2_KEY)" }
               && TargetPolicy.EvaluateRestore(900, "Boss", -1, entityInRange: true, isDeadNonPlayer: false, partyKeyBound: true, currentSelectedId: 3, TargetMethod.PartyKeyOnly)
               is { Action: TargetActionKind.None, Status: "Original target Boss unavailable" },
            "EvaluateRestore honors PartyKeyOnly for party slots and rejects non-party targets");
    }

    private static void TestTargetRestoreTracker()
    {
        var settings = new Settings
        {
            HpThresholdPercent = 50,
            RecoveryHysteresisPercent = 3,
            MinHealDelta = 5,
            RestorePreviousTargetAfterHeal = true,
            RestoreTargetDelaySeconds = 0.2
        };
        int recoverAt = 53;

        // 1. Invalid prior targets leave tracker inactive; blank prior name defaults cleanly.
        var tracker = new TargetRestoreTracker();
        var aliceLow = new WatchedMemberSnapshot(2, "Alice", 60, 200, 1, true, false);
        tracker.RecordSwitch(0, "None", -1, aliceLow, recoverAt, 1.0);
        Assert(!tracker.IsActive, "priorSelectedId == 0 does not arm TargetRestoreTracker");
        tracker.RecordSwitch(ulong.MaxValue, "Invalid", -1, aliceLow, recoverAt, 1.0);
        Assert(!tracker.IsActive, "priorSelectedId == ulong.MaxValue does not arm TargetRestoreTracker");
        tracker.RecordSwitch(2, "Alice", 1, aliceLow, recoverAt, 1.0);
        Assert(!tracker.IsActive, "priorSelectedId == switchedTo.Id does not arm TargetRestoreTracker");

        // 2. Standard Boss -> Alice -> healed >= threshold+hysteresis -> RestoreTargetDelaySeconds -> Boss (one-shot).
        tracker.RecordSwitch(900, "Raid Boss", -1, aliceLow, recoverAt, 10.0);
        Assert(tracker.IsActive, "valid Boss -> Alice switch arms TargetRestoreTracker");
        Assert(tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 2, false, true, 10.1) is null,
            "unhealed 30% player does not restore");
        var alice52 = new WatchedMemberSnapshot(2, "Alice", 104, 200, 1, true, false); // 52% < 53%
        Assert(tracker.EvaluateRestore(new[] { alice52 }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 2, false, true, 10.4) is null,
            "52% below 53% recovery hysteresis does not start restore delay");
        var aliceHealed = new WatchedMemberSnapshot(2, "Alice", 120, 200, 1, true, false); // 60% >= 53%
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 10.6) is null,
            "healed tick t=10.6 starts 0.2s restore countdown without restoring immediately");
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 10.75) is null,
            "before 0.2s delay elapses (0.15s), restore stays pending");
        var restored = tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 10.81);
        Assert(restored is { TargetId: 900, TargetName: "Raid Boss", PartySlotIndex: -1, ExpectedCurrentTargetId: 2 } && !tracker.IsActive,
            "once healed and 0.2s delay elapses, returns original Boss candidate with ExpectedCurrentTargetId and resets");
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 10.9) is null,
            "completed restore is one-shot and does not re-fire");

        // 3. Multi-injury chaining (Boss -> Alice -> Bob -> Boss), unsettled grace chaining, and direct return to original.
        var bobLow = new WatchedMemberSnapshot(3, "Bob", 30, 200, 2, true, false);
        var bobHealed = new WatchedMemberSnapshot(3, "Bob", 180, 200, 2, true, false);
        tracker.RecordSwitch(900, "", -1, aliceLow, recoverAt, 20.0);
        _ = tracker.EvaluateRestore(new[] { aliceLow, bobLow }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 3, false, true, 20.2);
        tracker.RecordSwitch(2, "Alice", 1, bobLow, recoverAt, 21.0); // chain from Alice -> Bob
        Assert(tracker.EvaluateRestore(new[] { aliceHealed, bobLow }, settings, currentSelectedId: 3, BannerSeverity.LowHp, 3, false, true, 21.5) is null,
            "chained Boss -> Alice -> Bob waits for Bob to be healed even after Alice recovers");
        _ = tracker.EvaluateRestore(new[] { aliceHealed, bobHealed }, settings, currentSelectedId: 3, BannerSeverity.None, null, false, true, 22.0);
        var chainedRestore = tracker.EvaluateRestore(new[] { aliceHealed, bobHealed }, settings, currentSelectedId: 3, BannerSeverity.None, null, false, true, 22.25);
        Assert(chainedRestore is { TargetId: 900, TargetName: "previous target", PartySlotIndex: -1 },
            "chained Boss -> Alice -> Bob restores original Boss (with default name fallback) rather than intermediate Alice");

        // Unsettled MMF grace chaining (priorSelectedId still Boss within <= 0.8s) preserves Boss.
        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 25.0);
        tracker.RecordSwitch(900, "Boss", -1, bobLow, recoverAt, 25.3);
        _ = tracker.EvaluateRestore(new[] { aliceHealed, bobHealed }, settings, currentSelectedId: 3, BannerSeverity.None, null, false, true, 25.5);
        Assert(tracker.EvaluateRestore(new[] { aliceHealed, bobHealed }, settings, currentSelectedId: 3, BannerSeverity.None, null, false, true, 25.75) is { TargetId: 900, TargetName: "Boss" },
            "unsettled chain within SelectionSettleGraceSeconds preserves original Boss target");

        // Switching directly back to _originalTargetId clears tracker cleanly.
        tracker.RecordSwitch(2, "Alice", 1, bobLow, recoverAt, 26.0);
        tracker.RecordSwitch(3, "Bob", 2, aliceLow, recoverAt, 26.5);
        Assert(!tracker.IsActive, "plugin switching back to _originalTargetId resets tracker");

        // 4. Universal healing-priority hold (holds regardless of AutoTargetOnAlert and even if banner timed out while ally needs heal).
        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 30.0);
        _ = tracker.EvaluateRestore(new[] { aliceHealed, bobLow }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 3, false, true, 30.2);
        Assert(tracker.EvaluateRestore(new[] { aliceHealed, bobLow }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 3, false, true, 31.0) is null && tracker.IsActive,
            "holds restore while another watched ally (Bob) is actively alerting with AutoTargetOnAlert=true");
        var manualOnlySettings = settings.Copy();
        manualOnlySettings.AutoTargetOnAlert = false;
        Assert(tracker.EvaluateRestore(new[] { aliceHealed, bobLow }, manualOnlySettings, currentSelectedId: 2, BannerSeverity.LowHp, 3, false, true, 31.1) is null && tracker.IsActive,
            "universal hold blocks restore even when AutoTargetOnAlert=false while any alert or low ally exists");
        Assert(tracker.EvaluateRestore(new[] { aliceHealed, bobLow }, manualOnlySettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 31.2) is null && tracker.IsActive,
            "universal hold blocks restore when MaxAlertSeconds/DeadAlertSeconds muted banner but watched ally is still <= threshold");
        var bobTrulyDead = new WatchedMemberSnapshot(3, "Bob", -15, 200, 2, true, IsDeadOrDown: true, IsTrulyDead: true);
        Assert(tracker.EvaluateRestore(new[] { aliceHealed, bobTrulyDead }, manualOnlySettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 31.3) is { TargetId: 900 },
            "truly dead corpse does not block restoring Boss once all living watched allies are healthy");

        // 5. Tight MMF settle grace (only _originalTargetId or _switchedPlayerId valid <= 0.8s) vs manual override.
        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 40.0);
        Assert(tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 900, BannerSeverity.LowHp, 2, false, true, 40.6) is null && tracker.IsActive,
            "unsettled selection still on _originalTargetId within 0.8s grace period stays active");
        Assert(tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 900, BannerSeverity.LowHp, 2, false, true, 40.85) is null && !tracker.IsActive,
            "selection failing to settle on switched player within 0.8s cancels restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 41.0);
        Assert(tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 0, BannerSeverity.LowHp, 2, false, true, 41.1) is null && !tracker.IsActive,
            "clearing target (0) during unsettled grace window cancels restore immediately");
        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 41.5);
        Assert(tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 777, BannerSeverity.LowHp, 2, false, true, 41.6) is null && !tracker.IsActive,
            "clicking third entity during unsettled grace window cancels restore immediately");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 42.0);
        _ = tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 2, false, true, 42.1); // settled
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 777, BannerSeverity.None, null, false, true, 42.3) is null && !tracker.IsActive,
            "manual target change after settling cancels restore immediately");

        // 6. Manual hotkey top-off above threshold waits for >= MinHealDelta or full 100% MaxHP.
        var alice80 = new WatchedMemberSnapshot(2, "Alice", 160, 200, 1, true, false); // 80% >= 53%
        var aliceRegen = new WatchedMemberSnapshot(2, "Alice", 164, 200, 1, true, false); // +4 < MinHealDelta(5)
        var aliceTopped = new WatchedMemberSnapshot(2, "Alice", 170, 200, 1, true, false); // +10 >= 5
        tracker.RecordSwitch(900, "Boss", -1, alice80, recoverAt, 50.0);
        Assert(tracker.EvaluateRestore(new[] { alice80 }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 50.5) is null,
            "manual switch to 80% ally does not prematurely restore before heal lands");
        Assert(tracker.EvaluateRestore(new[] { aliceRegen }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 51.0) is null,
            "passive +4 regen (< MinHealDelta 5) does not trigger top-off restore");
        _ = tracker.EvaluateRestore(new[] { aliceTopped }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 51.2);
        Assert(tracker.EvaluateRestore(new[] { aliceTopped }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 51.45) is { TargetId: 900 },
            "manual top-off >= MinHealDelta restores original target after delay");

        var alice99 = new WatchedMemberSnapshot(2, "Alice", 198, 200, 1, true, false);
        var aliceFull = new WatchedMemberSnapshot(2, "Alice", 200, 200, 1, true, false);
        tracker.RecordSwitch(900, "Boss", -1, alice99, recoverAt, 55.0);
        _ = tracker.EvaluateRestore(new[] { aliceFull }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 55.2);
        Assert(tracker.EvaluateRestore(new[] { aliceFull }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 55.45) is { TargetId: 900 },
            "manual top-off reaching 100% MaxHP (+2 < MinHealDelta) restores original target");

        // 7. Damage dip during RestoreTargetDelaySeconds resets countdown; foregroundAllowed=false holds without resetting.
        var delaySettings = settings.Copy();
        delaySettings.RestoreTargetDelaySeconds = 0.5;
        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 60.0);
        _ = tracker.EvaluateRestore(new[] { aliceHealed }, delaySettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 60.2); // healedSince = 60.2
        Assert(tracker.EvaluateRestore(new[] { aliceLow }, delaySettings, currentSelectedId: 2, BannerSeverity.LowHp, 2, false, true, 60.5) is null && tracker.IsActive,
            "dip back below threshold during delay keeps tracker armed and resets countdown");
        _ = tracker.EvaluateRestore(new[] { aliceHealed }, delaySettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 60.6); // healedSince = 60.6
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, delaySettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 60.9) is null,
            "0.3s after re-heal (< 0.5s delay, despite 0.7s since first heal) does not restore early");
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, delaySettings, currentSelectedId: 2, BannerSeverity.None, null, false, foregroundAllowed: false, 61.15) is null && tracker.IsActive,
            "foregroundAllowed=false holds ready restore without cancelling");
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, delaySettings, currentSelectedId: 2, BannerSeverity.None, null, false, foregroundAllowed: true, 61.2) is { TargetId: 900 },
            "foregroundAllowed=true completes held restore");

        // 8. Incapacitated stays armed; town, disconnect, true death, disabled settings, and >30s window cancel.
        var aliceIncap = new WatchedMemberSnapshot(2, "Alice", -5, 200, 1, true, IsDeadOrDown: true, IsTrulyDead: false);
        tracker.RecordSwitch(900, "Boss", -1, aliceIncap, recoverAt, 70.0);
        Assert(tracker.EvaluateRestore(new[] { aliceIncap }, settings, currentSelectedId: 2, BannerSeverity.CriticalDown, 2, false, true, 70.5) is null && tracker.IsActive,
            "incapacitated (-5 HP, IsTrulyDead=false) ally stays armed waiting for heal");

        var aliceDead = new WatchedMemberSnapshot(2, "Alice", -12, 200, 1, true, IsDeadOrDown: true, IsTrulyDead: true);
        Assert(tracker.EvaluateRestore(new[] { aliceDead }, settings, currentSelectedId: 2, BannerSeverity.CriticalDown, 2, false, true, 71.0) is null && !tracker.IsActive,
            "IsTrulyDead cancels active target restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 72.0);
        var aliceOffline = new WatchedMemberSnapshot(2, "Alice", 60, 200, 1, Connected: false, false);
        Assert(tracker.EvaluateRestore(new[] { aliceOffline }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 72.2) is null && !tracker.IsActive,
            "disconnected player cancels active target restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 73.0);
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 2, BannerSeverity.None, null, inTown: true, true, 73.5) is null && !tracker.IsActive,
            "entering town cancels active target restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 74.0);
        var noRestoreSettings = settings.Copy();
        noRestoreSettings.RestorePreviousTargetAfterHeal = false;
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, noRestoreSettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 74.5) is null && !tracker.IsActive,
            "RestorePreviousTargetAfterHeal=false cancels active target restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 75.0);
        var pluginOffSettings = settings.Copy();
        pluginOffSettings.PluginEnabled = false;
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, pluginOffSettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 75.5) is null && !tracker.IsActive,
            "PluginEnabled=false cancels active target restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 76.0);
        var targetOffSettings = settings.Copy();
        targetOffSettings.TargetingMethod = TargetMethod.Off;
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, targetOffSettings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 76.5) is null && !tracker.IsActive,
            "TargetingMethod.Off cancels active target restore");

        tracker.RecordSwitch(900, "Boss", -1, aliceLow, recoverAt, 100.0);
        _ = tracker.EvaluateRestore(new[] { aliceLow }, settings, currentSelectedId: 2, BannerSeverity.LowHp, 2, false, true, 100.2);
        Assert(tracker.EvaluateRestore(new[] { aliceHealed }, settings, currentSelectedId: 2, BannerSeverity.None, null, false, true, 130.1) is null && !tracker.IsActive,
            "exceeding 30s MaxRestoreWindowSeconds expires and cancels target restore");

        // 9. Immediate cooldown-release helper IsPreviousTargetHealedOrGone.
        Assert(!TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceLow }, 0, recoverAt)
               && !TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceLow }, ulong.MaxValue, recoverAt),
            "IsPreviousTargetHealedOrGone rejects invalid 0 and ulong.MaxValue IDs");
        Assert(!TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceLow }, 2, recoverAt)
               && !TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceIncap }, 2, recoverAt),
            "IsPreviousTargetHealedOrGone stays false while prior ally is still low or incapacitated");
        Assert(TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceHealed }, 2, recoverAt)
               && TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceOffline }, 2, recoverAt)
               && TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { aliceDead }, 2, recoverAt)
               && TargetRestoreTracker.IsPreviousTargetHealedOrGone(Array.Empty<WatchedMemberSnapshot>(), 2, recoverAt),
            "IsPreviousTargetHealedOrGone releases cooldown once prior ally is healed, offline, truly dead, or gone");
    }

    private static void TestSettingsValidationPersistenceAndFonts()
    {
        var invalid = new Settings
        {
            Mode = (TrackingMode)99,
            TargetingMethod = (TargetMethod)99,
            HpThresholdPercent = 1,
            RecoveryHysteresisPercent = 99,
            DeadAlertSeconds = -5,
            MaxAlertSeconds = 999,
            FontSizePixels = 999,
            BannerOpacity = 10,
            FlashIntervalMs = 10,
            LowHpBgHex = "not-hex",
            CriticalBorderHex = "#abc",
            SaveWindowSeconds = double.NaN,
            SelfCastWindowSeconds = 99.0,
            MinHealDelta = 0,
            HudX = double.NaN,
            HudY = 2.5,
            StatusFontSizePixels = 2,
            StatusHudX = -1.0,
            StatusHudY = double.NaN,
            PeopleSaved = -7,
            CurrentSaveStreak = 5,
            BestSaveStreak = 2,
            ClosestCallPlayerName = "Ghost",
            ClosestCallPreHealHp = 0,
            ClosestCallPreHealPercent = 40.0,
            ReflexSampleCount = 0,
            BestReflexMs = 300,
            AvgReflexMs = 300,
            AutoTargetCooldownSeconds = double.PositiveInfinity,
            RestoreTargetDelaySeconds = double.NaN,
            FocusTargetHotkey = new HotkeyBinding(0xFFFF, true, false, false),
            ToggleModeHotkey = new HotkeyBinding(0x11, true, false, false)
        };
        invalid.Validate();
        Assert(invalid.Mode == TrackingMode.Party && invalid.TargetingMethod == TargetMethod.Auto, "invalid enums reset to defaults");
        Assert(invalid.HpThresholdPercent == 5 && invalid.RecoveryHysteresisPercent == 20 && invalid.MaxAlertSeconds == 120,
            "threshold, hysteresis, and MaxAlertSeconds clamped");
        Assert(invalid.DeadAlertSeconds == 0 && invalid.FontSizePixels == 140 && invalid.BannerOpacity == 20 && invalid.FlashIntervalMs == 100,
            "dead alert, font, opacity (min 20), and flash interval clamped");
        Assert(invalid.LowHpBgHex == Settings.DefaultLowHpBgHex && invalid.CriticalBorderHex == "#AABBCC"
               && Settings.NormalizeHexColor("ff00aa", "#000000") == "#FF00AA",
            "NormalizeHexColor expands 3-digit/6-digit hex and falls back on invalid strings");
        invalid.LowHpBgHex = "#112233";
        invalid.ResetBannerColors();
        Assert(invalid.LowHpBgHex == Settings.DefaultLowHpBgHex && invalid.CriticalBorderHex == Settings.DefaultCriticalBorderHex,
            "ResetBannerColors restores all 6 default banner hex colors");
        Assert(invalid.SaveWindowSeconds == 5.0 && invalid.SelfCastWindowSeconds == 15.0 && invalid.MinHealDelta == 1,
            "SaveWindowSeconds, SelfCastWindowSeconds, and MinHealDelta clamped/sanitized");
        Assert(invalid.HudX == 0.50 && invalid.HudY == 1.0 && invalid.AutoTargetCooldownSeconds == 3.0 && invalid.RestoreTargetDelaySeconds == 0.2,
            "HudX, HudY, cooldown, and RestoreTargetDelaySeconds NaN clamped/sanitized");
        var negDelay = new Settings { RestoreTargetDelaySeconds = -2.0 };
        var highDelay = new Settings { RestoreTargetDelaySeconds = 9.5 };
        negDelay.Validate();
        highDelay.Validate();
        Assert(negDelay.RestoreTargetDelaySeconds == 0.0 && highDelay.RestoreTargetDelaySeconds == 5.0,
            "RestoreTargetDelaySeconds clamped to [0.0, 5.0]");
        Assert(invalid.StatusFontSizePixels == 9 && invalid.StatusHudX == 0.0 && invalid.StatusHudY == 0.76 && invalid.PeopleSaved == 0,
            "StatusFontSizePixels, StatusHudX, StatusHudY, and PeopleSaved clamped/sanitized");
        Assert(invalid.CurrentSaveStreak == 5 && invalid.BestSaveStreak == 5 && invalid.ClosestCallPlayerName == "" && invalid.BestReflexMs == 0,
            "Validate promotes BestSaveStreak >= CurrentSaveStreak and clears incomplete ClosestCall/Reflex records");
        Assert(invalid.FocusTargetHotkey.IsEmpty && invalid.ToggleModeHotkey.IsEmpty,
            "NormalizeHotkey clears out-of-range (>0xFE) and modifier-only VKs");

        foreach (int px in new[] { 18, 56, 140 })
            Assert(SettingsInput.TryFontSize(px.ToString(), out int parsed) && parsed == px, $"exact integer font size {px}px accepted");
        foreach (string bad in new[] { "", "17", "141", "36.5", "abc", "999999999999" })
            Assert(!SettingsInput.TryFontSize(bad, out _), $"invalid font size rejected: {bad}");

        foreach (int spx in new[] { 9, 14, 48 })
            Assert(SettingsInput.TryStatusFontSize(spx.ToString(), out int parsed) && parsed == spx, $"exact integer status font size {spx}px accepted");
        foreach (string bad in new[] { "", "8", "49", "14.5", "abc" })
            Assert(!SettingsInput.TryStatusFontSize(bad, out _), $"invalid status font size rejected: {bad}");

        string tempDir = Path.Combine(Path.GetTempPath(), "healers-helper-tests-" + Guid.NewGuid());
        try
        {
            var store = new SettingsStore(tempDir);
            var s = store.Load();
            s.PluginEnabled = false;
            s.Mode = TrackingMode.SinglePlayer;
            s.IncludeSelfInPartyMode = false;
            s.SuppressAlertsInTown = true;
            s.FocusedPlayerId = 12345;
            s.FocusedPlayerName = "Tanky";
            s.FontSizePixels = 72;
            s.BannerOpacity = 190;
            s.FlashBanner = false;
            s.DeadAlertSeconds = 9;
            s.MaxAlertSeconds = 18;
            s.SaveWindowSeconds = 7.5;
            s.SelfCastWindowSeconds = 4.5;
            s.MinHealDelta = 15;
            s.ShowSavedNotice = false;
            s.ShowRankOnStatusHud = false;
            s.ExcludeFromCapture = false;
            s.HudX = 0.25;
            s.HudY = 0.75;
            s.LowHpBgHex = "#123456";
            s.LowHpBorderHex = "#654321";
            s.CriticalBgHex = "#7A0019";
            s.CriticalBorderHex = "#FFCC33";
            s.BannerTextHex = "#F0F4FF";
            s.FlashAltBgHex = "#10141C";
            s.StatusHudEnabled = false;
            s.StatusFontSizePixels = 19;
            s.StatusHudX = 0.15;
            s.StatusHudY = 0.85;
            s.PeopleSaved = 17;
            s.CurrentSaveStreak = 4;
            s.BestSaveStreak = 9;
            s.ClosestCallPlayerName = "Rogue";
            s.ClosestCallPreHealHp = 3;
            s.ClosestCallPreHealPercent = 1.5;
            s.BiggestOverkillSaved = 420;
            s.OnePercentClubSaves = 5;
            s.BestReflexMs = 140;
            s.AvgReflexMs = 230;
            s.ReflexSampleCount = 6;
            s.AutoTargetCooldownSeconds = 4.5;
            s.RestorePreviousTargetAfterHeal = false;
            s.RestoreTargetDelaySeconds = 0.7;
            s.TogglePluginHotkey = new HotkeyBinding(0x50, true, true, false);
            s.ToggleBannerHotkey = new HotkeyBinding(0x42, true, true, false);
            s.FocusTargetHotkey = new HotkeyBinding(0x46, true, false, true);
            s.ResetSavedHotkey = new HotkeyBinding(0x52, true, true, false);
            s.CopyScorecardHotkey = new HotkeyBinding(0x43, true, true, false);
            store.Save(s);

            var reloaded = store.Load();
            Assert(!reloaded.PluginEnabled && reloaded.PeopleSaved == 17 && reloaded.CurrentSaveStreak == 4 && reloaded.BestSaveStreak == 9,
                "JSON round-trip preserves PluginEnabled, PeopleSaved, and streaks");
            Assert(!reloaded.IncludeSelfInPartyMode && reloaded.SuppressAlertsInTown && reloaded.MaxAlertSeconds == 18 && reloaded.BannerOpacity == 190 && !reloaded.FlashBanner,
                "JSON round-trip preserves extended alert and banner settings");
            Assert(reloaded.SaveWindowSeconds == 7.5 && reloaded.SelfCastWindowSeconds == 4.5 && reloaded.MinHealDelta == 15 && !reloaded.ShowSavedNotice && !reloaded.ShowRankOnStatusHud,
                "JSON round-trip preserves clutch save and rank display settings");
            Assert(reloaded.ClosestCallPlayerName == "Rogue" && reloaded.ClosestCallPreHealHp == 3 && reloaded.OnePercentClubSaves == 5 && reloaded.BestReflexMs == 140 && reloaded.ReflexSampleCount == 6,
                "JSON round-trip preserves ClosestCall, 1% Club, and Reflex records");
            Assert(reloaded.Mode == TrackingMode.SinglePlayer && reloaded.FocusedPlayerId == 12345 && reloaded.FocusedPlayerName == "Tanky",
                "JSON round-trip preserves tracking mode and focus target");
            Assert(reloaded.FontSizePixels == 72 && reloaded.DeadAlertSeconds == 9 && !reloaded.ExcludeFromCapture,
                "JSON round-trip preserves exact FontSizePixels, DeadAlertSeconds, and ExcludeFromCapture");
            Assert(!reloaded.StatusHudEnabled && reloaded.StatusFontSizePixels == 19 && reloaded.StatusHudX == 0.15 && reloaded.StatusHudY == 0.85,
                "JSON round-trip preserves StatusHud settings");
            Assert(reloaded.HudX == 0.25 && reloaded.HudY == 0.75 && reloaded.AutoTargetCooldownSeconds == 4.5
                   && !reloaded.RestorePreviousTargetAfterHeal && Math.Abs(reloaded.RestoreTargetDelaySeconds - 0.7) < 0.001
                   && reloaded.LowHpBgHex == "#123456" && reloaded.LowHpBorderHex == "#654321"
                   && reloaded.CriticalBgHex == "#7A0019" && reloaded.CriticalBorderHex == "#FFCC33"
                   && reloaded.BannerTextHex == "#F0F4FF" && reloaded.FlashAltBgHex == "#10141C",
                "JSON round-trip preserves HudX, HudY, AutoTargetCooldownSeconds, target restore settings, and all 6 banner hex colors");
            Assert(reloaded.TogglePluginHotkey == new HotkeyBinding(0x50, true, true, false)
                   && reloaded.ToggleBannerHotkey == new HotkeyBinding(0x42, true, true, false)
                   && reloaded.FocusTargetHotkey == new HotkeyBinding(0x46, true, false, true)
                   && reloaded.ResetSavedHotkey == new HotkeyBinding(0x52, true, true, false)
                   && reloaded.CopyScorecardHotkey == new HotkeyBinding(0x43, true, true, false),
                "JSON round-trip preserves all 7 hotkey bindings");
            Assert(reloaded.Copy().FontSizePixels == 72 && reloaded.Copy().PeopleSaved == 17 && reloaded.Copy().BestReflexMs == 140
                   && !reloaded.Copy().RestorePreviousTargetAfterHeal && Math.Abs(reloaded.Copy().RestoreTargetDelaySeconds - 0.7) < 0.001
                   && reloaded.Copy().LowHpBgHex == "#123456" && reloaded.Copy().ToggleBannerHotkey == new HotkeyBinding(0x42, true, true, false),
                "Copy preserves exact FontSizePixels, PeopleSaved, gamification stats, target restore, colors, and ToggleBannerHotkey");
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    private static void TestBannerPresentationAndPositioning()
    {
        var settings = new Settings { FontSizePixels = 64, FlashIntervalMs = 250 };
        var critView = new AlertBannerView(BannerSeverity.CriticalDown, TrackingMode.Party, "DOWN: Tank", "-5/200 HP — CRITICAL", 1, 2, "Tank", -2.5, 1, "", "");
        var lowView = new AlertBannerView(BannerSeverity.LowHp, TrackingMode.Party, "HEAL Alice (30%)", "60/200 HP", 1, 3, "Alice", 30.0, 2, "", "");
        var noticeView = new AlertBannerView(BannerSeverity.Notice, TrackingMode.Party, "MODE: PARTY", "Watching self and party/raid", 0, null, "", null, 2, "", "");
        var idleView = new AlertBannerView(BannerSeverity.None, TrackingMode.Party, "", "", 0, null, "", null, 2, "", "");

        var critOn = BannerPresentation.Compute(critView, settings, false, false, 0.0, 0.0);
        var critOff = BannerPresentation.Compute(critView, settings, false, false, 0.25, 0.0);
        var critOn2 = BannerPresentation.Compute(critView, settings, false, false, 0.50, 0.0);
        Assert(critOn.Visible && critOn.FlashOn && !critOff.FlashOn && critOn2.FlashOn, "CriticalDown alternates flash phase at FlashIntervalMs");
        Assert(critOn.BackgroundColorArgb == unchecked((int)0xF0960A14) && critOn.BackgroundColorArgb != critOff.BackgroundColorArgb && critOn.FontSizePixels == 64,
            "CriticalDown preserves exact default 235 opacity ARGB, changes colors across flash phases, and keeps integer font");

        // BannerOpacity scales background alpha monotonically (20 < 80 < 235 < 255) and FlashBanner = false keeps steady frame.
        var ultraDimFrame = BannerPresentation.Compute(critView, new Settings { BannerOpacity = 20 }, false, false, 0.0, 0.0);
        var dimFrame = BannerPresentation.Compute(critView, new Settings { BannerOpacity = 80 }, false, false, 0.0, 0.0);
        var fullFrame = BannerPresentation.Compute(critView, new Settings { BannerOpacity = 255 }, false, false, 0.0, 0.0);
        int alphaMin = (ultraDimFrame.BackgroundColorArgb >> 24) & 0xFF;
        int alphaDim = (dimFrame.BackgroundColorArgb >> 24) & 0xFF;
        int alphaDef = (critOn.BackgroundColorArgb >> 24) & 0xFF;
        int alphaFull = (fullFrame.BackgroundColorArgb >> 24) & 0xFF;
        Assert(alphaMin == 20 && alphaMin < alphaDim && alphaDim < alphaDef && alphaDef < alphaFull && alphaFull == 255,
            "BannerOpacity scales background alpha monotonically across 20..255");

        // Custom hex colors apply across both flash-on and flash-off phases while defaults stay exact.
        var customColors = new Settings
        {
            CriticalBgHex = "#220044",
            CriticalBorderHex = "#00FFCC",
            LowHpBgHex = "#004466",
            LowHpBorderHex = "#66FFEE",
            BannerTextHex = "#FFEEAA",
            FlashAltBgHex = "#121824"
        };
        var customCritOn = BannerPresentation.Compute(critView, customColors, false, false, 0.0, 0.0);
        var customCritOff = BannerPresentation.Compute(critView, customColors, false, false, 0.25, 0.0);
        var customLowOn = BannerPresentation.Compute(lowView, customColors, false, false, 0.0, 0.0);
        var customLowOff = BannerPresentation.Compute(lowView, customColors, false, false, 0.25, 0.0);
        Assert((customCritOn.BackgroundColorArgb & 0x00FFFFFF) == 0x220044
               && customCritOn.BorderColorArgb == unchecked((int)0xFF00FFCC)
               && customCritOn.TextColorArgb == unchecked((int)0xFFFFEEAA)
               && (customCritOff.BackgroundColorArgb & 0x00FFFFFF) == 0x121824
               && (customLowOn.BackgroundColorArgb & 0x00FFFFFF) == 0x004466
               && customLowOn.BorderColorArgb == unchecked((int)0xFF66FFEE)
               && (customLowOff.BackgroundColorArgb & 0x00FFFFFF) == 0x121824,
            "custom banner hex colors apply to CriticalDown and LowHp flash-on and flash-off frames");

        // HudEnabled = false suppresses all live severities while still allowing Preview (demo) and Move/Resize (editing).
        var bannerDisabled = new Settings { HudEnabled = false };
        Assert(!BannerPresentation.Compute(critView, bannerDisabled, false, false, 0.0, 0.0).Visible
               && !BannerPresentation.Compute(lowView, bannerDisabled, false, false, 0.0, 0.0).Visible
               && !BannerPresentation.Compute(noticeView, bannerDisabled, false, false, 0.0, 0.0).Visible
               && !BannerPresentation.Compute(idleView, bannerDisabled, false, false, 0.0, 0.0).Visible,
            "HudEnabled=false suppresses CriticalDown, LowHp, Notice, and Idle live banner frames");
        Assert(BannerPresentation.Compute(idleView, bannerDisabled, demo: true, editing: false, 0.0, 0.0).Visible
               && BannerPresentation.Compute(idleView, bannerDisabled, demo: false, editing: true, 0.0, 15.0).Visible,
            "HudEnabled=false still permits explicit Preview Banner and Move/Resize Banner on demand");

        // ClassifyEditHit classifies all 4 corners, all 4 edges, center Move, and outside None.
        Assert(BannerPresentation.ClassifyEditHit(500, 130, 5, 5) == BannerEditDragMode.ResizeTopLeft
               && BannerPresentation.ClassifyEditHit(500, 130, 495, 5) == BannerEditDragMode.ResizeTopRight
               && BannerPresentation.ClassifyEditHit(500, 130, 5, 125) == BannerEditDragMode.ResizeBottomLeft
               && BannerPresentation.ClassifyEditHit(500, 130, 495, 125) == BannerEditDragMode.ResizeBottomRight
               && BannerPresentation.ClassifyEditHit(500, 130, 5, 65) == BannerEditDragMode.ResizeLeft
               && BannerPresentation.ClassifyEditHit(500, 130, 495, 65) == BannerEditDragMode.ResizeRight
               && BannerPresentation.ClassifyEditHit(500, 130, 250, 5) == BannerEditDragMode.ResizeTop
               && BannerPresentation.ClassifyEditHit(500, 130, 250, 125) == BannerEditDragMode.ResizeBottom
               && BannerPresentation.ClassifyEditHit(500, 130, 250, 65) == BannerEditDragMode.Move
               && BannerPresentation.ClassifyEditHit(500, 130, -1, 65) == BannerEditDragMode.None,
            "ClassifyEditHit classifies all 4 corners, 4 edges, center move, and out-of-bounds");

        var steadySettings = new Settings { FlashBanner = false, FlashIntervalMs = 250 };
        var steadyAtHalf = BannerPresentation.Compute(critView, steadySettings, false, false, 0.25, 0.0);
        Assert(steadyAtHalf.FlashOn && steadyAtHalf.BackgroundColorArgb == critOn.BackgroundColorArgb,
            "FlashBanner=false holds steady non-flashing primary frame");

        var lowOn = BannerPresentation.Compute(lowView, settings, false, false, 0.0, 0.0);
        var lowOff = BannerPresentation.Compute(lowView, settings, false, false, 0.25, 0.0);
        Assert(lowOn.FlashOn && !lowOff.FlashOn && lowOn.BackgroundColorArgb != critOn.BackgroundColorArgb, "LowHp flashes with distinct amber/orange palette");

        var notice = BannerPresentation.Compute(noticeView, settings, false, false, 0.0, 0.0);
        Assert(notice.Visible && !notice.FlashOn && notice.PrimaryText == "MODE: PARTY", "Notice renders visible non-flashing banner");

        var editIdle = BannerPresentation.Compute(idleView, settings, false, true, 0.0, 12.2);
        Assert(editIdle.Visible && editIdle.PrimaryText == "DDO HEALER'S HELPER — DRAG TO POSITION"
               && editIdle.SecondaryText.Contains("13s") && editIdle.SecondaryText.Contains("64px") && editIdle.SecondaryText.Contains("235"),
            "Editing while idle renders drag/resize/wheel instructions with font size, opacity, and ceiling countdown");

        var hiddenIdle = BannerPresentation.Compute(idleView, settings, false, false, 0.0, 0.0);
        Assert(!hiddenIdle.Visible, "Idle non-editing non-demo frame is hidden");

        var demo = BannerPresentation.Compute(idleView, settings, true, false, 0.0, 0.0);
        Assert(demo.Visible && demo.FlashOn && demo.PrimaryText.Contains("PREVIEW"), "Demo preview renders flashing preview banner");

        Assert(BannerPresentation.ComputePosition(-1920, 0, 1920, 1080, 400, 120, 0.0, 0.0) == (-1920, 0),
            "ComputePosition supports negative monitor origin");
        Assert(BannerPresentation.ComputePosition(-1920, 0, 1920, 1080, 400, 120, 1.0, 1.0) == (-400, 960),
            "ComputePosition keeps banner inside bottom-right bounds");
    }

    private static void TestStatusHudPresentation()
    {
        var settings = new Settings { StatusFontSizePixels = 14, HpThresholdPercent = 50, Mode = TrackingMode.Party, ShowRankOnStatusHud = true };
        var normalView = new AlertBannerView(BannerSeverity.None, TrackingMode.Party, "", "", 0, null, "", null, 0, "", "", true, 3);
        var alertView = new AlertBannerView(BannerSeverity.LowHp, TrackingMode.Party, "HEAL Alice (30%)", "60/200 HP", 1, 2, "Alice", 30, 1, "", "", true, 3);

        var normal = StatusHudPresentation.Compute(normalView, settings, false, 0);
        Assert(normal.Visible && normal.FontSizePixels == 14 && !normal.ShowDragBox
               && normal.Text == "HEALER  PARTY <=50%  •  SAVED 3 (Field Medic)",
            "StatusHud normal Party formatting with prestige rank");

        var noRankSettings = settings.Copy();
        noRankSettings.ShowRankOnStatusHud = false;
        var noRank = StatusHudPresentation.Compute(normalView, noRankSettings, false, 0);
        Assert(noRank.Text == "HEALER  PARTY <=50%  •  SAVED 3",
            "StatusHud ShowRankOnStatusHud=false omits prestige rank cleanly");

        var alerting = StatusHudPresentation.Compute(alertView, settings, false, 0);
        Assert(alerting.Text == "HEALER  PARTY • ALERT  •  SAVED 3 (Field Medic)" && alerting.TextColorArgb != normal.TextColorArgb,
            "StatusHud Party alert formatting and distinct color");

        var focusSettings = new Settings { Mode = TrackingMode.SinglePlayer, FocusedPlayerName = "Tanky", HpThresholdPercent = 45, ShowRankOnStatusHud = true };
        var focusFrame = StatusHudPresentation.Compute(normalView with { PeopleSaved = 7 }, focusSettings, false, 0);
        Assert(focusFrame.Text == "HEALER  FOCUS: Tanky <=45%  •  SAVED 7 (Combat Healer)", "StatusHud SinglePlayer focus formatting");

        var pausedSettings = new Settings { Mode = TrackingMode.Off, ShowRankOnStatusHud = true };
        var pausedFrame = StatusHudPresentation.Compute(normalView with { PeopleSaved = 2 }, pausedSettings, false, 0);
        Assert(pausedFrame.Text == "HEALER  PAUSED  •  SAVED 2 (Field Medic)", "StatusHud paused formatting");

        var offSettings = new Settings { PluginEnabled = false, ShowRankOnStatusHud = true };
        var offFrame = StatusHudPresentation.Compute(normalView with { PluginEnabled = false }, offSettings, false, 0);
        Assert(offFrame.Visible && offFrame.Text == "HEALER  OFF", "StatusHud master-off formatting stays HEALER  OFF");

        var hiddenSettings = new Settings { StatusHudEnabled = false };
        Assert(!StatusHudPresentation.Compute(normalView, hiddenSettings, false, 0).Visible,
            "StatusHud hidden when StatusHudEnabled=false and not editing");
        var editingHidden = StatusHudPresentation.Compute(normalView, hiddenSettings, true, 9.1);
        Assert(editingHidden.Visible && editingHidden.ShowDragBox && editingHidden.DragHint == "Drag status • locks in 10s",
            "StatusHud drag mode forces visibility with drag box and hint");
    }

    private static void TestThreeStateTriageTempHpMuteAndRaidKeymap()
    {
        var state = new HealerState();
        var settings = new Settings { HpThresholdPercent = 50, DeadAlertSeconds = 6 };

        var self = new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false);
        var soulstone = new WatchedMemberSnapshot(2, "Wizard", -15, 200, 1, true, true, IsTrulyDead: true);
        var lowWithThp = new WatchedMemberSnapshot(3, "Barb", 80, 200, 2, true, false, TempHitPoints: 1000);
        var incap = new WatchedMemberSnapshot(4, "Tank", -4, 200, 3, true, true, IsTrulyDead: false);

        // 1. Incapacitated (healable) outranks BOTH Living Low HP and Dead Soulstone.
        var v1 = state.Evaluate(new[] { self, soulstone, lowWithThp, incap }, settings, 10.0);
        Assert(v1.Severity == BannerSeverity.CriticalDown && !v1.IsSoulstone && v1.AlertPlayerId == 4
               && v1.PrimaryText == "DOWN: Tank" && v1.SecondaryText.Contains("INCAP (HEALABLE)"),
            "3-state triage: Incapacitated outranks Living Low HP and Dead Soulstone");

        // 2. Living Low HP outranks Dead Soulstone so soulstones never steal priority from injured living allies.
        var v2 = state.Evaluate(new[] { self, soulstone, lowWithThp }, settings, 11.0);
        Assert(v2.Severity == BannerSeverity.LowHp && !v2.IsSoulstone && v2.AlertPlayerId == 3
               && v2.AlertTempHitPoints == 1000 && v2.SecondaryText.Contains("(+1000 THP)"),
            "3-state triage: Living Low HP outranks Dead Soulstone and displays +1000 THP badge");

        // 3. Dead Soulstone alone surfaces calm Spectral Violet + Bone-Silver non-flashing banner.
        var v3 = state.Evaluate(new[] { self, soulstone }, settings, 12.0);
        Assert(v3.Severity == BannerSeverity.CriticalDown && v3.IsSoulstone && v3.AlertPlayerId == 2
               && v3.PrimaryText == "DEAD — RAISE Wizard" && v3.SecondaryText.Contains("SOULSTONE • RAISE DEAD"),
            "3-state triage: Dead Soulstone formats RAISE DEAD alert with IsSoulstone=true");

        var soulFrame = BannerPresentation.Compute(v3, settings, demo: false, editing: false, 0.0, 0.0);
        var soulFrameLater = BannerPresentation.Compute(v3, settings, demo: false, editing: false, 0.25, 0.0);
        Assert(soulFrame.Visible && soulFrame.IsSoulstone && !soulFrame.FlashOn && !soulFrameLater.FlashOn
               && soulFrame.BackgroundColorArgb == BannerPresentation.SoulstoneBgArgb
               && soulFrame.BorderColorArgb == BannerPresentation.SoulstoneBorderArgb,
            "Dead Soulstone renders calm non-flashing Spectral Violet + Bone-Silver banner");

        // 3b. Bleed-out from timed-out Incapacitated (0 or negative HP within unconscious range) to Dead Soulstone triggers fresh DEAD — RAISE alert,
        //     then times out and stays latched even if corpse leaves entity bubble (IsTrulyDead=false) until revived (HP > 0).
        var bleedState = new HealerState();
        var bleedIncap = new[] { self, new WatchedMemberSnapshot(7, "Fighter", -5, 200, 1, true, true, IsTrulyDead: false) };
        var bleedDead = new[] { self, new WatchedMemberSnapshot(7, "Fighter", -15, 200, 1, true, true, IsTrulyDead: true) };
        var bleedCorpseOutBubble = new[] { self, new WatchedMemberSnapshot(7, "Fighter", -15, 200, 1, true, true, IsTrulyDead: false) };
        var bleedRevived = new[] { self, new WatchedMemberSnapshot(7, "Fighter", 120, 200, 1, true, false, IsTrulyDead: false) };
        Assert(bleedState.Evaluate(bleedIncap, settings, 50.0).PrimaryText == "DOWN: Fighter",
            "bleed-out starts with Incapacitated DOWN alert");
        Assert(bleedState.Evaluate(bleedIncap, settings, 57.0).Severity == BannerSeverity.None,
            "bleed-out suppresses Incapacitated alert after DeadAlertSeconds");
        var bleedSoulView = bleedState.Evaluate(bleedDead, settings, 58.0);
        Assert(bleedSoulView.Severity == BannerSeverity.CriticalDown && bleedSoulView.IsSoulstone && bleedSoulView.PrimaryText == "DEAD — RAISE Fighter",
            "bleed-out transition from timed-out Incapacitated to Dead Soulstone triggers fresh DEAD — RAISE alert");
        Assert(bleedState.Evaluate(bleedDead, settings, 65.0).Severity == BannerSeverity.None,
            "bleed-out Dead Soulstone suppresses after DeadAlertSeconds");
        Assert(bleedState.Evaluate(bleedCorpseOutBubble, settings, 66.0).Severity == BannerSeverity.None
               && bleedState.Evaluate(bleedDead, settings, 67.0).Severity == BannerSeverity.None,
            "latched Dead Soulstone leaving/re-entering entity bubble does not re-trigger RAISE alert");
        Assert(bleedState.Evaluate(bleedRevived, settings, 68.0).Severity == BannerSeverity.None
               && bleedState.Evaluate(bleedDead, settings, 69.0).IsSoulstone,
            "revival clears latched WasSoulstone so subsequent death alerts again");

        // 4. Temp HP effective-HP threshold toggle.
        var tempHpSettings = new Settings { HpThresholdPercent = 50, IncludeTempHpInThreshold = true };
        var shieldedView = new HealerState().Evaluate(new[] { self, lowWithThp }, tempHpSettings, 20.0);
        Assert(shieldedView.Severity == BannerSeverity.None,
            "IncludeTempHpInThreshold=true treats 80 HP + 1000 THP (>50% effective HP) as safe");

        var lowFrame = BannerPresentation.Compute(v2, settings, demo: false, editing: false, 0.0, 0.0);
        Assert(lowFrame.HpBarPercent.HasValue && Math.Abs(lowFrame.HpBarPercent.Value - 40.0) < 0.01 && lowFrame.TempHitPoints == 1000,
            "BannerFrame exposes HpBarPercent and TempHitPoints for spatial HP bar strip");
        var noBarFrame = BannerPresentation.Compute(v2, new Settings { ShowBannerHpBar = false }, demo: false, editing: false, 0.0, 0.0);
        Assert(!noBarFrame.HpBarPercent.HasValue, "ShowBannerHpBar=false disables spatial HP bar strip");

        // 5. Per-session mute excludes muted player (e.g. Pale Master undead shroud) from alerts and lowers triage rank.
        var paleMaster = new WatchedMemberSnapshot(5, "LichKing", 30, 200, 4, true, false);
        var mutedState = new HealerState();
        Assert(mutedState.Evaluate(new[] { self, paleMaster }, settings, 30.0, isMuted: m => m.Name == "LichKing").Severity == BannerSeverity.None,
            "per-session mute suppresses alerts for muted Pale Master / tank");

        var sorted = HealerState.SortForTriage(
            new[] { self, soulstone, lowWithThp, incap, paleMaster },
            settings,
            m => m.Id == 5);
        Assert(sorted.Length == 5
               && sorted[0].Id == 4 // Incap
               && sorted[1].Id == 3 // Living Low
               && sorted[2].Id == 1 // Living Healthy
               && sorted[3].Id == 2 // Dead Soulstone
               && sorted[4].Id == 5, // Muted
            "SortForTriage orders Incap -> Low -> Healthy -> Soulstone -> Muted");

        // 6. Raid Keymap Readiness (Slots 7-12).
        var noneBound = TargetPolicy.EvaluateRaidKeymapReadiness(_ => false);
        var halfBound = TargetPolicy.EvaluateRaidKeymapReadiness(a => a is "TARGET_FELLOW_7_KEY" or "TARGET_FELLOW_8_KEY" or "TARGET_FELLOW_9_KEY");
        var allBound = TargetPolicy.EvaluateRaidKeymapReadiness(_ => true);
        var offlineKeymap = TargetPolicy.EvaluateRaidKeymapReadiness(null);
        Assert(noneBound.BoundCount == 0 && noneBound.TotalCount == 6 && halfBound.BoundCount == 3
               && allBound.BoundCount == 6 && allBound.Summary.Contains("6/6 bound")
               && offlineKeymap.Summary.Contains("offline"),
            "EvaluateRaidKeymapReadiness accurately counts bound raid slots 7-12");
    }

    private static void TestLifeStatusEvaluatorAndFallbackDeathHp()
    {
        // 1. Disconnected always yields (false, false) regardless of LifeState or negative HP.
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(false, -500, 1000, true, LifeStatusEvaluator.LifeStateDead, true, true, 0, -200) == (false, false),
            "LifeStatusEvaluator: disconnected member returns (false, false)");

        // 2. Authoritative live LifeState: Incapacitated at -320 HP stays healable regardless of FallbackDeathHp (-200 or -10), cached bonus, or sticky dead flag.
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -320, 1200, true, LifeStatusEvaluator.LifeStateIncapacitated, true, true, 0, -200) == (true, false),
            "LifeStatusEvaluator: live LifeState.Incapacitated at -320 HP stays healable and ignores FallbackDeathHp=-200");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -950, 2000, true, LifeStatusEvaluator.LifeStateIncapacitated, false, false, 0, -10) == (true, false),
            "LifeStatusEvaluator: live LifeState.Incapacitated at -950 HP stays healable even with low FallbackDeathHp");

        // 3. Authoritative live LifeState.Dead at -45 HP stays TrulyDead even with FallbackDeathHp=-200 or 0 (disabled).
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -45, 1000, true, LifeStatusEvaluator.LifeStateDead, false, false, 500, -200) == (true, true),
            "LifeStatusEvaluator: live LifeState.Dead at -45 HP returns (true, true)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -45, 1000, true, LifeStatusEvaluator.LifeStateDead, false, false, null, 0) == (true, true),
            "LifeStatusEvaluator: live LifeState.Dead stays Dead even when FallbackDeathHp=0");

        // 4. Authoritative live LifeState.Alive: positive HP -> (false, false); 0 HP with maxHp > 0 -> (true, false).
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, 100, 1000, true, LifeStatusEvaluator.LifeStateAlive, false, true, null, -200) == (false, false),
            "LifeStatusEvaluator: live LifeState.Alive at positive HP returns (false, false)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, 0, 1000, true, LifeStatusEvaluator.LifeStateAlive, false, true, null, -200) == (true, false),
            "LifeStatusEvaluator: live LifeState.Alive at 0 HP returns (true, false)");

        // 5. Unavailable live LifeState (Undef=0 or null) with active soulstone property on live entity.
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -45, 1000, true, LifeStatusEvaluator.LifeStateUndef, true, false, 500, 0) == (true, true),
            "LifeStatusEvaluator: live entity with LifeState.Undef + soulstone property at <=0 HP returns (true, true)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, 0, 0, true, null, true, false, null, 0) == (true, true),
            "LifeStatusEvaluator: live entity with null LifeState + soulstone property at maxHp==0 returns (true, true)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, 150, 1000, true, LifeStatusEvaluator.LifeStateUndef, true, false, null, -200) == (false, false),
            "LifeStatusEvaluator: live entity with positive HP ignores stale soulstone property");

        // 6. Out of entity bubble: sticky wasConfirmedDead holds until HP > 0.
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -45, 1000, false, null, false, wasConfirmedDead: true, cachedIncapBonus: 500, fallbackDeathHp: 0) == (true, true),
            "LifeStatusEvaluator: out-of-bubble wasConfirmedDead stays sticky Dead at -45 HP even with FallbackDeathHp=0");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, 120, 1000, false, null, false, wasConfirmedDead: true, cachedIncapBonus: 0, fallbackDeathHp: -200) == (false, false),
            "LifeStatusEvaluator: out-of-bubble HP > 0 clears down/dead state even if wasConfirmedDead was true");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, 0, 0, false, null, false, wasConfirmedDead: true, cachedIncapBonus: null, fallbackDeathHp: -200) == (false, false),
            "LifeStatusEvaluator: out-of-bubble maxHp <= 0 returns (false, false)");

        // 7. Out of entity bubble: cached HitPoints_IncapacitatedBonus (-10 - bonus) takes precedence over FallbackDeathHp.
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -309, 1000, false, null, false, false, cachedIncapBonus: 300, fallbackDeathHp: -200) == (true, false),
            "LifeStatusEvaluator: cached HitPoints_IncapacitatedBonus=300 keeps -309 HP healable (> -310)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -310, 1000, false, null, false, false, cachedIncapBonus: 300, fallbackDeathHp: -200) == (true, true),
            "LifeStatusEvaluator: cached HitPoints_IncapacitatedBonus=300 marks -310 HP Dead (<= -10 - 300)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -9, 1000, false, null, false, false, cachedIncapBonus: 0, fallbackDeathHp: -200) == (true, false)
               && LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -10, 1000, false, null, false, false, cachedIncapBonus: 0, fallbackDeathHp: -200) == (true, true),
            "LifeStatusEvaluator: cached HitPoints_IncapacitatedBonus=0 uses -10 boundary (-9 healable, -10 dead)");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -5000, 1000, false, null, false, false, cachedIncapBonus: int.MaxValue, fallbackDeathHp: -200) == (true, false),
            "LifeStatusEvaluator: huge cachedIncapBonus does not overflow int");

        // 8. Out of entity bubble: configurable FallbackDeathHp (-200 default and 0 disabled).
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -199, 1000, false, null, false, false, null, -200) == (true, false),
            "LifeStatusEvaluator: FallbackDeathHp=-200 keeps -199 HP healable");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -200, 1000, false, null, false, false, null, -200) == (true, true),
            "LifeStatusEvaluator: FallbackDeathHp=-200 marks -200 HP Dead");
        Assert(LifeStatusEvaluator.EvaluateMemberLifeStatus(true, -750, 1000, false, null, false, false, null, 0) == (true, false),
            "LifeStatusEvaluator: FallbackDeathHp=0 (disabled) never infers death from negative HP alone");

        // 9. HealerState & StreakTracker treat deep negative Incapacitated (-320 HP, IsTrulyDead=false) as healable without resetting streak.
        var deepIncapMember = new WatchedMemberSnapshot(10, "DiehardTank", -320, 2000, 1, true, IsDeadOrDown: true, IsTrulyDead: false);
        var deepView = new HealerState().Evaluate(new[] { deepIncapMember }, new Settings(), 10.0);
        Assert(deepView.Severity == BannerSeverity.CriticalDown && !deepView.IsSoulstone
               && deepView.PrimaryText == "DOWN: DiehardTank" && deepView.SecondaryText.Contains("-320/2000 HP")
               && deepView.SecondaryText.Contains("INCAP (HEALABLE)"),
            "HealerState formats deep negative Incapacitated (-320 HP) as healable CriticalDown");
        var streakSettings = new Settings { CurrentSaveStreak = 5, BestSaveStreak = 5 };
        Assert(!new StreakTracker().ProcessWatched(new[] { deepIncapMember }, new[] { deepIncapMember }, true, false, streakSettings)
               && streakSettings.CurrentSaveStreak == 5,
            "StreakTracker preserves save streak when ally is Incapacitated at -320 HP");

        // 10. Settings.FallbackDeathHp default, Validate() clamping [-5000, 0], Copy(), JSON persistence, and /hh deathhp parser.
        var defSettings = new Settings();
        Assert(defSettings.FallbackDeathHp == -200, "Settings.FallbackDeathHp defaults to -200");
        var tooLow = new Settings { FallbackDeathHp = -9999 };
        var tooHigh = new Settings { FallbackDeathHp = 250 };
        tooLow.Validate();
        tooHigh.Validate();
        Assert(tooLow.FallbackDeathHp == -5000 && tooHigh.FallbackDeathHp == 0,
            "Settings.Validate clamps FallbackDeathHp to [-5000, 0]");
        Assert(new Settings { FallbackDeathHp = -350 }.Copy().FallbackDeathHp == -350,
            "Settings.Copy preserves FallbackDeathHp");

        Assert(SettingsInput.TryParseFallbackDeathHp("off", out int pOff) && pOff == 0
               && SettingsInput.TryParseFallbackDeathHp("OFF", out int pOffUpper) && pOffUpper == 0
               && SettingsInput.TryParseFallbackDeathHp("0", out int pZero) && pZero == 0
               && SettingsInput.TryParseFallbackDeathHp("350", out int pPos) && pPos == -350
               && SettingsInput.TryParseFallbackDeathHp("-350", out int pNeg) && pNeg == -350
               && SettingsInput.TryParseFallbackDeathHp("9000", out int pClampPos) && pClampPos == -5000
               && SettingsInput.TryParseFallbackDeathHp("-9000", out int pClampNeg) && pClampNeg == -5000
               && !SettingsInput.TryParseFallbackDeathHp("", out _)
               && !SettingsInput.TryParseFallbackDeathHp("abc", out _),
            "SettingsInput.TryParseFallbackDeathHp parses off/0/positive/negative with [-5000, 0] clamping");

        string dir = Path.Combine(Path.GetTempPath(), "healers-helper-deathhp-tests-" + Guid.NewGuid());
        try
        {
            var store = new SettingsStore(dir);
            var s = store.Load();
            Assert(s.FallbackDeathHp == -200, "SettingsStore loads default FallbackDeathHp=-200");
            s.FallbackDeathHp = -425;
            store.Save(s);
            Assert(store.Load().FallbackDeathHp == -425, "SettingsStore round-trips FallbackDeathHp=-425");
            s.FallbackDeathHp = 0;
            store.Save(s);
            Assert(store.Load().FallbackDeathHp == 0, "SettingsStore round-trips FallbackDeathHp=0 (disabled)");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private static void TestUiThemePalettesAndStage2Settings()
    {
        Assert(UiThemePalette.All.Length == 3, "exactly 3 DDO x M3 themes defined");
        Assert(UiThemePalette.EberronGold.SurfaceBaseArgb == unchecked((int)0xFF111318)
               && UiThemePalette.EberronGold.PrimaryArgb == unchecked((int)0xFFE2B75B)
               && UiThemePalette.CannithArcane.SurfaceBaseArgb == unchecked((int)0xFF0E141D)
               && UiThemePalette.CannithArcane.PrimaryArgb == unchecked((int)0xFF56CCF2)
               && UiThemePalette.FeywildTwilight.SurfaceBaseArgb == unchecked((int)0xFF15111E)
               && UiThemePalette.FeywildTwilight.PrimaryArgb == unchecked((int)0xFFCDA4FF),
            "all 3 DDO x M3 theme palettes match exact hex specification");

        Assert(UiThemePalette.TryParse("eberron", out var t0) && t0 == UiTheme.EberronGold
               && UiThemePalette.TryParse("cannith", out var t1) && t1 == UiTheme.CannithArcane
               && UiThemePalette.TryParse("feywild", out var t2) && t2 == UiTheme.FeywildTwilight
               && !UiThemePalette.TryParse("invalid", out _),
            "UiThemePalette.TryParse parses eberron/cannith/feywild and rejects unknown strings");

        var invalid = new Settings
        {
            Theme = (UiTheme)99,
            RaidHudX = double.NaN,
            RaidHudY = 5.0,
            QuickHealHotbar = 99,
            QuickHealSlot = 0,
            QuickRaiseHotbar = -3,
            QuickRaiseSlot = 25
        };
        invalid.Validate();
        Assert(invalid.Theme == UiTheme.EberronGold && invalid.RaidHudX == 0.02 && invalid.RaidHudY == 1.0
               && invalid.QuickHealHotbar == 20 && invalid.QuickHealSlot == 1
               && invalid.QuickRaiseHotbar == 0 && invalid.QuickRaiseSlot == 10,
            "Settings.Validate clamps Theme, RaidHud coords, and Quick-Heal/Quick-Raise hotbar slots");

        string dir = Path.Combine(Path.GetTempPath(), "healers-helper-stage2-tests-" + Guid.NewGuid());
        try
        {
            var store = new SettingsStore(dir);
            var s = store.Load();
            Assert(s.Theme == UiTheme.EberronGold && !s.IncludeTempHpInThreshold && s.ShowBannerHpBar
                   && s.RaidHudEnabled && s.RaidHudDefaultSchemaVersion == Settings.CurrentRaidHudDefaultSchemaVersion
                   && s.QuickHealHotbar == 0 && s.QuickRaiseHotbar == 0,
                "Stage 2+ settings ship with Raid HUD enabled by default (schema v1) and safe Quick-Cast defaults");

            s.Theme = UiTheme.FeywildTwilight;
            s.IncludeTempHpInThreshold = true;
            s.ShowBannerHpBar = false;
            s.RaidHudEnabled = false;
            s.RaidHudX = 0.08;
            s.RaidHudY = 0.33;
            s.QuickHealHotbar = 3;
            s.QuickHealSlot = 5;
            s.QuickRaiseHotbar = 4;
            s.QuickRaiseSlot = 9;
            s.QuickCastCriticalHotkey = new HotkeyBinding(0x51, true, true, false);
            store.Save(s);

            var reloaded = store.Load();
            Assert(reloaded.Theme == UiTheme.FeywildTwilight && reloaded.IncludeTempHpInThreshold && !reloaded.ShowBannerHpBar
                   && !reloaded.RaidHudEnabled && reloaded.RaidHudDefaultSchemaVersion == Settings.CurrentRaidHudDefaultSchemaVersion
                   && Math.Abs(reloaded.RaidHudX - 0.08) < 0.001 && Math.Abs(reloaded.RaidHudY - 0.33) < 0.001
                   && reloaded.QuickHealHotbar == 3 && reloaded.QuickHealSlot == 5
                   && reloaded.QuickRaiseHotbar == 4 && reloaded.QuickRaiseSlot == 9
                   && reloaded.QuickCastCriticalHotkey == new HotkeyBinding(0x51, true, true, false),
                "JSON round-trip preserves Theme, TempHP/HP-bar toggles, explicit Raid HUD close, and Quick-Cast settings");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void TestOfflineSettingsEngineView()
    {
        string dir = Path.Combine(Path.GetTempPath(), "healers-helper-offline-view-" + Guid.NewGuid());
        try
        {
            string? copied = null;
            var view = new OfflineSettingsEngineView(dir, text => { copied = text; return true; });
            Assert(view.GetSettings().PluginEnabled && view.GetSettings().HudEnabled, "OfflineSettingsEngineView defaults ON");
            view.TogglePluginEnabled();
            view.ToggleBannerHud();
            view.CycleMode();
            Assert(!view.GetSettings().PluginEnabled && !view.GetSettings().HudEnabled && view.GetSettings().Mode == TrackingMode.SinglePlayer,
                "OfflineSettingsEngineView persists toggles and mode cycle");
            Assert(view.CopyChatScorecard() && !string.IsNullOrEmpty(copied),
                "OfflineSettingsEngineView delegates clipboard copy");
            Assert(view.GetRaidKeymapSummary().Contains("offline"), "OfflineSettingsEngineView reports offline raid keymap readiness");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private static void TestHealingAffinityHealBlockAndRaiseWard()
    {
        Assert(LifeStatusEvaluator.PositiveDamageVulnerabilityPropertyId == 0x10000B60u
               && LifeStatusEvaluator.NegativeDamageVulnerabilityPropertyId == 0x10000B5Cu
               && LifeStatusEvaluator.RepairDamageVulnerabilityPropertyId == 0x10001CDEu
               && LifeStatusEvaluator.DeathIsResurrectWardedPropertyId == 0x1000CD04u,
            "LifeStatusEvaluator exposes verified DDO healing vulnerability and raise-ward property IDs");

        Assert(!LifeStatusEvaluator.IsPositiveHealBlocked(null)
               && !LifeStatusEvaluator.IsPositiveHealBlocked(float.NaN)
               && !LifeStatusEvaluator.IsPositiveHealBlocked(float.PositiveInfinity)
               && !LifeStatusEvaluator.IsPositiveHealBlocked(float.NegativeInfinity)
               && !LifeStatusEvaluator.IsPositiveHealBlocked(0.002f)
               && !LifeStatusEvaluator.IsPositiveHealBlocked(0.5f)
               && !LifeStatusEvaluator.IsPositiveHealBlocked(1.0f),
            "IsPositiveHealBlocked treats null, non-finite, and > 0.001f as not heal-blocked");

        Assert(LifeStatusEvaluator.IsPositiveHealBlocked(0.0f)
               && LifeStatusEvaluator.IsPositiveHealBlocked(0.001f)
               && LifeStatusEvaluator.IsPositiveHealBlocked(-0.5f),
            "IsPositiveHealBlocked treats finite <= 0.001f as heal-blocked");

        Assert(!LifeStatusEvaluator.IsRaiseWarded(null)
               && !LifeStatusEvaluator.IsRaiseWarded(0)
               && LifeStatusEvaluator.IsRaiseWarded(1)
               && LifeStatusEvaluator.IsRaiseWarded(-1),
            "IsRaiseWarded returns true iff raw value is non-zero");

        var livingFleshie = new WatchedMemberSnapshot(
            1, "Cleric", 120, 200, 0, true, false,
            PositiveHealingMultiplier: 1.0f, NegativeHealingMultiplier: 0.0f, RepairHealingMultiplier: 0.0f);
        Assert(!livingFleshie.IsHealBlocked && !livingFleshie.IsUndeadForm
               && !livingFleshie.IsConstructRepairable && livingFleshie.IsActionableTarget,
            "normal living character is actionable and neither undead nor construct");

        var livingWithNegValue = new WatchedMemberSnapshot(
            2, "Human", 120, 200, 1, true, false,
            PositiveHealingMultiplier: 1.0f, NegativeHealingMultiplier: 1.0f);
        Assert(!livingWithNegValue.IsUndeadForm && livingWithNegValue.IsActionableTarget,
            "positive-healable character is never misclassified as IsUndeadForm");

        var paleMaster = new WatchedMemberSnapshot(
            3, "Lich", 40, 200, 2, true, false,
            IsHealBlocked: true, PositiveHealingMultiplier: 0.0f, NegativeHealingMultiplier: 1.0f);
        Assert(paleMaster.IsUndeadForm && !paleMaster.IsConstructRepairable && !paleMaster.IsActionableTarget,
            "Pale Master shroud reports IsUndeadForm=true and IsActionableTarget=false while alive");

        var curseBlocked = new WatchedMemberSnapshot(
            4, "Cursed", 40, 200, 3, true, false,
            IsHealBlocked: true, PositiveHealingMultiplier: 0.0f, NegativeHealingMultiplier: 0.0f);
        Assert(!curseBlocked.IsUndeadForm && !curseBlocked.IsActionableTarget,
            "generic anti-heal debuff is non-actionable without flagging IsUndeadForm");

        var warforged = new WatchedMemberSnapshot(
            5, "Toaster", 80, 200, 4, true, false,
            PositiveHealingMultiplier: 0.5f, NegativeHealingMultiplier: 0.0f, RepairHealingMultiplier: 1.0f);
        Assert(warforged.IsConstructRepairable && !warforged.IsUndeadForm && warforged.IsActionableTarget,
            "Warforged reports IsConstructRepairable=true and remains actionable for positive healing");

        var deadPaleMaster = new WatchedMemberSnapshot(
            6, "DeadLich", -20, 200, 5, true, true, IsTrulyDead: true,
            IsHealBlocked: true, IsRaiseWarded: false, PositiveHealingMultiplier: 0.0f, NegativeHealingMultiplier: 1.0f);
        Assert(deadPaleMaster.IsActionableTarget,
            "dead Pale Master soulstone without raise-ward remains actionable for Raise Dead");

        var wardedSoulstone = new WatchedMemberSnapshot(
            7, "WardedSoul", -20, 200, 6, true, true, IsTrulyDead: true, IsRaiseWarded: true);
        Assert(!wardedSoulstone.IsActionableTarget,
            "raise-warded dead soulstone is not actionable");

        var outOfRangeAlly = new WatchedMemberSnapshot(
            8, "FarAlly", 30, 200, 7, true, false, DistanceMeters: 48.0, IsOutOfRange: true);
        Assert(!outOfRangeAlly.IsActionableTarget,
            "out-of-range ally is not actionable");

        var disconnectedAlly = new WatchedMemberSnapshot(
            9, "Offline", 30, 200, 8, false, false);
        Assert(!disconnectedAlly.IsActionableTarget,
            "disconnected ally is not actionable");

        var nanMultipliers = new WatchedMemberSnapshot(
            10, "NanTest", 80, 200, 9, true, false,
            IsHealBlocked: true,
            NegativeHealingMultiplier: float.NaN,
            RepairHealingMultiplier: float.PositiveInfinity);
        Assert(!nanMultipliers.IsUndeadForm && !nanMultipliers.IsConstructRepairable,
            "non-finite healing multipliers never trigger IsUndeadForm or IsConstructRepairable");
    }

    private static void TestLocationDistanceAndCastRangeEvaluation()
    {
        Assert(Math.Abs(LocationDistanceCalculator.LandblockSizeMeters - 160.0f) < 0.0001f,
            "DDO landblock stride constant is 160.0f meters");

        var selfLoc = new LocationSample(1, 100, 0x0A050000u, 10, 5, false, new Vector3(155f, 150f, 10f));
        var sameBlockTarget = new LocationSample(1, 100, 0x0A050000u, 10, 5, false, new Vector3(158f, 154f, 22f));
        Assert(LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, sameBlockTarget, out double sameBlockDist)
               && Math.Abs(sameBlockDist - 13.0) < 0.001,
            "TryComputeDistanceMeters computes exact 3D Euclidean distance within same landblock (3-4-12 -> 13m)");

        var crossXTarget = new LocationSample(1, 100, 0x0B050000u, 11, 5, false, new Vector3(5f, 150f, 10f));
        Assert(LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, crossXTarget, out double crossXDist)
               && Math.Abs(crossXDist - 10.0) < 0.001,
            "TryComputeDistanceMeters applies 160m X landblock stride cleanly across seam");

        var crossYTarget = new LocationSample(1, 100, 0x0A060000u, 10, 6, false, new Vector3(155f, 10f, 10f));
        Assert(LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, crossYTarget, out double crossYDist)
               && Math.Abs(crossYDist - 20.0) < 0.001,
            "TryComputeDistanceMeters applies 160m Y landblock stride cleanly across seam");

        var diffRegion = new LocationSample(2, 100, 0x0A050000u, 10, 5, false, new Vector3(155f, 150f, 10f));
        var diffInstance = new LocationSample(1, 200, 0x0A050000u, 10, 5, false, new Vector3(155f, 150f, 10f));
        var zeroInstance = new LocationSample(1, 0, 0x0A050000u, 10, 5, false, new Vector3(155f, 150f, 10f));
        var missingPos = new LocationSample(1, 100, 0x0A050000u, 10, 5, false, null);
        var nanPos = new LocationSample(1, 100, 0x0A050000u, 10, 5, false, new Vector3(float.NaN, 0f, 0f));

        Assert(!LocationDistanceCalculator.TryComputeDistanceMeters(null, sameBlockTarget, out _)
               && !LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, null, out _)
               && !LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, missingPos, out _)
               && !LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, nanPos, out _)
               && !LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, diffRegion, out _)
               && !LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, diffInstance, out _),
            "TryComputeDistanceMeters rejects null, missing/NaN positions, different Region, and non-zero different InstanceId");

        Assert(LocationDistanceCalculator.TryComputeDistanceMeters(selfLoc, zeroInstance, out double zeroInstDist)
               && Math.Abs(zeroInstDist) < 0.001,
            "TryComputeDistanceMeters allows unset (0) InstanceId in same Region");

        // EvaluateRangeStatus rules
        Assert(LocationDistanceCalculator.EvaluateRangeStatus(true, false, 30.0, null, null) == (0.0, false),
            "EvaluateRangeStatus returns (0.0, false) for self regardless of entity/location");

        var disabledRange = LocationDistanceCalculator.EvaluateRangeStatus(false, true, 0.0, selfLoc, crossYTarget);
        Assert(disabledRange.DistanceMeters.HasValue && Math.Abs(disabledRange.DistanceMeters.Value - 20.0) < 0.001
               && !disabledRange.IsOutOfRange,
            "EvaluateRangeStatus with maxCastRangeMeters <= 0 reports distance without marking out-of-range");

        var disabledNoLoc = LocationDistanceCalculator.EvaluateRangeStatus(false, false, 0.0, selfLoc, null);
        Assert(disabledNoLoc == (null, false),
            "EvaluateRangeStatus with maxCastRangeMeters <= 0 and missing location returns (null, false)");

        Assert(LocationDistanceCalculator.EvaluateRangeStatus(false, false, 30.0, selfLoc, sameBlockTarget) == (null, true),
            "EvaluateRangeStatus marks missing live entity as out-of-range when range check enabled");

        var atBoundary = new LocationSample(1, 100, 0x0A050000u, 10, 5, false, new Vector3(185f, 150f, 10f)); // 30.0m
        var pastBoundary = new LocationSample(1, 100, 0x0A050000u, 10, 5, false, new Vector3(185.1f, 150f, 10f)); // 30.1m
        var inRangeRes = LocationDistanceCalculator.EvaluateRangeStatus(false, true, 30.0, selfLoc, atBoundary);
        var outRangeRes = LocationDistanceCalculator.EvaluateRangeStatus(false, true, 30.0, selfLoc, pastBoundary);
        Assert(inRangeRes.DistanceMeters.HasValue && Math.Abs(inRangeRes.DistanceMeters.Value - 30.0) < 0.001 && !inRangeRes.IsOutOfRange,
            "EvaluateRangeStatus treats exact maxCastRangeMeters boundary as in-range");
        Assert(outRangeRes.DistanceMeters.HasValue && outRangeRes.DistanceMeters.Value > 30.0 && outRangeRes.IsOutOfRange,
            "EvaluateRangeStatus marks distance > maxCastRangeMeters as out-of-range");

        Assert(LocationDistanceCalculator.EvaluateRangeStatus(false, true, 30.0, selfLoc, null) == (null, true),
            "EvaluateRangeStatus marks null targetLoc as out-of-range when selfLoc has valid Position");
        Assert(LocationDistanceCalculator.EvaluateRangeStatus(false, true, 30.0, null, null) == (null, false)
               && LocationDistanceCalculator.EvaluateRangeStatus(false, true, 30.0, missingPos, null) == (null, false)
               && LocationDistanceCalculator.EvaluateRangeStatus(false, true, 30.0, selfLoc, diffRegion) == (null, false),
            "EvaluateRangeStatus fails open when selfLoc lacks Position or both locations exist without distance");
    }

    private static void TestActionableTriageAndSortForTriage()
    {
        var state = new HealerState();
        var settings = new Settings { HpThresholdPercent = 50, RecoveryHysteresisPercent = 3, DeadAlertSeconds = 6, MaxAlertSeconds = 4 };

        var self = new WatchedMemberSnapshot(1, "Self", 200, 200, 0, true, false);
        var paleMasterLow = new WatchedMemberSnapshot(2, "Lich", 20, 200, 1, true, false, IsHealBlocked: true, PositiveHealingMultiplier: 0f, NegativeHealingMultiplier: 1f);
        var farIncap = new WatchedMemberSnapshot(3, "FarTank", -5, 200, 2, true, true, IsTrulyDead: false, DistanceMeters: 55.0, IsOutOfRange: true);
        var wardedDead = new WatchedMemberSnapshot(4, "Warded", -20, 200, 3, true, true, IsTrulyDead: true, IsRaiseWarded: true);
        var actionableLow = new WatchedMemberSnapshot(5, "Rogue", 80, 200, 4, true, false);

        var view1 = state.Evaluate(new[] { self, paleMasterLow, farIncap, wardedDead, actionableLow }, settings, 10.0);
        Assert(view1.Severity == BannerSeverity.LowHp && view1.AlertPlayerId == 5 && view1.LowMemberCount == 1,
            "HealerState skips heal-blocked, out-of-range, and raise-warded allies so actionable ally alerts cleanly");

        var onlyBlockedView = state.Evaluate(new[] { self, paleMasterLow, farIncap, wardedDead }, settings, 11.0);
        Assert(onlyBlockedView.Severity == BannerSeverity.None && onlyBlockedView.LowMemberCount == 0,
            "HealerState stays idle when only non-actionable allies are injured/down/dead");

        // When raise-ward expires on dead soulstone, fresh DEAD — RAISE alert fires immediately!
        var unwardedDead = wardedDead with { IsRaiseWarded = false };
        var raiseView = state.Evaluate(new[] { self, unwardedDead }, settings, 20.0);
        Assert(raiseView.Severity == BannerSeverity.CriticalDown && raiseView.IsSoulstone && raiseView.AlertPlayerId == 4,
            "clearing IsRaiseWarded on dead soulstone triggers fresh RAISE DEAD alert");

        // Dead Pale Master without raise-ward IS actionable and alerts for Raise Dead.
        var deadLich = new WatchedMemberSnapshot(6, "DeadLich", -25, 200, 5, true, true, IsTrulyDead: true, IsHealBlocked: true, IsRaiseWarded: false);
        var deadLichView = new HealerState().Evaluate(new[] { self, deadLich }, settings, 25.0);
        Assert(deadLichView.Severity == BannerSeverity.CriticalDown && deadLichView.IsSoulstone && deadLichView.AlertPlayerId == 6,
            "dead heal-blocked Pale Master without raise-ward alerts for Raise Dead");

        // Going out-of-range / heal-blocked clears _lowHpActive and _lowHpFirstAt latch!
        var latchState = new HealerState();
        var ally40 = new WatchedMemberSnapshot(10, "Bard", 80, 200, 1, true, false);
        var ally40Out = ally40 with { IsOutOfRange = true, DistanceMeters = 45.0 };
        var ally51 = new WatchedMemberSnapshot(10, "Bard", 102, 200, 1, true, false); // 51% (>50% threshold, <53% hysteresis)
        Assert(latchState.Evaluate(new[] { self, ally40 }, settings, 100.0).Severity == BannerSeverity.LowHp,
            "actionable ally at 40% starts low-HP latch");
        Assert(latchState.Evaluate(new[] { self, ally40Out }, settings, 102.0).Severity == BannerSeverity.None,
            "moving out-of-range silences alert and clears low-HP latch");
        Assert(latchState.Evaluate(new[] { self, ally51 }, settings, 103.0).Severity == BannerSeverity.None,
            "returning in-range at 51% does not falsely stay latched from pre-OOR hysteresis");
        Assert(latchState.Evaluate(new[] { self, ally40 }, settings, 104.0).Severity == BannerSeverity.LowHp
               && latchState.Evaluate(new[] { self, ally40 }, settings, 107.9).Severity == BannerSeverity.LowHp,
            "returning in-range at 40% gets fresh MaxAlertSeconds timer (cleared _lowHpFirstAt)");

        // SortForTriage 6-tier ordering:
        // 0: Actionable Incap -> 1: Actionable Low -> 2: Actionable Healthy -> 3: Actionable Dead Soulstone
        // -> 4: Blocked / Warded / Out-of-Range -> 5: Muted / Disconnected
        var actionableIncap = new WatchedMemberSnapshot(11, "Tank", -4, 200, 1, true, true, IsTrulyDead: false);
        var actionableSoulstone = new WatchedMemberSnapshot(12, "DeadLich", -25, 200, 2, true, true, IsTrulyDead: true, IsHealBlocked: true, IsRaiseWarded: false);
        var mutedLow = new WatchedMemberSnapshot(13, "Muted", 20, 200, 3, true, false);
        var offline = new WatchedMemberSnapshot(14, "Offline", 20, 200, 4, false, false);

        var sorted = HealerState.SortForTriage(
            new[] { offline, mutedLow, wardedDead, paleMasterLow, farIncap, actionableSoulstone, self, actionableLow, actionableIncap },
            settings,
            m => m.Id == 13);

        Assert(sorted.Length == 9
               && sorted[0].Id == 11 // 0: Actionable Incap
               && sorted[1].Id == 5  // 1: Actionable Low HP
               && sorted[2].Id == 1  // 2: Actionable Living Healthy
               && sorted[3].Id == 12 // 3: Actionable Dead Soulstone
               && sorted[4].Id == 4  // 4: Blocked/Warded/OOR (-10% warded dead)
               && sorted[5].Id == 3  // 4: Blocked/Warded/OOR (-2.5% OOR incap)
               && sorted[6].Id == 2  // 4: Blocked/Warded/OOR (10% heal-blocked)
               && sorted[7].Id == 13 // 5: Muted
               && sorted[8].Id == 14,// 5: Disconnected
            "SortForTriage places Blocked/Warded/OOR in tier 4 below actionable tiers 0..3 and above Muted/Disconnected tier 5");

        // Raise-locked dead soulstone is non-actionable: skipped by HealerState.Evaluate in favor of 2nd soulstone
        // and demoted to Tier 4 by SortForTriage (while IsRaiseLockedOut on a living ally never blocks heals).
        var lockedDead = new WatchedMemberSnapshot(21, "DeadOne", -40, 200, 1, true, true, IsTrulyDead: true, IsRaiseLockedOut: true);
        var actionableDead2 = new WatchedMemberSnapshot(22, "DeadTwo", -40, 200, 2, true, true, IsTrulyDead: true, IsRaiseLockedOut: false);
        var livingWithFlag = new WatchedMemberSnapshot(23, "Living", 60, 200, 3, true, false, IsTrulyDead: false, IsRaiseLockedOut: true);
        Assert(!lockedDead.IsActionableTarget && actionableDead2.IsActionableTarget && livingWithFlag.IsActionableTarget,
            "IsRaiseLockedOut marks only truly dead soulstones non-actionable");

        var raiseLockView = new HealerState().Evaluate(new[] { self, lockedDead, actionableDead2 }, settings, 200.0);
        Assert(raiseLockView.Severity == BannerSeverity.CriticalDown
               && raiseLockView.IsSoulstone
               && raiseLockView.AlertPlayerId == 22
               && raiseLockView.PrimaryText == "DEAD — RAISE DeadTwo",
            "HealerState skips raise-locked 1st soulstone and promotes actionable 2nd soulstone to banner");

        var onlyLockedView = new HealerState().Evaluate(new[] { self, lockedDead }, settings, 201.0);
        Assert(onlyLockedView.Severity == BannerSeverity.None && onlyLockedView.AlertPlayerId is null,
            "HealerState clears banner when sole dead soulstone is raise-locked");

        var sortedRaise = HealerState.SortForTriage(new[] { lockedDead, actionableDead2, self }, settings);
        Assert(sortedRaise.Length == 3 && sortedRaise[0].Id == 1 && sortedRaise[1].Id == 22 && sortedRaise[2].Id == 21,
            "SortForTriage ranks actionable 2nd soulstone (tier 3) ahead of raise-locked soulstone (tier 4)");

        // TargetRestoreTracker skips !IsActionableTarget (Pale Master / out-of-range allies) so post-heal Boss
        // restore is not blocked and auto-target cooldown releases immediately if prior target becomes non-actionable.
        var restore = new TargetRestoreTracker();
        var restoreSettings = new Settings
        {
            PluginEnabled = true,
            HpThresholdPercent = 50,
            RecoveryHysteresisPercent = 3,
            RestorePreviousTargetAfterHeal = true,
            RestoreTargetDelaySeconds = 0.2,
            TargetingMethod = TargetMethod.Auto
        };
        var injuredAlly = new WatchedMemberSnapshot(30, "Fighter", 60, 200, 1, true, false);
        var healedAlly = new WatchedMemberSnapshot(30, "Fighter", 180, 200, 1, true, false);
        var lowPaleMaster = new WatchedMemberSnapshot(31, "PaleMaster", 40, 200, 2, true, false, IsHealBlocked: true, PositiveHealingMultiplier: 0f, NegativeHealingMultiplier: 1f);
        var lowFarAlly = new WatchedMemberSnapshot(32, "FarRogue", -10, 200, 3, true, true, IsTrulyDead: false, DistanceMeters: 55.0, IsOutOfRange: true);

        restore.RecordSwitch(0x0300000000000999UL, "RaidBoss", -1, injuredAlly, 53, 10.0);
        Assert(restore.EvaluateRestore(new[] { self, healedAlly, lowPaleMaster, lowFarAlly }, restoreSettings, 30, BannerSeverity.None, null, false, true, 10.5) is null,
            "EvaluateRestore observes settle delay first when non-actionable allies are low/down");
        var restored = restore.EvaluateRestore(new[] { self, healedAlly, lowPaleMaster, lowFarAlly }, restoreSettings, 30, BannerSeverity.None, null, false, true, 10.8);
        Assert(restored is not null && restored.Value.TargetId == 0x0300000000000999UL,
            "TargetRestoreTracker restores Boss target even when heal-blocked or out-of-range allies are <= threshold");

        Assert(TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { self, lowPaleMaster }, lowPaleMaster.Id, 53)
               && TargetRestoreTracker.IsPreviousTargetHealedOrGone(new[] { self, lowFarAlly }, lowFarAlly.Id, 53),
            "IsPreviousTargetHealedOrGone releases cooldown immediately when prior target becomes heal-blocked or out-of-range");
    }

    private static void TestRaiseLockoutTracker()
    {
        Assert(Math.Abs(RaiseLockoutTracker.BurstWindowSeconds - 1.2) < 0.0001
               && Math.Abs(RaiseLockoutTracker.LockoutSeconds - 4.5) < 0.0001,
            "RaiseLockoutTracker constants match 1.2s burst window and 4.5s lockout");

        var tracker = new RaiseLockoutTracker();
        Assert(!tracker.RecordAttempt(0, 10.0) && !tracker.IsLockedOut(0, 10.0)
               && !tracker.RecordAttempt(ulong.MaxValue, 10.0) && !tracker.IsLockedOut(ulong.MaxValue, 10.0),
            "RaiseLockoutTracker ignores invalid target IDs 0 and ulong.MaxValue");

        // 1st attempt within burst window allowed and not locked.
        Assert(!tracker.RecordAttempt(42, 10.0) && !tracker.IsLockedOut(42, 10.0) && !tracker.IsLockedOut(42, 11.1),
            "1st raise attempt does not lock out target");

        // 2nd attempt within 1.2s locks out until now + 4.5s (11.2 + 4.5 = 15.7).
        Assert(tracker.RecordAttempt(42, 11.2)
               && tracker.IsLockedOut(42, 11.2)
               && tracker.IsLockedOut(42, 15.69)
               && !tracker.IsLockedOut(42, 15.70),
            "2nd raise attempt within 1.2s locks out target until now + 4.5s");

        // Locking target 42 does not affect target 99.
        Assert(!tracker.IsLockedOut(99, 12.0), "lockout is scoped per targetId");

        // Attempt while locked extends lockout to now + 4.5s (13.0 + 4.5 = 17.5).
        Assert(tracker.RecordAttempt(42, 13.0)
               && tracker.IsLockedOut(42, 17.49)
               && !tracker.IsLockedOut(42, 17.50),
            "attempt while locked extends lockout until now + 4.5s");

        // Attempts spaced > 1.2s apart do not trigger lockout.
        Assert(!tracker.RecordAttempt(99, 20.0)
               && !tracker.RecordAttempt(99, 21.25)
               && !tracker.IsLockedOut(99, 21.25),
            "raise attempts spaced > 1.2s apart do not lock out");

        // Clear removes lockout immediately for specified target only.
        tracker.RecordAttempt(99, 21.5); // 0.25s after 21.25 -> locked until 26.0
        tracker.RecordAttempt(77, 21.5);
        tracker.RecordAttempt(77, 21.8); // locked until 26.3
        Assert(tracker.IsLockedOut(99, 22.0) && tracker.IsLockedOut(77, 22.0), "both targets locked before Clear");
        tracker.Clear(99);
        Assert(!tracker.IsLockedOut(99, 22.0) && tracker.IsLockedOut(77, 22.0), "Clear unlocks only specified target");

        // PruneAndClearRevived preserves dead locked target, clears revived target, and prunes absent/expired targets.
        var dead77 = new WatchedMemberSnapshot(77, "DeadAlly", -15, 200, 1, true, true, IsTrulyDead: true);
        var revived77 = new WatchedMemberSnapshot(77, "DeadAlly", 150, 200, 1, true, false, IsTrulyDead: false);
        tracker.PruneAndClearRevived(new[] { dead77 }, 23.0);
        Assert(tracker.IsLockedOut(77, 23.0), "PruneAndClearRevived keeps locked dead soulstone");
        tracker.PruneAndClearRevived(new[] { revived77 }, 23.5);
        Assert(!tracker.IsLockedOut(77, 23.5), "PruneAndClearRevived immediately clears revived ally");

        tracker.RecordAttempt(88, 30.0);
        tracker.RecordAttempt(88, 30.5);
        tracker.PruneAndClearRevived(Array.Empty<WatchedMemberSnapshot>(), 31.0);
        Assert(!tracker.IsLockedOut(88, 31.0), "PruneAndClearRevived removes targets absent from party");

        tracker.RecordAttempt(88, 40.0);
        tracker.RecordAttempt(88, 40.5);
        tracker.Reset();
        Assert(!tracker.IsLockedOut(88, 41.0), "Reset clears all raise lockouts");
    }

    private static void TestV160SettingsAndHardenedPerCharacterSettingsStore()
    {
        // 1. New Settings defaults, validation clamping, and Copy().
        var def = new Settings();
        Assert(Math.Abs(def.MaxCastRangeMeters - 30.0) < 0.001
               && def.QuickHealSpellDid == 0
               && def.QuickRaiseSpellDid == 0,
            "v1.6.0 Settings properties default to MaxCastRangeMeters=30.0 and spell DIDs=0");

        var invalid = new Settings
        {
            MaxCastRangeMeters = double.NaN,
            QuickHealSpellDid = -42,
            QuickRaiseSpellDid = -1
        };
        invalid.Validate();
        Assert(Math.Abs(invalid.MaxCastRangeMeters - 30.0) < 0.001
               && invalid.QuickHealSpellDid == 0
               && invalid.QuickRaiseSpellDid == 0,
            "Validate resets NaN MaxCastRangeMeters to 30.0 and clamps negative spell DIDs to 0");

        var lowRange = new Settings { MaxCastRangeMeters = -10.0 };
        var highRange = new Settings { MaxCastRangeMeters = 500.0 };
        var zeroRange = new Settings { MaxCastRangeMeters = 0.0 };
        lowRange.Validate();
        highRange.Validate();
        zeroRange.Validate();
        Assert(lowRange.MaxCastRangeMeters == 0.0
               && highRange.MaxCastRangeMeters == 150.0
               && zeroRange.MaxCastRangeMeters == 0.0,
            "Validate clamps MaxCastRangeMeters to [0.0, 150.0]");

        var custom = new Settings { MaxCastRangeMeters = 45.5, QuickHealSpellDid = 0x70001234, QuickRaiseSpellDid = 0x70005678 };
        var copied = custom.Copy();
        Assert(Math.Abs(copied.MaxCastRangeMeters - 45.5) < 0.001
               && copied.QuickHealSpellDid == 0x70001234
               && copied.QuickRaiseSpellDid == 0x70005678,
            "Copy preserves MaxCastRangeMeters, QuickHealSpellDid, and QuickRaiseSpellDid");

        // 2. BuildCharacterKey sanitization and placeholder rejection.
        Assert(SettingsStore.BuildCharacterKey("Thrane", "Elminster") == "Thrane_Elminster"
               && SettingsStore.BuildCharacterKey(null, "HealerOne") == "default_HealerOne"
               && SettingsStore.BuildCharacterKey("Cormyr (64-bit)", "Sir/Heal:Lot*?") == "Cormyr_64-bit_Sir_Heal_Lot",
            "BuildCharacterKey sanitizes server and character names into safe filename keys");

        Assert(SettingsStore.BuildCharacterKey("Thrane", null) is null
               && SettingsStore.BuildCharacterKey("Thrane", "   ") is null
               && SettingsStore.BuildCharacterKey("Thrane", "Self") is null
               && SettingsStore.BuildCharacterKey("Thrane", "self") is null
               && SettingsStore.BuildCharacterKey("Thrane", "Player 0x1234ABCD") is null
               && SettingsStore.BuildCharacterKey("Thrane", "Member 2") is null
               && SettingsStore.BuildCharacterKey("Thrane", "../../..") is null,
            "BuildCharacterKey rejects blank, placeholder, and punctuation-only character names");

        // 3. Per-character isolation, shared Theme sync, PID-unique temp cleanup, and .corrupt backup.
        string dir = Path.Combine(Path.GetTempPath(), "healers-helper-v160-store-" + Guid.NewGuid());
        try
        {
            var warnings = new List<string>();
            var store = new SettingsStore(dir, msg => warnings.Add(msg));

            var sharedInit = store.Load();
            sharedInit.HpThresholdPercent = 55;
            sharedInit.Theme = UiTheme.EberronGold;
            sharedInit.PeopleSaved = 7;
            sharedInit.MaxCastRangeMeters = 35.0;
            sharedInit.QuickHealSpellDid = 111;
            sharedInit.QuickRaiseSpellDid = 222;
            store.Save(sharedInit);

            // First LoadForCharacter seeds from healers-helper.json and creates character file.
            string keyA = SettingsStore.BuildCharacterKey("Thrane", "ClericA")!;
            string keyB = SettingsStore.BuildCharacterKey("Thrane", "FavoredB")!;
            var charA = store.LoadForCharacter(keyA);
            Assert(File.Exists(store.GetCharacterConfigPath(keyA))
                   && charA.HpThresholdPercent == 55
                   && charA.PeopleSaved == 7
                   && Math.Abs(charA.MaxCastRangeMeters - 35.0) < 0.001
                   && charA.QuickHealSpellDid == 111
                   && charA.QuickRaiseSpellDid == 222,
                "first LoadForCharacter seeds from shared healers-helper.json and writes character JSON");

            // Customize ClericA without changing Theme -> shared healers-helper.json must NOT be overwritten.
            DateTime sharedWriteBefore = File.GetLastWriteTimeUtc(store.ConfigPath);
            charA.HpThresholdPercent = 70;
            charA.HudX = 0.22;
            charA.PeopleSaved = 42;
            charA.MaxCastRangeMeters = 25.0;
            charA.QuickHealSpellDid = 1001;
            store.SaveForCharacter(keyA, charA);
            Assert(store.Load().HpThresholdPercent == 55 && store.Load().PeopleSaved == 7
                   && File.GetLastWriteTimeUtc(store.ConfigPath) == sharedWriteBefore,
                "SaveForCharacter with unchanged Theme leaves shared healers-helper.json untouched");

            // Customize FavoredB independently AND switch Theme to CannithArcane -> updates ONLY shared Theme.
            var charB = store.LoadForCharacter(keyB);
            charB.HpThresholdPercent = 35;
            charB.HudX = 0.80;
            charB.PeopleSaved = 3;
            charB.Theme = UiTheme.CannithArcane;
            charB.QuickRaiseSpellDid = 2002;
            store.SaveForCharacter(keyB, charB);

            var sharedAfter = store.Load();
            var reloadedA = store.LoadForCharacter(keyA);
            var reloadedB = store.LoadForCharacter(keyB);
            Assert(sharedAfter.Theme == UiTheme.CannithArcane && sharedAfter.HpThresholdPercent == 55 && sharedAfter.PeopleSaved == 7,
                "SaveForCharacter updates shared Theme only while preserving shared non-theme fields");
            Assert(reloadedA.HpThresholdPercent == 70 && Math.Abs(reloadedA.HudX - 0.22) < 0.001 && reloadedA.PeopleSaved == 42
                   && reloadedA.QuickHealSpellDid == 1001 && reloadedA.Theme == UiTheme.CannithArcane,
                "LoadForCharacter preserves ClericA independent settings/stats while syncing shared Theme");
            Assert(reloadedB.HpThresholdPercent == 35 && Math.Abs(reloadedB.HudX - 0.80) < 0.001 && reloadedB.PeopleSaved == 3
                   && reloadedB.QuickRaiseSpellDid == 2002 && reloadedB.Theme == UiTheme.CannithArcane,
                "LoadForCharacter preserves FavoredB independent settings/stats");

            // No stray .tmp files left behind.
            Assert(Directory.GetFiles(dir, "*.tmp", SearchOption.AllDirectories).Length == 0,
                "PID-unique atomic saves leave zero stray .tmp files");

            // Corrupt JSON backup: 1st moves to .corrupt; 2nd preserves 1st .corrupt and moves to .<pid>.corrupt!
            const string corruptPayload1 = "{ not valid json !!!";
            File.WriteAllText(store.ConfigPath, corruptPayload1);
            var recovered1 = store.Load();
            string corrupt1Path = store.ConfigPath + ".corrupt";
            Assert(recovered1.HpThresholdPercent == 50
                   && File.Exists(corrupt1Path)
                   && File.ReadAllText(corrupt1Path) == corruptPayload1
                   && warnings.Count == 1,
                "corrupt ConfigPath backs up to .corrupt, emits warning, and returns fresh defaults");

            const string corruptPayload2 = "null";
            File.WriteAllText(store.ConfigPath, corruptPayload2);
            var recovered2 = store.Load();
            string corrupt2Path = $"{store.ConfigPath}.{Environment.ProcessId}.corrupt";
            Assert(recovered2.HpThresholdPercent == 50
                   && File.ReadAllText(corrupt1Path) == corruptPayload1
                   && File.Exists(corrupt2Path)
                   && File.ReadAllText(corrupt2Path) == corruptPayload2
                   && warnings.Count == 2,
                "second corrupt ConfigPath preserves existing .corrupt and writes .<pid>.corrupt");

            // Corrupt character JSON backs up to .corrupt and still syncs shared Theme.
            store.Save(new Settings { Theme = UiTheme.FeywildTwilight });
            string charAPath = store.GetCharacterConfigPath(keyA);
            File.WriteAllText(charAPath, "{ broken char json");
            var recoveredChar = store.LoadForCharacter(keyA);
            Assert(recoveredChar.HpThresholdPercent == 50
                   && recoveredChar.Theme == UiTheme.FeywildTwilight
                   && File.Exists(charAPath + ".corrupt")
                   && warnings.Count == 3,
                "corrupt character JSON backs up to .corrupt, notifies warning, and syncs shared Theme");

            // OfflineSettingsEngineView corrupt JSON recovery via SettingsStore.
            string offlineDir = Path.Combine(dir, "offline-corrupt");
            Directory.CreateDirectory(offlineDir);
            string offlinePath = Path.Combine(offlineDir, "healers-helper.json");
            File.WriteAllText(offlinePath, "{ corrupt offline");
            var offlineWarnings = new List<string>();
            var offlineView = new OfflineSettingsEngineView(offlineDir, null, w => offlineWarnings.Add(w));
            Assert(offlineView.GetSettings().HpThresholdPercent == 50
                   && File.Exists(offlinePath + ".corrupt")
                   && offlineWarnings.Count == 1,
                "OfflineSettingsEngineView uses SettingsStore to back up corrupt JSON and warn cleanly");

            // Failed Move cleans up PID-unique temp file in catch.
            string blockedDir = Path.Combine(dir, "blocked-save");
            Directory.CreateDirectory(Path.Combine(blockedDir, "healers-helper.json"));
            var blockedStore = new SettingsStore(blockedDir);
            bool threw = false;
            try
            {
                blockedStore.Save(new Settings());
            }
            catch
            {
                threw = true;
            }
            Assert(threw && Directory.GetFiles(blockedDir, "*.tmp").Length == 0,
                "failed atomic Save cleans up PID-unique .tmp file in catch");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private static void TestQuickCastPriorityRotationAndCooldownTracker()
    {
        // 1. QuickCastEntry normalization, classification, and label formatting.
        var hb = new QuickCastEntry(2, 4, 0x7001u, "  Heal  ", 6.126, true).Normalize();
        Assert(hb.IsHotbar && !hb.IsDirectAction && hb.IsConfigured
               && hb.Hotbar == 2 && hb.Slot == 4 && hb.ActionDid == 0x7001u
               && hb.Name == "Heal" && Math.Abs(hb.CooldownSeconds - 6.13) < 0.001
               && hb.FormatLabel() == "Heal (B2S4)",
            "QuickCastEntry normalizes hotbar entry and formats label with bar/slot");

        var direct = new QuickCastEntry(0, 0, 0x7002u, "Rejuvenation Cocoon", double.NaN, true).Normalize();
        Assert(!direct.IsHotbar && direct.IsDirectAction && direct.IsConfigured
               && direct.CooldownSeconds == 0.0
               && direct.FormatLabel() == "Rejuvenation Cocoon",
            "QuickCastEntry classifies direct action DID and resets NaN cooldown to 0");

        var unconfigured = new QuickCastEntry(0, 0, 0, "Empty", -5.0, true).Normalize();
        Assert(!unconfigured.IsConfigured && unconfigured.CooldownSeconds == 0.0,
            "QuickCastEntry with Hotbar=0 and ActionDid=0 is unconfigured");

        // 2. Settings.QuickHealPriority / QuickRaisePriority validation, cap at 16, Copy() isolation, and JSON round-trip.
        var s = new Settings
        {
            QuickHealHotbar = 3,
            QuickHealSlot = 5,
            QuickRaiseHotbar = 0,
            QuickRaiseSpellDid = 0x7099
        };
        Assert(s.QuickHealPriority.Length == 0 && s.QuickRaisePriority.Length == 0,
            "Settings QuickHealPriority and QuickRaisePriority default to empty arrays");

        // Legacy fallback when priority list is empty.
        var legacyHealChain = s.GetEffectiveQuickCastChain(isRaise: false);
        var legacyRaiseChain = s.GetEffectiveQuickCastChain(isRaise: true);
        Assert(legacyHealChain.Length == 1 && legacyHealChain[0].IsHotbar && legacyHealChain[0].Hotbar == 3 && legacyHealChain[0].Slot == 5,
            "GetEffectiveQuickCastChain(false) falls back to legacy QuickHealHotbar/Slot when priority list is empty");
        Assert(legacyRaiseChain.Length == 1 && legacyRaiseChain[0].IsDirectAction && legacyRaiseChain[0].ActionDid == 0x7099u,
            "GetEffectiveQuickCastChain(true) falls back to legacy QuickRaiseSpellDid when priority list is empty and Hotbar=0");

        // Priority list with disabled entries must NOT fall back to legacy!
        s.QuickHealPriority =
        [
            new QuickCastEntry(1, 1, 0, "DisabledHeal", 0.0, Enabled: false),
            new QuickCastEntry(0, 0, 0, "InvalidUnconfigured", 0.0, Enabled: true)
        ];
        s.Validate();
        Assert(s.QuickHealPriority.Length == 1 && !s.QuickHealPriority[0].Enabled,
            "Validate drops unconfigured QuickCastEntry while keeping disabled configured entries");
        Assert(s.GetEffectiveQuickCastChain(isRaise: false).Length == 0,
            "GetEffectiveQuickCastChain does NOT fall back to legacy when priority list is non-empty and all entries are disabled");

        // Cap at 16 entries and deep-clone Copy().
        var twenty = Enumerable.Range(1, 20)
            .Select(i => new QuickCastEntry(0, 0, (uint)(0x7100 + i), $"Skill {i}", i, Enabled: i % 2 == 1))
            .ToArray();
        s.QuickHealPriority = twenty;
        s.Validate();
        Assert(s.QuickHealPriority.Length == Settings.MaxQuickCastPriorityEntries,
            "Validate caps QuickHealPriority at 16 entries");
        var enabledChain = s.GetEffectiveQuickCastChain(isRaise: false);
        Assert(enabledChain.Length == 8 && enabledChain[0].ActionDid == 0x7101u && enabledChain[7].ActionDid == 0x710Fu,
            "GetEffectiveQuickCastChain returns enabled entries in exact priority order");

        var copied = s.Copy();
        copied.QuickHealPriority[0] = copied.QuickHealPriority[0] with { Name = "Mutated" };
        Assert(s.QuickHealPriority[0].Name == "Skill 1",
            "Settings.Copy() deep-clones QuickHealPriority array");

        string storeDir = Path.Combine(Path.GetTempPath(), "healers-helper-qc-store-" + Guid.NewGuid());
        try
        {
            var store = new SettingsStore(storeDir);
            s.QuickRaisePriority = [new QuickCastEntry(4, 2, 0x7200u, "Resurrection", 12.0, true)];
            store.Save(s);
            var loaded = store.Load();
            Assert(loaded.QuickHealPriority.Length == 16
                   && loaded.QuickHealPriority[0].ActionDid == 0x7101u
                   && loaded.QuickRaisePriority.Length == 1
                   && loaded.QuickRaisePriority[0].Hotbar == 4
                   && loaded.QuickRaisePriority[0].Slot == 2
                   && loaded.QuickRaisePriority[0].Name == "Resurrection",
                "SettingsStore JSON round-trips QuickHealPriority and QuickRaisePriority");
        }
        finally
        {
            if (Directory.Exists(storeDir)) Directory.Delete(storeDir, true);
        }

        // 3. QuickCastCooldownTracker: server cooldown + projection, local cooldown, charges, SP, precedence, prune, reset.
        var tracker = new QuickCastCooldownTracker();
        var entry1 = new QuickCastEntry(2, 1, 0x8001u, "Heal", 0.0, true);
        var meta1 = new ResolvedActionMetadata(0x8001u, 0x8001u, "Heal", [0x20000001u], null, 6.0, 35, true, false, false);

        var entry2 = new QuickCastEntry(0, 0, 0x8002u, "Lay on Hands", 0.0, true);
        var meta2 = new ResolvedActionMetadata(0x8002u, 0x8002u, "Lay on Hands", [0x20000002u], 0x20000010u, 3.0, 0, true, false, false);

        // Ready by default (even when charge property has never been observed yet -> no false-positive block!).
        tracker.UpdateServerSnapshot(
            serverTimestamp: 1000.0,
            timerExpiries: new Dictionary<uint, double> { [0x20000001u] = 0.0 },
            chargeObservations: new Dictionary<uint, int?> { [0x20000010u] = null },
            hydrationSucceeded: true,
            now: 10.0);
        Assert(tracker.Evaluate(entry1, meta1, currentSelfSp: 100, now: 10.0).IsReady
               && tracker.Evaluate(entry2, meta2, currentSelfSp: 100, now: 10.0).IsReady,
            "never-seen missing charge property does not false-positive block QuickCastCooldownTracker");

        // Server cooldown active + monotonic elapsed projection.
        tracker.UpdateServerSnapshot(
            serverTimestamp: 1000.0,
            timerExpiries: new Dictionary<uint, double> { [0x20000001u] = 1004.0 },
            chargeObservations: new Dictionary<uint, int?> { [0x20000010u] = 2 },
            hydrationSucceeded: true,
            now: 20.0);
        var rServer1 = tracker.Evaluate(entry1, meta1, currentSelfSp: 100, now: 21.5);
        Assert(rServer1.State == QuickCastReadinessState.OnCooldown
               && Math.Abs(rServer1.CooldownRemainingSeconds - 2.5) < 0.01,
            "server cooldown projects monotonic elapsed time accurately (4.0s - 1.5s = 2.5s)");
        var rServerExpired = tracker.Evaluate(entry1, meta1, currentSelfSp: 100, now: 24.1);
        Assert(rServerExpired.IsReady,
            "server cooldown clears once projected serverNow passes expiry");

        // Positive charges observed -> Ready(2), then sparse missing after positive -> NoCharges (0 CHG)!
        var rCharges2 = tracker.Evaluate(entry2, meta2, currentSelfSp: 0, now: 21.0);
        Assert(rCharges2.IsReady && rCharges2.RemainingCharges == 2 && rCharges2.FormatBadge() == "READY (2)",
            "positive charge observation reports Ready with charge badge");
        tracker.UpdateServerSnapshot(
            serverTimestamp: 1005.0,
            timerExpiries: null,
            chargeObservations: new Dictionary<uint, int?> { [0x20000010u] = null },
            hydrationSucceeded: true,
            now: 25.0);
        var rNoCharges = tracker.Evaluate(entry2, meta2, currentSelfSp: 100, now: 25.0);
        Assert(rNoCharges.State == QuickCastReadinessState.NoCharges && !rNoCharges.IsReady && rNoCharges.FormatBadge() == "0 CHG",
            "sparse missing charge property after prior positive value reports NoCharges (0 CHG)");

        // Low SP check (when not on cooldown / no-charges).
        var rLowSp = tracker.Evaluate(entry1, meta1, currentSelfSp: 20, now: 25.0);
        Assert(rLowSp.State == QuickCastReadinessState.LowSp && rLowSp.FormatBadge() == "LOW SP",
            "insufficient SP reports LowSp when skill requires more SP than currentSelfSp");
        Assert(tracker.Evaluate(entry1, meta1, currentSelfSp: null, now: 25.0).IsReady,
            "null currentSelfSp fails open as Ready");

        // Local cooldown by hotbar & actionDid, PruneExpiredLocal, and Reset.
        tracker.RecordLocalUse(2, 1, 0x8001u, 3.0, now: 30.0);
        var rLocal = tracker.Evaluate(entry1, meta1, currentSelfSp: 100, now: 31.0);
        Assert(rLocal.State == QuickCastReadinessState.OnCooldown && Math.Abs(rLocal.CooldownRemainingSeconds - 2.0) < 0.01,
            "RecordLocalUse enforces monotonic cooldown for hotbar and actionDid");
        // Another entry sharing the same actionDid (e.g. direct spell) also sees the local cooldown!
        var directSameSpell = new QuickCastEntry(0, 0, 0x8001u, "Heal", 0.0, true);
        Assert(tracker.Evaluate(directSameSpell, meta1, currentSelfSp: 100, now: 31.0).State == QuickCastReadinessState.OnCooldown,
            "local cooldown recorded by hotbar ReferenceDid also covers direct-action entry with same DID");

        tracker.PruneExpiredLocal(now: 34.0);
        Assert(tracker.Evaluate(entry1, meta1, currentSelfSp: 100, now: 34.0).IsReady,
            "PruneExpiredLocal clears expired local cooldowns");

        // 4. Per-hotbar-slot item charge & scroll stack observations (Charges/MaxCharges/Inventory_Quantity).
        var scrollEntry = new QuickCastEntry(5, 1, 0, "Scroll of Raise Dead", 0.0, true);
        var backupEntry = new QuickCastEntry(5, 2, 0, "Scroll of Heal", 0.0, true);
        tracker.UpdateServerSnapshot(
            serverTimestamp: 1020.0,
            timerExpiries: null,
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 35.0,
            hotbarItemCharges: new Dictionary<(int Bar1, int Slot1), int?>
            {
                [(5, 1)] = 3,
                [(5, 2)] = 12
            });
        var rScroll3 = tracker.Evaluate(scrollEntry, null, currentSelfSp: 100, now: 35.0);
        var rBackup12 = tracker.Evaluate(backupEntry, null, currentSelfSp: 100, now: 35.0);
        Assert(rScroll3.IsReady && rScroll3.RemainingCharges == 3 && rScroll3.FormatBadge() == "READY (3)"
               && rBackup12.IsReady && rBackup12.RemainingCharges == 12 && rBackup12.FormatBadge() == "READY (12)",
            "hotbar item charge/stack observations report Ready with exact remaining count per slot");

        // Depleting slot (5, 1) to 0 marks NoCharges without affecting slot (5, 2) or direct entries.
        tracker.UpdateServerSnapshot(
            serverTimestamp: 1021.0,
            timerExpiries: null,
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 36.0,
            hotbarItemCharges: new Dictionary<(int Bar1, int Slot1), int?>
            {
                [(5, 1)] = 0,
                [(5, 2)] = 12
            });
        var rScrollDepleted = tracker.Evaluate(scrollEntry, null, currentSelfSp: 100, now: 36.0);
        Assert(rScrollDepleted.State == QuickCastReadinessState.NoCharges && !rScrollDepleted.IsReady && rScrollDepleted.FormatBadge() == "0 CHG"
               && tracker.Evaluate(backupEntry, null, currentSelfSp: 100, now: 36.0).IsReady,
            "depleted hotbar item (0 charges/stack) marks NoCharges on that slot while backup slot stays Ready");

        // Null hotbarItemCharges parameter (e.g. post-cast timer update) preserves existing item charge map,
        // while ClearHotbarSlot or an empty non-null map clears stale slots once the item is removed/replaced.
        tracker.UpdateServerSnapshot(1022.0, null, null, true, 37.0, hotbarItemCharges: null);
        Assert(tracker.Evaluate(scrollEntry, null, currentSelfSp: 100, now: 37.0).State == QuickCastReadinessState.NoCharges,
            "null hotbarItemCharges update preserves prior hotbar item charge observations");

        tracker.RecordLocalUse(5, 1, 0x70001111u, 6.0, 37.0);
        tracker.ClearHotbarSlot(5, 1);
        var swappedEntry = new QuickCastEntry(5, 1, 0x70001111u, "Old Wand", 0.0, true);
        var swappedMeta = new ResolvedActionMetadata(0x70002222u, 0x70002222u, "New Scroll", Array.Empty<uint>(), null, 6.0, 0, true, false, false);
        Assert(tracker.Evaluate(swappedEntry, swappedMeta, currentSelfSp: 100, now: 37.5).IsReady
               && tracker.Evaluate(backupEntry, null, currentSelfSp: 100, now: 37.5).RemainingCharges == 12,
            "ClearHotbarSlot clears stale 0 CHG and slot lockout on swapped slot while live meta.InputDid overrides stale entry.ActionDid");

        tracker.UpdateServerSnapshot(1023.0, null, null, true, 38.0, hotbarItemCharges: new Dictionary<(int, int), int?>());
        Assert(tracker.Evaluate(backupEntry, null, currentSelfSp: 100, now: 38.0).RemainingCharges is null,
            "non-null hotbarItemCharges snapshot clears stale item charge state when slot no longer maps to an item");

        tracker.Reset();
        Assert(tracker.Evaluate(entry2, meta2, currentSelfSp: 100, now: 39.0).IsReady,
            "Reset clears server timers, local cooldowns, and charge history");
    }

    private static void TestDynamicTextFitterAndSmoothWidth()
    {
        // Proportional mock font metric where '1' is narrow (0.35em), '8' is wide (0.62em), letters 0.60em.
        static (float Width, float Height) ProportionalMeasure(string s, float px)
        {
            if (string.IsNullOrEmpty(s)) return (0f, px);
            float w = 0f;
            foreach (char c in s)
            {
                w += c switch
                {
                    '1' => px * 0.35f,
                    '8' => px * 0.62f,
                    >= '0' and <= '9' => px * 0.55f,
                    ' ' => px * 0.28f,
                    '\u2026' => px * 0.70f,
                    _ => px * 0.60f
                };
            }
            return (w, px * 1.15f);
        }

        // 1. CanonicalizeDigits: equal-digit-count strings produce identical canonical template -> 0.000 px jitter.
        Assert(DynamicTextFitter.CanonicalizeDigits("98% +1250") == "88% +8888",
            "CanonicalizeDigits replaces all ASCII digits 0..9 with 8");
        Assert(DynamicTextFitter.CanonicalizeDigits("11% +1111") == DynamicTextFitter.CanonicalizeDigits("98% +9876"),
            "CanonicalizeDigits normalizes varying HP/THP digits to identical template");
        Assert(DynamicTextFitter.CanonicalizeDigits("19.4s") == DynamicTextFitter.CanonicalizeDigits("11.1s"),
            "CanonicalizeDigits normalizes countdown digits to identical template");
        Assert(DynamicTextFitter.CanonicalizeDigits("") == "" && DynamicTextFitter.CanonicalizeDigits(null) == "",
            "CanonicalizeDigits handles null and empty safely");

        var fitter = new DynamicTextFitter();
        var fitHigh = fitter.Fit("row.hp", "98% +1250", 16f, availWidth: 66f, availHeight: 24f, ProportionalMeasure);
        var fitLow = fitter.Fit("row.hp", "11% +1111", 16f, availWidth: 66f, availHeight: 24f, ProportionalMeasure);
        Assert(fitHigh.Scale == fitLow.Scale && Math.Abs(fitHigh.FontSize - fitLow.FontSize) < 0.0001f && fitHigh.Scale < 1.0f,
            "DynamicTextFitter produces 0.000 px scale/font jitter across proportional digit changes");
        Assert(fitHigh.MeasuredWidth <= 66.5f && fitLow.MeasuredWidth <= 66.5f && !fitHigh.Truncated,
            "DynamicTextFitter keeps fitted text strictly inside available width");

        // 2. Quantized 0.025 downward steps, immediate shrink on overflow, and 0.05 upward hysteresis deadband.
        var hyst = new DynamicTextFitter();
        float sFull = hyst.ComputeScale("slot.a", canonicalWidth: 100f, canonicalHeight: 16f, availWidth: 120f, availHeight: 24f);
        Assert(Math.Abs(sFull - 1.0f) < 0.0001f, "ComputeScale returns 1.0 when text fits comfortably");

        // Shrink immediately to 0.75 (raw 76/100 = 0.76 -> floor(0.76*40)/40 = 30/40 = 0.75).
        float sShrunk = hyst.ComputeScale("slot.a", canonicalWidth: 100f, canonicalHeight: 16f, availWidth: 76f, availHeight: 24f);
        Assert(Math.Abs(sShrunk - 0.75f) < 0.0001f, "ComputeScale shrinks immediately and quantizes downward in 0.025 steps");

        // Borderline improvement to 0.775 (+0.025 < +0.05 deadband) must HOLD at 0.75 (zero shimmer!).
        float sHold = hyst.ComputeScale("slot.a", canonicalWidth: 100f, canonicalHeight: 16f, availWidth: 78f, availHeight: 24f);
        Assert(Math.Abs(sHold - 0.75f) < 0.0001f, "ComputeScale holds cached scale inside +0.05 upward hysteresis deadband");

        // Improvement to 0.80 (+0.05 meets deadband) grows cleanly to 0.80!
        float sGrow = hyst.ComputeScale("slot.a", canonicalWidth: 100f, canonicalHeight: 16f, availWidth: 80f, availHeight: 24f);
        Assert(Math.Abs(sGrow - 0.80f) < 0.0001f, "ComputeScale grows once quantized scale clears +0.05 deadband");

        // Tighter shrink from 0.80 -> 0.775 happens immediately (zero-frame overflow!).
        float sShrinkAgain = hyst.ComputeScale("slot.a", canonicalWidth: 100f, canonicalHeight: 16f, availWidth: 78f, availHeight: 24f);
        Assert(Math.Abs(sShrinkAgain - 0.775f) < 0.0001f, "ComputeScale shrinks immediately even by a single 0.025 step");

        // 3. Ellipsis truncation when still overflowing at minScale (0.58f).
        var longFit = fitter.Fit(
            "triage.long",
            "[RAISING] ArchmageOfTheSilverFlameOfThrane",
            14f,
            availWidth: 110f,
            availHeight: 24f,
            ProportionalMeasure);
        Assert(Math.Abs(longFit.Scale - DynamicTextFitter.DefaultMinScale) < 0.0001f
               && longFit.Truncated
               && longFit.Text.EndsWith("\u2026", StringComparison.Ordinal)
               && longFit.MeasuredWidth <= 110.5f,
            "DynamicTextFitter clamps at minScale (0.58) and truncates cleanly with ellipsis within availWidth");

        // 4. Bounded cache size (<= 128 scale entries, <= 64 width entries).
        var bounded = new DynamicTextFitter();
        for (int i = 0; i < 200; i++)
        {
            _ = bounded.ComputeScale($"k{i}", 150f, 16f, 100f, 24f);
            _ = bounded.SmoothWidth($"w{i}", 200f + i, nowSeconds: i * 0.1);
        }
        Assert(bounded.CachedScaleCount <= DynamicTextFitter.MaxScaleCacheEntries
               && bounded.CachedWidthCount <= DynamicTextFitter.MaxWidthCacheEntries,
            "DynamicTextFitter enforces bounded scale (<=128) and width (<=64) caches");

        // 5. SmoothWidth ratchet stability: immediate expand, <16px deadband, 1.2s shrink hold, forceReset.
        var rw = new DynamicTextFitter();
        Assert(Math.Abs(rw.SmoothWidth("banner", 400f, 10.0) - 400f) < 0.01f, "SmoothWidth initializes to desired width");
        Assert(Math.Abs(rw.SmoothWidth("banner", 480f, 10.1) - 480f) < 0.01f, "SmoothWidth expands immediately");
        Assert(Math.Abs(rw.SmoothWidth("banner", 468f, 15.0) - 480f) < 0.01f, "SmoothWidth holds width on <16px drop indefinitely");
        Assert(Math.Abs(rw.SmoothWidth("banner", 420f, 15.1) - 480f) < 0.01f, "SmoothWidth holds >=16px drop at start of 1.2s timer");
        Assert(Math.Abs(rw.SmoothWidth("banner", 420f, 16.2) - 480f) < 0.01f, "SmoothWidth holds >=16px drop before 1.2s elapses");
        Assert(Math.Abs(rw.SmoothWidth("banner", 420f, 16.35) - 420f) < 0.01f, "SmoothWidth shrinks once >=16px drop persists for >=1.2s");
        Assert(Math.Abs(rw.SmoothWidth("banner", 300f, 16.4, forceReset: true) - 300f) < 0.01f, "SmoothWidth forceReset shrinks immediately on severity/mode change");

        // 6. Adversarial edges: NaN/Infinity/0/negative inputs and surrogate-pair safe truncation.
        var badInputs = fitter.Fit("edge.nan", "Test", float.NaN, float.PositiveInfinity, -5f, ProportionalMeasure, minScale: float.NaN);
        Assert(float.IsFinite(badInputs.FontSize) && badInputs.FontSize >= 1f && badInputs.Text == "Test",
            "DynamicTextFitter handles NaN/Infinity/negative inputs without throwing");
        string withSurrogate = "Heal \U0001F6E1\U0001F6E1\U0001F6E1 ShieldTankName";
        var surrFit = fitter.Fit("edge.surr", withSurrogate, 14f, availWidth: 65f, availHeight: 24f, ProportionalMeasure);
        bool validUtf16 = true;
        for (int i = 0; i < surrFit.Text.Length; i++)
        {
            if (char.IsHighSurrogate(surrFit.Text[i]) && (i + 1 >= surrFit.Text.Length || !char.IsLowSurrogate(surrFit.Text[i + 1])))
                validUtf16 = false;
        }
        Assert(validUtf16 && surrFit.Truncated && surrFit.MeasuredWidth <= 65.5f,
            "DynamicTextFitter truncation preserves valid UTF-16 surrogate pairs");
    }

    private static void TestRaidHudSchemaMigrationMetamagicsAndHealChannels()
    {
        // 1. One-time RaidHudDefaultSchemaVersion migration on legacy shared & per-character JSON files.
        string dir = Path.Combine(Path.GetTempPath(), "healers-helper-v163-mig-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(dir);
            var store = new SettingsStore(dir);
            // Legacy JSON from v1.6.2: lacks RaidHudDefaultSchemaVersion and has RaidHudEnabled=false.
            File.WriteAllText(store.ConfigPath, """{"PluginEnabled":true,"RaidHudEnabled":false,"HpThresholdPercent":60}""");
            string charPath = store.GetCharacterConfigPath("Moonsea_Warned_Panther");
            Directory.CreateDirectory(Path.GetDirectoryName(charPath)!);
            File.WriteAllText(charPath, """{"PluginEnabled":true,"RaidHudEnabled":false,"HpThresholdPercent":55}""");

            Settings migratedShared = store.Load();
            Assert(migratedShared.RaidHudEnabled && migratedShared.RaidHudDefaultSchemaVersion == 1 && migratedShared.HpThresholdPercent == 60,
                "Legacy shared JSON without RaidHudDefaultSchemaVersion migrates once to RaidHudEnabled=true");

            Settings migratedChar = store.LoadForCharacter("Moonsea_Warned_Panther");
            Assert(migratedChar.RaidHudEnabled && migratedChar.RaidHudDefaultSchemaVersion == 1 && migratedChar.HpThresholdPercent == 55,
                "Legacy per-character JSON without RaidHudDefaultSchemaVersion migrates once to RaidHudEnabled=true");

            // Once user closes Raid HUD (X button / /hh raid), RaidHudEnabled=false MUST stay closed across restarts!
            migratedChar.RaidHudEnabled = false;
            store.SaveForCharacter("Moonsea_Warned_Panther", migratedChar);
            Settings reloadedClosed = store.LoadForCharacter("Moonsea_Warned_Panther");
            Assert(!reloadedClosed.RaidHudEnabled && reloadedClosed.RaidHudDefaultSchemaVersion == 1,
                "Closing Raid HUD after schema v1 stays RaidHudEnabled=false across restarts");

            // 2. QuickCastEntry metamagic bit normalization, mutual exclusion, and JSON round-trip.
            var rawEntry = new QuickCastEntry(0, 0, 0x70012345u, "Curative Admixture: Heal", 0.0, true)
            {
                MetamagicsOn = (ushort)(MetamagicFlags.Quicken | MetamagicFlags.Accelerate | (MetamagicFlags)0x4000),
                MetamagicsOff = (ushort)(MetamagicFlags.Quicken | MetamagicFlags.Maximize),
                Channel = HealChannel.Auto
            };
            var norm = rawEntry.Normalize();
            Assert(norm.MetamagicsOn == (ushort)(MetamagicFlags.Quicken | MetamagicFlags.Accelerate)
                   && norm.MetamagicsOff == (ushort)MetamagicFlags.Maximize
                   && norm.Channel == HealChannel.Auto,
                "QuickCastEntry.Normalize masks unknown metamagic bits and enforces On/Off mutual exclusion");
            Assert(MetamagicCatalog.FormatShortSummary(norm.MetamagicsOn, norm.MetamagicsOff) == "+Qck,-Max,+Acc",
                "MetamagicCatalog.FormatShortSummary formats concise On/Off summary");
            Assert(MetamagicCatalog.SupportedMaskFor(0) == (ushort)MetamagicFlags.DefaultHealingMask,
                "MetamagicCatalog.SupportedMaskFor(0) falls back to DefaultHealingMask");

            reloadedClosed.QuickHealPriority =
            [
                norm,
                new QuickCastEntry(2, 1, 0x70000CFDu, "Harm", 0.0, true) { Channel = HealChannel.Negative }
            ];
            store.SaveForCharacter("Moonsea_Warned_Panther", reloadedClosed);
            Settings rt = store.LoadForCharacter("Moonsea_Warned_Panther");
            Assert(rt.QuickHealPriority.Length == 2
                   && rt.QuickHealPriority[0].MetamagicsOn == norm.MetamagicsOn
                   && rt.QuickHealPriority[0].MetamagicsOff == norm.MetamagicsOff
                   && rt.QuickHealPriority[1].Channel == HealChannel.Negative,
                "SettingsStore JSON round-trips QuickCastEntry MetamagicsOn, MetamagicsOff, and Channel");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        // 3. HealerAbilityClassifier: IsHarmful healing/raise relevance + Auto heal channel inference + member compatibility.
        Assert(HealerAbilityClassifier.IsHealingOrRaiseRelevant("True Resurrection", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Harm", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Inflict Critical Wounds", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Negative Energy Burst", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Curative Admixture: Inflict Serious", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Healing Pillar", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Spring to Summer", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Scroll of Raise Dead", false)
               && HealerAbilityClassifier.IsHealingOrRaiseRelevant("Mystery Dead Spell", canBeAppliedToTheDead: true),
            "HealerAbilityClassifier marks healing, undead, repair, and raise abilities relevant even when IsHarmful=1");
        Assert(!HealerAbilityClassifier.IsHealingOrRaiseRelevant("Fireball", false)
               && !HealerAbilityClassifier.IsHealingOrRaiseRelevant("Charm Person", false)
               && !HealerAbilityClassifier.IsHealingOrRaiseRelevant("Meteor Swarm", false),
            "HealerAbilityClassifier rejects offensive/CC non-healing spells (including Charm vs Harm word boundary)");

        Assert(HealerAbilityClassifier.InferAutoHealChannel("Reconstruct") == HealChannel.Repair
               && HealerAbilityClassifier.InferAutoHealChannel("Curative Admixture: Repair Critical") == HealChannel.Repair
               && HealerAbilityClassifier.InferAutoHealChannel("Harm") == HealChannel.Negative
               && HealerAbilityClassifier.InferAutoHealChannel("Inflict Moderate Wounds") == HealChannel.Negative
               && HealerAbilityClassifier.InferAutoHealChannel("Negative Energy Burst") == HealChannel.Negative
               && HealerAbilityClassifier.InferAutoHealChannel("Death Aura") == HealChannel.Negative
               && HealerAbilityClassifier.InferAutoHealChannel("Curative Admixture: Inflict Serious") == HealChannel.Negative
               && HealerAbilityClassifier.InferAutoHealChannel("Heal") == HealChannel.Positive
               && HealerAbilityClassifier.InferAutoHealChannel("Rejuvenation Cocoon") == HealChannel.Positive
               && HealerAbilityClassifier.InferAutoHealChannel("Curative Admixture: Heal") == HealChannel.Positive,
            "HealerAbilityClassifier.InferAutoHealChannel classifies Repair, Negative, and Positive abilities accurately");

        var living = new WatchedMemberSnapshot(1, "Fleshy", 40, 200, 1, true, false, PositiveHealingMultiplier: 1f, NegativeHealingMultiplier: 0f, RepairHealingMultiplier: 0f);
        var undead = new WatchedMemberSnapshot(2, "PaleMaster", 40, 200, 2, true, false, IsHealBlocked: true, PositiveHealingMultiplier: 0f, NegativeHealingMultiplier: 1f, RepairHealingMultiplier: 0f);
        var construct = new WatchedMemberSnapshot(3, "Warforged", 40, 200, 3, true, false, IsHealBlocked: true, PositiveHealingMultiplier: 0f, NegativeHealingMultiplier: 0f, RepairHealingMultiplier: 1f);

        Assert(HealerAbilityClassifier.CanMemberReceiveChannel(living, HealChannel.Positive)
               && !HealerAbilityClassifier.CanMemberReceiveChannel(living, HealChannel.Negative)
               && !HealerAbilityClassifier.CanMemberReceiveChannel(living, HealChannel.Repair)
               && HealerAbilityClassifier.CanMemberReceiveChannel(living, HealChannel.Universal),
            "CanMemberReceiveChannel accepts Positive/Universal and rejects Negative/Repair on living ally");
        Assert(!HealerAbilityClassifier.CanMemberReceiveChannel(undead, HealChannel.Positive)
               && HealerAbilityClassifier.CanMemberReceiveChannel(undead, HealChannel.Negative)
               && !HealerAbilityClassifier.CanMemberReceiveChannel(undead, HealChannel.Repair)
               && HealerAbilityClassifier.CanMemberReceiveChannel(undead, HealChannel.Universal),
            "CanMemberReceiveChannel accepts Negative/Universal and rejects Positive/Repair on undead Pale Master");
        Assert(!HealerAbilityClassifier.CanMemberReceiveChannel(construct, HealChannel.Positive)
               && !HealerAbilityClassifier.CanMemberReceiveChannel(construct, HealChannel.Negative)
               && HealerAbilityClassifier.CanMemberReceiveChannel(construct, HealChannel.Repair)
               && HealerAbilityClassifier.CanMemberReceiveChannel(construct, HealChannel.Universal),
            "CanMemberReceiveChannel accepts Repair/Universal and rejects Positive/Negative on heal-blocked construct");

        QuickCastEntry[] posOnlyChain = [new QuickCastEntry(1, 1, 0, "Heal")];
        QuickCastEntry[] multiChannelChain =
        [
            new QuickCastEntry(1, 1, 0, "Heal"),
            new QuickCastEntry(1, 2, 0, "Harm"),
            new QuickCastEntry(1, 3, 0, "Reconstruct")
        ];
        Assert(!HealerAbilityClassifier.HasCompatibleHealEntry(undead, posOnlyChain)
               && HealerAbilityClassifier.HasCompatibleHealEntry(undead, multiChannelChain)
               && HealerAbilityClassifier.HasCompatibleHealEntry(construct, multiChannelChain),
            "HasCompatibleHealEntry unblocks Undead and Construct allies when compatible Negative/Repair entries exist");

        // HealerState.Evaluate + SortForTriage honor isHealCompatible delegate for Pale Master / Artificer healers!
        var channelState = new HealerState();
        var sDef = new Settings();
        var evalUndead = channelState.Evaluate(
            [undead],
            sDef,
            10.0,
            isHealCompatible: m => HealerAbilityClassifier.HasCompatibleHealEntry(m, multiChannelChain));
        Assert(evalUndead.Severity == BannerSeverity.LowHp && evalUndead.AlertPlayerId == undead.Id,
            "HealerState.Evaluate alerts on low Undead ally when healer has Negative heal configured");
    }

    private static void TestRaidHudScaleOpacityAndSelfOnlyQuickHeals()
    {
        // 1. RaidHudScale & RaidHudOpacity defaults, validation/clamping, Copy(), and SettingsInput helpers.
        var def = new Settings();
        Assert(Math.Abs(def.RaidHudScale - Settings.DefaultRaidHudScale) < 0.001
               && def.RaidHudOpacity == Settings.DefaultRaidHudOpacity
               && SettingsInput.RaidHudOpacityToPercent(def.RaidHudOpacity) == 88,
            "Settings default RaidHudScale (1.0x) and RaidHudOpacity (224 / 88%) preserve baseline look");

        var invalid = new Settings
        {
            RaidHudScale = double.NaN,
            RaidHudOpacity = 5
        };
        invalid.Validate();
        Assert(Math.Abs(invalid.RaidHudScale - Settings.DefaultRaidHudScale) < 0.001
               && invalid.RaidHudOpacity == Settings.MinRaidHudOpacity,
            "Settings.Validate resets non-finite RaidHudScale to default and clamps low RaidHudOpacity to MinRaidHudOpacity");

        var extremes = new Settings
        {
            RaidHudScale = 9.99,
            RaidHudOpacity = 999
        };
        extremes.Validate();
        Assert(Math.Abs(extremes.RaidHudScale - Settings.MaxRaidHudScale) < 0.001
               && extremes.RaidHudOpacity == Settings.MaxRaidHudOpacity,
            "Settings.Validate clamps high RaidHudScale to 2.00 and RaidHudOpacity to 255");

        var lowScale = new Settings { RaidHudScale = 0.10, RaidHudOpacity = 150 };
        lowScale.Validate();
        Assert(Math.Abs(lowScale.RaidHudScale - Settings.MinRaidHudScale) < 0.001 && lowScale.RaidHudOpacity == 150,
            "Settings.Validate clamps low RaidHudScale to 0.60 while preserving valid RaidHudOpacity");

        var copied = lowScale.Copy();
        Assert(Math.Abs(copied.RaidHudScale - Settings.MinRaidHudScale) < 0.001 && copied.RaidHudOpacity == 150,
            "Settings.Copy preserves RaidHudScale and RaidHudOpacity");

        Assert(SettingsInput.TryRaidHudScale("1.35", out double parsedScale) && Math.Abs(parsedScale - 1.35) < 0.001
               && !SettingsInput.TryRaidHudScale("0.59", out _)
               && !SettingsInput.TryRaidHudScale("2.01", out _)
               && !SettingsInput.TryRaidHudScale("NaN", out _),
            "SettingsInput.TryRaidHudScale accepts 0.60..2.00 and rejects out-of-range or NaN");

        bool opacityRoundTrips = true;
        for (int pct = Settings.MinRaidHudOpacityPercent; pct <= Settings.MaxRaidHudOpacityPercent; pct++)
        {
            int b = SettingsInput.RaidHudOpacityFromPercent(pct);
            if (SettingsInput.RaidHudOpacityToPercent(b) != pct)
            {
                opacityRoundTrips = false;
                break;
            }
        }
        Assert(opacityRoundTrips
               && SettingsInput.TryRaidHudOpacityPercent("75%", out int op75) && SettingsInput.RaidHudOpacityToPercent(op75) == 75
               && !SettingsInput.TryRaidHudOpacityPercent("14", out _)
               && !SettingsInput.TryRaidHudOpacityPercent("101", out _),
            "RaidHudOpacity percent conversion is strictly lossless across 15%..100% and rejects invalid inputs");

        // 2. RaidHudLayout bounds & DynamicTextFitter zero-overflow across min..max scale & 1-col / 2-col viewports.
        var layMin = RaidHudLayout.Compute(6, 1280f, 720f, 13f, 8f, 8f, 24f, 4f, Settings.MinRaidHudScale, Settings.MinRaidHudOpacity);
        var layDef = RaidHudLayout.Compute(6, 1280f, 720f, 13f, 8f, 8f, 24f, 4f, Settings.DefaultRaidHudScale, Settings.DefaultRaidHudOpacity);
        var layMax = RaidHudLayout.Compute(12, 1280f, 720f, 13f, 8f, 8f, 24f, 4f, Settings.MaxRaidHudScale, Settings.MaxRaidHudOpacity);
        var layTinyVp = RaidHudLayout.Compute(12, 320f, 240f, 13f, 8f, 8f, 24f, 4f, Settings.MaxRaidHudScale, Settings.MaxRaidHudOpacity);

        Assert(!layMin.TwoColumns && layMin.RowHeight >= 20f && layMin.RowHeight < layDef.RowHeight
               && layMin.CardWidth < layDef.CardWidth && layMin.BaseRowFontSize < layDef.BaseRowFontSize
               && layMin.EffectiveAlpha < layDef.EffectiveAlpha && layMin.TextAlpha >= 0.45f,
            "RaidHudLayout scales smoothly downward at 0.60x / 15% opacity while keeping legible text alpha");
        Assert(layMax.TwoColumns && layMax.Rows == 6 && layMax.RowHeight > layDef.RowHeight
               && layMax.PanelWidth <= 1280f - 16f && layMax.PanelHeight <= 720f - 16f
               && Math.Abs(layMax.EffectiveAlpha - 1.0f) < 0.001f,
            "RaidHudLayout scales smoothly upward at 2.00x / 100% opacity in 2-column raid mode within viewport bounds");
        Assert(layTinyVp.PanelWidth <= 320f - 16f && layTinyVp.PanelHeight <= 240f - 16f && layTinyVp.CardWidth >= 90f,
            "RaidHudLayout clamps panel dimensions inside small viewports at max scale");

        var fitter = new DynamicTextFitter();
        static (float W, float H) LinearMeasure(string s, float px) => (s.Length * px * 0.56f, px * 1.15f);
        foreach (var lay in new[] { layMin, layDef, layMax, layTinyVp })
        {
            float padX = Math.Clamp(7f * lay.Scale, 4f, 14f);
            float innerW = Math.Max(40f, lay.CardWidth - (padX * 2f));
            float availH = Math.Max(8f, lay.RowHeight - 5f);
            var fitR = fitter.Fit("r." + lay.Scale, "88% +1200", lay.BaseRowFontSize, Math.Max(24f, innerW * 0.44f), availH, LinearMeasure);
            var fitL = fitter.Fit("l." + lay.Scale, "[+ INCAP] ArchmageLongCharacterName", lay.BaseRowFontSize, Math.Max(20f, innerW - fitR.MeasuredWidth - 8f), availH, LinearMeasure);
            Assert(fitR.MeasuredWidth <= Math.Max(24f, innerW * 0.44f) + 0.6f
                   && fitL.MeasuredWidth <= Math.Max(20f, innerW - fitR.MeasuredWidth - 8f) + 0.6f
                   && fitR.MeasuredHeight <= availH + 2.5f,
                $"DynamicTextFitter fits Triage HUD labels without overflow at scale {lay.Scale:0.00}x (panel {lay.PanelWidth:0}px)");
        }

        uint scaledColor = RaidHudLayout.ScalePackedAlpha(0xFF112233u, 0.5f);
        Assert((scaledColor & 0x00FFFFFFu) == 0x00112233u && ((scaledColor >> 24) & 0xFFu) == 128u,
            "RaidHudLayout.ScalePackedAlpha scales alpha channel while preserving RGB");

        // 3. SettingsStore JSON round-trip for RaidHudScale, RaidHudOpacity, and QuickCastEntry.SelfOnly (including legacy default).
        string dir = Path.Combine(Path.GetTempPath(), "healers-helper-v180-settings-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(dir);
            var store = new SettingsStore(dir);

            // Backwards-compat JSON without RaidHudScale, RaidHudOpacity, or SelfOnly on QuickCastEntry:
            File.WriteAllText(store.ConfigPath,
                """{"PluginEnabled":true,"RaidHudEnabled":true,"RaidHudDefaultSchemaVersion":1,"QuickHealPriority":[{"Hotbar":1,"Slot":1,"ActionDid":0,"Name":"Heal","CooldownSeconds":0,"Enabled":true}]}""");
            Settings legacy = store.Load();
            Assert(Math.Abs(legacy.RaidHudScale - 1.0) < 0.001
                   && legacy.RaidHudOpacity == Settings.DefaultRaidHudOpacity
                   && legacy.QuickHealPriority.Length == 1
                   && !legacy.QuickHealPriority[0].SelfOnly,
                "Legacy JSON defaults RaidHudScale=1.0, RaidHudOpacity=224, and QuickCastEntry.SelfOnly=false");

            legacy.RaidHudScale = 1.45;
            legacy.RaidHudOpacity = 128;
            legacy.QuickHealPriority =
            [
                new QuickCastEntry(1, 2, 0u, "Primal Scream", 0.0, true) { SelfOnly = true },
                new QuickCastEntry(1, 1, 0u, "Heal", 0.0, true) { SelfOnly = false }
            ];
            store.Save(legacy);
            Settings rt = store.Load();
            Assert(Math.Abs(rt.RaidHudScale - 1.45) < 0.001
                   && rt.RaidHudOpacity == 128
                   && rt.QuickHealPriority.Length == 2
                   && rt.QuickHealPriority[0].SelfOnly
                   && !rt.QuickHealPriority[1].SelfOnly,
                "SettingsStore JSON round-trips RaidHudScale, RaidHudOpacity, and per-entry QuickCastEntry.SelfOnly");

            Settings copyCheck = rt.Copy();
            Assert(copyCheck.QuickHealPriority[0].SelfOnly && !copyCheck.QuickHealPriority[1].SelfOnly,
                "Settings.Copy preserves QuickCastEntry.SelfOnly");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        // 4. Smart auto-detection for SelfOnly abilities (strictly self-only vs ally-targetable).
        Assert(HealerAbilityClassifier.InferDefaultSelfOnly("Primal Scream")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Potion of Cure Serious Wounds")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Silver Flame Healing Potion")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Oil of Serious Repair")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Second Wind")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Blood Tribute")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Wholeness of Body")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Eternal Flask of Free Movement")
               && HealerAbilityClassifier.InferDefaultSelfOnly("Elixir of Healing"),
            "HealerAbilityClassifier.InferDefaultSelfOnly detects Primal Scream, potions, oils, elixirs, and strictly self-only heals");

        Assert(!HealerAbilityClassifier.InferDefaultSelfOnly("Heal")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Mass Heal")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Cure Serious Wounds")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Lay on Hands")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Rejuvenation Cocoon")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Renewal")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Healing Pillar")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Positive Energy Burst")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Negative Energy Burst")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Scroll of Heal")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Reconstruct")
               && !HealerAbilityClassifier.InferDefaultSelfOnly("Harm"),
            "HealerAbilityClassifier.InferDefaultSelfOnly keeps ally-targetable & party AoE heals as SelfOnly=false");

        // 5. SelfOnly triage & compatibility isolation (Self vs Ally).
        var selfSnap = new WatchedMemberSnapshot(100, "HealerSelf", 40, 200, 0, true, false, PositiveHealingMultiplier: 1f);
        var allySnap = new WatchedMemberSnapshot(200, "PartyAlly", 40, 200, 1, true, false, PositiveHealingMultiplier: 1f);
        var selfOnlyEntry = new QuickCastEntry(1, 1, 0u, "Primal Scream", 0.0, true) { SelfOnly = true };
        var allyHealEntry = new QuickCastEntry(1, 2, 0u, "Heal", 0.0, true) { SelfOnly = false };

        Assert(selfSnap.IsSelf && !allySnap.IsSelf,
            "WatchedMemberSnapshot.IsSelf identifies PartySlotIndex 0 as self and allies as non-self");
        Assert(HealerAbilityClassifier.CanEntryTargetMember(selfOnlyEntry, selfSnap, 100)
               && !HealerAbilityClassifier.CanEntryTargetMember(selfOnlyEntry, allySnap, 100)
               && HealerAbilityClassifier.CanEntryTargetMember(allyHealEntry, allySnap, 100),
            "CanEntryTargetMember permits SelfOnly entries on self and blocks them on allies");

        QuickCastEntry[] selfOnlyChain = [selfOnlyEntry];
        QuickCastEntry[] mixedChain = [selfOnlyEntry, allyHealEntry];
        Assert(HealerAbilityClassifier.HasCompatibleHealEntry(selfSnap, selfOnlyChain, selfCharacterId: 100)
               && !HealerAbilityClassifier.HasCompatibleHealEntry(allySnap, selfOnlyChain, selfCharacterId: 100)
               && HealerAbilityClassifier.HasOnlySelfOnlyHeals(allySnap, selfOnlyChain, selfCharacterId: 100),
            "SelfOnly Positive heal marks self healable but NEVER marks another living ally healable");
        Assert(HealerAbilityClassifier.HasCompatibleHealEntry(selfSnap, mixedChain, selfCharacterId: 100)
               && HealerAbilityClassifier.HasCompatibleHealEntry(allySnap, mixedChain, selfCharacterId: 100)
               && !HealerAbilityClassifier.HasOnlySelfOnlyHeals(allySnap, mixedChain, selfCharacterId: 100),
            "Mixed chain [SelfOnly #1, Ally #2] keeps both self and allies healable");

        var selfOnlyState = new HealerState();
        var alertWithSelfOnlyChain = selfOnlyState.Evaluate(
            [selfSnap with { HitPoints = 180 }, allySnap],
            new Settings(),
            10.0,
            isHealCompatible: m => HealerAbilityClassifier.HasCompatibleHealEntry(m, selfOnlyChain, selfCharacterId: 100));
        Assert(alertWithSelfOnlyChain.Severity == BannerSeverity.None,
            "HealerState.Evaluate skips low ally when healer only has SelfOnly heals configured");
    }

    private static void TestHealingAmplificationSignedNegativeAndTooltipFormatting()
    {
        // 1. Non-undead fleshy with +155 Positive Heal Amp + Epic Past Life +15 Neg/+15 Repair Amp:
        //    In DDO client_gamelogic.dat, Negative_DamageVulnerability (+1.0) on living fleshies is Negative DAMAGE, NOT healing!
        var fleshyProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: 1.0f,
            negVulnRaw: 1.0f,
            repVulnRaw: 0.0f,
            posAmpRaw: 155,
            negAmpRaw: 15,
            repAmpRaw: 15,
            creatureGenusRaw: 0x200000UL, // Humanoid
            negativeNoReductionRaw: 0);
        Assert(!fleshyProfile.IsUndeadForm
               && !fleshyProfile.IsHealBlocked
               && MathF.Abs(fleshyProfile.PositiveHealingMultiplier!.Value - 2.55f) < 0.001f
               && MathF.Abs(fleshyProfile.NegativeHealingMultiplier!.Value) < 0.001f
               && MathF.Abs(fleshyProfile.RepairHealingMultiplier!.Value) < 0.001f,
            "EvaluateHealingProfile computes Pos 2.55x (+155 amp), Neg 0x (not +1x damage!), Repair 0x on living fleshy");

        var fleshySnap = new WatchedMemberSnapshot(
            1, "FleshySelf", 150, 300, 0, true, false,
            IsHealBlocked: fleshyProfile.IsHealBlocked,
            PositiveHealingMultiplier: fleshyProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: fleshyProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: fleshyProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = fleshyProfile.IsUndeadForm,
            BasePositiveHealingMultiplier = fleshyProfile.BasePositiveHealingMultiplier,
            PositiveHealingAmp = fleshyProfile.PositiveHealingAmp,
            NegativeHealingAmp = fleshyProfile.NegativeHealingAmp,
            RepairHealingAmp = fleshyProfile.RepairHealingAmp
        };
        Assert(HealerAbilityClassifier.CanMemberReceiveChannel(fleshySnap, HealChannel.Positive)
               && !HealerAbilityClassifier.CanMemberReceiveChannel(fleshySnap, HealChannel.Negative)
               && !HealerAbilityClassifier.CanMemberReceiveChannel(fleshySnap, HealChannel.Repair)
               && !fleshySnap.IsUndeadForm
               && !fleshySnap.IsConstructRepairable,
            "Living fleshy accepts Positive, rejects Negative & Repair, and is never flagged Undead or Construct");

        string fleshyTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(fleshySnap, healBlockedByRouting: false);
        Assert(fleshyTip.Contains("Healing: Pos 2.55x (+155 amp), Neg 0x, Repair 0x", StringComparison.Ordinal)
               && !fleshyTip.Contains("(+15 amp)", StringComparison.Ordinal)
               && !fleshyTip.Contains("Undead", StringComparison.Ordinal),
            "Living fleshy tooltip shows real Pos 2.55x (+155 amp), Neg 0x, Repair 0x without Epic Past Life +15 amp noise on 0x channels");

        // 2. Living fleshy hit by Cursed Wound (PosVuln=0, NegVuln=+1.0): heal-blocked, NOT falsely Undead!
        var cursedProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: 0.0f, negVulnRaw: 1.0f, repVulnRaw: 0.0f,
            posAmpRaw: 100, negAmpRaw: 0, repAmpRaw: 0,
            creatureGenusRaw: 0x200000UL, negativeNoReductionRaw: 0);
        Assert(cursedProfile.IsHealBlocked && !cursedProfile.IsUndeadForm
               && MathF.Abs(cursedProfile.PositiveHealingMultiplier!.Value) < 0.001f
               && MathF.Abs(cursedProfile.NegativeHealingMultiplier!.Value) < 0.001f,
            "Cursed Wound on living fleshy sets IsHealBlocked=true without falsely flagging IsUndeadForm");

        // 3. Living fleshy hit by Reaper: Plagued Touch (PosAmp = -1000): Pos clamps to 0x and tooltip explains (-1000 amp)!
        var plaguedProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: 1.0f, negVulnRaw: 1.0f, repVulnRaw: 0.0f,
            posAmpRaw: -1000, negAmpRaw: -1000, repAmpRaw: -1000,
            creatureGenusRaw: 0x200000UL, negativeNoReductionRaw: 0);
        var plaguedSnap = new WatchedMemberSnapshot(
            2, "PlaguedTank", 80, 300, 1, true, false,
            IsHealBlocked: plaguedProfile.IsHealBlocked,
            PositiveHealingMultiplier: plaguedProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: plaguedProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: plaguedProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = plaguedProfile.IsUndeadForm,
            PositiveHealingAmp = plaguedProfile.PositiveHealingAmp,
            NegativeHealingAmp = plaguedProfile.NegativeHealingAmp,
            RepairHealingAmp = plaguedProfile.RepairHealingAmp
        };
        string plaguedTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(plaguedSnap, healBlockedByRouting: true);
        Assert(plaguedProfile.IsHealBlocked && !plaguedProfile.IsUndeadForm
               && plaguedTip.Contains("Pos 0x (-1000 amp)", StringComparison.Ordinal),
            "Plagued Touch (-1000 amp) clamps Positive multiplier to 0x, blocks Positive, and displays (-1000 amp) in tooltip");

        // 4. Modern Pale Master / Dark Apostate / Dhampir Undead (PosVuln=0.5, NegVuln=-1.0, Genus=Undead 0x400, PosAmp=50, NegAmp=120):
        var modernUndeadProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: 0.5f, negVulnRaw: -1.0f, repVulnRaw: 0.0f,
            posAmpRaw: 50, negAmpRaw: 120, repAmpRaw: 0,
            creatureGenusRaw: 0x400UL, negativeNoReductionRaw: 0);
        var modernUndeadSnap = new WatchedMemberSnapshot(
            3, "Archlich", 100, 300, 2, true, false,
            IsHealBlocked: modernUndeadProfile.IsHealBlocked,
            PositiveHealingMultiplier: modernUndeadProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: modernUndeadProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: modernUndeadProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = modernUndeadProfile.IsUndeadForm,
            BasePositiveHealingMultiplier = modernUndeadProfile.BasePositiveHealingMultiplier,
            PositiveHealingAmp = modernUndeadProfile.PositiveHealingAmp,
            NegativeHealingAmp = modernUndeadProfile.NegativeHealingAmp,
            RepairHealingAmp = modernUndeadProfile.RepairHealingAmp
        };
        string modernUndeadTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(modernUndeadSnap, healBlockedByRouting: false);
        Assert(modernUndeadProfile.IsUndeadForm && !modernUndeadProfile.IsHealBlocked
               && MathF.Abs(modernUndeadProfile.PositiveHealingMultiplier!.Value - 0.75f) < 0.001f
               && MathF.Abs(modernUndeadProfile.NegativeHealingMultiplier!.Value - 2.20f) < 0.001f
               && HealerAbilityClassifier.CanMemberReceiveChannel(modernUndeadSnap, HealChannel.Negative)
               && HealerAbilityClassifier.CanMemberReceiveChannel(modernUndeadSnap, HealChannel.Positive)
               && modernUndeadTip.Contains("Form: Undead (Negative heals; Positive 50% base)", StringComparison.Ordinal)
               && modernUndeadTip.Contains("Pos 0.75x (+50 amp), Neg 2.2x (+120 amp), Repair 0x", StringComparison.Ordinal),
            "Modern Undead shroud detects IsUndeadForm, computes Pos 0.75x & Neg 2.2x, and allows both Negative and 50%-base Positive");

        // 5. Undead hit with Death to the Undying (Negative_NoReduction = 1): Negative healing blocked!
        var deathUndyingProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: 0.5f, negVulnRaw: -1.0f, repVulnRaw: 0.0f,
            posAmpRaw: 0, negAmpRaw: 120, repAmpRaw: 0,
            creatureGenusRaw: 0x400UL, negativeNoReductionRaw: 1);
        var deathUndyingSnap = new WatchedMemberSnapshot(
            4, "DoomedLich", 100, 300, 3, true, false,
            IsHealBlocked: deathUndyingProfile.IsHealBlocked,
            PositiveHealingMultiplier: deathUndyingProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: deathUndyingProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: deathUndyingProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = deathUndyingProfile.IsUndeadForm
        };
        Assert(deathUndyingProfile.IsUndeadForm
               && MathF.Abs(deathUndyingProfile.NegativeHealingMultiplier!.Value) < 0.001f
               && !HealerAbilityClassifier.CanMemberReceiveChannel(deathUndyingSnap, HealChannel.Negative),
            "Negative_NoReduction (Death to the Undying) blocks Negative healing even on Undead");

        // 6. Warforged Construct (PosVuln=0.5, NegVuln=+1.0, RepVuln=1.0, Genus=LivingConstruct, PosAmp=100, RepAmp=80):
        var wfProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: 0.5f, negVulnRaw: 1.0f, repVulnRaw: 1.0f,
            posAmpRaw: 100, negAmpRaw: 0, repAmpRaw: 80,
            creatureGenusRaw: 0x800000000UL, negativeNoReductionRaw: 0);
        var wfSnap = new WatchedMemberSnapshot(
            5, "ForgedTank", 100, 300, 4, true, false,
            IsHealBlocked: wfProfile.IsHealBlocked,
            PositiveHealingMultiplier: wfProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: wfProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: wfProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = wfProfile.IsUndeadForm,
            PositiveHealingAmp = wfProfile.PositiveHealingAmp,
            NegativeHealingAmp = wfProfile.NegativeHealingAmp,
            RepairHealingAmp = wfProfile.RepairHealingAmp
        };
        string wfTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(wfSnap, healBlockedByRouting: false);
        Assert(!wfProfile.IsUndeadForm && wfSnap.IsConstructRepairable
               && MathF.Abs(wfProfile.PositiveHealingMultiplier!.Value - 1.0f) < 0.001f
               && MathF.Abs(wfProfile.NegativeHealingMultiplier!.Value) < 0.001f
               && MathF.Abs(wfProfile.RepairHealingMultiplier!.Value - 1.80f) < 0.001f
               && wfTip.Contains("Construct: Repair healing supported", StringComparison.Ordinal)
               && wfTip.Contains("Pos 1x (+100 amp), Neg 0x, Repair 1.8x (+80 amp)", StringComparison.Ordinal),
            "Warforged Construct computes Pos 1x (+100 amp), Neg 0x, Repair 1.8x (+80 amp) and formats Construct tooltip");

        // 7. Remote un-replicated party member (all null) & partially-replicated (vuln without amp): graceful degradation without lying!
        var remoteEmptyProfile = LifeStatusEvaluator.EvaluateHealingProfile(null, null, null, null, null, null, null, null);
        var remoteEmptySnap = new WatchedMemberSnapshot(6, "RemoteAlly", 150, 300, 5, true, false);
        string remoteEmptyTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(remoteEmptySnap, healBlockedByRouting: false);
        Assert(!remoteEmptyProfile.IsUndeadForm && !remoteEmptyProfile.IsHealBlocked
               && remoteEmptyProfile.PositiveHealingMultiplier is null
               && remoteEmptyProfile.NegativeHealingMultiplier is null
               && remoteEmptyProfile.RepairHealingMultiplier is null
               && !remoteEmptyTip.Contains("Healing:", StringComparison.Ordinal),
            "Un-replicated remote ally omits Healing tooltip line instead of fabricating static weenie defaults");

        var remotePartialProfile = LifeStatusEvaluator.EvaluateHealingProfile(0.5f, 1.0f, 1.0f, null, null, null, null, null);
        var remotePartialSnap = new WatchedMemberSnapshot(
            7, "RemoteWF", 150, 300, 6, true, false,
            PositiveHealingMultiplier: remotePartialProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: remotePartialProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: remotePartialProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = remotePartialProfile.IsUndeadForm
        };
        string remotePartialTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(remotePartialSnap, healBlockedByRouting: false);
        Assert(remotePartialTip.Contains("Healing: Pos 0.5x, Neg 0x, Repair 1x", StringComparison.Ordinal)
               && !remotePartialTip.Contains("amp", StringComparison.Ordinal),
            "Remote ally without replicated HealingAmplification_* omits (+0 amp) suffix cleanly");

        // 8. Unmodified base Player weenie (0x79000054) defaults in InstanceProperties:
        //    Living fleshy with Humanoid Traits (repVuln=0) and unmodified posVuln/negVuln (absent from InstanceProperties):
        var unmodifiedAmpProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: null, negVulnRaw: null, repVulnRaw: 0.0f,
            posAmpRaw: 155, negAmpRaw: 15, repAmpRaw: 15,
            creatureGenusRaw: null, negativeNoReductionRaw: null, isSelf: true);
        var unmodifiedAmpSnap = new WatchedMemberSnapshot(
            8, "LiveFleshyAmp", 200, 300, 0, true, false,
            IsHealBlocked: unmodifiedAmpProfile.IsHealBlocked,
            PositiveHealingMultiplier: unmodifiedAmpProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: unmodifiedAmpProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: unmodifiedAmpProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = unmodifiedAmpProfile.IsUndeadForm,
            PositiveHealingAmp = unmodifiedAmpProfile.PositiveHealingAmp,
            NegativeHealingAmp = unmodifiedAmpProfile.NegativeHealingAmp,
            RepairHealingAmp = unmodifiedAmpProfile.RepairHealingAmp
        };
        string unmodifiedAmpTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(unmodifiedAmpSnap, healBlockedByRouting: false);
        Assert(unmodifiedAmpTip.Contains("Healing: Pos 2.55x (+155 amp), Neg 0x, Repair 0x", StringComparison.Ordinal)
               && !unmodifiedAmpTip.Contains("(+15 amp)", StringComparison.Ordinal),
            "Unmodified posVuln/negVuln fleshy with +155 Pos amp still emits full Pos 2.55x (+155 amp), Neg 0x, Repair 0x");

        var zeroAmpFleshyProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            posVulnRaw: null, negVulnRaw: null, repVulnRaw: 0.0f,
            posAmpRaw: null, negAmpRaw: null, repAmpRaw: null,
            creatureGenusRaw: null, negativeNoReductionRaw: null, isSelf: false);
        var zeroAmpFleshySnap = new WatchedMemberSnapshot(
            9, "ZeroAmpFleshy", 200, 300, 1, true, false,
            PositiveHealingMultiplier: zeroAmpFleshyProfile.PositiveHealingMultiplier,
            NegativeHealingMultiplier: zeroAmpFleshyProfile.NegativeHealingMultiplier,
            RepairHealingMultiplier: zeroAmpFleshyProfile.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = zeroAmpFleshyProfile.IsUndeadForm
        };
        string zeroAmpFleshyTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(zeroAmpFleshySnap, healBlockedByRouting: false);
        Assert(zeroAmpFleshyTip.Contains("Healing: Pos 1x, Neg 0x, Repair 0x", StringComparison.Ordinal),
            "0-amp fleshy with only repVuln=0 in InstanceProperties preserves Pos 1x and Neg 0x instead of printing only Repair 0x");

        var selfBareProfile = LifeStatusEvaluator.EvaluateHealingProfile(
            null, null, null, null, null, null, null, null, isSelf: true);
        Assert(selfBareProfile.PositiveHealingMultiplier is float spm && MathF.Abs(spm - 1.0f) < 0.001f
               && selfBareProfile.NegativeHealingMultiplier is float snm && MathF.Abs(snm) < 0.001f
               && selfBareProfile.RepairHealingMultiplier is null,
            "Self with bare InstanceProperties defaults to Pos 1x / Neg 0x without fabricating Repair 1x");

        // 9. Warforged + Improved Fortification (Pos=0x, Rep=1x) & Artificer Converter fleshy (posVuln=null, repVuln=1x):
        var wfImpFort = LifeStatusEvaluator.EvaluateHealingProfile(
            0.0f, null, 1.0f, 50, null, 60, 0x800000000UL, 0);
        var wfImpFortSnap = new WatchedMemberSnapshot(
            10, "ImpFortWF", 150, 300, 2, true, false,
            IsHealBlocked: wfImpFort.IsHealBlocked,
            PositiveHealingMultiplier: wfImpFort.PositiveHealingMultiplier,
            NegativeHealingMultiplier: wfImpFort.NegativeHealingMultiplier,
            RepairHealingMultiplier: wfImpFort.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = wfImpFort.IsUndeadForm
        };
        Assert(wfImpFort.IsHealBlocked && !wfImpFort.IsUndeadForm && wfImpFortSnap.IsConstructRepairable
               && !HealerAbilityClassifier.CanMemberReceiveChannel(wfImpFortSnap, HealChannel.Positive)
               && HealerAbilityClassifier.CanMemberReceiveChannel(wfImpFortSnap, HealChannel.Repair),
            "Warforged with Improved Fortification blocks Positive without flagging Undead and remains Repair-healable");

        var converterFleshy = LifeStatusEvaluator.EvaluateHealingProfile(
            null, null, 1.0f, null, null, null, null, null);
        var converterSnap = new WatchedMemberSnapshot(
            11, "ConverterFleshy", 150, 300, 3, true, false,
            PositiveHealingMultiplier: converterFleshy.PositiveHealingMultiplier,
            NegativeHealingMultiplier: converterFleshy.NegativeHealingMultiplier,
            RepairHealingMultiplier: converterFleshy.RepairHealingMultiplier)
        {
            ExplicitUndeadForm = converterFleshy.IsUndeadForm
        };
        string converterTip = LifeStatusEvaluator.FormatHealingProfileTooltipLines(converterSnap, healBlockedByRouting: false);
        Assert(converterSnap.IsConstructRepairable
               && HealerAbilityClassifier.CanMemberReceiveChannel(converterSnap, HealChannel.Positive)
               && HealerAbilityClassifier.CanMemberReceiveChannel(converterSnap, HealChannel.Repair)
               && converterTip.Contains("Healing: Pos 1x, Neg 0x, Repair 1x", StringComparison.Ordinal),
            "Artificer Converter fleshy supports both Positive and Repair and preserves Pos 1x / Neg 0x in tooltip");
    }
}
