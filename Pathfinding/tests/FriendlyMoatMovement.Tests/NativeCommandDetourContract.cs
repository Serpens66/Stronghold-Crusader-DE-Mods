using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.X64.Assembly;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class NativeCommandDetourContract
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Probe(IntPtr manager,int id);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void SelectGroup(IntPtr unitManager, int player, int tribe);
    private static readonly List<object> roots=new();
    internal static void Validate(string root)
    {
        string game=@"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";
        string extender=Path.Combine(game,"BepInEx/plugins/000shcdese");
        foreach(var assembly in new[]{typeof(NativeDetourBackend).Assembly,typeof(NativeDetour<>).Assembly,
            typeof(Assembler).Assembly,typeof(DetourRequest<>).Assembly})
        {
            string installed=Path.Combine(extender,Path.GetFileName(assembly.Location));
            if(!SHA256.HashData(File.ReadAllBytes(installed)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(assembly.Location))))
                throw new Exception("Test backend differs from installed assembly: "+assembly.FullName);
        }
        using var native=File.OpenRead(Path.Combine(game,"Stronghold Crusader Definitive Edition_Data/Plugins/x86_64/CrusaderDE.dll"));
        using var pe=new PEReader(native);
        VerifyManualGroupRecovery(pe,root);
        string table=File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Native/NativeDetourContracts.cs"));
        // Complete function entries used by the shared command transactions. The
        // mode helper additionally has an executable EAX/ZF test in its own fixture.
        int[] targets={0x18E1E0,0x1853F0,0x195E30,0xF4930,0xE32B0,0x124740,0x117BC0,
            0x196840,0xE7C40,0xE9FF0,0xE2CA0,0xE9D90,0xB70C0,0xDBC60,0xDA020,0x123090,
            0x69D60,0x6AF60,0x6C490,0xE1D30,0xE0970,0xE0AC0,0x119EE0,0x118E00,0x181890,0xF03C0,
            0x59210,0x61E70,0xDAA50,0x196100,0x12BF0,0x11C3A0,0xE49D0,0xC3E50,0xDE6A0,0x181E30,0x62F60};
        // No thread suspension, as in MoatModeFlagContract: RedBird's suspended-peer patch window
        // can deadlock on the process heap in this multi-threaded test process; the fixtures run
        // only on this thread and the published patch is identical (startup install path).
        var backend=new NativeDetourBackend(new NativeDetourOptions {
            AllowedSchemes=DetourScheme.Indirect,FollowJumps=false,SuspendThreadsDuringPatch=false });
        foreach(int rva in targets)
        {
            Match entry=Regex.Match(table,@"\{ 0x"+rva.ToString("X")+@", ""([0-9A-F]+)"" \}");
            if(!entry.Success)throw new Exception("Missing native prefix "+rva.ToString("X"));
            byte[] prefix=Convert.FromHexString(entry.Groups[1].Value);
            if(!pe.GetSectionData(rva).GetContent(0,prefix.Length).SequenceEqual(prefix))
                throw new Exception("Installed native prefix differs: "+rva.ToString("X"));
            var target=ExecutableFunction.Create(asm=>{asm.db(prefix);asm.nop();asm.ret();});
            Probe callback=(m,id)=>37;
            var request=new DetourRequest<Probe> { Name="shared command contract "+rva.ToString("X"),
                TargetAddress=target.Address,Callback=callback };
            var candidate=backend.CreateDetour(in request) as NativeDetour<Probe>;
            if(candidate==null || candidate.Scheme!=DetourScheme.Indirect ||
                candidate.DisplacedByteCount!=prefix.Length || candidate.TargetAddress!=target.Address ||
                candidate.TrampolineAddress==IntPtr.Zero || candidate.PointerSlot==IntPtr.Zero ||
                candidate.OriginalEntryPointAddress!=candidate.TrampolineAddress || candidate.IsInstalled)
                throw new Exception("NativeX64 prepublication contract "+rva.ToString("X"));
            roots.Add(target);roots.Add(callback);roots.Add(candidate);
            VerifyContinuation(candidate,target.Address+(uint)prefix.Length);
            candidate.Enable(); // The published fixture is kept until process exit.
            IntPtr start=target.EntryPoint;
            if(!candidate.IsInstalled || Marshal.ReadByte(start)!=0xFF || Marshal.ReadByte(start,1)!=0x25 ||
                IntPtr.Add(start,6+Marshal.ReadInt32(start,2))!=candidate.PointerSlot ||
                Marshal.ReadInt64(candidate.PointerSlot)!=candidate.HookEntryPointAddress.ToInt64() ||
                target.GetDelegate<Probe>()(IntPtr.Zero,1)!=37)
                throw new Exception("NativeX64 installed patch/slot/callback contract "+rva.ToString("X"));
        }
        Console.WriteLine($"PASS: {targets.Length} actual NativeX64 Indirect detours; displaced boundaries, trampoline continuations, slots and published callbacks.");
        VerifyMarchSelection(pe, root, backend);
    }

    private static void VerifyMarchSelection(PEReader pe, string root, NativeDetourBackend backend)
    {
        string source = File.ReadAllText(Path.Combine(root, "Pathfinding/src/TroopMovement/MarchSelection.cs"));
        var address = Regex.Match(source, @"MarchSelectionRva = 0x([0-9A-F]+)");
        var bytes = Regex.Match(source, @"MarchSelectionEntry\s*=\s*\{([^}]*)\}");
        if (!address.Success || !bytes.Success)
            throw new Exception("Missing march selection entry contract");
        int rva = Convert.ToInt32(address.Groups[1].Value, 16);
        byte[] prefix = Regex.Matches(bytes.Groups[1].Value, @"0x([0-9A-F]{2})")
            .Select(match => Convert.ToByte(match.Groups[1].Value, 16)).ToArray();
        if (prefix.Length != 10 || !pe.GetSectionData(rva).GetContent(0, prefix.Length).SequenceEqual(prefix))
            throw new Exception("Installed native march selection prefix differs");

        var target = ExecutableFunction.Create(asm => { asm.db(prefix); asm.ret(); });
        SelectGroup original = null!;
        int calls = 0;
        (IntPtr Manager, int Player, int Tribe) observed = default;
        SelectGroup callback = (manager, player, tribe) =>
        {
            original(manager, player, tribe);
            observed = (manager, player, tribe);
            calls++;
        };
        var request = new DetourRequest<SelectGroup>
        {
            Name = "march selection contract", TargetAddress = target.Address, Callback = callback
        };
        var candidate = backend.CreateDetour(in request) as NativeDetour<SelectGroup>;
        if (candidate == null || candidate.Scheme != DetourScheme.Indirect ||
            candidate.DisplacedByteCount != prefix.Length || candidate.IsInstalled)
            throw new Exception("March selection detour displaced span differs");
        original = candidate.Original;
        VerifyContinuation(candidate, target.Address + (uint)prefix.Length);
        roots.Add(target);
        roots.Add(callback);
        roots.Add(candidate);
        candidate.Enable();
        var expected = (Manager: new IntPtr(0x12345678), Player: 2, Tribe: 495);
        target.GetDelegate<SelectGroup>()(expected.Manager, expected.Player, expected.Tribe);
        if (observed != expected || calls != 1)
            throw new Exception("March selection lost a synchronized argument or called back twice");
        Console.WriteLine("PASS: actual NativeX64 march selection entry, three-argument callback and original trampoline.");
    }

    private static void VerifyManualGroupRecovery(PEReader pe,string root)
    {
        // This entire machine body is the audited 12-byte scratch-write contract,
        // not a fingerprint of our C# implementation. A changed DLL needs a new audit.
        var body=pe.GetSectionData(0xE2610).GetContent(0,1589).ToArray();
        if(Convert.ToHexString(SHA256.HashData(body))!="7F875ED003B5E0A047F394632F0F2F952D4364DCC9DD8C9A62D179441B39A0ED")
            throw new Exception("Native macro-region write closure requires re-audit");

        var common=pe.GetSectionData(0x118E00).GetContent(0,0x1F1).ToArray();
        if(Convert.ToHexString(SHA256.HashData(common))!="FE838B2718364376F36321E32940F4418AF6678151501D17A74E0F4B0E897A39")
            throw new Exception("Common-group permissions/order-write closure requires re-audit");
        var decoder=Decoder.Create(64,new ByteArrayCodeReader(common));decoder.IP=0x118E00;
        while(decoder.IP<0x118FF1){var i=decoder.Decode();if(i.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch &&
            i.NearBranchTarget>0x118F50 && i.NearBranchTarget<0x118F5E)throw new Exception("Incoming branch inside admission span");}

        // Preparation must precede queue and formation mutations. State behavior
        // and the actual generated member gate have separate executable tests.
        var syntax=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Pathfinding/src/UnitCommands/Native/PermanentCommandHooks.cs"))).GetRoot();
        var method=syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m=>m.Identifier.Text=="DispatchMoveEvent");
        string text=method.ToString();
        if(text.IndexOf("BeginManualGroupAdmission",StringComparison.Ordinal)>text.IndexOf("formationRuntime?",StringComparison.Ordinal) ||
            text.IndexOf("BeginManualGroupAdmission",StringComparison.Ordinal)>text.IndexOf("queueMoveEvent?",StringComparison.Ordinal))
            throw new Exception("Admission must precede original queue/formation mutation");
        Console.WriteLine("PASS: complete native region/common machine contracts and admission-before-mutation integration.");
    }
    private static void VerifyContinuation<T>(NativeDetour<T> hook,ulong expected) where T : Delegate
    {
        byte[] bytes=new byte[256];Marshal.Copy(hook.TrampolineAddress,bytes,0,bytes.Length);
        var decoder=Decoder.Create(64,new ByteArrayCodeReader(bytes));
        decoder.IP=(ulong)hook.TrampolineAddress.ToInt64();
        bool found=false;
        for(int index=0;index<32;index++)
        {
            var instruction=decoder.Decode();if(instruction.IsInvalid)break;
            if(instruction.Mnemonic!=Mnemonic.Jmp)continue;
            if(instruction.Op0Kind is OpKind.NearBranch64 or OpKind.NearBranch32)
                found=instruction.NearBranchTarget==expected;
            else if(instruction.IsIPRelativeMemoryOperand)
                found=(ulong)Marshal.ReadInt64(new IntPtr((long)instruction.IPRelativeMemoryAddress))==expected;
            break;
        }
        if(!found)throw new Exception("Trampoline does not resume at complete displaced boundary");
    }
}
