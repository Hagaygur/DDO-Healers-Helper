# Code architecture

## Dual-project shared-core layout

Portable core types live in `src/` and are linked directly into both `src-dh5/HealersHelper.Dh5.csproj` and `tests/HealersHelper.Tests.csproj` with zero duplicated logic:

| File / type | Host | Responsibility |
| --- | --- | --- |
| `Contracts.cs` | Shared | `TrackingMode`, `TargetMethod`, `BannerSeverity`, `HotkeyBinding`, `HealChannel` (`Auto`/`Positive`/`Negative`/`Repair`/`Universal`), `MetamagicFlags` / `MetamagicCatalog`, `HealerAbilityClassifier`, `WatchedMemberSnapshot` (with `TempHitPoints`, `SpellPoints`, `IsIncapacitated`, `IsActionableTarget`, `IsUndeadForm`, `IsConstructRepairable`), `LifeStatusEvaluator` (7 property IDs + `IsPositiveHealBlocked`/`IsRaiseWarded`), `LocationDistanceCalculator` (`160.0f` landblock stride), `RaiseLockoutTracker` (`1.2s`/`4.5s`), `QuickCastEntry` (`MetamagicsOn`/`MetamagicsOff`/`Channel`) / `QuickCastReadiness` / `QuickCastCooldownTracker`, `AlertBannerView`, `IHealerEngineView`, `TargetPolicy` |
| `DynamicTextFitter.cs` | Shared | Jitter-free canonical-digit (`0..9` -> `'8'`) dynamic text fitter (`0.025` quantized downward steps, `+0.05` grow deadband, UTF-16 safe ellipsis truncation) + `SmoothWidth` ratchet controller (`<=128` scale / `<=64` width bounded caches) |
| `UiThemePalette.cs` | Shared | `UiTheme` (`EberronGold`, `CannithArcane`, `FeywildTwilight`) and M3 4-layer dark tonal palettes |
| `Settings.cs` | Shared | 75 validated properties (incl. `RaidHudEnabled=true` + one-time `RaidHudDefaultSchemaVersion=1` migration, `FallbackDeathHp`, `MaxCastRangeMeters=30.0`, `QuickHealSpellDid`, `QuickRaiseSpellDid`, `QuickHealPriority`, `QuickRaisePriority` + `GetEffectiveQuickCastChain`), PID-unique `.tmp` atomic JSON persistence, non-overwriting `.corrupt` quarantine, per-character `characters/<server>_<char>.json` with shared `Theme` sync |
| `OfflineSettingsEngineView.cs` | Shared | File-backed settings & stats persistence delegating to `SettingsStore` when DDO is disconnected |
| `HealerState.cs` | Shared | Evaluates actionability via `isHealCompatible` channel delegate (clears low-HP latches when unactionable), 6-tier `SortForTriage` (Actionable Incap > Low > Healthy > Soulstone > Blocked/Warded/OOR > Muted/DC), hysteresis, TempHP effective-%, `DeadAlertSeconds` suppression |
| `PeopleSavedTracker.cs`, `HealerStats.cs` | Shared | Clutch saves (`damageTaken > PreHealHp`), deathless streak (`LifeState.Dead` only), 8 prestige ranks, reflex timer (`50..10000 ms`), pure ASCII `<= 185` scorecard |
| `TargetRestoreTracker.cs`, `HotkeyMatcher.cs` | Shared | 5-rule healing-priority target restoration and ~250 ms deduplicated hotkey matcher |
| `BannerPresentation.cs`, `StatusHudPresentation.cs` | Shared | Custom 6 hex colors, calm Spectral Violet Soulstone banner (`#2A1538` / `#D8DCE6`), `HudEnabled=false` suppression, 9-zone resize hit testing |
| `HealersHelperPlugin.cs`, `HealerEngine.cs`, `TargetSelector.cs` | DH 4 | `IDdoPlugin`, 120 ms scan loop, `GetPartyMembers()` + self + `GetEntity` (`HitPoints_Temp`, `LifeState`), `SelectObject`/`IKeymap`, hybrid hotkeys, rate-limited error logging |
| `BannerHudController.cs`, `BannerHudWindow.cs`, `StatusHudWindow.cs`, `NativeHud.cs`, `HealersHelperUi.cs`, `SettingsDialog.cs` | DH 4 | STA layered 32bpp DIB HUDs (`WDA_EXCLUDEFROMCAPTURE`, `IsWineRuntime`, `DynamicTextFitter`, spatial HP/THP bar, 20s move/resize/wheel/opacity) + themed WinForms UI |
| `src-dh5/Dh5Plugin.cs`, `Dh5HealerEngine.cs`, `Dh5HealersHelperUi.cs` | DH 5 Beta | `VoK.Sdk.IPlugin` (`5.3.0.0`), batched 2-wave `CollectWorldSnapshotAsync` (7-property + self cooldown/charge/metamagic `UpdateProperties` + scan ms telemetry), `eventProvider.Party`, Priority Cooldown Quick-Heal/Raise Rotation (`InvokeHotbar`/`InvokeAction`, Pos/Neg/Repair/Universal `Channel` routing, per-spell Metamagics `[MM]` via `SetHotbarShortcut` & Bar 20 Slot 10 auto-bind, 1-click Res Scroll equip+cast follow-up), async Build & Hotbar Ability Scanner (`ICharacter.Properties` trained/feat-granted spells & active SLA preservation + `0x0000011C` `IStringInfoProperty`), default-on Raid/Party HUD with `X`-close persistence (`SetRaidHudEnabled(false)`), lock-free zero-`PushFont` `ImGuiNET` render (`CalcTextSizeA` + `DynamicTextFitter`), off-thread `250 ms` debounced per-char saves |

```mermaid
flowchart TD
  A["Shared Core (Settings, UiThemePalette, HealerState, PeopleSavedTracker, TargetRestoreTracker)"] --> B["DH 4 Engine + WinForms + 32bpp DIB HUD (net8.0-windows)"]
  A --> C["DH 5 Async Engine + ImGuiNET DX10/11 HUD + Targetless InvokeHotbar (net10.0 x64)"]
  B --> D["HealersHelper-X.Y.Z-dh4-plugin.zip (3 entries)"]
  C --> E["ci/sign_dh5.py -> HealersHelper-X.Y.Z-dh5-plugin.zip (8 signed root entries)"]
```

## Key behavioral details

- **3-State Life/Death Triage & TempHP:** In DDO, unconscious range scales well past `-10 HP` via Diehard, feats, enhancements, Epic Past Lives, and gear. `LifeStatusEvaluator` uses authoritative live `LifeState` + `Death_SoulStoneID` (`0x10001868`) in entity range (keeping `LifeState.Incapacitated` healable at any negative HP) and falls back out of range to sticky confirmed-dead latching -> cached `HitPoints_IncapacitatedBonus` (`0x10008250`, personal floor `-10 - bonus`) -> configurable `FallbackDeathHp` (default `-200`, `0` = disabled). Incapacitated allies always outrank Living Low HP allies, which always outrank Dead Soulstones (calm Spectral Violet `DEAD — RAISE`, never auto-targeted ahead of a living ally). `HitPoints_Temp` surfaces as `+N THP` in Sovereign Gold (`#F5C542`) on banners and Raid HUD bars.
- **DH 4 vs DH 5 Targeting:** DH 4 selects via `SelectObject(ulong)` (`Auto` / `SdkSelectOnly`) with `TargetRestoreTracker`'s 5 rules (`ExpectedCurrentTargetId`, `0.8 s` settle grace, universal hold while any living ally needs healing, instant cooldown release, mutually exclusive branches). DH 5 preserves all of that AND adds targetless `InvokeHotbar(bar, slot, targetId)` / Cast-by-Spell `InvokeAction(spellDid, targetId)` Quick-Heal/Quick-Raise (left-click Raid HUD row, `/hh heal`, or `QuickCastCriticalHotkey`) with range (`MaxCastRangeMeters`), heal-block (`NO HEAL`), raise-ward (`WARDED`), and per-target Quick-Raise burst lockout (`2` in `1.2 s` -> `4.5 s` `RAISING`) checks without dropping Boss/Tank hard targets.
- **DH 5 Threading, Batched 2-Wave Hydration & Lock-Free Render:** `Dh5HealerEngine` runs `TickAsync()` via a non-reentrant ThreadPool timer; `CollectWorldSnapshotAsync` batches Wave 1 (`InTownAsync` + `GetEntityAsync`) and Wave 2 (`UpdateProperties([0x10000E0Cu, 0x10001868u, 0x10008250u, 0x10000B60u, 0x10000B5Cu, 0x10001CDEu, 0x1000CD04u])`) concurrently in 1–2 frames with `Stopwatch` scan telemetry, tracks party events via `eventProvider.Party`, publishes immutable volatile snapshots read lock-free with zero disk I/O by `ImGui_Render()`, and persists per-character profiles off-thread via a `250 ms` debounced `_diskLock` timer (flushed synchronously on `Dispose()`).

Agent counterpart: [Code map and invariants](../agents/CODE.md).
