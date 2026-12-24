using System;
using Iced.Intel;
using RedBird.X64.Extensions;
using static Iced.Intel.AssemblerRegisters;

namespace DesyncTest
{
    internal sealed unsafe partial class NativeHooks
    {
        private IntPtr oxDemand;

        internal static bool IsOxCandidateSite(Site site) => site.Rva>=0xBB56A&&site.Rva<=0xBB97C;

        internal static void EmitOxInline(Assembler a,ReadOnlySpan<Instruction> original,Site site,
                                         ulong demand,ulong candidateAddress,ulong resultAddress)
        {
            int pass=site.Rva==0xBB56A?1:site.Rva==0xBB784?2:site.Rva==0xBB967?3:0;
            if(pass==0)
                foreach(var instruction in original)a.AddInstruction(instruction);

            var dormant=a.CreateLabel();
            var active=a.CreateLabel();
            var displace=a.CreateLabel();
            a.push(rcx);
            a.mov(rcx,demand);
            a.mov(ecx,__dword_ptr[rcx]);
            a.jrcxz(dormant);
            a.jmp(active);
            a.Label(ref dormant);
            a.pop(rcx);
            a.jmp(displace);
            a.Label(ref active);
            a.pop(rcx);

            // BB3D0's body has a 16-byte aligned stack and no live SIMD registers.
            // Preserve all volatile integer registers and flags, including EAX/AL after native calls.
            a.pushfq();
            a.push(rax);
            a.push(rcx);
            a.push(rdx);
            a.push(r8);
            a.push(r9);
            a.push(r10);
            a.push(r11);
            a.sub(rsp,0x30);
            if(pass!=0)
            {
                if(pass==3)
                {
                    a.mov(ecx,ebp);
                    a.mov(r8d,__dword_ptr[rsp+0x70+0x3C]);
                    a.mov(r9d,-1); // The fallback does not read the Keep region.
                }
                else
                {
                    a.mov(ecx,r15d);
                    a.mov(r8d,r12d);
                    a.mov(r9d,ebp);
                }
                a.mov(edx,edi);
                a.mov(__dword_ptr[rsp+0x20],pass);
                // Fifth argument follows the Win64 home space in the reserved stack area.
                a.AddUnrestrictedCall(candidateAddress);
            }
            else
            {
                a.mov(ecx,eax);
                a.mov(edx,site.Rva==0xBB5D2||site.Rva==0xBB7E1?1:0);
                a.AddUnrestrictedCall(resultAddress);
            }
            a.add(rsp,0x30);
            a.pop(r11);
            a.pop(r10);
            a.pop(r9);
            a.pop(r8);
            a.pop(rdx);
            a.pop(rcx);
            a.pop(rax);
            a.popfq();
            a.Label(ref displace);
            if(pass!=0)
                foreach(var instruction in original)a.AddInstruction(instruction);
            else
                a.nop(); // Separate the end label from RedBird's continuation.
        }
    }
}
