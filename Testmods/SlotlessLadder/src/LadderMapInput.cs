using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using UnityEngine;

namespace SlotlessLadder
{
    // Test input at the same managed-to-native boundary as UiAcceptance's map clicks.
    internal sealed class LadderMapInput : IDisposable
    {
        private const int Idle = 0, Down = 1, Consumed = 2, Up = 3;
        private const string PatchOwner = Plugin.Guid + ".map-input";
        private static readonly object InstallLock = new object();
        private static LadderMapInput active;
        private static bool installed, pickerInstalled;
        private static FieldInfo troopVisuals;

        private int x;
        private int y;
        private readonly int targetId;
        private readonly uint targetIdentity;
        private readonly bool followUnit;
        private readonly bool useRightButton;
        private readonly object engineMonitor;
        private MainControls depthControls;
        private int previousBuildingDepth;
        private bool picked;
        private int clickState;

        internal LadderMapInput(int x, int y, int targetId = 0, uint targetIdentity = 0, bool followUnit = false)
        {
            this.x = x;
            this.y = y;
            this.targetId = targetId;
            this.targetIdentity = targetIdentity;
            this.followUnit = followUnit;
            useRightButton = !ConfigSettings.Settings_SH1RTSControls;
            EnsureInstalled();
            if (targetId != 0)
            {
                var monitor = AccessTools.DeclaredField(typeof(EngineInterface), "threadLock");
                engineMonitor = monitor?.FieldType == typeof(object) && monitor.IsStatic ? monitor.GetValue(null) : null;
                if (targetIdentity == 0 || engineMonitor == null)
                    throw new InvalidOperationException("The selected unit needs a validated identity and the engine input monitor.");
                EnsurePickerInstalled();
            }
            if (Interlocked.CompareExchange(ref active, this, null) != null)
                throw new InvalidOperationException("Another ladder fixture already owns managed map input.");
        }

        internal void Click()
        {
            if (Volatile.Read(ref active) != this || Interlocked.CompareExchange(ref clickState, Down, Idle) != Idle)
                throw new InvalidOperationException("The ladder fixture can send one click while it owns managed map input.");
        }

        internal bool ClickConsumed => Volatile.Read(ref clickState) == Consumed;

        public void Dispose()
        {
            if (engineMonitor == null)
            {
                Interlocked.CompareExchange(ref active, null, this);
                return;
            }
            lock (engineMonitor)
            {
                if (Interlocked.CompareExchange(ref active, null, this) == this &&
                    depthControls != null && ReferenceEquals(MainControls.instance, depthControls))
                    depthControls.mouseTileClickDepth = previousBuildingDepth;
            }
        }

        private static void EnsureInstalled()
        {
            lock (InstallLock)
            {
                if (installed) return;
                var preDll = ResolveInputMethod();
                var mouseState = AccessTools.DeclaredMethod(typeof(EditorDirector), "getMouseStateForEngine",
                    new[] { typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() });
                if (preDll?.ReturnType != typeof(void) || mouseState?.ReturnType != typeof(int) ||
                    AccessTools.DeclaredField(typeof(EditorDirector), "overNoesisUI")?.FieldType != typeof(bool))
                    throw new InvalidOperationException("The managed map input contract changed.");

                var harmony = new Harmony(PatchOwner);
                try
                {
                    harmony.Patch(preDll, postfix: FirstPriority(nameof(PublishTile)));
                    harmony.Patch(mouseState, postfix: FirstPriority(nameof(PublishButtons)));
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

        private static void EnsurePickerInstalled()
        {
            lock (InstallLock)
            {
                if (pickerInstalled) return;
                var selection = AccessTools.DeclaredField(typeof(EditorDirector), "underCursorChimpList");
                troopVisuals = AccessTools.DeclaredField(typeof(GameMap), "chimps");
                if (selection?.FieldType != typeof(int[]) || troopVisuals?.FieldType != typeof(Dictionary<int, Chimp>))
                    throw new InvalidOperationException("The managed unit-picking contract changed.");
                new Harmony(PatchOwner).Patch(ResolveInputMethod(), prefix: FirstPriority(nameof(PickTargetUnit)));
                pickerInstalled = true;
            }
        }

        private static MethodInfo ResolveInputMethod() =>
            AccessTools.DeclaredMethod(typeof(EditorDirector), "preDLLCallActions",
                new[] { typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });

        private static HarmonyMethod FirstPriority(string name) =>
            new HarmonyMethod(typeof(LadderMapInput), name) { priority = Priority.First };

        private static unsafe void PickTargetUnit(EditorDirector __instance, ref int[] ___underCursorChimpList)
        {
            var input = Volatile.Read(ref active);
            if (input == null || input.targetId == 0)
                return;
            input.picked = false;
            var camera = Camera.main;
            var map = GameMap.instance;
            if (map == null || camera == null ||
                !(troopVisuals.GetValue(map) is Dictionary<int, Chimp> troops) ||
                !troops.TryGetValue(input.targetId, out var sprite) ||
                !UnitAccess.TryGetById(input.targetId, out GameUnit* unit, out _) ||
                unit->r_GlobalId != input.targetIdentity || !UnitAccess.IsReallyAlive(unit) ||
                !input.followUnit && (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) != (input.x, input.y))
                return;

            var screen = camera.WorldToScreenPoint(sprite.position + new Vector3(0, sprite.bodyHeight / 2f, 0));
            var centre = new Vector2(screen.x, screen.y);
            var margin = new Vector2(12f, 12f);
            int[] units = null;
            int depth = -1;
            try { map.grabTroopsOnScreen(centre - margin, centre + margin, ref units, centre, ref depth); }
            catch (InvalidOperationException failure) when (failure.Message.IndexOf("Collection was modified", StringComparison.Ordinal) >= 0)
            {
                // Retry a visual-list change on the next engine frame before sending either button edge.
                return;
            }
            if (units == null || units.Length == 0 || units[0] != input.targetId)
                return;
            if (input.followUnit)
            {
                input.x = unit->r_CurrentTilePositionX;
                input.y = unit->r_CurrentTilePositionY;
            }
            ___underCursorChimpList = units;
            __instance.lastTroopOverDepth = depth;
            var controls = MainControls.instance;
            if (controls != null && GameTileManagerAPI.Instance.GetTileBuildingId((int)unit->r_CurrentPositionTileId) == 0)
            {
                if (!ReferenceEquals(input.depthControls, controls))
                {
                    input.depthControls = controls;
                    input.previousBuildingDepth = controls.mouseTileClickDepth;
                }
                // The native picker receives this depth minus 49. The sprite has no building ahead of it.
                controls.mouseTileClickDepth = short.MinValue + 1 + 49;
            }
            input.picked = true;
        }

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
            bool click = (state == Down || state == Up) && (input.targetId == 0 || input.picked);
            __result = click && !input.useRightButton ? state : Idle;
            rightDown = click && input.useRightButton && state == Down;
            rightUp = click && input.useRightButton && state == Up;
            if (click)
                Volatile.Write(ref input.clickState, state == Down ? Up : Consumed);
        }
    }
}
