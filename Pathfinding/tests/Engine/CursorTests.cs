using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using Iced.Intel;
using APIShared.Pathfinding;

namespace EngineHarness
{
    internal sealed unsafe partial class FriendlyMoatMovementRuntime
    {
        // A native tile change, as NativeMovementRecovery reports it: search data (Fast fields) and cursor topology.
        private void TileChanged(int tile) { InvalidateMovementSearchData(tile); DirtyCursorTile(tile); }
        public static void RunMachineContract(string root)
        {
            const ulong library=0x180000000, stub=0x181000000;
            byte[] bytes={0x33,0xC0,0x8B,0xD6,0x48,0x89,0x05,0x8E,0x70,0xF1,0x05,0x49,0x8B,0xCF};
            var decoder=Decoder.Create(64,new ByteArrayCodeReader(bytes)); decoder.IP=library+0x19664B;
            var original=new List<Instruction>();
            while(decoder.IP<library+0x196659) { decoder.Decode(out Instruction instruction); original.Add(instruction); }
            var assembler=new Assembler(64);
            EmitRecoveryAdapter(assembler,original.ToArray(),0x123456789ABCDEF0,library);
            using var stream=new MemoryStream();
            assembler.Assemble(new StreamCodeWriter(stream),stub);
            byte[] encoded=stream.ToArray();
            File.WriteAllBytes(Path.Combine(root,"Pathfinding","tests","Engine","latest-recovery-stub.bin"),encoded);
            var checkedDecoder=Decoder.Create(64,new ByteArrayCodeReader(encoded)); checkedDecoder.IP=stub;
            bool callback=false, continuation=false, nativeStore=false;
            while(checkedDecoder.IP<stub+(ulong)encoded.Length)
            {
                checkedDecoder.Decode(out Instruction instruction);
                Check(instruction.Code!=Code.INVALID,"actual emitted recovery instruction is valid");
                if(instruction.Mnemonic==Mnemonic.Call) callback=instruction.Op0Register==Register.RAX;
                if(instruction.IsJmpShortOrNear && instruction.NearBranchTarget==library+0x196585) continuation=true;
                if(instruction.IsIPRelativeMemoryOperand && instruction.IPRelativeMemoryAddress==original[2].IPRelativeMemoryAddress) nativeStore=true;
            }
            Check(callback&&continuation&&nativeStore,"actual emitter preserves callback, native direct branch and relocated failure store");
            Console.WriteLine($"PASS: actual recovery emitter assembled and decoded ({encoded.Length} bytes, no native code executed).");
            int[] sites={0x8D724,0x8E2B8,0x8E550,0x8F325,0xB7161,0xB7321};
            string[] spans={"E84791100085C07423468B84262C070000","E8B3851000488D153C1DF7FF85C0",
                "E81B83100085C07423458B842C2C070000","E846751000498BFE85C074348B15F12A9803",
                "E80AF70D004533F6B90100000085C0","E84AF50D0085C0757E488BF333DB"};
            for(int site=0;site<sites.Length;site++)
            {
                byte[] source=Convert.FromHexString(spans[site]);
                var input=Decoder.Create(64,new ByteArrayCodeReader(source)); input.IP=library+(uint)sites[site];
                var instructions=new List<Instruction>();
                while(input.IP<library+(uint)sites[site]+(uint)source.Length) { input.Decode(out var i); instructions.Add(i); }
                var adapter=new Assembler(64); EmitSelectionCallAdapter(adapter,instructions.ToArray(),0x123456789ABCDEF0,sites[site]);
                using var buffer=new MemoryStream(); adapter.Assemble(new StreamCodeWriter(buffer),stub);
                var emittedBytes=buffer.ToArray();
                var outputDecoder=Decoder.Create(64,new ByteArrayCodeReader(emittedBytes)); outputDecoder.IP=stub;
                var emittedInstructions=new List<Instruction>();
                while(outputDecoder.IP<stub+(uint)emittedBytes.Length) { outputDecoder.Decode(out var i); Check(i.Code!=Code.INVALID,"selection adapter decode"); emittedInstructions.Add(i); }
                Check(emittedInstructions.FindAll(i=>i.Mnemonic==Mnemonic.Call).Count==2,"one SE call and one decision call");
                Check(emittedInstructions.Exists(i=>i.Code==Code.Call_rel32_64 && i.NearBranchTarget==library+0x196870),"live SE entry retained");
                Check(emittedInstructions.Exists(i=>i.Mnemonic==Mnemonic.Mov && i.Op0Register==Register.R8D && i.Immediate32==(uint)sites[site]),
                    "adapter supplies its exact call-site context");
                Check(emittedInstructions.Exists(i=>i.Mnemonic==Mnemonic.Mov && i.Op0Register==Register.R9D &&
                    (sites[site]==0x8F325 ? i.Op1Register==Register.R15D : i.Op1Kind==OpKind.Immediate32 && i.Immediate32==1)),
                    "only the ground adapter consumes native R15D");
                foreach(var reg in new[]{Register.RCX,Register.RDX,Register.R8,Register.R9,Register.R10,Register.R11})
                    Check(emittedInstructions.Exists(i=>i.Mnemonic==Mnemonic.Mov && i.Op0Register==reg && i.Op1Kind==OpKind.Memory),
                        "volatile register restored after callback");
                foreach(var reg in new[]{Register.XMM0,Register.XMM1,Register.XMM2,Register.XMM3,Register.XMM4,Register.XMM5})
                    Check(emittedInstructions.Exists(i=>i.Mnemonic==Mnemonic.Movdqu && i.Op0Register==reg && i.Op1Kind==OpKind.Memory),
                        "SIMD register restored after callback");
                foreach(var i in instructions)
                {
                    if(i.IsJccShortOrNear) Check(emittedInstructions.Exists(j=>j.IsJccShortOrNear && j.NearBranchTarget==i.NearBranchTarget),"original branch destination retained");
                    if(i.IsIPRelativeMemoryOperand) Check(emittedInstructions.Exists(j=>j.IsIPRelativeMemoryOperand && j.IPRelativeMemoryAddress==i.IPRelativeMemoryAddress),"original RIP address retained");
                }
            }
            Console.WriteLine("PASS: six actual SE selection adapters assembled; live call, branches and RIP addresses preserved.");
            RunManualActionMachineContract(library, stub);
        }

        private static void RunManualActionMachineContract(ulong library, ulong stub)
        {
            const ulong callback = 0x123456789ABCDEF0;
            ulong skipMember = library + 0x120344;
            ulong ground = library + 0x8EF81;
            Instruction[] roof = DecodeCommands(0x8E207, "80BC24E8000000004C63F00F859D000000",
                (asm, original) => EmitFortificationChoice(asm, original, callback, ground));
            Check(roof.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == ground) &&
                roof.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x8E2B5) &&
                roof.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.EDX && i.Op1Register == Register.EAX),
                "roof priority preserves both the native object route and the native ground route");

            // BEF-07 wall crest (0x8E8A8): the accepted member jumps to 0x8EF78 (Vanilla's successful mode-0
            // query continuation); otherwise the representative type gate runs unchanged (JA 0x8E8C7, resume 0x8E8B7).
            ulong wallMove = library + 0x8EF78;
            Instruction[] wallGate = DecodeCommands(0x8E8A8, "4A0FBF8426E60600006683F83B7710",
                (asm, original) => EmitWallMoveChoice(asm, original, callback, wallMove));
            Check(wallGate.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == wallMove) &&
                wallGate.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x8E8C7) &&
                wallGate.Any(i => i.Mnemonic == Mnemonic.Movsx && i.Op0Register == Register.RAX && i.MemoryBase == Register.RSI &&
                    i.MemoryIndex == Register.R12 && i.MemoryDisplacement64 == 0x6E6) &&
                wallGate.Any(i => i.Mnemonic == Mnemonic.Cmp && i.Op0Register == Register.AX && i.Immediate16 == 0x3B) &&
                wallGate.Any(i => i.Mnemonic == Mnemonic.Movzx && i.Op0Register == Register.ECX && i.Op1Register == Register.CL) &&
                wallGate.Any(i => i.Mnemonic == Mnemonic.Movzx && i.Op0Register == Register.EDX && i.Op1Register == Register.DL) &&
                wallGate.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R8D && i.Op1Register == Register.R14D) &&
                wallGate.Any(i => i.Mnemonic == Mnemonic.Pushfq) && wallGate.Any(i => i.Mnemonic == Mnemonic.Popfq),
                "wall priority passes overTopHalf, Ctrl and the representative and keeps both native continuations");
            // A selection with laddermen (0x8E734): the accepted move takes the same continuation, otherwise Vanilla's
            // placing resumes at 0x8E742 with both RIP-relative loads unchanged.
            Instruction[] laddermen = DecodeCommands(0x8E734, "486305FD369803488D3D6E06FD03",
                (asm, original) => EmitLaddermanWallChoice(asm, original, callback, library + 0x2D4D78, wallMove));
            Check(laddermen.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == wallMove) &&
                laddermen.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.RAX && i.Op1Kind == OpKind.Immediate64 && i.Immediate64 == library + 0x2D4D78) &&
                laddermen.Any(i => i.Mnemonic == Mnemonic.Movzx && i.Op0Register == Register.EDX && i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0xE8 + 0xD0) &&
                laddermen.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R8D && i.Op1Register == Register.R14D) &&
                laddermen.Any(i => i.Mnemonic == Mnemonic.Movsxd && i.Op0Register == Register.RAX && i.IsIPRelativeMemoryOperand && i.IPRelativeMemoryAddress == library + 0x3A11E38) &&
                laddermen.Any(i => i.Mnemonic == Mnemonic.Lea && i.Op0Register == Register.RDI && i.IsIPRelativeMemoryOperand && i.IPRelativeMemoryAddress == library + 0x405EDB0),
                "the ladderman choice reads overTopHalf and Ctrl itself and keeps the placing of a ladder");
            // Vanilla's wall gate for a single-unit selection (0x8E82E..0x8E8CD): ladder-capable types (0x32BDB0)
            // unless Ctrl off the upper half; other types only outside the mask with Ctrl up over the upper half.
            for (int type = 0; type < 0x60; type++)
                foreach (bool ladder in new[] { false, true })
                    foreach (bool top in new[] { false, true })
                        foreach (bool ctrl in new[] { false, true })
                        {
                            bool masked = type == 0x1C || type == 0x27 || type == 0x28 || type == 0x3A || type == 0x3B;
                            bool expected = ladder ? top || !ctrl : top && !ctrl && !masked;
                            Check(PassesWallTypeGateAlone(type, ladder, top, ctrl) == expected, "wall type gate as a single unit");
                        }

            // GRP-01 deferred move (+0x748): loop 1 saves the dword before the native clear; only a member skip
            // of the mod writes it back, from the member's own slot into its own row.
            const ulong saves = 0x1122334455667700;
            Instruction[] buildingSave = DecodeCommands(0x11FCC9, "89B41F480700000FBF841FE6060000",
                (asm, original) => EmitAttackDeferredMoveSave(asm, original, saves, AssemblerRegisters.rdi, AssemblerRegisters.r8));
            CheckDeferredMoveSave(buildingSave, Register.RDI, Register.R8, Register.EAX, "building loop 1");
            Instruction[] wallSave = DecodeCommands(0x1203FF, "89B419480700004C8D1DF3FBEDFF",
                (asm, original) => EmitAttackDeferredMoveSave(asm, original, saves, AssemblerRegisters.rcx, AssemblerRegisters.rbp));
            CheckDeferredMoveSave(wallSave, Register.RCX, Register.RBP, Register.R11, "wall loop 1");
            Check(wallSave.Last().Mnemonic == Mnemonic.Lea && wallSave.Last().IsIPRelativeMemoryOperand &&
                wallSave.Last().IPRelativeMemoryAddress == library,
                "the wall save adapter replays the RIP-relative image-base LEA unchanged");

            Instruction[] choice = DecodeCommands(0x1201F4, "49636FFC85ED0F8444010000490FBF9468A4E2AA03",
                (asm, original) => EmitManualBuildingAttackChoice(asm, original, callback, skipMember, saves));
            Check(choice.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == skipMember) &&
                choice.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == skipMember) &&
                choice.Any(i => i.Mnemonic == Mnemonic.Lea && i.Op0Register == Register.R15 &&
                    i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x144),
                "building dispatch preserves native rejection and publishes an accepted pair on the current stack");
            Check(CountDeferredMoveRestores(choice, Register.R12) == 1,
                "only the excluded building member (callback -1) gets its deferred move back before the next member");

            Instruction[] mode = DecodeCommands(0x12027E, "E89D75FFFF85C0B8010000007408",
                (asm, original) => EmitManualBuildingAttackMode(asm, original));
            Check(mode.Any(i => i.Code == Code.Call_rel32_64 && i.NearBranchTarget == library + 0x117820) &&
                mode.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x120294),
                "ordinary building dispatch keeps the native climb mode call and both native continuations");

            Instruction[] next = DecodeCommands(0x120344, "488BAC24D0000000488B442440448B642448",
                (asm, original) => EmitManualBuildingAttackNextMember(asm, original));
            Check(next.Any(i => i.Mnemonic == Mnemonic.Lea && i.Op0Register == Register.RAX &&
                    i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x88) &&
                next.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R15 && i.MemoryBase == Register.RAX),
                "only the synthesized pair continuation restores the saved native iterator");

            // G14: the Attack Here gate passes RSI/RBP, lowers only via Vanilla's distance-fail continuation
            // and otherwise replays 18DCD0, the siege branch to 8E0D7 and the damageability type load.
            ulong hudReject = library + 0x8E130;
            Instruction[] hud = DecodeCommands(0x8E0B1, "498BC9E817FC0F0085C0751A480FBF843E2E010000",
                (asm, original) => EmitHudBuildingAttackCursor(asm, original, callback, hudReject));
            Check(hud.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == hudReject) &&
                hud.Any(i => i.Code == Code.Call_rel32_64 && i.NearBranchTarget == library + 0x18DCD0) &&
                hud.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x8E0D7) &&
                hud.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.RCX && i.Op1Register == Register.RSI) &&
                hud.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.RDX && i.Op1Register == Register.RBP) &&
                hud.Any(i => i.Mnemonic == Mnemonic.Movsx && i.Op0Register == Register.RAX &&
                    i.MemoryBase == Register.RSI && i.MemoryIndex == Register.RDI && i.MemoryDisplacement64 == 0x12E),
                "Attack Here building gate keeps the native siege, damageability and distance-fail continuations");
            // 11E960 command 36 member roles (FBCB9319 tables 121FD0, 12202C, 122060).
            Check(ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_ARCHER, eStructs.STRUCT_TOWER3, false) == HudBuildingAttackRole.Direct &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_ARCHER, eStructs.STRUCT_GATE_WOOD, false) == HudBuildingAttackRole.Direct &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_XBOWMAN, eStructs.STRUCT_GATEHOUSE, false) == HudBuildingAttackRole.Approach &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_ARAB_HORSEMAN, eStructs.STRUCT_TOWER, false) == HudBuildingAttackRole.Approach &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_MANGONEL, eStructs.STRUCT_GATEHOUSE, false) == HudBuildingAttackRole.Direct &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_BATTERING_RAM, eStructs.STRUCT_TOWER1, false) == HudBuildingAttackRole.Native &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_MACEMAN, eStructs.STRUCT_TOWER1, true) == HudBuildingAttackRole.Approach &&
                ClassifyHudBuildingAttackMember(eChimps.CHIMP_TYPE_ENGINEER, eStructs.STRUCT_TOWER1, false) == HudBuildingAttackRole.None,
                "Attack Here member roles follow the native command-36 dispatch tables");
            Console.WriteLine("PASS: fortification and building-command adapters preserve native branch and stack contracts.");

            ulong skipAttackFilter = library + 0x11ED82, skipAttackChoice = library + 0x11F11D;
            Instruction[] unitFilter = DecodeCommands(0x11EBE6, "6683BC1FF6080000010F848D010000",
                (asm, original) => EmitManualUnitAttackFilter(asm, original, callback, skipAttackFilter));
            Check(unitFilter.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == skipAttackFilter) &&
                unitFilter.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == skipAttackFilter) &&
                unitFilter.Any(i => i.Mnemonic == Mnemonic.Cmp && i.MemoryBase == Register.RDI && i.MemoryDisplacement64 == 0x8F6),
                "the excluded UnitAttack member bypasses the native stores before either healer classifier; other cases replay the eligibility test");
            Instruction[] unitChoice = DecodeCommands(0x11EF87,
                "49636FFC85ED0F848A010000490FBF946BA4E2AA034969FA90040000488D0C52899424D0000000412BAC8B2CFF02044139377426",
                (asm, original) => EmitManualUnitAttackChoice(asm, original, callback, skipAttackChoice));
            Check(unitChoice.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == skipAttackChoice) &&
                unitChoice.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x11EFE1) &&
                unitChoice.Any(i => i.IsJmpShortOrNear && i.NearBranchTarget == library + 0x11EFE1) &&
                unitChoice.Count(i => i.Mnemonic == Mnemonic.Sub && i.Op0Register == Register.EBP) == 3,
                "exact UnitAttack replacement and native path share coordinate conversion, with native score preserved when unclaimed");
            Check(unitChoice.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R8 &&
                    i.Op1Register == Register.R15) &&
                unitChoice.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R9D &&
                    i.Op1Register == Register.R14D) &&
                unitChoice.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.EAX &&
                    i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x1C0) &&
                unitChoice.Any(i => i.Mnemonic == Mnemonic.Mov && i.MemoryBase == Register.RSP &&
                    i.MemoryDisplacement64 == 0x148 && i.Op1Register == Register.R15),
                "moving UnitAttack evaluates the live candidate and saves the cursor when supplementing");
            Instruction[] unitNext = DecodeCommands(0x11F11D, "488B442440420FBF44205C443BC8",
                (asm, original) => EmitManualUnitAttackNextMember(asm, original));
            Check(unitNext.Any(i => i.Mnemonic == Mnemonic.Cmp && i.MemoryBase == Register.RSP &&
                    i.MemoryDisplacement64 == 0x44) &&
                unitNext.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R15 &&
                    i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x78) &&
                unitNext.Last().Mnemonic == Mnemonic.Cmp && unitNext.Last().Op0Register == Register.R9D,
                "after either native iterator behavior only the moving supplement restores the cursor before the original loop test");
            Instruction[] unitMode = DecodeCommands(0x11F052, "E8C987FFFF85C0B8010000007408",
                (asm, original) => EmitManualUnitAttackMode(asm, original, callback));
            Check(unitMode.Any(i => i.Code == Code.Call_rel32_64 && i.NearBranchTarget == library + 0x117820) &&
                unitMode.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x11F068),
                "UnitAttack mode preserves the native group query on unclaimed commands");
            Console.WriteLine("PASS: mixed UnitAttack filter, score-1 position conversion and mode selection assembled from production.");

            Instruction[] wallCandidates = DecodeCommands(0x1206E4, "3935BE82FA050F8430140000488B442440",
                (asm, original) => EmitManualWallAttackCandidates(asm, original, callback));
            Check(wallCandidates.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R8D && i.Op1Register == Register.R14D) &&
                wallCandidates.Any(i => i.Mnemonic == Mnemonic.Mov && i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x12C &&
                    i.Op1Register == Register.EAX) &&
                wallCandidates.Any(i => i.IsIPRelativeMemoryOperand && i.IPRelativeMemoryAddress == library + 0x60C89A8) &&
                wallCandidates.Any(i => i.IsJccShortOrNear && i.NearBranchTarget == library + 0x121B20),
                "the wall adapter passes the original tile, preserves the first native pair gate and binds its decision to the stack frame");
            ulong skipWall = library + 0x120BC6;
            Instruction[] wall = DecodeCommands(0x120AAE, "4D6347FC4585C00F840B0100004B0FBF9442A4E2AA03",
                (asm, original) => EmitManualWallAttackChoice(asm, original, callback, skipWall, saves));
            int emptyEntry = Array.FindIndex(wall, i => i.Mnemonic == Mnemonic.Cmp && i.MemoryBase == Register.R15 &&
                i.MemoryDisplacement64 == unchecked((ulong)-4L) && i.GetImmediate(1) == 0);
            Check(wall.Any(i => i.Mnemonic == Mnemonic.Cmp && i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x5C) &&
                wall.Any(i => i.Mnemonic == Mnemonic.Cmp && i.MemoryBase == Register.R15 && i.Op1Register == Register.R14D) &&
                emptyEntry >= 0 && wall[emptyEntry + 1].IsJccShortOrNear && wall[emptyEntry + 1].NearBranchTarget == skipWall &&
                wall.Count(i => i.IsJccShortOrNear && i.NearBranchTarget == skipWall) == 2,
                "both a mismatched exact tile and a missing native approach bypass melee publication; an empty entry stays Vanilla's skip");
            Check(CountDeferredMoveRestores(wall, Register.R13) == 2,
                "a rejected wall member and a pair of another wall tile both return the member's deferred move");
            Check(wall.Any(i => i.Mnemonic == Mnemonic.Lea && i.Op0Register == Register.R15 &&
                    i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x154),
                "the approved wet member receives its own exact pair in the current stack frame");
            Instruction[] nextWall = DecodeCommands(0x120BC6, "488BAC24D0000000488B442440448BAC24E8000000",
                (asm, original) => EmitWetWallAttackNextMember(asm, original));
            Check(nextWall.Any(i => i.Mnemonic == Mnemonic.Lea && i.Op0Register == Register.RAX &&
                    i.MemoryBase == Register.RSP && i.MemoryDisplacement64 == 0x90) &&
                nextWall.Any(i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.R15 && i.MemoryBase == Register.RAX),
                "the wet pair preserves the native candidate stream for the next member");
            RunWallAttackCandidateContract();

            Instruction[] DecodeCommands(int site, string bytes, Action<Assembler, Instruction[]> emit)
            {
                var original = Decode(Decoder.Create(64, new ByteArrayCodeReader(Convert.FromHexString(bytes))),
                    library + (uint)site, bytes.Length / 2);
                var assembler = new Assembler(64);
                emit(assembler, original);
                using var buffer = new MemoryStream();
                assembler.Assemble(new StreamCodeWriter(buffer), stub);
                byte[] encoded = buffer.ToArray();
                return Decode(Decoder.Create(64, new ByteArrayCodeReader(encoded)), stub, encoded.Length);
            }

            static Instruction[] Decode(Decoder decoder, ulong start, int length)
            {
                decoder.IP = start;
                var instructions = new List<Instruction>();
                while (decoder.IP < start + (uint)length)
                {
                    decoder.Decode(out Instruction instruction);
                    Check(instruction.Code != Code.INVALID, "manual command adapter contains only valid instructions");
                    instructions.Add(instruction);
                }
                return instructions.ToArray();
            }

            // Bounded slot write from the row's +0x748 dword, then the replayed native clear and its successor.
            static void CheckDeferredMoveSave(Instruction[] code, Register row, Register unit, Register lastTarget, string site)
            {
                int bound = Array.FindIndex(code, i => i.Mnemonic == Mnemonic.Cmp && i.Op0Register == unit &&
                    i.GetImmediate(1) == MaximumUnitCount);
                int load = Array.FindIndex(code, i => i.Mnemonic == Mnemonic.Mov && i.Op0Register == Register.EAX &&
                    i.Op1Kind == OpKind.Memory && i.MemoryBase == row && i.MemoryIndex == Register.RBX && i.MemoryDisplacement64 == 0x748);
                int store = Array.FindIndex(code, i => i.Mnemonic == Mnemonic.Mov && i.Op0Kind == OpKind.Memory &&
                    i.MemoryBase == Register.RDX && i.MemoryIndex == unit && i.MemoryIndexScale == 4 && i.Op1Register == Register.EAX);
                int clear = Array.FindIndex(code, i => i.Mnemonic == Mnemonic.Mov && i.Op0Kind == OpKind.Memory &&
                    i.MemoryBase == row && i.MemoryIndex == Register.RBX && i.MemoryDisplacement64 == 0x748 && i.Op1Register == Register.ESI);
                Check(bound == 0 && code[1].IsJccShortOrNear && code[1].NearBranchTarget == code[clear].IP &&
                    code.Any(i => i.Code == Code.Mov_r64_imm64 && i.Op0Register == Register.RDX && i.Immediate64 == saves) &&
                    bound < load && load < store && store < clear && clear == code.Length - 2 && code.Last().Op0Register == lastTarget,
                    site + " saves the deferred move of an in-range member before replaying the native clear unchanged");
            }

            static int CountDeferredMoveRestores(Instruction[] code, Register unit)
            {
                int count = 0;
                for (int k = 5; k + 1 < code.Length; k++)
                {
                    Instruction write = code[k];
                    if (write.Mnemonic != Mnemonic.Mov || write.Op0Kind != OpKind.Memory || write.MemoryBase != Register.RBP ||
                        write.MemoryIndex != Register.RBX || write.MemoryDisplacement64 != 0x748 || write.Op1Register != Register.EAX) continue;
                    Check(code[k - 5].Mnemonic == Mnemonic.Cmp && code[k - 5].Op0Register == unit && code[k - 5].GetImmediate(1) == MaximumUnitCount &&
                        code[k - 4].IsJccShortOrNear && code[k - 4].NearBranchTarget == code[k + 1].IP &&
                        code[k - 3].Code == Code.Mov_r64_imm64 && code[k - 3].Op0Register == Register.RAX && code[k - 3].Immediate64 == saves &&
                        code[k - 2].Op0Register == Register.EAX && code[k - 2].MemoryBase == Register.RAX && code[k - 2].MemoryIndex == unit &&
                        code[k - 2].MemoryIndexScale == 4 &&
                        code[k - 1].Mnemonic == Mnemonic.Imul && code[k - 1].Op0Register == Register.RBP && code[k - 1].Op1Register == unit &&
                        code[k - 1].GetImmediate(2) == 0x490 &&
                        code[k + 1].IsJmpShortOrNear,
                        "the deferred-move restore reads the member's own slot, writes its own row and then leaves for the next member");
                    count++;
                }
                return count;
            }
        }

        private static void RunWallAttackCandidateContract()
        {
            byte[] buffer = new byte[PathManagerFloodResultTileOffset + VanillaAttackFloodResultCapacity * PathManagerFloodResultStride];
            fixed (byte* manager = buffer)
            {
                const int target = 80118;
                WriteBuildingApproachCandidate(manager, 0, new BuildingApproachCandidate(80114, 80113, 1));
                WriteBuildingApproachCandidate(manager, 1, new BuildingApproachCandidate(80684, 80685, 2));
                WriteBuildingApproachCandidate(manager, 2, new BuildingApproachCandidate(80117, target, 4));
                WriteBuildingApproachCandidate(manager, 3, new BuildingApproachCandidate(80686, target, 6));
                byte[] original = (byte[])buffer.Clone();
                KeepExactWallAttackCandidates(manager, target - 3);
                Check(buffer.SequenceEqual(original), "no exact candidate preserves the native first pair for special units");
                KeepExactWallAttackCandidates(manager, target);
                BuildingApproachCandidate[] kept = CaptureBuildingApproachCandidates((IntPtr)manager);
                Check(kept.Length == 2 && kept[0].ApproachTileId == 80117 && kept[0].FootprintTileId == target && kept[0].Score == 4 &&
                    kept[1].ApproachTileId == 80686 && kept[1].FootprintTileId == target && kept[1].Score == 6,
                    "two native accepted exact contacts preserve order and scores and cannot spill into a neighbour");
            }
            Console.WriteLine("PASS: manual wall-attack adapters preserve exact target identity and special native branches.");
        }

        private void FillSelectionTests()
        {
            byte* records=(byte*)NativeMemory.AllocZeroed((nuint)(MoatRecordCountOffset+16));
            var api=GameTileManagerAPI.Instance;
            IntPtr previous=api.TileManager; api.TileManager=(IntPtr)records;
            try
            {
                *(int*)(records+MoatRecordCountOffset)=64000;
                int currentId=950;
                getMoatIdAtTile=(manager,tile)=>tile==1017?currentId:0;
                foreach(int id in new[]{799,800,32768,63999,950})
                {
                    byte* record=records+MoatRecordArrayOffset+id*16;
                    *(int*)record=1017; *(short*)(record+4)=17; *(short*)(record+6)=10;
                    currentId=id;
                    Check(TryGetMoatRecord((IntPtr)records,1017,10,out int readId,out _,out _) && readId==id,
                        "actual record reader accepts full native capacity");
                    Check(TryReadMoatRecord((IntPtr)records,id,out _,out _,out _,out _),"resolver record reader shares capacity contract");
                }
                for(int x=10;x<=18;x++) { nativeHeightLayer[1000+x]=0; movementTargetAvailability[10*800+x]=1; }
                tileFlags[1017]=CompletedMoatTileFlag; enemyTiles.Add(1017);
                originalHasFillMoatApproach=(manager,source,tile,y)=>0;
                int calls=0;
                originalFindMoatWorkTarget=(manager,player,unit,mode)=>
                {
                    calls++;
                    if(AllowFillMoatApproachThroughFriendlyMoat(manager,1,1017,10)==0) return -1;
                    records[MoatRecordArrayOffset+950*16+15]+=20;
                    return 950;
                };
                MoatWorkSelectionScope NewWork()=>new MoatWorkSelectionScope(mapEpoch,(IntPtr)records,1,1,2,10,10,1010,1);
                // Keep the directed path via friendly moat 1013 and change only the
                // two available contacts of enemy moat/attack target 1017.
                var oldSelection = activeMoatWorkSelection;
                uint left = tileFlags[1016], right = tileFlags[1018];
                try
                {
                    MoatWorkApproach reserved = default;
                    foreach (uint marker in new uint[] { TerrainLandMarker, 0, TerrainLandMarker })
                    {
                        tileFlags[1016] = tileFlags[1018] = marker;
                        var trial = NewWork();
                        activeMoatWorkSelection = trial;
                        trial.ImprovedFillSelection = false;
                        Check(TryFindBestFillMoatApproach(trial, 950, 1017, 17, 10, out var contact),
                            "friendly moat crossing reaches an unmarked fill contact with improved filling off");
                        if (reserved.TileId == 0) reserved = contact;
                        Check(contact.TileId == reserved.TileId && ValidatePendingFillApproach(
                            new PendingFillMoatApproach(mapEpoch, (IntPtr)records, 1, 1, 950, 10, 10, reserved, false)
                            { SearchScope = trial }), "pending fill keeps the same reachable contact after terrain reclassification");
                        trial.ImprovedFillSelection = true;
                        Check(TryFindBestFillMoatApproach(trial, 950, 1017, 17, 10, out _),
                            "improved fill accepts the same terrain");
                        var scope = new AttackCursorPairScope(mapEpoch, 1, 1, 10, 10, 1010, 17, 10, 1017,
                            CursorPairFallbackKind.UnitApproach);
                        Check(TryFindFriendlyCompletedMoatRouteToAttackApproach(scope, out int x, out int y, out var route)
                            && route.ReachedWithMoat && !route.ReachedWithoutMoat && x == 16 && y == 10,
                            "attack approach retains a required friendly crossing without the terrain marker");
                        Check(IsMovingAttackGroundTile(1016, pathRegionGrid[1016]),
                            "moving target supplement admits connected hill ground");
                    }
                    tileFlags[1016] = tileFlags[1018] = 0;
                    byte firstMask = nativeMovementMasks[1016], secondMask = nativeMovementMasks[1018];
                    try
                    {
                        nativeMovementMasks[1016] = nativeMovementMasks[1018] = 0;
                        var isolated = NewWork();
                        isolated.ImprovedFillSelection = false;
                        activeMoatWorkSelection = isolated;
                        Check(!TryFindBestFillMoatApproach(isolated, 950, 1017, 17, 10, out _) &&
                            !ValidatePendingFillApproach(new PendingFillMoatApproach(mapEpoch, (IntPtr)records,
                                1, 1, 950, 10, 10, reserved, false) { SearchScope = isolated }),
                            "unmarked fill contacts losing all directions are rejected at selection and validation");
                        var isolatedScope = new AttackCursorPairScope(mapEpoch, 1, 1, 10, 10, 1010, 17, 10, 1017,
                            CursorPairFallbackKind.UnitApproach);
                        Check(!TryFindFriendlyCompletedMoatRouteToAttackApproach(isolatedScope, out _, out _, out _) &&
                            !IsMovingAttackGroundTile(1016, pathRegionGrid[1016]),
                            "attack and pursuit reject unmarked contacts lacking movement directions");
                    }
                    finally
                    {
                        nativeMovementMasks[1016] = firstMask;
                        nativeMovementMasks[1018] = secondMask;
                    }
                    Check(!IsMovingAttackGroundTile(1016, 0) && !IsMovingAttackGroundTile(1016, pathRegionGrid[1010]),
                        "moving target supplement still requires the correct component");
                    foreach (uint blocked in new uint[] { CompletedMoatTileFlag, MovementBlockedLowTileFlagMask, CursorSpecialStructureTileFlagMask })
                    {
                        tileFlags[1016] = blocked;
                        Check(!IsMovingAttackGroundTile(1016, pathRegionGrid[1016]), "special terrain is not ordinary pursuit ground");
                    }
                }
                finally
                {
                    activeMoatWorkSelection = oldSelection;
                    tileFlags[1016] = left;
                    tileFlags[1018] = right;
                }
                var work=NewWork();
                Check(SelectMoatWorkTarget(work,(IntPtr)records,1,1,2)==950 && calls==1 && work.FillApproaches.ContainsKey(950),
                    "enemy work behind friendly moat selected by a single native pass");
                Check(records[MoatRecordArrayOffset+950*16+15]==20,"winner reserved exactly once");
                api.Occupants[1016]=2; api.Occupants[1018]=2;
                Check(SelectMoatWorkTarget(NewWork(),(IntPtr)records,1,1,2)==-1 && calls==2,"occupied approaches rejected before reservation");
                Check(records[MoatRecordArrayOffset+950*16+15]==20,"rejected selection never modifies reservation");
                api.Occupants.Clear();
                enemyTiles.Add(1013);
                Check(SelectMoatWorkTarget(NewWork(),(IntPtr)records,1,1,2)==-1,"next work cycle observes changed moat owner");
                enemyTiles.Remove(1013);
                Check(SelectMoatWorkTarget(NewWork(),(IntPtr)records,1,1,2)==950,"next work cycle discards previous negative result");
                // Height is local to the contact, independently of the worker's elevation.
                originalHasFillMoatApproach=(manager,source,tile,y)=>1;
                pathRegionGrid[1016]=1; nativeHeightLayer[1016]=24; nativeHeightLayer[1017]=24;
                api.Occupants[1018]=2;
                Check(SelectMoatWorkTarget(NewWork(),(IntPtr)records,1,1,2)==950,"contact-height rule does not compare against distant lower worker");
                nativeHeightLayer[1017]=0;
                Check(SelectMoatWorkTarget(NewWork(),(IntPtr)records,1,1,2)==-1,"excessive height rejects even a native-positive candidate");
            }
            finally
            {
                api.TileManager=previous; api.Occupants.Clear();
                enemyTiles.Clear(); tileFlags[1017]=0x8000;
                nativeHeightLayer[1016]=nativeHeightLayer[1017]=0; pathRegionGrid[1016]=2;
                NativeMemory.Free(records);
            }
        }

        private void CursorInvocationTests()
        {
            int* coordinates=(int*)NativeMemory.AllocZeroed(8);
            GameCursorManager* cursor=(GameCursorManager*)NativeMemory.AllocZeroed((nuint)sizeof(GameCursorManager));
            var player=GamePlayerManagerAPI.Instance;
            var units=GameUnitManagerAPI.Instance.Units;
            var savedPair=originalCursorTilePairReachability;
            cursorTargetX=coordinates; cursorTargetY=coordinates+1; *cursorTargetX=17; *cursorTargetY=10;
            player.Cursor=cursor; *(int*)nativeUnitManager=1025;
            EngineInterface.Selection=new[]{1,0}; units[1].r_UnitSelected=1;
            long nativeSelectionResult=0;
            int representativeScans=0;
            getRepresentativeSelectedUnit=(_,kind)=>{ representativeScans++; return EngineInterface.Selection.Length==0?0:EngineInterface.Selection[0]; };
            selectionCanDigMoat=_=>{
                for(int i=0;i<EngineInterface.Selection.Length;i+=2)
                    if(CanDigMoat(units+EngineInterface.Selection[i])) return 1;
                return 0;
            };
            int nativeCalls=0;
            originalCursorTilePairReachability=(_,target,start,cache)=>{ nativeCalls++; return 7; };
            int Hover(int pairTarget=1017)
            {
                pendingAttackCursorPair=null;
                long gate=ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager, nativeSelectionResult,0x8F325,1,-1);
                return gate==0?0:AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager,pairTarget,1010,1);
            }
            try
            {
                Check(Hover()==1 && nativeCalls==0,"complete selection -> scope -> pair -> native positive cursor branch without a ground detour");
                int scans=representativeScans;
                int executingId=1;
                int* savedExecutingId=nativeExecutingUnitId;
                nativeExecutingUnitId=&executingId;
                try
                {
                    Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,1,1)==1 &&
                        representativeScans==scans && pendingAttackCursorPair?.UnitId==1 && executingId==1025,
                        "ground hover reuses the representative and preserves the native scan's scratch result");
                    executingId=1;
                    EngineInterface.Selection=Array.Empty<int>();
                    Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,1,0)==0 &&
                        representativeScans==scans && pendingAttackCursorPair==null && executingId==1025,
                        "native zero representative preserves scratch without authorizing a fallback");
                }
                finally
                {
                    EngineInterface.Selection=new[]{1,0};
                    nativeExecutingUnitId=savedExecutingId;
                }
                int savedType=units[1].r_UnitChimp;
                bool savedManual=manualCommandsEnabled, savedTraversal=nativeTraversalDisabled;
                try
                {
                    foreach(int type in new[]{0x3D,0x28,0x29,22})
                    foreach(bool manual in new[]{false,true})
                    foreach(bool traversal in new[]{false,true})
                    {
                        units[1].r_UnitChimp=type;
                        manualCommandsEnabled=manual; nativeTraversalDisabled=!traversal;
                        // The permission value is supplied by the real native producer,
                        // not inferred from these fixture types or path reachability.
                        pendingAttackCursorPair=new AttackCursorPairScope(1,1,1,10,10,1010,17,10,1017,CursorPairFallbackKind.DirectTile);
                        int beforeCalls=nativeCalls;
                        Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,0,-1)==0 &&
                            pendingAttackCursorPair==null && nativeCalls==beforeCalls,
                            "native stationary/state/target veto cannot seed cursor or command feedback, with either provider setting");
                        foreach(long positive in new long[]{1,7,0x100000001L,-1})
                            Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,positive,0x8F325,0,-1)==positive &&
                                pendingAttackCursorPair==null,"original positive/full-width override remains authoritative even with R15D zero");
                    }
                }
                finally { units[1].r_UnitChimp=savedType; manualCommandsEnabled=savedManual; nativeTraversalDisabled=savedTraversal; }
                Check(Hover()==1,"allowed ground witness still repairs the route after rejected selections");
                foreach(int attackSite in new[]{0x8D724,0x8E2B8,0x8E550,0xB7161,0xB7321})
                    Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,attackSite,0,-1)==1,
                        "other call sites do not interpret R15D as a ground permission or forbid attacks");
                Check(GamePlayerManagerAPI.Instance.GetSelectedChimps()[0].UnitId==1,
                    "the selected-unit projection preserves the 1-based unit ID");
                foreach(int count in new[]{1,120,1000})
                {
                    int[] selected=new int[count*2]; for(int i=0;i<count;i++) selected[i*2]=i+1;
                    EngineInterface.Selection=selected;
                    for(int warm=0;warm<5;warm++) Hover();
                    long allocated=GC.GetAllocatedBytesForCurrentThread(), time=Stopwatch.GetTimestamp();
                    long runs=weightedMoatRoutePlanner.SearchRuns;
                    bool valid=true; for(int i=0;i<100;i++) valid &= Hover()==1;
                    double elapsed=(Stopwatch.GetTimestamp()-time)*1000.0/Stopwatch.Frequency;
                    allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;
                    Check(valid && runs==weightedMoatRoutePlanner.SearchRuns,"complete cursor chain never searches a route");
                    Check(allocated < 5000000,
                        "SelectedUnitInfo projection remains within the bounded cursor allocation budget");
                    Console.WriteLine($"CURSOR FULL CHAIN units={count} queries=100 ms={elapsed:F3} allocatedBytes={allocated} pathSearches=0");
                }
                EngineInterface.Selection=Array.Empty<int>();
                Check(!CaptureCursorSelection(1,out _,out _) && cursorSelectionAvailable,"empty selection differs from unavailable source");
                EngineInterface.Selection=new[]{1,0};
                tileFlags[1015]=CompletedMoatTileFlag;
                for(int x=16;x<=18;x++) pathRegionGrid[1000+x]=3;
                (*(int*)((byte*)nativePathManager+0x74))++; TileChanged(1015);
                Check(Hover()==1,"two friendly moat crossings remain reachable");
                units[1001]=new GameUnit { r_GlobalId=9001,r_AliveState=AliveState.IsAlive,r_ControllableForPlayerId=1,r_CurrentTilePositionX=17,r_CurrentTilePositionY=10 };
                cursor->r_HoverOverUnitId=1001;
                GameTileManagerAPI.Instance.Occupants[1017]=1001;
                Check(Hover()==1,"friendly occupied ground across a friendly moat remains reachable");
                enemyTiles.Add(1015); TileChanged(1015);
                Check(Hover()==0,"enemy moat blocks full cursor chain");
                cursor->r_HoverOverUnitId=0; GameTileManagerAPI.Instance.Occupants.Clear();
                enemyTiles.Remove(1015); tileFlags[1015]=0x8000;
                for(int x=16;x<=18;x++) pathRegionGrid[1000+x]=2;
                (*(int*)((byte*)nativePathManager+0x74))++; TileChanged(1015);
                foreach(uint flags in new uint[]{0x100,0x200,0x10000000})
                {
                    tileFlags[1017]=flags; nativeMovementMasks[1017]=0; TileChanged(1017);
                    Check(Hover()==1,"structure bits do not veto reachable directed endpoint");
                    units[1001]=new GameUnit { r_GlobalId=9001,r_AliveState=AliveState.IsAlive,r_ControllableForPlayerId=1,r_CurrentTilePositionX=17,r_CurrentTilePositionY=10 };
                    GameTileManagerAPI.Instance.Occupants[1017]=1001;
                    Check(Hover()==1,"friendly occupied structure retains movement cursor across moat");
                    cursor->r_HoverOverUnitId=1001;
                    Check(Hover()==1,"friendly structure sprite hover does not become an attack or veto movement reachability");
                    cursor->r_HoverOverUnitId=0; GameTileManagerAPI.Instance.Occupants.Clear();
                    Check(!ProbeCursorConnectivity(1,1017,1010,out var reverse) && !reverse.RouteFound && reverse.AttackProbeEvaluated,"incoming structure endpoint invents no reverse edge");
                    // G16 (user decision 11.12.2026): dry edges follow DA590/DCE60, the native direction
                    // byte alone; DAFD0's height correction applies to moat edges only. A height step
                    // with the native incoming bit is walkable, without it the endpoint stays blocked.
                    nativeHeightLayer[1017]=100; TileChanged(1017);
                    Check(Hover()==1,"dry structure step follows the native direction byte, not the moat-mode height");
                    nativeMovementMasks[1016]=0x40; TileChanged(1016);
                    Check(Hover()==0,"dry structure step without the native direction bit remains blocked");
                    nativeMovementMasks[1016]=0x44; TileChanged(1016);
                    nativeHeightLayer[1017]=0; TileChanged(1017);
                }
                GameBuilding* gate=(GameBuilding*)NativeMemory.AllocZeroed((nuint)sizeof(GameBuilding));
                GameBuildingManagerAPI.Instance.Building=gate;
                gate->r_OccupyTileGridSize=1;
                gate->r_OccupiedTileIdsArrayBegin=1017;
                int* portals=(int*)nativePathManager; int portal=0x81;
                nativeBuildingLayer[1017]=1; portals[0]=2;
                portals[portal+0x809]=1; portals[portal+0x80C]=1; portals[portal+0x80F]=1;
                portals[portal+0x882]=1; portals[portal+0x80A]=1;
                TileChanged(1017);
                Check(Hover()==0,"blocked portal prevents structure cursor connection");
                portals[portal+0x80A]=2; portals[portal+0x882]=2;
                Check(Hover()==0,"foreign portal prevents structure cursor connection");
                portals[portal+0x882]=1;
                Check(Hover()==1,"owned allowed portal restores structure cursor connection");
                nativeBuildingLayer[1017]=0; portals[0]=0; portals[portal+0x80C]=0;
                TileChanged(1017); GameBuildingManagerAPI.Instance.Building=null; NativeMemory.Free(gate);
                tileFlags[1017]=0x8000; nativeMovementMasks[1017]=0x44; TileChanged(1017);
                units[1001]=new GameUnit { r_GlobalId=9001,r_AliveState=AliveState.IsAlive,r_ControllableForPlayerId=2,r_CurrentTilePositionX=17,r_CurrentTilePositionY=10 };
                cursor->r_HoverOverUnitId=1001; GameTileManagerAPI.Instance.Occupants[1017]=1001;
                // The sprite lies over 1018; Vanilla passes the physical target tile 1017.
                *cursorTargetX=18;
                movementTargetAvailability[10*800+17]=0;
                Check(Hover()==1,"unit attack uses physical target region despite sprite offset and occupied target");
                ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager, nativeSelectionResult,0x8F325,1,-1);
                var bound=pendingAttackCursorPair;
                units[1001].r_GlobalId++;
                Check(!TryProbeUnitApproachCursorRoute(bound,out _,out _,out _),"reused attack target ID rejected");
                units[1001].r_GlobalId--;
                units[1001].r_CurrentTilePositionX=18;
                Check(!TryProbeUnitApproachCursorRoute(bound,out _,out _,out _),"moved attack target invalidates bound endpoint");
                units[1001].r_CurrentTilePositionX=17; units[1001].r_ControllableForPlayerId=1;
                Check(!TryProbeUnitApproachCursorRoute(bound,out _,out _,out _),"friendly target not an attack");
                units[1001].r_ControllableForPlayerId=2; units[1001].r_AliveState=AliveState.Dead;
                Check(!TryProbeUnitApproachCursorRoute(bound,out _,out _,out _),"dead target not an attack");
                cursor->r_HoverOverUnitId=0; GameTileManagerAPI.Instance.Occupants.Clear();
                movementTargetAvailability[10*800+17]=1; *cursorTargetX=17;
                units[2].Digger=false; EngineInterface.Selection=new[]{2,0,1,0};
                Check(Hover()==1,"mixed selection resolves an eligible digger without granting a moat capability to others");
                EngineInterface.Selection=new[]{2,0}; nativeSelectionResult=1;
                Check(Hover()==7 && nativeCalls==1,"native special selection without diggers retains original pair behavior");
                foreach(long result in new long[]{1,7,0x100000001L,-1})
                {
                    Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,result,0x8F325,1,-1)==result && pendingAttackCursorPair==null,
                        "SE positive/nonzero result is unchanged, including full-width value");
                }
                Check(ObserveCursorTilePairFallbackSelection(IntPtr.Zero,0,0x8F325,1,-1)==0,"invalid selection does not gain access");
                // Non-digger ladder climbers (Fixes-Mod Portable Shield) without the member rule: only the slotless
                // ladder ground witness may lift a Vanilla rejection; without its witness E2CA0 stays native.
                {
                    bool savedManualLadder=manualCommandsEnabled;
                    try
                    {
                        manualCommandsEnabled=false; nativeSelectionResult=0; EngineInterface.Selection=new[]{2,0};
                        ladderGroundOnlyWitness=_=>false; int queries=ladderGroundOnlyQueries;
                        Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,1,-1)==0 &&
                            pendingAttackCursorPair==null && ladderGroundOnlyQueries==queries+1,
                            "a non-digger selection without a ladder route keeps the Vanilla rejection and an unbound E2CA0");
                        ladderGroundOnlyWitness=_=>true;
                        Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,1,-1)==1 &&
                            pendingAttackCursorPair?.LadderGroundOnly==true && pendingAttackCursorPair.HasCompletedGroupWitness,
                            "a non-digger ladder route offers Move through the ladder ground witness alone");
                        queries=ladderGroundOnlyQueries;
                        EngineInterface.Selection=new[]{2,0,1,0};
                        ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,1,-1);
                        manualCommandsEnabled=true; EngineInterface.Selection=new[]{2,0};
                        ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager,0,0x8F325,1,-1);
                        Check(ladderGroundOnlyQueries==queries,"a digger selection or the member rule keeps its own witness");
                    }
                    finally { manualCommandsEnabled=savedManualLadder; ladderGroundOnlyWitness=null; pendingAttackCursorPair=null; EngineInterface.Selection=new[]{2,0}; }
                }
                VerifyKeepMoveCursor(cursor, units);
            }
            finally
            {
                units[2].Digger=true; units[1].r_UnitSelected=0;
                EngineInterface.Selection=new[]{1,0}; player.Cursor=null;
                cursorTargetX=cursorTargetY=null; pendingAttackCursorPair=null;
                originalCursorTilePairReachability=savedPair;
                NativeMemory.Free(coordinates); NativeMemory.Free(cursor);
            }
        }

        private void VerifyKeepMoveCursor(GameCursorManager* cursor, GameUnit* units)
        {
            const int roof = 1018, doorway = 1017, start = 1010;
            var buildings = GameBuildingManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            GameBuilding keep = new GameBuilding { r_GlobalId = 100, r_AliveState = AliveState.IsAlive,
                r_PlayerIdOwner = 2, r_BuildingType = eStructs.STRUCT_KEEP_TWO };
            byte original = movementTargetAvailability[10 * 800 + 18];
            ushort* originalLayer = tiles.Buildings;
            ushort originalBuilding = nativeBuildingLayer[roof];
            uint originalRoofFlags = tileFlags[roof];
            bool originalFirstDigger = units[1].Digger, originalSecondDigger = units[2].Digger;
            int currentType = units[1].r_UnitChimp;
            buildings.Building = &keep;
            tiles.Buildings = nativeBuildingLayer;
            tiles.Buildings[roof] = 1;
            tileFlags[roof] |= CursorSpecialStructureTileFlagMask;
            players.KeepId = 1;
            players.KeepDoor = new UnmanagedVector2<int> { X = 17, Y = 10 };
            movementTargetAvailability[10 * 800 + 18] = 0;
            cursor->r_HoverOverBuildingId = 1;
            cursor->r_HoverOverBuildingTileId = roof;
            cursor->r_MouseTileId = roof;
            EngineInterface.Selection = new[] { 1, 0 };

            void AimAtRoof()
            {
                cursor->r_MouseTileId2 = roof;
                cursor->r_MouseTileX = 18;
                cursor->r_MouseTileY = 10;
                cursor->r_HoveringOverWall = 1;
                *cursorTargetX = 18;
            }

            try
            {
                Check(IsKeepMoveSurface(roof) && !IsKeepMoveSurface(doorway),
                    "the native structure layer distinguishes the actual elevated Keep from unrelated ground");
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    AimAtRoof();
                    Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager, 0, 0x8F325, 1, 1) == 1 &&
                        pendingAttackCursorPair?.TargetTileId == doorway && cursor->r_MouseTileId2 == roof,
                        "Keep hover arms the reachable doorway and retains the native clicked tile before the pair call");
                    Check(AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager, roof, start, 1) == 1 &&
                        cursor->r_MouseTileId2 == doorway && cursor->r_MouseTileX == 17 && cursor->r_MouseTileY == 10 &&
                        cursor->r_HoveringOverWall == 0 && cursor->r_HoverOverBuildingId == 1 && cursor->r_MouseTileId == roof,
                        "the matched pair publishes doorway command coordinates while retaining the original Keep hover");
                }

                AimAtRoof();
                units[1].Digger = false;
                Check(!TryPrepareKeepMoveCursor((IntPtr)nativeUnitManager, 1, out _),
                    "the same Keep doorway is unavailable to a group that cannot cross its friendly moat");
                units[2].Digger = true;
                EngineInterface.Selection = new[] { 1, 0, 2, 0 };
                Check(TryPrepareKeepMoveCursor((IntPtr)nativeUnitManager, 1, out var wetWitness) &&
                    wetWitness.UnitId == 2 && wetWitness.TargetTileId == doorway,
                    "a selected second unit can witness the wet Keep doorway independently of the representative");

                const int wall = 1015;
                uint originalWallFlags = tileFlags[wall];
                byte originalWallHeight = nativeHeightLayer[wall], originalWallMask = nativeMovementMasks[wall];
                try
                {
                    // This fixture has a single corridor. A high wall without exits
                    // between the moat and door removes its only wet approach.
                    tileFlags[wall] |= (uint)TilePropertyFlag.IsWall;
                    nativeHeightLayer[wall] = 100;
                    nativeMovementMasks[wall] = 0;
                    TileChanged(wall);
                    Check(!TryPrepareKeepMoveCursor((IntPtr)nativeUnitManager, 1, out _),
                        "moat eligibility cannot witness a Keep approach through an inaccessible wall");
                }
                finally
                {
                    tileFlags[wall] = originalWallFlags;
                    nativeHeightLayer[wall] = originalWallHeight;
                    nativeMovementMasks[wall] = originalWallMask;
                    TileChanged(wall);
                }
                units[1].Digger = originalFirstDigger;
                units[2].Digger = originalSecondDigger;
                EngineInterface.Selection = new[] { 1, 0 };

                AimAtRoof();
                Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager, 0, 0x8F325, 1, 1) == 1,
                    "the Keep door was qualified before identity replacement");
                keep.r_GlobalId++;
                Check(AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager, roof, start, 1) == 7 &&
                    cursor->r_MouseTileId2 == roof, "a reused Keep ID cannot publish the old movement target");

                AimAtRoof();
                Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager, 0, 0x8F325, 0, 1) == 0 &&
                    pendingAttackCursorPair == null, "native Keep target veto keeps the movement witness unarmed");
                units[1].r_UnitChimp = eChimps.CHIMP_TYPE_LORD;
                Check(!TryPrepareKeepMoveCursor((IntPtr)nativeUnitManager, 1, out _),
                    "Keep movement fallback preserves the native Lord interaction");
                units[1].r_UnitChimp = currentType;

                Check(RouteTileRules.TryRegister("tests.pathfinding", "keep-cursor-forbidden-door", out var rules, out _),
                    "register forbidden Keep doorway");
                try
                {
                    rules.Set(17, 10, RouteTileEffect.Forbidden, players: 1U << 1);
                    Check(!TryPrepareKeepMoveCursor((IntPtr)nativeUnitManager, 1, out _),
                        "the Keep doorway cannot bypass a forbidden movement destination");
                    rules.Clear(17, 10);
                    rules.Set(18, 10, RouteTileEffect.Forbidden, players: 1U << 1);
                    AimAtRoof();
                    Check(ObserveCursorTilePairFallbackSelection((IntPtr)nativeUnitManager, 1, 0x8F325, 1, 1) ==
                        ForbiddenGroundCursorResult && pendingAttackCursorPair == null && cursor->r_MouseTileId2 == roof,
                        "a positive native selection cannot evade a forbidden hovered Keep target through its doorway");
                }
                finally { rules.ClearAll(); }

                keep.r_BuildingType = eStructs.STRUCT_TOWER2;
                movementTargetAvailability[10 * 800 + 18] = 1;
                AimAtRoof();
                priorityFortificationWitness = new AttackCursorPairScope(mapEpoch, 1, 1, 10, 10, start,
                    18, 10, roof, CursorPairFallbackKind.DirectTile, 1, keep.r_GlobalId, keep.r_PlayerIdOwner, keep.r_BuildingType)
                {
                    QualifiedTick = CaptureCurrentGameTick(), QualifiedPlacementRevision = placementRevision,
                    HasCompletedGroupWitness = true
                };
                Check(TryReadFortificationRoof(roof, 1, out _), "tower roof is a valid fortification target");
                AttackCursorPairScope preferredMove;
                Check(TryConsumeFortificationMove(out preferredMove) &&
                    preferredMove.TargetTileId == roof && !TryConsumeFortificationMove(out _),
                    "a matching reachable tower roof gets one movement witness, bound to the exact tile");
                priorityFortificationWitness = preferredMove;
                keep.r_GlobalId++;
                Check(!TryConsumeFortificationMove(out _), "tower roof witness expires when the building slot is reused");
            }
            finally
            {
                movementTargetAvailability[10 * 800 + 18] = original;
                tiles.Buildings[roof] = originalBuilding;
                tileFlags[roof] = originalRoofFlags;
                tiles.Buildings = originalLayer;
                buildings.Building = null;
                players.KeepId = 0;
                players.KeepDoor = default;
                units[1].r_UnitChimp = currentType;
                units[1].Digger = originalFirstDigger;
                units[2].Digger = originalSecondDigger;
                EngineInterface.Selection = new[] { 1, 0 };
                *cursorTargetX = 17;
                *cursor = default;
            }
        }

        // The table-based full build (BuildCursorTopology) gives exactly the per-tile path's boundary
        // records (keys, edge order) and graph edge counts, here with regions, a friendly moat, a
        // building, a special structure tile and map-edge tiles; a seeded change of one input
        // (gate flag) must show up as a difference, so the comparison is not vacuous.
        private void CursorTopologyBuildEquivalence()
        {
            var savedFlags = new Dictionary<int, uint>(); var savedRegions = new Dictionary<int, ushort>(); var savedMasks = new Dictionary<int, byte>();
            void Flag(int tile, uint value) { if (!savedFlags.ContainsKey(tile)) savedFlags[tile] = tileFlags[tile]; tileFlags[tile] = value; }
            void Region(int tile, ushort value) { if (!savedRegions.ContainsKey(tile)) savedRegions[tile] = pathRegionGrid[tile]; pathRegionGrid[tile] = value; }
            void Mask(int tile, byte value) { if (!savedMasks.ContainsKey(tile)) savedMasks[tile] = nativeMovementMasks[tile]; nativeMovementMasks[tile] = value; }
            for (int x = 20; x <= 26; x++) { Flag(1000 + x, 0x8000); Region(1000 + x, (ushort)(x < 23 ? 3 : 4)); Mask(1000 + x, 0x44); }
            Flag(1024, CursorSpecialStructureTileFlagMask & 0x100);
            Flag(0, 0x8000); Region(0, 5);
            CursorTopology Build(bool fast)
            {
                cursorTopologies.Remove(1);
                CursorTopology t = EnsureCursorTopology(1, false);
                if (fast) BuildCursorTopology(t, 1); else for (int tile = 0; tile < NativeTileCount; tile++) UpdateCursorBoundary(t, 1, tile);
                t.Ready = true;
                return t;
            }
            bool SameRecords(Dictionary<int, long[]> a, Dictionary<int, long[]> b) =>
                a.Count == b.Count && a.All(e => b.TryGetValue(e.Key, out long[] o) && o.SequenceEqual(e.Value));
            bool SameGraph(CursorRegionGraph a, CursorRegionGraph b) =>
                a.reverse.Count == b.reverse.Count && a.reverse.All(e => b.reverse.TryGetValue(e.Key, out var o) &&
                    o.Count == e.Value.Count && e.Value.All(v => o.TryGetValue(v.Key, out int c) && c == v.Value));
            bool Same(CursorTopology a, CursorTopology b) => SameRecords(a.Boundaries, b.Boundaries) && SameGraph(a.Graph, b.Graph);
            try
            {
                CursorTopology slow = Build(false), fast = Build(true);
                Check(slow.Boundaries.Count > 0, "equivalence fixture has cursor boundaries");
                Check(Same(slow, fast), "table-based cursor topology build equals the per-tile build");
                // A new region generation reuses the replaced topology's graphs: same objects, higher
                // revisions (MoatPlacement's graph/revision cache), same contents as a fresh build.
                CursorRegionGraph graph = fast.Graph; long revision = graph.Revision;
                int* generationField = (int*)((byte*)nativePathManager + 0x74); int savedGeneration = *generationField;
                (*generationField)++;
                try
                {
                    CursorTopology reused = EnsureCursorTopology(1);
                    Check(!ReferenceEquals(reused, fast) && ReferenceEquals(reused.Graph, graph) && graph.Revision > revision && Same(slow, reused),
                        "replaced cursor topology reuses its graphs with the per-tile build's contents");
                }
                finally { *generationField = savedGeneration; }
                Flag(1022, CursorSpecialStructureTileFlagMask & 0x100);
                Check(!Same(slow, Build(true)), "changed structure tile changes the table-based build");
            }
            finally
            {
                foreach (var e in savedFlags) tileFlags[e.Key] = e.Value;
                foreach (var e in savedRegions) pathRegionGrid[e.Key] = e.Value;
                foreach (var e in savedMasks) nativeMovementMasks[e.Key] = e.Value;
                cursorTopologies.Remove(1);
            }
        }

        // The one-pass member check (TribeFloodMembership.Check) against a direct transcription of
        // 0x124740 and 0x119F90 as disassembled (FBCB9319): random member bitsets, tribe kinds, group sizes
        // above the set bits, unit fields and signed stamps; plus a seeded mismatch, so the comparison bites.
        private void FloodMembershipExactTests()
        {
            const int units = 10000, tiles = 4096;
            byte* tribe = (byte*)NativeMemory.AllocZeroed(0x688); byte* unitRecords = (byte*)NativeMemory.AllocZeroed((nuint)(units * 0x490));
            short* stamps = (short*)NativeMemory.AllocZeroed(tiles * 2);
            int ReferenceUnit(int index)
            {
                if (*(short*)(tribe + 0x40) != 2) return 0;
                int count = *(short*)(tribe + 0x5C);
                if (index >= count || index < 0) return 0;
                int seen = 0;
                for (int word = 0; word < 0x271; word++)
                {
                    short value = ((short*)(tribe + 0x60))[word];
                    if (value == 0) continue;
                    for (int bit = 0; bit < 16; bit++)
                        if (((int)value >> bit & 1) != 0) { if (seen == index) return bit + word * 16; seen++; }
                }
                return 0;
            }
            int Reference(int stamp)
            {
                int count = *(short*)(tribe + 0x5C);
                for (int i = 0; i < count; i++)
                {
                    byte* unit = unitRecords + (long)ReferenceUnit(i) * 0x490;
                    if (*(short*)(unit + 0x6E4) == 2 && *(short*)(unit + 0x8F8) == 0 && stamps[*(int*)(unit + 0x72C)] != stamp) return 0;
                }
                return 1;
            }
            try
            {
                var random = new Random(4711); int failures = 0, positives = 0;
                for (int trial = 0; trial < 400; trial++)
                {
                    for (int i = 0; i < 0x688; i++) tribe[i] = 0;
                    *(short*)(tribe + 0x40) = (short)(trial % 7 == 0 ? 1 : 2);
                    int members = random.Next(0, 40);
                    for (int m = 0; m < members; m++) { int u = random.Next(0, units); ((short*)(tribe + 0x60))[u >> 4] |= (short)(1 << (u & 15)); }
                    *(short*)(tribe + 0x5C) = (short)(trial % 5 == 0 ? members + random.Next(0, 4) : trial % 11 == 0 ? -1 : members);
                    int stamp = random.Next(-3, 4);
                    for (int u = 0; u < units; u += 1 + random.Next(0, 3))
                    {
                        byte* unit = unitRecords + (long)u * 0x490;
                        *(short*)(unit + 0x6E4) = (short)(random.Next(0, 4) == 0 ? 1 : 2);
                        *(short*)(unit + 0x8F8) = (short)(random.Next(0, 6) == 0 ? 1 : 0);
                        *(int*)(unit + 0x72C) = random.Next(0, tiles);
                    }
                    for (int t = 0; t < tiles; t++) stamps[t] = (short)(random.Next(0, 3) == 0 ? stamp + 1 : stamp);
                    int expected = Reference(stamp), actual = TribeFloodMembership.Check(tribe, unitRecords, stamps, stamp);
                    if (expected != actual) failures++;
                    if (expected == 1) positives++;
                }
                Check(failures == 0, $"one-pass flood member check differs from 0x124740 in {failures} of 400 cases");
                Check(positives > 20 && positives < 380, $"flood member fixture lacks both outcomes (positives={positives})");
                // Seeded mismatch: an unstamped active member must fail both.
                for (int i = 0; i < 0x688; i++) tribe[i] = 0;
                *(short*)(tribe + 0x40) = 2; *(short*)(tribe + 0x5C) = 1; ((short*)(tribe + 0x60))[3] = 1 << 5;
                byte* member = unitRecords + (long)(3 * 16 + 5) * 0x490;
                *(short*)(member + 0x6E4) = 2; *(short*)(member + 0x8F8) = 0; *(int*)(member + 0x72C) = 9; stamps[9] = 0;
                Check(Reference(7) == 0 && TribeFloodMembership.Check(tribe, unitRecords, stamps, 7) == 0 && TribeFloodMembership.Check(tribe, unitRecords, stamps, 0) == 1,
                    "one-pass flood member check ignores the member's stamp");
                // Slotless-ladder variant: the same unstamped member counts as reached only outside the target component.
                ushort* regions = (ushort*)NativeMemory.AllocZeroed(tiles * 2);
                try
                {
                    regions[9] = 3;
                    Check(TribeFloodMembership.Check(tribe, unitRecords, stamps, 7, regions, tiles, 5) == 1 &&
                        TribeFloodMembership.Check(tribe, unitRecords, stamps, 7, regions, tiles, 3) == 0 &&
                        TribeFloodMembership.Check(tribe, unitRecords, stamps, 7, regions, 9, 5) == 0,
                        "slotless-ladder flood member check must admit only members outside the target component");
                }
                finally { NativeMemory.Free(regions); }
            }
            finally
            {
                NativeMemory.Free(tribe); NativeMemory.Free(unitRecords); NativeMemory.Free(stamps);
            }
        }

        // LadderFloodSlotBound: E1D30 (FBCB9319, 0xE1D30..0xE1E6E) transcribed from the disassembly, run as 11B520's
        // first member loop runs it (cursor +1 per call). Run 039: a 3 x 3 target island, spacing 2, seven members and
        // queue entries of an earlier search behind the tail. Without the bound the sixth member gets a stale tile
        // (counter-check); with it every call equals Vanilla's clean end of list (stale entries rejected).
        private void LadderFloodSlotBoundTests()
        {
            const int rows = 64, tiles = rows * rows, capacity = 64;
            byte* path = (byte*)NativeMemory.AllocZeroed((nuint)(LadderFloodSlotBound.RowOffset + capacity * 2));
            byte* tribes = (byte*)NativeMemory.AllocZeroed(0x20);
            int* rowLookup = (int*)NativeMemory.AllocZeroed(rows * 3 * 4);
            short* distance = (short*)NativeMemory.AllocZeroed(tiles * 2), stamps = (short*)NativeMemory.AllocZeroed(tiles * 2);
            int* queue = (int*)(path + LadderFloodSlotBound.QueueOffset); short* queueRows = (short*)(path + LadderFloodSlotBound.RowOffset);
            int* cursor = (int*)(tribes + LadderFloodSlotBound.CursorOffset);
            int* outX = (int*)(tribes + LadderFloodSlotBound.OutputXOffset), outY = (int*)(tribes + LadderFloodSlotBound.OutputYOffset);
            void Selector(int spacing, int tx, int ty)
            {
                int index = *cursor, firstStamp = stamps[queue[0]], chosen = 0;
                while (true)
                {
                    int t = queue[index], y = queueRows[index], x = t - rowLookup[y * 3];
                    short d = distance[t];
                    if (d > 0 && (Math.Abs(x - tx) + Math.Abs(y - ty)) % spacing == 0 && d < 4000) { chosen = index; break; }
                    index++;
                    if (index > 4000 || stamps[t] != firstStamp) { chosen = 0; break; }
                }
                *cursor = chosen; *outY = queueRows[chosen]; *outX = queue[chosen] - rowLookup[queueRows[chosen] * 3];
            }
            List<(int, int)> Run(bool bound, int members)
            {
                var slots = new List<(int, int)>();
                *cursor = 0;
                for (int m = 0; m < members && *cursor < 4000; m++)
                {
                    Selector(2, 30, 20);
                    if (bound) LadderFloodSlotBound.Apply(path, tribes, rowLookup, rows, out _);
                    (*cursor)++;
                    slots.Add((*outX, *outY));
                }
                return slots;
            }
            try
            {
                for (int y = 0; y < rows; y++) rowLookup[y * 3] = y * rows;
                int Tile(int x, int y) => y * rows + x;
                // Flood from the target (30,20), current stamp 9, BFS order of DA590 over the island.
                var island = new List<(int x, int y, short d)> { (30, 20, 1), (29, 20, 2), (31, 20, 2), (30, 19, 2), (30, 21, 2),
                    (29, 19, 3), (31, 19, 3), (29, 21, 3), (31, 21, 3) };
                for (int i = 0; i < island.Count; i++)
                {
                    int t = Tile(island[i].x, island[i].y);
                    queue[i] = t; queueRows[i] = (short)island[i].y; distance[t] = island[i].d; stamps[t] = 9;
                }
                *(int*)(path + LadderFloodSlotBound.TailOffset) = island.Count;
                Check(LadderFloodSlotBound.MatchesAnchor(path, rowLookup, rows, 30, 20) &&
                    !LadderFloodSlotBound.MatchesAnchor(path, rowLookup, rows, 31, 20) &&
                    !LadderFloodSlotBound.MatchesAnchor(path, rowLookup, rows, 30, 21),
                    "only the live flood whose seed is this move's target may be bounded");
                // Behind the tail: an earlier search near the members' start (stamp 4, even distance to the target).
                (int x, int y)[] stale = { (2, 12), (3, 12), (2, 13), (4, 12), (3, 13) };
                for (int i = 0; i < stale.Length; i++)
                {
                    int t = Tile(stale[i].x, stale[i].y);
                    queue[island.Count + i] = t; queueRows[island.Count + i] = (short)stale[i].y; distance[t] = (short)(5 + i); stamps[t] = 4;
                }
                List<(int, int)> unbounded = Run(false, 7), bounded = Run(true, 7);
                Check(unbounded[5] == (2, 12), $"counter-check: E1D30 alone must accept a stale entry behind the tail (got {unbounded[5]})");
                // Vanilla's clean end: the entry behind the tail is rejected with an old stamp.
                for (int i = 0; i < stale.Length; i++) distance[queue[island.Count + i]] = 0;
                List<(int, int)> clean = Run(false, 7);
                for (int i = 0; i < stale.Length; i++) distance[queue[island.Count + i]] = (short)(5 + i);
                Check(bounded.SequenceEqual(clean), "bounded selector must equal E1D30's clean end of list: " +
                    string.Join(" ", bounded) + " vs " + string.Join(" ", clean));
                Check(bounded[5] == (30, 20) && bounded[6] == (29, 19) && bounded.Take(5).SequenceEqual(unbounded.Take(5)),
                    "bound must leave the island slots and give the target, then restart at index 1: " + string.Join(" ", bounded));
                // Inside the flood, an unflooded tail (0) and an invalid entry-0 row leave E1D30's result unchanged.
                *cursor = 3; *outX = 7; *outY = 8;
                Check(!LadderFloodSlotBound.Apply(path, tribes, rowLookup, rows, out bool invalid) && !invalid && *cursor == 3 && *outX == 7 && *outY == 8,
                    "an index inside the flood is Vanilla's result");
                *(int*)(path + LadderFloodSlotBound.TailOffset) = 0; *cursor = 12;
                Check(!LadderFloodSlotBound.Apply(path, tribes, rowLookup, rows, out invalid) && !invalid && *cursor == 12, "a wrapped tail (0) is left alone");
                *(int*)(path + LadderFloodSlotBound.TailOffset) = island.Count; short savedRow = queueRows[0]; queueRows[0] = rows;
                Check(!LadderFloodSlotBound.Apply(path, tribes, rowLookup, rows, out invalid) && invalid && *cursor == 12, "an off-map entry 0 is reported, not written");
                queueRows[0] = savedRow;
                int currentTile = queue[1], staleTile = queue[island.Count];
                Check(LadderFloodSlotBound.IsCurrentAssassinSlot(path, stamps, tiles, island.Count, 1, currentTile, 9),
                    "Assassin selector keeps a result from the live flood");
                Check(!LadderFloodSlotBound.IsCurrentAssassinSlot(path, stamps, tiles, island.Count, island.Count, staleTile, 9) &&
                    !LadderFloodSlotBound.IsCurrentAssassinSlot(path, stamps, tiles, island.Count, 1, staleTile, 9) &&
                    !LadderFloodSlotBound.IsCurrentAssassinSlot(path, stamps, tiles, island.Count, 1, currentTile, 4),
                    "Assassin selector rejects old queue entries, mismatched tiles and old generations");
                byte* unit = stackalloc byte[0x93C];
                *(short*)(unit + 0x6E4) = 2;
                *(short*)(unit + 0x8F8) = 0;
                *(short*)(unit + 0x932) = 31;
                *(int*)(unit + 0x72C) = currentTile;
                LadderFloodSlotBound.WriteMemberDistance(unit, stamps, distance, tiles, 9);
                Check(*(short*)(unit + 0x93A) == distance[currentTile], "reached member keeps Vanilla's flood distance");
                *(int*)(unit + 0x72C) = staleTile;
                foreach (short priorDistance in new short[] { 5, 800 })
                {
                    distance[staleTile] = priorDistance;
                    LadderFloodSlotBound.WriteMemberDistance(unit, stamps, distance, tiles, 9);
                    Check(*(short*)(unit + 0x93A) == 31, "unstamped member uses the native cap source irrespective of local history");
                }
                *(short*)(unit + 0x8F8) = 1;
                *(short*)(unit + 0x93A) = 42;
                LadderFloodSlotBound.WriteMemberDistance(unit, stamps, distance, tiles, 9);
                Check(*(short*)(unit + 0x93A) == 42, "native exclusion keeps the previous distance word");
                // The audited bodies match the installed DLL (the runtime gate reads the unmodified image the same way).
                using (var native = File.OpenRead(@"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll"))
                using (var pe = new System.Reflection.PortableExecutable.PEReader(native))
                {
                    byte[] image = new byte[LadderFloodSlotBound.GroupMoveRva + LadderFloodSlotBound.GroupMoveLength];
                    foreach (var (rva, length) in new[] { (LadderFloodSlotBound.SelectorRva, LadderFloodSlotBound.SelectorLength),
                        (LadderFloodSlotBound.GroundFloodRva, LadderFloodSlotBound.GroundFloodLength), (LadderFloodSlotBound.MoatFloodRva, LadderFloodSlotBound.MoatFloodLength),
                        (LadderFloodSlotBound.GroupMoveRva, LadderFloodSlotBound.GroupMoveLength) })
                        pe.GetSectionData(rva).GetContent(0, length).CopyTo(image, rva);
                    Check(LadderFloodSlotBound.ContractMatches(image), "LadderFloodSlotBound bodies match the installed CrusaderDE.dll");
                    image[LadderFloodSlotBound.SelectorRva + 0x10] ^= 1;
                    Check(!LadderFloodSlotBound.ContractMatches(image), "a changed E1D30 byte fails the contract");
                }
            }
            finally
            {
                NativeMemory.Free(path); NativeMemory.Free(tribes); NativeMemory.Free(rowLookup); NativeMemory.Free(distance); NativeMemory.Free(stamps);
            }
        }

        private void CursorAdapterTests()
        {
            cursorTopologies.Clear(); enemyTiles.Clear();
            for (int x=10;x<=18;x++) { tileFlags[1000+x]=0x8000; pathRegionGrid[1000+x]=(ushort)(x<13?1:2); }
            tileFlags[1013]=CompletedMoatTileFlag;
            nativeHeightLayer[1013]=0;
            for(int x=10;x<=18;x++) nativeMovementMasks[1000+x]=0x44;
            long lazyBuilds=cursorTopologyBuilds;
            Check(ProbeCursorConnectivity(1,1010,1011,out _) && cursorTopologyBuilds==lazyBuilds,
                "ordinary same-region hover needs no topology build");
            pathRegionGrid[1010]=pathRegionGrid[1011]=50000;
            Check(ProbeCursorConnectivity(1,1010,1011,out _) && cursorTopologyBuilds==lazyBuilds,
                "unsigned high same-region IDs remain a cheap Vanilla-positive result");
            pathRegionGrid[1010]=pathRegionGrid[1011]=1;
            Check(ProbeCursorConnectivity(1,1010,1017,out var route) && route.RouteFound && route.ReachedWithMoat,
                "production cursor topology joins regions through friendly moat");
            long builds=cursorTopologyBuilds, pathRuns=weightedMoatRoutePlanner.SearchRuns;

            pathRuns=weightedMoatRoutePlanner.SearchRuns;
            Check(ProbeCursorConnectivity(1,1013,1017,out route) && route.RouteFound,"cursor start on moat has its own node");
            enemyTiles.Add(1013); TileChanged(1013);
            // Fast's cursor answer returns RouteFound itself; AttackProbeEvaluated marks a decided (not pending) answer.
            Check(!ProbeCursorConnectivity(1,1010,1017,out route) && !route.RouteFound && route.AttackProbeEvaluated,"owner change removes cached positive connection");
            enemyTiles.Clear(); TileChanged(1013);
            Check(ProbeCursorConnectivity(1,1010,1017,out route) && route.RouteFound,"owner change removes cached negative connection");
            Check(cursorTopologyBuilds==builds,"local changes do not rebuild the full map");
            Check(weightedMoatRoutePlanner.SearchRuns==pathRuns,"cursor creates no route searches");
            CursorTopologyBuildEquivalence();
            FloodMembershipExactTests();
            LadderFloodSlotBoundTests();

            int nativePairs = 0;
            originalCursorTilePairReachability = (manager,target,start,cache) => { nativePairs++; return 7; };
            EngineInterface.Selection = new[]{1,0};
            AttackCursorPairScope DirectScope() => new AttackCursorPairScope(mapEpoch,1,1,10,10,1010,17,10,1017,CursorPairFallbackKind.DirectTile);
            GameUnit* candidates = GameUnitManagerAPI.Instance.Units;
            GameUnit movingCandidate = candidates[4];
            candidates[1].r_ControllableForPlayerId = 2;
            candidates[2].r_AliveState = AliveState.Dead;
            candidates[3].r_IsKilledByProjectile = 1;
            candidates[4].r_CurrentTilePositionX = 2;
            candidates[4].r_NextTilePositionX2 = 12;
            candidates[4].r_NextTilePositionY2 = 10;
            candidates[4].r_MovementSubstep = 7;
            AttackCursorPairScope traversalWitness = null;
            Check(TryQualifySelectedGroupCursorRouteTraversal(DirectScope(), new[] { 1, 2, 3, 4 }, "live-controlled",
                ref traversalWitness, out var traversalGroup) && traversalWitness?.UnitId == 4 && traversalGroup.SelectedUnits == 1 &&
                traversalWitness.StartTileId == 1012,
                "traversal cursor skips foreign, dead and dying members and tests the remaining member's Next2 start");
            candidates[1].r_ControllableForPlayerId = 1;
            candidates[2].r_AliveState = AliveState.IsAlive;
            candidates[3].r_IsKilledByProjectile = 0;
            candidates[4] = movingCandidate;
            pendingAttackCursorPair = DirectScope();
            Check(AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager,1017,1010,1)==1 && nativePairs==0,
                "actual cursor adapter answers before native area search");
            enemyTiles.Add(1013); TileChanged(1013); pendingAttackCursorPair=DirectScope();
            Check(AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager,1017,1010,1)==0 && nativePairs==0,
                "negative cursor decision also avoids native area search");
            enemyTiles.Clear(); TileChanged(1013);
            Check(AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager,1017,1010,1)==7 && nativePairs==1,
                "unbound native consumer retains original result");
            activeAttackApproachDiagnostic=new object(); pendingAttackCursorPair=DirectScope();
            Check(AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager,1017,1010,1)==7 && nativePairs==2,
                "nested real attack consumer retains native contract");
            activeAttackApproachDiagnostic=null;
            GameBuilding building = new GameBuilding { r_GlobalId=42 };
            GameBuildingManagerAPI.Instance.Building=&building;
            GameUnit* first=GameUnitManagerAPI.Instance.Units+1;
            first->r_CurrentPositionTileId=1010;
            originalBuildingCursorReachability=(manager,id,unit)=>AllowAttackCursorTilePairThroughCompletedMoat(nativePathManager,1010,1017,0);
            Check(CallBuildingCursorWithRegions(IntPtr.Zero,1,1)==1 && nativePairs==2 && activeBuildingCursorConnectivity==null,
                "native building candidate uses reversed pair and restores scope");
            bool originalDigger = first->Digger;
            bool originalManualCommands = manualCommandsEnabled;
            try
            {
                // This fake B70C0 calls E2CA0 directly. Enable the manual building adapter
                // so a non-digger uses that bound pair, as in the actual mixed command path.
                manualCommandsEnabled = true;
                first->Digger = false;
                Check(CallBuildingCursorWithRegions(IntPtr.Zero,1,1)==0 && nativePairs==2,
                    "a friendly moat crossing alone cannot qualify a non-digger's building attack cursor");
                buildingCursorLadderProbe = (id, start, end) => id == 1 && start == 1010 && end == 1017;
                Check(CallBuildingCursorWithRegions(IntPtr.Zero,1,1)==1 && nativePairs==2,
                    "a ladder can qualify the exact native building approach when the fast field has no route");
                GameUnit actorBefore = *first;
                first->r_UnitChimp = eChimps.CHIMP_TYPE_MACEMAN;
                first->r_NextTilePositionX2 = 12;
                first->r_NextTilePositionY2 = 10;
                first->r_MovementSubstep = 7;
                buildingCursorLadderProbe = (id, start, end) => id == 1 && start == 1012 && end == 1017;
                Check(CallBuildingCursorWithRegions(IntPtr.Zero,1,1)==1 && nativePairs==2,
                    "the native cursor remains bound to Current while its exact approach starts at Next2");
                *first = actorBefore;
            }
            finally
            {
                buildingCursorLadderProbe = null;
                first->Digger = originalDigger;
                manualCommandsEnabled = originalManualCommands;
            }
            // Invalid IDs must not reach either API, including inside an outer scope.
            var cursorOriginal = originalBuildingCursorReachability;
            var outerCursor = new BuildingCursorConnectivityScope { UnitId=1, BuildingId=1, UnitGlobalId=first->r_GlobalId, BuildingGlobalId=42 };
            foreach (var outer in new BuildingCursorConnectivityScope[] { null, outerCursor })
            foreach (int invalid in new[] { -1, 0 })
            foreach (bool badUnit in new[] { false, true })
            {
                activeBuildingCursorConnectivity = outer;
                int unitCalls = GameUnitManagerAPI.Instance.LookupCalls;
                int buildingCalls = GameBuildingManagerAPI.Instance.LookupCalls;
                int calls = 0, expectedUnit = badUnit ? invalid : 1, expectedBuilding = badUnit ? 1 : invalid;
                originalBuildingCursorReachability = (manager,id,unit) => {
                    calls++;
                    Check(manager==new IntPtr(123) && id==expectedBuilding && unit==expectedUnit, "invalid cursor preserves original arguments");
                    Check(ReferenceEquals(activeBuildingCursorConnectivity,outer), "invalid cursor creates no additional scope");
                    return 37;
                };
                Check(CallBuildingCursorWithRegions(new IntPtr(123),expectedBuilding,expectedUnit)==37 && calls==1,
                    "invalid cursor calls original once and preserves its result");
                Check(GameUnitManagerAPI.Instance.LookupCalls==unitCalls && GameBuildingManagerAPI.Instance.LookupCalls==buildingCalls,
                    "nonpositive cursor IDs bypass both API lookups");
                Check(ReferenceEquals(activeBuildingCursorConnectivity,outer), "invalid cursor preserves outer scope");
            }
            activeBuildingCursorConnectivity = outerCursor;
            int validCursorCalls = 0;
            originalBuildingCursorReachability = (manager,id,unit) => {
                validCursorCalls++;
                Check(activeBuildingCursorConnectivity!=null && !ReferenceEquals(activeBuildingCursorConnectivity,outerCursor),
                    "valid nested cursor creates its own scope");
                return 41;
            };
            Check(CallBuildingCursorWithRegions(IntPtr.Zero,1,1)==41 && validCursorCalls==1 &&
                ReferenceEquals(activeBuildingCursorConnectivity,outerCursor), "valid cursor restores outer scope and result");
            originalBuildingCursorReachability = (manager,id,unit) => { throw new InvalidOperationException("cursor-fixture"); };
            bool cursorThrew = false;
            try { CallBuildingCursorWithRegions(IntPtr.Zero,1,1); }
            catch (InvalidOperationException ex) when (ex.Message=="cursor-fixture") { cursorThrew=true; }
            Check(cursorThrew && ReferenceEquals(activeBuildingCursorConnectivity,outerCursor), "throwing cursor restores outer scope");
            activeBuildingCursorConnectivity = null;
            originalBuildingCursorReachability = cursorOriginal;
            GameBuildingManagerAPI.Instance.Building=null;

            int* rows = GameTileManagerAPI.Instance.Rows;
            int oldRow = rows[11 * 3];
            rows[11 * 3] = 2000;
            byte* image = nativeHeightLayer - NativeHeightLayerRva;
            ((int*)(image + 0x2E8FD8))[1] = 2;
            int* ring = (int*)(image + BuildingAttackRingTableRvas[1]);
            ring[0] = -1; ring[1] = 1; // Diagonal to the footprint.
            ring[2] = 0; ring[3] = 1;  // Cardinal, but initially too high.
            int* neighbours = (int*)(image + 0x3123B0);
            neighbours[0] = 1; neighbours[3] = -1; neighbours[4] = -1; neighbours[7] = 1;
            building = new GameBuilding { r_GlobalId = 42, r_PlayerIdOwner = 2, r_OccupyTileGridSize = 1,
                r_TilePositionXBegin = 17, r_TilePositionYBegin = 10, r_TileIdBegin = 1017 };
            GameBuildingManagerAPI.Instance.Building = &building;
            ushort* oldBuildingLayer = GameTileManagerAPI.Instance.Buildings;
            GameTileManagerAPI.Instance.Buildings = nativeBuildingLayer;
            GameTileManagerAPI.Instance.Buildings[1017] = 1;
            tileFlags[2016] = tileFlags[2017] = TerrainLandMarker;
            movementTargetAvailability[11 * 800 + 16] = movementTargetAvailability[11 * 800 + 17] = 1;
            pathRegionGrid[2016] = pathRegionGrid[2017] = pathRegionGrid[1010];
            nativeHeightLayer[2017] = 16;
            var buildingScope = new AttackCursorPairScope(mapEpoch, 1, 1, 10, 10, 1010, 17, 10, 1017,
                CursorPairFallbackKind.BuildingApproach, 1, 42, 2, building.r_BuildingType, 1017);
            BuildingApproachCandidate[] approaches = null;
            Check(!TryProbeBuildingApproachCursorRoute(buildingScope, true, RouteSurfaceClass.Any, ref approaches, out _) &&
                approaches.Length == 0, "the group cursor cannot use a diagonal or a height-rejected building approach");
            nativeHeightLayer[2017] = 0;
            approaches = null;
            Check(TryProbeBuildingApproachCursorRoute(buildingScope, true, RouteSurfaceClass.Any, ref approaches, out var legalApproach) &&
                legalApproach.ReachedWithoutMoat && approaches.Length == 1 && approaches[0].ApproachTileId == 2017 &&
                approaches[0].FootprintTileId == 1017, "the group cursor uses the exact legal command pair in the same fixture");
            // test_hillgate: the gate and its accessible perimeter share the same
            // elevation. Both hill plateaus lack IsLand, unlike the low gate.
            byte oldMask = nativeMovementMasks[2017];
            byte oldDefault = nativeHeightLayer[NativeTileCount + 1017];
            tileFlags[2017] = 0;
            nativeMovementMasks[2017] = 0x10;
            foreach (byte elevation in new byte[] { 128, 130 })
            {
                building.r_HeightElevation = nativeHeightLayer[2017] = nativeHeightLayer[NativeTileCount + 1017] = elevation;
                approaches = null;
                Check(IsValidBuildingApproachPair(1, &building, 2017, 1017) &&
                    TryProbeBuildingApproachCursorRoute(buildingScope, true, RouteSurfaceClass.Any, ref approaches, out _) &&
                    approaches.Length == 1 && approaches[0].ApproachTileId == 2017 && approaches[0].FootprintTileId == 1017,
                    "reachable unflagged hillside accepts the native pair and supplies the same cursor alternative");
            }
            nativeHeightLayer[2017] -= 16;
            Check(CaptureManualBuildingAttackApproaches(1, &building).Length == 0, "hill contact retains the height cutoff");
            nativeHeightLayer[2017] += 16;
            nativeMovementMasks[2017] = 0;
            Check(!IsValidBuildingApproachPair(1, &building, 2017, 1017), "isolated unflagged ground is not an approach");
            nativeMovementMasks[2017] = 0x10;
            pathRegionGrid[2017] = 0;
            Check(!IsValidBuildingApproachPair(1, &building, 2017, 1017), "a direction without a path component is insufficient");
            pathRegionGrid[2017] = pathRegionGrid[1010];
            foreach (uint blocked in new uint[] { 0x100, 0x200, 0x10000000, CompletedMoatTileFlag, MovementBlockedLowTileFlagMask })
            {
                tileFlags[2017] = blocked;
                Check(!IsValidBuildingApproachPair(1, &building, 2017, 1017), "hill rule must not open blocked or special surfaces");
            }
            nativeMovementMasks[2017] = oldMask;
            nativeHeightLayer[NativeTileCount + 1017] = oldDefault;
            nativeHeightLayer[2017] = 0;
            GameBuildingManagerAPI.Instance.Building = null;
            GameTileManagerAPI.Instance.Buildings[1017] = 0;
            GameTileManagerAPI.Instance.Buildings = oldBuildingLayer;
            tileFlags[2016] = tileFlags[2017] = 0x100;
            movementTargetAvailability[11 * 800 + 16] = movementTargetAvailability[11 * 800 + 17] = 0;
            pathRegionGrid[2016] = pathRegionGrid[2017] = 0;
            rows[11 * 3] = oldRow;

            // Native first-phase portal filter: a blocked portal (Fast reads tile edges, not portal records).
            int* context=(int*)nativePathManager;
            context[0]=2; int index=0x81;
            context[index+0x809]=1; context[index+0x80A]=2;
            context[index+0x80F]=1; context[index+0x882]=1;
            context[index+0x816]=1; context[index+0x817]=2;
            context[index+0x80A]=1;
            Check(ProbeCursorConnectivity(1,1010,1017,out route) && !route.ReachedWithoutMoat && route.ReachedWithMoat,
                "blocked native portal does not erase the additional friendly connection");
            context[0]=0;

            CursorInvocationTests();
            foreach(int count in new[]{1,120,1000})
            {
                var ids=new int[count*2];
                for(int i=0;i<count;i++) ids[i*2]=i+1;
                EngineInterface.Selection=ids;
                Check(CaptureCursorSelection(1,out _,out var token),"production selection capture");
                // Warm the public selection projection and graph paths.
                for(int i=0;i<5;i++) { CaptureCursorSelection(1,out _,out _); ProbeCursorConnectivity(1,1010,1017,out _); }
                long allocated=GC.GetAllocatedBytesForCurrentThread();
                long nodes=cursorTopologies[1].Graph.ExpandedNodes;
                long before=Stopwatch.GetTimestamp();
                bool valid=true;
                for(int i=0;i<1000;i++)
                {
                    valid &= CaptureCursorSelection(1,out _,out var current) && current==token;
                    valid &= ProbeCursorConnectivity(1,1010,1017,out route) && route.RouteFound;
                }
                double ms=(Stopwatch.GetTimestamp()-before)*1000.0/Stopwatch.Frequency;
                allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;
                Check(valid && allocated < 30000000,
                    "unchanged cursor/selection stays within the bounded projection budget");
                Check(cursorTopologies[1].Graph.ExpandedNodes==nodes,"unchanged cursor reuses its regional closure");
                Console.WriteLine($"CURSOR PRODUCTION ADAPTER units={count} queries=1000 ms={ms:F3} allocatedBytes={allocated} newNodes=0 pathSearches=0");
                var direct=DirectScope();
                for(int warm=0;warm<4;warm++) TryQualifySelectedGroupCursorRoute(direct,out _,out _);
                long groupAllocated=GC.GetAllocatedBytesForCurrentThread();
                for(int hover=0;hover<100;hover++) TryQualifySelectedGroupCursorRoute(direct,out _,out _);
                groupAllocated=GC.GetAllocatedBytesForCurrentThread()-groupAllocated;
                Check(groupAllocated < 5000000,
                    "group cursor stays within the bounded projection budget");
                Console.WriteLine($"CURSOR GROUP ADAPTER units={count} queries=100 allocatedBytes={groupAllocated}");
                GameUnitManagerAPI.Instance.Units[1].r_GlobalId++;
                Check(CaptureCursorSelection(1,out _,out var replaced) && replaced!=token,"slot reuse invalidates cursor selection identity");
            }
        }
    }

    public static class CursorGraphTests
    {
        public static void Run()
        {
            int checks=0; var random=new Random(871);
            // Independent transitive closure on directed graphs, including parallel edges.
            for(int test=0;test<80;test++)
            {
                const int n=18; var graph=new CursorRegionGraph(n); var counts=new int[n,n];
                for(int change=0;change<60;change++)
                {
                    int a=random.Next(n), b=random.Next(n); if(a==b) continue;
                    int delta=counts[a,b]>0 && random.Next(2)==0 ? -1 : 1;
                    counts[a,b]+=delta; graph.ChangeEdge(a,b,delta);
                    var expected=new bool[n,n];
                    for(int i=0;i<n;i++) for(int j=0;j<n;j++) expected[i,j]=i==j||counts[i,j]>0;
                    for(int k=0;k<n;k++) for(int i=0;i<n;i++) for(int j=0;j<n;j++) expected[i,j]|=expected[i,k]&&expected[k,j];
                    for(int j=0;j<n;j++) for(int i=0;i<n;i++)
                    {
                        if(graph.CanReach(i,j)!=expected[i,j]) throw new Exception("Cursor directed/reference-count regression");
                        checks++;
                    }
                }
            }
            Console.WriteLine($"PASS: {checks} independent cursor connectivity comparisons after edge additions/removals.");
        }
    }
}
