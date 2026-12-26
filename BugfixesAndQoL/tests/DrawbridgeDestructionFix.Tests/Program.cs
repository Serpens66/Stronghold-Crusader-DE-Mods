using System;
using BugfixesAndQoL.DrawbridgeDestructionFix;

internal static class Program
{
    private static void Main()
    {
        foreach (bool mod in new[] { false, true })
            foreach (bool fix in new[] { false, true })
                if (BridgePolicy.IsEnabled(mod, fix) != (mod && fix))
                    throw new InvalidOperationException("Drawbridge setting mismatch.");
        Console.WriteLine("PASS: host and mod activation. APIShared tests the shared native damage branch.");
    }
}
