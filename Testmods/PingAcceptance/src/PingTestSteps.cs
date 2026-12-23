using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CrusaderDE;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using UnityEngine;

namespace InGameTestFramework
{
    internal static class PingTestSteps
    {
        private sealed class Ping
        {
            internal readonly int X, Y, Player;

            internal Ping(Step step)
            {
                X = step.Int(0);
                Y = step.Int(1);
                Player = step.Int(2);
            }

            public override string ToString() => $"tile={X},{Y} player={Player}";
        }

        internal static void Register()
        {
            Runner.Register("PingTest.Center", Center);
            Runner.Register("PingTest.SetupTeams", SetupTeams);
            Runner.Register("PingTest.ExpectTeams", ExpectTeams);
            Runner.Register("PingTest.Place", Place);
            Runner.Register("PingTest.Expect", Expect);
            Runner.Register("PingTest.Mute", Mute);
            Runner.Register("PingTest.WaitClear", WaitClear);
            Runner.Register("PingTest.ExpectAbsent", ExpectAbsent);
            Runner.Register("PingTest.ExpectUnaddressed", ExpectUnaddressed);
        }

        internal static object Runtime()
        {
            Runner.Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("BugfixesAndQoL_Serp", out var plugin),
                "BugfixesAndQoL must be loaded");
            object runtime = Read(plugin.Instance, "runtime");
            Runner.Require(runtime != null, "BugfixesAndQoL runtime must be initialized");
            object mapPings = Read(runtime, "mapPings");
            Runner.Require(mapPings != null, "map pings must be initialized");
            return mapPings;
        }
        private static object Read(object owner, string member) =>
            GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);
        private static IList Markers(object runtime) => (IList)Read(Read(runtime, "view"), "markers");

        private static void RequirePair()
        {
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.Mode.RealNetworkGameMembers == 2,
                "the ping scenario requires a live match with two human players");
        }

        private static IEnumerable<Wait> Center(Step step)
        {
            RequirePair();
            yield return new Until("PingTest mission readiness", () => (bool)Read(Runtime(), "Ready"));
            int x = step.Int(0), y = step.Int(1);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
            yield return new Delay(650);
            Vector3 world = WorldAnchor(x, y);
            if (!NearCenter(Camera.main.WorldToViewportPoint(world)))
            {
                // The normal navigator may defer a camera move. Run on the same Unity
                // thread with the exact world coordinate PingTest uses to draw the mark.
                CameraControls2D.instance.setCameraPos(world.x, world.y);
                GameMap.instance.PreCalcScreenCentre();
            }
            yield return new Until("camera shows the projected test-tile cluster", () => NearCenter(Camera.main.WorldToViewportPoint(world)));
            AcceptLog.Info($"PING_TEST_CAMERA tile={x},{y} viewport={Camera.main.WorldToViewportPoint(world).ToString("F3")}");
        }

        private static IEnumerable<Wait> SetupTeams(Step step)
        {
            bool allies = bool.Parse(step.Arg(0));
            var main = MainViewModel.Instance;
            var lobby = main.FRONTMultiplayer;
            var room = lobby.currentLobby;
            Runner.Require(room?.isHost == true && !FRONT_Multiplayer.skirmishGame && room.CountAIPlayers() == 0,
                "team fixture requires the private host lobby without AI");
            var humans = room.members.Where(member => !member.dummyToBeKicked &&
                (!member.SkirmishMember || member.SkirmishHumanMember)).ToArray();
            Runner.Require(humans.Length == 2, "team fixture requires two humans");
            var host = humans.Single(member => member.IsSelf());
            var peer = humans.Single(member => !member.IsSelf());
            if (allies)
            {
                const int lordPickerIndex = (int)AILords.SK_SALADIN - 1;
                lobby.SkirmishAIAddClick(lordPickerIndex.ToString(CultureInfo.InvariantCulture));
                yield return new Until("Vanilla opponent added to the lobby", () => room.CountAIPlayers() == 1);
            }

            if ((room.getTeam(host) == room.getTeam(peer)) != allies)
            {
                lobby.ButtonClicked("ShowTeams");
                try
                {
                    var order = (Platform_Multiplayer.MPLobbyMember[])Read(lobby, "orderTeamMembers");
                    int peerFace = Array.IndexOf(order, peer) + 1;
                    int hostFace = Array.IndexOf(order, host) + 1;
                    Runner.Require(peerFace > 0 && hostFace > 0, "team picker needs both human faces");
                    lobby.ButtonClicked("TeamFace" + peerFace.ToString(CultureInfo.InvariantCulture));
                    lobby.ButtonClicked(allies ? "TeamFace" + hostFace.ToString(CultureInfo.InvariantCulture) : "TeamFaceCancel");
                }
                finally { main.Show_SkirmishTeamsPanel = false; }
            }

            int hostTeam = room.getTeam(host), peerTeam = room.getTeam(peer);
            Runner.Require(hostTeam > 0 && peerTeam > 0 && (hostTeam == peerTeam) == allies,
                "Vanilla lobby did not apply the requested human teams");
            if (allies)
            {
                var ai = room.members.Single(member => member.SkirmishMember && !member.SkirmishHumanMember && !member.dummyToBeKicked);
                Runner.Require(room.getTeam(ai) > 0 && room.getTeam(ai) != hostTeam, "AI must be on the opposing team");
            }
            AcceptLog.Info($"PING_TEST_LOBBY_TEAMS allies={allies} host={hostTeam} peer={peerTeam} ai={room.CountAIPlayers()}");
        }

        private static IEnumerable<Wait> ExpectTeams(Step step)
        {
            RequirePair();
            bool allies = bool.Parse(step.Arg(0));
            var multiplayer = Platform_Multiplayer.Instance;
            var active = multiplayer.gameMembers.Where(player => player != null && !player.kicked).ToArray();
            var humans = active.Where(player => !player.skirmishAI).ToArray();
            Runner.Require(humans.Length == 2 && active.Length == (allies ? 3 : 2), "unexpected live team roster");
            var teams = GameData.Instance.lastGameState.teams;
            int first = teams[humans[0].playerID], second = teams[humans[1].playerID];
            Runner.Require((first == second) == allies && (!allies || teams[active.Single(player => player.skirmishAI).playerID] != first),
                "live teams differ from the requested fixture");
            int self = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            int other = humans.Single(player => player.playerID != self).playerID;
            Runner.Require(!Platform_Multiplayer.MPChatMuted && !multiplayer.IsChatMute(other),
                "the local chat and the other human need to be unmuted");
            AcceptLog.Info($"PING_TEST_MISSION_TEAMS allies={allies} self={self} peer={other} teams={first},{second}");
            yield break;
        }

        private static IEnumerable<Wait> Place(Step step)
        {
            RequirePair();
            var ping = new Ping(step);
            Runner.Require(GamePlayerManagerAPI.Instance.GetLocalPlayerId() == ping.Player,
                "the ping must be sent from the expected player slot");
            object runtime = Runtime();
            var main = MainViewModel.Instance;
            string entry = step.Arg(3, "chat");
            bool localOnly = entry == "minimap-local", chat = entry == "chat";
            bool group = entry == "minimap-team" || entry == "minimap-enemies";
            Runner.Require(chat || localOnly || group || entry == "minimap",
                "expected chat, minimap, minimap-local, minimap-team or minimap-enemies");
            var players = Platform_Multiplayer.Instance.gameMembers.Where(player => player != null &&
                !player.kicked && !player.skirmishAI).ToArray();
            Runner.Require(players.Length == 2, "expected exactly two current human chat slots");
            var other = players.Single(player => player.playerID != ping.Player);
            var game = GameData.Instance.lastGameState;
            int ownRegister = game.player_register[ping.Player], otherRegister = game.player_register[other.playerID];
            bool expectPeer = !localOnly && (!group ||
                (game.teams[ping.Player] == game.teams[other.playerID]) == (entry == "minimap-team"));
            string selection = group ? (entry == "minimap-team" ? "TEAM" : "ENEMIES") : "ALL";
            if (chat || localOnly || group)
            {
                var panel = OpenChat(main);
                Button selector = null;
                yield return new Until("the Vanilla " + selection + " chat button", () =>
                    ButtonReady(selector = FindChatButton(panel, selection)));
                foreach (Wait wait in InputSteps.ClickElement(selector, "MPChat " + selection)) yield return wait;
                var recipients = (List<int>)Read(panel, "multiplayerIngameChatRecipients");
                Runner.Require(ownRegister > 0 && otherRegister > 0 && ownRegister != otherRegister &&
                    recipients.Contains(ownRegister) == (selection != "ENEMIES") &&
                    recipients.Contains(otherRegister) == (localOnly || expectPeer), "Vanilla selected unexpected human chat recipients");
                if (localOnly)
                {
                    int row = Array.IndexOf((int[])Read(panel, "multiplayerMapping"), other.playerID);
                    Runner.Require(row >= 0, "the excluded peer has no chat row");
                    string name = "MPChatPlayer" + (row + 1).ToString(CultureInfo.InvariantCulture);
                    Button recipient = null;
                    yield return new Until("the excluded peer's chat button", () => ButtonReady(recipient = panel.FindName(name) as Button));
                    foreach (Wait wait in InputSteps.ClickElement(recipient, name)) yield return wait;
                    Runner.Require(!recipients.Contains(otherRegister), "Vanilla chat still targets the excluded peer");
                }
                if (!chat) panel.ToggleMultiplayerChat();
            }
            if (!chat) Runner.Require(!main.MPChatVisible, "chat must be closed before using the minimap button");

            var view = Read(runtime, "view");
            Button button = null;
            string buttonField = chat ? "chat" : "minimapButton";
            yield return new Until("the map ping " + buttonField + " button", () =>
                ButtonReady(button = Read(view, buttonField) as Button));

            // Paired hosts render on an unfocused desktop. Use the actual radar projection
            // and placement entry, leaving the global mouse and keyboard untouched.
            Type radar = runtime.GetType().Assembly.GetType("BugfixesAndQoL.MapPings.RadarCapture", throwOnError: true);
            Type projection = runtime.GetType().Assembly.GetType("BugfixesAndQoL.MapPings.RadarProjection", throwOnError: true);
            MethodInfo readProjection = radar.GetMethod("TryGet", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { projection.MakeByRefType() }, null);
            MethodInfo normalize = projection.GetMethod("Normalized", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(double), typeof(double) }, null);
            Runner.Require(readProjection?.ReturnType == typeof(bool) && normalize != null,
                "PingTest radar projection contract has changed");
            object[] output = { null };
            yield return new Until("displayed radar projection", () => (bool)readProjection.Invoke(null, output));
            object pointer = normalize.Invoke(output[0], new object[] { (double)ping.X, (double)ping.Y });
            MethodInfo place = runtime.GetType().GetMethod("Place", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(Vector3), typeof(bool), normalize.ReturnType, typeof(bool) }, null);
            Runner.Require(place?.ReturnType == typeof(void), "PingTest placement contract has changed");

            // ClickElement issues the click synchronously, then yields a settling delay.
            // Place in that same frame because PingInput cancels unfocused aiming on the next Update.
            using (var click = InputSteps.ClickElement(button, "Map ping " + entry).GetEnumerator())
                click.MoveNext();
            Runner.Require((bool)Read(runtime, "armed") && !main.MPChatVisible, "the button did not arm ping placement with chat closed");
            var snapshot = (ulong[])Read(runtime, "recipients");
            Runner.Require(expectPeer ? snapshot.Length == 1 && snapshot[0] == other.steamID : snapshot.Length == 0,
                "ping recipients did not match the chat selection");
            place.Invoke(runtime, new[] { (object)Vector3.zero, true, pointer, false });
            Runner.Require(FindMarker(runtime, ping) != null && !(bool)Read(runtime, "armed"), "ping placement did not create its local marker");
            AcceptLog.Info($"PING_TEST_PLACE recipient={(expectPeer ? "peer" : "local")} selection={selection} source={entry}/radar {ping}");
        }

        private static IEnumerable<Wait> Expect(Step step)
        {
            RequirePair();
            var ping = new Ping(step);
            object runtime = Runtime();
            Noesis.Color colour = ExpectedColour(ping.Player);
            Stopwatch waiting = Stopwatch.StartNew(), observed = null;
            bool absentLogged = false, firstLogged = false, lateLogged = false;
            yield return new Until("rendered world marker and minimap waves for " + ping, () =>
            {
                object marker = FindMarker(runtime, ping);
                if (marker == null)
                {
                    if (!absentLogged && waiting.ElapsedMilliseconds >= 6500)
                    {
                        absentLogged = true;
                        AcceptLog.Info($"PING_TEST_VISUAL_PENDING {ping} matching-marker=absent active-markers={Markers(runtime).Count}");
                    }
                    return false;
                }

                if (observed == null) observed = Stopwatch.StartNew();
                object world = Read(marker, "World"), radar = Read(marker, "Radar");
                bool worldVisible = PulseVisible(world, colour), radarVisible = PulseVisible(radar, colour);
                if (worldVisible && radarVisible)
                {
                    VerifyPulseScale(world, radar);
                    return true;
                }
                long age = observed.ElapsedMilliseconds;
                if (!firstLogged && age >= 500 || !lateLogged && age >= 3500)
                {
                    if (!firstLogged) GameSteps.CaptureScreenshot(step.Arg(3) + "-pending");
                    firstLogged = true;
                    lateLogged |= age >= 3500;
                    Vector3 pixel = Camera.main.WorldToScreenPoint(WorldAnchor(ping.X, ping.Y));
                    var main = MainViewModel.Instance;
                    var hud = main.HUDRoot;
                    AcceptLog.Info($"PING_TEST_VISUAL_PENDING {ping} ageMs={age} expected={Argb(colour)} " +
                        $"screen={pixel.ToString("F2")}/{Screen.width}x{Screen.height} " +
                        $"radarLoaded={main.RadarLoaded} radarImageVisible={hud?.RefRadarMapImage?.IsVisible} radarMovieOpacity={hud?.RefRadarME?.Opacity} " +
                        $"world={worldVisible}[{DescribePulse(world)}] radar={radarVisible}[{DescribePulse(radar)}]");
                    if (!radarVisible) AcceptLog.Info($"PING_TEST_RADAR_CONTEXT {ping} {DescribeRadarContext(runtime, main)}");
                }
                return false;
            });
            AcceptLog.Info($"PING_TEST_VISUAL {ping} colour={Argb(colour)} world=marker+two-waves minimap=marker+two-waves");
            GameSteps.CaptureScreenshot(step.Arg(3));
            yield return new Delay(500);
        }

        private static string DescribeRadarContext(object runtime, MainViewModel main)
        {
            var view = Read(runtime, "view");
            var image = main.HUDRoot?.RefRadarMapImage;
            var media = main.HUDRoot?.RefRadarME;
            Uri source = media?.Source;
            string sourceKind = source == null ? "null" : string.IsNullOrEmpty(source.OriginalString) ? "empty" : "set";
            var parent = image == null ? null : VisualTreeHelper.GetParent(image);
            int panelIndex = parent is Panel host ? host.Children.IndexOf(image) : -1;
            var selected = view.GetType().GetMethod("RadarImage", BindingFlags.Static | BindingFlags.NonPublic)
                ?.Invoke(null, new object[] { main });
            var canvas = Read(view, "minimap") as Canvas;
            var capture = runtime.GetType().Assembly.GetType("BugfixesAndQoL.MapPings.RadarCapture");
            object projectionReady = capture?.GetMethod("TryGet", BindingFlags.Static | BindingFlags.NonPublic)
                ?.Invoke(null, new object[] { null });
            var sfx = SFXManager.instance;
            return $"source={sourceKind} binkPlaying={sfx?.binkIsPlaying} binkRequest={sfx?.requestBinkPlayState} " +
                $"imageLogicalParent={image?.Parent?.GetType().Name} imageVisualParent={parent?.GetType().Name} imageIndex={panelIndex} " +
                $"productionImageAccepted={selected != null} imageSize={image?.ActualWidth}x{image?.ActualHeight} " +
                $"canvasParent={canvas?.Parent?.GetType().Name} canvasSize={canvas?.Width}x{canvas?.Height} " +
                $"canvasVisible={canvas?.IsVisible} canvasChildren={canvas?.Children.Count} projectionReady={projectionReady}";
        }

        private static IEnumerable<Wait> Mute(Step step)
        {
            RequirePair();
            int player = step.Int(0);
            bool muted = bool.Parse(step.Arg(1));
            var multiplayer = Platform_Multiplayer.Instance;
            Runner.Require(multiplayer.IsChatMute(player) != muted, "the speaker must change state for this step");
            var main = MainViewModel.Instance;
            var panel = OpenChat(main);
            int row = Array.IndexOf((int[])Read(panel, "multiplayerMapping"), player);
            Runner.Require(row >= 0, "the target player has no chat row");
            string name = "MPChatPlayer" + (row + 1).ToString(CultureInfo.InvariantCulture) + "Mute";
            Button speaker = null;
            yield return new Until("the Vanilla speaker button " + name, () => ButtonReady(speaker = panel.FindName(name) as Button));
            foreach (Wait wait in InputSteps.ClickElement(speaker, name)) yield return wait;
            Runner.Require(multiplayer.IsChatMute(player) == muted, "the Vanilla speaker button did not change mute state");
            panel.ToggleMultiplayerChat();
            Runner.Require(!main.MPChatVisible, "chat did not close after changing mute state");
            AcceptLog.Info($"PING_TEST_MUTE player={player} muted={muted}");
        }

        private static IEnumerable<Wait> WaitClear(Step step)
        {
            object runtime = Runtime();
            yield return new Until("previous pings expire", () => Markers(runtime).Count == 0);
        }

        private static IEnumerable<Wait> ExpectAbsent(Step step)
        {
            RequirePair();
            var ping = new Ping(step);
            object runtime = Runtime();
            yield return new Delay(1500);
            Runner.Require(Platform_Multiplayer.Instance.IsChatMute(ping.Player) && Markers(runtime).Count == 0,
                "a ping marker appeared while its sender was muted");
            AcceptLog.Info("PING_TEST_MUTED_ABSENT " + ping);
            GameSteps.CaptureScreenshot(step.Arg(3));
            yield return new Delay(500);
        }

        private static IEnumerable<Wait> ExpectUnaddressed(Step step)
        {
            RequirePair();
            var ping = new Ping(step);
            object runtime = Runtime();
            Runner.Require(!Platform_Multiplayer.MPChatMuted && !Platform_Multiplayer.Instance.IsChatMute(ping.Player),
                "the excluded player must not also have the sender muted");
            yield return new Delay(1500);
            Runner.Require(FindMarker(runtime, ping) == null, "an excluded player received a ping marker");
            AcceptLog.Info("PING_TEST_UNADDRESSED_ABSENT " + ping);
        }

        private static HUD_MPChatPanel OpenChat(MainViewModel main)
        {
            var panel = main.HUDMPChatPanel;
            Runner.Require(panel != null && !Platform_Multiplayer.MPChatMuted, "the live MP chat panel must be enabled");
            if (!main.MPChatVisible) panel.ToggleMultiplayerChat();
            Runner.Require(main.MPChatVisible, "the Vanilla chat panel did not open");
            return panel;
        }

        private static Button FindChatButton(DependencyObject node, string selection)
        {
            if (node is Button button && Equals(button.CommandParameter, selection)) return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                Button match = FindChatButton(VisualTreeHelper.GetChild(node, i), selection);
                if (match != null) return match;
            }
            return null;
        }

        private static bool ButtonReady(Button button) => button?.IsVisible == true && button.IsEnabled &&
            button.ActualWidth > 0 && button.ActualHeight > 0;

        private static object FindMarker(object runtime, Ping ping) => Markers(runtime).Cast<object>()
            .SingleOrDefault(item => (int)Read(item, "X") == ping.X && (int)Read(item, "Y") == ping.Y);

        private static Noesis.Color ExpectedColour(int player)
        {
            int slot = SpriteMapping.RemapMPLoadedColour(player);
            Runner.Require((uint)slot < SpriteMapping.remapColours.Length, "the player has no Vanilla colour slot");
            int palette = SpriteMapping.remapColours[slot];
            Runner.Require(palette > 0 && palette < HUD_MPChatMessages.MPTeamColours.Length,
                "the player has no Vanilla chat palette colour");
            return HUD_MPChatMessages.MPTeamColours[palette];
        }

        private static bool PulseVisible(object pulse, Noesis.Color colour)
        {
            var core = (Ellipse)Read(pulse, "Core");
            var first = (Ellipse)Read(pulse, "firstRing");
            var second = (Ellipse)Read(pulse, "secondRing");
            return core.IsVisible && first.IsVisible && second.IsVisible &&
                core.Opacity > 0 && first.Opacity > 0 && second.Opacity > 0 && first.Width != second.Width &&
                MatchesColour(core.Fill, colour) && MatchesColour(first.Stroke, colour) && MatchesColour(second.Stroke, colour);
        }

        private static void VerifyPulseScale(object world, object radar)
        {
            var worldCore = (Ellipse)Read(world, "Core");
            var radarCore = (Ellipse)Read(radar, "Core");
            Runner.Require(worldCore.Width == 14 && radarCore.Width == 6, "world and minimap cores retain their original sizes");
            CheckRing("firstRing", 2);
            CheckRing("secondRing", 1.5f);

            void CheckRing(string ring, float radarStroke)
            {
                var worldShape = (Ellipse)Read(world, ring);
                var radarShape = (Ellipse)Read(radar, ring);
                Runner.Require(radarShape.StrokeThickness == radarStroke && worldShape.StrokeThickness == 2 * radarStroke,
                    ring + " keeps its minimap stroke and doubles it in the world");
                const float startDiameter = 4;
                Runner.Require(Math.Abs((worldShape.Width - startDiameter) - 3 * (radarShape.Width - startDiameter)) < 0.05f,
                    ring + " grows three times as far in the world at the same animation phase");
            }
        }

        private static bool MatchesColour(Brush brush, Noesis.Color expected) => brush is SolidColorBrush actual &&
            actual.Color.A == expected.A && actual.Color.R == expected.R && actual.Color.G == expected.G && actual.Color.B == expected.B;

        private static string Argb(Noesis.Color colour) => $"#{colour.A:X2}{colour.R:X2}{colour.G:X2}{colour.B:X2}";

        private static string DescribePulse(object pulse)
        {
            var core = (Ellipse)Read(pulse, "Core");
            var first = (Ellipse)Read(pulse, "firstRing");
            var second = (Ellipse)Read(pulse, "secondRing");
            return $"core:{DescribeShape(core, core.Fill)} first:{DescribeShape(first, first.Stroke)} second:{DescribeShape(second, second.Stroke)}";
        }

        private static string DescribeShape(Ellipse shape, Brush brush)
        {
            string colour = brush is SolidColorBrush solid ? Argb(solid.Color) : "none";
            var canvas = shape.Parent as Canvas;
            return $"{colour},visible={shape.IsVisible},opacity={shape.Opacity:F3},diameter={shape.Width:F2}," +
                $"center={Canvas.GetLeft(shape) + shape.Width / 2:F1},{Canvas.GetTop(shape) + shape.Height / 2:F1}," +
                $"canvas={canvas?.IsVisible}/{canvas?.ActualWidth:F1}x{canvas?.ActualHeight:F1}";
        }

        private static bool NearCenter(Vector3 viewport) => viewport.z > 0 &&
            viewport.x >= .2f && viewport.x <= .8f && viewport.y >= .2f && viewport.y <= .8f;

        private static Vector3 WorldAnchor(int x, int y)
        {
            var map = GameMap.instance;
            map.mapGameTileToTilemapCoord(x, y, out int cellX, out int cellY);
            GameMapTile tile = map.getMapTile(cellX, cellY);
            Runner.Require(tile != null && tile.gameMapX == x && tile.gameMapY == y,
                $"test tile {x},{y} is unavailable in the rendered map");
            float worldX = 0, worldY = 0;
            TilemapManager.instance.translateTileToScreenCoords(cellX, cellY, 1, ref worldX, ref worldY);
            return new Vector3(worldX, worldY + tile.testHeight, 0);
        }
    }
}
