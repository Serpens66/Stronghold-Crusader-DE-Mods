using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared.WorldMutations;
using R3;
using SHCDESE.API;
using SHCDESE.DebugMenu;
using SHCDESE.EventAPI;
using SHCDESE.ImMenu.MapEditor;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class EditorBrushSteps
    {
        private const WorldMutationSource Source = WorldMutationSource.EditorHeightRaise;
        private const int CenterX = GameTileManagerAPI.MAX_WIDTH / 2, Y = GameTileManagerAPI.MAX_HEIGHT / 2;
        // Keep the cancellation fixture beyond the smallest brush and its 3-by-3 edge update.
        private const int CancelX = CenterX + 8;
        // The managed editor sends its smallest brush as selector 1 and uses state 2 for continuous paint.
        private const int BrushSize = 1, Paint = 2;
        private const int LandHeightFloor = 8, LandHeightCeiling = 128;
        private static readonly HeightObserver Observer = new HeightObserver();
        private static Sample active;

        internal static void Register()
        {
            Runner.Register("Editor.VerifyHeightBrush", Verify);
            Runner.Register("Editor.VerifyHeightMirror", VerifyMirror);
        }

        private static IEnumerable<Wait> VerifyMirror(Step step)
        {
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(Runner.Active.Role == "sp" && mission?.StartKind == APIShared.MissionStartKind.EditorCreated,
                "mirror verification needs a local editor world");
            var field = typeof(DebugMenuManager).GetField("_mirrorTool", BindingFlags.Instance | BindingFlags.NonPublic);
            var mirror = field?.GetValue(DebugMenuManager.Instance) as MirrorTool;
            Runner.Require(mirror != null, "the Extender mirror tool is unavailable");
            var gate = WorldActions.Engine();
            var tiles = GameTileManagerAPI.Instance;
            int width = tiles.GetCurrentMapSize();
            int firstX = CenterX - width / 2;
            int lastX = firstX + width - 1;
            bool originalHorizontal = mirror.HorizontalMirrorsEnabled;
            bool originalVertical = mirror.VerticalMirrorEnabled;
            bool originalHeight = mirror.TileHeightMirrorEnabled;
            try
            {
                lock (gate)
                {
                    mirror.HorizontalMirrorsEnabled = true;
                    mirror.VerticalMirrorEnabled = false;
                    mirror.TileHeightMirrorEnabled = true;
                }

                foreach (bool veto in new[] { false, true })
                {
                    int sourceX = CenterX + (veto ? 24 : 12);
                    int mirrorX = firstX + lastX - sourceX;
                    (int Tile, int Height) source;
                    (int Tile, int Height) copy;
                    lock (gate)
                    {
                        source = ReadFixture(tiles, sourceX);
                        copy = ReadFixture(tiles, mirrorX);
                        Runner.Require(source.Tile != copy.Tile && Math.Abs(sourceX - mirrorX) > 2,
                            "mirror fixtures overlap");
                    }

                    var events = new List<(int Tile, int Y, EventHookPhase Phase, bool Mirrored, bool Skipped)>();
                    using (MapEditorR3EventHooks.OnRaiseTileHeight.Observable.Subscribe(args =>
                    {
                        if (args.CenterTileId != source.Tile && args.CenterTileId != copy.Tile) return;
                        if (veto && args.IsMirroredAction && args.Phase == EventHookPhase.Pre)
                            args.SkipOriginalFunction = true;
                        events.Add((args.CenterTileId, args.CenterTileY, args.Phase,
                            args.IsMirroredAction, args.OriginalSkipped));
                    }))
                    {
                        lock (gate) PaintHeight(sourceX);
                        yield return new Until("source brush Post", () =>
                        {
                            lock (gate) return events.Exists(e => e.Tile == source.Tile && e.Phase == EventHookPhase.Post);
                        });
                        lock (gate)
                        {
                            Runner.Require(events.Count == 4 &&
                                events[0] == (copy.Tile, Y, EventHookPhase.Pre, true, false) &&
                                events[1] == (copy.Tile, Y, EventHookPhase.Post, true, veto) &&
                                events[2] == (source.Tile, Y, EventHookPhase.Pre, false, false) &&
                                events[3] == (source.Tile, Y, EventHookPhase.Post, false, false),
                                "unexpected mirror brush events: " + string.Join(", ", events));
                            int sourceAfter = tiles.GetTileHeight(source.Tile);
                            int copyAfter = tiles.GetTileHeight(copy.Tile);
                            Runner.Require(sourceAfter == Math.Max(source.Height, LandHeightFloor) + 1 &&
                                copyAfter == (veto ? copy.Height : Math.Max(copy.Height, LandHeightFloor) + 1),
                                $"mirror heights differ for veto={veto}: source {source.Height}->{sourceAfter}, copy {copy.Height}->{copyAfter}");
                            AcceptLog.Info($"EDITOR_HEIGHT_MIRROR veto={veto} source=({sourceX},{Y}) {source.Height}->{sourceAfter} " +
                                $"copy=({mirrorX},{Y}) {copy.Height}->{copyAfter} events={string.Join(", ", events)}");
                        }
                    }
                }
            }
            finally
            {
                lock (gate)
                {
                    mirror.HorizontalMirrorsEnabled = originalHorizontal;
                    mirror.VerticalMirrorEnabled = originalVertical;
                    mirror.TileHeightMirrorEnabled = originalHeight;
                }
            }
        }

        private static void PaintHeight(int x)
        {
            int mapper = (int)eMappers.MAPPER_RAISE;
            Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "Vanilla declined the height brush");
            try
            {
                EngineInterface.PlaceMapperItem(mapper, x, Y, BrushSize, EditorDirector.instance.ActivePlayerID,
                    inGameNotEditor: false, constructingOnly: false, mouseState: Paint);
            }
            finally { EngineInterface.StartMapperItem((int)eMappers.MAPPER_NULL); }
        }

        private static IEnumerable<Wait> Verify(Step step)
        {
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(Runner.Active.Role == "sp" && mission?.StartKind == APIShared.MissionStartKind.EditorCreated &&
                !mission.Mode.IsRealMultiplayer,
                "the height brush fixture needs a local editor world");
            Runner.Require((WorldMutationEvents.AvailableSources & Source) != 0, "height brush observation is unavailable");
            var skipped = typeof(EventHookBase).GetProperty("OriginalSkipped", BindingFlags.Public | BindingFlags.Instance);
            var mirrored = typeof(EventHookBase).GetProperty("IsMirroredAction", BindingFlags.Public | BindingFlags.Instance);
            Runner.Require(skipped?.PropertyType == typeof(bool) && mirrored?.PropertyType == typeof(bool),
                "the Script Extender 2.15 brush Post contract is unavailable");
            var field = typeof(EngineInterface).GetField("threadLock", BindingFlags.NonPublic | BindingFlags.Static);
            Runner.Require(field?.FieldType == typeof(object), "engine monitor contract differs");
            object gate = field.GetValue(null);
            Runner.Require(gate != null, "engine monitor is unavailable");
            Runner.Require(WorldMutationEvents.TryRegister(FrameworkPlugin.Guid, "editor-height-brush", Observer,
                out string reason, sources: Source, enabled: () => Volatile.Read(ref active) != null), reason);

            var tiles = GameTileManagerAPI.Instance;
            (int Tile, int Height) cancellationFixture;
            lock (gate) cancellationFixture = ReadFixture(tiles, CancelX);
            foreach (bool cancel in new[] { false, true })
            {
                int x = cancel ? CancelX : CenterX;
                Sample sample;
                lock (gate)
                {
                    var fixture = ReadFixture(tiles, x);
                    Runner.Require(cancel ? fixture == cancellationFixture : fixture.Tile != cancellationFixture.Tile,
                        "the cancellation fixture must be separate and untouched by the first paint action");
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long session, out long generation) &&
                        session == mission.SessionId, "the editor world is no longer current");
                    sample = new Sample(fixture.Tile, fixture.Height, session, generation);
                }

                using (MapEditorR3EventHooks.OnRaiseTileHeight.Observable.Subscribe(args =>
                {
                    if (Volatile.Read(ref active) != sample) return;
                    if ((bool)mirrored.GetValue(args))
                    {
                        if (args.Phase == EventHookPhase.Pre) args.SkipOriginalFunction = true;
                        return;
                    }
                    if (args.CenterTileId != sample.Tile || args.CenterTileY != Y) return;
                    if (args.Phase == EventHookPhase.Pre)
                    {
                        sample.Order.Add("pre");
                        if (cancel) args.SkipOriginalFunction = true;
                    }
                    else
                    {
                        sample.Order.Add("post");
                        sample.Skipped = (bool)skipped.GetValue(args);
                    }
                }))
                {
                    Volatile.Write(ref active, sample);
                    try
                    {
                        lock (gate) PaintHeight(x);

                        yield return new Until(cancel ? "cancelled height brush Post and batch" : "height brush original and batch", () =>
                        {
                            lock (gate) return sample.Batch != null;
                        });
                        lock (gate) sample.Verify(cancel, x, tiles.GetTileHeight(sample.Tile));
                    }
                    finally { Volatile.Write(ref active, null); }
                }
            }
        }

        private static (int Tile, int Height) ReadFixture(GameTileManagerAPI tiles, int x)
        {
            Runner.Require(tiles.IsTileInsideMapBounds(x, Y), $"editor fixture ({x},{Y}) is outside the playable map");
            int tile = tiles.GetTileId(x, Y);
            int height = tiles.GetTileHeight(tile);
            var flags = tiles.GetTilePropertyFlag(tile);
            Runner.Require((flags & ~TilePropertyFlag.IsLand) == TilePropertyFlag.None &&
                tiles.IsTileWalkableAndUnoccupied(tile) && height < LandHeightCeiling,
                $"editor fixture ({x},{Y}) is unsuitable for a height raise (flags={flags}, height={height})");
            return (tile, height);
        }

        private sealed class HeightObserver : IWorldMutationObserver
        {
            public IWorldMutationInvocation TryBegin(WorldMutationContext context)
            {
                var sample = Volatile.Read(ref active);
                if (sample == null || context.TileId != sample.Tile) return null;
                sample.Order.Add("begin");
                sample.Before = GameTileManagerAPI.Instance.GetTileHeight(sample.Tile);
                return sample;
            }

            public void OnBatchCompleted(WorldMutationBatchCompletion completion)
            {
                var sample = Volatile.Read(ref active);
                if (sample == null || completion.BoundarySource != Source || !sample.Order.Contains("post")) return;
                sample.Order.Add("batch");
                sample.Batch = completion;
            }
        }

        private sealed class Sample : IWorldMutationInvocation
        {
            internal readonly int Tile;
            internal readonly List<string> Order = new List<string>();
            internal bool Skipped;
            internal int Before, After;
            internal WorldMutationBatchCompletion Batch;
            private readonly int initialHeight;
            private readonly long session, generation;
            private WorldMutationCompletion original;

            internal Sample(int tile, int height, long session, long generation)
            { Tile = tile; initialHeight = height; this.session = session; this.generation = generation; }

            public void Complete(WorldMutationCompletion completion)
            {
                Order.Add("complete");
                After = GameTileManagerAPI.Instance.GetTileHeight(Tile);
                original = completion;
            }

            internal void Verify(bool cancel, int x, int finalHeight)
            {
                string order = string.Join(",", Order);
                Runner.Require(order == (cancel ? "pre,post,batch" : "pre,begin,complete,post,batch"),
                    "height brush callback order: " + order);
                Runner.Require(Batch.SessionId == session && Batch.WorldGeneration == generation && Batch.IsCurrentWorld &&
                    Batch.ReturnedNormally && !Batch.ContainsOriginalFailure, "height brush batch belonged to an unexpected world or failed");
                Runner.Require(Skipped == cancel, "Extender Post reported an unexpected cancellation state");
                int expectedHeight = cancel ? initialHeight : Math.Max(initialHeight, LandHeightFloor) + 1;
                Runner.Require(finalHeight == expectedHeight,
                    $"unexpected height at ({x},{Y}): {initialHeight} -> {finalHeight}");
                if (!cancel)
                {
                    var context = original?.Context;
                    Runner.Require(original?.OriginalInvoked == true && original.OriginalReturned && original.Failure == null &&
                        context.Source == Source && context.TileId == Tile && context.GetArgument(2) == Y &&
                        context.Size == BrushSize && context.GetArgument(4) == 1 && context.BatchId == Batch.BatchId &&
                        context.SessionId == session && context.WorldGeneration == generation &&
                        Before == initialHeight && After == finalHeight, "observer failed to bracket the height change");
                }
                AcceptLog.Info($"EDITOR_HEIGHT_BRUSH cancel={cancel} tile={Tile} height={initialHeight}->{finalHeight} order={order}");
            }
        }
    }
}
