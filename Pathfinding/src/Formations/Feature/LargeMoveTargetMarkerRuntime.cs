using BepInEx.Logging;
using SHCDESE.API.LowLevel;
using System;
using System.Runtime.InteropServices;

namespace Pathfinding
{
    internal sealed class LargeMoveTargetMarkerRuntime
    {
        // Shared by this mod's queue and formation features, rooted before hooks are installed.
        private static readonly object RendererSync = new object();
        internal static LargeMoveTargetMarkerRenderer Renderer { get; private set; }

        private static LargeMoveTargetMarkerRenderer GetRenderer(ManualLogSource log, Func<bool> enabled)
        {
            lock (RendererSync)
                return Renderer ?? (Renderer = new LargeMoveTargetMarkerRenderer(log, enabled));
        }

        private const int DrawListCountOffset = 0x622248;

        private readonly ManualLogSource log;
        private readonly PathfindingViewModel settings;
        private readonly LargeMoveTargetMarkerRenderer renderer;
        private bool overlayPassActive;

        public LargeMoveTargetMarkerRuntime(
            ManualLogSource log,
            PathfindingViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            renderer = GetRenderer(log, () => settings.EnableMod);
        }

        private bool FeatureEnabled =>
            settings.EnableMod && settings.EnableMoveFormationEnhancements && FormationFeature.RuntimeAvailable;

        public bool MarkerReplacementAvailable => renderer.ReplacementAvailable;

        public void ClearPreview() => renderer.ClearPreviewMarkerTiles();

        public void Install(
            bool markerReplacementEnabled,
            CrusaderLibraryLoadContext context,
            bool fixedLayoutHashValidated)
        {
            if (!markerReplacementEnabled)
                return;
            try
            {
                renderer.Install(context, fixedLayoutHashValidated);
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogHookInstallFailure(log, "Formation move target markers", "marker rendering", exception.ToString());
            }
        }

        public void ApplySetting()
        {
            if (!FeatureEnabled)
                Reset();
        }

        public void Reset()
        {
            overlayPassActive = false;
            renderer.Reset();
        }

        public void BeginOverlayPass(int tribeId)
        {
            overlayPassActive = settings.EnableMod && tribeId > 0;
            renderer.BeginOverlayPass(overlayPassActive);
            if (overlayPassActive)
                UnitCommands.UnitCommandPathAPI.Runtime?.CollectClimbingMoveMarkers(tribeId, renderer.AddPendingMoveMarker);
        }

        public void EndOverlayPass(bool completed)
        {
            overlayPassActive = false;
            renderer.EndOverlayPass(completed);
        }

        public bool TryCaptureOverflowCandidate(
            IntPtr drawManager,
            int category,
            int spriteId,
            int layer,
            int verticalOffset,
            int tileId,
            int flags)
        {
            if (!overlayPassActive || !FeatureEnabled ||
                !LargeMoveTargetOverflowModel.IsVanillaMoveTargetMarker(
                    category, spriteId, layer, verticalOffset, flags))
            {
                return true;
            }

            int drawCountBeforeOriginal = Marshal.ReadInt32(
                IntPtr.Add(drawManager, DrawListCountOffset));
            if (!LargeMoveTargetOverflowModel.IsRejectedByFullVanillaList(
                    drawCountBeforeOriginal))
            {
                return true;
            }

            return renderer.TryAddOverflowMarker(
                drawManager,
                category,
                spriteId,
                layer,
                verticalOffset,
                tileId,
                flags);
        }
    }
}
