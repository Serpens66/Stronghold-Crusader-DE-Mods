using System.Collections.Generic;

namespace BugfixesAndQoL.MapPings
{
    internal sealed class PingSession
    {
        private readonly Dictionary<ulong, ulong> peers = new Dictionary<ulong, ulong>();
        private readonly Dictionary<ulong, (ulong Source, long Sequence)> received =
            new Dictionary<ulong, (ulong, long)>();
        private long sequence;
        internal ulong Token { get; private set; }

        internal void Begin(ulong token)
        {
            Token = token;
            peers.Clear();
            received.Clear();
            sequence = 0;
        }

        internal long NextSequence() => ++sequence;
        internal bool HasPeer(ulong peer) => peers.ContainsKey(peer);
        internal bool TryPeer(ulong peer, out ulong token) => peers.TryGetValue(peer, out token);
        internal bool Confirm(ulong peer, ulong token)
        {
            if (received.TryGetValue(peer, out var inbound) && inbound.Source != token) return false;
            peers[peer] = token;
            return true;
        }

        internal bool RecordProbe(ulong peer, ulong source)
        {
            if (received.TryGetValue(peer, out var previous) && previous.Source == source) return false;
            received[peer] = (source, 0);
            if (peers.TryGetValue(peer, out ulong target) && target != source) peers.Remove(peer);
            return true;
        }

        internal bool Accept(ulong peer, ulong source, ulong destination, long incoming)
        {
            if (Token == 0 || destination != Token || incoming <= 0 ||
                !received.TryGetValue(peer, out var previous) ||
                previous.Source != source || previous.Sequence >= incoming) return false;
            received[peer] = (source, incoming);
            return true;
        }
    }
}
