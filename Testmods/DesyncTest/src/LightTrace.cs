using System;
using SHCDESE.Interop;

namespace DesyncTest
{
    internal sealed unsafe partial class NativeCapture
    {
        private const int RandomStateRva=0x856A6D0;
        private const int RandomCursor=0x9C48, SimulationRandomWord=2;
        private const int RegionGridRva=0x50EC690;
        private const int FocusFields=35;
        private int lastFocusTick=-1;

        private bool TraceCommand(CaptureEvent e) =>
            Recorder.Options.LightFocus.Length!=0 && e.Phase==0 &&
            (e.Opcode==25||e.Opcode==28||e.Opcode==41||e.Opcode==106);

        private void CaptureRandom(CaptureEvent e,int stage)
        {
            // 0x7530 advances the shared cursor and writes the simulation word at +2.
            int* values=stackalloc int[2];
            values[0]=*(int*)(Base+RandomStateRva+RandomCursor);
            values[1]=*(ushort*)(Base+RandomStateRva+SimulationRandomWord);
            e.Kind=RecordKind.SimulationRandom;e.Stage=stage;
            Recorder.Record(e,(IntPtr)values,2*sizeof(int));
        }

        private void SampleFocusedUnits()
        {
            int[] focus=Recorder.Options.LightFocus;
            int tick=Tick;
            if(focus.Length==0||tick==lastFocusTick||tick%Recorder.Options.LightFocusInterval!=0)return;
            lastFocusTick=tick;
            var sample=new CaptureEvent{Kind=RecordKind.FocusUnit,Tick=tick,Phase=11,Opcode=-1,Command=-1,Planned=-1};
            CaptureRandom(sample,0);
            int* values=stackalloc int[FocusFields];
            foreach(int id in focus)
            {
                var unit=(GameUnit*)(Base+WireUnits+4+id*UnitChecksum.RecordSize);
                sample.Unit=id;sample.Global=unchecked((int)unit->r_GlobalId);sample.Player=unit->r_ControllableForPlayerId;
                values[0]=(int)unit->r_AliveState;
                values[1]=(int)unit->r_UnitChimp;
                values[2]=unchecked((int)unit->r_CurrentHealth);
                values[3]=unit->r_AIState;
                values[4]=unit->r_IsKilledByProjectile;
                values[5]=unit->r_TribeId;
                values[6]=unit->r_CurrentWorldPositionX;
                values[7]=unit->r_CurrentWorldPositionY;
                values[8]=unit->r_HeightElevation;
                values[9]=unit->r_TargetTilePositionX;
                values[10]=unit->r_TargetTilePositionY;
                values[11]=unit->r_MovementSubstep;
                values[12]=unit->r_CurrentPathPlanIndex;
                values[13]=unit->r_PathPlanLength;
                values[14]=unit->r_PathPlanStateBitFlags;
                values[15]=unit->r_CurrentSpeed;
                values[16]=unit->r_CurrentSpeed2;
                values[17]=unit->r_SpeedBonus;
                values[18]=unit->r_WorldDistanceToNearestEnemy;
                values[19]=unit->r_AttackingUnitId;
                values[20]=unchecked((int)unit->r_AttackingUnitGlobalId);
                values[21]=unit->r_RangedAttackTargetUnitId;
                values[22]=PathDigest(Base+Paths+id*UnitChecksum.PathSize,unit->r_PathPlanLength);
                CaptureFocusTile(values+23,unit->r_CurrentPositionTileId);
                CaptureFocusTile(values+27,unit->r_NextPositionTileId2);
                CaptureFocusTile(values+31,unit->r_TargetPositionTileId);
                Recorder.Record(sample,(IntPtr)values,FocusFields*sizeof(int));
            }
        }

        private void CaptureFocusTile(int* values,uint id)
        {
            values[0]=unchecked((int)id);
            if(id==0||id>=GameTileManagerView.NativePackedTileCapacity)
            {
                values[1]=values[2]=values[3]=-1;
                return;
            }
            int tile=(int)id;
            values[1]=*(ushort*)(Base+RegionGridRva+tile*2);
            values[2]=*(int*)(Base+TileManagerRva+Logic+tile*4);
            values[3]=Base[TileManagerRva+Height+tile];
        }

        private static int PathDigest(byte* path,ushort length)
        {
            uint hash=2166136261;
            int bytes=Math.Min((length+1)/2,UnitChecksum.PathSize);
            for(int i=0;i<bytes;i++)
            {
                uint directions=path[i];
                if(i==bytes-1&&(length&1)!=0)directions&=0xf;
                hash=unchecked((hash^directions)*16777619);
            }
            return unchecked((int)hash);
        }
    }
}
