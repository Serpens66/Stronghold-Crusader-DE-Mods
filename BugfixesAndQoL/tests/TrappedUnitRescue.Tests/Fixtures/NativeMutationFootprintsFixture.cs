using System;
using System.Collections.Generic;
using System.Reflection;
using APIShared.WorldMutations;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace TrappedUnitRescueTest.Tests
{
    internal static class NativeMutationFootprintsFixture
    {
        private static int checks;
        internal static void Run()
        {
            checks = 0;
            var memory = new Memory();
            var adapter = new NativeMutationFootprints(memory, new RescueFootprintBudget(2000, 100000));
            var context = adapter.ContextForOfflineFixture();
            Require(context.RawTileAt(12, 9) == Memory.Tile(12, 9) && context.RawTileAt(12, 9) != 9 * 800 + 12, "native packed rows do not use full-grid ids");
            memory.Inactive.Add(Memory.Tile(12, 9));
            Require(context.TileAt(12, 9) < 0 && context.RawTileAt(12, 9) >= 0, "raw border lookup is independent of active map mask");
            memory.Inactive.Clear();
            var center = new RescueTile(30, 40, Memory.Tile(30, 40));
            int[] dx = { 0, 1, 0, -1 }, dy = { -1, 0, 1, 0 };
            for (int i = 0; i < 4; i++)
            {
                Require(context.Neighbor(center, i * 2, out var next) && next.X == 30 + dx[i] && next.Y == 40 + dy[i] && next.TileId == Memory.Tile(next.X, next.Y), "native neighbour delta and Y stride " + i);
            }
            Require(context.SquareOffset(5, 7).X == 1 && context.SquareOffset(5, 7).Y == 2, "read real offset table order instead of reconstructing row-major");
            Require(context.TableInt(0x2D1C38 + 6 * 4) == 85, "actual brush count table");
            bool refused = false;
            try { context.TableInt(0x48F71B0); } catch (InvalidOperationException) { refused = true; }
            Require(refused, "table callback refuses non-table RVAs");
            // A local empty cleanup must not scan any building slots.
            var empty = context.CompleteCleanupFootprint(30, 30, 5);
            Require(empty.Count == 81 && memory.BuildingReads == 0, "empty cleanup remains local");
            memory.AddBuilding(1, eStructs.STRUCT_HOVEL, 30, 30, 2, 123);
            memory.AddBuilding(2, eStructs.STRUCT_GOODS_YARD, 60, 60, 2, 123);
            memory.Layer[Memory.Tile(30, 30)] = 1;
            context = adapter.ContextForOfflineFixture();
            var closure = context.CompleteCleanupFootprint(30, 30, 5);
            Require(Contains(closure, 60, 60) && Contains(closure, 62, 64), "compound key closure reaches distant child and extra goods tiles");
            int indexedReads = memory.BuildingReads;
            context.CompleteCleanupFootprint(30, 30, 5);
            Require(memory.BuildingReads == indexedReads, "building index reused only within one invocation context");
            // Farm preparation has no BuildingLayer owner. Native B8E00 still finds the farm.
            memory.AddBuilding(3, eStructs.STRUCT_HOPSFARM, 10, 10, 3, 0);
            for (int i = 0; i < 24; i++) memory.Words[Memory.Record(3) + 0x1C8 + i * 4] = Memory.Tile(10 + i % 6, 10 + i / 6);
            memory.Flags[Memory.Tile(17, 17)] = 4;
            context = adapter.ContextForOfflineFixture();
            closure = context.CompleteCleanupFootprint(17, 17, 1);
            Require(Contains(closure, 10, 10) && Contains(closure, 18, 18), "farm preparation lookup outside main building square");
            // B8ED0 reads all36 fields, even for Hops'24 actual removal plot entries.
            memory.Flags.Clear(); memory.Flags[Memory.Tile(80, 80)] = 0x04000000;
            memory.Words[Memory.Record(3) + 0x1C8 + 35 * 4] = Memory.Tile(80, 80);
            context = adapter.ContextForOfflineFixture();
            closure = context.CompleteCleanupFootprint(80, 80, 1);
            Require(Contains(closure, 10, 10), "native farm lookup includes unused array tail");
            memory.AddBuilding(4, eStructs.STRUCT_APPLEFARM, 45, 10, 3, 0);
            for (int i = 0; i < 8; i++) memory.Words[Memory.Record(4) + 0x1C8 + i * 4] = Memory.Tile(45 + i, 13);
            context = adapter.ContextForOfflineFixture();
            closure = context.CompleteRemovalFootprint(4);
            Require(Contains(closure, 55, 20) && !Contains(closure, 56, 20), "terminal Apple cleanup is11, distinct from creator prep10");
            refused = false;
            try { new NativeMutationFootprints(memory, new RescueFootprintBudget(10, 100000)).ContextForOfflineFixture().CompleteRemovalFootprint(4); }
            catch (InvalidOperationException ex) { refused = ex.Message == "footprint-removal-tile-budget"; }
            Require(refused, "closure overload fails before returning partial tiles");
            refused = false;
            try { new NativeMutationFootprints(memory, new RescueFootprintBudget(2000, 100000), maximumBuildingReads: 1).ContextForOfflineFixture().CompleteRemovalFootprint(1); }
            catch (InvalidOperationException ex) { refused = ex.Message == "footprint-building-read-budget"; }
            Require(refused, "compound discovery bounded building budget");
            Require(adapter.TryPlan(Mutation(WorldMutationSource.BuildStructure, NativeMutationFootprints.TileManagerRva, 1, 30, 30,
                (int)eMappers.MAPPER_DRAWBRIDGE, 5, 0, 0), out var mapped, out int owner, out string reason) && owner == 1 && mapped.Count == 25,
                "effective building arguments map without native calls: " + reason);
            Require(adapter.TryPlan(Mutation(WorldMutationSource.EditorTileType, NativeMutationFootprints.TileManagerRva, 99, Memory.Tile(30, 30), 30, 3, 0, 2, 1),
                out mapped, out owner, out reason) && owner == 0 && mapped.Count == 13, "editor uses a5 width rather than misleading argument1: " + reason);
            Require(!adapter.TryPlan(Mutation(WorldMutationSource.EditorHeightEven, NativeMutationFootprints.TileManagerRva, Memory.Tile(30, 30), 31, 3),
                out mapped, out owner, out reason) && mapped.Count == 0 && reason == "editor-center-y-contract", "editor packed/Y mismatch rejected");
            int deleteTile = Memory.Tile(40, 40);
            var delete = Mutation(WorldMutationSource.EditorDelete, NativeMutationFootprints.TileManagerRva, 40, 40, 1);
            Require(adapter.TryPlan(delete, out mapped, out owner, out reason) && owner == 0 &&
                mapped.Count == 1 && mapped[0].TileId == deleteTile, "unit-only editor deletion invalidates only its tile");
            memory.Flags[deleteTile] = (int)TilePropertyFlag.IsWall;
            Require(!adapter.TryPlan(delete, out mapped, out owner, out reason), "wall deletion can invalidate more than the brush tile");
            memory.Flags.Remove(deleteTile);
            memory.Layer[deleteTile] = 4;
            Require(!adapter.TryPlan(delete, out mapped, out owner, out reason), "building deletion can affect linked geometry");
            memory.Layer.Remove(deleteTile);
            int vegetation = NativeMutationFootprints.TileManagerRva + 0xA6F260 + deleteTile * sizeof(short);
            memory.Words[vegetation] = 4000;
            Require(!adapter.TryPlan(delete, out mapped, out owner, out reason), "vegetation is outside the unit-only deletion contract");
            memory.Words.Remove(vegetation);
            Require(!adapter.TryPlan(Mutation(WorldMutationSource.EditorDelete, NativeMutationFootprints.TileManagerRva, 40, 40, 2),
                out mapped, out owner, out reason), "larger brush needs a separate complete envelope");
            int task = NativeMutationFootprints.TileManagerRva + 0x1F3EE30 + 7 * 16;
            memory.Words[NativeMutationFootprints.TileManagerRva + 0x2038E30] = 64000;
            memory.Words[task] = Memory.Tile(40, 40); memory.Words[task + 4] = 40; memory.Words[task + 6] = 40; memory.Words[task + 12] = 2; memory.Words[task + 13] = 3;
            Require(adapter.TryPlan(Mutation(WorldMutationSource.MoatDig, NativeMutationFootprints.TileManagerRva, 7), out mapped, out owner, out reason) &&
                owner == 2 && mapped.Count == 9 && Contains(mapped, 39, 39), "moat task slot maps packed identity and owner: " + reason);
            Require(adapter.TryPlan(Mutation(WorldMutationSource.BuildingRemoval, NativeMutationFootprints.BuildingManagerRva, 4), out mapped, out owner, out reason) &&
                owner == 1 && Contains(mapped, 55, 20), "terminal removal resolves live record and owner: " + reason);
            Require(!adapter.TryPlan(Mutation(WorldMutationSource.BuildStructure, NativeMutationFootprints.TileManagerRva + 1, 1, 30, 30,
                (int)eMappers.MAPPER_DRAWBRIDGE, 5, 0, 0), out mapped, out owner, out reason) && mapped.Count == 0 && reason == "mutation-manager-address-mismatch", "foreign pointer rejected before reads");
            for (int progress = 0; progress < 256; progress++)
            {
                int incremented = (progress + 1) % 256, decremented = (progress + 255) % 256;
                Require(RescueCleanupProjection.MoatCanChangeGeometry(false, (byte)progress) == (incremented >= 4 && incremented < 128), "signed Dig threshold " + progress);
                Require(RescueCleanupProjection.MoatCanChangeGeometry(true, (byte)progress) == (decremented == 0 || decremented >= 128), "signed Fill threshold " + progress);
            }
            foreach (int progress in new[] { 0, 1, 2, 127, 128, 255 })
            {
                memory.Words[task + 13] = progress;
                int reads = memory.ReadCount;
                Require(adapter.TryPlan(Mutation(WorldMutationSource.MoatDig, NativeMutationFootprints.TileManagerRva, 7), out mapped, out owner, out reason) &&
                    mapped.Count == 0 && memory.ReadCount - reads == 3, "Dig nonterminal path performs exactlythree scalar reads and no terrain discovery");
            }
            memory.Words[task + 13] = 0;
            Require(adapter.TryPlan(Mutation(WorldMutationSource.MoatFill, NativeMutationFootprints.TileManagerRva, 7), out mapped, out owner, out reason) && mapped.Count == 9,
                "Chore41 progresszero remains terminal after signed decrement");
            // The size14 block is live adjacent data, not an initialized square. Native duplicates
            // and an arbitrary valid far offset must be preserved, with no invented14×14 area.
            int spill = 0x8DDCC0 + 14 * 169 * 24;
            for (int i = 0; i < 196; i++) { memory.Words[spill + i * 24] = 0; memory.Words[spill + i * 24 + 4] = 0; }
            memory.Words[spill + 195 * 24] = 40; memory.Words[spill + 195 * 24 + 4] = 20;
            context = adapter.ContextForOfflineFixture();
            closure = context.CompleteCleanupFootprint(30, 30, 10);
            Require(Contains(closure, 68, 48) && !Contains(closure, 41, 41), "size14 reads exact196live records including distant tail");
            memory.Words[spill + 195 * 24] = 50;
            Require(context.SquareOffset(14, 195).X == 40, "live spill snapshot retained within qualified invocation");
            context = adapter.ContextForOfflineFixture();
            Require(context.SquareOffset(14, 195).X == 50, "later invocation refreshes mutable live spill");
            var workBudget = new RescueFootprintBudget(2048, 131072);
            var measured = new NativeMutationFootprints(memory, workBudget);
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_DRAWBRIDGE, 0, new[] { Memory.Tile(30, 30) }, out mapped, out var bridgeMetrics, out reason), "AIV bridge cleanup mapping " + reason);
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_MOAT, 0, new[] { Memory.Tile(70, 70) }, out mapped, out var moatMetrics, out reason) && mapped.Count == 9,
                "AIV Moat and high-ground KillingPit alternative share local envelope " + reason);
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_STAIR6, 0, new[] { Memory.Tile(70, 70) }, out mapped, out _, out reason) && mapped.Count == 25,
                "single-tile AIV stair frame includes earlier cleanup " + reason);
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_MOAT, 0, Array.Empty<int>(), out mapped, out _, out reason) && mapped.Count == 0,
                "empty ordered AIV frame performs no terrain work");
            Require(adapter.TryPlan(Mutation(WorldMutationSource.EditorHeightEven, NativeMutationFootprints.TileManagerRva, Memory.Tile(30, 30), 30, 0),
                out mapped, out owner, out reason) && mapped.Count == 0, "native zero-count brush performs no terrain work");
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WHEATFARM, 0, new[] { Memory.Tile(70, 30) }, out mapped, out var farmMetrics, out reason), "AIV farm post-cleanup BFS predicate admitted " + reason);
            // Mark a remote building for terminal cleanup before a keep replacement.
            memory.Words[Memory.Record(4) + 0xD0] = 3;
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_KEEP3, 6, new[] { Memory.Tile(40, 40) }, out mapped, out var keepMetrics, out reason) && Contains(mapped, 55, 20),
                "keep includes remote preexistingAlive3 cleanup and allorientations " + reason);
            Require(keepMetrics.BuildingSlots == 3999 && keepMetrics.BrushCacheHits > 0, "replacement scans capacityonce and reuses exactbrushes");
            int lowWork = 1, highWork = 131072;
            while (lowWork < highWork)
            {
                int candidate = lowWork + (highWork - lowWork) / 2;
                bool admitted = new NativeMutationFootprints(memory, new RescueFootprintBudget(2048, candidate)).TryPlanAivFieldsForOfflineFixture(
                    eMappers.MAPPER_KEEP3, 6, new[] { Memory.Tile(40, 40) }, out _, out _, out _);
                if (admitted) highWork = candidate; else lowWork = candidate + 1;
            }
            Console.WriteLine("Largest keep minimum fixed work budget=" + lowWork + "; observed union tiles=" + mapped.Count);
            Require(lowWork > 32768 && lowWork <= 131072, "measured real keep table coverage fits chosen finite budget");
            foreach (var keepType in new[] { eMappers.MAPPER_KEEP1, eMappers.MAPPER_KEEP2, eMappers.MAPPER_KEEP3 })
                for (int rotation = 0; rotation < 8; rotation += 2)
                    Require(measured.TryPlanAivFieldsForOfflineFixture(keepType, rotation, new[] { Memory.Tile(40, 40) }, out mapped, out _, out reason),
                        "normal keep/all Planner input rotations " + keepType + ": " + reason);
            foreach (var legacy in new[] { eMappers.MAPPER_KEEP4, eMappers.MAPPER_KEEP5 })
                Require(!adapter.TryPlan(Mutation(WorldMutationSource.BuildStructure, NativeMutationFootprints.TileManagerRva, 1, 40, 40, (int)legacy, 7, 0, 0),
                    out mapped, out owner, out reason) && mapped.Count == 0 && reason == "unsupported-effective-native-mapper", "legacy SDK-only keep has nativeNull mapping");
            foreach(var state in new[]{AivBuildStepState.Inactive,AivBuildStepState.Abandoned})
            {
                int beforeReads=memory.ReadCount;
                Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_NULL,0,new[]{int.MinValue},out mapped,out var noopMetrics,out reason,state) &&
                    mapped.Count==0 && memory.ReadCount==beforeReads && noopMetrics.NativeReads==0 && noopMetrics.BuildingSlots==0 && noopMetrics.BrushNodes==0,
                    "native inactive/abandoned AIV frame returns complete empty envelope before invalid payload/map reads "+state);
            }
            foreach(var state in new[]{AivBuildStepState.Pending,AivBuildStepState.Unknown2,AivBuildStepState.Built,AivBuildStepState.RetryPending,(AivBuildStepState)255})
            {
                Require(!measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_NULL,0,new[]{Memory.Tile(30,30)},out mapped,out _,out reason,state) &&
                    reason=="unsupported-effective-native-mapper","all other states keep unsupported mapper fail-closed "+state);
            }
            Require(measured.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_DRAWBRIDGE,0,new[]{Memory.Tile(30,30)},out mapped,out _,out reason,AivBuildStepState.Built) &&
                mapped.Count>0,"built AIV step retains possible rebuild footprint, never treated as no-op");
            DenseConstruction();
            ScratchReuse();
            Console.WriteLine("Footprint cost: bridge reads=" + bridgeMetrics.NativeReads + "; moat reads=" + moatMetrics.NativeReads + "; farm reads=" + farmMetrics.NativeReads +
                "; keep reads=" + keepMetrics.NativeReads + "; keep buildingSlots=" + keepMetrics.BuildingSlots + "; keep brushSearches=" + keepMetrics.BrushSearches + "; keep cacheHits=" + keepMetrics.BrushCacheHits + "; keep nodes=" + keepMetrics.BrushNodes);
            Console.WriteLine("NativeMutationFootprintsFixture: " + checks + " checks passed.");
        }
        private static void ScratchReuse()
        {
            var memory = new Memory();
            var adapter = new NativeMutationFootprints(memory, new RescueFootprintBudget(2048, 131072));
            int anchor = Memory.Tile(20, 20);
            memory.AddBuilding(1, eStructs.STRUCT_HOPSFARM, 70, 70, 1, 123);
            memory.AddBuilding(2, eStructs.STRUCT_HOVEL, 85, 85, 1, 123);
            for (int i = 0; i < 24; i++) memory.Words[Memory.Record(1) + 0x1C8 + i * 4] = Memory.Tile(70, 70);
            memory.Words[Memory.Record(1) + 0x1C8 + 35 * 4] = anchor;
            memory.Flags[anchor] = 0x04000000;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out var first, out var cost, out var reason) &&
                Contains(first, 85, 85), "pooled first capture includes farm lookup and remote compound: " + reason);
            var original = new List<RescueTile>(first);
            object scratch = FreeScratch(adapter);
            Require(scratch != null && cost.NativeReads > 0, "bounded capture retains empty private scratch");
            RequireEmptyScratch(scratch);
            memory.Flags.Clear();
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out var changed, out cost, out reason) &&
                changed.Count == 25 && !Contains(changed, 85, 85) && !ReferenceEquals(first, changed),
                "later capture refreshes flags and returns a fresh list: " + reason);
            Require(ReferenceEquals(scratch, FreeScratch(adapter)), "bounded invocations actually reuse scratch capacities");
            memory.AddBuilding(3, eStructs.STRUCT_HOVEL, 20, 20, 1, 777);
            memory.AddBuilding(4, eStructs.STRUCT_HOVEL, 85, 80, 1, 777);
            memory.Layer[anchor] = 3;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out _, out reason) &&
                Contains(changed, 85, 80), "next capture refreshes layer, live slots and new compound: " + reason);
            memory.Words[Memory.Record(4) + 0x2A8] = 888;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out _, out reason) &&
                !Contains(changed, 85, 80), "removed compound membership is not retained: " + reason);
            memory.Words[Memory.Record(4) + 0x2A8] = 777;
            memory.Words[NativeMutationFootprints.BuildingManagerRva + 0x50] = 4;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out _, out reason) &&
                !Contains(changed, 85, 80), "shrunk native high-water limit is fresh: " + reason);
            memory.Words[NativeMutationFootprints.BuildingManagerRva + 0x50] = 5;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out _, out reason) &&
                Contains(changed, 85, 80), "later grown high-water limit is fresh: " + reason);
            memory.Words[Memory.Record(3) + 0xD0] = 0;
            memory.AddBuilding(5, eStructs.STRUCT_HOVEL, 20, 20, 1, 999);
            memory.AddBuilding(6, eStructs.STRUCT_HOVEL, 75, 75, 1, 999);
            memory.Layer[anchor] = 5;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out _, out reason) &&
                Contains(changed, 75, 75) && !Contains(changed, 85, 80), "replacement building ID cannot reuse an earlier record: " + reason);
            Require(adapter.TryPlan(Mutation(WorldMutationSource.BuildingRemoval, NativeMutationFootprints.BuildingManagerRva, 5),
                out changed, out int owner, out reason) && owner == 1 && Contains(changed, 75, 75) && ReferenceEquals(scratch, FreeScratch(adapter)),
                "normal source path uses the same cleared pool: " + reason);
            RequireEmptyScratch(FreeScratch(adapter));
            Require(first.Count == original.Count, "returned footprint survives later pool reuse");
            for (int i = 0; i < original.Count; i++)
                Require(first[i].X == original[i].X && first[i].Y == original[i].Y && first[i].TileId == original[i].TileId,
                    "no escaped result list or tile is recycled");

            // Size14 aliases mutable globals. Brush flags and failed partial unions must
            // also refresh even though the adapter retains the same empty dictionaries.
            var spillMemory = new Memory();
            var spillAdapter = new NativeMutationFootprints(spillMemory, new RescueFootprintBudget(2048, 131072));
            int spill = 0x8DDCC0 + 14 * 169 * 24;
            for (int i = 0; i < 196; i++) { spillMemory.Words[spill + i * 24] = 0; spillMemory.Words[spill + i * 24 + 4] = 0; }
            spillMemory.Words[spill + 195 * 24] = 40; spillMemory.Words[spill + 195 * 24 + 4] = 20;
            int farmAnchor = Memory.Tile(30, 30);
            Require(spillAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_APPLEFARM, 0, new[] { farmAnchor }, out var spillFirst, out cost, out reason) &&
                Contains(spillFirst, 68, 48) && cost.BrushSearches > 0, "pooled session captures live spill and brushes: " + reason);
            object spillScratch = FreeScratch(spillAdapter); RequireEmptyScratch(spillScratch);
            spillMemory.Words[spill + 195 * 24] = 50;
            Require(spillAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_APPLEFARM, 0, new[] { farmAnchor }, out changed, out cost, out reason) &&
                Contains(changed, 78, 48) && !Contains(changed, 68, 48) && cost.BrushSearches > 0,
                "next invocation refreshes mutable spill and brush queues: " + reason);
            Require(ReferenceEquals(spillScratch, FreeScratch(spillAdapter)), "spill arrays are dropped while bounded dictionary capacity is reused");
            spillMemory.Flags[farmAnchor] = 0x20;
            Require(!spillAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_APPLEFARM, 0, new[] { farmAnchor }, out changed, out _, out reason) &&
                changed.Count == 0 && reason == "footprint-brush-search-exhausted", "new flags reject a formerly cached brush and discard partial union");
            RequireEmptyScratch(FreeScratch(spillAdapter));
            spillMemory.Flags.Clear();
            Require(spillAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_APPLEFARM, 0, new[] { farmAnchor }, out changed, out cost, out reason) &&
                Contains(changed, 78, 48) && cost.BrushSearches > 0, "failure does not poison the next complete capture: " + reason);
            var escaped = spillAdapter.ContextForOfflineFixture();
            Require(escaped.SquareOffset(14, 195).X == 50 && ReferenceEquals(spillScratch, FreeScratch(spillAdapter)),
                "explicit offline context is unpooled and does not consume the free scratch");
            spillMemory.Words[spill + 195 * 24] = 51;
            Require(spillAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_APPLEFARM, 0, new[] { farmAnchor }, out changed, out _, out reason) &&
                Contains(changed, 79, 48) && escaped.SquareOffset(14, 195).X == 50,
                "escaped offline context is not cleared or republished by pooled captures: " + reason);

            // Reentry occurs inside a real production memory-read seam after outer rent.
            object outerScratch = FreeScratch(adapter), nestedScratch = null;
            List<RescueTile> nestedResult = null;
            memory.BeforeRead = () =>
            {
                Require(FreeScratch(adapter) == null, "an active scratch is absent from the free slot");
                Require(adapter.TryPlan(Mutation(WorldMutationSource.BuildStructure, NativeMutationFootprints.TileManagerRva, 1, 50, 50,
                    (int)eMappers.MAPPER_DRAWBRIDGE, 5, 0, 0), out nestedResult, out _, out var nestedReason) && nestedResult.Count == 25,
                    "nested source capture owns isolated scratch: " + nestedReason);
                nestedScratch = FreeScratch(adapter);
                Require(nestedScratch != null && !ReferenceEquals(outerScratch, nestedScratch), "nested rental cannot alias the active outer session");
            };
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_MOAT, 0, new[] { Memory.Tile(40, 40) }, out changed, out _, out reason) &&
                changed.Count == 9 && Contains(changed, 39, 39), "outer capture survives nested source invocation: " + reason);
            Require(nestedResult != null && nestedResult.Count == 25 && ReferenceEquals(nestedScratch, FreeScratch(adapter)),
                "at most the first returned empty session is retained and both output lists survive");
            RequireEmptyScratch(FreeScratch(adapter));

            // A small valid envelope may scan the full native building domain. Keeping
            // its empty capacity avoids reintroducing per-call allocation on dense maps.
            var largeMemory = new Memory();
            for (int id = 1; id < 4000; id++) largeMemory.AddBuilding(id, eStructs.STRUCT_HOVEL, 60, 60, 1, 7);
            largeMemory.AddBuilding(1, eStructs.STRUCT_HOVEL, 20, 20, 1, 7);
            largeMemory.Words[NativeMutationFootprints.BuildingManagerRva + 0x50] = 4000;
            largeMemory.Layer[anchor] = 1;
            var largeAdapter = new NativeMutationFootprints(largeMemory, new RescueFootprintBudget(2048, 131072));
            Require(largeAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out cost, out reason) &&
                cost.NativeReads > 8192 && Contains(changed, 60, 60) && FreeScratch(largeAdapter) != null,
                "dense budget-compliant capture retains empty scratch: " + reason);
            object largeScratch = FreeScratch(largeAdapter);
            RequireEmptyScratch(largeScratch);
            Require(largeAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out cost, out reason) &&
                cost.NativeReads > 8192 && ReferenceEquals(largeScratch, FreeScratch(largeAdapter)),
                "repeated dense captures do not recreate their private caches: " + reason);

            var exhausted = new NativeMutationFootprints(largeMemory, new RescueFootprintBudget(2048, 1000));
            Require(!exhausted.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out cost, out reason) &&
                reason == "native-footprint-read-budget" && changed.Count == 0 && cost.NativeReads == 1001 && FreeScratch(exhausted) == null,
                "read-budget exhaustion clears and discards scratch without publishing partial output: " + reason);
            largeMemory.Layer.Clear();
            Require(largeAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out cost, out reason) &&
                changed.Count == 25 && cost.NativeReads <= 8192 && FreeScratch(largeAdapter) != null,
                "small capture after dense work uses fresh values in bounded scratch: " + reason);
            Require(ReferenceEquals(largeScratch, FreeScratch(largeAdapter)), "dense capacity survives a following small capture");
            RequireEmptyScratch(FreeScratch(largeAdapter));
            Require(exhausted.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { anchor }, out changed, out cost, out reason) &&
                changed.Count == 25 && FreeScratch(exhausted) != null, "small capture after budget exhaustion acquires fresh scratch: " + reason);
            RequireEmptyScratch(FreeScratch(exhausted));
        }
        // Reflection is limited to the explicitly required private resource contract:
        // one free slot, zero captured values/counters, bounded retention. Geometry tests
        // above still execute the actual production admission and planning paths.
        private static object FreeScratch(NativeMutationFootprints adapter) => typeof(NativeMutationFootprints)
            .GetField("freeSession", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(adapter);
        private static void RequireEmptyScratch(object scratch)
        {
            Require(scratch != null, "bounded empty scratch is available");
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = scratch.GetType();
            foreach (string name in new[] { "dwords", "words", "bytes", "buildings", "Union", "liveSlots", "compounds", "squares" })
            {
                object value = type.GetField(name, fields).GetValue(scratch);
                Require(value == null || ((System.Collections.ICollection)value).Count == 0, "returned scratch clears " + name);
            }
            foreach (string name in new[] { "reads", "buildingsRead" })
                Require((int)type.GetField(name, fields).GetValue(scratch) == 0, "returned scratch resets " + name);
            Require((int)type.GetField("indexedLimit", fields).GetValue(scratch) == 1 &&
                !(bool)type.GetField("compoundsIndexed", fields).GetValue(scratch) && type.GetField("cleanupSpill", fields).GetValue(scratch) == null,
                "returned scratch resets lazy indexes and mutable spill");
            var context = (RescueFootprintContext)type.GetField("Context", fields).GetValue(scratch);
            Require(context.BrushCache.Count == 0 && context.BrushSearches == 0 && context.BrushCacheHits == 0 && context.BrushNodes == 0,
                "returned scratch clears brushes and counters");
        }

        private static void DenseConstruction()
        {
            var memory = new Memory();
            const int buildingCount = 1600;
            for (int id = 1; id <= buildingCount; id++) memory.AddBuilding(id, eStructs.STRUCT_HOVEL, 60, 60, 1, 0);
            memory.AddBuilding(buildingCount + 1, eStructs.STRUCT_HOPSFARM, 70, 70, 1, 123);
            memory.AddBuilding(buildingCount + 2, eStructs.STRUCT_HOVEL, 85, 85, 1, 123);
            for (int i = 0; i < 24; i++) memory.Words[Memory.Record(buildingCount + 1) + 0x1C8 + i * 4] = Memory.Tile(70, 70);
            memory.Words[Memory.Record(buildingCount + 1) + 0x1C8 + 35 * 4] = Memory.Tile(16, 20);
            memory.Flags[Memory.Tile(16, 20)] = 0x04000000;
            memory.Flags[Memory.Tile(77, 77)] = 4;
            var frame = new int[63];
            for (int i = 0; i < 61; i++) frame[i] = Memory.Tile(10 + i, 20);
            frame[61] = Memory.Tile(76, 77);
            frame[62] = frame[0]; // Overlapping cleanup, including an identical anchor.
            var adapter = new NativeMutationFootprints(memory, new RescueFootprintBudget(2048, 131072));
            for (int i = 0; i < 32; i++)
            {
                int reads = memory.ReadCount;
                Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, frame, out var waiting, out var cost, out _,
                    AivBuildStepState.Built, 1 + i) && waiting.Count == 0 && cost.NativeReads == 0 && memory.ReadCount == reads,
                    "ordered built frame waiting for cooldown does not scan terrain or buildings");
            }
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_DRAWBRIDGE, 0, frame, out var retry, out _, out _,
                AivBuildStepState.RetryPending, 1) && retry.Count == 0, "ordinary building retry with delay skips capture");
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, frame, out var restricted, out _, out _,
                restrictedMode: 1) && restricted.Count == 0, "restricted mode skips non-hovel work");
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_HOVEL, 0, new[] { frame[0] }, out var hovel, out _, out _,
                restrictedMode: 1) && hovel.Count > 0, "restricted mode admits hovels");
            // 51790's two classifier paths converge at521C8 for all six stairs. Delayed
            // Built frames only decrement a byte; zero-delay/Pending frames still reach writers.
            foreach (var mapper in new[] { eMappers.MAPPER_STAIR1, eMappers.MAPPER_STAIR2, eMappers.MAPPER_STAIR3,
                eMappers.MAPPER_STAIR4, eMappers.MAPPER_STAIR5, eMappers.MAPPER_STAIR6 })
            {
                foreach (int delay in new[] { 1, 255 })
                {
                    int reads = memory.ReadCount;
                    Require(adapter.TryPlanAivFieldsForOfflineFixture(mapper, 0, new[] { frame[0] }, out var stair, out var cost, out _,
                        AivBuildStepState.Built, delay) && stair.Count == 0 && cost.NativeReads == 0 && memory.ReadCount == reads,
                        "built stair cooldown skips all footprint reads " + mapper + "/" + delay);
                }
                Require(adapter.TryPlanAivFieldsForOfflineFixture(mapper, 0, new[] { frame[0] }, out var readyStair, out _, out _,
                    AivBuildStepState.Built, 0) && readyStair.Count > 0, "zero-delay built stair retains its writer envelope " + mapper);
                Require(adapter.TryPlanAivFieldsForOfflineFixture(mapper, 0, new[] { frame[0] }, out var pendingStair, out _, out _,
                    AivBuildStepState.Pending, 1) && pendingStair.Count > 0, "Pending stair is not skipped for a nonzero delay " + mapper);
                int restrictedReads = memory.ReadCount;
                Require(adapter.TryPlanAivFieldsForOfflineFixture(mapper, 0, new[] { frame[0] }, out var restrictedStair, out _, out _,
                    AivBuildStepState.Pending, 0, restrictedMode: 1) && restrictedStair.Count == 0 && memory.ReadCount == restrictedReads,
                    "restricted-mode stair remains a geometry no-op " + mapper);
            }
            int anchor = Memory.Tile(60, 60);
            memory.Layer[anchor] = 1;
            int before = memory.ReadCount;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_HOVEL, 0, new[] { anchor }, out hovel, out _, out _,
                AivBuildStepState.Built) && hovel.Count == 0 && memory.ReadCount - before == 2,
                "already built structure checks only the live layer and type");
            memory.Layer.Remove(anchor);
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_HOVEL, 0, new[] { anchor }, out hovel, out _, out _,
                AivBuildStepState.Built) && hovel.Count > 0, "removed structure is observed on its next build attempt");
            foreach (var state in new[] { AivBuildStepState.Built, AivBuildStepState.RetryPending })
            {
                Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, frame, out var tiles, out var cost, out string reason, state) &&
                    Contains(tiles, 8, 18) && Contains(tiles, 72, 22) && Contains(tiles, 85, 85) && !Contains(tiles, 60, 60),
                    "eligible ordered frame retains local and distant closures: " + reason);
                Require(cost.NativeReads < 4 * buildingCount && cost.BuildingSlots == buildingCount + 2,
                    "one sparse slot scan across a dense ordered frame; reads=" + cost.NativeReads + " slots=" + cost.BuildingSlots);
            }
            memory.Flags.Remove(Memory.Tile(16, 20));
            for (int y = 18; y <= 22; y++)
                for (int x = 10; x < 40; x++) memory.Flags[Memory.Tile(x, y)] = 4;
            Require(adapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, frame, out var densePrep, out _, out _) &&
                Contains(densePrep, 85, 85), "dense prep queries include the matched farm's distant compound link");

            var farms = new Memory();
            for (int id = 1; id <= buildingCount; id++) farms.AddBuilding(id, eStructs.STRUCT_APPLEFARM, 70, 70, 1, 0);
            farms.Flags[Memory.Tile(20, 20)] = 4;
            var farmAdapter = new NativeMutationFootprints(farms, new RescueFootprintBudget(2048, 131072));
            Require(farmAdapter.TryPlanAivFieldsForOfflineFixture(eMappers.MAPPER_WALL, 0, new[] { Memory.Tile(20, 20) },
                out var sparsePrep, out var farmCost, out string farmReason) && sparsePrep.Count == 25 && farmCost.NativeReads < 6 * buildingCount &&
                farms.ReadCount < 5 * buildingCount,
                "single prep marker uses bounded work even with many unrelated farms: " + farmReason + " work=" + farmCost.NativeReads);
        }
        private static WorldMutationContext Mutation(WorldMutationSource source, params long[] args)
        { return (WorldMutationContext)Activator.CreateInstance(typeof(WorldMutationContext), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { source, 1L, 0L, 1L, 7L, 9L, args }, null); }
        private static bool Contains(IList<RescueTile> cells, int x, int y)
        { foreach (var cell in cells) if (cell.X == x && cell.Y == y) return true; return false; }
        private static void Require(bool condition, string detail)
        { checks++; if (!condition) throw new Exception("NativeMutationFootprintsFixture: " + detail); }
        private sealed class Memory : IRescueFootprintMemory
        {
            internal readonly Dictionary<int, int> Words = new Dictionary<int, int>();
            internal readonly Dictionary<int, int> Layer = new Dictionary<int, int>();
            internal readonly Dictionary<int, int> Flags = new Dictionary<int, int>();
            internal readonly HashSet<int> Inactive = new HashSet<int>();
            internal int BuildingReads;
            internal int ReadCount;
            internal Action BeforeRead;
            private void NotifyRead()
            {
                ReadCount++;
                Action callback = BeforeRead; BeforeRead = null;
                callback?.Invoke();
            }
            internal static int Row(int y) => y * 100 + y * y;
            internal static int Tile(int x, int y) => Row(y) + x;
            internal static int Record(int id) => 0x64CCC0C + id * 0x32C;
            internal Memory()
            {
                Words[NativeMutationFootprints.BuildingManagerRva + 0x50] = 1;
                int[] count = { 0, 1, 5, 13, 25, 41, 85, 145, 313, 545 };
                for (int i = 0; i < count.Length; i++) Words[0x2D1C38 + i * 4] = count[i];
                int[] points = { 2, 0, 2, 1, 2, 2, 2, 3, 2, 4, 0, 2, 1, 2, 3, 2, 4, 2 };
                for (int i = 0; i < points.Length; i++) Words[0x2D3060 + i * 4] = points[i];
                for (int size = 1; size <= 13; size++) for (int i = 0; i < size * size; i++)
                { Words[0x8DDCC0 + (size * 169 + i) * 24] = i / size; Words[0x8DDCC4 + (size * 169 + i) * 24] = i % size; }
                Words[0x2D2E54] = -1; Words[0x2D2E54 + 2 * 8] = 0; Words[0x2D2E54 + 4 * 8] = 1; Words[0x2D2E54 + 6 * 8] = 0;
                // Exact static table contents independently read from the audited canonical PE.
                int[] doors = { 2,7,3,7,4,7,7,4,7,3,7,2,4,-1,3,-1,2,-1,-1,2,-1,3,-1,4,2,7,3,7,4,7,7,4,7,3,7,2,4,-1,3,-1,2,-1,-1,2,-1,3,-1,4,4,11,5,11,6,11,11,6,11,5,11,4,6,-1,5,-1,4,-1,-1,4,-1,5,-1,6 };
                int[] camps = { 0,8,8,0,0,-8,-8,0,0,8,8,0,0,-8,-8,0,2,12,12,2,2,-12,-12,2 };
                int[] goods = { 7,2,2,-5,-5,0,0,7,7,2,2,-5,-5,0,0,7,11,6,6,-5,-5,0,0,11 };
                for (int i = 0; i < doors.Length; i++) Words[0x2D30F0 + i * 4] = doors[i];
                for (int i = 0; i < camps.Length; i++) Words[0x2D3210 + i * 4] = camps[i];
                for (int i = 0; i < goods.Length; i++) Words[0x2D3270 + i * 4] = goods[i];
            }
            internal void AddBuilding(int id, eStructs type, int x, int y, int size, int compound)
            {
                int rva = Record(id);
                Words[rva + 0xD0] = 2; Words[rva + 0xD2] = (int)type; Words[rva + 0xD6] = 1; Words[rva + 0xD8] = id + 100;
                Words[rva + 0xEE] = x; Words[rva + 0xF0] = y; Words[rva + 0xF8] = size; Words[rva + 0x2A8] = compound;
                Words[NativeMutationFootprints.BuildingManagerRva + 0x50] = id + 1;
            }
            public int Int32(int rva)
            {
                NotifyRead();
                if (Words.TryGetValue(rva, out int value)) return value;
                if (rva >= 0x402FF2C && rva < 0x402FF2C + 800 * 12 && (rva - 0x402FF2C) % 12 == 0) return Row((rva - 0x402FF2C) / 12);
                if (rva >= NativeMutationFootprints.TileManagerRva && rva < NativeMutationFootprints.TileManagerRva + 800 * 32)
                {
                    int index = rva - NativeMutationFootprints.TileManagerRva, y = index / 32, direction = index % 32 / 4;
                    return direction == 0 ? Row(y - 1) - Row(y) : direction == 2 ? 1 : direction == 4 ? Row(y + 1) - Row(y) : direction == 6 ? -1 : throw new Exception("unexpected diagonal read");
                }
                if (rva >= 0x48F71B0 && rva < 0x48F71B0 + 320800 * 4) return Flags.TryGetValue((rva - 0x48F71B0) / 4, out value) ? value : 0;
                return 0;
            }
            public short Int16(int rva)
            {
                NotifyRead();
                if (rva >= 0x64CCC0C && rva < 0x64CCC0C + 4000 * 0x32C) BuildingReads++;
                if (Words.TryGetValue(rva, out int value)) return checked((short)value);
                if (rva >= 0x4B6AA50 && rva < 0x4B6AA50 + 320800 * 2) return Layer.TryGetValue((rva - 0x4B6AA50) / 2, out value) ? checked((short)value) : (short)0;
                if (rva >= 0x3AAE2A4 && rva < 0x3AAE2A4 + 320800 * 2)
                { int tile = (rva - 0x3AAE2A4) / 2; for (short y = 0; y < 800; y++) if (tile >= Row(y) && tile < Row(y) + 100) return y; throw new Exception("invalid packed tile"); }
                return 0;
            }
            public byte Byte(int rva)
            {
                NotifyRead();
                if (rva >= 0x3A11EA4 && rva < 0x3A11EA4 + 800 * 800)
                { int xy = rva - 0x3A11EA4, x = xy % 800, y = xy / 800; return x < 100 && y < 100 && !Inactive.Contains(Tile(x, y)) ? (byte)1 : (byte)0; }
                return Words.TryGetValue(rva, out int value) ? checked((byte)value) : (byte)0;
            }
        }
    }
}
