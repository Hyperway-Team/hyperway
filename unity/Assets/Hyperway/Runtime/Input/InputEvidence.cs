using System;

namespace Hyperway.Input
{
    [Serializable]
    public sealed class InputEvidence
    {
        public bool requiresHumanReview = true;
        public long movementFrames,
            lookFrames,
            holdFrames,
            spreadFrames;
        public int stagePreviews,
            gravityPreviews,
            confirmations,
            cancels;

        public void Observe(OperationIntent gesture, bool turning = false)
        {
            if (gesture.Move.sqrMagnitude > 0)
                movementFrames++;
            if (turning || gesture.Look.sqrMagnitude > 0)
                lookFrames++;
            if (gesture.Hold)
                holdFrames++;
            if (gesture.ViewChange != 0)
                spreadFrames++;
            if (gesture.StageStep != 0)
                stagePreviews++;
            if (gesture.GravityStep != 0)
                gravityPreviews++;
            if (gesture.Confirm)
                confirmations++;
            if (gesture.Cancel)
                cancels++;
        }
    }
}
