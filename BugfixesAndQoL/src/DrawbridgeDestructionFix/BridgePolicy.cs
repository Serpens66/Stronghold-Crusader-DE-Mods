namespace BugfixesAndQoL.DrawbridgeDestructionFix
{
    internal static class BridgePolicy
    {
        internal static bool IsEnabled(bool mod, bool fix) => mod && fix;
    }
}
