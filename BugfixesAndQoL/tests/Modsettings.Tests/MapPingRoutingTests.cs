using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

internal static partial class Program
{
    // Load the shipped game types without constructing a Noesis panel or starting Unity or Steam.
    // The test stops at the real pending-send queue, before any peer has confirmed its session.
    private static void MapPingRoutingTests()
    {
        Assembly game = Assembly.Load("Assembly-CSharp");
        Type platformType = game.GetType("Platform_Multiplayer", true);
        object platform = platformType.GetProperty("Instance", All).GetValue(null, null);
        Type memberType = platformType.GetNestedType("MPGameMember", All);
        FieldInfo membersField = platformType.GetField("gameMembers", All);
        var members = (IList)Activator.CreateInstance(membersField.FieldType);
        membersField.SetValue(platform, members);

        const ulong ally = 102, enemy = 103, replacement = 109;
        Member(5, 101, self: true);
        Member(3, ally);
        Member(7, enemy);
        Member(8, 104, ai: true);
        Member(1, 105, kicked: true);
        Member(2, 106, connected: false);

        Type dataType = game.GetType("GameData", true);
        object data = dataType.GetProperty("Instance", All).GetValue(null, null);
        PropertyInfo lastState = dataType.GetProperty("lastGameState", All);
        object state = FormatterServices.GetUninitializedObject(lastState.PropertyType);
        lastState.PropertyType.GetField("player_register", All).SetValue(state,
            new short[] { 0, 5, 3, 7, 8, 1, 2, -1, -1 });
        lastState.SetValue(data, state, null);

        Type panelType = game.GetType("CrusaderDE.HUD_MPChatPanel", true);
        object panel = FormatterServices.GetUninitializedObject(panelType);
        GC.SuppressFinalize(panel);
        FieldInfo panelHandle = panelType.GetField("swigCPtr", All);
        FieldInfo selection = panelType.GetField("multiplayerChatSelectedPlayers", All);
        var flags = new bool[9];
        selection.SetValue(panel, flags);
        panelType.GetMethod("InitNewMPGame", All).Invoke(panel, null);

        object settings = Model(true, true, "EnableMapPings", true);
        Type runtimeType = mod.GetType("BugfixesAndQoL.MapPings.PingRuntime", true);
        object runtime = Activator.CreateInstance(runtimeType, All, null, new[] { null, settings }, null);
        object network = runtimeType.GetField("network", All).GetValue(runtime);
        Type networkType = network.GetType();
        networkType.GetField("chatRecipients", All).SetValue(network, selection);
        MethodInfo capture = networkType.GetMethod("CaptureChatRecipients", All);
        MethodInfo send = networkType.GetMethod("SendPing", All);
        var pending = (IList)networkType.GetField("pending", All).GetValue(network);
        object session = networkType.GetField("session", All).GetValue(network);
        session.GetType().GetMethod("Begin", All).Invoke(session, new object[] { 100UL });
        Type input = mod.GetType("BugfixesAndQoL.MapPings.PingInput", true);
        input.GetField("installed", All).SetValue(null, true);
        input.GetField("transformed", All).SetValue(null, true);

        Verify("Vanilla initial All", ally, enemy);
        // These are Vanilla's resulting selection flags. The game UI itself is outside this test.
        SetFlags(1, 2, 4);
        Verify("Team including an AI slot", ally);
        SetFlags(3, 5, 6);
        Verify("Enemies including a kicked and a disconnected slot", enemy);
        SetFlags(3);
        Verify("Individual enemy", enemy);
        SetFlags(2);
        Verify("Individual ally", ally);
        SetFlags(1);
        Verify("Only self selected");
        SetFlags();
        Verify("Empty selection");

        SetFlags(2);
        ulong[] previouslySelected = Capture();
        members.RemoveAt(1);
        Member(3, replacement);
        Queue(previouslySelected);
        Check(pending.Count == 0, "A replacement Steam ID must not inherit the selected in-match slot");
        Verify("A new click can target the current occupant", replacement);

        void SetFlags(params int[] selected)
        {
            Array.Clear(flags, 0, flags.Length);
            foreach (int slot in selected) flags[slot] = true;
        }

        ulong[] Capture()
        {
            // Noesis's managed equality considers an empty handle null. Give that guard a
            // sentinel for this managed field read only; never call a Noesis native method.
            panelHandle.SetValue(panel, new HandleRef(panel, new IntPtr(1)));
            try { return (ulong[])capture.Invoke(network, new[] { panel }); }
            finally { panelHandle.SetValue(panel, default(HandleRef)); }
        }

        void Queue(ulong[] snapshot)
        {
            pending.Clear();
            send.Invoke(network, new object[] { snapshot, 430, 410 });
        }

        void Verify(string scenario, params ulong[] expected)
        {
            ulong[] snapshot = Capture();
            Check(snapshot.OrderBy(id => id).SequenceEqual(expected), scenario + " resolves Steam IDs: expected [" +
                string.Join(",", expected) + "], got [" + string.Join(",", snapshot) + "]");
            Queue(snapshot);
            ulong[] queued = pending.Cast<object>()
                .Select(ping => (ulong)ping.GetType().GetField("Peer", All).GetValue(ping))
                .OrderBy(id => id).ToArray();
            Check(queued.SequenceEqual(expected), scenario + " queues Steam IDs: expected [" +
                string.Join(",", expected) + "], got [" + string.Join(",", queued) + "]");
        }

        void Member(int playerId, ulong steamId, bool self = false, bool ai = false, bool kicked = false, bool connected = true)
        {
            object member = FormatterServices.GetUninitializedObject(memberType);
            memberType.GetField("playerID", All).SetValue(member, playerId);
            memberType.GetField("steamID", All).SetValue(member, steamId);
            memberType.GetField("isSelf", All).SetValue(member, self);
            memberType.GetField("skirmishAI", All).SetValue(member, ai);
            memberType.GetField("kicked", All).SetValue(member, kicked);
            memberType.GetField("stillWithSteamConnection", All).SetValue(member, connected);
            members.Add(member);
        }
    }
}
