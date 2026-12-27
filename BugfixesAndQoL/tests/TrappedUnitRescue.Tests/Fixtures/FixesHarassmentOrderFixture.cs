using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using BugfixesAndQoL.SiegeCrew;
using BugfixesAndQoL.FixesCompatibility;
using Iced.Intel;
using Mono.Cecil;
using MonoMod.Cil;
using MonoMod.Utils;
using static Iced.Intel.AssemblerRegisters;

namespace TrappedUnitRescueTest.Tests
{
    internal static class FixesHarassmentOrderFixture
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint Call(uint first, uint second, uint third, uint fourth);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint kind, uint protection);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint kind);

        internal static void Run()
        {
            VerifyLoadedGenerator();
            IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x40);
            IntPtr gate = Marshal.AllocHGlobal(sizeof(int));
            IntPtr output = Marshal.AllocHGlobal(7 * sizeof(int));
            try
            {
                Check(page != IntPtr.Zero, "Native test allocation failed.");
                var target = new Assembler(64);
                target.mov(r10, Address(output));
                target.mov(__dword_ptr[r10], ecx);
                target.mov(__dword_ptr[r10 + 4], edx);
                target.mov(__dword_ptr[r10 + 8], r8d);
                target.mov(__dword_ptr[r10 + 12], r9d);
                target.mov(eax, __dword_ptr[rsp + 0x28]);
                target.mov(__dword_ptr[r10 + 16], eax);
                target.mov(eax, __dword_ptr[rsp + 0x30]);
                target.mov(__dword_ptr[r10 + 20], eax);
                target.mov(rax, rsp);
                target.and(eax, 15);
                target.mov(__dword_ptr[r10 + 24], eax);
                target.xor(eax, eax);
                target.ret();
                Write(target, page + 1024, 1024);

                const uint stockSixth = 0x55667788;
                const uint adjacentSlot = 0x10203040;
                const uint stockFifth = 0xCDEF1200;
                var caller = new Assembler(64);
                caller.sub(rsp, 0x48);
                caller.mov(__dword_ptr[rsp + 0x28], stockSixth);
                caller.mov(__dword_ptr[rsp + 0x30], adjacentSlot);
                caller.mov(eax, stockFifth);
                var store = Instruction.Create(Code.Mov_rm32_r32, new MemoryOperand(Register.RSP, 0x20), Register.EAX);
                FixesHarassmentOrderCorrection.EmitVerifiedCall(caller, Address(page + 1024), Address(gate), store);
                caller.add(rsp, 0x48);
                caller.ret();
                Write(caller, page, 1024);

                var invoke = Marshal.GetDelegateForFunctionPointer<Call>(page);
                foreach (bool enabled in new[] { false, true, false, true })
                {
                    Marshal.WriteInt32(gate, enabled ? 1 : 0);
                    Check(invoke(11, 22, 33, 44) == stockFifth, "The delayed wrapper clobbered the caller's RAX.");
                    Check(Read(output, 0) == 11 && Read(output, 1) == 22 && Read(output, 2) == 33 &&
                        Read(output, 3) == 44, "Wrong register argument after the delayed wrapper.");
                    Check(Read(output, 4) == (enabled ? stockFifth : stockSixth), "Wrong fifth stack argument.");
                    Check(Read(output, 5) == (enabled ? stockSixth : adjacentSlot), "Wrong sixth stack argument.");
                    Check(Read(output, 6) == 8, "Unexpected Win64 callee stack alignment.");
                }
                Console.WriteLine("PASS: Fixes harassment order ABI, real emitted stub on both gate paths.");
            }
            finally
            {
                if (page != IntPtr.Zero) VirtualFree(page, UIntPtr.Zero, 0x8000);
                Marshal.FreeHGlobal(gate);
                Marshal.FreeHGlobal(output);
            }
        }

        internal static void VerifyLoadedGenerator(string source = null)
        {
            string game = Environment.GetEnvironmentVariable("SHCDE_GAME_DIR") ??
                @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";
            string path = Path.Combine(game, "BepInEx", "plugins", "fixes", "fixes.dll");
            var fixes = Assembly.LoadFrom(source ?? path);
            if (source != null) VerifyRebuild(source, FixesHookContract.Harassment(fixes));
            var keep = fixes.GetType("Fixes.Events.FixesAIEvents").GetMethod("BuildSafePositionMap",
                BindingFlags.Static | BindingFlags.NonPublic);
            bool needsKeep = FixesKeepLookupCorrection.RequiresCorrection(keep);
            if (fixes.GetName().Version == new Version(1,31,0,0)) Check(!needsKeep, "Old campfire-only lookup must be skipped.");
            if (fixes.GetName().Version == new Version(1,31,1,0)) Check(needsKeep, "Missing keep guard.");
            if (needsKeep)
            {
                var instructions = HarmonyLib.PatchProcessor.GetOriginalInstructions(keep).ToList();
                var generator = new System.Reflection.Emit.DynamicMethod("probe", typeof(void), Type.EmptyTypes).GetILGenerator();
                var result = FixesKeepLookupCorrection.ReplaceLookup(instructions, generator).ToList();
                Check(result.Count == instructions.Count + 8, "Keep lookup was not guarded.");
                var broken = instructions.Where(i => !(i.operand is MethodInfo m && m.Name == "TryGetBuildingById")).ToList();
                Check(FixesKeepLookupCorrection.ReplaceLookup(broken, generator).SequenceEqual(broken), "Broken rebuild changed foreign input.");
            }
            FixesHookContract.Entrances(fixes, true, true);
            FixesHookContract.Capture(fixes);
            var tent = FixesHookContract.Tent(fixes);
            using (var definition = new DynamicMethodDefinition(tent))
            using (var il = new ILContext(definition.Definition) { ReferenceBag = RuntimeILReferenceBag.Instance })
                il.Invoke(ctx => FixesSiegeTentDirectionCorrection.Correct(ctx, () => true));
            var method = FixesHookContract.Harassment(fixes);
            Console.WriteLine("Validated Fixes " + fixes.GetName().Version);
            using (var definition = new DynamicMethodDefinition(method))
            using (var il = new ILContext(definition.Definition))
            {
                il.Invoke(FixesHarassmentOrderCorrection.CorrectGenerator);
                var call = definition.Definition.Body.Instructions.Single(instruction => instruction.Operand is MethodReference member &&
                    member.DeclaringType.FullName == typeof(FixesHarassmentOrderCorrection).FullName && member.Name == "Emit");
                Check(call.Previous.OpCode == Mono.Cecil.Cil.OpCodes.Ldarg_2 &&
                    call.Next.OpCode == Mono.Cecil.Cil.OpCodes.Ret, "The real generator did not pass its displaced instructions.");
            }
        }

        private static void VerifyRebuild(string path, MethodInfo generator)
        {
            using (var module = ModuleDefinition.ReadModule(path))
            {
                var method = (MethodDefinition)module.LookupToken(generator.MetadataToken);
                method.Name += "_rebuilt";
                module.Assembly.Name.Version = new Version(9, 0, 0, 0);
                module.Mvid = Guid.NewGuid();
                var rebuilt = LoadCopy(module, "Rebuilt");
                FixesHookContract.Entrances(rebuilt, true, true);
                FixesHookContract.Capture(rebuilt);
                FixesHookContract.Tent(rebuilt);
                Check(FixesHookContract.Harassment(rebuilt).Name == method.Name, "Renumbered delegate not found.");

                var il = method.Body.GetILProcessor();
                il.InsertBefore(method.Body.Instructions.First(), il.Create(Mono.Cecil.Cil.OpCodes.Nop));
                var changed = LoadCopy(module, "Changed");
                try { FixesHookContract.Harassment(changed); }
                catch (InvalidOperationException ex) when (ex.Message.StartsWith("Changed Fixes delegate"))
                {
                    Console.WriteLine("PASS: new version, MVID and delegate name accepted, modified generator rejected.");
                    return;
                }
                throw new InvalidOperationException("Modified generator accepted.");
            }
        }

        private static Assembly LoadCopy(ModuleDefinition module, string suffix)
        {
            module.Assembly.Name.Name = "Fixes" + suffix;
            using (var stream = new MemoryStream())
            {
                module.Write(stream);
                return Assembly.Load(stream.ToArray());
            }
        }

        private static ulong Address(IntPtr pointer) => unchecked((ulong)pointer.ToInt64());
        private static uint Read(IntPtr pointer, int index) => unchecked((uint)Marshal.ReadInt32(pointer, index * sizeof(int)));
        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        private static void Write(Assembler assembler, IntPtr address, int capacity)
        {
            using (var stream = new MemoryStream())
            {
                assembler.Assemble(new StreamCodeWriter(stream), Address(address));
                byte[] bytes = stream.ToArray();
                Check(bytes.Length <= capacity, "Assembled test code crossed its section.");
                Marshal.Copy(bytes, 0, address, bytes.Length);
            }
        }
    }
}
