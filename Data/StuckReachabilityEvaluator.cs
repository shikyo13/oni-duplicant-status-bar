using System.Collections.Generic;
using UnityEngine;

namespace DuplicantStatusBar.Data
{
    internal static class StuckReachabilityEvaluator
    {
        // These are the candidate states used by the installed game's
        // TrappedDuplicantDiagnostic, independent of chore names or locale.
        internal static bool IsBasicallyIdle(KPrefabID prefabId)
        {
            return prefabId != null &&
                (prefabId.HasTag(GameTags.Idle) ||
                 prefabId.HasTag(GameTags.RecoveringBreath) ||
                 prefabId.HasTag(GameTags.MakingMess));
        }

        internal static StuckObservation Observe(
            MinionIdentity identity,
            Navigator navigator,
            KPrefabID prefabId,
            bool canEvaluateWorld,
            List<Component> podTargets,
            List<Component> warpReceiverTargets,
            List<Component> nonIdleTargets)
        {
            bool isIdle = prefabId != null && prefabId.HasTag(GameTags.Idle);
            bool isRecoveringBreath = prefabId != null &&
                prefabId.HasTag(GameTags.RecoveringBreath);
            bool isMakingMess = prefabId != null &&
                prefabId.HasTag(GameTags.MakingMess);
            bool canEvaluate = canEvaluateWorld &&
                identity != null && prefabId != null && navigator != null;

            bool canReachPod = false;
            bool canReachWarpReceiver = false;
            bool canReachNonIdleDupe = false;
            bool canReachAssignedBed = false;
            int assignedBedId = 0;

            // A bed is the duplicant's own destination. Check it even during
            // work, and even if another dupe or the pod is reachable: those do
            // not prove that the route home is open.
            if (canEvaluate)
            {
                var bed = GetAssignedBed(identity);
                if (bed != null && bed.GetMyWorldId() == identity.GetMyWorldId())
                {
                    var approachable = bed.GetComponent<Sleepable>()?.approachable ??
                        bed.GetComponent<IApproachable>();
                    if (approachable != null)
                    {
                        assignedBedId = bed.GetInstanceID();
                        canReachAssignedBed = navigator.CanReach(approachable);
                    }
                }
            }

            if (canEvaluate && IsBasicallyIdle(prefabId) && !canReachAssignedBed)
            {
                canReachPod = CanReachAny(
                    navigator, podTargets);
                if (!canReachPod)
                {
                    canReachWarpReceiver = CanReachAny(
                        navigator, warpReceiverTargets);
                }
                if (!canReachPod && !canReachWarpReceiver)
                {
                    canReachNonIdleDupe = CanReachAny(
                        navigator, nonIdleTargets);
                }
            }

            return new StuckObservation(
                canEvaluate,
                isIdle,
                isRecoveringBreath,
                isMakingMess,
                canReachPod,
                canReachWarpReceiver,
                canReachNonIdleDupe,
                canReachAssignedBed,
                assignedBedId);
        }

        internal static void PrepareTransportTargets(
            int worldId,
            List<Component> podTargets,
            List<Component> warpReceiverTargets)
        {
            podTargets.Clear();
            warpReceiverTargets.Clear();
            var pods = Components.Telepads.Items;
            for (int i = 0; i < pods.Count; i++)
            {
                var target = pods[i];
                if (target == null || target.GetMyWorldId() != worldId)
                    continue;

                AddApproachableTarget(target, podTargets);
            }

            var receivers = Components.WarpReceivers.Items;
            for (int i = 0; i < receivers.Count; i++)
            {
                var target = receivers[i];
                if (target == null || target.GetMyWorldId() != worldId)
                    continue;

                AddApproachableTarget(target, warpReceiverTargets);
            }
        }

        internal static void PrepareNonIdleTargets(
            List<MinionIdentity> dupes, List<Component> targets)
        {
            targets.Clear();
            for (int i = 0; i < dupes.Count; i++)
            {
                var identity = dupes[i];
                if (identity == null) continue;
                var prefabId = identity.GetComponent<KPrefabID>();
                // Every candidate is excluded, including the observed duplicant itself.
                if (prefabId != null && !IsBasicallyIdle(prefabId))
                    AddApproachableTarget(identity, targets);
            }
        }

        internal static void AddApproachableTarget(
            Component source, List<Component> targets)
        {
            if (source == null)
                return;

            var approachable = source.GetComponent<IApproachable>();
            if (approachable is Component component)
                targets.Add(component);
        }

        private static bool CanReachAny(
            Navigator navigator, List<Component> targets)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (target == null)
                    continue;

                var approachable = target as IApproachable;
                if (approachable != null && navigator.CanReach(approachable))
                    return true;
            }

            return false;
        }

        private static Assignable GetAssignedBed(MinionIdentity identity)
        {
            if (identity?.assignableProxy == null)
                return null;

            var proxy = identity.assignableProxy.Get();
            var owner = proxy != null ? proxy.GetComponent<Ownables>() : null;
            var bedSlot = Db.Get()?.AssignableSlots?.Bed;
            return owner == null || bedSlot == null ? null : owner.GetAssignable(bedSlot);
        }
    }
}
