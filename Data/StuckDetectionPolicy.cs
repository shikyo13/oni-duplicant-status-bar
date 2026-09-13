using System;

namespace DuplicantStatusBar.Data
{
    internal enum StuckReason { None, Isolated, BedUnreachable }

    internal readonly struct StuckDetectionState
    {
        internal StuckDetectionState(int blockedBedId, float elapsedSeconds, bool isIsolated)
        {
            BlockedBedId = blockedBedId;
            ElapsedSeconds = elapsedSeconds;
            IsIsolated = isIsolated;
        }

        internal int BlockedBedId { get; }
        internal bool IsIsolated { get; }
        internal bool IsTracking => BlockedBedId != 0 || IsIsolated;
        internal float ElapsedSeconds { get; }
        internal bool IsStuck => IsIsolated || (BlockedBedId != 0 &&
            ElapsedSeconds >= StuckDetectionPolicy.ThresholdSeconds);
        internal StuckReason Reason => IsIsolated ? StuckReason.Isolated :
            IsStuck ? StuckReason.BedUnreachable : StuckReason.None;
    }

    internal readonly struct StuckObservation
    {
        internal StuckObservation(
            bool canEvaluate,
            bool isIdle,
            bool isRecoveringBreath,
            bool isMakingMess,
            bool canReachPod,
            bool canReachWarpReceiver,
            bool canReachNonIdleDupe,
            bool canReachAssignedBed,
            int assignedBedId = 0)
        {
            CanEvaluate = canEvaluate;
            IsIdle = isIdle;
            IsRecoveringBreath = isRecoveringBreath;
            IsMakingMess = isMakingMess;
            CanReachPod = canReachPod;
            CanReachWarpReceiver = canReachWarpReceiver;
            CanReachNonIdleDupe = canReachNonIdleDupe;
            CanReachAssignedBed = canReachAssignedBed;
            AssignedBedId = assignedBedId;
        }

        internal bool CanEvaluate { get; }
        internal bool IsIdle { get; }
        internal bool IsRecoveringBreath { get; }
        internal bool IsMakingMess { get; }
        internal bool CanReachPod { get; }
        internal bool CanReachWarpReceiver { get; }
        internal bool CanReachNonIdleDupe { get; }
        internal bool CanReachAssignedBed { get; }
        internal int AssignedBedId { get; }
        internal int BlockedBedId => CanReachAssignedBed ? 0 : AssignedBedId;

        internal bool IsCandidate =>
            IsIdle || IsRecoveringBreath || IsMakingMess;

        internal bool HasReachableAnchor =>
            CanReachPod ||
            CanReachWarpReceiver ||
            CanReachNonIdleDupe ||
            CanReachAssignedBed;
    }

    internal static class StuckDetectionPolicy
    {
        // Confirm the same blocked bed across multiple simulation-time checks.
        // This catches lockouts during ordinary chores without reacting to a
        // single stale navigation result. Actual isolation needs no extra delay.
        internal const float ThresholdSeconds = 2f;

        internal static StuckDetectionState Advance(
            StuckDetectionState previous,
            StuckObservation observation,
            float elapsedSeconds)
        {
            if (!observation.CanEvaluate)
                return default;

            bool isolated = observation.IsCandidate && !observation.HasReachableAnchor;
            int blockedBedId = observation.BlockedBedId;
            if (blockedBedId == 0 || previous.BlockedBedId != blockedBedId)
                return new StuckDetectionState(blockedBedId, 0f, isolated);

            float previousSeconds = previous.ElapsedSeconds;
            if (float.IsNaN(previousSeconds) ||
                float.IsInfinity(previousSeconds) ||
                previousSeconds < 0f)
            {
                previousSeconds = 0f;
            }

            if (float.IsNaN(elapsedSeconds) ||
                float.IsInfinity(elapsedSeconds) ||
                elapsedSeconds <= 0f)
            {
                return new StuckDetectionState(blockedBedId, previousSeconds, isolated);
            }

            return new StuckDetectionState(
                blockedBedId,
                Math.Min(
                    ThresholdSeconds,
                    previousSeconds + elapsedSeconds),
                isolated);
        }
    }
}
