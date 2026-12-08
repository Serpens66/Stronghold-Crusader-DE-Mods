using System;
using System.Threading;

namespace DesyncTest
{
    /// <summary>A process-local observer for execution of the native demolition command.</summary>
    public static class WallChoreObservation
    {
        private static Action<int, int, int, int, int, bool> observer;

        /// <summary>
        /// Register one passive callback on the simulation thread. Arguments are actual tick,
        /// player, command ID, planned tick, packed tile, and whether the handler returned.
        /// The callback must not change game state, block, or perform I/O.
        /// </summary>
        public static bool TryRegister(Action<int, int, int, int, int, bool> callback) =>
            callback != null && Interlocked.CompareExchange(ref observer, callback, null) == null;

        internal static Action<int, int, int, int, int, bool> Current => Volatile.Read(ref observer);
    }
}
