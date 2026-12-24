using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using APIShared;
using APIShared.GameModes;
using APIShared.Multiplayer;
using APIShared.Patching;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SHCDESE.API;

namespace BugfixesAndQoL.SiegeCrew
{
    internal static class FixesSiegeTentDirectionCorrection
    {
        private const string HookId = "BugfixesAndQoL.FixesSiegeTentDirection";
        private const string AgreementFeature = "fixes-siege-tent-direction-v1";
        private const string FixesSha256 = "56C006DC4FDBBACE99C1082DD745141FC0E7D29DECDFE7E3B152E8E519671DA4";
        private static readonly Guid FixesModuleId = new Guid("335354dd-f147-4b9c-947f-477ec936e480");
        private static SafeIlHook hook;
        private static bool agreed, active, activeMultiplayer;

        internal static void RegisterAgreement() =>
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, AgreementFeature, false,
                () => Volatile.Read(ref hook)?.IsApplied == true, enable => Volatile.Write(ref agreed, enable));

        internal static void SetMission(MissionContext mission, bool configured)
        {
            bool multiplayer = mission?.Mode.IsRealMultiplayer == true;
            bool enabled = configured && mission != null && mission.Mode.Kind != GameModeKind.Unknown &&
                !mission.Mode.HasConflictingCustomizedOrigin && (!multiplayer || Volatile.Read(ref agreed));
            Volatile.Write(ref activeMultiplayer, enabled && multiplayer);
            if (enabled && Volatile.Read(ref hook)?.IsApplied != true)
            {
                if (multiplayer)
                    SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, AgreementFeature, "start-hook-integrity-lost",
                        "The agreed Fixes siege-tent direction correction changed at mission start.");
                enabled = false;
            }
            Volatile.Write(ref active, enabled);
        }

        internal static void Initialize(PluginInfo fixes, ManualLogSource log)
        {
            if (hook != null) return;
            try
            {
                if (!fixes.Instance.Config.TryGetEntry<bool>("AIBuildDistancedSiegeTents", "Enabled", out var option) || !option.Value)
                    return;

                Assembly assembly = fixes.Instance.GetType().Assembly;
                if (assembly.ManifestModule.ModuleVersionId != FixesModuleId || !MatchesPackage(fixes.Location))
                    throw new InvalidOperationException("Fixes does not match the reviewed 1.31.1 package.");

                // Fixes obtains its unmanaged callback pointer when LibraryLoaded emits its inline hook.
                MethodBase method = assembly.ManifestModule.ResolveMethod(0x060001C1);
                if (!SafeIlHook.TryInstall(BugfixesAndQoLPlugin.PluginGuid, HookId, method,
                    il => Correct(il, () => Volatile.Read(ref active)), log, out hook, out string reason))
                    throw new InvalidOperationException(reason);
                hook.Rebuilt += result =>
                {
                    if (result.IsApplied) return;
                    Volatile.Write(ref active, false);
                    if (Volatile.Read(ref activeMultiplayer))
                        SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, AgreementFeature, "hook-integrity-lost",
                            "The agreed Fixes siege-tent direction correction was lost.");
                };
                Shared.DebugLogHelper.LogInfo(log, "Fixes 1.31.1 siege-tent direction correction installed.");
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogError(log, "Fixes siege-tent direction correction unavailable: " + exception.Message);
            }
        }

        private static bool MatchesPackage(string path)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == FixesSha256;
        }

        private static void Correct(ILContext il, Func<bool> enabled)
        {
            var instructions = il.Body.Instructions;
            var validityChecks = instructions.Where(instruction => instruction.OpCode == OpCodes.Callvirt &&
                instruction.Operand is MethodReference method && method.DeclaringType.FullName == typeof(GamePlayerManagerAPI).FullName &&
                method.Name == nameof(GamePlayerManagerAPI.IsPlayerIdValid)).ToArray();
            var buildingReads = instructions.Where(instruction => instruction.OpCode == OpCodes.Ldfld &&
                instruction.Operand is FieldReference field && field.Name == "r_PlayerIdOwner" &&
                field.DeclaringType.FullName == "SHCDESE.Interop.GameBuilding").ToArray();
            if (validityChecks.Length != 2 || buildingReads.Length != 1 || il.Body.Variables.Count != 28)
                throw new InvalidOperationException("The Fixes direction callback contains unexpected managed inputs.");

            var branch = validityChecks[1].Next;
            var loop = instructions.SingleOrDefault(instruction => instruction.Offset == 0x0192);
            var advance = instructions.SingleOrDefault(instruction => instruction.Offset == 0x024F);
            if (branch.OpCode != OpCodes.Brtrue_S || Target(branch)?.OpCode != OpCodes.Ldc_I4_1 ||
                Target(branch)?.Next?.OpCode != OpCodes.Ret ||
                loop?.OpCode != OpCodes.Ldloc_0 || advance?.OpCode != OpCodes.Ldloc_S ||
                !ReferenceEquals(advance.Operand, il.Body.Variables[18]) ||
                !instructions.Any(instruction => instruction.OpCode == OpCodes.Ble && Target(instruction) == loop))
                throw new InvalidOperationException("The Fixes target guard or packed-grid scan has changed.");

            // While BugfixesAndQoL is disabled, leave Fixes' original condition in effect.
            var cursor = new ILCursor(il).Goto(branch, MoveType.Before);
            cursor.EmitDelegate<Func<bool, bool>>(targetIsValid => targetIsValid != enabled());

            // Newly reachable: the square around the candidate can extend outside the packed map diamond.
            cursor.Goto(loop, MoveType.AfterLabel);
            cursor.Emit(OpCodes.Ldloc_0);
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[18]); // scan X
            cursor.Emit(OpCodes.Ldloc, il.Body.Variables[16]); // scan Y
            cursor.EmitDelegate<Func<GameTileManagerAPI, int, int, bool>>(CanReadTile);
            cursor.Emit(OpCodes.Brfalse, advance);
        }

        private static Instruction Target(Instruction branch) => branch.Operand is ILLabel label
            ? label.Target : branch.Operand as Instruction;

        private static bool CanReadTile(GameTileManagerAPI tiles, int x, int y) =>
            tiles.IsTileInsideMapBounds(x, y) && tiles.IsValidTileId(tiles.GetTileId(x, y));
    }
}
