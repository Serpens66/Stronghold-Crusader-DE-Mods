namespace InGameTestFramework
{
    // Kept independent of Unity so false-positive boundaries can be checked without starting a game.
    internal static class BaselineMovingTargetProof
    {
        internal static bool IsComplete(bool entered, bool landed, bool lost, bool acceptedInitial,
            bool actualCrestDamage, bool exactAssignmentAtContact, bool acceptedFollowUp,
            bool sameDefenderAlive, bool fullObservationWindow) =>
            entered && landed && !lost && acceptedInitial && actualCrestDamage &&
            (exactAssignmentAtContact || acceptedFollowUp) && sameDefenderAlive && fullObservationWindow;
    }
}
