using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using APIShared.Automation;
using APIShared.Modifiers;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private delegate void AimAtUnit(IntPtr manager, int shooter, int target, int speed);
        private delegate void AimAtGround(IntPtr manager, int shooter, int x, int y, int height);

        private static IEnumerable<AutomationWait> CheckAim(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int actor = run.InSimulation(mission, () => Spawn(saved.Owner, -6, eChimps.CHIMP_TYPE_ARCHER));
            int control = run.InSimulation(mission, () => Spawn(saved.Owner, -2, eChimps.CHIMP_TYPE_ARCHER));
            yield return run.WaitForTicks(mission, 5);
            run.InSimulation(mission, () => MarkTimed(actor));
            foreach (int factor in new[] { 15000, 0, 1500, 1000 })
            {
                run.InSimulation(mission, () =>
                {
                    var session = GameEffects.Current;
                    Require(GameEffects.TryGet(EffectDomain.Unit, actor, out var unit), "Lost marksman.");
                    if (factor == 0) Require(session.For(B).TryApply("fog", EffectCatalog.RangedAccuracy,
                        new EffectTarget(unit), 0m), "Missing fog.");
                    if (factor == 1500)
                    {
                        Require(session.For(A).TryRemove("precision") && session.For(A).TryRemove("steady") &&
                            session.For(B).TryRemove("fog"), "Remove aim.");
                        Require(session.For(B).TryApply("focus", EffectCatalog.RangedAccuracy, new EffectTarget(unit), 1.5m) &&
                            session.For(B).TryApply("half", EffectCatalog.GroundAimScatter, new EffectTarget(unit), .5m),
                            "Apply partial scatter.");
                    }
                    if (factor == 1000) Require(session.For(B).TryRemove("half") && session.For(B).TryRemove("focus"),
                        "Remove partial scatter.");
                    return true;
                });
                yield return run.WaitForTicks(mission, 4);
                run.InSimulation(mission, () =>
                {
                    ProbeAim(actor, control, factor);
                    ProbeAim(control, actor, 1000);
                    log.LogInfo("AIM native accuracy=" + factor + " control=1000 verified unit/ground and RNG");
                    return true;
                });
            }
        }

        // Test the actual native aim routines synchronously, without firing a projectile.
        // Restore the two RNG fields written by 7530 before returning to simulation.
        private static unsafe void ProbeAim(int shooter, int target, int factor)
        {
            var session = GameEffects.Current;
            Require(GameEffects.TryGet(EffectDomain.Unit, shooter, out var unit) &&
                GameEffects.TryGet(EffectDomain.Unit, target, out _) &&
                session.TryInspect(unit, EffectCatalog.RangedAccuracy, out var accuracy) &&
                accuracy.Calculated == factor &&
                session.TryInspect(unit, EffectCatalog.GroundAimScatter, out var scatter) &&
                scatter.Calculated == (factor == 1000 ? 1000 : factor == 1500 ? 500 : 0), "Aim selection " + factor);
            bool Patched(IntPtr site) => Marshal.ReadByte(site) == 0xE9 ||
                (Marshal.ReadByte(site) == 0xFF && Marshal.ReadByte(site, 1) == 0x25);
            Require(image != IntPtr.Zero && Patched(image + 0x1808CC) && Patched(image + 0x19754F),
                "Missing aim adapters.");
            var aim = Marshal.GetDelegateForFunctionPointer<AimAtUnit>(image + 0x180590);
            var ground = Marshal.GetDelegateForFunctionPointer<AimAtGround>(image + 0x1971A0);
            var manager = image + 0x67E8400;
            byte* s = (byte*)manager + shooter * 0x490;
            byte* t = (byte*)manager + target * 0x490;
            short* look = (short*)(s + 0x716);
            short* height = (short*)(t + 0x712);
            short* action = (short*)(t + 0x74E);
            short* random = (short*)(image + 0x856A6D2);
            int* cursor = (int*)(image + 0x856A6D0 + 0x9C48);
            short x = look[0], y = look[1], z = look[2], h = height[0], extra = height[1], state = *action, seed = *random;
            int index = *cursor;
            Require(index >= 0 && index < 20000 && *(uint*)(s + 0x6F0) == unit.GlobalId, "Aim layout.");
            try
            {
                *action = 0;
                height[0] = checked((short)(*(short*)(s + 0x712) + 60));
                height[1] = 0;
                // Both residues select the positive height branch if deviation occurs.
                foreach (short roll in new short[] { 7, 295 })
                {
                    *random = roll;
                    int next = (*cursor + 1) % 20000;
                    aim(manager, shooter, target, 8);
                    bool deviate = factor == 0 || (factor == 1000 && roll == 7);
                    int delta = look[2] - height[0];
                    Require(*cursor == next && (deviate ? delta >= 40 && delta < 50 : delta == 0),
                        "Unit aim scale=" + factor + " roll=" + roll + " delta=" + delta + " cursor=" + *cursor + "/" + next);
                }
                *random = 7;
                int gx = *(short*)(s + 0x70E) + 80, gy = *(short*)(s + 0x710) + 80;
                ground(manager, shooter, gx, gy, 100);
                bool exact = look[0] == gx && look[1] == gy && look[2] == 100;
                // Archer with seed 7 subtracts 40 from the requested height before rotation.
                int expectedHeight = factor == 1000 ? 60 : factor == 1500 ? 80 : 100;
                Require(*cursor == (index + 3) % 20000 && exact == (expectedHeight == 100) && look[2] == expectedHeight,
                    "Ground aim scale=" + factor + " offsets=" + (look[0] - gx) + "/" + (look[1] - gy) + "/" + (look[2] - 100));
            }
            finally
            {
                *cursor = index; *random = seed;
                height[0] = h; height[1] = extra; *action = state;
                look[0] = x; look[1] = y; look[2] = z;
            }
        }
    }
}
