using CrusaderDE;
using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace VanillaQoL
{
    public sealed class HealthDisplay : MonoBehaviour
    {
        private struct Bar
        {
            internal Chimp Sprite;
            internal int X,Y;
            internal float Ratio;
        }
        private static HealthDisplay active;
        private readonly List<Bar> troops=new List<Bar>(128), buildings=new List<Bar>();
        private float next, nextBuildings, expires;
        private int lastPlayer=-1;
        private bool keepMesh;
        private bool bars=true;
        private string summary;
        private int readCount;
        private static bool failed;

        private static BepInEx.Configuration.KeyboardShortcut toggle;
        private static bool rightAlt;
        internal static void Install(BepInEx.Configuration.ConfigFile config)
        {
            toggle=config.Bind("Display","HealthShortcut",new BepInEx.Configuration.KeyboardShortcut(KeyCode.H,KeyCode.LeftAlt),
                "Toggle health bars. None disables the shortcut.").Value;
            rightAlt=toggle.Equals(new BepInEx.Configuration.KeyboardShortcut(KeyCode.H,KeyCode.LeftAlt));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"Update"),
                postfix:new HarmonyMethod(typeof(HealthDisplay),nameof(UpdateDisplay)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix:new HarmonyMethod(typeof(HealthDisplay),nameof(Clear)));
        }

        private static void Clear()
        {
            if(active==null) return;
            TroopCards.Hide();
            Market.Hide();
            active.enabled=false;
            if(active.surface!=null) active.surface.enabled=false;
            active.summary=null;
            active.troops.Clear();
            active.buildings.Clear();
            active.next=active.nextBuildings=active.expires=0;
            active.lastPlayer=-1;
            active.keepMesh=false;
        }

        private static void UpdateDisplay(Director __instance)
        {
            if(failed) return;
            try
            {
                if(!__instance.SimRunning || !MainViewModel.viewModelLoaded || !ObserverPanel.Ready(MainViewModel.Instance)
                    || !MainViewModel.Instance.Show_InGameUI || GameMap.instance==null || GameData.Instance?.lastGameState==null)
                {
                    if(active!=null && (active.enabled || active.next!=0)) Clear();
                    return;
                }
                if(active==null) active=__instance.gameObject.AddComponent<HealthDisplay>();
                if(!PartyMenu.Open && !FatControler.instance.NoesisHasKeyboard && toggle.MainKey!=KeyCode.None &&
                    (toggle.IsDown() || (rightAlt && Input.GetKeyDown(KeyCode.H) &&
                    Input.GetKey(KeyCode.RightAlt))))
                {
                    active.bars=!active.bars;
                    Clear();
                }
                if(Time.unscaledTime<active.next) return;
                active.next=Time.unscaledTime+.12f;
                BuildingOrders.Attach(MainViewModel.Instance.HUDmain);
                Market.Refresh(MainViewModel.Instance);
                BuildingOrders.RefreshHammer(MainViewModel.Instance);
                active.Sample();
                active.Rebuild();
                active.enabled=active.summary!=null || BuildingOrders.Visible;
            }
            catch(Exception e){ failed=true; Clear(); Plugin.Log.LogError(e); }
        }

        private void Sample()
        {
            var visible=Presentation.Sprites(GameMap.instance);
            var state=GameData.Instance.lastGameState;
            int player=state.spectatorMode==0 ? GameData.Instance.playerID : 0;
            int selected=Math.Min(state.numSelectedChimps,Math.Min(state.selectedChimps.Length,state.selectedChimpTypes.Length));
            int filter=selected>0 ? Presentation.HoveredType() : 0;
            if(player!=lastPlayer)
            {
                lastPlayer=player;
                buildings.Clear();
                nextBuildings=expires=0;
            }
            keepMesh=false;
            bool structures=bars && Time.unscaledTime>=nextBuildings;
            if(visible==null || !WorldView.Begin())
            {
                // Keep only the already rendered mesh during brief contention. Never
                // project a recycled Chimp from an earlier snapshot onto the map.
                if(visible!=null && Time.unscaledTime<expires)
                {
                    keepMesh=true;
                    if(selected==0) { summary=null; TroopCards.Hide(); }
                }
                else
                {
                    troops.Clear();
                    buildings.Clear();
                    nextBuildings=0;
                    TroopCards.Hide();
                    summary=null;
                }
                next=Time.unscaledTime+.03f;
                return;
            }
            long hp=0,max=0,otherHp=0,otherMax=0;
            int count=0,other=0,owner=0;
            try
            {
                TroopCards.Clear();
                readCount=0;
                troops.Clear();
                for(int i=0;i<selected;i++)
                {
                    if(!WorldView.UnitLocked(state.selectedChimps[i],state.selectedChimpTypes[i],out var unit)
                        || player==0 || unit.Owner!=player) continue;
                    TroopCards.Add(state.selectedChimpTypes[i],unit.Owner,unit.Hp,unit.Max);
                    if(filter>0 && state.selectedChimpTypes[i]!=filter) continue;
                    hp+=unit.Hp; max+=unit.Max; count++;
                }
                foreach(var pair in visible)
                {
                    var sprite=pair.Value;
                    if(sprite==null || !WorldView.UnitLocked(pair.Key,sprite.gameObjectType,out var unit)) continue;
                    readCount++;
                    if(unit.Hover && unit.Owner!=player && unit.Owner>=1 && unit.Owner<=8)
                    {
                        TroopCards.Add(sprite.gameObjectType,unit.Owner,unit.Hp,unit.Max);
                        if(other==0) owner=unit.Owner;
                        else if(owner!=unit.Owner) owner=0;
                        otherHp+=unit.Hp; otherMax+=unit.Max; other++;
                    }
                    if(bars && unit.Hp<unit.Max && !(sprite.gameObject5_enabled && sprite.image5>0))
                        troops.Add(new Bar { Sprite=sprite,Ratio=(float)unit.Hp/unit.Max });
                }
                if(structures)
                {
                    buildings.Clear();
                    for(int id=1;id<WorldView.BuildingLimit;id++)
                        if(WorldView.BuildingLocked(id,player,out int x,out int y,out float fraction))
                            buildings.Add(new Bar { X=x,Y=y,Ratio=fraction });
                }

            }
            finally { WorldView.End(); }
            TroopCards.Display();
            expires=Time.unscaledTime+.25f;
            if(structures) nextBuildings=Time.unscaledTime+.6f;
            summary=count>0 ? (filter>0 ? (FatControler.locale=="dede" ? "Typ  " : "Type  ") : "")+count+" ×   HP "+hp+" / "+max : null;
            if(other>0) summary+=(count>0 ? "     " : "")+(owner>0 ? "P"+owner+"   " : "")+other+" ×   HP "+otherHp+" / "+otherMax;
        }

        private void OnGUI()
        {
            if(Event.current.type!=EventType.Repaint || failed) return;
            BuildingOrders.Preview();
            if(summary!=null) GUI.Box(new Rect((Screen.width-390)/2,Blueprint.ShowingCaption ? 70 : 42,390,26),summary);
        }

        // All bars share one dynamic mesh. Movement of the camera uses the world transform.
        private readonly List<Vector3> vertices=new List<Vector3>();
        private readonly List<Color> colors=new List<Color>();
        private int[] indices=Array.Empty<int>();
        private static Material material;
        private static Mesh mesh;
        private MeshRenderer surface;

        private void Rebuild()
        {
            if(keepMesh) return;
            if(surface!=null) surface.enabled=false;
            if(troops.Count+buildings.Count==0) return;
            var camera=Camera.main;
            var map=GameMap.instance;
            if(camera==null || map==null || MainControls.instance==null || !camera.orthographic) return;
            float pixel=2*camera.orthographicSize/Math.Max(1,camera.pixelHeight);
            vertices.Clear(); colors.Clear();
            foreach(var bar in troops)
            {
                var sprite=bar.Sprite;
                if(sprite.sprRenderer==null || !sprite.sprRenderer.isVisible || sprite.sprRenderer.color.a<=0) continue;
                Draw(sprite.position,bar.Ratio,24,pixel);
            }
            foreach(var bar in buildings)
            {
                map.mapGameTileToTilemapCoord(bar.X,bar.Y,out int x,out int y);
                if(map.getMapTile(x,y)==null) continue;
                var point=MainControls.instance.getCellCentre(x,y);
                point.y+=map.getLandHeight(x,y);
                var screen=camera.WorldToViewportPoint(point);
                if(screen.z>0 && screen.x>=0 && screen.x<=1 && screen.y>=0 && screen.y<=1)
                    Draw(point,bar.Ratio,42,pixel);
            }
            if(vertices.Count==0) return;
            if(surface==null)
            {
                if(mesh==null)
                {
                    mesh=new Mesh { indexFormat=UnityEngine.Rendering.IndexFormat.UInt32 };
                    mesh.MarkDynamic();
                }
                if(material==null) material=new Material(Shader.Find("Sprites/Default"));
                var root=new GameObject("Vanilla QoL health");
                root.AddComponent<MeshFilter>().sharedMesh=mesh;
                surface=root.AddComponent<MeshRenderer>();
                surface.sharedMaterial=material;
                surface.sortingOrder=short.MaxValue;
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            // Every rectangle has the same topology. Only grow the index buffer at a new peak.
            int count=vertices.Count/4*6;
            if(count>indices.Length)
            {
                int old=indices.Length;
                Array.Resize(ref indices,Math.Max(count,old*2));
                for(int i=old,n=old/6*4;i<indices.Length;i+=6,n+=4)
                {
                    indices[i]=n; indices[i+1]=n+1; indices[i+2]=n+2;
                    indices[i+3]=n; indices[i+4]=n+2; indices[i+5]=n+3;
                }
            }
            mesh.SetTriangles(indices,0,count,0,true,0);
            surface.enabled=true;
        }

        private void Draw(Vector3 position,float ratio,int width,float pixel)
        {
            position.x-=width*pixel*.5f;
            position.y+=width*pixel;
            RectAt(position-new Vector3(pixel,pixel,0),(width+2)*pixel,5*pixel,Color.black);
            RectAt(position,Mathf.Max(1,Mathf.Round(width*ratio))*pixel,3*pixel,Color.Lerp(Color.red,Color.green,ratio));
        }

        private void RectAt(Vector3 origin,float width,float height,Color color)
        {
            vertices.Add(origin);
            vertices.Add(origin+new Vector3(0,height,0));
            vertices.Add(origin+new Vector3(width,height,0));
            vertices.Add(origin+new Vector3(width,0,0));
            for(int i=0;i<4;i++) colors.Add(color);
        }
    }
}
