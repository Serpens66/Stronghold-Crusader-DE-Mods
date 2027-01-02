using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        // SP only. The launch settings are supplied before Skirmish.Open. No ticks during the artificial paths.
        private static IEnumerable<Wait> GroupDecisionSeries(Step step)
        {
            string dll = Path.Combine(BepInEx.Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                "Plugins", "x86_64", "CrusaderDE.dll");
            Runner.Require(string.Equals(Shared.DebugLogHelper.GetFileSha256(dll),
                "fbcb93195fc7efca9bdac5204852efdd76f9818f59a6711750d77c9cef2831e2", StringComparison.OrdinalIgnoreCase),
                "group decision fixture requires the audited FBCB9319 image");
            PrepareRegressionWallReference();
            var tiles = GameTileManagerAPI.Instance;
            (int X, int Y) site = default;
            lock (WorldActions.Engine())
            {
                int mid = GameTileManagerAPI.MAX_WIDTH/2;
                for (int y = mid-70; y < mid+70 && site == default; y++)
                for (int x = mid-70; x < mid+70 && site == default; x++)
                {
                    if (!IsFreeGround(x, y)) continue;
                    int h = tiles.GetTileHeight(tiles.GetTileId(x, y));
                    if (Enumerable.Range(y - 4, 15).All(row => Enumerable.Range(x - 9, 20).All(col =>
                        IsFreeGround(col, row) && !IsGroupMoatTile(col, row) && tiles.GetTileHeight(tiles.GetTileId(col, row)) == h)))
                        site = (x, y);
                }
                Runner.Require(site != default, $"no flat group fixture site on map of size {tiles.GetCurrentMapSize()}");
                WithLadderBarrierBuildRange(() => GameBuildingManagerAPI.Instance.CreatePrefab(enemy, site.X, site.Y,
                    eMappers.MAPPER_GRANARY, BuildingScales.GetScale(eMappers.MAPPER_GRANARY), WorldActions.AutomaticSpriteVariation, true, true));
            }
            yield return new Until("hostile granary", () => RegressionBuildingGlobal(site) != 0);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X, site.Y));
            int tick = FrameworkPlugin.Ticks;
            yield return new Until("publish building", () => FrameworkPlugin.Ticks >= tick + 25);
            var recruits = new Queue<(int Id, uint Global)>();
            int building, first, second, hp;
            (int Id,uint Global,int X,int Y) witness;
            uint global;
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                building = BuildingIdAtRegressionTile(site);
                global = RegressionBuildingGlobal(site);
                Runner.Require(APIShared.Simulation.PeaceTimeState.TryGetActive(out bool peace) && !peace, "unexpected peace time");
            }
            if (step.Arg(0,"") == "physical")
            {
                foreach (Wait wait in ObserveGroupContacts(building,global,site)) yield return wait;
                yield break;
            }
            witness = default;
            for (int ordinal = 0;; ordinal++)
            {
                lock (WorldActions.Engine()) RunGroupDecisions(building, global, recruits, true, ordinal);
                if (recruits.Count == 0) break;
                tick = FrameworkPlugin.Ticks;
                yield return new Until("comparison members initialized", () => FrameworkPlugin.Ticks >= tick+12 ||
                    recruits.All(r => IsRegressionActorAlive(r.Id,r.Global)));
                lock (WorldActions.Engine())
                {
                    foreach (var r in recruits)
                        if (!IsRegressionActorAlive(r.Id,r.Global))
                            throw new StepFailure($"comparison {ordinal} expected {r.Id}/{r.Global} got {DescribeRegressionActor(r.Id)}");
                    var observed = RunGroupDecisions(building, global, recruits, false, ordinal);
                    if (observed.Item1 > 0) witness = observed;
                    Runner.Require(recruits.Count == 0, "recruit count mismatch");
                }
            }
            Runner.Require(witness.Id > 0, "missing second-order witness");
            tick = FrameworkPlugin.Ticks;
            yield return new Until("first following movement or timeout", () => FrameworkPlugin.Ticks >= tick+40 ||
                MatrixUnitTile(witness.Id,witness.Global) != (witness.X,witness.Y));
            lock (WorldActions.Engine())
            {
                var observed = MatrixUnitTile(witness.Id,witness.Global);
                AcceptLog.Info($"GROUP_DECISION V6.live start={witness.X},{witness.Y} observed={observed} ticks={FrameworkPlugin.Ticks-tick}");
                RemoveRegressionActor(witness.Id,witness.Global);
                first = SpawnRegressionActor(owner, (site.X - 5, site.Y), eChimps.CHIMP_TYPE_SWORDSMAN);
                second = SpawnRegressionActor(owner, (site.X - 5, site.Y + 2), eChimps.CHIMP_TYPE_KNIGHT);
            }
            yield return new Until("damage control actors initialized", () => IsAlive(first) && IsAlive(second));
            lock (WorldActions.Engine())
            {
                int tribe = AssignTargetLadderFixtureTribe(owner, first, second);
                hp = ReadRegressionBuildingHealth(building, global);
                Runner.Require(hp > 0 && GameTribeManagerAPI.Instance.AttackBuildingEx(tribe, building, (int)global), "flat control order");
            }
            tick = FrameworkPlugin.Ticks;
            yield return new Until("flat control damage", () => FrameworkPlugin.Ticks >= tick + 350 ||
                ReadRegressionBuildingHealth(building, global) < hp);
            lock (WorldActions.Engine())
            {
                int after = ReadRegressionBuildingHealth(building, global);
                AcceptLog.Info($"GROUP_DECISION V4.live hp={hp}>{after} ticks={FrameworkPlugin.Ticks-tick} ids={first},{second}");
                Runner.Require(after < hp, "flat control did not damage the granary");
            }
        }

        // Real on-map actors. Keep only the test stair under observation after the dispatch.
        private static IEnumerable<Wait> ObserveGroupContacts(int building, uint global, (int X,int Y) site)
        {
            const eChimps foot = eChimps.CHIMP_TYPE_SWORDSMAN, knight = eChimps.CHIMP_TYPE_KNIGHT,
                light = eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER, heavy = eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL;
            int x = site.X - 4, y = site.Y;
            var tiles = GameTileManagerAPI.Instance;
            int stair = tiles.GetTileId(x+2, y);
            int initialHealth = ReadRegressionBuildingHealth(building,global);
            foreach (var pair in new[]{(foot,knight),(knight,foot),(foot,light),(light,foot),(foot,heavy),(heavy,foot),(heavy,light)})
            {
                yield return new Until("spawn tiles clear", () => IsFreeGround(x,y) && IsFreeGround(x-1,y));
                int a, z;
                uint ag, zg;
                lock (WorldActions.Engine())
                {
                    a = SpawnRegressionActor(owner,(x,y),pair.Item1);
                    z = SpawnRegressionActor(owner,(x-1,y),pair.Item2);
                    ag = ReadRegressionActorIdentity(a);
                    zg = ReadRegressionActorIdentity(z);
                }
                yield return new Until("live pair initialized", () => IsRegressionActorAlive(a,ag) && IsRegressionActorAlive(z,zg));
                Action restore = null;
                string tag = $"V4.live{(int)pair.Item1}-{(int)pair.Item2}";
                try
                {
                    int start;
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(MatrixUnitTile(a,ag)==(x,y) && MatrixUnitTile(z,zg)==(x-1,y), "live attackers moved before dispatch");
                        int tribe = AssignTargetLadderFixtureTribe(owner,a,z);
                        restore = IssueStairOrder(building,global,initialHealth,tribe,a,z,x,y,stair,tag);
                        start = FrameworkPlugin.Ticks;
                    }
                    foreach (int duration in new[]{20,45,90,145,190,235,280,325,370,415})
                    {
                        yield return new Until("actual attack ticks", () => FrameworkPlugin.Ticks >= start+duration);
                        lock (WorldActions.Engine())
                        {
                            var p = MatrixUnitTile(a,ag);
                            var q = MatrixUnitTile(z,zg);
                            Runner.Require(p.HasValue && q.HasValue && tiles.GetTileHeight(stair) == tiles.GetTileHeight(tiles.GetTileId(x,y))+16,
                                "lost a live actor or test stair");
                            int hp = ReadRegressionBuildingHealth(building,global);
                            AcceptLog.Info($"GROUP_CONTACT {tag} t={FrameworkPlugin.Ticks-start} first={p.Value.X-x},{p.Value.Y-y} second={q.Value.X-x},{q.Value.Y-y} hp={hp}");
                            Runner.Require(hp > 0, "building destroyed during observation");
                            if (hp < initialHealth) break;
                        }
                    }
                }
                finally
                {
                    lock (WorldActions.Engine())
                    {
                        restore?.Invoke();
                        RemoveRegressionActor(a,ag);
                        RemoveRegressionActor(z,zg);
                    }
                }
                int tick = FrameworkPlugin.Ticks;
                yield return new Until("live actors removed", () => FrameworkPlugin.Ticks >= tick+5);
            }
        }

        private static unsafe Action IssueStairOrder(int building,uint global,int hp,int tribe,int a,int z,int x,int y,int stair,string tag)
        {
            Runner.Require(BuildingAccess.TryGetById(building,out GameBuilding* b,out _) && b!=null && b->r_GlobalId==global &&
                b->r_TilePositionXBegin==x+4 && b->r_TilePositionYBegin==y && b->r_OccupyTileGridSize==4 && hp>0, "live building identity");
            var tiles = GameTileManagerAPI.Instance;
            int Tile(int dx,int dy) => tiles.GetTileId(x+dx,y+dy);
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Runner.Require(image != IntPtr.Zero, "no native game module");
            byte* masks = (byte*)image+0x51890D0;
            byte* dirs = (byte*)image+0x312620;
            uint* flags = (uint*)((byte*)image+0x48F71B0);
            byte* height = (byte*)image+0x4DDD350;
            var saved = new Dictionary<int,byte>();
            for (int dy=-2;dy<=5;dy++)
            for (int dx=-2;dx<=9;dx++)
            {
                int t=Tile(dx,dy);
                saved.Add(t,masks[t]);
            }
            uint oldFlags=flags[stair];
            byte oldHeight=height[stair];
            void RestoreStair()
            {
                flags[stair]=oldFlags;
                height[stair]=oldHeight;
            }
            void Edge(int dx,int dy,int d)
            {
                masks[Tile(dx,dy)] |= dirs[d];
                masks[Tile(dx+(d==2?1:0),dy+(d==4?1:0))] |= dirs[(d+4)%8];
            }
            string Assignment(int id)
            {
                Runner.Require(UnitAccess.TryGetById(id,out GameUnit* u,out _) && UnitAccess.IsReallyAlive(u),"live member lost");
                return $"{id}.{(int)u->r_UnitChimp}:{u->r_AttackMoveToTargetTileX-x},{u->r_AttackMoveToTargetTileY-y}/{u->r_AI_ContextTargetBuildingTileId}/{u->r_PathPlanLength}";
            }
            try
            {
                b->r_CurrentHealth=(short)hp;
                foreach (int t in saved.Keys) masks[t]=0;
                Edge(-1,0,2);
                for (int i=0;i<3;i++) { Edge(i,0,2); Edge(i,2,2); }
                Edge(0,0,4); Edge(0,1,4);
                flags[stair]=0x900;
                height[stair]=(byte)(oldHeight+16);
                Runner.Require(GameTribeManagerAPI.Instance.AttackBuildingEx(tribe,building,(int)global),"live attack rejected");
                AcceptLog.Info($"GROUP_CONTACT {tag} t=0 first={Assignment(a)} second={Assignment(z)} hp={hp}");
                return RestoreStair;
            }
            catch { RestoreStair(); throw; }
            finally { foreach (var entry in saved) masks[entry.Key]=entry.Value; }
        }

        // Same contract as ManualUnitAttackDispatch, guarded by the DLL hash above.
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private unsafe delegate void GroupForecast(IntPtr manager, int leader, int target, int* x, int* y);

        private static unsafe (int,uint,int,int) RunGroupDecisions(int building, uint global, Queue<(int Id,uint Global)> recruits, bool prepare, int ordinal)
        {
            Runner.Require(BuildingAccess.TryGetById(building, out GameBuilding* b, out _) && b != null &&
                b->r_GlobalId == global && b->r_BuildingType == eStructs.STRUCT_GRANARY && b->r_OccupyTileGridSize == 4, "expected 4x4 granary");
            int x = b->r_TilePositionXBegin - 4, y = b->r_TilePositionYBegin, h = b->r_HeightElevation;
            var tiles = GameTileManagerAPI.Instance;
            var tribes = GameTribeManagerAPI.Instance;
            int Tile(int dx, int dy) => tiles.GetTileId(x + dx, y + dy);
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Runner.Require(image != IntPtr.Zero, "no game image");
            byte* module = (byte*)image;
            // FBCB9319 data layers, matching UnitCommandPathRuntime.State. Only the cells below are edited.
            uint* flags = (uint*)(module + 0x48F71B0);
            byte* masks = module + 0x51890D0;
            byte* directions = module + 0x312620;
            byte* height = module + 0x4DDD350;
            ushort* region = (ushort*)(module + 0x50EC690);
            byte* available = module + 0x3A11EA4;
            int* rows = (int*)(module + 0x60C89A4);
            byte* PathBytes(int id) => (byte*)image + 0x67E8400 + 0xB4FE78 + 1000 * id;
            var forecast = Marshal.GetDelegateForFunctionPointer<GroupForecast>(image + 0x118310);
            var cells = new List<(int Tile, int Index, uint Flags, byte Mask, byte Height, ushort Region, byte Available, ushort Building, byte Owner)>();
            for (int dy = -3; dy <= 10; dy++)
            for (int dx = -3; dx <= 13; dx++)
            {
                int t = Tile(dx, dy), index = (y + dy) * 800 + x + dx;
                Runner.Require(tiles.IsTileInsideMapBounds(x+dx,y+dy) && height[t] == tiles.GetTileHeight(t) &&
                    flags[t] == (uint)tiles.GetTilePropertyFlag(t), "layer mismatch");
                cells.Add((t,index,flags[t],masks[t],height[t],region[t],available[index],tiles.GetStructureLayer()[t],tiles.GetWallOwnerLayer()[t]));
            }
            void Restore()
            {
                foreach (var c in cells)
                {
                    flags[c.Tile] = c.Flags;
                    masks[c.Tile] = c.Mask;
                    height[c.Tile] = c.Height;
                    region[c.Tile] = c.Region;
                    available[c.Index] = c.Available;
                    tiles.GetStructureLayer()[c.Tile] = c.Building;
                    tiles.GetWallOwnerLayer()[c.Tile] = c.Owner;
                }
            }
            void Edge(int dx, int dy, int d)
            {
                int t = Tile(dx,dy), next = Tile(dx + (d == 2 ? 1 : 0), dy + (d == 4 ? 1 : 0));
                masks[t] |= directions[d];
                masks[next] |= directions[(d + 4) % 8];
            }
            var spawns = new Queue<(int X,int Y)>();
            int mid = GameTileManagerAPI.MAX_WIDTH/2;
            for (int sy = mid-35 + (ordinal%34)*2; prepare && sy < mid+52 && spawns.Count < 8; sy+=2)
            for (int sx = mid-32; sx < mid+46 && spawns.Count < 8; sx+=2)
                if ((Math.Abs(x-sx)>18 || Math.Abs(y-sy)>18) && IsFreeGround(sx,sy) && RegressionRegion((sx,sy)) > 0 && !IsGroupMoatTile(sx,sy))
                    spawns.Enqueue((sx,sy));
            GameUnit* Actor(int id)
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* u, out _) && u != null, "lost fixture actor");
                return u;
            }
            string State(int id)
            {
                GameUnit* u = Actor(id);
                int contact = (int)u->r_AI_ContextTargetBuildingTileId;
                string area = contact == Tile(4,0) ? "A" : contact == Tile(4,2) ? "B" : contact.ToString();
                return $"{id}.{(int)u->r_UnitChimp}:{u->r_AttackMoveToTargetTileX-x},{u->r_AttackMoveToTargetTileY-y}/{area}/" +
                    $"{u->r_AIState}/{u->r_AI_LastIssuedTribeCommand}/{u->r_PathPlanStateBitFlags}.{u->r_CurrentPathPlanIndex}.{u->r_PathPlanLength}.{PathBytes(id)[0]:X2}";
            }
            int Spawn(int player, eChimps type, bool witnessStart = false)
            {
                if (!prepare)
                {
                    var r = recruits.Dequeue();
                    Runner.Require(IsRegressionActorAlive(r.Id,r.Global) && Actor(r.Id)->r_UnitChimp==type, $"actor mismatch {r.Id}");
                    return r.Id;
                }
                int Record(int id)
                {
                    recruits.Enqueue((id,ReadRegressionActorIdentity(id)));
                    return id;
                }
                if (witnessStart) return Record(SpawnRegressionActor(player,(x+9,y+8),type));
                while (spawns.Count > 0)
                {
                    var p = spawns.Dequeue();
                    if (IsFreeGround(p.X,p.Y)) return Record(SpawnRegressionActor(player,p,type));
                }
                throw new Exception("fixture spawn pool exhausted");
            }
            if (!prepare && ordinal == 0) AcceptLog.Info($"GROUP_DECISION setup origin={x},{y} height={h} owner={owner} enemy={enemy} building={building}/{global} A={Tile(3,0)} B={Tile(3,2)}");
            const eChimps foot = eChimps.CHIMP_TYPE_SWORDSMAN, knight = eChimps.CHIMP_TYPE_KNIGHT,
                light = eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER, heavy = eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL;
            (int,uint,int,int) witness = default;
            int current = 0;
            void Case(string name, eChimps one, eChimps two, TribeAICommand command = TribeAICommand.AttackBuilding,
                bool stair = false, int lead = 0, int delta = 0, int block = -1, bool limited = false, int continuation = 0)
            {
                if (current++ != ordinal) return;
                bool wall = name.StartsWith("V7",StringComparison.Ordinal), unit = name.StartsWith("V8",StringComparison.Ordinal);
                bool old = name.StartsWith("V6",StringComparison.Ordinal);
                int a = Spawn(owner,one), z = Spawn(owner,two,name=="V6.same");
                int target = unit ? Spawn(enemy,eChimps.CHIMP_TYPE_SWORDSMAN) : 0;
                int[] attackers = name == "V4.four" ? new[]{a,z,Spawn(owner,light),Spawn(owner,heavy)} : new[]{a,z};
                if (prepare)
                {
                    AcceptLog.Info($"GROUP_PREPARE {name} members={string.Join(",",attackers)}");
                    return;
                }
                int tribe = AssignTargetLadderFixtureTribe(owner,attackers);
                if (unit) AssignTargetLadderFixtureTribe(enemy,target);
                var actualType = b->r_BuildingType;
                int[] ids = target == 0 ? attackers : new[]{a,z,target};
                var saved = new List<(int Id,GameUnit Unit)>();
                foreach (int id in ids) saved.Add((id,*Actor(id)));
                Runner.Require(tribes.TryGetTribeById(tribe,out GameTribe* group) && group != null, "missing tribe");
                Runner.Require(group->r_UnitsInGroup == attackers.Length && group->r_PlayerIdOwner == owner, "invalid comparison group");
                group->r_LeaderUnitId = (ushort)(lead == 0 ? a : z);
                void At(int id, int dx, int dy)
                {
                    GameUnit* u = Actor(id);
                    u->r_CurrentTilePositionX = u->r_NextTilePositionX2 = (ushort)(x+dx);
                    u->r_CurrentTilePositionY = u->r_NextTilePositionY2 = (ushort)(y+dy);
                    u->r_CurrentPositionTileId = u->r_NextPositionTileId2 = (uint)Tile(dx,dy);
                    u->r_PathPlanStateBitFlags = u->r_PathPlanLength = u->r_CurrentPathPlanIndex = 0;
                }
                try
                {
                    foreach (var c in cells)
                    {
                        masks[c.Tile] = 0;
                        region[c.Tile] = region[Tile(0,0)];
                        height[c.Tile] = (byte)h;
                        flags[c.Tile] = c.Building == building ? 0x400u : 0x8000u;
                        // Only restrict spare contact cells. The start and both approach corridors must stay open.
                        int dx = c.Index % GameTileManagerAPI.MAX_WIDTH - x, dy = c.Index / GameTileManagerAPI.MAX_WIDTH - y;
                        bool spare = (dx == 3 || dx == 8) && dy >= 0 && dy <= 3 ||
                            (dy == -1 || dy == 4) && dx >= 4 && dx <= 7;
                        available[c.Index] = (byte)(limited && spare && c.Tile != Tile(3,0) && c.Tile != Tile(3,2) ? 0 : 1);
                    }
                    for (int i=0;i<3;i++) { Edge(i,0,2); Edge(i,2,2); }
                    Edge(0,0,4); Edge(0,1,4);
                    if (stair) { flags[Tile(2,0)] = 0x900; height[Tile(2,0)] = (byte)(h+16); }
                    height[Tile(3,0)] = (byte)(h+delta);
                    if (block >= 0) flags[Tile(4,block)] |= 0x01000000;
                    if (wall) foreach (int dy in new[]{0,2})
                    {
                        int t = Tile(4,dy);
                        flags[t] = 0x100;
                        tiles.GetStructureLayer()[t] = 0;
                        tiles.GetWallOwnerLayer()[t] = (byte)(enemy-1);
                    }
                    At(a,wall && !stair ? 2 : 0,wall && !stair ? 2 : 0);
                    At(z,name.StartsWith("V3.lead") ? 2 : 0,name.StartsWith("V3.lead") ? 2 : 0);
                    for (int i=2;i<attackers.Length;i++) At(attackers[i],0,0);
                    if (name=="V3.excluded") Actor(z)->N000001F6_3 = 1; // +A6B from native biased base
                    if (name=="V5.gate") b->r_BuildingType = eStructs.STRUCT_GATE_MAIN;
                    if (name=="V5.pitch") b->r_BuildingType = eStructs.STRUCT_PITCH_DITCH;
                    if (name == "V1.tie") At(a,0,1);
                    if (name == "V1.region") region[Tile(3,2)] = (ushort)(region[Tile(0,0)] == 1 ? 2 : 1);
                    if (old || name.Contains("isolated"))
                    {
                        At(z,9,8);
                        Edge(9,8,2); Edge(10,8,2); Edge(9,7,4);
                        if (old)
                        {
                            GameUnitManagerAPI.Instance.MoveToTile(z,x+11,y+8);
                            if (name == "V6.combat") Actor(z)->r_AIState = 101;
                            AcceptLog.Info($"GROUP_DECISION {name}.before {State(z)}");
                        }
                        if (name.EndsWith("other")) region[Tile(9,8)] = (ushort)(region[Tile(0,0)] == 1 ? 2 : 1);
                    }
                    string prediction = "";
                    if (unit)
                    {
                        Edge(3,0,4); Edge(3,1,4); At(target,3,1);
                        if (name.Contains("member")) Actor(a)->r_AIState = 106;
                        if (name.Contains("target")) Actor(target)->r_AIState = 106;
                        if (name.Contains("moving"))
                        {
                            At(a,0,10); At(target,5,10);
                            Actor(target)->r_PathPlanStateBitFlags = 2;
                            Actor(target)->r_PathPlanLength = 4;
                            PathBytes(target)[0] = PathBytes(target)[1] = (byte)(name.EndsWith("west") ? 0x66 : 0x22);
                            int px=x+5, py=y+10;
                            forecast(image + 0x7CC6720,a,target,&px,&py);
                            prediction=$" predicted={px-x},{py-y}";
                        }
                    }
                    int subject = wall ? Tile(4,0) : unit ? target : building;
                    int identity = wall ? 0 : (int)(unit ? Actor(target)->r_GlobalId : global);
                    if (name.EndsWith("stale")) identity++;
                    long result = SHCDESE.Detours.BulkTribeDetours.c_game_tribe_issueorder_withtarget_hook_impl(
                        tribes.GetTribeManager(),tribe,command,subject,identity,continuation);
                    if (old)
                    {
                        var u = Actor(z);
                        AcceptLog.Info($"GROUP_DECISION {name}.coords published={u->r_TargetTilePositionX-x},{u->r_TargetTilePositionY-y} requested={u->r_TargetTilePositionX2-x},{u->r_TargetTilePositionY2-y}");
                    }
                    if (name == "V1.h0")
                        Runner.Require(result == 1 && Actor(a)->r_PathPlanLength == 3 && Actor(z)->r_PathPlanLength == 5 &&
                            Actor(a)->r_AI_ContextTargetBuildingTileId == Tile(4,0) && Actor(z)->r_AI_ContextTargetBuildingTileId == Tile(4,2),
                            $"invalid flat calibration {State(a)} {State(z)}");
                    string entries = "";
                    for (int i=0;i<4 && rows[i*3]!=0;i++) entries += $"{rows[i*3]}/{rows[i*3+1]}/{rows[i*3+2]},";
                    AcceptLog.Info($"GROUP_DECISION {name} ret={result} lead={group->r_LeaderUnitId} rows={entries} {string.Join(" ",attackers.Select(State))}{prediction}");
                }
                finally
                {
                    b->r_BuildingType = actualType;
                    Restore();
                    foreach (var s in saved)
                    {
                        if (name == "V6.same" && s.Id == z)
                        {
                            witness = (z,s.Unit.r_GlobalId,x+9,y+8);
                            continue;
                        }
                        *Actor(s.Id) = s.Unit;
                        RemoveRegressionActor(s.Id,s.Unit.r_GlobalId);
                    }
                }
            }
            foreach (int d in new[]{0,15,16,31,32}) Case("V1.h"+d,foot,foot,delta:d);
            Case("V1.tie",foot,foot);
            Case("V1.region",foot,foot);
            foreach (bool limit in new[]{false,true})
            foreach (int dy in new[]{0,2}) Case($"V2.block{dy}.limited{limit}",foot,foot,block:dy,limited:limit);
            foreach (int leader in new[]{0,1})
            {
                Case("V3.lead"+leader,foot,foot,lead:leader);
                Case("V3.isolated"+leader,foot,foot,lead:leader);
            }
            Case("V3.excluded",foot,knight,stair:true);
            Case("V4.four",foot,knight);
            Case("V4.flat",foot,knight);
            foreach (var rider in new[]{knight,light,heavy})
            foreach (bool limit in new[]{false,true})
            {
                Case($"V4.foot{(int)rider}.limited{limit}",foot,rider,stair:true,limited:limit);
                Case($"V4.{(int)rider}foot.limited{limit}",rider,foot,stair:true,limited:limit);
            }
            Case("V4.camels",heavy,light,stair:true);
            foreach (var cmd in new[]{TribeAICommand.AttackBuilding,TribeAICommand.ForceAttackBuilding,TribeAICommand.Unknown38})
            {
                Case($"V5.archer{(int)cmd}",eChimps.CHIMP_TYPE_ARCHER,foot,cmd);
                Case($"V5.foot{(int)cmd}",foot,eChimps.CHIMP_TYPE_ARCHER,cmd);
            }
            Case("V5.horse",eChimps.CHIMP_TYPE_ARAB_HORSEMAN,foot,stair:true);
            Case("V5.gate",eChimps.CHIMP_TYPE_ARCHER,foot,TribeAICommand.ForceAttackBuilding);
            Case("V5.pitch",foot,foot);
            Case("V5.stale",foot,foot);
            Case("V6.other",foot,foot);
            Case("V6.combat",foot,foot);
            foreach (var cmd in new[]{TribeAICommand.AttackWallTileId,TribeAICommand.Unknown35,TribeAICommand.Unknown37})
                Case($"V7.wall{(int)cmd}",foot,foot,cmd);
            foreach (var rider in new[]{knight,light,heavy})
            {
                Case($"V7.foot{(int)rider}",foot,rider,TribeAICommand.AttackWallTileId,true);
                Case($"V7.{(int)rider}foot",rider,foot,TribeAICommand.AttackWallTileId,true);
            }
            foreach (string mode in new[]{"fresh","stale","member","target"})
                Case("V8."+mode,foot,foot,TribeAICommand.AttackUnit,continuation:mode=="member" || mode=="target" ? 1 : 0);
            foreach (var leader in new[]{foot,knight,light,heavy})
            foreach (string dir in new[]{"east","west"})
                Case($"V8.moving{(int)leader}.{dir}",leader,foot,TribeAICommand.AttackUnit);
            Case("V6.same",foot,foot);
            return witness;
        }
    }
}
