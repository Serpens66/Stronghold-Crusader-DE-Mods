using System;
using System.Runtime.InteropServices;
using System.Threading;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace DesyncTest
{
    internal sealed unsafe partial class NativeCapture
    {
        private readonly BuildingLink[] buildingLinks=new BuildingLink[GameUnitManager.NativeUnitSlotCount];
        private int lastDependencyTick=-1,dependencyHighWater;
        private int oxEntranceDisabled;
        private const int EngineerTargetSlot=0x332, EngineerTargetGlobalId=0x9C;

        [StructLayout(LayoutKind.Sequential, Pack=1)]
        private struct BuildingLink
        {
            internal uint Identity,TargetIdentity,LiveTargetIdentity,CreationTick,Health;
            internal ushort Kind,State,Alive,TargetSlot,Player,X,Y,ProjectileDeathMarker;

            internal bool SameLink(BuildingLink other) =>
                Identity==other.Identity&&TargetIdentity==other.TargetIdentity&&LiveTargetIdentity==other.LiveTargetIdentity&&
                CreationTick==other.CreationTick&&Health==other.Health&&Kind==other.Kind&&State==other.State&&Alive==other.Alive&&
                ProjectileDeathMarker==other.ProjectileDeathMarker&&
                TargetSlot==other.TargetSlot&&Player==other.Player;
        }

        private void ResetBuildingDependencies()
        {
            lastDependencyTick=-1;
            dependencyHighWater=0;
            Array.Clear(buildingLinks,0,buildingLinks.Length);
        }

        private static void ValidateDependencyFields()
        {
            (string Name,int Offset)[] fields={
                (nameof(GameUnit.N000000B9_2),EngineerTargetSlot),
                (nameof(GameUnit.N0000011A),EngineerTargetGlobalId),
                (nameof(GameUnit.r_CreationTickStamp),0x98),
                (nameof(GameUnit.r_CurrentHealth),0x3C4),
                (nameof(GameUnit.r_IsKilledByProjectile),0x29C)
            };
            foreach(var field in fields)
                if(Marshal.OffsetOf<GameUnit>(field.Name).ToInt32()!=field.Offset)
                    throw new InvalidOperationException("Building link trace field layout differs: "+field.Name);
        }

        private void SampleBuildingDependencies(int tick)
        {
            if(lastDependencyTick==tick)return;
            uint bound=((GameUnitManager*)(Base+UnitManager))->r_NextUnitId;
            if(bound<1||bound>buildingLinks.Length)return;
            lastDependencyTick=tick;
            int upper=Math.Max(dependencyHighWater,(int)bound);
            dependencyHighWater=(int)bound;
            for(int id=GameUnitManager.FirstLiveUnitId;id<upper;id++)
            {
                var previous=buildingLinks[id];
                var unit=(GameUnit*)(Base+WireUnits+4+id*UnitChecksum.RecordSize);
                bool engineer=unit->r_UnitChimp==eChimps.CHIMP_TYPE_ENGINEER;
                bool ox=unit->r_UnitChimp==eChimps.CHIMP_TYPE_QUARRY_OX;
                BuildingLink next=default;
                if(id<bound&&(engineer||ox)&&unit->r_GlobalId!=0&&unit->r_AliveState!=AliveState.None)
                {
                    // The engineer state handler uses a different target pair than producers.
                    ushort target=engineer?*(ushort*)((byte*)unit+EngineerTargetSlot):unit->r_LinkedProductionBuildingId;
                    uint targetIdentity=engineer?*(uint*)((byte*)unit+EngineerTargetGlobalId):unit->r_LinkedProductionBuildingGlobalId;
                    next=new BuildingLink{Identity=unit->r_GlobalId,TargetIdentity=targetIdentity,
                        LiveTargetIdentity=target>=1&&target<=BuildingChecksumSlots?
                            *(uint*)(Base+BuildingRecords+target*BuildingRecordSize+0xD8):0,
                        CreationTick=unit->r_CreationTickStamp,Health=unit->r_CurrentHealth,
                        Kind=(ushort)unit->r_UnitChimp,State=unit->r_AIState,ProjectileDeathMarker=unit->r_IsKilledByProjectile,
                        Alive=(ushort)unit->r_AliveState,TargetSlot=target,Player=unit->r_ControllableForPlayerId,
                        X=unit->r_CurrentTilePositionX,Y=unit->r_CurrentTilePositionY};
                }
                if(next.SameLink(previous))continue;
                if(previous.Identity!=0&&previous.Identity!=next.Identity)
                {
                    if(!RecordBuildingLink(tick,id,2,previous))
                    {
                        dependencyHighWater=Math.Max(dependencyHighWater,id+1);
                        continue;
                    }
                    buildingLinks[id]=default;
                }
                if(next.Identity!=0&&!RecordBuildingLink(tick,id,next.Identity==previous.Identity?1:0,next))continue;
                buildingLinks[id]=next;
            }
        }

        private bool RecordBuildingLink(int tick,int slot,int stage,BuildingLink link) =>
            Recorder.Record(new CaptureEvent{Kind=RecordKind.DependencyLink,Tick=tick,Phase=11,Opcode=-1,
                Player=link.Player,Unit=slot,Global=unchecked((int)link.Identity),Stage=stage},(IntPtr)(&link),sizeof(BuildingLink));

        internal byte* ObserveOxEntrance(IntPtr manager,int slot)
        {
            if(!Active||Volatile.Read(ref oxEntranceDisabled)!=0||slot<1||slot>BuildingChecksumSlots||
               (byte*)manager!=Base+BuildingRecords-0x5C)return null;
            byte* building=Base+BuildingRecords+slot*BuildingRecordSize;
            return *(ushort*)(building+0xD2)==(ushort)eStructs.STRUCT_OXEN_BASE?building:null;
        }

        internal void DisableOxEntrance() => Volatile.Write(ref oxEntranceDisabled,1);

        internal static void CopyOxEntrance(byte* building,int* values)
        {
            values[0]=*(int*)(building+0x58);
            values[1]=*(ushort*)(building+0x19E);
            values[2]=*(ushort*)(building+0x29A);
            values[3]=*(ushort*)(building+0x26C);
            values[4]=*(int*)(building+0x268);
            values[5]=*(short*)(building+0xFC);
            values[6]=*(short*)(building+0xFE);
            values[7]=*(short*)(building+0x100);
            values[8]=*(ushort*)(building+0x2D0);
        }

        internal void OxEntrance(byte* building,int slot,int ordinal,int expansion,int result,int* detail)
        {
            CopyOxEntrance(building,detail+9);
            detail[18]=result;
            Recorder.Record(new CaptureEvent{Kind=RecordKind.OxEntrance,Tick=Tick,Phase=11,Opcode=-1,
                Player=*(ushort*)(building+0xD6),Command=ordinal,Planned=expansion,
                Unit=slot,Global=*(int*)(building+0xD8)},(IntPtr)detail,29*sizeof(int));
        }
    }
}
