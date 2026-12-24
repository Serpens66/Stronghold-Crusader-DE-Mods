using APIShared;
using BepInEx;
using BepInEx.Logging;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Hooks;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace BugfixesAndQoL.GatehouseLivingCapture
{
    internal sealed unsafe class CaptureRuntime
    {
        private readonly ManualLogSource log;
        private readonly HookHandle<X64InlineHook> captureHook = new HookHandle<X64InlineHook>();
        private readonly CaptureCallback rootedCallback;
        private HookTransaction transaction;
        private bool published;
        private ulong referenceAddress;
        private Func<bool> hookIntegrity;
        private int requested, multiplayerMode, active, confirmed, errorLogged;

        internal CaptureRuntime(ManualLogSource log)
        {
            this.log = log;
            rootedCallback = OnCandidate;
        }

        internal void Install(CrusaderLibraryLoadContext context, bool enableMod, bool enableFix)
        {
            string path = Path.Combine(Paths.GameRootPath,
                "Stronghold Crusader Definitive Edition_Data", "Plugins", "x86_64", "CrusaderDE.dll");
            string hash = Shared.DebugLogHelper.GetFileSha256(path);
            if (hash != NativeDefinition.Sha256)
                throw new InvalidOperationException("Unknown native field/layout contract: " + hash);
            if (context == null || context.ModuleHandle == IntPtr.Zero)
                throw new InvalidOperationException("Native library context is unavailable.");
            NativeDefinition.ValidateCode(context.Memory, NativeDefinition.HookRva);
            referenceAddress = unchecked((ulong)context.ModuleHandle.ToInt64()) + NativeDefinition.HookRva;
            NativeDefinition.ValidateLayout();
            var resolved = Shared.NativePatternResolver.ResolveUnique(context.Memory, NativeDefinition.Pattern,
                NativeDefinition.HookRva, true, "gatehouse living capture filter", log);
            NativeDefinition.ValidateCode(context.Memory, resolved.Rva);
            ulong target = unchecked((ulong)context.ModuleHandle.ToInt64()) + (ulong)resolved.Rva;
            using (var probe = new X64InlineHook(target, NativeDefinition.HookLength))
                if (probe.DisplacedByteCount != NativeDefinition.HookLength)
                    throw new InvalidOperationException("Installed RedBird displaces an unexpected capture span.");
            ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedCallback).ToInt64());
            CaptureAdapterEmitter.AssembleAndValidate(NativeDefinition.Original, target, callback, target + 0x2200000);
            try
            {
                transaction = new HookTransaction(context.Region, SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                    // Ownership allows Dispose to restore only a failed unpublished candidate.
                    new HookTransactionOptions { FailureMode = TransactionFailureMode.RollbackAndThrow, OwnsHooks = true, InstallOnCommit = false });
                transaction.AddInline(captureHook, HookTarget.FromAddress(target),
                    (a, original, ret) => CaptureAdapterEmitter.Emit(a, original, callback),
                    hookSize: NativeDefinition.HookLength);
                CommitResult result = Shared.NativePatchGuard.Commit(transaction, "Gatehouse living capture fix");
                if (!result.IsCompleteSuccess || !captureHook.Success ||
                    captureHook.Hook.DisplacedByteCount != NativeDefinition.HookLength ||
                    captureHook.Hook.TargetAddress != target)
                    throw new InvalidOperationException("Capture hook transaction/committed span failed: " + result);
                ValidateCommittedPatch(target);
                hookIntegrity = Shared.NativePatchGuard.CaptureIntegrity(new[] { captureHook.Hook }, "Gatehouse living capture fix");
                // Publication happens only after the exact committed hook has been validated.
                published = true;
                SetEnabled(enableMod, enableFix);
            }
            catch
            {
                if (!published) transaction?.Dispose(); // Roll back only an unpublished initialization candidate.
                throw;
            }
            try { if (Shared.DebugLogHelper.DiagnosticsEnabled)
                  {
                      // Keep captures inside the enabled scope; otherwise the compiler can allocate them before the guard.
                      var diagnosticResolved = @resolved;
                      var diagnosticHash = @hash;
                      Shared.DebugLogHelper.LogDebug(log, () => $"GATEHOUSE_LIVING_CAPTURE_READY: method={diagnosticResolved.Method}, rva=0x{diagnosticResolved.Rva:X}, " +
                    $"end=0x{NativeDefinition.ContinueRva:X}, skip=0x{NativeDefinition.SkipRva:X}, displaced=18 (2+7+9), " +
                    $"redBird={typeof(X64InlineHook).Assembly.GetName().Version}, sha256={diagnosticHash}; " +
                    "GameUnit size=0x490, alive=0x88, deathLowWord=0x29C, owner=0x92, health=0x3C4; original cadence/scoring retained.");
                  } }
            catch { /* Installation diagnostics cannot deactivate a published hook. */ }
        }

        private static void ValidateCommittedPatch(ulong target)
        {
            byte* code = (byte*)target;
            if (code[0] != 0xFF || code[1] != 0x25 || *(uint*)(code + 2) != 0 || *(ulong*)(code + 6) == 0)
                throw new InvalidOperationException("Committed RedBird absolute-indirect jump differs.");
            for (int i = 14; i < NativeDefinition.HookLength; i++)
                if (code[i] != 0x90) throw new InvalidOperationException("Committed capture padding differs.");
            if (code[18] != 0x74 || code[19] != 0x63)
                throw new InvalidOperationException("Committed hook changed the native JE continuation.");
        }

        private void OnCandidate(IntPtr pointer)
        {
            X64SmartCPUContext* context = (X64SmartCPUContext*)pointer;
            ulong originalBoolean = context->R11;
            if (Volatile.Read(ref active) == 0 || (originalBoolean & 0xFF) == 0) return;
            GameUnit* unit;
            int unitId;
            try
            {
                // EAX is Vanilla's signed, one-based tile-chain ID; CDQE has already run.
                unitId = checked((int)(long)context->RAX);
                if (context->RDI != checked((ulong)unitId * NativeDefinition.UnitSize) ||
                    !UnitAccess.TryGetById(unitId, out unit, out var failure))
                    throw new InvalidOperationException("Capture candidate ID/lookup contract failed: " + unitId);
                CaptureDecision.Apply(context, unit, true);
            }
            catch (Exception ex)
            {
                context->R11 = originalBoolean;
                if (Interlocked.Exchange(ref errorLogged, 1) == 0)
                    TryLogError("GATEHOUSE_LIVING_CAPTURE_CALLBACK_ERROR: Vanilla preserved; " + ex);
                return;
            }
            // Diagnostics cannot undo/prevent the correction.
            try
            {
                if (Interlocked.Exchange(ref confirmed, 1) == 0)
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogInfo("GATEHOUSE_LIVING_CAPTURE_CONFIRMED: capture hook executed after startup.");
                    }
            }
            catch { /* Logging is observational only. */ }
        }

        internal bool IsReady => published && hookIntegrity?.Invoke() == true && HasOriginalBranch();

        internal string ValidateAdmission(bool selected)
        {
            if (IsReady || (!selected && HasVanillaCode())) return null;
            Shared.NativePatchGuard.Recheck();
            return selected ? "The agreed gatehouse capture hook is unavailable."
                : "Cannot verify the original gatehouse capture code for the common fallback.";
        }

        private bool HasOriginalBranch()
        {
            if (referenceAddress == 0) return false;
            byte* branch = (byte*)referenceAddress + NativeDefinition.HookLength;
            return branch[0] == 0x74 && branch[1] == 0x63;
        }

        private bool HasVanillaCode()
        {
            if (!HasOriginalBranch()) return false;
            byte* code = (byte*)referenceAddress;
            for (int i = 0; i < NativeDefinition.HookLength; i++)
                if (code[i] != NativeDefinition.Original[i]) return false;
            return true;
        }

        internal void Admit(bool selected)
        {
            Volatile.Write(ref multiplayerMode, selected ? 2 : 1);
            RefreshActivation();
        }

        internal void Retire()
        {
            Volatile.Write(ref multiplayerMode, 0);
            RefreshActivation();
        }

        internal void SetEnabled(bool enableMod, bool enableFix)
        {
            Volatile.Write(ref requested, CaptureDecision.IsEnabled(enableMod, enableFix) ? 1 : 0);
            RefreshActivation();
        }

        private void RefreshActivation() => Volatile.Write(ref active,
            published && Volatile.Read(ref requested) != 0 && Volatile.Read(ref multiplayerMode) != 1 ? 1 : 0);

        private void LogInfo(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) => Shared.DebugLogHelper.LogDebugLimited(log, callerFile + ":" + callerLine, message);
        private void TryLogError(string message)
        {
            try { log.LogError($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}"); }
            catch { }
        }
    }
}
