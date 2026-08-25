using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DuplicantStatusBar.API.Internal;
using DuplicantStatusBar.Config;
using DuplicantStatusBar.Core;
using DuplicantStatusBar.UI;

namespace DuplicantStatusBar.Data
{
    /// <summary>
    /// Stress severity tiers mapped to border colors (green->lime->yellow->orange->red).
    /// </summary>
    public enum StressTier { Calm, Mild, Stressed, High, Critical }

    /// <summary>
    /// Alert types ordered by internal priority. Bitmask-compatible — each value maps to a bit position in AlertMask.
    /// </summary>
    public enum AlertType
    {
        None,
        Overjoyed,
        Diseased,
        BladderUrgent,
        Overstressed,
        Irradiated,
        Starving,
        Hypothermia,
        Scalding,
        LowHP,
        Suffocating,
        Stuck,
        Idle,
        Incapacitated,
        LowBattery,
        LowGearOil,
        GrindingGears
    }

    /// <summary>
    /// Immutable snapshot of a single duplicant's status, captured every 0.25s by the tracker.
    /// </summary>
    public struct DupeSnapshot
    {
        public string Name;
        public float StressPercent;
        public float HealthPercent;
        public bool HasBreath;
        public float BreathAmount;
        public float BreathMax;
        public float BreathPercent;
        public bool HasOxygenTank;
        public float OxygenTankPercent;
        public bool HasStamina;
        public float StaminaPercent;
        public float BodyTemperature;
        public int AvailableSkillPoints;
        public StressTier Tier;
        public AlertType HighestAlert;
        public uint AlertMask;
        /// <summary>Localized chore name for display. Do not use for logic - it changes with locale.</summary>
        public string ChoreDescription;

        /// <summary>Stable chore identity for logic. Null when the dupe has no chore at all.</summary>
        public ChoreType ChoreTypeRef;

        public string EquippedSuitName;
        public string EquippedOutfitName;
        public string EquippedShoesName;
        public KSelectable Selectable;
        public MinionIdentity Identity;
        public bool IsDiseased;
        public bool IsOverjoyed;
        public float BladderPercent;
        public float CaloriesPercent;
        public bool IsStarving;
        public bool IsIrradiated;
        public bool IsScalding;
        public bool IsHypothermic;
        public bool IsSuffocating;
        public bool IsStuck;
        public bool IsIdle;
        public bool IsIncapacitated;

        /// <summary>Custom alert state from registered external alerts. Null if no custom alerts registered.</summary>
        public Dictionary<string, bool> CustomAlerts;

        public bool IsBionic;
        public float BatteryPercent;
        public float GunkPercent;
        public float GearOilPercent;
        public bool IsLowBattery;
        public bool IsLowGearOil;
        public bool IsGrindingGears;
        public int ChargedElectrobankCount;
        public int ElectrobankCapacity;

        /// <summary>Tests whether a specific alert is active in this snapshot's bitmask.</summary>
        public bool HasAlert(AlertType a) => a != AlertType.None && (AlertMask & (uint)(1 << (int)a)) != 0;

        public bool HasEquippedSuit => !string.IsNullOrEmpty(EquippedSuitName);

        public bool HasEquipment =>
            HasEquippedSuit ||
            !string.IsNullOrEmpty(EquippedOutfitName) ||
            !string.IsNullOrEmpty(EquippedShoesName);

        /// <summary>Priority-ordered alert types. First match in this array becomes HighestAlert.</summary>
        public static readonly AlertType[] AlertPriority = {
            AlertType.Incapacitated, AlertType.Suffocating, AlertType.LowHP,
            AlertType.Scalding, AlertType.Hypothermia, AlertType.Stuck,
            AlertType.GrindingGears, AlertType.Irradiated, AlertType.LowBattery,
            AlertType.Starving, AlertType.Overstressed,
            AlertType.LowGearOil, AlertType.BladderUrgent, AlertType.Diseased,
            AlertType.Overjoyed, AlertType.Idle
        };
    }

    /// <summary>
    /// Polls all living duplicants on the active world every 0.25s, producing DupeSnapshot structs.
    /// Includes stuck/idle detection with configurable thresholds.
    /// </summary>
    public static class DupeStatusTracker
    {
        private static readonly List<DupeSnapshot> snapshots = new List<DupeSnapshot>(35);
        private static readonly Dictionary<int, uint> previousAlertMasks
            = new Dictionary<int, uint>();
        private static Klei.AI.Amount stressAmount;
        private static Klei.AI.Amount healthAmount;
        private static Klei.AI.Amount breathAmount;
        private static Klei.AI.Amount bladderAmount;
        private static Klei.AI.Amount caloriesAmount;
        private static Klei.AI.Amount staminaAmount;
        private static Klei.AI.Amount bionicBatteryAmount;
        private static Klei.AI.Amount bionicOilAmount;
        private static Klei.AI.Amount bionicGunkAmount;
        private static Klei.AI.Amount bionicOxygenTankAmount;
        private static AssignableSlot suitSlot;
        private static AssignableSlot outfitSlot;
        private static AssignableSlot shoesSlot;
        private static bool equipmentSlotsSearched;

        // Stuck/Idle detection state
        private static bool firstTick = true;
        private static readonly Dictionary<int, float> stuckTimers = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> idleTimers = new Dictionary<int, float>();
        private static float stuckCheckTimer;
        private static float lastUpdateTime = -1f;
        private static readonly HashSet<int> liveIds = new HashSet<int>();
        private const float STUCK_CHECK_INTERVAL = 2f;
        private const float STUCK_THRESHOLD = 10f;
        private const float IDLE_THRESHOLD = 30f;
        private const float WARP_CACHE_INTERVAL = 30f;

        // Chore identities used by idle/stuck logic. ChoreType.Name is a localized LocString
        // ("Idle" in English, "Ожидание" in Russian), so logic must compare ChoreType
        // references, never the display name.
        private static ChoreType idleChoreType;
        private static ChoreType recoverBreathChoreType;
        private static ChoreType peeChoreType;
        private static AssignableSlot bedSlot;
        private static bool choreTypesSearched;

        // Reachability targets, rebuilt in place each stuck check so there is no
        // steady-state allocation.
        private static readonly List<int> reachTargetCells = new List<int>(48);
        private static readonly List<int> warpReceiverCells = new List<int>(8);
        private static readonly List<MinionIdentity> worldDupes = new List<MinionIdentity>(35);
        private static float warpCacheTimer;
        private static int lastWorldId = int.MinValue;
        private static bool legacySuffocationStateSearched;
        private static object legacySuffocationState;
        private static bool legacySuffocationMethodSearched;
        private static MethodInfo legacySuffocationMethod;

        // Per-dupe component cache — eliminates redundant GetComponent/GetSMI per tick
        private sealed class DupeCache
        {
            public KSelectable Selectable;
            public PrimaryElement PrimaryElement;
            public ChoreDriver ChoreDriver;
            public MinionResume Resume;
            public Health Health;
            public Navigator Navigator;
            public Klei.AI.Sicknesses Sicknesses;
            public Equipment Equipment;

            public JoyBehaviourMonitor.Instance JoySMI;
            public CalorieMonitor.Instance CalorieSMI;
            public RadiationMonitor.Instance RadiationSMI;
            public ScaldingMonitor.Instance ScaldingSMI;
            public SuffocationMonitor.Instance SuffocationSMI;

            public BionicBatteryMonitor.Instance BatterySMI;
            public BionicOilMonitor.Instance OilSMI;

            public Klei.AI.AmountInstance Stress;
            public Klei.AI.AmountInstance HealthAmt;
            public Klei.AI.AmountInstance Breath;
            public Klei.AI.AmountInstance Bladder;
            public Klei.AI.AmountInstance Calories;
            public Klei.AI.AmountInstance Stamina;
            public Klei.AI.AmountInstance BionicBattery;
            public Klei.AI.AmountInstance BionicOil;
            public Klei.AI.AmountInstance BionicGunk;
            public Klei.AI.AmountInstance BionicOxygenTank;

            public bool IsBionic;
        }

        private static readonly Dictionary<int, DupeCache> dupeCache = new Dictionary<int, DupeCache>(35);

        private static DupeCache GetOrCreateCache(int id, GameObject go)
        {
            if (dupeCache.TryGetValue(id, out var cache))
                return cache;

            cache = new DupeCache
            {
                Selectable = go.GetComponent<KSelectable>(),
                PrimaryElement = go.GetComponent<PrimaryElement>(),
                ChoreDriver = go.GetComponent<ChoreDriver>(),
                Resume = go.GetComponent<MinionResume>(),
                Health = go.GetComponent<Health>(),
                Navigator = go.GetComponent<Navigator>(),
                Sicknesses = go.GetComponent<Klei.AI.Sicknesses>(),

                JoySMI = go.GetSMI<JoyBehaviourMonitor.Instance>(),
                CalorieSMI = go.GetSMI<CalorieMonitor.Instance>(),
                RadiationSMI = go.GetSMI<RadiationMonitor.Instance>(),
                ScaldingSMI = go.GetSMI<ScaldingMonitor.Instance>(),
                SuffocationSMI = go.GetSMI<SuffocationMonitor.Instance>(),

                BatterySMI = go.GetSMI<BionicBatteryMonitor.Instance>(),
                OilSMI = go.GetSMI<BionicOilMonitor.Instance>(),
            };

            cache.IsBionic = cache.BatterySMI != null;

            DSBLog.Log("Cache", $"Created cache for #{id} bionic={cache.IsBionic}" +
                $" battery={cache.BatterySMI != null} oil={cache.OilSMI != null}");

            cache.Stress = stressAmount?.Lookup(go);
            cache.HealthAmt = healthAmount?.Lookup(go);
            cache.Breath = breathAmount?.Lookup(go);
            cache.Bladder = bladderAmount?.Lookup(go);
            cache.Calories = caloriesAmount?.Lookup(go);
            cache.Stamina = staminaAmount?.Lookup(go);
            if (cache.IsBionic)
            {
                cache.BionicBattery = bionicBatteryAmount?.Lookup(go);
                cache.BionicOil = bionicOilAmount?.Lookup(go);
                cache.BionicGunk = bionicGunkAmount?.Lookup(go);
                cache.BionicOxygenTank = bionicOxygenTankAmount?.Lookup(go);
            }

            dupeCache[id] = cache;
            return cache;
        }

        /// <summary>Current frame's dupe snapshots, sorted per user's SortOrder setting.</summary>
        public static IReadOnlyList<DupeSnapshot> Snapshots => snapshots;

        /// <summary>Number of valid live dupes on the active world before portrait filters are applied.</summary>
        public static int ActiveWorldDupeCount { get; private set; }

        /// <summary>
        /// Polls all dupes, computes stress tiers and alert masks, advances stuck/idle timers, and sorts results.
        /// </summary>
        public static void Update()
        {
            snapshots.Clear();
            ActiveWorldDupeCount = 0;

            if (ClusterManager.Instance == null) return;
            if (Components.LiveMinionIdentities.Count == 0) return;

            EnsureAmounts();

            EnsureChoreTypes();

            int worldId = ClusterManager.Instance.activeWorldId;

            // Cell indices are cluster-global (Grid.WorldIdx maps cell -> world), so every
            // cached cell belongs to the world it was collected on. Drop all of it when the
            // player switches asteroids, or dupes on the new world get measured against
            // targets on the old one and all read as unreachable.
            if (worldId != lastWorldId)
            {
                lastWorldId = worldId;
                stuckTimers.Clear();
                reachTargetCells.Clear();
                warpReceiverCells.Clear();
                warpCacheTimer = WARP_CACHE_INTERVAL;
            }

            // Cmps<T>.GetWorldItems allocates a new List<T> per call once the cluster has more
            // than one world, and this runs 4x/second. Filter Items in place instead.
            worldDupes.Clear();
            var allDupes = Components.LiveMinionIdentities.Items;
            for (int i = 0; i < allDupes.Count; i++)
            {
                var candidate = allDupes[i];
                if (candidate == null || candidate.gameObject == null) continue;
                if (candidate.GetMyWorldId() != worldId) continue;
                worldDupes.Add(candidate);
            }
            var dupes = worldDupes;

            var options = StatusBarOptions.Instance;
            float now = Time.unscaledTime;
            float dt = lastUpdateTime < 0f ? 0f : now - lastUpdateTime;
            lastUpdateTime = now;
            if (Time.timeScale == 0f) dt = 0f;  // freeze timers when paused

            // Advance stuck check timer
            bool doStuckCheck = false;
            stuckCheckTimer += dt;
            if (stuckCheckTimer >= STUCK_CHECK_INTERVAL)
            {
                stuckCheckTimer -= STUCK_CHECK_INTERVAL;
                doStuckCheck = true;

                // Warp Receivers have no Components registry, so finding them means a scene
                // scan. Keep that on the slow cadence and rebuild the cheap targets per check.
                warpCacheTimer += STUCK_CHECK_INTERVAL;
                if (warpCacheTimer >= WARP_CACHE_INTERVAL)
                {
                    warpCacheTimer = 0f;
                    RefreshWarpReceiverCells(worldId);
                }

                CollectReachTargets(worldId, dupes);
            }

            liveIds.Clear();

            foreach (var identity in dupes)
            {
                if (identity == null || identity.gameObject == null) continue;
                ActiveWorldDupeCount++;

                var go = identity.gameObject;
                int id = go.GetInstanceID();
                var cache = GetOrCreateCache(id, go);
                RefreshEquipmentCache(identity, cache);

                var snap = new DupeSnapshot
                {
                    Name = go.GetProperName() ?? "???",
                    Identity = identity,
                    Selectable = cache.Selectable,
                    StressPercent = 0f,
                    HealthPercent = 100f,
                    BreathPercent = 100f,
                    OxygenTankPercent = 100f,
                    StaminaPercent = 100f,
                    BodyTemperature = 310.15f,
                    ChoreDescription = "Idle"
                };

                // Stress (already 0–100 percentage)
                if (cache.Stress != null)
                    snap.StressPercent = cache.Stress.value;

                // Health (raw value / max → percentage)
                if (cache.HealthAmt != null)
                {
                    float max = cache.HealthAmt.GetMax();
                    snap.HealthPercent = max > 0f ? cache.HealthAmt.value / max * 100f : 100f;
                }

                // Breath (raw value / max → percentage)
                if (cache.Breath != null)
                {
                    float max = cache.Breath.GetMax();
                    snap.HasBreath = true;
                    snap.BreathAmount = cache.Breath.value;
                    snap.BreathMax = max;
                    snap.BreathPercent = max > 0f ? cache.Breath.value / max * 100f : 100f;
                }

                if (cache.Stamina != null)
                {
                    float max = cache.Stamina.GetMax();
                    snap.HasStamina = true;
                    snap.StaminaPercent = max > 0f ? cache.Stamina.value / max * 100f : 0f;
                }

                // Body temperature
                if (cache.PrimaryElement != null)
                    snap.BodyTemperature = cache.PrimaryElement.Temperature;

                if (cache.Resume != null)
                    snap.AvailableSkillPoints = cache.Resume.AvailableSkillpoints;

                // Current chore. Keep the localized name for display and the ChoreType
                // reference for logic - see ChoreTypeRef.
                if (cache.ChoreDriver != null)
                {
                    var chore = cache.ChoreDriver.GetCurrentChore();
                    if (chore?.choreType != null)
                    {
                        snap.ChoreTypeRef = chore.choreType;
                        snap.ChoreDescription = chore.choreType.Name;
                    }
                }

                PopulateEquipment(ref snap, cache);

                // Disease
                snap.IsDiseased = cache.Sicknesses != null && cache.Sicknesses.IsInfected();

                // Overjoyed (JoyBehaviourMonitor in 'overjoyed' state)
                snap.IsOverjoyed = cache.JoySMI != null && cache.JoySMI.IsInsideState(cache.JoySMI.sm.overjoyed);

                // Bladder
                if (cache.Bladder != null) snap.BladderPercent = cache.Bladder.value;

                // Calories
                if (cache.Calories != null)
                {
                    float max = cache.Calories.GetMax();
                    snap.CaloriesPercent = max > 0f ? cache.Calories.value / max * 100f : 100f;
                }

                // Starving
                snap.IsStarving = cache.CalorieSMI != null && cache.CalorieSMI.IsStarving();

                // Radiation sickness (DLC-safe — null in base game)
                snap.IsIrradiated = cache.RadiationSMI != null && cache.RadiationSMI.sm.isSick.Get(cache.RadiationSMI);

                // Scalding / Hypothermia (ScaldingMonitor SM state — matches vanilla status items)
                snap.IsScalding = cache.ScaldingSMI != null && cache.ScaldingSMI.IsScalding();
                snap.IsHypothermic = cache.ScaldingSMI != null && cache.ScaldingSMI.IsInsideState(cache.ScaldingSMI.sm.scolding);

                // Suffocating (SM danger state, with build-specific low breath fallback)
                snap.IsSuffocating = IsSuffocating(cache.SuffocationSMI, snap.BreathPercent);

                // Incapacitated (health system state)
                snap.IsIncapacitated = cache.Health != null && cache.Health.IsIncapacitated();

                // Bionic detection
                snap.IsBionic = cache.IsBionic;
                if (cache.IsBionic)
                {
                    if (cache.BionicBattery != null)
                    {
                        float max = cache.BionicBattery.GetMax();
                        snap.BatteryPercent = max > 0f ? cache.BionicBattery.value / max * 100f : 0f;
                    }
                    if (cache.BatterySMI != null)
                    {
                        snap.ChargedElectrobankCount = cache.BatterySMI.ChargedElectrobankCount;
                        snap.ElectrobankCapacity = cache.BatterySMI.ElectrobankCountCapacity;
                        snap.IsLowBattery = cache.BatterySMI.ChargedElectrobankCount <= 1;
                    }
                    if (cache.OilSMI != null)
                    {
                        float oilPct = cache.OilSMI.CurrentOilPercentage;
                        snap.GearOilPercent = oilPct * 100f;
                        snap.IsLowGearOil = oilPct <= 0.2f;
                        snap.IsGrindingGears = cache.OilSMI.CurrentOilMass <= 0f;
                    }
                    if (cache.BionicGunk != null)
                    {
                        float max = cache.BionicGunk.GetMax();
                        snap.GunkPercent = max > 0f ? cache.BionicGunk.value / max * 100f : 0f;
                    }
                    if (cache.BionicOxygenTank != null)
                    {
                        float max = cache.BionicOxygenTank.GetMax();
                        snap.HasOxygenTank = true;
                        snap.OxygenTankPercent = max > 0f
                            ? cache.BionicOxygenTank.value / max * 100f
                            : 0f;
                    }

                    DSBLog.Log("Bionic", $"{snap.Name}: battery={snap.BatteryPercent:F0}%" +
                        $" banks={snap.ChargedElectrobankCount}/{snap.ElectrobankCapacity}" +
                        $" oil={snap.GearOilPercent:F0}% gunk={snap.GunkPercent:F0}% oxygen={snap.OxygenTankPercent:F0}%" +
                        $" alerts=[bat={snap.IsLowBattery} oil={snap.IsLowGearOil} grind={snap.IsGrindingGears}]");
                }

                // Idle detection: accumulate time when the dupe has no chore, or the idle one.
                bool isIdleChore = IsIdleChore(snap.ChoreTypeRef);
                if (isIdleChore)
                {
                    idleTimers.TryGetValue(id, out float elapsed);
                    idleTimers[id] = elapsed + dt;
                }
                else
                {
                    idleTimers[id] = 0f;
                }
                idleTimers.TryGetValue(id, out float idleElapsed);
                snap.IsIdle = idleElapsed >= IDLE_THRESHOLD;

                // Stuck detection: a dupe counts as stuck when it is idle, recovering breath,
                // or making a mess, AND cannot reach a Printing Pod, Warp Receiver, working
                // duplicant, or its assigned bed, for STUCK_THRESHOLD confirmed seconds.
                if (doStuckCheck)
                {
                    int bedCell = GetAssignedBedCell(identity);
                    bool eligible = isIdleChore
                        || snap.ChoreTypeRef == recoverBreathChoreType
                        || snap.ChoreTypeRef == peeChoreType;
                    bool haveTargets = reachTargetCells.Count > 0 || bedCell >= 0;

                    // With nothing to measure against, being stranded is unprovable. Zero the
                    // timer rather than leaving it latched at whatever it last reached.
                    if (!eligible || !haveTargets || cache.Navigator == null)
                    {
                        stuckTimers[id] = 0f;
                    }
                    else
                    {
                        stuckTimers.TryGetValue(id, out float stuckElapsed);
                        stuckTimers[id] = CanReachAnyTarget(cache.Navigator, bedCell)
                            ? 0f
                            : stuckElapsed + STUCK_CHECK_INTERVAL;
                    }
                }
                stuckTimers.TryGetValue(id, out float stuckTime);
                snap.IsStuck = stuckTime >= STUCK_THRESHOLD;

                liveIds.Add(id);

                // Compute derived values
                snap.Tier = ComputeTier(snap.StressPercent, options);
                ComputeAlerts(snap, options, out var mask, out var highest);
                snap.AlertMask = mask;
                snap.HighestAlert = highest;

                // Diff built-in alerts for change events
                previousAlertMasks.TryGetValue(id, out uint prevMask);
                uint changed = mask ^ prevMask;
                if (changed != 0)
                {
                    DSBLog.Log("Alert", $"{snap.Name}: mask 0x{prevMask:X5}→0x{mask:X5} highest={snap.HighestAlert}");
                    previousAlertMasks[id] = mask;
                    foreach (var a in DupeSnapshot.AlertPriority)
                    {
                        uint bit = (uint)(1 << (int)a);
                        if ((changed & bit) != 0)
                            AlertRegistry.FireAlertChanged(
                                new API.Experimental.AlertChangedEvent(
                                    identity, "Builtin." + a, (mask & bit) != 0));
                    }
                }

                // Custom alerts from API registrations
                snap.CustomAlerts = AlertRegistry.EvaluateCustomAlerts(identity, id);

                // Fire snapshot updated event
                AlertRegistry.FireSnapshotUpdated(
                    new API.Experimental.SnapshotEvent(snap));

                // Apply filters (per-dupe, smart filters, role filter)
                bool filtered = false;
                string filterReason = null;
                if (SortFilterPopup.HiddenDupes.Count > 0 && SortFilterPopup.HiddenDupes.Contains(snap.Name))
                { filtered = true; filterReason = "hiddenDupe"; }
                else if (SortFilterPopup.AlertsOnly && snap.AlertMask == 0)
                { filtered = true; filterReason = "alertsOnly"; }
                else if (SortFilterPopup.StressedOnly && snap.Tier < StressTier.Stressed)
                { filtered = true; filterReason = "stressedOnly"; }
                else if (SortFilterPopup.HiddenRoles.Count > 0)
                {
                    var resume = go.GetComponent<MinionResume>();
                    string hat = resume?.CurrentHat ?? "";
                    if (SortFilterPopup.HiddenRoles.Contains(hat))
                    { filtered = true; filterReason = "hiddenRole:" + hat; }
                }

                if (firstTick && DSBLog.Active && filtered)
                    DSBLog.Log("Filter", $"Dropped '{snap.Name}' — reason={filterReason}");

                if (filtered) continue;
                snapshots.Add(snap);
            }

            // First-tick diagnostic: log all dupe names vs filter state
            if (firstTick && DSBLog.Active)
            {
                var allNames = new System.Text.StringBuilder();
                foreach (var s in snapshots)
                    allNames.Append(allNames.Length > 0 ? ", " : "").Append(s.Name);
                DSBLog.Log("Filter", $"Pre-filter={ActiveWorldDupeCount} post-filter={snapshots.Count}" +
                    $" showing=[{allNames}]");
                if (SortFilterPopup.HiddenDupes.Count > 0)
                    DSBLog.Log("Filter", $"HiddenDupes stored names: [{string.Join(", ", SortFilterPopup.HiddenDupes)}]");
                firstTick = false;
            }

            // Prune stale timer entries for dead/departed dupes
            if (liveIds.Count > 0)
            {
                PruneTimers(liveIds);
                AlertRegistry.PruneState(liveIds);
                if (previousAlertMasks.Count > liveIds.Count + 5)
                    RemoveStaleKeys(previousAlertMasks, liveIds);
            }

            // Periodic debug summary (every ~5s when logging enabled)
            if (DSBLog.Active && (int)(now / 5f) != (int)((now - dt) / 5f))
            {
                int bionicCount = 0;
                foreach (var s in snapshots) { if (s.IsBionic) bionicCount++; }
                DSBLog.Log("Tick", $"dupes={snapshots.Count} bionic={bionicCount}" +
                    $" cache={dupeCache.Count} world={worldId}");
            }

            SortSnapshots();
        }

        private static bool IsIdleChore(ChoreType choreType)
        {
            // No chore at all reads as idle, matching how the game presents an unoccupied dupe.
            return choreType == null || choreType == idleChoreType;
        }

        /// <summary>
        /// Rebuilds the shared reachability targets for the active world: Printing Pods, Warp
        /// Receivers, and duplicants who currently have real work.
        /// </summary>
        private static void CollectReachTargets(int worldId, List<MinionIdentity> dupes)
        {
            reachTargetCells.Clear();

            var pads = Components.Telepads.Items;
            for (int i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null || pad.gameObject == null) continue;
                if (pad.GetMyWorldId() != worldId) continue;
                reachTargetCells.Add(Grid.PosToCell(pad.transform.position));
            }

            for (int i = 0; i < warpReceiverCells.Count; i++)
                reachTargetCells.Add(warpReceiverCells[i]);

            // A stuck-eligible dupe is by definition idle, recovering breath, or making a mess,
            // so it can never appear in this list and cannot satisfy the test with itself.
            for (int i = 0; i < dupes.Count; i++)
            {
                var identity = dupes[i];
                if (identity == null || identity.gameObject == null) continue;

                var go = identity.gameObject;
                var cache = GetOrCreateCache(go.GetInstanceID(), go);
                if (cache.ChoreDriver == null) continue;

                var chore = cache.ChoreDriver.GetCurrentChore();
                var choreType = chore?.choreType;
                if (IsIdleChore(choreType)
                    || choreType == recoverBreathChoreType
                    || choreType == peeChoreType)
                    continue;

                reachTargetCells.Add(Grid.PosToCell(go.transform.position));
            }
        }

        private static void RefreshWarpReceiverCells(int worldId)
        {
            warpReceiverCells.Clear();
            try
            {
                var receivers = UI.StatusBarScreen.FindSceneObjects<WarpReceiver>();
                for (int i = 0; i < receivers.Length; i++)
                {
                    var receiver = receivers[i];
                    if (receiver == null || receiver.gameObject == null) continue;
                    if (receiver.GetMyWorldId() != worldId) continue;
                    warpReceiverCells.Add(Grid.PosToCell(receiver.transform.position));
                }
            }
            catch (Exception ex)
            {
                DSBLog.Log("Stuck", $"Warp receiver scan failed: {ex.Message}");
            }
        }

        /// <summary>
        /// True when the navigator can path to any reachability target. GetNavigationCost is an
        /// O(1) lookup into the dupe's own precomputed PathGrid, not a pathfind, so scanning
        /// every target per dupe is cheap.
        /// </summary>
        private static bool CanReachAnyTarget(Navigator navigator, int bedCell)
        {
            if (bedCell >= 0 && navigator.GetNavigationCost(bedCell) >= 0)
                return true;

            for (int i = 0; i < reachTargetCells.Count; i++)
            {
                if (navigator.GetNavigationCost(reachTargetCells[i]) >= 0)
                    return true;
            }
            return false;
        }

        private static int GetAssignedBedCell(MinionIdentity identity)
        {
            if (bedSlot == null || identity == null || identity.assignableProxy == null)
                return -1;

            var proxy = identity.assignableProxy.Get();
            if (proxy == null) return -1;

            var assignables = proxy.GetComponent<Assignables>();
            var bed = assignables?.GetAssignable(bedSlot);
            if (bed == null || bed.gameObject == null) return -1;

            return Grid.PosToCell(bed.transform.position);
        }

        private static void PruneTimers(HashSet<int> liveIds)
        {
            // Only prune occasionally (piggybacks on stuck check interval)
            if (stuckTimers.Count > liveIds.Count + 5)
                RemoveStaleKeys(stuckTimers, liveIds);
            if (idleTimers.Count > liveIds.Count + 5)
                RemoveStaleKeys(idleTimers, liveIds);
            if (dupeCache.Count > liveIds.Count + 5)
                RemoveStaleKeys(dupeCache, liveIds);
        }

        private static void RemoveStaleKeys<T>(Dictionary<int, T> dict, HashSet<int> liveIds)
        {
            var stale = new List<int>();
            foreach (var key in dict.Keys)
            {
                if (!liveIds.Contains(key))
                    stale.Add(key);
            }
            for (int i = 0; i < stale.Count; i++)
                dict.Remove(stale[i]);
        }

        private static void EnsureAmounts()
        {
            if (stressAmount != null) return;
            var db = Db.Get();
            if (db?.Amounts == null) return;
            stressAmount = db.Amounts.Stress;
            healthAmount = db.Amounts.HitPoints;
            breathAmount = db.Amounts.Breath;
            bladderAmount = db.Amounts.Bladder;
            caloriesAmount = db.Amounts.Calories;
            staminaAmount = db.Amounts.Stamina;
            bionicBatteryAmount = db.Amounts.Get("BionicInternalBattery");
            bionicOilAmount = db.Amounts.Get("BionicOil");
            bionicGunkAmount = db.Amounts.Get("BionicGunk");
            bionicOxygenTankAmount = db.Amounts.Get("BionicOxygenTank");
        }

        private static void EnsureChoreTypes()
        {
            if (choreTypesSearched) return;

            try
            {
                var db = Db.Get();
                var choreTypes = db?.ChoreTypes;
                if (choreTypes == null) return;

                choreTypesSearched = true;
                idleChoreType = choreTypes.Idle;
                recoverBreathChoreType = choreTypes.RecoverBreath;
                peeChoreType = choreTypes.Pee;
                bedSlot = db.AssignableSlots?.Bed;

                DSBLog.Log("Stuck",
                    $"Chore types resolved idle={idleChoreType?.Id} breath={recoverBreathChoreType?.Id}" +
                    $" pee={peeChoreType?.Id} bedSlot={bedSlot != null}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DSB] Failed to resolve chore types: {ex}");
            }
        }

        private static bool IsSuffocating(SuffocationMonitor.Instance smi, float breathPercent)
        {
            if (TryIsInsideLegacySuffocationState(smi))
                return true;

            if (GameCompatibility.UsesIntegerBreathDisplay)
                return breathPercent <= 0f;

            return breathPercent < 30f;
        }

        private static bool TryIsInsideLegacySuffocationState(SuffocationMonitor.Instance smi)
        {
            if (smi == null) return false;

            try
            {
                object state = GetLegacySuffocationState(smi);
                if (state == null) return false;

                MethodInfo method = GetLegacySuffocationMethod(smi, state);
                if (method == null) return false;

                object result = method.Invoke(smi, new[] { state });
                return result is bool inside && inside;
            }
            catch (Exception ex)
            {
                DSBLog.Log("Compat", $"Legacy suffocation state unavailable: {ex.GetType().Name}");
                return false;
            }
        }

        private static object GetLegacySuffocationState(SuffocationMonitor.Instance smi)
        {
            if (legacySuffocationStateSearched)
                return legacySuffocationState;

            legacySuffocationStateSearched = true;
            object sm = GetMemberValue(smi, "sm");
            object noOxygen = GetMemberValue(sm, "noOxygen");
            legacySuffocationState = GetMemberValue(noOxygen, "suffocating");
            return legacySuffocationState;
        }

        private static MethodInfo GetLegacySuffocationMethod(SuffocationMonitor.Instance smi, object state)
        {
            if (legacySuffocationMethodSearched)
                return legacySuffocationMethod;

            legacySuffocationMethodSearched = true;
            var methods = smi.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                if (method.Name != "IsInsideState") continue;
                var parameters = method.GetParameters();
                if (parameters.Length != 1) continue;
                if (!parameters[0].ParameterType.IsAssignableFrom(state.GetType())) continue;

                legacySuffocationMethod = method;
                break;
            }
            return legacySuffocationMethod;
        }

        private static object GetMemberValue(object owner, string memberName)
        {
            if (owner == null) return null;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type type = owner.GetType();

            var property = type.GetProperty(memberName, flags);
            if (property != null)
                return property.GetValue(owner, null);

            var field = type.GetField(memberName, flags);
            return field?.GetValue(owner);
        }

        private static void RefreshEquipmentCache(MinionIdentity identity, DupeCache cache)
        {
            if (identity == null || cache == null || cache.Equipment != null)
                return;

            if (identity.assignableProxy == null)
                return;

            var proxy = identity.assignableProxy.Get();
            if (proxy != null)
                cache.Equipment = proxy.GetComponent<Equipment>();
        }

        private static void PopulateEquipment(ref DupeSnapshot snap, DupeCache cache)
        {
            if (cache?.Equipment == null)
                return;

            EnsureEquipmentSlots();
            snap.EquippedSuitName = GetEquippedEquipmentName(cache.Equipment, suitSlot);
            snap.EquippedOutfitName = GetEquippedEquipmentName(cache.Equipment, outfitSlot);
            snap.EquippedShoesName = GetEquippedEquipmentName(cache.Equipment, shoesSlot);
        }

        private static void EnsureEquipmentSlots()
        {
            if (equipmentSlotsSearched)
                return;

            equipmentSlotsSearched = true;
            suitSlot = ResolveAssignableSlot("Suit");
            outfitSlot = ResolveAssignableSlot("Outfit");
            shoesSlot = ResolveAssignableSlot("Shoes");
        }

        private static AssignableSlot ResolveAssignableSlot(string slotId)
        {
            var slots = Db.Get()?.AssignableSlots?.resources;
            if (slots == null)
                return null;

            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot != null && string.Equals(slot.Id, slotId, StringComparison.Ordinal))
                    return slot;
            }
            return null;
        }

        private static string GetEquippedEquipmentName(Equipment equipment, AssignableSlot slot)
        {
            if (equipment == null || slot == null)
                return null;

            try
            {
                var slotInstance = equipment.GetSlot(slot);
                var equippable = slotInstance?.assignable as Equippable;
                if (equippable == null || !equippable.isEquipped)
                    return null;

                string name = equippable.def.Name;
                return string.IsNullOrEmpty(name) ? equippable.def.Id : name;
            }
            catch (Exception ex)
            {
                DSBLog.Log("Equipment", $"Unable to read equipped item: {ex.GetType().Name}");
                return null;
            }
        }

        private static StressTier ComputeTier(float stress, StatusBarOptions opts)
        {
            if (stress >= opts.HighThreshold) return StressTier.Critical;
            if (stress >= opts.StressedThreshold) return StressTier.High;
            if (stress >= opts.MildThreshold) return StressTier.Stressed;
            if (stress >= opts.CalmThreshold) return StressTier.Mild;
            return StressTier.Calm;
        }

        private static void ComputeAlerts(DupeSnapshot snap, StatusBarOptions opts,
            out uint mask, out AlertType highest)
        {
            mask = 0;
            highest = AlertType.None;

            if (opts.AlertSuffocating && snap.IsSuffocating)
                mask |= (uint)(1 << (int)AlertType.Suffocating);
            if (opts.AlertLowHP && snap.HealthPercent < 30f)
                mask |= (uint)(1 << (int)AlertType.LowHP);
            if (opts.AlertScalding && snap.IsScalding)
                mask |= (uint)(1 << (int)AlertType.Scalding);
            if (opts.AlertHypothermia && snap.IsHypothermic)
                mask |= (uint)(1 << (int)AlertType.Hypothermia);
            if (opts.AlertIrradiated && snap.IsIrradiated)
                mask |= (uint)(1 << (int)AlertType.Irradiated);
            if (opts.AlertStarving && snap.IsStarving)
                mask |= (uint)(1 << (int)AlertType.Starving);
            if (opts.AlertOverstressed && snap.StressPercent >= 100f)
                mask |= (uint)(1 << (int)AlertType.Overstressed);
            if (opts.AlertBladder && snap.BladderPercent >= 90f)
                mask |= (uint)(1 << (int)AlertType.BladderUrgent);
            if (opts.AlertDiseased && snap.IsDiseased)
                mask |= (uint)(1 << (int)AlertType.Diseased);
            if (opts.AlertOverjoyed && snap.IsOverjoyed)
                mask |= (uint)(1 << (int)AlertType.Overjoyed);
            if (opts.AlertStuck && snap.IsStuck)
                mask |= (uint)(1 << (int)AlertType.Stuck);
            if (opts.AlertIdle && snap.IsIdle)
                mask |= (uint)(1 << (int)AlertType.Idle);
            if (opts.AlertIncapacitated && snap.IsIncapacitated)
                mask |= (uint)(1 << (int)AlertType.Incapacitated);
            if (opts.AlertLowBattery && snap.IsLowBattery)
                mask |= (uint)(1 << (int)AlertType.LowBattery);
            if (opts.AlertLowGearOil && snap.IsLowGearOil)
                mask |= (uint)(1 << (int)AlertType.LowGearOil);
            if (opts.AlertGrindingGears && snap.IsGrindingGears)
                mask |= (uint)(1 << (int)AlertType.GrindingGears);

            // Highest = first set bit in priority order
            foreach (var a in DupeSnapshot.AlertPriority)
            {
                if ((mask & (uint)(1 << (int)a)) != 0)
                {
                    highest = a;
                    break;
                }
            }
        }

        /// <summary>Re-sorts the snapshot list according to the current SortOrder option.</summary>
        public static void SortSnapshots()
        {
            var order = StatusBarOptions.Instance.SortOrder;
            switch (order)
            {
                case SortOrder.StressDescending:
                    snapshots.Sort((a, b) =>
                    {
                        int cmp = b.StressPercent.CompareTo(a.StressPercent);
                        return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                    });
                    break;
                case SortOrder.Alphabetical:
                    snapshots.Sort((a, b) =>
                        string.Compare(a.Name, b.Name, StringComparison.Ordinal));
                    break;
                case SortOrder.Role:
                    snapshots.Sort((a, b) =>
                    {
                        var ra = a.Identity?.GetComponent<MinionResume>();
                        var rb = b.Identity?.GetComponent<MinionResume>();
                        string ha = ra?.CurrentHat ?? "";
                        string hb = rb?.CurrentHat ?? "";
                        int cmp = string.Compare(ha, hb, StringComparison.Ordinal);
                        return cmp != 0 ? cmp :
                            string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                    });
                    break;
                case SortOrder.CaloriesAscending:
                    snapshots.Sort((a, b) =>
                    {
                        float va = a.IsBionic ? a.BatteryPercent : a.CaloriesPercent;
                        float vb = b.IsBionic ? b.BatteryPercent : b.CaloriesPercent;
                        int cmp = va.CompareTo(vb);
                        return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                    });
                    break;
            }
        }
    }
}
