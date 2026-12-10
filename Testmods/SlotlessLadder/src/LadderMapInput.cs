using System;
using System.Threading;
using HarmonyLib;

namespace SlotlessLadder
{
    // Test input at the same managed-to-native boundary as UiAcceptance's map clicks.
    internal sealed class LadderMapInput : IDisposable
    {
        private const int Idle = 0, Down = 1, Consumed = 2, Up = 3;
        private const string PatchOwner = Plugin.Guid + ".map-input";
        private static readonly object InstallLock = new object();
        private static LadderMapInput active;
        private static bool installed;

        private readonly int x;
        private readonly int y;
        private readonly bool useRightButton;
        private int clickState;

        internal LadderMapInput(int x, int y)
        {
            this.x = x;
            this.y = y;
            useRightButton = !ConfigSettings.Settings_SH1RTSControls;
            EnsureInstalled();
            if (Interlocked.CompareExchange(ref active, this, null) != null)
                throw new InvalidOperationException("Another ladder fixture already owns managed map input.");
        }

        internal void Click()
        {
            if (Volatile.Read(ref active) != this || Interlocked.CompareExchange(ref clickState, Down, Idle) != Idle)
                throw new InvalidOperationException("The ladder fixture can send one click while it owns managed map input.");
        }

        internal bool ClickConsumed => Volatile.Read(ref clickState) == Consumed;

        public void Dispose() => Interlocked.CompareExchange(ref active, null, this);

        private static void EnsureInstalled()
        {
            lock (InstallLock)
            {
                if (installed) return;
                var preDll = AccessTools.DeclaredMethod(typeof(EditorDirector), "preDLLCallActions",
                    new[] { typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
                var mouseState = AccessTools.DeclaredMethod(typeof(EditorDirector), "getMouseStateForEngine",
                    new[] { typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() });
                if (preDll?.ReturnType != typeof(void) || mouseState?.ReturnType != typeof(int) ||
                    AccessTools.DeclaredField(typeof(EditorDirector), "overNoesisUI")?.FieldType != typeof(bool))
                    throw new InvalidOperationException("The managed map input contract changed.");

                var harmony = new Harmony(PatchOwner);
                try
                {
                    harmony.Patch(preDll, postfix: Postfix(nameof(PublishTile)));
                    harmony.Patch(mouseState, postfix: Postfix(nameof(PublishButtons)));
                    installed = true;
                }
                catch
                {
                    harmony.Unpatch(preDll, HarmonyPatchType.Postfix, PatchOwner);
                    harmony.Unpatch(mouseState, HarmonyPatchType.Postfix, PatchOwner);
                    throw;
                }
            }
        }

        private static HarmonyMethod Postfix(string name) =>
            new HarmonyMethod(typeof(LadderMapInput), name) { priority = Priority.First };

        private static void PublishTile(ref int mouseOverX, ref int mouseOverY, ref bool ___overNoesisUI)
        {
            var input = Volatile.Read(ref active);
            if (input == null) return;
            mouseOverX = input.x;
            mouseOverY = input.y;
            // In a background desktop the real cursor may count as over a Noesis panel.
            ___overNoesisUI = false;
        }

        private static void PublishButtons(ref int __result, ref bool rightDown, ref bool rightUp)
        {
            var input = Volatile.Read(ref active);
            if (input == null) return;
            int state = Volatile.Read(ref input.clickState);
            bool click = state == Down || state == Up;
            __result = click && !input.useRightButton ? state : Idle;
            rightDown = input.useRightButton && state == Down;
            rightUp = input.useRightButton && state == Up;
            if (click)
                Volatile.Write(ref input.clickState, state == Down ? Up : Consumed);
        }
    }
}
