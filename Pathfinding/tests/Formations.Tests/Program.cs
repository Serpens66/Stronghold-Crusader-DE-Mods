using Pathfinding.UnitCommands;
using Pathfinding;
using Shared;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class Program
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate long CommonGroupProbeDelegate(
        IntPtr manager, int tribeId, short x, short y, short patrol, int newOrder);

    private static int assertions;

    private static int Main()
    {
        try
        {
            TestFormationCycleAndDensity();
            TestPacketSerialization();
            TestAutomaticWidths();
            TestNativeVanillaCandidateRules();
            TestDirectionQuantization();
            TestShapesAndDensity();
            TestRoleAssignment();
            TestDirectionAndDensityMatrix();
            TestRoleEdgeCases();
            TestCenterRoleAssignmentParity();
            TestEffectivePreviewKeys();
            TestReleaseStateModel();
            TestGroundMovePreviewEligibility();
            TestNativeTroopCommandModeContract();
            TestStatusTextAndDirectionVectors();
            TestPlanHash();
            TestMoveOrderMatching();
            TestPreviewMarkerNormalization();
            TestNativeDetourEntryContract();
            TestInstalledRedBirdMarkerSpan();
            TestMenuXamlContract();
            TestSelectionMigration();
            Console.WriteLine($"PASS: Formations ({assertions} assertions).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception);
            return 1;
        }
    }

    private static void TestPacketSerialization()
    {
        Check(Activator.CreateInstance(typeof(FormationOrderPacketFormatter)) != null,
            "attribute formatter has a public reflection constructor");
        var packet = new FormationOrderPacket {
            ProtocolVersion = 16, GroupGlobalId = uint.MaxValue, OperationId = 42, TribeId = 4499,
            TargetX = 399, TargetY = 398, IsNewOrder = 1, MoveType = -255,
            Formation = (byte)FormationKind.Wedge, Density = 4,
            PlacementMode = (byte)RangedPlacementMode.Rear, DirectionSector = 7,
            AspectWidth = 4, AspectDepth = 3, UnitCount = 4000, SelectionHash = 0xDEADBEEF12345678
        };
        byte[] wire = MessagePack.MessagePackSerializer.Serialize(packet);
        FormationOrderPacket restored = MessagePack.MessagePackSerializer.Deserialize<FormationOrderPacket>(wire);
        Check(wire.Length + sizeof(short) <= 1200 &&
            restored.ProtocolVersion == packet.ProtocolVersion && restored.OperationId == packet.OperationId &&
            restored.TribeId == packet.TribeId && restored.TargetX == packet.TargetX && restored.TargetY == packet.TargetY &&
            restored.IsNewOrder == packet.IsNewOrder && restored.MoveType == packet.MoveType &&
            restored.Formation == packet.Formation && restored.Density == packet.Density &&
            restored.PlacementMode == packet.PlacementMode && restored.DirectionSector == packet.DirectionSector &&
            restored.AspectWidth == packet.AspectWidth && restored.AspectDepth == packet.AspectDepth && restored.UnitCount == packet.UnitCount && restored.SelectionHash == packet.SelectionHash,
            "all selection and order fields round-trip using the installed MessagePack resolver");
        Check(restored.GroupGlobalId == uint.MaxValue && restored.Slots == null, "compact group identity lost");
        packet.UnitCount = 120;
        packet.BlockCount = 1;
        packet.Slots = new byte[120 * 9];
        for (int i = 0; i < 120; i++) packet.WriteRow(i, i + 1, uint.MaxValue, 200000 + i);
        byte[] full = MessagePack.MessagePackSerializer.Serialize(packet);
        restored = MessagePack.MessagePackSerializer.Deserialize<FormationOrderPacket>(full);
        Check(full.Length + sizeof(short) <= 1200 && restored.Id(119) == 120 &&
            restored.Global(119) == uint.MaxValue && restored.Tile(119) == 200119, "full V16 block");
        packet.UnitCount = 267;
        packet.BlockCount = 3;
        packet.Slots = new byte[267 * 9];
        for (int i = 0; i < 267; i++)
            packet.WriteRow(i, 2 * i + 1, i == 5 ? uint.MaxValue : (uint)(i + 12345),
                i == 127 ? FormationOrderPacket.Excluded : 200000 + i % 17 + 800 * (i / 17));
        byte[] large = MessagePack.MessagePackSerializer.Serialize(packet);
        restored = MessagePack.MessagePackSerializer.Deserialize<FormationOrderPacket>(large);
        Check(large.Length + 2 <= 1200 && System.Linq.Enumerable.SequenceEqual(restored.Slots, packet.Slots),
            "large sparse group with exclusions and global ID wrap fits one chore");
        var encoded = packet.EncodeRows();
        byte[] truncated = new byte[encoded.Length - 1], trailing = new byte[encoded.Length + 1];
        Array.Copy(encoded, truncated, truncated.Length);
        Array.Copy(encoded, trailing, encoded.Length);
        foreach (var broken in new byte[][] { truncated, new byte[266], new byte[1121], trailing })
        {
            bool refused = false;
            try { restored.DecodeRows(broken); } catch (FormatException) { refused = true; }
            Check(refused, "malformed formation delta accepted");
        }
        var random = new Random(267);
        for (int pass = 0; pass < 24; pass++)
        {
            for (int i = 0; i < 267; i++)
                packet.WriteRow(i, 2 * i + (i < 110 ? 1 : 7000), (uint)(100000 + random.Next(60000)),
                    i % 37 == 0 ? FormationOrderPacket.Excluded : 200000 + random.Next(17) + 800 * random.Next(17));
            byte[] sparse = packet.EncodeRows();
            Check(sparse != null && sparse[0] == 128 && sparse[1] == 0, "expected packed sparse rows");
            large = MessagePack.MessagePackSerializer.Serialize(packet);
            restored = MessagePack.MessagePackSerializer.Deserialize<FormationOrderPacket>(large);
            Check(large.Length + 2 <= 1200 && System.Linq.Enumerable.SequenceEqual(restored.Slots, packet.Slots),
                "permuted sparse group changed identities or slots");
            foreach (int length in new[] { 2, 9, sparse.Length - 1, sparse.Length + 1 })
            {
                var invalid = new byte[length];
                Array.Copy(sparse, invalid, Math.Min(length, sparse.Length));
                bool rejected = false;
                try { restored.DecodeRows(invalid); } catch (FormatException) { rejected = true; }
                Check(rejected, "truncated or trailing sparse data accepted");
            }
        }
        for (int i = 0; i < 267; i++)
            packet.WriteRow(i, i + 1, (uint)random.Next(1, int.MaxValue), random.Next(320800));
        Check(packet.EncodeRows() == null, "incompressible rows must request blocks");
        foreach (int stride in new[] { 1, 2 })
        {
            var scattered = new FormationOrderPacket { UnitCount = 550, Slots = new byte[550 * 9] };
            for (int i = 0; i < 550; i++)
            {
                int slot = i * 137 % 550;
                scattered.WriteRow(i, 2 * i + 1, (uint)(1000 + stride * i), 200000 + slot % 25 + 800 * (slot / 25));
            }
            byte[] sparse = scattered.EncodeRows();
            Check(sparse != null && sparse.Length <= FormationOrderPacket.MaximumEncodedBytes, "550 scattered targets");
            var copy = new FormationOrderPacket { UnitCount = 550 };
            copy.DecodeRows(sparse);
            Check(System.Linq.Enumerable.SequenceEqual(copy.Slots, scattered.Slots), "predicted global changed");
        }
        foreach (int count in new[] { 267, 648, 1121, 10000 })
        {
            var order = new FormationOrderPacket {
                ProtocolVersion = 16, OperationId = int.MaxValue, GroupGlobalId = uint.MaxValue,
                TribeId = 4499, UnitCount = (ushort)count, BlockCount = (byte)((count + 119) / 120),
                Slots = new byte[count * 9], SelectionHash = 14695981039346656037UL
            };
            for (int i = 0; i < count; i++)
            {
                uint global = (uint)random.Next(1, int.MaxValue);
                order.WriteRow(i, i + 1, global, i % 53 == 0 ? FormationOrderPacket.Excluded : random.Next(640000));
                order.SelectionHash = unchecked((order.SelectionHash ^ (uint)(i + 1)) * 1099511628211UL);
                order.SelectionHash = unchecked((order.SelectionHash ^ global) * 1099511628211UL);
            }
            var parts = order.TransportPackets();
            Check(parts.Length == order.BlockCount, "incompressible order not split");
            var buffer = new FormationOrderPacket.AssemblyBuffer(parts[parts.Length - 1]);
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                var body = MessagePack.MessagePackSerializer.Serialize(parts[i]);
                var part = MessagePack.MessagePackSerializer.Deserialize<FormationOrderPacket>(body);
                Check(body.Length + 2 <= 1200 && part.ValidBlock() && !part.ValidSlotEncoding(), "block bounds");
                var joined = buffer.Add(part);
                Check(i == 0 ? joined != null && joined.ValidSlotEncoding() &&
                    System.Linq.Enumerable.SequenceEqual(joined.Slots, order.Slots) : joined == null, "partial or corrupted order");
                Check(buffer.Add(part) == null, "duplicate block executed");
            }
            buffer = new FormationOrderPacket.AssemblyBuffer(parts[0]);
            buffer.Add(parts[0]);
            parts[1].TargetX++;
            Check(buffer.Add(parts[1]) == null, "mixed destination");
            parts[1].TargetX--;
            foreach (var item in parts) Check(buffer.Add(item) == null, "conflict revived");
            buffer = new FormationOrderPacket.AssemblyBuffer(parts[0]);
            parts[1].Slots[2] ^= 16;
            foreach (var item in parts) Check(buffer.Add(item) == null, "wrong global identity");
            parts[1].Slots = new byte[1];
            Check(!parts[1].ValidBlock(), "invalid length");
        }
        var reader = new MessagePack.MessagePackReader(new ReadOnlyMemory<byte>(wire));
        Check(reader.ReadArrayHeader() == 22, "V16 includes group identity and slot block");
        for (int index = 0; index < 22; index++)
        {
            if (index == 11 || index == 13 || index == 14)
                Check(reader.TryReadNil(), "reserved formation field was reused");
            else reader.Skip();
        }
    }

    private static void TestGroundMovePreviewEligibility()
    {
        Check(GroundMovePreviewEligibility.EvaluateCommandMode(1) ==
                  GroundMovePreviewRejection.None &&
              GroundMovePreviewEligibility.EvaluateCommandMode(5) ==
                  GroundMovePreviewRejection.NonMoveCommandMode &&
              GroundMovePreviewEligibility.EvaluateCommandMode(0x14) ==
                  GroundMovePreviewRejection.NonMoveCommandMode &&
              GroundMovePreviewEligibility.EvaluateCommandMode(0x16) ==
                  GroundMovePreviewRejection.NonMoveCommandMode &&
              GroundMovePreviewEligibility.EvaluateCommandMode(99) ==
                  GroundMovePreviewRejection.NonMoveCommandMode,
            "only Vanilla troop command mode 1 permits a formation preview");
        GroundMovePreviewSnapshot ground = PreviewSnapshot();
        Check(GroundMovePreviewEligibility.EvaluateInitial(ground) ==
              GroundMovePreviewRejection.None,
            "clean pathable ground permits a formation preview");

        var rejected = new Dictionary<GroundMovePreviewRejection, GroundMovePreviewSnapshot>
        {
            [GroundMovePreviewRejection.OutsideMap] = PreviewSnapshot(insideMap: false),
            [GroundMovePreviewRejection.CursorOutsideGame] = PreviewSnapshot(cursorInGame: false),
            [GroundMovePreviewRejection.CursorSnapshotMismatch] = PreviewSnapshot(cursorMatches: false),
            [GroundMovePreviewRejection.UnderCursorUnit] = PreviewSnapshot(underCursor: 1),
            [GroundMovePreviewRejection.HoveredUnit] = PreviewSnapshot(hoveredUnit: 4),
            [GroundMovePreviewRejection.TileOccupiedByUnit] = PreviewSnapshot(tileUnit: 5),
            [GroundMovePreviewRejection.HoveredBuilding] = PreviewSnapshot(hoveredBuilding: 6),
            [GroundMovePreviewRejection.HoveredWall] = PreviewSnapshot(hoveringWall: true),
            [GroundMovePreviewRejection.TileOccupiedByBuilding] = PreviewSnapshot(tileBuilding: 7),
            [GroundMovePreviewRejection.TargetUnavailable] = PreviewSnapshot(targetAvailable: false),
            [GroundMovePreviewRejection.MissingPathComponent] = PreviewSnapshot(hasComponent: false)
        };
        foreach (KeyValuePair<GroundMovePreviewRejection, GroundMovePreviewSnapshot> item in rejected)
        {
            Check(GroundMovePreviewEligibility.EvaluateInitial(item.Value) == item.Key,
                $"{item.Key} suppresses the formation preview");
        }

        Check(GroundMovePreviewEligibility.EvaluateFixedTarget(
                  true, 0, 0, true, true) == GroundMovePreviewRejection.None &&
              GroundMovePreviewEligibility.EvaluateFixedTarget(
                  true, 9, 0, true, true) ==
                  GroundMovePreviewRejection.TileOccupiedByUnit &&
              GroundMovePreviewEligibility.EvaluateFixedTarget(
                  true, 0, 9, true, true) ==
                  GroundMovePreviewRejection.TileOccupiedByBuilding,
            "fixed-target revalidation catches later unit and building occupancy");
    }

    private static void TestNativeTroopCommandModeContract()
    {
        byte[] image = new byte[
            NativeTroopCommandModeReader.AttackHereSetupRva + 64];
        new byte[]
        {
            0xC7, 0x05, 0xE1, 0x7C, 0x75, 0x06, 0x05, 0x00, 0x00, 0x00,
            0xC7, 0x05, 0xD3, 0x7C, 0x75, 0x06, 0x05, 0x00, 0x00, 0x00
        }.CopyTo(image, NativeTroopCommandModeReader.AttackHereSetupRva);
        new byte[]
        {
            0xBA, 0x02, 0x00, 0x00, 0x00,
            0x8B, 0x05, 0xE2, 0xB0, 0x75, 0x06
        }.CopyTo(image, NativeTroopCommandModeReader.CommandDispatcherReadRva);

        NativeTroopCommandModeReader.ValidateContract(image);
        Check(NativeTroopCommandModeReader.CommandModeRva == 0x67E8410,
            "native troop command mode uses the audited global RVA");

        image[NativeTroopCommandModeReader.CommandDispatcherReadRva + 5] ^= 0x01;
        bool rejected = false;
        try
        {
            NativeTroopCommandModeReader.ValidateContract(image);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Check(rejected,
            "native troop command mode contract fails closed on dispatcher drift");
    }

    private static GroundMovePreviewSnapshot PreviewSnapshot(
        bool insideMap = true,
        bool cursorInGame = true,
        bool cursorMatches = true,
        int underCursor = 0,
        int hoveredUnit = 0,
        int tileUnit = 0,
        int hoveredBuilding = 0,
        bool hoveringWall = false,
        int tileBuilding = 0,
        bool targetAvailable = true,
        bool hasComponent = true) =>
        new GroundMovePreviewSnapshot(
            insideMap, cursorInGame, cursorMatches, underCursor,
            hoveredUnit, tileUnit, hoveredBuilding, hoveringWall,
            tileBuilding, targetAvailable, hasComponent);

    private static void TestFormationCycleAndDensity()
    {
        FormationKind current = FormationKind.Vanilla;
        var observed = new List<FormationKind>();
        for (int index = 0; index < 6; index++)
        {
            observed.Add(current);
            current = FormationModel.Next(current);
        }
        Check(observed.SequenceEqual(new[]
        {
            FormationKind.Vanilla,
            FormationKind.Block,
            FormationKind.Line,
            FormationKind.Column,
            FormationKind.Wedge,
            FormationKind.Circle
        }), "formation cycle order");
        Check(current == FormationKind.Vanilla, "formation cycle wraps");
    }

    private static void TestAutomaticWidths()
    {
        int block = FormationModel.ResolveAutomaticWidth(FormationKind.Block, 100);
        int line = FormationModel.ResolveAutomaticWidth(FormationKind.Line, 100);
        int column = FormationModel.ResolveAutomaticWidth(FormationKind.Column, 100);
        Check(line > block && block > column, "automatic aspect ordering");
        Check(FormationModel.ResolveAutomaticRows(FormationKind.Block, 20) == 5 &&
              FormationModel.ResolveAutomaticWidth(FormationKind.Block, 20) == 4,
            "twenty-unit Block starts as five ranks of four");
        foreach (FormationKind kind in new[] { FormationKind.Block, FormationKind.Line,
            FormationKind.Column, FormationKind.Wedge, FormationKind.Circle, FormationKind.Vanilla })
        {
            for (int count = 1; count <= 100; count++)
            {
                var gesture = new FormationGestureState(kind, count, 4);
                int initial = gesture.Rows;
                gesture.UpdateDirection(20, -20, 2);
                Check(gesture.Rows == initial && gesture.Direction == 1, "drag changes direction only");
                gesture.UpdateDirection(0, 0, 2);
                Check(gesture.Direction == 1 && gesture.ExplicitDirection, "deadzone retains last direction");
                gesture.ApplyWheel(0.25f, 1);
                gesture.ApplyWheel(0.25f, 1);
                gesture.ApplyWheel(0.75f, 2);
                bool fixedShape = kind == FormationKind.Circle || kind == FormationKind.Vanilla;
                Check(gesture.Rows == (fixedShape ? initial : Math.Max(1, initial - 1)), "fractional wheel sampled once per frame");
                gesture.ApplyWheel(-3f, 3);
                Check(gesture.Rows == (fixedShape ? initial : Math.Min(count, Math.Max(1, initial - 1) + 3)) &&
                      gesture.Direction == 1, "multiple wheel steps change rows only");
                gesture.ApplyWheel(10000f, 4);
                Check(gesture.Rows == (fixedShape ? initial : 1), "minimum rows");
                gesture.ApplyWheel(-10000f, 5);
                Check(gesture.Rows == (fixedShape ? initial : count), "maximum rows");
                Check(new FormationGestureState(kind, count, 0).Rows == initial, "each gesture resets automatic rows");
            }
        }
        TestExactRowsAndPlacement();
    }

    private static void TestExactRowsAndPlacement()
    {
        foreach (int count in new[] { 1, 2, 31, 100, 4000 })
        foreach (int rows in new[] { 1, 2, 3, 21, 31, count }.Distinct().Where(r => r <= count))
        foreach (FormationKind kind in new[] { FormationKind.Block, FormationKind.Line, FormationKind.Column, FormationKind.Wedge })
        for (int sector = 0; sector < 8; sector++)
        for (int density = 1; density <= 4; density++)
        {
            var slots = FormationModel.BuildRelativeSlots(kind, count, rows, density, sector);
            FormationModel.GetForwardVector(sector, out int fx, out int fy);
            var ranks = slots.GroupBy(p => p.Rank).OrderBy(g => g.Key).ToArray();
            Check(slots.Count == count && ranks.Length == rows &&
                  slots.Select(p => Tuple.Create(p.X,p.Y)).Distinct().Count() == count, "exact ranks, complete unique positions");
            foreach (var rank in ranks)
                Check(rank.Select(p => p.X * fx + p.Y * fy).Distinct().Count() == 1,
                    "ranks are straight and parallel for every direction and density");
            int[] sizes = ranks.Select(g => g.Count()).ToArray();
            Check(sizes.Max() == FormationModel.ResolveWidthForRows(kind, count, rows), "packet width is maximum rank width");
            if (kind == FormationKind.Wedge && rows > 1)
                Check(sizes[0] == 1 && sizes.Zip(sizes.Skip(1), (a,b) => a <= b).All(x => x), "single apex and nondecreasing wedge ranks");
            else if (kind != FormationKind.Wedge)
                Check(sizes.Max() - sizes.Min() <= 1, "balanced rectangular ranks");
        }
        var line = FormationModel.BuildRelativeSlots(FormationKind.Line, 31, 1, 4, 1);
        var candidates = line.Select(p => new FormationPoint(200+p.X,200+p.Y,0,0)).Reverse().ToArray();
        int[] ids = Enumerable.Range(1, candidates.Length).ToArray();
        int[] chosen = FormationPlacementModel.SelectCandidates(200,200,line,candidates,ids);
        Check(chosen.Distinct().Count() == 31 && chosen.Select((c,i) =>
            candidates[c].X == 200+line[i].X && candidates[c].Y == 200+line[i].Y).All(x=>x),
            "wide diagonal line preserves every reachable exact destination");
        var probes = FormationPlacementModel.EnumerateReachabilityProbes(line).ToArray();
        Check(probes.Select(p => Tuple.Create(p.X,p.Y)).Distinct().Count() == probes.Length &&
              probes.Any(p => p.X == line[0].X + 1 && p.Y == line[0].Y),
            "wide formation probes include adjacent fallback outside the anchor candidate pool");
        var farBlocked = new[] { new FormationPoint(60,0,0,0), new FormationPoint(56,0,0,1) };
        var farCandidates = new[] { new FormationPoint(0,0,0,0), new FormationPoint(56,0,0,0), new FormationPoint(60,1,0,0) };
        int[] farChosen = FormationPlacementModel.SelectCandidates(0,0,farBlocked,farCandidates,new[] { 1,2,3 });
        Check(farChosen[0] == 2 && farChosen[1] == 1,
            "blocked wide-line endpoint uses its adjacent alternative and reserves the other exact endpoint");
        var blocked = new[] { new FormationPoint(0,0,0,0), new FormationPoint(1,0,1,0) };
        var reachable = new[] { new FormationPoint(1,0,0,0), new FormationPoint(-1,0,0,0) };
        chosen = FormationPlacementModel.SelectCandidates(0,0,blocked,reachable,new[] { 1,2 });
        Check(chosen[0] == 1 && chosen[1] == 0, "blocked slot cannot steal a later exact slot");
        chosen = FormationPlacementModel.SelectCandidates(0,0,new[] { blocked[0] },reachable,new[] { 9,3 });
        Check(chosen[0] == 1, "equal-distance fallback uses tile ID tie break");
        chosen = FormationPlacementModel.SelectCandidates(0,0,
            new[] { new FormationPoint(-2,0,0,0), new FormationPoint(0,0,1,0) },
            new[] { new FormationPoint(0,0,0,0), new FormationPoint(1,0,0,0) },new[] { 1,2 });
        Check(chosen[0] == 1 && chosen[1] == 0, "map-edge fallback reserves valid exact destinations");
        var first = FormationPreviewKey.Create(FormationKind.Line,2,RangedPlacementMode.Off,0,2,10,10,31,false,16);
        var second = FormationPreviewKey.Create(FormationKind.Line,2,RangedPlacementMode.Off,0,2,10,10,31,false,21);
        Check(!first.Equals(second), "rows distinguish previews with equal derived width");
    }

    private static void TestDirectionQuantization()
    {
        Check(FormationModel.QuantizeDirection(0, -4) == 0, "north sector");
        Check(FormationModel.QuantizeDirection(4, -4) == 1, "north-east sector");
        Check(FormationModel.QuantizeDirection(4, 0) == 2, "east sector");
        Check(FormationModel.QuantizeDirection(0, 4) == 4, "south sector");
        Check(FormationModel.QuantizeDirection(-4, 0) == 6, "west sector");
        Check(FormationModel.QuantizeDirection(0, 0, 7) == 7, "zero drag fallback");
    }

    private static void TestNativeVanillaCandidateRules()
    {
        for (int density = 1; density <= 4; density++)
        {
            for (int distance = 0; distance <= 16; distance++)
            {
                Check(FormationModel.IsNativeVanillaSlotCandidate(
                        distance, 0, 1, 0, density, assassinOnly: false) ==
                      (distance % density == 0),
                    $"Vanilla density modulo density={density}, distance={distance}");
            }
        }
        Check(!FormationModel.IsNativeVanillaSlotCandidate(
                0, 0, 0, 0, 1, assassinOnly: false) &&
              !FormationModel.IsNativeVanillaSlotCandidate(
                0, 0, 4000, 0, 1, assassinOnly: false) &&
              FormationModel.IsNativeVanillaSlotCandidate(
                0, 0, 3999, 0, 1, assassinOnly: false),
            "Vanilla path-distance bounds match the native selectors");
        Check(!FormationModel.IsNativeVanillaSlotCandidate(
                0, 0, 1, 0x10000100, 1, assassinOnly: true) &&
              FormationModel.IsNativeVanillaSlotCandidate(
                0, 0, 1, 0x10000100, 1, assassinOnly: false),
            "Assassin-only Vanilla slots apply the native logic-mask filter");
        // E1D30 spacing of 11B520 (0x11BEC6..0x11BF1B): tribe +0x5F8 first, then target bit 8/28 or the moat
        // branch, then the native type mask 0x4000380001 over type - 0x27, otherwise 2.
        Check(FormationModel.VanillaSlotSpacing(true, 0x100, true, 0x27) == 3, "tribe word +0x5F8 selects spacing 3 first");
        Check(FormationModel.VanillaSlotSpacing(false, 0x100, false, 0x27) == 1 &&
              FormationModel.VanillaSlotSpacing(false, 0x10000000, false, 0x27) == 1 &&
              FormationModel.VanillaSlotSpacing(false, 0, true, 0x27) == 1, "structure target or moat branch selects spacing 1");
        Check(FormationModel.VanillaSlotSpacing(false, 0x200, false, 0) == 2, "other structure bits keep spacing 2");
        foreach (int type in new[] { 0x27, 0x3A, 0x3B, 0x3C, 0x4D })
            Check(FormationModel.VanillaSlotSpacing(false, 0, false, type) == 4, $"native wide type {type} selects spacing 4");
        foreach (int type in new[] { -1, 0, 0x26, 0x28, 0x36, 0x39, 0x3D, 0x4C, 0x4E, 0x80 })
            Check(FormationModel.VanillaSlotSpacing(false, 0, false, type) == 2, $"type {type} keeps spacing 2");
        Check(FormationModel.PassesVanillaSlotSpacing(1, -2, 3) && !FormationModel.PassesVanillaSlotSpacing(1, 0, 2),
            "spacing uses the Manhattan distance to the target");
    }

    private static void TestPlanHash()
    {
        Check(FormationPlanHash.Begin(31, RangedPlacementMode.Off, 16) !=
              FormationPlanHash.Begin(31, RangedPlacementMode.Off, 21), "row metadata contributes to the plan hash");
        ulong first = FormationPlanHash.Begin(2, RangedPlacementMode.Rear, 2);
        FormationPlanHash.AddEntry(
            ref first, 1, 1001, 400, 401, FormationRole.Front);
        FormationPlanHash.AddEntry(
            ref first, 2, 1002, 402, 403, FormationRole.Rear);

        ulong repeated = FormationPlanHash.Begin(2, RangedPlacementMode.Rear, 2);
        FormationPlanHash.AddEntry(
            ref repeated, 1, 1001, 400, 401, FormationRole.Front);
        FormationPlanHash.AddEntry(
            ref repeated, 2, 1002, 402, 403, FormationRole.Rear);
        Check(first == repeated, "formation plan hash is deterministic");

        ulong reordered = FormationPlanHash.Begin(2, RangedPlacementMode.Rear, 2);
        FormationPlanHash.AddEntry(
            ref reordered, 2, 1002, 402, 403, FormationRole.Rear);
        FormationPlanHash.AddEntry(
            ref reordered, 1, 1001, 400, 401, FormationRole.Front);
        Check(first != reordered, "formation plan hash includes canonical unit order");

        ulong changedTarget = FormationPlanHash.Begin(2, RangedPlacementMode.Rear, 2);
        FormationPlanHash.AddEntry(
            ref changedTarget, 1, 1001, 400, 401, FormationRole.Front);
        FormationPlanHash.AddEntry(
            ref changedTarget, 2, 1002, 402, 404, FormationRole.Rear);
        Check(first != changedTarget, "formation plan hash includes destinations");
        Check(first != FormationPlanHash.Begin(2, RangedPlacementMode.Center, 2),
            "formation plan hash includes ranged placement mode");
    }

    private static void TestReleaseStateModel()
    {
        var newLeft = FormationReleaseStateModel.DiscardDeferred(new FormationMouseState(1, true, true, false, true), 0);
        Check(newLeft.LeftState == 1 && newLeft.RightDown && newLeft.RightUp && !newLeft.StateRead && !newLeft.UpPending,
            "Discard old left release preserves a new left down and opposite button");
        var oldLeft = FormationReleaseStateModel.DiscardDeferred(new FormationMouseState(3, false, true, false, true), 0);
        Check(oldLeft.LeftState == 0 && oldLeft.StateRead && !oldLeft.UpPending && oldLeft.RightUp,
            "Discard old left edge and delayed left up only");
        var newRight = FormationReleaseStateModel.DiscardDeferred(new FormationMouseState(3, true, true, false, true), 1);
        Check(newRight.LeftState == 3 && newRight.RightDown && !newRight.RightUp && !newRight.StateRead && newRight.UpPending,
            "Discard old right release preserves new right down and opposite left release");
        var leftRelease = new FormationMouseState(3, false, false, false, true);
        var inputFirst = new FormationReleaseGate(commandButton: 0);
        Check(inputFirst.ObserveInputRelease() && inputFirst.ReleaseEventSeen &&
              !inputFirst.VanillaReleaseClaimed && !inputFirst.CanModify,
            "input release freezes the gesture while awaiting Vanilla");
        Check(inputFirst.TryClaimVanillaRelease(leftRelease) &&
              inputFirst.VanillaReleaseClaimed &&
              !inputFirst.TryClaimVanillaRelease(leftRelease),
            "input-first release is claimed exactly once");

        var rightRelease = new FormationMouseState(0, false, true, true, false);
        var nativeFirst = new FormationReleaseGate(commandButton: 1);
        Check(nativeFirst.TryClaimVanillaRelease(rightRelease) &&
              !nativeFirst.ReleaseEventSeen && !nativeFirst.CanModify,
            "authoritative native release works without an input-up event");
        Check(!nativeFirst.ObserveInputRelease() &&
              !nativeFirst.TryClaimVanillaRelease(rightRelease),
            "late input events and duplicate native releases are ignored");

        var wrongRelease = new FormationReleaseGate(commandButton: 1);
        Check(!wrongRelease.TryClaimVanillaRelease(leftRelease) &&
              wrongRelease.CanModify,
            "the auxiliary release cannot claim the active command drag");

        FormationMouseState consumed = FormationReleaseStateModel.Consume();
        Check(consumed.LeftState == 0 && !consumed.RightDown && !consumed.RightUp &&
              consumed.StateRead && !consumed.UpPending,
            "accepted dispatch permanently consumes both release mechanisms");
        Check(!FormationReleaseStateModel.HasCommandRelease(consumed, 0) &&
              !FormationReleaseStateModel.HasCommandRelease(consumed, 1),
            "consumed state cannot issue a follow-up command");
    }

    private static void TestStatusTextAndDirectionVectors()
    {
        var expected = new[]
        {
            new { X = 0, Y = -1 }, new { X = 1, Y = -1 },
            new { X = 1, Y = 0 }, new { X = 1, Y = 1 },
            new { X = 0, Y = 1 }, new { X = -1, Y = 1 },
            new { X = -1, Y = 0 }, new { X = -1, Y = -1 }
        };
        for (int sector = 0; sector < expected.Length; sector++)
        {
            FormationModel.GetForwardVector(sector, out int x, out int y);
            Check(x == expected[sector].X && y == expected[sector].Y,
                "direction indicator sector " + sector);
        }
    }

    private static void TestShapesAndDensity()
    {
        foreach (FormationKind kind in new[]
        {
            FormationKind.Block,
            FormationKind.Line,
            FormationKind.Column,
            FormationKind.Wedge,
            FormationKind.Circle
        })
        {
            List<FormationPoint> slots = FormationModel.BuildRelativeSlots(
                kind, 37, 9, 2, 2);
            Check(slots.Count == 37, kind + " slot count");
            Check(slots.Select(point => point.X + ":" + point.Y).Distinct().Count() == 37,
                kind + " unique slots");
            Check(Math.Abs(slots.Sum(point => point.X)) <= slots.Count,
                kind + " centered X");
            Check(Math.Abs(slots.Sum(point => point.Y)) <= slots.Count,
                kind + " centered Y");
        }

        List<FormationPoint> tight = FormationModel.BuildRelativeSlots(
            FormationKind.Block, 16, 4, 1, 0);
        List<FormationPoint> loose = FormationModel.BuildRelativeSlots(
            FormationKind.Block, 16, 4, 4, 0);
        int tightExtent = tight.Max(point => Math.Abs(point.X) + Math.Abs(point.Y));
        int looseExtent = loose.Max(point => Math.Abs(point.X) + Math.Abs(point.Y));
        Check(looseExtent > tightExtent, "density changes geometric extent");

        int vanillaAutomatic = FormationModel.ResolveAutomaticWidth(
            FormationKind.Vanilla, 40);
        int vanillaDragged = FormationModel.ResolveWidthForRows(FormationKind.Vanilla, 40, 1);
        Check(vanillaDragged == vanillaAutomatic,
            "Vanilla drag never changes the native slot shape");
        bool rejectedSyntheticVanilla = false;
        try
        {
            FormationModel.BuildRelativeSlots(
                FormationKind.Vanilla, 40, vanillaAutomatic, 1, 0);
        }
        catch (InvalidOperationException)
        {
            rejectedSyntheticVanilla = true;
        }
        Check(rejectedSyntheticVanilla,
            "Vanilla cannot silently fall back to a synthetic blob");
        var nativeShape = new List<FormationPoint>
        {
            new FormationPoint(0, 0, 0, 0),
            new FormationPoint(-1, 0, 0, 0),
            new FormationPoint(1, 0, 0, 0),
            new FormationPoint(0, -1, 0, 0),
            new FormationPoint(0, 1, 0, 0)
        };
        List<FormationPoint> northFacing = FormationModel.OrientNativeSlots(
            nativeShape, 0);
        List<FormationPoint> eastFacing = FormationModel.OrientNativeSlots(
            nativeShape, 2);
        Check(northFacing.Select(point => point.X + ":" + point.Y)
                  .SequenceEqual(eastFacing.Select(point => point.X + ":" + point.Y)) &&
              !northFacing.Select(point => point.Rank + ":" + point.File)
                  .SequenceEqual(eastFacing.Select(point => point.Rank + ":" + point.File)),
            "Vanilla direction changes role metadata without changing native slots");

        List<FormationPoint> circle = FormationModel.BuildRelativeSlots(
            FormationKind.Circle, 41,
            FormationModel.ResolveAutomaticWidth(FormationKind.Circle, 41), 1, 0);
        Check(circle.Count == 41 &&
              circle.Select(point => point.X + ":" + point.Y).Distinct().Count() == 41,
            "filled circle has a complete unique deterministic slot set");
        Check(circle.Any(point => point.X == 0 && point.Y == 0),
            "odd filled circles include their center");
    }

    private static void TestRoleAssignment()
    {
        List<FormationPoint> slots = FormationModel.BuildRelativeSlots(
            FormationKind.Block, 12, 3, 1, 0);
        var units = new List<FormationUnit>
        {
            new FormationUnit(12, 0, FormationRole.Rear),
            new FormationUnit(11, 0, FormationRole.Protected),
            new FormationUnit(10, 0, FormationRole.Front),
            new FormationUnit(9, 0, FormationRole.Front),
            new FormationUnit(8, 0, FormationRole.Rear),
            new FormationUnit(7, 0, FormationRole.Front),
            new FormationUnit(6, 0, FormationRole.Protected),
            new FormationUnit(5, 0, FormationRole.Front),
            new FormationUnit(4, 0, FormationRole.Front),
            new FormationUnit(3, 0, FormationRole.Front),
            new FormationUnit(2, 0, FormationRole.Rear),
            new FormationUnit(1, 0, FormationRole.Neutral)
        };
        int[] assignment = FormationModel.AssignSlotsByRole(
            units, slots, RangedPlacementMode.Rear);
        int maximumFrontRank = units
            .Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Front)
            .Max(value => slots[assignment[value.index]].Rank);
        int minimumRearRank = units
            .Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Rear)
            .Min(value => slots[assignment[value.index]].Rank);
        Check(maximumFrontRank <= minimumRearRank, "melee precedes rear units");
        Check(assignment.Distinct().Count() == units.Count, "role assignment is bijective");

        int[] unchanged = FormationModel.AssignSlotsByRole(
            units, slots, RangedPlacementMode.Off);
        Check(unchanged.SequenceEqual(Enumerable.Range(0, units.Count)),
            "disabled role sorting preserves order");
        Check(!assignment.SequenceEqual(unchanged),
            "mixed canonical IDs visibly change when role sorting is enabled");

        var alreadyOrdered = new List<FormationUnit>
        {
            new FormationUnit(1, 0, FormationRole.Front),
            new FormationUnit(2, 0, FormationRole.Front),
            new FormationUnit(3, 0, FormationRole.Protected),
            new FormationUnit(4, 0, FormationRole.Neutral),
            new FormationUnit(5, 0, FormationRole.Rear)
        };
        List<FormationPoint> orderedSlots = FormationModel.BuildRelativeSlots(
            FormationKind.Column, alreadyOrdered.Count, alreadyOrdered.Count, 1, 0);
        Check(FormationModel.AssignSlotsByRole(
                alreadyOrdered, orderedSlots, RangedPlacementMode.Rear)
                .SequenceEqual(Enumerable.Range(0, alreadyOrdered.Count)),
            "already role-ordered IDs remain stable when sorting is enabled");

        List<FormationPoint> centerSlots = FormationModel.BuildRelativeSlots(
            FormationKind.Block, 25, 5, 1, 0);
        var centerUnits = Enumerable.Range(1, 25)
            .Select(id => new FormationUnit(
                id, 0, id <= 16 ? FormationRole.Front :
                id <= 18 ? FormationRole.Neutral : FormationRole.Rear))
            .ToList();
        int[] centered = FormationModel.AssignSlotsByRole(
            centerUnits, centerSlots, RangedPlacementMode.Center);
        double meleeRadius = centerUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Front)
            .Average(value => SquaredRadius(centerSlots[centered[value.index]]));
        double coreRadius = centerUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Rear)
            .Average(value => SquaredRadius(centerSlots[centered[value.index]]));
        Check(meleeRadius > coreRadius && centered.Distinct().Count() == 25,
            "Center mode places melee outside a deterministic protected core");

        List<FormationPoint> circleSlots = FormationModel.BuildRelativeSlots(
            FormationKind.Circle, 25,
            FormationModel.ResolveAutomaticWidth(FormationKind.Circle, 25), 1, 3);
        int[] circleCentered = FormationModel.AssignSlotsByRole(
            centerUnits, circleSlots, RangedPlacementMode.Center, FormationKind.Circle);
        double circleMeleeRadius = centerUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Front)
            .Average(value => SquaredRadius(circleSlots[circleCentered[value.index]]));
        double circleCoreRadius = centerUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Rear)
            .Average(value => SquaredRadius(circleSlots[circleCentered[value.index]]));
        Check(circleMeleeRadius > circleCoreRadius &&
              circleCentered.Distinct().Count() == 25,
            "Circle Center mode places melee around its filled protected core");

        var vanillaNativeSlots = new List<FormationPoint>
        {
            new FormationPoint(0, 0, 2, 0),
            new FormationPoint(-1, 0, 2, -1),
            new FormationPoint(1, 0, 2, 1),
            new FormationPoint(0, -1, 3, 0),
            new FormationPoint(0, 1, 1, 0),
            new FormationPoint(-1, -1, 3, -1),
            new FormationPoint(1, -1, 3, 1),
            new FormationPoint(-1, 1, 1, -1),
            new FormationPoint(1, 1, 1, 1)
        };
        var vanillaUnits = Enumerable.Range(1, 9)
            .Select(id => new FormationUnit(
                id, 0, id <= 5 ? FormationRole.Front : FormationRole.Rear))
            .ToList();
        int[] vanillaCentered = FormationModel.AssignSlotsByRole(
            vanillaUnits, vanillaNativeSlots,
            RangedPlacementMode.Center, FormationKind.Vanilla);
        double vanillaMeleeRadius = vanillaUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Front)
            .Average(value => SquaredRadius(vanillaNativeSlots[vanillaCentered[value.index]]));
        double vanillaCoreRadius = vanillaUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Rear)
            .Average(value => SquaredRadius(vanillaNativeSlots[vanillaCentered[value.index]]));
        Check(vanillaMeleeRadius > vanillaCoreRadius,
            "Vanilla Center mode assigns melee to the outside of native slots");

        List<FormationPoint> lineSlots = FormationModel.BuildRelativeSlots(
            FormationKind.Line, 7, 1, 1, 0);
        var lineUnits = Enumerable.Range(1, 7)
            .Select(id => new FormationUnit(
                id, 0, id <= 4 ? FormationRole.Front : FormationRole.Rear))
            .ToList();
        int[] lineCentered = FormationModel.AssignSlotsByRole(
            lineUnits, lineSlots, RangedPlacementMode.Center);
        int maximumCoreDistance = lineUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Rear)
            .Max(value => Math.Abs(lineSlots[lineCentered[value.index]].File));
        int minimumMeleeDistance = lineUnits.Select((unit, index) => new { unit, index })
            .Where(value => value.unit.Role == FormationRole.Front)
            .Min(value => Math.Abs(lineSlots[lineCentered[value.index]].File));
        Check(maximumCoreDistance <= minimumMeleeDistance,
            "single-rank Center mode puts melee at both outer ends");
    }

    private static void TestDirectionAndDensityMatrix()
    {
        var vectors = new[]
        {
            new { X = 0, Y = -5, Sector = 0 },
            new { X = 5, Y = -5, Sector = 1 },
            new { X = 5, Y = 0, Sector = 2 },
            new { X = 5, Y = 5, Sector = 3 },
            new { X = 0, Y = 5, Sector = 4 },
            new { X = -5, Y = 5, Sector = 5 },
            new { X = -5, Y = 0, Sector = 6 },
            new { X = -5, Y = -5, Sector = 7 }
        };
        foreach (var vector in vectors)
        {
            Check(FormationModel.QuantizeDirection(vector.X, vector.Y) == vector.Sector,
                "eight-sector quantization " + vector.Sector);
            foreach (FormationKind kind in new[]
            {
                FormationKind.Block, FormationKind.Line,
                FormationKind.Column, FormationKind.Wedge, FormationKind.Circle
            })
            {
                int rows = FormationModel.ResolveAutomaticRows(kind, 31);
                List<FormationPoint> tightTopology = FormationModel.BuildRelativeSlots(
                    kind, 31, rows, 1, vector.Sector);
                for (int density = 1; density <= 4; density++)
                {
                    List<FormationPoint> first = FormationModel.BuildRelativeSlots(
                        kind, 31, rows, density, vector.Sector);
                    List<FormationPoint> second = FormationModel.BuildRelativeSlots(
                        kind, 31, rows, density, vector.Sector);
                    Check(first.Select(point => point.X + ":" + point.Y)
                            .SequenceEqual(second.Select(point => point.X + ":" + point.Y)),
                        $"deterministic slots kind={kind}, sector={vector.Sector}, density={density}");
                    Check(first.Select(point => point.X + ":" + point.Y).Distinct().Count() == 31,
                        $"unique slots kind={kind}, sector={vector.Sector}, density={density}");
                    Check(first.Select(point => point.Rank + ":" + point.File)
                            .SequenceEqual(tightTopology.Select(point => point.Rank + ":" + point.File)),
                        $"density preserves topology kind={kind}, sector={vector.Sector}, density={density}");
                }
            }
        }

        Check(FormationModel.ResolveAutomaticWidth(FormationKind.Block, 1) == 1,
            "single-unit automatic width");
        Check(new FormationGestureState(FormationKind.Block, 20, 0).Rows == 5,
            "gesture starts with automatic Block depth");
        Check(FormationModel.BuildRelativeSlots(
            FormationKind.Wedge, 1, 1, 4, 7).Single().Rank == 0,
            "single-unit wedge remains at the tip");
    }

    private static void TestRoleEdgeCases()
    {
        List<FormationPoint> slots = FormationModel.BuildRelativeSlots(
            FormationKind.Line, 10, 2, 1, 0);
        var withoutFront = Enumerable.Range(1, 10)
            .Select(id => new FormationUnit(
                id,
                0,
                id <= 6 ? FormationRole.Protected : FormationRole.Rear))
            .ToList();
        int[] first = FormationModel.AssignSlotsByRole(
            withoutFront, slots, RangedPlacementMode.Rear);
        int[] second = FormationModel.AssignSlotsByRole(
            withoutFront, slots, RangedPlacementMode.Rear);
        Check(first.SequenceEqual(second), "role sorting without melee is deterministic");
        Check(first.Distinct().Count() == withoutFront.Count,
            "protected overflow remains bijective");

        var tiny = new List<FormationUnit>
        {
            new FormationUnit(3, 0, FormationRole.Rear),
            new FormationUnit(2, 0, FormationRole.Protected),
            new FormationUnit(1, 0, FormationRole.Front)
        };
        List<FormationPoint> tinySlots = FormationModel.BuildRelativeSlots(
            FormationKind.Column, tiny.Count, tiny.Count, 2, 4);
        int[] tinyAssignment = FormationModel.AssignSlotsByRole(
            tiny, tinySlots, RangedPlacementMode.Rear);
        Check(tinySlots[tinyAssignment[2]].Rank <= tinySlots[tinyAssignment[0]].Rank,
            "tiny army keeps melee ahead of rear unit");

        int[] noMeleeCenter = FormationModel.AssignSlotsByRole(
            withoutFront, slots, RangedPlacementMode.Center);
        int[] noMeleeCenterAgain = FormationModel.AssignSlotsByRole(
            withoutFront, slots, RangedPlacementMode.Center);
        Check(noMeleeCenter.SequenceEqual(noMeleeCenterAgain) &&
              noMeleeCenter.Distinct().Count() == withoutFront.Count,
            "Center mode without melee remains deterministic and bijective");

        List<FormationPoint> wedgeSlots = FormationModel.BuildRelativeSlots(
            FormationKind.Wedge, 15, 7, 2, 3);
        var wedgeUnits = Enumerable.Range(1, 15)
            .Select(id => new FormationUnit(
                id, 0, id <= 4 ? FormationRole.Front :
                id <= 7 ? FormationRole.Neutral : FormationRole.Protected))
            .ToList();
        int[] wedgeCenter = FormationModel.AssignSlotsByRole(
            wedgeUnits, wedgeSlots, RangedPlacementMode.Center);
        Check(wedgeCenter.Distinct().Count() == wedgeUnits.Count,
            "Center mode handles protected overflow in a wedge");
    }

    private static void TestCenterRoleAssignmentParity()
    {
        foreach (int count in new[] { 1, 7, 31, 128 })
        {
            var units = Enumerable.Range(0, count).Select(index => new FormationUnit(
                count - index, 0, (FormationRole)(index % 4))).ToArray();
            foreach (FormationKind kind in new[] { FormationKind.Block, FormationKind.Line,
                FormationKind.Column, FormationKind.Wedge, FormationKind.Circle })
            foreach (int rows in new[] { 1, Math.Max(1, count / 3), count })
            for (int direction = 0; direction < 8; direction++)
            {
                List<FormationPoint> slots = FormationModel.BuildRelativeSlots(
                    kind, count, rows, 1 + direction % 4, direction);
                Check(FormationModel.AssignSlotsByRole(units, slots, RangedPlacementMode.Center, kind)
                    .SequenceEqual(ReferenceCenterAssignment(units, slots, kind)),
                    $"Center assignment parity count={count}, kind={kind}, rows={rows}, direction={direction}");
            }
        }

        var tiedUnits = Enumerable.Range(0, 80).Select(index => new FormationUnit(
            80 - index, 0, (FormationRole)(index % 4))).ToArray();
        var tiedSlots = Enumerable.Range(0, 80).Select(index => new FormationPoint(
            index % 5, index / 5, index % 3 * 7, index % 2)).ToArray();
        foreach (FormationKind kind in new[] { FormationKind.Block, FormationKind.Vanilla })
            Check(FormationModel.AssignSlotsByRole(tiedUnits, tiedSlots, RangedPlacementMode.Center, kind)
                .SequenceEqual(ReferenceCenterAssignment(tiedUnits, tiedSlots, kind)),
                "Center assignment preserves sparse ranks, equal File ties and native-slot radius ordering");

        var deepUnits = Enumerable.Range(0, 10000).Select(index => new FormationUnit(
            10000 - index, 0, (FormationRole)(index % 4))).ToArray();
        List<FormationPoint> deepSlots = FormationModel.BuildRelativeSlots(
            FormationKind.Column, deepUnits.Length, deepUnits.Length, 1, 0);
        Check(FormationModel.AssignSlotsByRole(deepUnits, deepSlots, RangedPlacementMode.Center,
                FormationKind.Column).SequenceEqual(ReferenceCenterAssignment(
                    deepUnits, deepSlots, FormationKind.Column)),
            "maximum-depth Center column retains the reference assignment");
    }

    // Deliberately simple former rank-scan algorithm: an independent behavioral reference
    // for the optimized grouping, including List.Sort's equal-File behavior. It is not timed.
    private static int[] ReferenceCenterAssignment(IReadOnlyList<FormationUnit> units,
        IReadOnlyList<FormationPoint> slots, FormationKind kind)
    {
        int count = Math.Min(units.Count, slots.Count);
        var unitIndices = Enumerable.Range(0, count).ToList();
        var slotIndices = Enumerable.Range(0, count).ToList();
        Func<FormationRole, int> roleOrder = role => role == FormationRole.Front ? 0 :
            role == FormationRole.Neutral ? 1 : 2;
        unitIndices.Sort((left, right) => {
            int role = roleOrder(units[left].Role).CompareTo(roleOrder(units[right].Role));
            return role != 0 ? role : units[left].UnitId.CompareTo(units[right].UnitId);
        });
        int maximumRank = slots.Take(count).Max(slot => slot.Rank);
        var rowPositions = new int[count];
        var rowCounts = new int[maximumRank + 1];
        for (int rank = 0; rank <= maximumRank; rank++)
        {
            var row = new List<int>();
            for (int index = 0; index < count; index++)
                if (slots[index].Rank == rank) row.Add(index);
            row.Sort((left, right) => slots[left].File.CompareTo(slots[right].File));
            rowCounts[rank] = row.Count;
            for (int position = 0; position < row.Count; position++) rowPositions[row[position]] = position;
        }
        Func<int, int> boundaryDepth = index => Math.Min(
            Math.Min(slots[index].Rank, maximumRank - slots[index].Rank),
            Math.Min(rowPositions[index], rowCounts[slots[index].Rank] - 1 - rowPositions[index]));
        Func<int, long> radius = index => (long)slots[index].X * slots[index].X +
            (long)slots[index].Y * slots[index].Y;
        slotIndices.Sort((left, right) => {
            if (kind != FormationKind.Circle && kind != FormationKind.Vanilla)
            {
                int depth = boundaryDepth(left).CompareTo(boundaryDepth(right));
                if (depth != 0) return depth;
            }
            int distance = radius(right).CompareTo(radius(left));
            return distance != 0 ? distance : left.CompareTo(right);
        });
        var result = new int[count];
        for (int index = 0; index < count; index++) result[unitIndices[index]] = slotIndices[index];
        return result;
    }

    private static void TestPreviewMarkerNormalization()
    {
        int[] normalized = FormationPreviewMarkerModel.NormalizeTileIds(new[]
        {
            FormationPreviewMarkerModel.NativeTileCount,
            12,
            -1,
            4,
            12,
            FormationPreviewMarkerModel.NativeTileCount - 1
        });
        Check(normalized.SequenceEqual(new[]
        {
            4,
            12,
            FormationPreviewMarkerModel.NativeTileCount - 1
        }), "preview tiles are valid, unique, and deterministic");

        int[] capped = FormationPreviewMarkerModel.NormalizeTileIds(
            Enumerable.Range(0, FormationPreviewMarkerModel.MaximumMarkers + 50).Reverse());
        Check(capped.Length == FormationPreviewMarkerModel.MaximumMarkers,
            "preview marker capacity is capped at 4000");
        Check(FormationPreviewMarkerModel.MaximumMarkers == 4000,
            "native mode-8 identity range exposes exactly 4000 preview markers");
        Check(capped[0] == 0 &&
              capped[capped.Length - 1] == FormationPreviewMarkerModel.MaximumMarkers - 1,
            "preview capacity selection is deterministic");
        Check(FormationPreviewMarkerModel.NormalizeTileIds(null).Length == 0,
            "null preview is empty");
    }

    private static void TestMoveOrderMatching()
    {
        Func<int, int, int, short, bool, int, bool> matches =
            (tribe, x, y, patrol, fresh, moveType) =>
                FormationOrderMatchModel.Matches(
                    42, 320, 240, 1, 3,
                    tribe, x, y, patrol, fresh, moveType);
        Check(matches(42, 320, 240, 0, true, 3),
            "exact pending move order matches Pre/Post identity");
        Check(!matches(41, 320, 240, 0, true, 3), "tribe mismatch rejected");
        Check(!matches(42, 319, 240, 0, true, 3), "X mismatch rejected");
        Check(!matches(42, 320, 241, 0, true, 3), "Y mismatch rejected");
        Check(!matches(42, 320, 240, 1, true, 3), "patrol mismatch rejected");
        Check(!matches(42, 320, 240, 0, false, 3), "new-order mismatch rejected");
        Check(!matches(42, 320, 240, 0, true, 2), "move-type mismatch rejected");
    }

    private static void TestEffectivePreviewKeys()
    {
        FormationPreviewKey vanilla = FormationPreviewKey.Create(
            FormationKind.Vanilla, 2, RangedPlacementMode.Off, 0, 4, 100, 200, 40);
        FormationPreviewKey vanillaDragged = FormationPreviewKey.Create(
            FormationKind.Vanilla, 2, RangedPlacementMode.Center, 7, 30, 100, 200, 40);
        Check(!vanilla.Equals(vanillaDragged),
            "managed Vanilla preview includes direction and placement");
        Check(vanilla.Equals(FormationPreviewKey.Create(
                FormationKind.Vanilla, 2, RangedPlacementMode.Off, 0, 99, 100, 200, 40)),
            "Vanilla preview ignores synthetic width changes");
        Check(!vanilla.Equals(FormationPreviewKey.Create(
                FormationKind.Vanilla, 2, RangedPlacementMode.Off,
                0, 4, 100, 200, 40, explicitDirection: true)),
            "Vanilla preview refreshes when the same sector becomes an explicit drag");
        FormationPreviewKey circle = FormationPreviewKey.Create(
            FormationKind.Circle, 2, RangedPlacementMode.Rear, 3, 5, 100, 200, 40);
        Check(circle.Equals(FormationPreviewKey.Create(
                FormationKind.Circle, 2, RangedPlacementMode.Rear, 3, 99, 100, 200, 40)),
            "Circle preview ignores synthetic width changes");
        Check(!vanilla.Equals(FormationPreviewKey.Create(
                FormationKind.Vanilla, 3, RangedPlacementMode.Off, 0, 4, 100, 200, 40)),
            "Vanilla preview changes for density");
        Check(!vanilla.Equals(FormationPreviewKey.Create(
                FormationKind.Vanilla, 2, RangedPlacementMode.Off, 0, 4, 101, 200, 40)),
            "Vanilla preview changes for target");

        FormationPreviewKey block = FormationPreviewKey.Create(
            FormationKind.Block, 2, RangedPlacementMode.Off, 3, 8, 100, 200, 40);
        Check(block.Equals(FormationPreviewKey.Create(
                FormationKind.Block, 2, RangedPlacementMode.Off, 3, 8, 100, 200, 40)),
            "same effective custom formation reuses preview");
        Check(!block.Equals(FormationPreviewKey.Create(
                FormationKind.Block, 2, RangedPlacementMode.Off, 4, 8, 100, 200, 40)),
            "custom preview changes for direction sector");
        Check(!block.Equals(FormationPreviewKey.Create(
                FormationKind.Block, 2, RangedPlacementMode.Off, 3, 9, 100, 200, 40)),
            "custom preview changes for width");
        Check(!block.Equals(FormationPreviewKey.Create(
                FormationKind.Block, 2, RangedPlacementMode.Center, 3, 8, 100, 200, 40)),
            "custom preview changes for ranged placement mode");
    }



    private static void TestInstalledRedBirdMarkerSpan()
    {
        string extender = Environment.GetEnvironmentVariable("SHCDESE_EXTENDER_DIR");
        if (string.IsNullOrWhiteSpace(extender))
        {
            extender =
                @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\BepInEx\plugins\000shcdese";
        }
        ResolveEventHandler resolver = (sender, args) =>
        {
            string candidate = Path.Combine(
                extender,
                new AssemblyName(args.Name).Name + ".dll");
            return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
        };
        AppDomain.CurrentDomain.AssemblyResolve += resolver;
        try
        {
            foreach (string name in new[]
            {
                "Microsoft.Extensions.Logging.Abstractions",
                "Iced",
                "RedBird.Abstractions",
                "RedBird.Backends.NativeX64",
                "RedBird.Core",
                "RedBird.X64"
            })
                Assembly.LoadFrom(Path.Combine(extender, name + ".dll"));

            Assembly assembly = Assembly.LoadFrom(Path.Combine(extender, "RedBird.X64.dll"));
            Assembly nativeAssembly = Assembly.LoadFrom(
                Path.Combine(extender, "RedBird.Backends.NativeX64.dll"));
            Type type = assembly.GetType(
                "RedBird.X64.Hooks.X64InlineHook",
                throwOnError: true);
            byte[] bytes =
            {
                0x41, 0x0F, 0xB7, 0xBC, 0x59, 0x80, 0xEF, 0x75, 0x00,
                0x85, 0xFF,
                0x0F, 0x84, 0x81, 0x02, 0x00, 0x00
            };
            IntPtr memory = Marshal.AllocHGlobal(64);
            try
            {
                for (int index = 0; index < 64; index++)
                    Marshal.WriteByte(memory, index, 0x90);
                Marshal.Copy(bytes, 0, memory, bytes.Length);

                object candidate = Activator.CreateInstance(
                    type,
                    new object[]
                    {
                        unchecked((ulong)memory.ToInt64()),
                        14,
                        null,
                        "Formations marker span regression"
                    });
                try
                {
                    Check((int)type.GetProperty("DisplacedByteCount").GetValue(candidate) == 17,
                        "installed RedBird displaces the audited 17-byte marker span");
                    Check(!(bool)type.GetProperty("IsInstalled").GetValue(candidate),
                        "decode-only marker probe installs no hook");
                }
                finally
                {
                    ((IDisposable)candidate).Dispose();
                }

                var after = new byte[bytes.Length];
                Marshal.Copy(memory, after, 0, after.Length);
                Check(after.SequenceEqual(bytes),
                    "decode-only marker probe leaves fixture bytes unchanged");
            }
            finally
            {
                Marshal.FreeHGlobal(memory);
            }

            ProbeInstalledRedBirdSpan(
                type,
                new byte[]
                {
                    0x48, 0x89, 0x5C, 0x24, 0x20,
                    0x55, 0x56, 0x57, 0x41, 0x54,
                    0x41, 0x55, 0x41, 0x56,
                    0x41, 0x57
                },
                14,
                "terminal unit target");
            ProbeInstalledNativeDetourSpan(nativeAssembly);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= resolver;
        }
    }

    private static void ProbeInstalledNativeDetourSpan(Assembly nativeAssembly)
    {
        byte[] bytes =
        {
            0x48, 0x89, 0x5C, 0x24, 0x08,
            0x48, 0x89, 0x6C, 0x24, 0x10,
            0x48, 0x89, 0x74, 0x24, 0x18,
            0x57, 0x41, 0x54, 0x41, 0x55
        };
        IntPtr memory = Marshal.AllocHGlobal(128);
        try
        {
            // int3 padding: NativeX64 scans up to FunctionScanLimit (16 KiB) until a function end;
            // NOP padding let it read past this 128-byte block into foreign heap memory.
            for (int index = 0; index < 128; index++)
                Marshal.WriteByte(memory, index, 0xCC);
            Marshal.Copy(bytes, 0, memory, bytes.Length);

            Type backendType = nativeAssembly.GetType(
                "RedBird.Backends.NativeX64.NativeDetourBackend",
                throwOnError: true);
            Assembly abstractions = AppDomain.CurrentDomain.GetAssemblies().Single(
                candidate => candidate.GetName().Name == "RedBird.Abstractions");
            Type requestType = abstractions.GetType(
                "RedBird.Abstractions.Hooks.DetourRequest`1",
                throwOnError: true).MakeGenericType(typeof(CommonGroupProbeDelegate));
            object request = Activator.CreateInstance(requestType);
            CommonGroupProbeDelegate callback = CommonGroupProbe;
            requestType.GetProperty("Name").SetValue(request, "Formations common detour probe");
            requestType.GetProperty("TargetAddress").SetValue(
                request, unchecked((ulong)memory.ToInt64()));
            requestType.GetProperty("Callback").SetValue(request, callback);
            MethodInfo create = backendType.GetMethods()
                .Single(method => method.Name == "CreateDetour" &&
                    method.IsGenericMethodDefinition && method.GetParameters().Length == 1)
                .MakeGenericMethod(typeof(CommonGroupProbeDelegate));
            object candidate = create.Invoke(
                backendType.GetProperty("Instance").GetValue(null),
                new[] { request });
            GC.KeepAlive(callback);
            try
            {
                Type candidateType = candidate.GetType();
                Check((int)candidateType.GetProperty("DisplacedByteCount")
                        .GetValue(candidate) == 10,
                    "installed NativeDetour displaces the audited 10-byte common prologue");
                Check(!(bool)candidateType.GetProperty("IsInstalled").GetValue(candidate),
                    "native detour probe remains uninstalled");
                candidateType.GetMethod("Enable").Invoke(candidate, null);
                Check((bool)candidateType.GetProperty("IsInstalled").GetValue(candidate),
                    "first NativeDetour layer installs on the Vanilla prologue");

                requestType.GetProperty("Name").SetValue(
                    request, "Formations chained common detour probe");
                object chained = create.Invoke(
                    backendType.GetProperty("Instance").GetValue(null),
                    new[] { request });
                try
                {
                    Type chainedType = chained.GetType();
                    Check(chainedType.GetProperty("Scheme").GetValue(chained).ToString() ==
                            "Indirect" &&
                          (int)chainedType.GetProperty("DisplacedByteCount")
                            .GetValue(chained) == 6 &&
                          (int)chainedType.GetProperty("ChainDepth").GetValue(chained) == 2,
                        "second NativeDetour layer uses the supported indirect six-byte chain entry");
                    chainedType.GetMethod("Enable").Invoke(chained, null);
                    Check((bool)chainedType.GetProperty("IsInstalled").GetValue(chained),
                        "second NativeDetour layer installs");
                }
                finally
                {
                    ((IDisposable)chained).Dispose();
                }
                Check((bool)candidateType.GetProperty("IsInstalled").GetValue(candidate),
                    "disposing the upper layer restores the lower detour");
            }
            finally
            {
                ((IDisposable)candidate).Dispose();
            }
            var after = new byte[bytes.Length];
            Marshal.Copy(memory, after, 0, after.Length);
            Check(after.SequenceEqual(bytes),
                "native detour probe leaves common fixture bytes unchanged");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    private static void TestNativeDetourEntryContract()
    {
        byte[] vanillaPrefix =
        {
            0x48, 0x89, 0x5C, 0x24, 0x08,
            0x48, 0x89, 0x6C, 0x24, 0x10,
            0x48, 0x89, 0x74, 0x24, 0x18
        };
        var vanilla = Enumerable.Repeat((byte)0x90,
            NativeDetourEntryContract.SnapshotLength).ToArray();
        Array.Copy(vanillaPrefix, vanilla, vanillaPrefix.Length);
        Check(NativeDetourEntryContract.Validate(
                vanilla, vanillaPrefix, "Indirect", 10, out bool vanillaChained) == 10 &&
              !vanillaChained,
            "Vanilla prologue rounds the indirect patch to ten complete bytes");

        var chained = Enumerable.Repeat((byte)0x90,
            NativeDetourEntryContract.SnapshotLength).ToArray();
        chained[0] = 0xFF;
        chained[1] = 0x25;
        Check(NativeDetourEntryContract.Validate(
                chained, vanillaPrefix, "Indirect", 6, out bool isChained) == 6 &&
              isChained,
            "existing indirect hook entry validates at six bytes");

        ExpectInvalidDetourContract(
            () => NativeDetourEntryContract.Validate(
                new byte[] { 0x48, 0x89, 0x5C, 0x24, 0x08, 0x48 },
                new byte[] { 0x48, 0x89, 0x5C, 0x24, 0x08, 0x48 },
                "Indirect", 6, out _),
            "truncated instruction is rejected");
        ExpectInvalidDetourContract(
            () => NativeDetourEntryContract.Validate(
                vanilla, vanillaPrefix, "Indirect", 6, out _),
            "backend span that splits the Vanilla prologue is rejected");
        ExpectInvalidDetourContract(
            () => NativeDetourEntryContract.Validate(
                vanilla, vanillaPrefix, "Unknown", 10, out _),
            "unknown RedBird detour scheme is rejected");
    }

    private static void ExpectInvalidDetourContract(Action action, string label)
    {
        bool rejected = false;
        try { action(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, label);
    }

    private static long CommonGroupProbe(
        IntPtr manager, int tribeId, short x, short y, short patrol, int newOrder) => 0;

    private static void ProbeInstalledRedBirdSpan(
        Type hookType,
        byte[] bytes,
        int expectedSpan,
        string label)
    {
        IntPtr memory = Marshal.AllocHGlobal(64);
        try
        {
            for (int index = 0; index < 64; index++)
                Marshal.WriteByte(memory, index, 0x90);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            object candidate = Activator.CreateInstance(
                hookType,
                new object[]
                {
                    unchecked((ulong)memory.ToInt64()),
                    14,
                    null,
                    "Formations " + label + " span regression"
                });
            try
            {
                Check((int)hookType.GetProperty("DisplacedByteCount").GetValue(candidate) ==
                    expectedSpan, label + " uses the audited displaced span");
                Check(!(bool)hookType.GetProperty("IsInstalled").GetValue(candidate),
                    label + " decode-only probe installs no hook");
            }
            finally
            {
                ((IDisposable)candidate).Dispose();
            }
            var after = new byte[bytes.Length];
            Marshal.Copy(memory, after, 0, after.Length);
            Check(after.SequenceEqual(bytes),
                label + " decode-only probe leaves fixture bytes unchanged");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    private static void TestMenuXamlContract()
    {
        // Command values and resource references are the XAML/runtime boundary.
        // Private callback names, exact diagnostics and source ordering are not.
        var document = new System.Xml.XmlDocument();
        document.Load(Path.Combine(FindProjectRoot(), "Patches", "Assets", "GUI", "XAMLResources", "HUD_Troops.xaml"));
        var elements = document.SelectNodes("//*").Cast<System.Xml.XmlElement>().ToArray();
        foreach (string kind in new[] { "Vanilla", "Block", "Line", "Column", "Wedge", "Circle" })
        {
            var commands = elements.Where(element => element.LocalName == "Button" && element.GetAttribute("CommandParameter") == kind).ToArray();
            Check(commands.Length == 1 && commands[0].GetAttribute("Command").Contains("SelectFormationCommand"),
                "Exactly one selectable formation menu entry for " + kind);
            string resource = "BugfixesFormationIcon" + kind;
            Check(elements.Count(element => element.GetAttribute("Key", "http://schemas.microsoft.com/winfx/2006/xaml") == resource) == 1,
                "Formation icon resource resolves once for " + kind);
        }
    }

    private static void TestSelectionMigration()
    {
        var empty = FormationSelectionMigration.ReadFormationSection("");
        var legacy = FormationSelectionMigration.ReadFormationSection(
            "[Other]\r\nDensity=4\r\n[Formation]\r\nKind=Wedge\r\nDensity=3\r\nRangedPlacement=Rear\r\nShowRoleMarkers=false\r\n");
        Check(FormationSelectionMigration.ResolveKind(empty, legacy) == FormationKind.Wedge &&
              FormationSelectionMigration.ResolveDensity(empty, legacy) == 3 &&
              FormationSelectionMigration.ResolveEnum(empty, legacy, "RangedPlacement", RangedPlacementMode.Off) == RangedPlacementMode.Rear &&
              !FormationSelectionMigration.ResolveRoleMarkers(empty, legacy), "missing selections migrate from legacy config");
        var existing = FormationSelectionMigration.ReadFormationSection("[Formation]\nKind=Circle\nDensity=1\nRangedPlacement=Center\nShowRoleMarkers=true");
        Check(FormationSelectionMigration.ResolveKind(existing, legacy) == FormationKind.Block &&
              FormationSelectionMigration.ResolveDensity(existing, legacy) == 2 &&
              FormationSelectionMigration.ResolveRoleMarkers(existing, legacy), "existing main entries are never overridden by migration defaults");
        Check(FormationSelectionMigration.ResolveKind(empty, empty) == FormationKind.Vanilla &&
              FormationSelectionMigration.ResolveDensity(empty, empty) == 2 &&
              !FormationSelectionMigration.ResolveRoleMarkers(empty, empty), "fresh installation uses Vanilla, Normal and no roles");
        var partialLegacy = FormationSelectionMigration.ReadFormationSection("[Formation]\nDensity=3");
        Check(FormationSelectionMigration.ResolveKind(empty, partialLegacy) == FormationKind.Block &&
              FormationSelectionMigration.ResolveRoleMarkers(empty, partialLegacy), "partial legacy config retains testmod defaults");
        Check(FormationSelectionMigration.ResolveKind(existing, empty) == FormationKind.Block &&
              FormationSelectionMigration.ResolveRoleMarkers(existing, empty), "existing main entries keep previous repair defaults");
        var invalid = FormationSelectionMigration.ReadFormationSection("[Formation]\nKind=255\nDensity=9\nRangedPlacement=garbage\nShowRoleMarkers=invalid");
        Check(FormationSelectionMigration.ResolveKind(empty, invalid) == FormationKind.Block &&
              FormationSelectionMigration.ResolveDensity(empty, invalid) == 2 &&
              FormationSelectionMigration.ResolveEnum(empty, invalid, "RangedPlacement", RangedPlacementMode.Off) == RangedPlacementMode.Off &&
              FormationSelectionMigration.ResolveRoleMarkers(empty, invalid), "invalid legacy values use testmod defaults");
    }

    private static string FindProjectRoot()
    {
        DirectoryInfo current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Pathfinding.csproj")))
                return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("Formations project root not found.");
    }

    private static long SquaredRadius(FormationPoint point) =>
        (long)point.X * point.X + (long)point.Y * point.Y;

    private static void Check(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
