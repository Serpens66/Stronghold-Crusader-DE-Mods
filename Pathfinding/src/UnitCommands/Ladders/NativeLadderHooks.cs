using APIShared.Pathfinding;
using APIShared;
using APIShared.Units;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using APIShared.NativeSites;
using BepInEx.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.X64.Assembly;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Context;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using Shared;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class NativeLadderHooks
    {
        private const string Feature = "slotless-ladder";
        private const int ArrivalRva = 0x185691;
        private const int ArrivalVanilla = 0x1856AE;
        private const int ArrivalStarted = 0x1856B8;
        private const int SelectedPortalIdOffset = 0x8EC;
        private const int CompletionRva = 0x188355, CompletionContinue = 0x188368,
            CompletionTrue = 0x188384, CompletionFalse = 0x18838A;
        private const int BuildingApproachAiState = 0x65; // Published by command 9 before its native UnitMove.
        private static readonly byte[] CompletionSpan =
            { 0x66, 0x83, 0xBC, 0x0A, 0xEC, 0x08, 0x00, 0x00, 0x00, 0x74, 0x24,
              0x0F, 0xB7, 0x84, 0x0A, 0x1C, 0x07, 0x00, 0x00 };
        private static readonly byte[] ArrivalSpan =
            { 0x66, 0x41, 0x83, 0xBC, 0x3C, 0xEC, 0x08, 0x00, 0x00, 0x00, 0x75, 0x11, 0x33, 0xF6 };

        private static readonly byte[] AiKeepAccessSpan = { 0x48, 0x83, 0xEC, 0x38, 0x4C, 0x63, 0xD2 };
        private static readonly byte[] AiAssaultSpan = { 0x48, 0x89, 0x4C, 0x24, 0x08, 0x53 };
        private static readonly byte[] OutpostSpan = { 0x48, 0x89, 0x4C, 0x24, 0x08, 0x56 };

        private static readonly NativeSiteSpan[] Sites =
        {
            new NativeSiteSpan(ArrivalRva, ArrivalSpan.Length, NativeSiteMode.Exclusive),
            new NativeSiteSpan(CompletionRva, CompletionSpan.Length, NativeSiteMode.Exclusive),
            new NativeSiteSpan(AiKeepAccessRva, AiKeepAccessSpan.Length, NativeSiteMode.Exclusive),
            new NativeSiteSpan(AiAssaultRva, AiAssaultSpan.Length, NativeSiteMode.Exclusive),
            new NativeSiteSpan(OutpostRva, OutpostSpan.Length, NativeSiteMode.Exclusive),
            new NativeSiteSpan(DefenseRva, DefenseSpanLength, NativeSiteMode.Exclusive),
            // Defence continuation: CALL 0xE2C60, TEST EAX,EAX, JZ (the accepted path resumes at 0x18E870).
            new NativeSiteSpan(0x3E6A9, 10, NativeSiteMode.Observe,
                "59BFBBAA5A05EF933E84F867A3E54D21652E7E76658F9607250937BEBABF596D"),
            new NativeSiteSpan(0xDA1F9, 9, NativeSiteMode.Observe,
                "EED3B380C621D431574C06A25797FCE614BA492FF568E03C4DB3265C1F222695"),
            new NativeSiteSpan(0xDA47C, 9, NativeSiteMode.Observe,
                "FB8E088F7163380518587FC3DE147461B055717A486AE7E955EAF71C6DEF6CD2"),
            new NativeSiteSpan(DefenseCall, 13, NativeSiteMode.Observe,
                "1E8CC218694CC376812E074B530B92A7BB6E773A67808F419CBB63F36CFEF8A7"),
            new NativeSiteSpan(0x3C7B1, 13, NativeSiteMode.Observe,
                "EB177719D2BEF0144E6C84143F62530B8FED5DB745874F6BF584326637C95232"),
            new NativeSiteSpan(0x3C805, 13, NativeSiteMode.Observe,
                "225536067ECBCA3348C80F511E295368041093353A4AE4DFDE62CFA52D5971DE"),
            new NativeSiteSpan(0x3C839, 13, NativeSiteMode.Observe,
                "DFC1AE0F9975BEC9D977AE03D00EF42146FB71CA9528F7E8E2B564916C616DFA"),
            new NativeSiteSpan(CompletionContinue, 37, NativeSiteMode.Observe,
                "A0A0C503FD735FEA32D157E7976260C36ED2CC4ECF3B394D9602C9588A873FC2"),
            new NativeSiteSpan(0x1950FD, 19, NativeSiteMode.Observe,
                "71492432074E102613CC8CE8DE28B8D64EEF007BD230E633C7B18E8D2DDEDC8B"),
            new NativeSiteSpan(0x19895C, 508, NativeSiteMode.Observe,
                "97478B59B154487BD659EFA3209B1A2470E6D1921540F16834D9C666C1C7809F"),
            new NativeSiteSpan(0x19AB4A, 1584, NativeSiteMode.Observe,
                "00E3201DAB366FC9E8755EA615F908F0293648435B563769569F918BE1D79786"),
            new NativeSiteSpan(0x18569F, 8, NativeSiteMode.Observe,
                "6EE68E3C0350DF9D5B546034B7AE7589F346523027B94767F3A4A62F42254C76"),
            new NativeSiteSpan(ArrivalVanilla, 10, NativeSiteMode.Observe,
                "1D5DEE72912D9D29D1F67A8AF4B0B9E9E33688022223E927DEECD0495D00BEBA"),
            new NativeSiteSpan(ArrivalStarted, 8, NativeSiteMode.Observe,
                "F98378F13C972948DDF5CFDFDDC7FFB645B060DD132011587E7A3ECEBFB3A852"),
        };

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int EnterDelegate(IntPtr manager, int unitId, ref PathConnectionRecord record);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void TickDelegate(IntPtr manager, int unitId, ref PathConnectionRecord record);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void PlacementDelegate(int unitId);
        private static NativeLadderHooks processHooks;
        private readonly SlotlessLadderRuntime runtime;
        private readonly ManualLogSource log;
        private readonly CrusaderLibraryLoadContext context;
        private readonly ulong module;
        private readonly Action<int> placeWithoutPortal;
        private readonly TickDelegate tickWithoutPortal;
        private readonly ContextHookDelegate arrivalCallback;
        private readonly ContextHookDelegate completionCallback;
        private readonly List<IntPtr> code = new List<IntPtr>(3);
        private X64InlineHook arrivalHook;
        private X64InlineHook completionHook;
        private NativeCallRegistration<int, NativeCommandResult> placement;
        private NativeCallRegistration<LadderClimbTick, NativeCommandResult> climbTick;
        private PlacementDelegate placementBridge;
        private EnterDelegate enterBridge;
        private TickDelegate tickBridge;
        private Func<bool> publishedIntegrity;
        private volatile bool ready;
        // Process-lifetime native byte read by the completion stub (never freed: a published stub may read it).
        private readonly IntPtr transitDemand = System.Runtime.InteropServices.Marshal.AllocHGlobal(1);
        internal void SetTransitDemand(bool active) => System.Runtime.InteropServices.Marshal.WriteByte(transitDemand, (byte)(active ? 1 : 0));
        [ThreadStatic] private static bool placedOnCurrentCall;
        [ThreadStatic] private static bool tickedOnCurrentCall;

        private NativeLadderHooks(CrusaderLibraryLoadContext context, ManualLogSource log, SlotlessLadderRuntime runtime, UnitCommandPathRuntime commands)
        {
            this.context = context;
            this.log = log;
            SetTransitDemand(false);
            this.runtime = runtime;
            this.commands = commands;
            aiKeepAccessCallback = CheckAiKeepAccess;
            aiAssaultCallback = DispatchAiAssault;
            outpostCallback = DispatchOutpost;
            module = unchecked((ulong)context.ModuleHandle.ToInt64());
            placeWithoutPortal = PlaceWithoutPortal;
            tickWithoutPortal = TickWithoutPortal;
            arrivalCallback = cpu =>
            {
                cpu.Pointer->RAX = 0;
                if (!ready) return;
                try
                {
                    if (runtime.TryEnter(new IntPtr(unchecked((long)cpu.Pointer->RDI)),
                        unchecked((int)cpu.Pointer->RBX), enterBridge))
                        cpu.Pointer->RAX = 1;
                }
                catch (Exception ex) { LogRuntimeFault("arrival", ex); }
            };
            completionCallback = cpu =>
            {
                int unitId = unchecked((int)cpu.Pointer->RAX);
                cpu.Pointer->RAX = 0;
                if (!ready) return;
                try
                {
                    IntPtr manager = new IntPtr(unchecked((long)cpu.Pointer->RCX));
                    if (runtime.IsPendingBuildingAttackEntry(manager, unitId) || runtime.IsPendingPrivateTransit(manager, unitId))
                        cpu.Pointer->RAX = 1;
                }
                catch (Exception ex) { LogRuntimeFault("completion", ex); }
            };
        }

        internal static bool TryInstall(CrusaderLibraryLoadContext context, ManualLogSource log,
            SlotlessLadderRuntime runtime, UnitCommandPathRuntime commands, out NativeLadderHooks hooks, out string reason)
        {
            hooks = null;
            reason = null;
            if (processHooks != null)
            {
                reason = "The native ladder hooks already attempted publication in this process.";
                return false;
            }

            var candidate = new NativeLadderHooks(context, log, runtime, commands);
            bool registered = false;
            bool publishing = false;
            try
            {
                candidate.ValidateImage();
                NativePatchGuard.Bind(context, log);
                candidate.ValidateSites();
                var registration = NativeSiteRegistry.Register(PathfindingPlugin.PluginGuid, Feature, Sites);
                if (registration.Status != NativeSiteRegistrationStatus.Accepted)
                    throw new InvalidOperationException(registration.Status + ": " + registration.Reason);
                registered = true;
                candidate.Prepare();

                // Root all prepared states before touching executable game bytes. A partial failure
                // leaves every callback forwarding to stock for the rest of the process.
                processHooks = candidate;
                publishing = true;
                candidate.Publish();
                hooks = candidate;
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.GetBaseException().Message;
                DebugLogHelper.LogHookInstallFailure(log, Feature, "placement, arrival and climb", reason);
                if (!publishing)
                {
                    candidate.ReleaseUnpublished();
                    if (registered) NativeSiteRegistry.Unregister(PathfindingPlugin.PluginGuid, Feature);
                }
                return false;
            }
        }

        internal bool IsPublished => ready && placement.IsIntact && climbTick.IsIntact && publishedIntegrity();

        internal bool Recheck()
        {
            if (!ready) return false;
            try
            {
                NativePatchGuard.Recheck();
                if (!IsPublished)
                    throw new InvalidOperationException("The live hook bytes changed after publication.");
                VerifyObservedSites();
                return true;
            }
            catch (Exception ex)
            {
                ready = false;
                DebugLogHelper.LogError(log, Feature + " disabled: " + ex.GetBaseException().Message);
                return false;
            }
        }

        internal bool EnterFromFinishedApproach(int unitId, IntPtr manager) =>
            ready && runtime.TryEnter(manager, unitId, enterBridge);

        private void ValidateImage()
        {
            var path = new StringBuilder(32768);
            uint length = GetModuleFileNameW(context.ModuleHandle, path, (uint)path.Capacity);
            if (length == 0 || length >= path.Capacity)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not identify loaded CrusaderDE.dll.");
            if (DebugLogHelper.GetFileSha256(path.ToString()) != DebugLogHelper.CurrentNativeSha256)
                throw new InvalidOperationException("The native image does not match the audited ladder bridge layout.");
        }

        private void ValidateSites()
        {
            CheckOwnedSpan(ArrivalRva, ArrivalSpan, "arrival");
            CheckOwnedSpan(CompletionRva, CompletionSpan, "building attack completion");
            CheckOwnedSpan(AiKeepAccessRva, AiKeepAccessSpan, "AI siege keep access");
            CheckOwnedSpan(AiAssaultRva, AiAssaultSpan, "AI siege assault");
            CheckOwnedSpan(OutpostRva, OutpostSpan, "outpost update");
            CheckOwnedSpan(DefenseRva, DefenseSpan, "spearman ladder defence");
            VerifyObservedSites();
        }

        private void CheckOwnedSpan(int rva, byte[] span, string name)
        {
            if (!context.Memory.Slice(rva, span.Length).SequenceEqual(span))
                throw new InvalidOperationException($"Ladder {name} has unexpected load bytes at RVA 0x{rva:X}.");
            NativePatchGuard.RequireUnpatched(module + (ulong)rva, span.Length, name, Feature);
        }

        private void VerifyObservedSites()
        {
            foreach (var site in Sites)
                if (site.Mode == NativeSiteMode.Observe)
                    NativePatchGuard.RequireUnpatched(module + (ulong)site.Rva, site.Length, "bridge continuation", Feature);
        }

        private void Prepare()
        {
            long image = unchecked((long)module);
            placementBridge = CreateBridge<PlacementDelegate>(NativeLadderBridge.BuildPlacement(image));
            enterBridge = CreateBridge<EnterDelegate>(NativeLadderBridge.BuildEnter(image));
            tickBridge = CreateBridge<TickDelegate>(NativeLadderBridge.BuildTick(image));

            if (!NativeLadderLifecycle.Placement.TryRegister(PathfindingPlugin.PluginGuid, Feature,
                    (id, next) => { Place(id, next); return default; }, out placement, out string reason) ||
                !NativeLadderLifecycle.ClimbTick.TryRegister(PathfindingPlugin.PluginGuid, Feature,
                    (request, next) => { Tick(request, next); return default; }, out climbTick, out reason))
                throw new InvalidOperationException(reason);

            var options = new ContextHookOptions
            {
                HookSize = ArrivalSpan.Length,
                Registers = X64SmartCPUContextRegs.All,
                Placement = OverwrittenInstructionPlacement.Suppress
            };
            arrivalHook = PrepareArrival(module, hook => ContextStub.CreateGenerator(hook,
                ContextStub.Guard(arrivalCallback, options, module + ArrivalRva,
                    NullLogger.Instance, Feature + " arrival"), options));
            completionHook = PrepareCompletion();
            aiKeepAccessHook = AuditedEntryDetour.Prepare(context.Memory, module, AiKeepAccessRva,
                AiKeepAccessSpan, aiKeepAccessCallback, Feature + " AI siege keep access");
            stockAiKeepAccess = aiKeepAccessHook.Original;
            aiAssaultHook = AuditedEntryDetour.Prepare(context.Memory, module, AiAssaultRva,
                AiAssaultSpan, aiAssaultCallback, Feature + " AI siege assault");
            stockAiAssault = aiAssaultHook.Original;
            outpostHook = AuditedEntryDetour.Prepare(context.Memory, module, OutpostRva,
                OutpostSpan, outpostCallback, Feature + " outpost update");
            stockOutpost = outpostHook.Original;
            PrepareDefenseHook();
        }

        private X64InlineHook PrepareCompletion()
        {
            ulong target = module + CompletionRva;
            var hook = new X64InlineHook(target, CompletionSpan.Length, NullLogger.Instance, Feature + " completion");
            try
            {
                if (hook.TargetAddress != target || hook.DisplacedByteCount != CompletionSpan.Length || hook.IsInstalled)
                    throw new InvalidOperationException("The ladder completion overwrite span differs from the audited 19 bytes.");
                var options = new ContextHookOptions
                {
                    HookSize = CompletionSpan.Length,
                    Registers = X64SmartCPUContextRegs.All,
                    Placement = OverwrittenInstructionPlacement.Suppress
                };
                InlineHookGenerator body = ContextStub.CreateGenerator(hook,
                    ContextStub.Guard(completionCallback, options, target, NullLogger.Instance, Feature + " completion"), options);
                hook.Generate((a, original, next) =>
                {
                    var noPortal = a.CreateLabel();
                    var inspect = a.CreateLabel();
                    a.cmp(__word_ptr[rcx + rdx + SelectedPortalIdOffset], 0);
                    a.je(noPortal);
                    a.movzx(eax, __word_ptr[rcx + rdx + 0x71C]);
                    a.jmp(module + CompletionContinue);
                    a.Label(ref noPortal);
                    // Enter managed code for the native building approach action, or while any private ladder
                    // actor exists (transitDemand, 0x188340 is the idle test of 1178D0 patrols and others).
                    // push/pop keep every register; flags are dead at CompletionTrue (MOV EAX,1; RET).
                    a.cmp(__word_ptr[rcx + rdx + 0x918], BuildingApproachAiState);
                    a.je(inspect);
                    a.push(r11);
                    a.mov(r11, unchecked((ulong)transitDemand.ToInt64()));
                    a.cmp(__byte_ptr[r11], 0);
                    a.pop(r11);
                    a.jne(inspect);
                    a.jmp(module + CompletionTrue);
                    a.Label(ref inspect);
                    body(a, original, next);
                    a.test(eax, eax);
                    var complete = a.CreateLabel();
                    a.je(complete);
                    a.jmp(module + CompletionFalse);
                    a.Label(ref complete);
                    a.jmp(module + CompletionTrue);
                });
                if (hook.State != HookState.Prepared || hook.StubAddress == IntPtr.Zero)
                    throw new InvalidOperationException("The ladder completion stub was not prepared.");
                return hook;
            }
            catch
            {
                hook.Dispose();
                throw;
            }
        }

        internal static X64InlineHook PrepareArrival(ulong module, Func<X64InlineHook, InlineHookGenerator> bodyFactory)
        {
            ulong target = module + ArrivalRva;
            var hook = new X64InlineHook(target, ArrivalSpan.Length, NullLogger.Instance, Feature + " arrival");
            try
            {
                if (hook.TargetAddress != target || hook.DisplacedByteCount != ArrivalSpan.Length || hook.IsInstalled)
                    throw new InvalidOperationException("The ladder arrival overwrite span differs from the audited 14 bytes.");
                InlineHookGenerator body = bodyFactory(hook);
                hook.Generate((a, original, next) =>
                {
                    var inspect = a.CreateLabel();
                    var ordinary = a.CreateLabel();
                    // This is the original CMP and nonzero branch, before the managed call.
                    a.cmp(__word_ptr[r12 + rdi + SelectedPortalIdOffset], 0);
                    a.je(inspect);
                    a.jmp(module + ArrivalVanilla);
                    a.Label(ref inspect);
                    body(a, original, next);
                    // ContextStub does not preserve the original flags. Both outcomes
                    // re-establish flags where stock does: XOR ESI or the stock TEST EAX.
                    a.test(eax, eax);
                    a.je(ordinary);
                    a.jmp(module + ArrivalStarted);
                    a.Label(ref ordinary);
                    a.xor(esi, esi);
                });
                if (hook.State != HookState.Prepared || hook.StubAddress == IntPtr.Zero)
                    throw new InvalidOperationException("The ladder arrival stub was not prepared.");
                return hook;
            }
            catch
            {
                hook.Dispose();
                throw;
            }
        }

        private void Publish()
        {
            ValidateSites();
            NativePatchGuard.RequireUnpatched(arrivalHook, Feature);
            arrivalHook.Enable();
            var patch = new byte[ArrivalSpan.Length];
            Marshal.Copy(new IntPtr(unchecked((long)arrivalHook.TargetAddress)), patch, 0, patch.Length);
            if (!arrivalHook.IsInstalled || patch[0] != 0xFF || patch[1] != 0x25 ||
                BitConverter.ToInt32(patch, 2) != 0 || BitConverter.ToInt64(patch, 6) != arrivalHook.StubAddress.ToInt64())
                throw new InvalidOperationException("The published ladder arrival jump differs from the audited Inline/14 contract.");
            NativePatchGuard.Watch(arrivalHook, Feature);
            NativePatchGuard.RequireUnpatched(completionHook, Feature);
            completionHook.Enable();
            var completionPatch = new byte[CompletionSpan.Length];
            Marshal.Copy(new IntPtr(unchecked((long)completionHook.TargetAddress)), completionPatch, 0, completionPatch.Length);
            if (!completionHook.IsInstalled || completionPatch[0] != 0xFF || completionPatch[1] != 0x25 ||
                BitConverter.ToInt32(completionPatch, 2) != 0 ||
                BitConverter.ToInt64(completionPatch, 6) != completionHook.StubAddress.ToInt64())
                throw new InvalidOperationException("The published ladder completion jump differs from the audited contract.");
            NativePatchGuard.Watch(completionHook, Feature);
            AuditedEntryDetour.Publish(aiKeepAccessHook, aiKeepAccessCallback, Feature + " AI siege keep access");
            AuditedEntryDetour.Publish(aiAssaultHook, aiAssaultCallback, Feature + " AI siege assault");
            AuditedEntryDetour.Publish(outpostHook, outpostCallback, Feature + " outpost update");
            PublishDefenseHook();
            publishedIntegrity = NativePatchGuard.CaptureIntegrity(
                new IHook[] { arrivalHook, completionHook, aiKeepAccessHook, aiAssaultHook, outpostHook, defenseHook }, Feature);
            placement.SetEnabled(true);
            climbTick.SetEnabled(true);
            ready = true;
            DebugLogHelper.LogInfo(log, $"LADDER_NATIVE_READY method=reference-rva " +
                "placement=APIShared " +
                $"arrival=0x{ArrivalRva:X}/Inline/{ArrivalSpan.Length} " +
                "climb=APIShared " +
                $"completion=0x{CompletionRva:X}/Inline/{CompletionSpan.Length} " +
                $"defence=0x{DefenseRva:X}/Inline/{DefenseSpan.Length}");
        }

        private void Place(int unitId, NativeCallRegistration<int, NativeCommandResult> next)
        {
            bool outerCall = placedOnCurrentCall;
            placedOnCurrentCall = false;
            try
            {
                if (ready)
                {
                    try { if (runtime.TryPlace(unitId, placeWithoutPortal)) return; }
                    catch (Exception ex) { LogRuntimeFault("placement", ex); }
                }
                if (!placedOnCurrentCall) next.Continue(unitId);
            }
            finally { placedOnCurrentCall = outerCall; }
        }

        private void PlaceWithoutPortal(int unitId)
        {
            placedOnCurrentCall = true;
            placementBridge(unitId);
        }

        private void Tick(LadderClimbTick request, NativeCallRegistration<LadderClimbTick, NativeCommandResult> next)
        {
            IntPtr manager = request.Manager;
            int unitId = request.UnitId;
            bool outerCall = tickedOnCurrentCall;
            tickedOnCurrentCall = false;
            try
            {
                if (ready)
                {
                    try { if (runtime.TryTick(manager, unitId, tickWithoutPortal)) return; }
                    catch (Exception ex) { LogRuntimeFault("climb", ex); }
                }
                if (!tickedOnCurrentCall) next.Continue(request);
            }
            finally { tickedOnCurrentCall = outerCall; }
        }

        private void TickWithoutPortal(IntPtr manager, int unitId, ref PathConnectionRecord record)
        {
            tickedOnCurrentCall = true;
            tickBridge(manager, unitId, ref record);
        }

        private void LogRuntimeFault(string stage, Exception error)
        {
            DebugLogHelper.LogErrorLimited(log, "slotless-ladder-" + stage, error);
            SlotlessLadderRuntime.ReportMultiplayerFault(stage, "The agreed ladder operation failed.", error);
        }

        private T CreateBridge<T>(byte[] bytes) where T : Delegate
        {
            var size = new UIntPtr((uint)bytes.Length);
            IntPtr memory = VirtualAlloc(IntPtr.Zero, size, 0x3000, 0x04);
            if (memory == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            code.Add(memory);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            if (!VirtualProtect(memory, size, 0x20, out _) ||
                !FlushInstructionCache(GetCurrentProcess(), memory, size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return Marshal.GetDelegateForFunctionPointer<T>(memory);
        }

        private void ReleaseUnpublished()
        {
            defenseHook?.Dispose();
            aiAssaultHook?.Dispose();
            outpostHook?.Dispose();
            aiKeepAccessHook?.Dispose();
            completionHook?.Dispose();
            arrivalHook?.Dispose();
            foreach (IntPtr memory in code) VirtualFree(memory, UIntPtr.Zero, 0x8000);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetModuleFileNameW(IntPtr module, StringBuilder name, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocation, uint protection);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protection, out uint previous);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
    }
}
