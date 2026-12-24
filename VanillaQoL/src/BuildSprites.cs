using System;
using System.Collections.Generic;
using BugfixesAndQoL.AreaConstruction;
using UnityEngine;
namespace BugfixesAndQoL.AreaConstruction
{
    internal readonly struct Site
    {
        internal Site(Tile cursor,bool buildable,int frame){Cursor=cursor;Buildable=buildable;Frame=frame;}
        internal Tile Cursor {get;}
        internal bool Buildable {get;}
        internal int Frame {get;}
        internal int[] PreviewTiles=>null;
        internal Tile? Pile=>null;
    }
    internal sealed partial class NativePlacement
    {
        internal static Enums.GM SpriteFile(eMappers tool)
        {
            if (tool == eMappers.MAPPER_KILLING_PIT)
                return Enums.GM.GM_KILLING_PITS;
            if (IsChurch(tool))
                return Enums.GM.GM_CHURCHS;
            if (LandscapeFrame(tool) > 0)
                return Enums.GM.GM_BUILDINGS1;
            return WorkshopFrame(tool) > 0 ? Enums.GM.GM_WORKSHOPS : Enums.GM.GM_BUILDINGS2;
        }

        private static int WorkshopFrame(eMappers tool)
        {
            // Native sprite table first images. The ordinary open-ground preview
            // uses road variant 8, sixteen frames per 4x4 workshop variant.
            const int OpenGround = 8 * 16;
            switch (tool)
            {
                case eMappers.MAPPER_FLETCHER: return 1 + OpenGround;
                case eMappers.MAPPER_BAKER: return 289 + OpenGround;
                case eMappers.MAPPER_POLETURNER: return 577 + OpenGround;
                case eMappers.MAPPER_BREWER: return 865 + OpenGround;
                case eMappers.MAPPER_BLACKSMITH: return 1153 + OpenGround;
                case eMappers.MAPPER_ARMOURER: return 1441 + OpenGround;
                case eMappers.MAPPER_TANNER: return 1729 + OpenGround;
                default: return 0;
            }
        }

        internal static int Frame(eMappers tool,int actor)
        {
            if(tool==eMappers.MAPPER_WOODSMAN)return 1;
            if(tool==eMappers.MAPPER_MILL)return 219;
            if(tool==eMappers.MAPPER_HOVEL)return VanillaQoL.WorldView.HouseFrameLocked(actor);
            return Math.Max(WorkshopFrame(tool),RegularBuildingFrame(tool));
        }
    }
}
namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal static int HouseFrameLocked(int actor)
        {
            if(actor<1 || actor>8)return 0;
            int appearance=I(Players+(actor-1)*0x583C+0x2A50);
            return (uint)appearance<7?I(0x2E90A8+4*appearance):0;
        }
    }
    internal static partial class BuildingOrders
    {
        static readonly List<Tile> grid=new List<Tile>();
        static readonly List<Site> ghosts=new List<Site>(Limit);
        static readonly GhostView ghostView=new GhostView();
        static bool dirty;
        static Matrix4x4 lastProjection;
        static Enums.Dircs lastRotation;
        static void BuildSprites(EditorDirector editor)
        {
            var camera=Camera.main;
            if(camera==null || !dragging || map==null){ghostView.Hide();return;}
            var current=camera.projectionMatrix*camera.worldToCameraMatrix;
            if(!dirty && lastProjection==current && lastRotation==map.CurrentRotation())return;
            lastProjection=current;
            lastRotation=map.CurrentRotation();
            dirty=false;
            ghostView.Show(editor,map,(eMappers)tool,scale,ghosts,actor);
        }
    }
}
