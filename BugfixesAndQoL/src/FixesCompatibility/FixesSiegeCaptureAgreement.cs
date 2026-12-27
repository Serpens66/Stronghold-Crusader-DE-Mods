using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Patching;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Hooks;
using SHCDESE.API.LowLevel;

namespace BugfixesAndQoL.FixesCompatibility
{
    internal static unsafe class FixesSiegeCaptureAgreement
    {
        private const string Owner = BugfixesAndQoLPlugin.PluginGuid;
        private const string Feature = "fixes-siege-capture-v1";
        private const string Detours = "Fixes.Detours.FixesAIDetours";
        private const string FlagField = "smarterSiegeAssassinsFlagArray";
        private const int DepartureRva = 0xEACC3, DepartureLength = 0x17;
        private const int SearchRva = 0xEAD8C, SearchLength = 0x1E;
        private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;
        private static readonly List<SafeIlHook> writers = new List<SafeIlHook>();
        private static Assembly assembly;
        private static bool configured, inspected, startupEnabled;
        private static NativeFlagArray flags;
        private static HookHandle<X64InlineHook> departure, search;
        private static byte[] originalDeparture, originalSearch;
        private static ulong module;
        private static bool[] previousFlags;
        private static int suppressed;

        internal static void Register() =>
            SimulationAgreement.RegisterWithNativeAdmission(Owner, Feature, IsReady, ValidateAdmission, Admit, Retire);

        internal static void Configure(PluginInfo fixes)
        {
            configured = true;
            assembly = fixes.Instance.GetType().Assembly;
            if (fixes.Instance.Config.TryGetEntry<bool>("SmarterSiegeAssassins", "Enabled", out var option))
                startupEnabled = option.Value;
            else assembly = null;
        }

        internal static void Initialize(CrusaderLibraryLoadContext context, ManualLogSource log)
        {
            if (!configured) return;
            try
            {
                string nativePath = Path.Combine(Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                    "Plugins", "x86_64", "CrusaderDE.dll");
                if (assembly == null ||
                    Shared.DebugLogHelper.GetFileSha256(nativePath) != GatehouseLivingCapture.NativeDefinition.Sha256 ||
                    context.ModuleHandle == IntPtr.Zero)
                    throw new InvalidOperationException("Fixes siege capture configuration or game image unavailable.");
                module = unchecked((ulong)context.ModuleHandle.ToInt64());
                originalDeparture = context.Memory.Slice(DepartureRva, DepartureLength).ToArray();
                originalSearch = context.Memory.Slice(SearchRva, SearchLength).ToArray();
                Type detours = assembly.GetType(Detours, true);
                departure = (HookHandle<X64InlineHook>)detours.GetField("c_game_gatehouse_search_departure_hook", Methods).GetValue(null);
                search = (HookHandle<X64InlineHook>)detours.GetField("c_game_pathfinding_find_nearest_enemy_gatehouse_hook", Methods).GetValue(null);
                flags = (NativeFlagArray)detours.GetField(FlagField, Methods).GetValue(null);
                if (startupEnabled)
                {
                    try { FixesHookContract.Capture(assembly); }
                    catch (Exception mismatch)
                    {
                        Shared.DebugLogHelper.LogWarning(log, $"Fixes {assembly.GetName().Version}: siege capture agreement unavailable. Multiplayer fallback cannot be verified. {mismatch.Message}");
                        return;
                    }
                    if (flags == null || flags.Length != 9 || flags.Address == 0 || !NativeHooksIntact())
                        throw new InvalidOperationException("Fixes did not install both expected siege search hooks.");
                    FixesCaptureTribeCorrection.SuppressSiegeCapture = () => Volatile.Read(ref suppressed) != 0;
                    Type map = assembly.GetType("Fixes.Events.FixesMapEvents", true);
                    InstallWriter(map.GetMethod("OnMapPostLoad", Methods), 3, log);
                    InstallWriter(map.GetMethod("OnUnloadMap", Methods), 2, log);
                    Type lobby = assembly.GetType("Fixes.UI.LobbySettingsViewModel", true);
                    InstallWriter(lobby.GetMethod("set_SmarterSiegeAssassins", Methods), 1, log);
                }
                inspected = true;
            }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogError(log, "Fixes siege capture inspection failed: " + error.Message);
            }
        }

        private static bool IsReady() => inspected && startupEnabled && NativeHooksIntact() && CanSuppress();

        private static string ValidateAdmission(bool selected)
        {
            if (!configured) return null;
            if (selected && IsReady()) return null;
            if (!selected && inspected &&
                (startupEnabled ? NativeHooksIntact() && CanSuppress() : VanillaSearchIntact())) return null;
            return selected ? "The agreed Fixes siege capture callback or search hooks are unavailable."
                : "Cannot safely suppress all Fixes siege capture paths on this peer.";
        }

        private static bool CanSuppress()
        {
            if (!FixesCaptureTribeCorrection.IsInstalled || writers.Count != 3) return false;
            foreach (SafeIlHook writer in writers)
                if (!writer.IsApplied) return false;
            return true;
        }

        private static bool NativeHooksIntact() => Owns(departure?.Hook, DepartureRva, DepartureLength) &&
            Owns(search?.Hook, SearchRva, SearchLength);

        private static bool Owns(X64InlineHook hook, int rva, int length)
        {
            ulong address = module + (uint)rva;
            if (hook?.IsInstalled != true || hook.TargetAddress != address || hook.DisplacedByteCount != length)
                return false;
            byte* entry = (byte*)address;
            if (entry[0] != 0xFF || entry[1] != 0x25 || *(uint*)(entry + 2) != 0 ||
                *(ulong*)(entry + 6) != unchecked((ulong)hook.StubAddress.ToInt64())) return false;
            for (int i = 14; i < length; i++)
                if (entry[i] != 0x90) return false;
            return true;
        }

        private static bool VanillaSearchIntact() => flags == null && departure?.Hook == null && search?.Hook == null &&
            MatchesOriginal(DepartureRva, originalDeparture) && MatchesOriginal(SearchRva, originalSearch);

        private static bool MatchesOriginal(int rva, byte[] original)
        {
            byte* site = (byte*)(module + (uint)rva);
            for (int i = 0; i < original.Length; i++)
                if (site[i] != original[i]) return false;
            return true;
        }

        private static void Admit(bool selected)
        {
            if (selected || !configured || !startupEnabled)
            {
                Retire();
                return;
            }
            if (previousFlags != null) return;
            var saved = new bool[flags.Length];
            for (int i = 0; i < saved.Length; i++) saved[i] = flags[i];
            previousFlags = saved;
            Volatile.Write(ref suppressed, 1);
            flags.Fill(false);
        }

        private static void Retire()
        {
            if (previousFlags == null) return;
            for (int i = 0; i < previousFlags.Length; i++) flags[i] = previousFlags[i];
            previousFlags = null;
            Volatile.Write(ref suppressed, 0);
        }

        private static void InstallWriter(MethodInfo method, int reads, ManualLogSource log)
        {
            if (!SafeIlHook.TryInstall(Owner, Feature + "-" + method?.Name, method,
                    il => MaskFlagWrites(il, reads), log, out SafeIlHook hook, out string reason))
                throw new InvalidOperationException(method?.Name + ": " + reason);
            writers.Add(hook);
            hook.Rebuilt += result =>
            {
                if (!result.IsApplied && Volatile.Read(ref suppressed) != 0)
                    SimulationAgreement.ReportFault(Owner, Feature, "flag-writer-changed",
                        "The agreed Fixes siege capture fallback lost a flag writer guard.");
            };
        }

        private static void MaskFlagWrites(ILContext il, int expected)
        {
            var reads = new List<Instruction>();
            foreach (Instruction instruction in il.Body.Instructions)
            {
                if (instruction.OpCode != OpCodes.Ldsfld || !(instruction.Operand is FieldReference field) ||
                    field.Name != FlagField || field.DeclaringType.FullName != Detours) continue;
                if (field.FieldType.FullName != typeof(NativeFlagArray).FullName ||
                    instruction.Next?.OpCode != OpCodes.Dup ||
                    (instruction.Next.Next?.OpCode != OpCodes.Brtrue && instruction.Next.Next?.OpCode != OpCodes.Brtrue_S))
                    throw new InvalidOperationException("Unexpected Fixes flag writer shape.");
                reads.Add(instruction);
            }
            if (reads.Count != expected) throw new InvalidOperationException("Unexpected Fixes flag writer count.");
            var cursor = new ILCursor(il);
            foreach (Instruction read in reads)
            {
                cursor.Goto(read, MoveType.After);
                cursor.EmitDelegate<Func<NativeFlagArray, NativeFlagArray>>(array =>
                    Volatile.Read(ref suppressed) != 0 ? null : array);
            }
        }
    }
}

