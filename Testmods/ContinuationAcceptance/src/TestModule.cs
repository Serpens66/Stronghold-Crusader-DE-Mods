using System.IO;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using APIShared;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario s, string directory)
        {
            Runner.Register("Continuation.Track", step => GameSteps.Do(() => Track(step.Arg(0, ""))));
            Runner.Register("Continuation.Roster", Roster);
            Runner.Register("Continuation.Advantage", step => GameSteps.Do(() => Advantage(step.Int(0))));
            Runner.Register("Continuation.Save", Save);
            Runner.Register("Continuation.Reload", Reload);
            Runner.Register("Continuation.Verify", step => GameSteps.Do(Verify));
        }

        private static IntPtr module;
        private static string savePath;

        private static IEnumerable<Wait> Save(Step step)
        {
            string directory = Path.GetFullPath(ConfigSettings.GetSavesPath());
            // The runner only archives and removes this exact run-bound pattern.
            string name = "ProductionAcceptance-" + AcceptLog.RunId + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".sav";
            string path = Path.Combine(directory, name);
            Runner.Require(!File.Exists(path), "Refusing to overwrite an existing save: " + name);
            var location = CameraControls2D.instance.getScreenXYForSaveCentring(
                (int)((float)(UnityEngine.Screen.width / 64) / PerfectPixelWithZoom.instance.getZoom()),
                (int)((float)(UnityEngine.Screen.height / 16) / PerfectPixelWithZoom.instance.getZoom()));
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Runner.Require(EngineInterface.SaveSaveGame(path, location.x, location.y, centreX, centreY, false, false, false), "native save writer reported failure");
            Runner.Require(File.Exists(path) && new FileInfo(path).Length > 0, "native save file missing");
            savePath = path;
            AcceptLog.Info("CONTINUATION_SAVE path=" + path);
            yield return new Delay(500);
        }

        private static IEnumerable<Wait> Reload(Step step)
        {
            Runner.Require(savePath != null, "missing reference save");
            foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { savePath, "", step.Arg(0, "") } })) yield return wait;
        }
        private static void Track(string role)
        {
            const string hash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
            foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
            {
                if (!string.Equals(m.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase)) continue;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var file = File.OpenRead(m.FileName))
                    Runner.Require(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == hash, "native layout changed");
                module = m.BaseAddress;
            }
            Runner.Require(module != IntPtr.Zero, "native module unavailable");
            Runner.Require(FrameworkPlugin.Missions.TryRegisterObserver("continuation-load", null, null,
                Loaded, out var diagnostic), "Cannot monitor native load: " + diagnostic);
            multiplayer = role.Length != 0;
            if (role == "clean-host") testColour = GM.GM_BODY_CHICKEN;
            if (role == "clean-client") testColour = GM.GM_BODY_CHICKEN_BROWN;
            expectRepair = role == "host" || role == "client";
            if (multiplayer)
                Runner.Require(APIShared.Multiplayer.MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid,
                    "continuation", () => BeforeRepair(role == "client"), AfterRepair, out string error), error);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "continuation", Tick, out string why), why);
        }

        private static IEnumerable<Wait> Roster(Step step)
        {
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var list = (Noesis.ListView)GameSteps.Read(typeof(FRONT_Multiplayer), lobby, "RefFileLists", BindingFlags.Instance);
            var map = ((IEnumerable)list.ItemsSource).OfType<FileRow>().Single(f => f.fileHeader != null &&
                !f.fileHeader.userMap && f.fileHeader.maxPlayers == 8 &&
                Path.GetFileName(f.fileHeader.filePath).Equals("AcrossTheStream.map", StringComparison.OrdinalIgnoreCase));
            list.SelectedItem = map;
            yield return new Delay(800);
            var header = (FileHeader)GameSteps.Read(typeof(FRONT_Multiplayer), lobby, "selectedMPHeader", BindingFlags.Instance);
            Runner.Require(header.filePath == map.fileHeader.filePath, "wrong map");
        }

        private static bool multiplayer, expectRepair, repairStarted, repairFinished;
        private static int dangerCell, priorDanger;

        private static unsafe void Advantage(int expected)
        {
            lock (WorldActions.Engine())
                Runner.Require(*(int*)((byte*)module + 0x87ECAD0) == expected, "wrong advantage");
        }

        private static int repairTick, repairCursor, repairWord;
        private static int[] repairCells;

        private static unsafe int[] ReadCells(byte* image)
        {
            var result = new int[Cells * offsets.Length];
            for (int i = 0; i < Cells; i++)
                for (int j = 0; j < offsets.Length; j++)
                    result[i * offsets.Length + j] = *(int*)(image + Grid + i * Stride + offsets[j]);
            return result;
        }

        // Chores can run inside a tick, after simulation RNG has already advanced.
        // Compare both ends of the pause directly, separately from tick entries.
        private static unsafe void Boundary(bool start)
        {
            byte* image = (byte*)module;
            int tick = *(int*)(image + 0x3665F58);
            int cursor = *(int*)(image + 0x856A6D0 + 0x9C48);
            int word = *(ushort*)(image + 0x856A6D0 + 2);
            int[] current = ReadCells(image);
            if (start)
            {
                if (repairCells != null || !expectRepair || compared[2] == 0)
                    failure = failure ?? "unexpected repair";
                repairTick = tick;
                repairCursor = cursor;
                repairWord = word;
                repairCells = current;
                repairUnits = ReadUnits(out _);
                repairEconomy = ReadEconomy();
            }
            else
            {
                var differences = new HashSet<string>();
                var resumed = ReadUnits(out _);
                CheckOwnership(repairUnits, resumed, repairEconomy, ReadEconomy(), "repair");
                CompareUnits(repairUnits, resumed, (key, details) =>
                {
                    if (differences.Add(key)) AcceptLog.Info($"PAUSE_DELTA tick={tick} {key} {details}");
                });
                AcceptLog.Info($"PAUSE_UNITS tick={tick} count={repairUnits.Length} differences={differences.Count}");
            }
            int changes = 0;
            for (int i = 0; i < current.Length; i++)
                if (current[i] != repairCells[i]) changes++;
            AcceptLog.Info($"BOUNDARY start={start} tick={tick} cursor={cursor} word={word} sectorChanges={changes}");
            if (tick != repairTick || cursor != repairCursor || word != repairWord)
                failure = failure ?? "repair changed state while paused";
        }

        // Test a real repair. Perturb one existing danger cell on the client only.
        private static unsafe void BeforeRepair(bool client)
        {
            Boundary(true);
            byte* grid = (byte*)module + Grid;
            for (int i = 0; i < Cells; i++)
            {
                int* value = (int*)(grid + i * Stride + Danger);
                if (*value <= 0) continue;
                dangerCell = i;
                priorDanger = *value;
                if (client) *value = 0;
                repairStarted = true;
                AcceptLog.Info($"REPAIR cell={i} danger={priorDanger}->{*value}");
                return;
            }
        }

        private static unsafe void AfterRepair()
        {
            Boundary(false);
            int value = *(int*)((byte*)module + Grid + dangerCell * Stride + Danger);
            repairFinished = repairStarted && value == priorDanger;
            AcceptLog.Info($"REPAIRED cell={dangerCell} danger={value} ok={repairFinished}");
        }

        private const int Grid = 0x3395E10, Stride = 0xA0, Cells = 80 * 80, Danger = 0x34;
        private struct UnitSnapshot
        {
            public uint Serial, Owner;
            public ushort Transform;
            public ushort Life, Role, Progress, Selectable, Forward, Projectile;
            public byte Marker;
            public bool Job => Kind == (ushort)eChimps.CHIMP_TYPE_PEASANT && Transform != 0;
            public bool SameJob(UnitSnapshot other) =>
                Transform == other.Transform && Life == other.Life && Role == other.Role &&
                State == other.State && Progress == other.Progress && Selectable == other.Selectable &&
                Forward == other.Forward && Marker == other.Marker && Projectile == other.Projectile;
            public ushort Slot, Kind, Tribe, X, Y, TargetX, TargetY, State, Speed;
            public override string ToString() =>
                $"{Slot}/{Serial} kind={Kind}->{Transform} owner={Owner} herd={Tribe} at={X},{Y} target={TargetX},{TargetY} state={State} speed={Speed} job={Life}/{Role}/{Progress}/{Selectable}/{Forward}/{Marker}/{Projectile}";
        }

        private sealed class Frame
        {
            internal UnitSnapshot[] Units;
            internal int AnimalCount;
            internal ulong[] SectorSamples;
            internal int Cursor, Word;
            internal int[] Economy;
        }

        private static readonly Dictionary<int, Frame>[] frames =
            { new Dictionary<int, Frame>(), new Dictionary<int, Frame>() };
        private static readonly int[] offsets = { 0, 4, 12, 40, 44, 48, 52, 72 };
        private static readonly int[] compared = new int[4];
        private static readonly int[] last = new int[4];
        private static readonly HashSet<string> reported = new HashSet<string>();
        private static string failure;
        private static bool seeded;

        private static UnitSnapshot[] repairUnits;
        private static GM? testColour;

        // The clean pair must load with different cosmetic bytes and without repair.
        // Set only established chicken materials during the first save window.
        private static void ColourFixture(bool verify)
        {
            int count = 0;
            foreach (ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
            {
                if (u.r_AliveState != AliveState.IsAlive || u.r_GlobalId == 0 ||
                    u.r_UnitChimp != eChimps.CHIMP_TYPE_CHICKEN ||
                    (u.r_GameMaterialIndex != GM.GM_BODY_CHICKEN &&
                     u.r_GameMaterialIndex != GM.GM_BODY_CHICKEN_BROWN)) continue;
                if (!verify) u.r_GameMaterialIndex = testColour.Value;
                if (u.r_GameMaterialIndex == testColour.Value) count++;
            }
            if (!verify) return;
            AcceptLog.Info($"COLOUR_LOAD expected={testColour} count={count}");
            Runner.Require(count > 0, "missing local chicken colour after load");
        }
        private static int[] repairEconomy;
        private static int loadChecks;

        private static unsafe int[] ReadEconomy()
        {
            var result = new int[GamePlayerManagerAPI.MAX_PLAYERS * 6];
            for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
            {
                if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(p, out var r) || r == null) continue;
                int j = (p - 1) * 6;
                result[j] = (int)r->r_TotalGoodsGold;
                result[j + 1] = (int)r->r_TotalGoodsWoodPlanks;
                result[j + 2] = (int)r->r_TotalGoodsStoneBlocks;
                result[j + 3] = (int)r->r_TotalGoodsIronIngots;
                result[j + 4] = (int)r->r_AIPendingMarketPurchaseAmountGold;
                result[j + 5] = (int)r->r_AICombatRecruitmentMode;
            }
            return result;
        }

        // A save made after tick N corresponds to the next tick entry in
        // uninterrupted play. Unity may publish its first observed tick later.
        private static unsafe void Loaded(MissionLifecycleNotification note)
        {
            if (note.Phase != MissionInitializationPhase.NativeLoaded || note.Context.SessionId <= 1) return;
            try
            {
                lock (WorldActions.Engine())
                {
                    int tick = *(int*)((byte*)module + 0x3665F58);
                    Frame reference = frames[0][tick + 1];
                    if (testColour.HasValue) ColourFixture(true);
                    CheckOwnership(reference.Units, ReadUnits(out _), reference.Economy, ReadEconomy(), "load");
                    loadChecks++;
                    AcceptLog.Info($"LOAD_CHECK tick={tick} reference={tick + 1} checks={loadChecks}");
                }
            }
            catch (Exception ex) { failure = failure ?? ex.ToString(); }
        }

        // Compare stocks and existing jobs at the transition itself. A new
        // civilian job for a previously idle peasant is not a lost order.
        private static void CheckOwnership(UnitSnapshot[] before, UnitSnapshot[] after, int[] stocks, int[] restored, string phase)
        {
            for (int i = 0; i < stocks.Length; i++)
            {
                if (stocks[i] == restored[i] || i % 6 == 5) continue;
                failure = failure ?? $"{phase} player={i / 6 + 1} stock={i % 6} {stocks[i]} vs {restored[i]}";
            }
            int jobs = 0;
            int j = 0;
            foreach (var u in before)
            {
                while (j < after.Length && after[j].Slot < u.Slot) j++;
                if (j == after.Length || after[j].Slot != u.Slot || after[j].Serial != u.Serial ||
                    after[j].Owner != u.Owner || after[j].Kind != u.Kind)
                {
                    failure = failure ?? $"{phase} lost or replaced unit {u}";
                    continue;
                }
                if (!u.Job) continue;
                jobs++;
                if (!u.SameJob(after[j]))
                    failure = failure ?? $"{phase} lost job {u} vs {after[j]}";
            }
            if (before.Length != after.Length) failure = failure ?? $"{phase} roster {before.Length} vs {after.Length}";
            AcceptLog.Info($"OWNERSHIP {phase} units={before.Length} jobs={jobs} failure={failure}");
        }

        // Compare these samples between peers of this same run only. Never
        // require the RNG of a different playthrough to match.
        private static void PeerSample(int tick, Frame frame)
        {
            ulong hash = 14695981039346656037UL;
            void Add(uint value) => hash = unchecked((hash ^ value) * 1099511628211UL);
            Add((uint)frame.Cursor);
            Add((uint)frame.Word);
            foreach (int value in frame.Economy) Add((uint)value);
            foreach (var u in frame.Units)
            {
                Add(u.Slot); Add(u.Serial); Add(u.Owner); Add(u.Kind); Add(u.Transform);
                if (u.Job)
                {
                    Add(u.Life); Add(u.Role); Add(u.Progress); Add(u.Selectable);
                    Add(u.Forward); Add(u.Marker); Add(u.Projectile);
                }
                Add(u.Tribe); Add(u.State); Add(u.X); Add(u.Y); Add(u.TargetX); Add(u.TargetY); Add(u.Speed);
            }
            foreach (ulong value in frame.SectorSamples)
            {
                Add((uint)value);
                Add((uint)(value >> 32));
            }
            // Run-Paired compares OBSERVE payloads for matching (tick,label)
            // across computers, separately from the local reference trace.
            AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session=2 tick={tick} label=continuation hash={hash:X16}");
        }


        private static UnitSnapshot[] ReadUnits(out int animalCount)
        {
            animalCount = 0;
            var snapshots = new List<UnitSnapshot>(2400);
            var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int i = 0; i < units.Length; i++)
            {
                ref var u = ref units[i];
                bool converting = u.r_AliveState == AliveState.Unknown &&
                    u.r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && u.r_TransformIntoUnitOfType != 0;
                if (u.r_GlobalId == 0 || (u.r_AliveState != AliveState.IsAlive && !converting)) continue;
                bool animal = true;
                switch (u.r_UnitChimp)
                {
                    case eChimps.CHIMP_TYPE_DEER:
                    case eChimps.CHIMP_TYPE_LION:
                    case eChimps.CHIMP_TYPE_RABBIT:
                    case eChimps.CHIMP_TYPE_CAMEL:
                    case eChimps.CHIMP_TYPE_GOAT:
                    case eChimps.CHIMP_TYPE_HYENA:
                    case eChimps.CHIMP_TYPE_CROCODILE: break;
                    case eChimps.CHIMP_TYPE_QUARRY_OX:
                    case eChimps.CHIMP_TYPE_TRADER_HORSE:
                    case eChimps.CHIMP_TYPE_CROW:
                    case eChimps.CHIMP_TYPE_SEAGULL:
                    case eChimps.CHIMP_TYPE_COW:
                    case eChimps.CHIMP_TYPE_DOG:
                    case eChimps.CHIMP_TYPE_CHICKEN:
                    case eChimps.CHIMP_TYPE_WAR_DOG:
                    case eChimps.CHIMP_TYPE_BURNING_ANIMAL_BIG:
                    case eChimps.CHIMP_TYPE_BURNING_ANIMAL_SMALL: break;
                    default: animal = false; break;
                }
                if (animal) animalCount++;
                snapshots.Add(new UnitSnapshot {
                    Owner = (uint)u.r_ControllableForPlayerId, Transform = (ushort)u.r_TransformIntoUnitOfType,
                    Life = (ushort)u.r_AliveState, Role = u.r_AITribeRole, Progress = u.r_TimeSinceDeathTicker,
                    Selectable = u.r_SelectionAllowed, Forward = u.N0000026E, Marker = u.UnknownRelevant2_2,
                    Projectile = u.r_IsKilledByProjectile,
                    Serial = u.r_GlobalId, Slot = (ushort)(i + 1), Kind = (ushort)u.r_UnitChimp, Tribe = u.r_TribeId,
                    X = u.r_CurrentTilePositionX, Y = u.r_CurrentTilePositionY,
                    TargetX = u.r_TargetTilePositionX, TargetY = u.r_TargetTilePositionY,
                    State = u.r_AIState, Speed = animal ? u.r_CurrentSpeed : (ushort)0
                });
            }
            return snapshots.ToArray();
        }

        // Keep individual cells only across the repair itself. Retaining
        // 51,200 integers per reference tick would cost over 110 MiB in MP.
        private static unsafe ulong[] SampleSectors(byte* image)
        {
            var samples = new ulong[offsets.Length];
            for (int j = 0; j < offsets.Length; j++)
            {
                byte* column = image + Grid + offsets[j];
                ulong value = 14695981039346656037UL;
                for (int i = 0; i < Cells; i++)
                    value = unchecked((value ^ *(uint*)(column + i * Stride)) * 1099511628211UL);
                samples[j] = value;
            }
            return samples;
        }

        private static unsafe void Tick(int tick)
        {
            try
            {
                var world = FrameworkPlugin.Missions.Current;
                int session = checked((int)world.SessionId);
                byte* image = (byte*)module;
                byte* rng = image + 0x856A6D0;
                if (!seeded)
                {
                    Runner.Require(session == 1 && tick == 2 && *(int*)(rng + 0x9C48) == 2, "wrong initial RNG phase");
                    // Reproduce SP 715. Never reseed on load or repair.
                    uint state = multiplayer ? 1798677692u : 1798722989u;
                    *(uint*)(rng + 4) = state;
                    for (int i = 0; i < 20000; i++)
                    {
                        state = unchecked(state * 214013u + 2531011u);
                        ((ushort*)(rng + 8))[i] = (ushort)((state >> 16) & 32767);
                    }
                    *(short*)rng = *(short*)(rng + 2) = ((short*)(rng + 8))[1];
                    seeded = true;
                }
                if (tick < 320 || tick > (multiplayer ? 900 : 520)) return;
                Runner.Require(last[session] == 0 || last[session] + 1 == tick, "tick gap");
                last[session] = tick;
                if (testColour.HasValue && session == 1 && tick <= 500) ColourFixture(false);
                var snapshots = ReadUnits(out int animalCount);
                var f = new Frame {
                    Cursor = *(int*)(rng + 0x9C48), Word = *(ushort*)(rng + 2),
                    Units = snapshots, AnimalCount = animalCount, SectorSamples = SampleSectors(image)
                };
                f.Economy = ReadEconomy();
                if (multiplayer && session == 2 && tick % 20 == 0) PeerSample(tick, f);
                if (session == 1 || !multiplayer && session == 2) frames[session - 1].Add(tick, f);
                if (session == 1) return;
                if (compared[session] == 0)
                    AcceptLog.Info($"BEGIN session={session} tick={tick} animals={animalCount} units={snapshots.Length} cursor={f.Cursor}");
                compared[session]++;
                Compare(session, tick, frames[0][tick], f, "continue");
                if (session == 3 && frames[1].TryGetValue(tick, out var first))
                {
                    compared[0]++;
                    Compare(session, tick, first, f, "repeat");
                }
            }
            catch (Exception ex) { failure = failure ?? ex.ToString(); }
        }

        // Different decisions once time advances are diagnostic. Only the
        // actual load/repair boundaries and synchronized peers are assertions.
        private static void Compare(int session, int tick, Frame a, Frame b, string test)
        {
            void Report(string key, string details)
            {
                if (!reported.Add(session + test + key)) return;
                string msg = $"TRACE_DELTA {test} load={session} tick={tick} {key} {details}";
                AcceptLog.Info(msg);
            }
            for (int i = 0; i < a.Economy.Length; i++)
                if (a.Economy[i] != b.Economy[i])
                    Report("economy", $"player={i/6+1} field={i%6} {a.Economy[i]} vs {b.Economy[i]}");
            if (a.Cursor != b.Cursor || a.Word != b.Word) Report("rng", $"{a.Cursor}/{a.Word} vs {b.Cursor}/{b.Word}");
            for (int j = 0; j < offsets.Length; j++)
                if (a.SectorSamples[j] != b.SectorSamples[j])
                    Report($"sector+{offsets[j]:X}", "changed");
            CompareUnits(a.Units, b.Units, Report);
        }

        // Slots are in ascending order. A spawn must not shift all subsequent
        // comparisons or hide a later change to an unrelated unit.
        private static void CompareUnits(UnitSnapshot[] a, UnitSnapshot[] b, Action<string, string> report)
        {
            if (a.Length != b.Length) report("count", $"{a.Length} vs {b.Length}");
            int left = 0, right = 0;
            while (left < a.Length || right < b.Length)
            {
                if (right == b.Length || left < a.Length && a[left].Slot < b[right].Slot)
                {
                    report("missing", a[left++].ToString());
                    continue;
                }
                if (left == a.Length || b[right].Slot < a[left].Slot)
                {
                    report("added", b[right++].ToString());
                    continue;
                }
                UnitSnapshot x = a[left++], y = b[right++];
                if (x.Serial != y.Serial)
                {
                    report("identity", $"{x} vs {y}");
                    continue;
                }
                if (x.Kind != y.Kind || x.Tribe != y.Tribe || x.Owner != y.Owner)
                    report("assignment", $"{x} vs {y}");
                if (x.Transform != y.Transform) report("transform", $"{x} vs {y}");
                if (x.State != y.State) report("state" + x.Kind, $"{x} vs {y}");
                if (x.TargetX != y.TargetX || x.TargetY != y.TargetY) report("target" + x.Kind, $"{x} vs {y}");
                if (x.X != y.X || x.Y != y.Y || x.Speed != y.Speed)
                    report("motion" + x.Kind, $"{x} vs {y}");
            }
        }

        private static void Verify()
        {
            AcceptLog.Info($"COVERAGE first={compared[2]} second={compared[3]} repeat={compared[0]}");
            Runner.Require(loadChecks == (multiplayer ? 1 : 2), "missing native load checks: " + failure);
            Runner.Require(failure == null, failure ?? "");
            if (multiplayer)
            {
                Runner.Require(compared[2] >= 100 && frames[0][last[2]].AnimalCount > 0 &&
                    (!expectRepair || last[2] - repairTick >= 100) &&
                    expectRepair == repairFinished && expectRepair == repairStarted, "missing comparison or repair");
                return;
            }
            Runner.Require(compared[0] >= 100 && frames[0][387].AnimalCount >= 2000, "missing reference window");
        }
    }
}
