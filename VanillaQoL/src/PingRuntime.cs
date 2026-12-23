global using PingPoint = VanillaQoL.PingPoint;
global using RadarProjection = VanillaQoL.RadarProjection;
using System;
using CrusaderDE;
using UnityEngine;
using VanillaQoL;
using HarmonyLib;

namespace APIShared.Patching {}
namespace BugfixesAndQoL.MapPings
{
    internal static class BugfixesAndQoLPlugin { internal const string PluginGuid=Plugin.PluginGuid; }
    internal static class SafeTranspiler
    {
        internal static System.Collections.Generic.IEnumerable<CodeInstruction> Run(string owner,string id,
            System.Collections.Generic.IEnumerable<CodeInstruction> input,
            Func<System.Collections.Generic.IEnumerable<CodeInstruction>,System.Collections.Generic.IEnumerable<CodeInstruction>> edit,
            BepInEx.Logging.ManualLogSource log,Action<bool> notify)=>VanillaQoL.SafeTranspiler.Run(owner,id,input,edit,log,notify);
    }
    internal static class RadarCapture
    {
        internal static bool TryGet(out RadarProjection projection){projection=RadarFrame.Displayed;return RadarFrame.Ready;}
    }

    // Local presentation only. The chat recipient list and PingNetwork are deliberately absent.
    internal sealed class PingRuntime
    {
        internal static readonly PingRuntime Instance=new PingRuntime();
        readonly PingView view;
        bool armed,localPanel,failed;
        int armedFrame,lastFrame=-1;
        MainHUD attached;
        HUD_MPChatPanel draftPanel;
        internal bool Multiplayer=>Director.instance?.MultiplayerGame==true;
        static MainViewModel Main=>MainViewModel.viewModelLoaded?MainViewModel.Instance:null;
        internal bool Ready=>Director.instance?.SimRunning==true && GameMap.instance!=null &&
            Main?.Show_InGame==true && Main.Show_InGameUI && GameData.Instance?.lastGameState!=null;
        internal bool Enabled=>!failed && PingInput.Available;
        PingRuntime(){view=new PingView(this);}
        internal static void Install()
        {
            PingInput.Install(Instance,Plugin.Log);
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix:new HarmonyMethod(typeof(PingRuntime),nameof(Reset)));
            Application.onBeforeRender+=Instance.Render;
        }
        static void Reset()
        {
            Instance.Cancel();
            Instance.localPanel=Instance.failed=false;
            Instance.attached=null;
            Instance.view.Clear();
        }
        internal void Info(string text)=>Plugin.Log.LogInfo(text);
        internal void Error(string text)=>Plugin.Log.LogError(text);
        void Render()
        {
            if(lastFrame==Time.frameCount || !Enabled)return;
            lastFrame=Time.frameCount;
            if(!Ready){Cancel();localPanel=false;return;}
            var main=Main;
            if(main.HUDRoot==null || !main.MainUILoaded)return;
            try
            {
                if(attached!=main.HUDRoot)
                {
                    var hud=main.HUDRoot;
                    if(hud.FindName("SerpSendMapPing")==null)
                    {
                        var root=(Noesis.Panel)hud.Content;
                        Noesis.Button anchor=null;
                        foreach(var item in root.Children)
                            if(item is Noesis.Button b && b.CommandParameter as string=="2" &&
                                Noesis.BindingOperations.GetBinding(b,Noesis.Button.CommandProperty)?.Path?.Path=="ButtonRadarZoomCommand")
                            {anchor=b;break;}
                        if(anchor==null)throw new InvalidOperationException("Radar zoom anchor");
                        var button=OriginalUi.Element("Ping","SerpSendMapPing",root);
                        root.Children.Insert(root.Children.IndexOf(anchor)+1,button);
                        hud.RegisterName("SerpSendMapPing",button);
                    }
                    attached=hud;
                }
                bool modal=Modal(main) || main.Show_HUD_MissionOver || main.Show_HUD_Confirmation;
                if(modal || !Application.isFocused){Cancel();localPanel=false;}
                view.Render(main,Multiplayer,armed,localPanel,modal);
            }
            catch(Exception e){failed=true;Cancel();view.Clear();Error(e.ToString());}
        }
        internal void ToggleLocalPanel()
        {
            if (!Enabled || !Ready || Multiplayer || !Application.isFocused) return;
            if (armed) { Cancel(); return; }
            MainViewModel main = Main;
            if (main == null || main.AlliesPanelVisible || Modal(main)) { localPanel = false; return; }
            // In skirmish, vanilla owns this key and toggles the Allies panel itself.
            if (Director.instance?.SkirmishModeGame != true) localPanel = !localPanel;
        }

        internal bool CloseWithEscape()
        {
            if (!armed && !localPanel) return false;
            Cancel();
            localPanel = false;
            return true;
        }

        internal void Arm(bool fromChat) => ArmTargeting(fromChat, fromMinimap: false);

        internal void ArmFromMinimap() => ArmTargeting(fromChat: false, fromMinimap: true);

        private void ArmTargeting(bool fromChat, bool fromMinimap)
        {
            if (!Ready || !Enabled) return;
            MainViewModel main = Main;
            if (main == null || Modal(main)) return;
            if (fromChat)
            {
                if (!main.MPChatVisible || main.HUDMPChatPanel == null) return;
            }
            else if (main.MPChatVisible || (Multiplayer && !fromMinimap) ||
                (fromMinimap && main.AlliesPanelVisible)) return;

            draftPanel=fromChat && Multiplayer?main.HUDMPChatPanel:null;
            if (fromChat)
            {
                main.HUDMPChatPanel.Keyboard.ClearFocus();
                main.MPChatVisible = false;
            }
            else if (main.AlliesPanelVisible)
                HUD_AlliesPanel.Open(false);

            localPanel = false;
            armed = true;
            armedFrame = Time.frameCount;
        }

        internal bool CanTarget()
        {
            if (!armed || armedFrame == Time.frameCount) return false;
            MainViewModel main = Main;
            if (!Enabled || !Ready || !Application.isFocused || main == null ||
                Modal(main) || main.MPChatVisible || main.AlliesPanelVisible)
            {
                Cancel();
                return false;
            }
            return true;
        }

        private static bool Modal(MainViewModel main) => main.Show_HUD_Briefing ||
            main.Show_HUD_IngameMenu || main.Show_HUD_Options || main.Show_HUD_OptionsMP ||
            main.Show_HUD_LoadSaveRequester || main.Show_HUD_LoadSaveRequesterMP ||
            main.Show_HUD_LoadSaveRequesterTrails;

        internal bool TryRadarPointer(Vector3 pointer, out PingPoint uv) =>
            PingView.TryRadarPointer(Main, pointer, out uv);

        internal bool MinimapButtonUnderPointer => view.MinimapButtonUnderPointer;

        internal void Place(Vector3 pointer, bool radar, PingPoint uv, bool keepArmed)
        {
            int x, y;
            if (radar)
            {
                if (!RadarCapture.TryGet(out var projection) || !projection.TryTile(uv.X, uv.Y, out x, out y)) return;
            }
            else if (!TryWorldPointer(pointer, out x, out y)) return;
            if (!TryTile(x, y, out _, out _, out _)) return;

            var panel=draftPanel;
            if (!keepArmed || panel!=null) Cancel();
            int player = GameData.Instance.playerID;
            Show(x, y, player);
            // Returning to the same panel preserves Vanilla's recipients. Only the player sends.
            var main=Main;
            if(panel==null || main==null || !ReferenceEquals(main.HUDMPChatPanel,panel) ||
                main.MPChatVisible || Modal(main) || !Multiplayer)return;
            main.MPChatVisible=true;
            if(!(panel.FindName("MPChatMessageTextBox") is Noesis.TextBox input))return;
            string draft=AppendCoordinates(input.Text,input.MaxLength,x,y);
            if(draft!=input.Text)input.Text=draft;
            input.Focus();
            input.CaretIndex=draft.Length;
        }

        internal static string AppendCoordinates(string text,int limit,int x,int y)
        {
            text=text??"";
            if((uint)x>=800 || (uint)y>=800)return text;
            string suffix=string.Format(System.Globalization.CultureInfo.InvariantCulture,"[{0}, {1}]",x,y);
            string next=text.Length==0?suffix:text+" "+suffix;
            return limit>0 && next.Length>limit?text:next;
        }

        private static bool TryWorldPointer(Vector3 pointer, out int x, out int y)
        {
            x = y = 0;
            Vector3 world = default;
            Vector3Int cell = default;
            int depth = 0;
            GameMap map = GameMap.instance;
            map.CalcMapTileFromMousePos(pointer, ref world, ref cell, ref depth);
            GameMapTile tile = map.getMapTile(cell.x, cell.y);
            if (tile == null) return false;
            x = tile.gameMapX;
            y = tile.gameMapY;
            return true;
        }

        internal void Cancel()
        {
            draftPanel=null;
            armed = false;
        }

        internal void Show(int x, int y, int player)
        {
            if (!Enabled || !Ready || !TryTile(x, y, out _, out _, out _)) return;
            view.Add(x, y, player);
        }

        internal static bool TryTile(int x, int y, out int cellX, out int cellY, out GameMapTile tile)
        {
            cellX = cellY = 0;
            tile = null;
            GameMap map = GameMap.instance;
            if (map == null || (uint)x >= 800 || (uint)y >= 800) return false;
            map.mapGameTileToTilemapCoord(x, y, out cellX, out cellY);
            tile = map.getMapTile(cellX, cellY);
            return tile != null && tile.gameMapX == x && tile.gameMapY == y;
        }


    }
}
