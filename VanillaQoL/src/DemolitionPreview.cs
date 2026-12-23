using System;
using Stopwatch=System.Diagnostics.Stopwatch;
using System.Collections.Generic;
using UnityEngine;
using BugfixesAndQoL.AreaDemolition;
namespace BugfixesAndQoL.AreaDemolition
{
    internal readonly struct SelectionSpec
    {
        internal readonly ushort Filters;
        internal readonly bool SameType;
        internal readonly DemolitionTarget Start;
        internal SelectionSpec(ushort filters,bool sameType,DemolitionTarget start)
        {Filters=filters;SameType=sameType;Start=start;}
    }
    internal sealed class PreviewHitCandidate
    {
        internal DemolitionTarget Root;
        internal int[] RequestBodyTiles(bool flat)=>flat?Array.Empty<int>():Root.OccupiedTiles;
    }
    internal enum TargetKind:byte{Building,Pitch,Wall,DugMoat,Decoration}
    internal sealed class DemolitionTarget
    {
        internal TargetKind Kind;
        internal int Slot,Type,X,Y,TileId;
        internal int TaskIndex=>Slot;
        internal uint GlobalId;
        internal string Identity=>Kind+"/"+Slot+"/"+GlobalId+"/"+TileId;
        internal int[] OccupiedTiles=Array.Empty<int>();
    }
}
namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal static int PreviewTile(int x,int y)=>Tile(x,y);
    }
    internal static partial class BuildingOrders
    {
        static SelectionRenderer renderer;
        static readonly ScreenSelection selection=new ScreenSelection();
        static ScreenSelection.HitGeometryPreparation geometryJob;
        static ScreenHitGeometry geometry;
        static PreviewHitCandidate[] candidates;
        static WorldView.Site[] snapshot;
        static ScreenRect? lastArea;
        static Camera selectionCamera;
        static Matrix4x4 projection;
        static Rect viewport;
        static bool ViewCurrent()=>selectionCamera!=null && selectionCamera==Camera.main &&
            projection==selectionCamera.projectionMatrix*selectionCamera.worldToCameraMatrix &&
            viewport==selectionCamera.pixelRect && geometryJob!=null && geometryJob.Context.IsMapCurrent;
        static int[] roots;
        static readonly SelectionGesture gesture=new SelectionGesture();
        static ScreenRect? finalArea;
        static float releaseDeadline;
        static void MovePointer()
        {
            var mouse=Input.mousePosition;
            gesture.MoveOnScreen(mouse.x,mouse.y,Screen.width,Screen.height,Math.Max(.5f,Screen.height/1080f));
        }

        static void CommitArea()
        {
            if(Time.unscaledTime>releaseDeadline || geometryJob!=null && !ViewCurrent()){Cancel();return;}
            if(!WorldView.CaptureTerrain())return;
            ShowArea(finalArea.Value);
            if(preview!=null && ReferenceEquals(preview,presented))Finish(end);
        }
        static DemolitionTarget[] preview,presented;
        internal static readonly Dictionary<int,(int X,int Y)> previewCells=new Dictionary<int,(int,int)>();
        static void InstallRenderer()
        {
            renderer=new SelectionRenderer(Plugin.Log);
            renderer.Presented+=shown=>presented=shown;
            renderer.Failed+=message=>{presented=null;Plugin.Log.LogError(message);};
        }
        static void ClearPreview()
        {
            if(preview==null && snapshot==null)return;
            snapshot=null;
            candidates=null;
            geometryJob=null;
            geometry=null;
            lastArea=null;
            roots=null;
            selectionCamera=null;
            preview=presented=null;
            previewCells.Clear();
            renderer.Clear();
            demolition.SetSelectionFrame(null);
        }
        static void PreparePreviewLocked()
        {
            var targets=new List<DemolitionTarget>(pending.Count);
            previewCells.Clear();
            void Building(int id,int type,int x,int y,int size)
            {
                var cells=new List<int>(size*size);
                for(int dx=0;dx<size;dx++)
                for(int dy=0;dy<size;dy++){
                    int u=x+dx,v=y+dy;
                    if(WorldView.BuildingAt(u,v)!=id)continue;
                    int tile=WorldView.PreviewTile(u,v);
                    if(tile<0)continue;
                    previewCells[tile]=(u,v);
                    cells.Add(tile);
                }
                targets.Add(new DemolitionTarget{Kind=TargetKind.Building,Slot=id,Type=type,X=x,Y=y,OccupiedTiles=cells.ToArray()});
            }
            snapshot=pending.ToArray();
            pending.Clear();
            roots=new int[snapshot.Length+1];
            for(int index=0;index<snapshot.Length;index++)
            {
                roots[index]=targets.Count;
                var site=snapshot[index];
                if(site.Id>0){
                    Building(site.Id,site.Type,site.X,site.Y,site.Size);
                    var parts=site.Parts;
                    if(parts!=null)for(int i=0;i<parts.Count;i+=5)
                        Building(-parts[i],0,parts[i+2],parts[i+3],parts[i+4]);
                }else {
                    previewCells[-site.Id]=(site.X,site.Y);
                    targets.Add(new DemolitionTarget{TileId=-site.Id,GlobalId=unchecked((uint)site.Global),
                    Kind=site.Kind==WorldView.Decor?TargetKind.Decoration:site.Kind==WorldView.Moat?TargetKind.DugMoat:
                        site.Kind==WorldView.PitchTrap?TargetKind.Pitch:TargetKind.Wall,
                    Slot=site.Slot,Type=site.Kind==WorldView.Decor?-100-site.Type:site.Type,X=site.X,Y=site.Y});}
            }
            roots[snapshot.Length]=targets.Count;
            candidates=targets.ConvertAll(t=>new PreviewHitCandidate{Root=t}).ToArray();
            presented=null;
        }
        static void RefreshPreview()
        {
            if(!dragging || action!=Delete || snapshot==null || !WorldView.CaptureTerrain())return;
            ShowArea(gesture.Area);
        }
        static void ShowArea(ScreenRect rect)
        {
            demolition.SetSelectionFrame(rect);
            if(!ViewCurrent())
            {
                presented=preview=null;
                pending.Clear();
                renderer.Clear();
                lastArea=null;
                geometry=null;
                selectionCamera=Camera.main;
                var context=selection.CaptureProjection();
                projection=selectionCamera.projectionMatrix*selectionCamera.worldToCameraMatrix;
                viewport=selectionCamera.pixelRect;
                geometryJob=selection.BeginHitGeometry(candidates,context);
            }
            if(geometry==null && !selection.StepHitGeometry(geometryJob,Stopwatch.GetTimestamp()+Stopwatch.Frequency/500,out geometry))return;
            if(lastArea.HasValue && lastArea.Value.Equals(rect))return;
            lastArea=rect;
            pending.Clear();
            var shown=new List<DemolitionTarget>();
            for(int index=0;index<snapshot.Length && pending.Count<Limit;index++)
            {
                bool hit=false;
                for(int j=roots[index];j<roots[index+1];j++)
                    hit|=geometry.Intersects(candidates[j].Root,rect);
                if(!hit)continue;
                pending.Add(snapshot[index]);
                for(int j=roots[index];j<roots[index+1];j++)shown.Add(candidates[j].Root);
            }
            preview=shown.ToArray();
            presented=null;
            renderer.SetSelection(rect,preview);
        }
    }
}
