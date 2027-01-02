using System;
using BugfixesAndQoL.AI.Market;

internal static class DemandTransitionTests
{
    internal static void Run()
    {
        foreach (bool completed in new[] { false, true })
        {
            VerifyTransition(completed, true);
            if (completed) VerifyTransition(true, false);
        }
        Console.WriteLine("PASS: live and completed ammunition orders switch to construction and AIV and back.");
    }

    private static void VerifyTransition(bool completed, bool material)
    {
        var request = new MarketPendingDemandFix.Request();
        var origin = new MarketAmmoDemandSource.Origin { UnitId = 33, Owner = 2, GlobalId = 52, CreationTick = 42 };
        if (!request.ObserveDemand(0, 0, 10, 1, 1, MarketDemandSourceFamily.Ammo, false, 0, origin, out _))
            throw new Exception("Initial ammunition demand rejected.");
        if (completed) request.Target.ObserveDecisionEnd(0, 10, 1);
        int amount = material ? 15 : 5;
        request.SourceRva = request.PolicySourceRva = material ? 0xCC6E4 : 0x51ADB;
        request.GoalAmount = amount;
        if (!request.ObserveDemand(0, completed ? 0 : 10, amount, 1, 0, material ? default : MarketDemandSourceFamily.Aiv,
            material, 0, default, out bool retained) || retained)
            throw new Exception("New stone demand retained the previous goal.");
        var bytes = MarketDemandSaveCodec.Encode(new[] { request.ToSaveRow(2, 4) });
        var row = MarketDemandSaveCodec.Decode(bytes)[0];
        if (row.Target.ExpectedPending != amount || row.UnitId != 0 || request.AmmoOrigin.UnitId != 0)
            throw new Exception("Stone demand or origin mismatch.");
        var savedAgain = MarketDemandSaveCodec.Decode(MarketDemandSaveCodec.Encode(new[] { row }))[0];
        if (savedAgain.Target.ExpectedPending != amount) throw new Exception("Repeated save lost demand.");
        savedAgain.UnitGlobalId = 52;
        try
        {
            MarketDemandSaveCodec.Encode(new[] { savedAgain });
            throw new Exception("Stale origin was accepted.");
        }
        catch (System.IO.InvalidDataException ex) when (ex.Message.Contains("unexpected ammo origin") &&
            ex.Message.Contains("player=2, good=4") && ex.Message.Contains("pending=" + amount)) { }
        origin.UnitId++;
        request.SourceRva = request.PolicySourceRva = 0xD5791;
        request.GoalAmount = completed ? 12 : 8;
        if (!request.ObserveDemand(0, amount, request.GoalAmount, 1, 1, MarketDemandSourceFamily.Ammo, false, 0, origin, out retained) || retained)
            throw new Exception("New ammunition demand rejected.");
        bytes = MarketDemandSaveCodec.Encode(new[] { request.ToSaveRow(2, 4) });
        var restored = MarketDemandSaveCodec.Decode(bytes)[0];
        if (restored.UnitId != origin.UnitId || restored.Target.MaterialCost != request.GoalAmount)
            throw new Exception("New ammunition identity lost.");
    }
}
