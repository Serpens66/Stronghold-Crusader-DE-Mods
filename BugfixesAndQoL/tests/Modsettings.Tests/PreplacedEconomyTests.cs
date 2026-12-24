using System;
using System.Collections;
using System.IO;
using System.Reflection;

internal static partial class Program
{
    private static void PreplacedEconomyTests()
    {
        Type runtime = mod.GetType("BugfixesAndQoL.AIPreplacedBuildingFixRuntime", true);
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var decode = runtime.GetMethod("DecodeEconomy", BindingFlags.Static | BindingFlags.NonPublic);
        object Decode(byte[] data) => decode.Invoke(null, new object[] { data });
        void Reject(byte[] data)
        {
            try { Decode(data); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException || e.InnerException is EndOfStreamException)
            { Check(true, "Malformed record rejected"); return; }
            throw new Exception("Invalid economy record accepted.");
        }
        for (byte world = 0; world < 3; world++)
        {
            var empty = Decode(new byte[]{65,80,69,49,world});
            Check(Convert.ToByte(empty.GetType().GetField("World", fields).GetValue(empty)) == world, "Inactive status lost");
        }
        using (var stream = new MemoryStream())
        using (var w = new BinaryWriter(stream))
        {
            w.Write(0x31455041); w.Write((byte)3);
            w.Write(0); w.Write(1); // No portals, one enclosed player.
            w.Write(2); w.Write(50); w.Write(60); w.Write((byte)2); w.Write(true);
            void Tile(int tile) { w.Write((ushort)tile); w.Write((byte)(tile >> 16)); }
            for (int set = 0; set < 3; set++) { w.Write(1); Tile(100000); }
            w.Write(1); Tile(100000); Tile(99999); Tile(100001);
            w.Write((byte)4); w.Write(true); w.Write(false); w.Write((byte)1);
            byte[] valid = stream.ToArray();
            object snapshot = Decode(valid);
            var players = (IList)snapshot.GetType().GetField("Players", fields).GetValue(snapshot);
            Check(players.Count == 1 && players[0].GetType().GetProperty("EconomyFixState").GetValue(players[0]).ToString() == "ActiveBreach",
                "Active breach was reset to pending");
            // Exercise the production geometry writer without starting the native runtime or installing hooks.
            var fixture = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(runtime);
            IDictionary AttachDictionary(string name)
            {
                var field = runtime.GetField(name, fields);
                var dictionary = (IDictionary)Activator.CreateInstance(field.FieldType);
                field.SetValue(fixture, dictionary);
                return dictionary;
            }
            AttachDictionary("preplacedBuildings");
            AttachDictionary("players").Add(2, players[0]);
            runtime.GetField("wallBaselines", fields).SetValue(fixture, snapshot.GetType().GetField("Walls", fields).GetValue(snapshot));
            runtime.GetMethod("CacheGeometry", fields).Invoke(fixture, null);
            var geometry = (byte[])runtime.GetField("staticGeometry", fields).GetValue(fixture);
            Check(geometry.Length == valid.Length - 9 && System.Linq.Enumerable.SequenceEqual(geometry,
                new ArraySegment<byte>(valid, 5, geometry.Length)), "Re-saving changed the original enclosure or anchor tiles");
            for (int i = 0; i < valid.Length; i++)
            {
                byte[] truncated = new byte[i];
                Array.Copy(valid, truncated, i);
                Reject(truncated);
            }
            foreach (int index in new[] {0, 4, 5, 9, 13, 25, 26, 27, valid.Length - 4, valid.Length - 3, valid.Length - 1})
            {
                byte[] damaged = (byte[])valid.Clone();
                damaged[index] = 255;
                Reject(damaged);
            }
            valid[valid.Length - 1] = 0;
            Reject(valid);
            valid[valid.Length - 4] = 2;
            valid[valid.Length - 3] = 0;
            valid[valid.Length - 2] = 1;
            valid[valid.Length - 1] = 1;
            var pending = Decode(valid);
            var dirty = (System.Collections.Generic.HashSet<int>)pending.GetType().GetField("Dirty", fields).GetValue(pending);
            Check(dirty.Contains(2), "Open wall loss check lost");
        }
    }
}
