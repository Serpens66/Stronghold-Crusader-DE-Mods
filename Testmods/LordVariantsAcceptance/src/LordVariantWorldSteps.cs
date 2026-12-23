using System;
using System.Collections.Generic;
using System.Reflection;
using APIShared;
using APIShared.Presentation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace InGameTestFramework
{
    internal static class LordVariantWorldSteps
    {
        private const string StockpileOwner = FrameworkPlugin.Guid + ".world-stockpile";
        private const string DefaultOwner = FrameworkPlugin.Guid + ".world-corner-default";
        private const string OverrideOwner = FrameworkPlugin.Guid + ".world-corner-override";
        // The audited native AlphaGfx slots for the fixture's east and south walls.
        private static readonly (Enums.Dircs Rotation, int Frame)[] CornerViews =
        {
            (Enums.Dircs.North, 47), (Enums.Dircs.East, 48), (Enums.Dircs.South, 49), (Enums.Dircs.West, 46)
        };
        private static readonly int StockpileFile = (int)SHCDESE.Interop.GM.GM_GOODS;
        private static readonly int CornerFile = (int)SHCDESE.Interop.GM.GM_CASTLE_ANIMS;

        private static readonly HashSet<(int x, int y)> StockpileCore = new HashSet<(int x, int y)>();
        private static CornerSite stockpile;
        private static bool observeStockpile;
        private static readonly Dictionary<int, Sprite> StockpileSources = new Dictionary<int, Sprite>();
        private static readonly HashSet<int> StockpileRedrawFrames = new HashSet<int>();
        private static readonly HashSet<int> StockpilePredicateTiles = new HashSet<int>();
        private static Sprite stockpileReplacement;
        private static bool stockpileReplaced;
        private static CornerSite same;
        private static CornerSite mixed;
        private static int local;
        private static int foreign;
        private static bool observe;
        private static Enums.Dircs rotation;
        private static int expectedCornerFrame;
        private static CornerPaint samePaint;
        private static CornerPaint mixedPaint;

        private readonly struct CornerSite
        {
            internal CornerSite(int x, int y) { X = x; Y = y; }
            internal int X { get; }
            internal int Y { get; }
        }

        private readonly struct CornerPaint
        {
            internal CornerPaint(Sprite sprite, int frame, string claim = null)
            { Sprite = sprite; Frame = frame; Claim = claim; }
            internal Sprite Sprite { get; }
            internal int Frame { get; }
            internal string Claim { get; }
        }

        internal static void Register()
        {
            Runner.Register("LordVariants.StockpileFacts", VerifyStockpileStep);
            Runner.Register("LordVariants.WallCorners", VerifyWallCorners);
        }

        private static NativeWorldReadClient GetWorldReads()
        {
            var mission = FrameworkPlugin.LastContext;
            Runner.Require(mission != null && !mission.IsEditor && !mission.Mode.IsRealMultiplayer,
                "the world-read fixture requires a local skirmish");
            Runner.Require(ApiShared.ForMod(FrameworkPlugin.Guid).TryGetNativeWorldReads(
                out var reads, out var diagnostic), diagnostic?.Reason ?? "native world reads are unavailable");
            return reads;
        }

        private static Until AwaitQualifiedWorld(NativeWorldReadClient reads) =>
            new Until("qualified skirmish world", () =>
            {
                lock (reads.SyncRoot) return reads.TryReadCurrent(out _, out _);
            });

        private static IEnumerable<Wait> VerifyStockpileStep(Step step)
        {
            var reads = GetWorldReads();
            yield return AwaitQualifiedWorld(reads);
            lock (reads.SyncRoot)
            {
                local = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                Runner.Require(local > 0, "missing local owner");
                VerifyStockpile(reads);
            }
            foreach (var wait in CheckStockpilePaint()) yield return wait;
        }

        private static IEnumerable<Wait> VerifyWallCorners(Step step)
        {
            var reads = GetWorldReads();
            yield return AwaitQualifiedWorld(reads);
            EstablishSites(reads);
            var variants = CreateSwatch();
            RegisterPackages(variants);
            Runner.Require(PaintEvents.TryRegisterLayer(PaintLayer.WallFillin, FrameworkPlugin.Guid,
                "world-corner-observer", ObserveCorner, out string reason, order: 900, files: new[] { CornerFile }), reason);

            lock (reads.SyncRoot)
            {
                EnsureWallStone(local);
                BuildCorner(reads, same, local, local);
                BuildCorner(reads, mixed, local, foreign);
            }
            yield return new Until("same-owner and mixed-owner world corners", () => CornersReady(reads));
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(
                new System.Numerics.Vector2((same.X + mixed.X) / 2, (same.Y + mixed.Y) / 2));
            PerfectPixelWithZoom.instance.SetZoomImmediate(2f);
            try
            {
                var originals = new Dictionary<Enums.Dircs, (CornerPaint Same, CornerPaint Mixed)>();
                foreach (var (view, frame) in CornerViews)
                {
                    foreach (var wait in ReadCornerPaint(view, frame)) yield return wait;
                    originals.Add(view, (samePaint, mixedPaint));
                    LogCornerPaint("original", view);
                }
                SetActive(DefaultOwner, true);
                foreach (var (view, frame) in CornerViews)
                    foreach (var wait in CheckPaint(view, frame, variants, originals[view], overrideMixed: false)) yield return wait;
                SetActive(DefaultOwner, false);
                SetActive(OverrideOwner, true);
                foreach (var (view, frame) in CornerViews)
                    foreach (var wait in CheckPaint(view, frame, variants, originals[view], overrideMixed: true)) yield return wait;
                GameSteps.CaptureScreenshot("lord-variant-world-mixed");
                yield return new Delay(500);
            }
            finally
            {
                observe = false;
                SetActive(DefaultOwner, false);
                SetActive(OverrideOwner, false);
            }
        }

        private static unsafe void EstablishSites(NativeWorldReadClient reads)
        {
            lock (reads.SyncRoot)
            {
                local = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                Runner.Require(local > 0, "missing local owner");
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(BuildingAccess.TryGetById(players.GetPlayerKeepId(local), out GameBuilding* keep,
                    out _) && keep != null, "missing local keep");
                foreign = 0;
                for (int id = 1; id <= GamePlayerManagerAPI.MAX_PLAYERS; id++)
                    if (id != local && players.GetPlayerKeepId(id) > 0) { foreign = id; break; }
                Runner.Require(foreign > 0, "fixture needs a second player with a keep");
                var tiles = GameTileManagerAPI.Instance;
                same = FindCornerSite(tiles, keep->r_TilePositionXBegin, keep->r_TilePositionYBegin, 8, 24);
                mixed = FindCornerSite(tiles, same.X, same.Y, 4, 9);
                AcceptLog.Info("LORD_VARIANT_WORLD_SITES local=" + local + " foreign=" + foreign +
                    " same=" + same.X + "," + same.Y + " mixed=" + mixed.X + "," + mixed.Y);
            }
        }

        private static void VerifyStockpile(NativeWorldReadClient reads)
        {
            Runner.Require(WorldActions.TryFindBuilding(local, eStructs.STRUCT_GOODS_YARD,
                out int coreX, out int coreY), "fixture needs a native starting stockpile");
            Runner.Require(reads.TryReadTile(coreX, coreY, out var core) && core.BuildingId > 0 &&
                core.BuildingId == core.RegisteredBuildingId && core.BuildingType == eStructs.STRUCT_GOODS_YARD &&
                core.OwnerPlayerId == local, "could not resolve the stockpile sector core");

            stockpile = new CornerSite(coreX, coreY);
            StockpileCore.Clear();
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int x = coreX + dx, y = coreY + dy;
                if (reads.TryReadTile(x, y, out var cell) && cell.RegisteredBuildingId == core.BuildingId)
                    StockpileCore.Add((x, y));
            }
            Runner.Require(StockpileCore.Count > 0, "could not verify any stockpile core tiles for the paint check");

            var tiles = GameTileManagerAPI.Instance;
            for (int y = coreY - 5; y <= coreY + 5; y++)
            for (int x = coreX - 5; x <= coreX + 5; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int tileId = tiles.GetTileId(x, y);
                if ((tiles.GetTilePropertyFlag(tileId) & TilePropertyFlag.GoodsyardConnection) !=
                    TilePropertyFlag.GoodsyardConnection || tiles.GetTileBuildingId(tileId) != 0) continue;
                int nativeSector = tiles.GetAlphaGfxLayer()[tileId];
                Runner.Require(reads.TryReadTile(x, y, out var connection) && connection.IsStockpileConnection &&
                    connection.RegisteredBuildingId == 0 && nativeSector > 0 && connection.BuildingId == nativeSector &&
                    connection.BuildingType == eStructs.STRUCT_GOODS_YARD && connection.OwnerPlayerId == local,
                    "live stockpile connector was not resolved to its native sector at " + x + "," + y);
                Runner.Require(reads.TryFindBuildingsNearTile(x, y, 0, out var here) && here.Count == 1 &&
                    here[0].BuildingId == nativeSector && here[0].DistanceInTiles == 0,
                    "radius 0 did not count the connector as part of the stockpile sector");
                Runner.Require(reads.TryFindBuildingsNearTile(x, y, 5, out var nearby),
                    "building range read failed at the live stockpile");
                var seen = new HashSet<int>();
                int previousDistance = -1;
                foreach (var building in nearby)
                {
                    Runner.Require(seen.Add(building.BuildingId) &&
                        building.DistanceInTiles >= previousDistance && building.DistanceInTiles <= 5,
                        "building range returned a duplicate or an unexpected distance");
                    previousDistance = building.DistanceInTiles;
                }
                Runner.Require(seen.Contains(nativeSector) && seen.Contains(core.BuildingId),
                    "stockpile sectors were missing from the building range");
                AcceptLog.Info("LORD_VARIANT_WORLD_STOCKPILE core=" + core.BuildingId + " connector=" + x + "," + y +
                    " nativeSector=" + nativeSector + " owner=" + connection.OwnerPlayerId + " nearby=" + nearby.Count);
                return;
            }
            throw new StepFailure("no stockpile connection cell found around the fixture sector");
        }

        private static CornerSite FindCornerSite(GameTileManagerAPI tiles, int centerX, int centerY,
            int minimumRadius, int maximumRadius)
        {
            for (int radius = minimumRadius; radius <= maximumRadius; radius++)
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                int x = centerX + dx;
                int y = centerY + dy;
                if (IsFlatOpen(tiles, x, y)) return new CornerSite(x, y);
            }
            throw new StepFailure("no empty flat corner fixture near " + centerX + "," + centerY);
        }

        private static bool IsFlatOpen(GameTileManagerAPI tiles, int x, int y)
        {
            if (!tiles.IsTileInsideMapBounds(x, y)) return false;
            byte height = tiles.GetTileHeight(tiles.GetTileId(x, y));
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) return false;
                int id = tiles.GetTileId(x + dx, y + dy);
                if (!tiles.IsValidTileId(id) || (tiles.GetTilePropertyFlag(id) & ~TilePropertyFlag.IsLand) != TilePropertyFlag.None ||
                    tiles.GetTileBuildingId(id) != 0 || tiles.GetTileUnitId(id) != 0 ||
                    tiles.GetTileVegetationId(id) != 0 || tiles.GetTileHeight(id) != height) return false;
            }
            return true;
        }

        private static void EnsureWallStone(int owner)
        {
            var players = GamePlayerManagerAPI.Instance;
            int amount = players.GetGoodAmount(owner, eGoods.STORED_STONE_BLOCKS);
            if (amount < 20)
                Runner.Require(players.TryAddGood(owner, eGoods.STORED_STONE_BLOCKS, 20 - amount),
                    "could not grant stone to fixture player " + owner);
        }

        private static void BuildCorner(NativeWorldReadClient reads, CornerSite site, int ownerEast, int ownerSouth)
        {
            var tiles = GameTileManagerAPI.Instance;
            Runner.Require(IsFlatOpen(tiles, site.X, site.Y), "corner site was occupied before placement");
            var buildings = GameBuildingManagerAPI.Instance;
            buildings.CreateWall(ownerEast, site.X + 1, site.Y, site.X + 1, site.Y, eMappers.MAPPER_WALL);
            buildings.CreateWall(ownerEast, site.X, site.Y + 1, site.X, site.Y + 1, eMappers.MAPPER_WALL);
            Runner.Require(reads.TryReadTile(site.X + 1, site.Y, out var east) &&
                east.IsFreeStandingWall && east.OwnerPlayerId == ownerEast, "east wall placement or ownership failed");
            Runner.Require(reads.TryReadTile(site.X, site.Y + 1, out var south) &&
                south.IsFreeStandingWall && south.OwnerPlayerId == ownerEast, "south wall placement failed");
            if (ownerSouth != ownerEast)
            {
                // Both walls are placed legally in local territory. Reassign only the three owner bits
                // of this test tile to construct a mixed corner without changing its native geometry.
                byte raw = tiles.GetTilePlayerOwnerId(south.TileId);
                tiles.SetTilePlayerOwnerId(south.TileId, (byte)((raw & ~7) | ((ownerSouth - 1) & 7)));
                Runner.Require(reads.TryReadTile(site.X, site.Y + 1, out var reassigned) &&
                    reassigned.IsFreeStandingWall && reassigned.OwnerPlayerId == ownerSouth,
                    "south wall fixture owner did not change");
            }
        }

        private static bool CornersReady(NativeWorldReadClient reads)
        {
            lock (reads.SyncRoot)
            {
                if (!reads.TryReadWallCorner(same.X, same.Y, out var sameCorner) ||
                    !reads.TryReadWallCorner(mixed.X, mixed.Y, out var mixedCorner)) return false;
                VerifyPair(same, sameCorner, local, local);
                VerifyPair(mixed, mixedCorner, local, foreign);
                AcceptLog.Info("LORD_VARIANT_WORLD_CORNER same=" + local + "," + local +
                    " mixed=" + local + "," + foreign);
                return true;
            }
        }

        private static void VerifyPair(CornerSite site, WorldWallCorner corner, int eastOwner, int southOwner)
        {
            var east = corner.First.X == site.X + 1 && corner.First.Y == site.Y ? corner.First : corner.Second;
            var south = corner.First.X == site.X && corner.First.Y == site.Y + 1 ? corner.First : corner.Second;
            Runner.Require(east.X == site.X + 1 && east.Y == site.Y && east.OwnerPlayerId == eastOwner &&
                south.X == site.X && south.Y == site.Y + 1 && south.OwnerPlayerId == southOwner,
                "corner query did not retain both wall coordinates and owners");
        }

        private static IEnumerable<Wait> CheckStockpilePaint()
        {
            Runner.Require(PaintEvents.TryEnableTileGraphicPass(out string reason), reason);
            Runner.Require(PaintEvents.TryRegisterTileGraphic(FrameworkPlugin.Guid, "world-stockpile-observer",
                ObserveStockpile, out reason, order: 900, files: new[] { StockpileFile }), reason);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(
                new System.Numerics.Vector2(stockpile.X, stockpile.Y));
            PerfectPixelWithZoom.instance.SetZoomImmediate(2f);
            StockpileSources.Clear();
            StockpileRedrawFrames.Clear();
            StockpilePredicateTiles.Clear();
            stockpileReplacement = null;
            stockpileReplaced = false;
            observeStockpile = true;
            try
            {
                GameMap.instance.setMapRotation(Enums.Dircs.South, stockpile.X, stockpile.Y, force: true);
                yield return new Until("visible GM_GOODS paint from a confirmed stockpile core",
                    () => StockpileSources.Count > 0);
                stockpileReplacement = MakeSwatch("InGameTestFramework_StockpileSwatch");
                var art = StockpileArt(stockpileReplacement);
                var package = LordVariantPackage.CreateForTiles("stockpile-core-swatch", SelectStockpileTile, art);
                Runner.Require(LordGraphicVariants.TryRegister(StockpileOwner, package, out reason), reason);
                try
                {
                    AcceptLog.Info("LORD_VARIANT_WORLD_STOCKPILE_PACKAGE frames=" + art.Count);
                    GameMap.instance.setMapRotation(Enums.Dircs.North, stockpile.X, stockpile.Y);
                    yield return new Until("stockpile view changed before the repaint",
                        () => GameMap.instance.CurrentRotation() == Enums.Dircs.North);
                    GameMap.instance.setMapRotation(Enums.Dircs.South, stockpile.X, stockpile.Y);
                    yield return new Until("graphic package applied to an actual stockpile core tile",
                        () => stockpileReplaced);
                    AcceptLog.Info("LORD_VARIANT_WORLD_STOCKPILE_PAINT replacement=verified");
                }
                finally { SetActive(StockpileOwner, false); }
            }
            finally { observeStockpile = false; }
        }

        private static Dictionary<(int file, int image), Sprite> StockpileArt(Sprite replacement)
        {
            // Validate against the live primary table. Stockpile contents may change visible
            // frames between redraws, so using only the captured frame would make the test racy.
            var field = typeof(spriteLoader).GetField("gmSprites", BindingFlags.NonPublic | BindingFlags.Instance);
            var loader = spriteLoader.instance;
            var tables = field?.GetValue(loader) as Sprite[][];
            Runner.Require(tables != null && StockpileFile < tables.Length && tables[StockpileFile] != null,
                "the live stockpile sprite table is unavailable");
            Sprite[] primary = tables[StockpileFile];
            foreach (var source in StockpileSources)
                Runner.Require(source.Key >= 0 && source.Key < primary.Length &&
                    ReferenceEquals(primary[source.Key], source.Value) &&
                    ReferenceEquals(loader.GetGMSprite(Enums.GM.GM_GOODS, source.Key), source.Value),
                    "stockpile frame did not match its primary GM slot");
            var art = new Dictionary<(int file, int image), Sprite>();
            for (int slot = 0; slot < primary.Length; slot++)
                if (primary[slot] != null) art.Add((StockpileFile, slot), replacement);
            return art;
        }

        private static bool SelectStockpileTile(WorldTileInfo tile)
        {
            bool stockpileTile = tile.BuildingType == eStructs.STRUCT_GOODS_YARD;
            if (StockpilePredicateTiles.Count < 3 && StockpilePredicateTiles.Add(tile.TileId))
                AcceptLog.Info("LORD_VARIANT_WORLD_STOCKPILE_PREDICATE tile=" + tile.TileId +
                    " building=" + tile.BuildingId + " owner=" + tile.OwnerPlayerId + " matched=" + stockpileTile);
            return stockpileTile;
        }

        private static void ObserveStockpile(ref TileGraphicPaint paint)
        {
            var tile = paint.Tile;
            if (!observeStockpile || GameMap.instance.CurrentRotation() != Enums.Dircs.South ||
                paint.Pass != TileGraphicPass.VisibleTile || tile == null || tile.tileImage == null ||
                !StockpileCore.Contains((tile.gameMapX, tile.gameMapY))) return;
            Sprite sprite = tile.tileImage;
            bool source = ReferenceEquals(stockpileReplacement, null);
            if (source)
            {
                if (StockpileSources.ContainsKey(paint.Image)) return;
                StockpileSources.Add(paint.Image, sprite);
            }
            else
            {
                stockpileReplaced |= ReferenceEquals(sprite, stockpileReplacement);
                if (!StockpileRedrawFrames.Add(paint.Image)) return;
            }
            AcceptLog.Info("LORD_VARIANT_WORLD_STOCKPILE_DRAW phase=" + (source ? "source" : "redraw") +
                " position=" + tile.gameMapX + "," + tile.gameMapY + " frame=" + paint.Image +
                " sprite=" + sprite.name + " identity=" + sprite.GetInstanceID() + " claim=" + paint.ClaimedBy);
        }

        private static Dictionary<(int file, int image), Sprite> CreateSwatch()
        {
            Sprite sprite = MakeSwatch("InGameTestFramework_CornerSwatch");
            var result = new Dictionary<(int file, int image), Sprite>();
            foreach (var (_, frame) in CornerViews) result.Add((CornerFile, frame), sprite);
            return result;
        }

        private static Sprite MakeSwatch(string name)
        {
            var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false)
            { name = name, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[64];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(220, 34, 178, 255);
            texture.SetPixels32(pixels);
            texture.Apply();
            var sprite = Sprite.Create(texture, new Rect(0, 0, 8, 8), new Vector2(.5f, 0), 64f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static void RegisterPackages(Dictionary<(int file, int image), Sprite> variants)
        {
            var selector = new LordVariantSelector(allAi: true, includeHumans: true);
            var descriptor = new LordVariantPackage("corner-swatch", selector, variants);
            Runner.Require(LordGraphicVariants.TryRegister(DefaultOwner, descriptor, out string reason), reason);
            Runner.Require(LordGraphicVariants.TryRegister(OverrideOwner,
                descriptor.WithWallCornerOwner(SelectMixedOwner), out reason), reason);
            SetActive(DefaultOwner, false);
            SetActive(OverrideOwner, false);
        }

        private static int SelectMixedOwner(WorldWallCorner corner) =>
            corner.First.OwnerPlayerId != corner.Second.OwnerPlayerId && corner.First.OwnerPlayerId > 0 &&
            corner.Second.OwnerPlayerId > 0 ? corner.First.OwnerPlayerId : 0;

        private static void SetActive(string owner, bool active) =>
            Runner.Require(LordGraphicVariants.TrySetActive(owner, active, out string reason), reason);

        private static IEnumerable<Wait> ReadCornerPaint(Enums.Dircs view, int frame)
        {
            samePaint = default;
            mixedPaint = default;
            rotation = view;
            expectedCornerFrame = frame;
            observe = true;
            try
            {
                GameMap.instance.setMapRotation(view, same.X, same.Y, force: true);
                yield return new Until("corner frame " + frame + " in " + view, () => samePaint.Sprite != null && mixedPaint.Sprite != null);
            }
            finally { observe = false; }
        }

        private static IEnumerable<Wait> CheckPaint(Enums.Dircs view, int frame,
            Dictionary<(int file, int image), Sprite> variants, (CornerPaint Same, CornerPaint Mixed) originals,
            bool overrideMixed)
        {
            foreach (var wait in ReadCornerPaint(view, frame)) yield return wait;
            LogCornerPaint(overrideMixed ? "override" : "default", view);
            CheckSprite(samePaint, originals.Same, variants, !overrideMixed, "same", view);
            CheckSprite(mixedPaint, originals.Mixed, variants, overrideMixed, "mixed", view);
        }

        private static void CheckSprite(CornerPaint paint, CornerPaint original,
            Dictionary<(int file, int image), Sprite> variants, bool expectVariant, string site, Enums.Dircs view)
        {
            Runner.Require(paint.Frame == original.Frame && variants.TryGetValue((CornerFile, paint.Frame), out _),
                "unexpected corner frame at " + site + " in " + view);
            var expected = expectVariant ? variants[(CornerFile, paint.Frame)] : original.Sprite;
            Runner.Require(ReferenceEquals(expected, paint.Sprite), "unexpected corner sprite at " + site + " in " + view +
                " expected=" + expected.name + "#" + expected.GetInstanceID() + " actual=" + Describe(paint));
        }

        private static void LogCornerPaint(string phase, Enums.Dircs view) =>
            AcceptLog.Info("LORD_VARIANT_WORLD_PAINT phase=" + phase + " view=" + view +
                " same=" + Describe(samePaint) + " mixed=" + Describe(mixedPaint));

        private static string Describe(CornerPaint paint) => paint.Frame + ":" + paint.Sprite.name + "#" +
            paint.Sprite.GetInstanceID() + ":claim=" + (paint.Claim ?? "none");

        private static void ObserveCorner(ref LayerPaint paint)
        {
            // The managed view changes before the previous native draw buffer is fully consumed.
            if (!observe || paint.Image != expectedCornerFrame || paint.Renderer == null ||
                GameMap.instance.CurrentRotation() != rotation) return;
            var tile = GameMap.instance.getMapTile(paint.X, paint.Y);
            if (tile == null) return;
            if (tile.gameMapX == same.X && tile.gameMapY == same.Y)
                samePaint = new CornerPaint(paint.Renderer.sprite, paint.Image, paint.ClaimedBy);
            if (tile.gameMapX == mixed.X && tile.gameMapY == mixed.Y)
                mixedPaint = new CornerPaint(paint.Renderer.sprite, paint.Image, paint.ClaimedBy);
        }
    }
}
