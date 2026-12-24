using System;
using System.IO;
using System.Linq;

namespace ExtraFeatures.Tests
{
    internal static class KnightOrderTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var mount = new KnightOrder { UnitId = 4, GlobalId = 5, PlayerId = 2, DelayMs = 120000,
                Elapsed = 9876543, Gold = 1000, StableId = 1, StableGlobalId = 9, Stall = 3, Mount = true };
            var dismount = new KnightOrder { UnitId = 2, GlobalId = 8, PlayerId = 1, DelayMs = 1000, Elapsed = 1000000 };
            foreach (var rows in new[] { Array.Empty<KnightOrder>(), new[] { mount }, new[] { mount, dismount }, new[] { dismount } })
            {
                var bytes = KnightOrder.Encode(rows, 8);
                var loaded = KnightOrder.Decode(bytes, 8);
                check(rows.SequenceEqual(loaded) && bytes.SequenceEqual(KnightOrder.Encode(loaded, 8)),
                    "KnightPending preserves progress, payment and horse on repeated save");
            }
            var staged = new[] { mount, dismount };
            check(KnightOrder.OwnedBy(staged, 5, 2) && KnightOrder.OwnedBy(staged, 8, 1)
                && !KnightOrder.OwnedBy(staged, 5, 1) && !KnightOrder.OwnedBy(staged, 7, 2)
                && !KnightOrder.OwnedBy(Array.Empty<KnightOrder>(), 5, 2),
                "Stop before first tick selects only the owner's restored units");
            void Reject(Action action)
            {
                try { action(); } catch (InvalidDataException) { return; }
                check(false, "KnightPending accepted invalid order");
            }
            Reject(() => KnightOrder.Decode(new byte[1], 8));
            Reject(() => KnightOrder.Encode(new[] { mount, mount }, 8));
            mount.Mount = false;
            Reject(() => KnightOrder.Encode(new[] { mount }, 8));
            dismount.Elapsed++;
            Reject(() => KnightOrder.Encode(new[] { dismount }, 8));
        }
    }
}
