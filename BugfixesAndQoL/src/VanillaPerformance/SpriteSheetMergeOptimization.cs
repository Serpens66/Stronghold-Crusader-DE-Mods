using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.U2D;

namespace BugfixesAndQoL.VanillaPerformance
{
    // V7: about 60 % of the draw calls at far zoom come from neighbouring units of different
    // TeamColour sheets, because every sheet owns its material set (the _TeamMask texture). The 13
    // sheets and their identical-layout masks are copied once on the GPU onto fitted pages with one
    // material set per page. Every sprite is recreated on its page with the same rect size, pivot, PPU
    // and original mesh (sprite data access API), so the drawn pixels stay the same and only the
    // texture/material identity changes. Sprites and materials are always replaced together.
    // Runs once after Vanilla's SpriteLoad, which also contains the Script Extender's synchronous
    // sprite/atlas overrides; GM files changed by asset mods (more than one texture) stay unchanged.
    // The original sheets stay loaded (row tilemaps keep using them).
    // All checks and the complete page build happen before the first spriteLoader write; a failure
    // destroys the unpublished objects and leaves Vanilla unchanged. Changes need a restart.
    internal static class SpriteSheetMergeOptimization
    {
        private const int Slot = 8192, CutoffStages = 7, SheetsPerPage = 4;
        private const string TeamColourShader = "Unlit/TeamColour", MaskProperty = "_TeamMask";
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        // Sheets that usually follow each other in the sort order share a page (draw-call census).
        private static readonly string[][] PreferredPages =
        {
            new[] { "body12Sprites", "body14Sprites", "body16Sprites", "body13Sprites" },
            new[] { "body1Sprites", "body2Sprites", "body8Sprites", "anims1Sprites" },
            new[] { "body7Sprites", "body5Sprites", "body4Sprites", "body15Sprites" },
            new[] { "body6Sprites" },
        };
        private static readonly Harmony harmony = new Harmony("BugfixesAndQoL_Serp.VanillaPerformance.SpriteSheetMerge");
        private static ManualLogSource log;
        private static Func<SpriteSheetMergeMode> selectedMode;
        private static int armed, decided, applied, loadCalls;
        private static APIShared.Presentation.IUiFrameWorkRegistration spriteWaitWork;
        private static readonly List<NativePage> publishedNativePages = new List<NativePage>();
        private static readonly List<NativePage> pendingNativeRelease = new List<NativePage>();
        private delegate bool RegisterSpriteRepack(string ownerGuid, IReadOnlyDictionary<Sprite, Sprite> replacements,
            out string reason);
        private delegate bool ReadSystemMemory(out ulong physicalBytes, out ulong? commitBytes);

        private sealed class Sheet
        {
            public Texture2D Color;
            public Texture Mask;
            public Material[] Materials;
            public readonly List<int> Files = new List<int>();
            public int OffsetX, OffsetY;
        }

        private sealed class LoaderFields
        {
            public Sprite[][] Main, Alt;
            public Material[][] Materials;
            public Dictionary<string, Sprite> All;
        }

        private sealed class PagePlan
        {
            public List<Sheet> Sheets;
            public int Width, Height;
            public ulong TextureBytes, SpriteBytes;
        }

        private sealed class NativePage
        {
            public Texture2D Texture;
            public IntPtr Resource;
        }

        // Unpublished build result; Discard destroys everything it created.
        private sealed class Build
        {
            public readonly List<UnityEngine.Object> Created = new List<UnityEngine.Object>();
            public readonly Dictionary<Sprite, Sprite> Sprites = new Dictionary<Sprite, Sprite>();
            public readonly Dictionary<Material, Material> Materials = new Dictionary<Material, Material>();
            public readonly Dictionary<int, Material[]> FileMaterials = new Dictionary<int, Material[]>();
            public readonly List<NativePage> NativePages = new List<NativePage>();

            public void Discard()
            {
                for (int i = Created.Count - 1; i >= 0; i--)
                    if (Created[i] != null) UnityEngine.Object.Destroy(Created[i]);
                Created.Clear();
                // Unity destroys the wrappers at the end of the frame. Keep the underlying COM
                // resources alive until that has happened, including when abandoning half an atlas.
                pendingNativeRelease.AddRange(NativePages);
                NativePages.Clear();
            }
        }

        internal static void Arm(ManualLogSource logger, Func<SpriteSheetMergeMode> mode)
        {
            if (Interlocked.Exchange(ref armed, 1) != 0) return;
            log = logger;
            selectedMode = mode;
            try
            {
                MethodInfo load = typeof(spriteLoader).GetMethod(nameof(spriteLoader.loadSprites),
                    BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (load == null || load.ReturnType != typeof(void))
                    throw new MissingMethodException("spriteLoader.loadSprites signature differs from the audit.");
                harmony.Patch(load, prefix: new HarmonyMethod(typeof(SpriteSheetMergeOptimization), nameof(BeforeLoadSprites)));
                // No public "sprites loaded" event exists; frame demand ends with the startup decision.
                if (!APIShared.ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid).Ui.TryRegisterBeforeRender(
                    "sprite-sheet-startup", WaitForSprites, out spriteWaitWork, out string reason, 100))
                    throw new InvalidOperationException("Sprite readiness scheduling unavailable: " + reason);
                spriteWaitWork.SetContinuous(true);
            }
            catch (Exception exception)
            {
                Volatile.Write(ref decided, 1);
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/SpriteSheetMergeOptimization/Arm",
                    "SPRITE_SHEET_MERGE_DISABLED: could not arm; Vanilla sprites retained; " + exception);
            }
        }

        // Vanilla loads sprites once (intro or pending multiplayer lobby). A second load would rebuild
        // the loader arrays from the original sheets; merging during such a load could pair page sprites
        // with original materials, so the merge only runs after exactly one observed load.
        private static void BeforeLoadSprites()
        {
            Interlocked.Increment(ref loadCalls);
            if (Volatile.Read(ref applied) != 0)
                Shared.DebugLogHelper.LogInfo(log,
                    "SPRITE_SHEET_MERGE_SUPERSEDED: Vanilla reloads its sprites; the reloaded GM files use the original sheets.");
        }

        private static void WaitForSprites()
        {
            if (Volatile.Read(ref decided) != 0)
            {
                for (int i = pendingNativeRelease.Count - 1; i >= 0; i--)
                {
                    if (pendingNativeRelease[i].Texture != null) continue;
                    SpriteSheetD3D11.Release(pendingNativeRelease[i].Resource);
                    pendingNativeRelease.RemoveAt(i);
                }
                if (pendingNativeRelease.Count == 0) spriteWaitWork.SetContinuous(false);
                return;
            }
            spriteLoader loader = spriteLoader.instance;
            if (loader == null || !loader.spritesLoaded) return;
            Volatile.Write(ref decided, 1);
            try { Decide(loader); }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/SpriteSheetMergeOptimization/WaitForSprites",
                    "SPRITE_SHEET_MERGE_FAILED: Vanilla sprites retained; " + exception);
            }
            finally
            {
                if (pendingNativeRelease.Count == 0) spriteWaitWork.SetContinuous(false);
            }
        }

        private static void Decide(spriteLoader loader)
        {
            // The mode is resolved here, on this machine, so stored settings stay hardware independent.
            SpriteSheetMergeMode mode = selectedMode();
            int graphicsMemory = SystemInfo.graphicsMemorySize;
            string modeRefusal = SpriteSheetMergePolicy.Refusal(mode, graphicsMemory);
            if (modeRefusal != null)
            {
                Shared.DebugLogHelper.LogInfo(log, "SPRITE_SHEET_MERGE_OFF: mode=" + mode + ", graphicsMemory=" + graphicsMemory +
                    " MB; " + modeRefusal + "; Vanilla sprites retained until restart.");
                return;
            }
            Shared.DebugLogHelper.LogInfo(log, "SPRITE_SHEET_MERGE_SELECTED: mode=" + mode + ", graphicsMemory=" + graphicsMemory + " MB.");
            int loads = Volatile.Read(ref loadCalls);
            string refusal = loads != 1 ? "observed " + loads + " sprite loads instead of one" : DeviceRefusal();
            if (refusal != null)
            {
                Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_SKIPPED: " + refusal + "; Vanilla sprites retained.");
                return;
            }
            long started = Stopwatch.GetTimestamp();
            ulong memoryBefore = Texture.currentTextureMemory;
            LoaderFields fields = ReadLoaderFields(loader);
            List<Sheet> sheets = PlanSheets(fields, out int skippedFiles, out refusal);
            List<PagePlan> pages = refusal == null ? PlanPages(fields, sheets, out refusal) : null;
            if (refusal != null)
            {
                Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_SKIPPED: " + refusal + "; Vanilla sprites retained.");
                return;
            }
            ReadSystemMemory readSystemMemory = ResolveSystemMemory();
            if (readSystemMemory == null)
            {
                Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_SKIPPED: APIShared system memory query unavailable; Vanilla sprites retained.");
                return;
            }
            List<string> spriteKeys = fields.All.Keys.ToList();
            var build = new Build();
            string copyError = null;
            Application.LogCallback observeCopy = (condition, _, __) =>
            {
                if (condition.StartsWith("Graphics.CopyTexture", StringComparison.Ordinal))
                    Interlocked.CompareExchange(ref copyError, condition, null);
            };
            Application.logMessageReceivedThreaded += observeCopy;
            try
            {
                using (SpriteSheetD3D11 device = SpriteSheetD3D11.Open(sheets[0].Color))
                {
                    if (!BuildPages(fields, pages, build, device, readSystemMemory))
                    {
                        build.Discard();
                        return;
                    }
                }
                // Synchronize Unity's queued render work before inspecting its copy diagnostics.
                if (build.NativePages[build.NativePages.Count - 1].Texture.GetNativeTexturePtr() == IntPtr.Zero)
                    throw new InvalidOperationException("Unity did not retain the last atlas texture.");
                if (Volatile.Read(ref copyError) != null)
                    throw new InvalidOperationException(copyError);
                // The repacked sprites (including registered origins) are process-lifetime.
                // Keep each external COM reference for the same lifetime instead of depending on
                // when Unity's render thread acquires the underlying texture.
                publishedNativePages.AddRange(build.NativePages);
            }
            catch
            {
                build.Discard();
                throw;
            }
            finally
            {
                Application.logMessageReceivedThreaded -= observeCopy;
            }
            Commit(fields, build, spriteKeys);
            Volatile.Write(ref applied, 1);
            int renderers = -1;
            try { renderers = SwapLiveRenderers(build); }
            catch (Exception exception)
            {
                // The loader is already consistent; renderers keep their own consistent original pair.
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/SpriteSheetMergeOptimization/Decide",
                    "SPRITE_SHEET_MERGE_LIVE_RENDERERS_FAILED: " + exception);
            }
            ReportSpriteRepack(build.Sprites);
            double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
                Shared.DebugLogHelper.LogInfo(log, string.Format(Invariant,
                    "SPRITE_SHEET_MERGE_APPLIED: pages={0} sheets={1} sprites={2} skippedAssetModFiles={3} liveRenderers={4} " +
                    "buildMs={5:0} textureMemoryMB={6:0}->{7:0}; {8}",
                    pages.Count, sheets.Count, build.Sprites.Count, skippedFiles, renderers, ms,
                    memoryBefore / 1048576.0, Texture.currentTextureMemory / 1048576.0,
                    string.Join(" | ", pages.Select(page => page.Width + "x" + page.Height + " " +
                        string.Join("+", page.Sheets.Select(sheet => sheet.Color.name))))));
        }

        private static ReadSystemMemory ResolveSystemMemory()
        {
            // Older supported APIShared packages can still load the other BugfixesAndQoL features.
            var service = typeof(APIShared.ApiShared).Assembly.GetType("APIShared.SystemMemory");
            var method = service?.GetMethod("TryGetAvailableBytes", BindingFlags.Public | BindingFlags.Static,
                null, new[] { typeof(ulong).MakeByRefType(), typeof(ulong?).MakeByRefType() }, null);
            return method == null ? null : (ReadSystemMemory)method.CreateDelegate(typeof(ReadSystemMemory));
        }

        private static void ReportSpriteRepack(IReadOnlyDictionary<Sprite, Sprite> sprites)
        {
            try
            {
                // Older supported APIShared packages predate this optional startup notification.
                var service = typeof(APIShared.ApiShared).Assembly.GetType("APIShared.Presentation.LordGraphicVariants");
                var method = service?.GetMethod("TryRegisterSpriteRepack", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(string), typeof(IReadOnlyDictionary<Sprite, Sprite>), typeof(string).MakeByRefType() }, null);
                if (method == null) return;
                var register = (RegisterSpriteRepack)method.CreateDelegate(typeof(RegisterSpriteRepack));
                if (register(BugfixesAndQoLPlugin.PluginGuid, sprites, out string reason))
                    Shared.DebugLogHelper.LogInfo(log, "SPRITE_SHEET_MERGE_ORIGINS_REGISTERED: sprites=" + sprites.Count);
                else
                    Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_ORIGINS_UNAVAILABLE: " + reason);
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_ORIGINS_UNAVAILABLE: " + exception.Message);
            }
        }

        private static string DeviceRefusal()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                return "the graphics backend is " + SystemInfo.graphicsDeviceType + "; D3D11 is required";
            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                return "GPU texture copies are not supported";
            // The graphics-memory floor is part of SpriteSheetMergePolicy (checked in Decide).
            return null;
        }

        private static LoaderFields ReadLoaderFields(spriteLoader loader) => new LoaderFields
        {
            Main = ReadField<Sprite[][]>(loader, "gmSprites"),
            Alt = ReadField<Sprite[][]>(loader, "gmAltSprites"),
            Materials = ReadField<Material[][]>(loader, "gmMaterials"),
            All = ReadField<Dictionary<string, Sprite>>(loader, "allSprites"),
        };

        private static T ReadField<T>(spriteLoader loader, string name) where T : class
        {
            FieldInfo field = typeof(spriteLoader).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || field.FieldType != typeof(T))
                throw new MissingFieldException("spriteLoader." + name + " differs from the audit.");
            return field.GetValue(loader) as T ?? throw new InvalidOperationException("spriteLoader." + name + " is null.");
        }

        // One sheet = one Material[7] (shared by its GM files) = one mask. Only untouched Vanilla files
        // qualify: one texture across main and alt sprites, an owned TeamColour material set and a mask
        // of the same size. Files partly or fully replaced by Script Extender asset/atlas overrides keep
        // their sprites and materials (partial atlases rely on the Vanilla mask material of their file).
        private static List<Sheet> PlanSheets(LoaderFields fields, out int skippedFiles, out string refusal)
        {
            refusal = null;
            skippedFiles = 0;
            var sheets = new Dictionary<Texture2D, Sheet>();
            for (int file = 0; file < fields.Main.Length; file++)
            {
                Material[] set = file < fields.Materials.Length ? fields.Materials[file] : null;
                if (set == null || set.Length != CutoffStages || set.Any(m => m == null) ||
                    set.Any(m => m.shader == null || m.shader.name != TeamColourShader))
                    continue;
                var textures = Sprites(fields.Main[file]).Concat(Sprites(file < fields.Alt.Length ? fields.Alt[file] : null))
                    .Select(sprite => sprite.texture).Distinct().ToList();
                if (textures.Count == 0) continue;
                Texture2D color = textures[0];
                Texture mask = set[0].GetTexture(MaskProperty);
                bool shapeOk = textures.Count == 1 && color != null && mask != null &&
                    set.All(m => ReferenceEquals(m.GetTexture(MaskProperty), mask)) &&
                    mask.width == color.width && mask.height == color.height &&
                    color.width == Slot && (color.height == Slot || color.height == Slot / 2);
                bool setOwnedElsewhere = sheets.Values.Any(s => ReferenceEquals(s.Materials, set) && s.Color != color);
                if (!shapeOk || setOwnedElsewhere)
                {
                    skippedFiles++;
                    continue;
                }
                if (!sheets.TryGetValue(color, out Sheet sheet))
                    sheets[color] = sheet = new Sheet { Color = color, Mask = mask, Materials = set };
                else if (!ReferenceEquals(sheet.Materials, set))
                {
                    refusal = "sheet " + color.name + " has more than one material set";
                    return null;
                }
                sheet.Files.Add(file);
            }
            if (sheets.Count == 0) refusal = "no Vanilla TeamColour sheet found";
            if (sheets.Values.Select(s => s.Color.name).Distinct().Count() != sheets.Count)
                refusal = "TeamColour sheet names are not unique";
            return refusal == null ? sheets.Values.ToList() : null;
        }

        private static IEnumerable<Sprite> Sprites(Sprite[] array) =>
            array == null ? Enumerable.Empty<Sprite>() : array.Where(sprite => sprite != null);

        private static List<List<Sheet>> AssignPages(List<Sheet> sheets)
        {
            var pages = new List<List<Sheet>>();
            var byName = sheets.ToDictionary(sheet => sheet.Color.name);
            var used = new HashSet<Sheet>();
            foreach (string[] group in PreferredPages)
            {
                var page = group.Where(byName.ContainsKey).Select(name => byName[name]).ToList();
                if (page.Count == 0) continue;
                pages.Add(page);
                used.UnionWith(page);
            }
            foreach (Sheet rest in sheets.Where(sheet => !used.Contains(sheet)))
            {
                var page = pages.FirstOrDefault(p => p.Count < SheetsPerPage);
                if (page == null) pages.Add(page = new List<Sheet>());
                page.Add(rest);
            }
            foreach (List<Sheet> page in pages)
                for (int slot = 0; slot < page.Count; slot++)
                {
                    page[slot].OffsetX = (slot % 2) * Slot;
                    page[slot].OffsetY = (slot / 2) * Slot;
                }
            return pages;
        }

        private static List<PagePlan> PlanPages(LoaderFields fields, List<Sheet> sheets, out string refusal)
        {
            var plans = new List<PagePlan>();
            foreach (List<Sheet> page in AssignPages(sheets))
            {
                Sheet first = page[0];
                refusal = null;
                if (page.Any(s => s.Color.graphicsFormat != first.Color.graphicsFormat || s.Mask.graphicsFormat != first.Mask.graphicsFormat))
                    refusal = "sheet formats differ on the page of " + first.Color.name;
                else if (page.Any(s => s.Color.mipmapCount != 1 || !(s.Mask is Texture2D) || s.Mask.mipmapCount != 1))
                    refusal = "a TeamColour sheet or mask is not a single-mip texture";
                else if (!CanAllocate(first.Color.graphicsFormat) || !CanAllocate(first.Mask.graphicsFormat))
                    refusal = "unsupported atlas format " + first.Color.graphicsFormat + "/" + first.Mask.graphicsFormat;
                if (refusal != null) return null;

                int width = page.Max(s => s.OffsetX + s.Color.width);
                int height = page.Max(s => s.OffsetY + s.Color.height);
                if (width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize)
                {
                    refusal = "atlas dimensions exceed device maximum: " + width + "x" + height;
                    return null;
                }
                ulong slots = 0;
                foreach (int file in page.SelectMany(sheet => sheet.Files))
                {
                    slots += (ulong)(fields.Main[file]?.Length ?? 0);
                    if (file < fields.Alt.Length) slots += (ulong)(fields.Alt[file]?.Length ?? 0);
                }
                plans.Add(new PagePlan
                {
                    Sheets = page, Width = width, Height = height,
                    TextureBytes = checked(TextureBytes(first.Color.graphicsFormat, width, height) +
                        TextureBytes(first.Mask.graphicsFormat, width, height)),
                    SpriteBytes = checked(slots * SpriteSheetMemoryBudget.BytesPerSprite),
                });
            }
            refusal = null;
            return plans;
        }

        private static bool CanAllocate(GraphicsFormat format) =>
            SpriteSheetD3D11.DxgiFormat(format) != 0 &&
            SystemInfo.IsFormatSupported(format, FormatUsage.Sample) &&
            GraphicsFormatUtility.GetGraphicsFormat(GraphicsFormatUtility.GetTextureFormat(format),
                GraphicsFormatUtility.IsSRGBFormat(format)) == format;

        private static ulong TextureBytes(GraphicsFormat format, int width, int height)
        {
            ulong blockWidth = GraphicsFormatUtility.GetBlockWidth(format);
            ulong blockHeight = GraphicsFormatUtility.GetBlockHeight(format);
            return checked((((ulong)width + blockWidth - 1) / blockWidth) *
                (((ulong)height + blockHeight - 1) / blockHeight) * GraphicsFormatUtility.GetBlockSize(format));
        }

        private static bool BuildPages(LoaderFields fields, List<PagePlan> pages, Build build, SpriteSheetD3D11 device,
            ReadSystemMemory readSystemMemory)
        {
            ulong textures = 0, sprites = 0;
            foreach (PagePlan page in pages)
            {
                textures = checked(textures + page.TextureBytes);
                sprites = checked(sprites + page.SpriteBytes);
            }
            for (int p = 0; p < pages.Count; p++)
            {
                PagePlan page = pages[p];
                if (!CheckMemory(p, textures, sprites, device, readSystemMemory)) return false;
                Sheet first = page.Sheets[0];
                Texture2D colorPage = CreatePage(build, device, page, first.Color, "BugfixesAndQoL_SpritePage" + p);
                Texture2D maskPage = CreatePage(build, device, page, first.Mask, "BugfixesAndQoL_SpritePageMask" + p);
                if (colorPage.GetNativeTexturePtr() == IntPtr.Zero || maskPage.GetNativeTexturePtr() == IntPtr.Zero)
                    throw new InvalidOperationException("Unity did not bind the external textures for sprite page " + p);
                // One material per cutoff stage, with the original shader and cutoff values.
                var set = new Material[CutoffStages];
                for (int stage = 0; stage < CutoffStages; stage++)
                {
                    set[stage] = new Material(first.Materials[stage]) { name = "BugfixesAndQoL_SpritePage" + p + "_" + stage };
                    build.Created.Add(set[stage]);
                    set[stage].SetTexture(MaskProperty, maskPage);
                }
                foreach (Sheet sheet in page.Sheets)
                {
                    for (int stage = 0; stage < CutoffStages; stage++) build.Materials[sheet.Materials[stage]] = set[stage];
                    foreach (int file in sheet.Files)
                    {
                        build.FileMaterials[file] = set;
                        CreatePageSprites(fields.Main[file], sheet, colorPage, build);
                        if (file < fields.Alt.Length) CreatePageSprites(fields.Alt[file], sheet, colorPage, build);
                    }
                }
                foreach (Sheet sheet in page.Sheets)
                {
                    Graphics.CopyTexture(sheet.Color, 0, 0, 0, 0, sheet.Color.width, sheet.Color.height, colorPage, 0, 0, sheet.OffsetX, sheet.OffsetY);
                    Graphics.CopyTexture(sheet.Mask, 0, 0, 0, 0, sheet.Mask.width, sheet.Mask.height, maskPage, 0, 0, sheet.OffsetX, sheet.OffsetY);
                }
                textures -= page.TextureBytes;
                sprites -= page.SpriteBytes;
            }
            return true;
        }

        private static bool CheckMemory(int page, ulong textures, ulong sprites, SpriteSheetD3D11 device,
            ReadSystemMemory readSystemMemory)
        {
            if (!readSystemMemory(out ulong physical, out ulong? commit) || !commit.HasValue)
            {
                Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_SKIPPED: Windows commit query unavailable; Vanilla sprites retained.");
                return false;
            }
            ulong gpu = device.GetGraphicsMemoryAvailable();
            string refusal = SpriteSheetMemoryBudget.Refusal(commit.Value, physical, gpu, textures, sprites);
            if (page == 0 || refusal != null)
            {
                const double MiB = 1048576.0;
                Shared.DebugLogHelper.LogInfo(log, string.Format(Invariant,
                    "SPRITE_SHEET_MERGE_BUDGET: page={0}, commitMiB={1:0}, ramMiB={2:0}, graphicsMiB={3:0}, " +
                    "remainingTextureMiB={4:0}, remainingSpriteMiB={5:0}, result={6}.",
                    page + 1, commit.Value / MiB, physical / MiB, gpu / MiB, textures / MiB, sprites / MiB, refusal ?? "ready"));
            }
            if (refusal == null) return true;
            Shared.DebugLogHelper.LogWarning(log, "SPRITE_SHEET_MERGE_SKIPPED: " + refusal + "; Vanilla sprites retained.");
            return false;
        }

        private static Texture2D CreatePage(Build build, SpriteSheetD3D11 device, PagePlan page, Texture source, string name)
        {
            GraphicsFormat format = source.graphicsFormat;
            IntPtr resource = device.Allocate(format, page.Width, page.Height);
            try
            {
                Texture2D texture = Texture2D.CreateExternalTexture(page.Width, page.Height,
                    GraphicsFormatUtility.GetTextureFormat(format), false, !GraphicsFormatUtility.IsSRGBFormat(format), resource);
                if (texture == null) throw new InvalidOperationException("Unity rejected external sprite page " + name);
                build.Created.Add(texture);
                build.NativePages.Add(new NativePage { Texture = texture, Resource = resource });
                resource = IntPtr.Zero;
                if (texture.graphicsFormat != format)
                    throw new InvalidOperationException("External sprite page format differs from the source: " + texture.graphicsFormat);
                texture.name = name;
                texture.filterMode = source.filterMode;
                texture.wrapMode = source.wrapMode;
                texture.anisoLevel = source.anisoLevel;
                return texture;
            }
            finally
            {
                SpriteSheetD3D11.Release(resource);
            }
        }

        private static void CreatePageSprites(Sprite[] array, Sheet sheet, Texture2D page, Build build)
        {
            if (array == null) return;
            foreach (Sprite original in array)
            {
                if (original == null || original.texture != sheet.Color || build.Sprites.ContainsKey(original)) continue;
                Rect rect = original.rect;
                Vector2 pivot = original.pivot;
                Sprite moved = Sprite.Create(page, new Rect(rect.x + sheet.OffsetX, rect.y + sheet.OffsetY, rect.width, rect.height),
                    new Vector2(pivot.x / rect.width, pivot.y / rect.height), original.pixelsPerUnit, 0,
                    SpriteMeshType.FullRect, original.border, false);
                if (moved == null) throw new InvalidOperationException("Unity could not create sprite " + original.name);
                build.Created.Add(moved);
                moved.name = original.name;
                // Sprite.OverrideGeometry is refused at runtime for these sprites, so the original tight
                // mesh is written through the sprite data access API: positions unchanged (local units),
                // UVs moved into the page slot.
                Vector2[] vertices = original.vertices;
                Vector2[] uvs = original.uv;
                ushort[] triangles = original.triangles;
                var positions = new NativeArray<Vector3>(vertices.Length, Allocator.Temp);
                var pageUvs = new NativeArray<Vector2>(vertices.Length, Allocator.Temp);
                var indices = new NativeArray<ushort>(triangles, Allocator.Temp);
                try
                {
                    float sheetWidth = sheet.Color.width, sheetHeight = sheet.Color.height;
                    for (int v = 0; v < vertices.Length; v++)
                    {
                        positions[v] = vertices[v];
                        pageUvs[v] = new Vector2((uvs[v].x * sheetWidth + sheet.OffsetX) / page.width,
                            (uvs[v].y * sheetHeight + sheet.OffsetY) / page.height);
                    }
                    moved.SetVertexCount(vertices.Length);
                    moved.SetVertexAttribute(VertexAttribute.Position, positions);
                    moved.SetVertexAttribute(VertexAttribute.TexCoord0, pageUvs);
                    moved.SetIndices(indices);
                }
                finally
                {
                    positions.Dispose();
                    pageUvs.Dispose();
                    indices.Dispose();
                }
                if (moved.vertices.Length != vertices.Length || moved.triangles.Length != triangles.Length)
                    throw new InvalidOperationException("geometry of sprite " + original.name + " could not be reproduced");
                build.Sprites[original] = moved;
            }
        }

        // Plain reference assignments only; everything that can fail happened in BuildPages.
        private static void Commit(LoaderFields fields, Build build, List<string> keys)
        {
            foreach (KeyValuePair<int, Material[]> entry in build.FileMaterials)
            {
                fields.Materials[entry.Key] = entry.Value;
                Replace(fields.Main[entry.Key], build);
                if (entry.Key < fields.Alt.Length) Replace(fields.Alt[entry.Key], build);
            }
            foreach (string key in keys)
                if (fields.All[key] != null && build.Sprites.TryGetValue(fields.All[key], out Sprite moved))
                    fields.All[key] = moved;
        }

        private static void Replace(Sprite[] array, Build build)
        {
            if (array == null) return;
            for (int i = 0; i < array.Length; i++)
                if (array[i] != null && build.Sprites.TryGetValue(array[i], out Sprite moved)) array[i] = moved;
        }

        // Usually none exist in the main menu. The page mask only fits the page sprite (same UVs), so a
        // renderer's sprite and material move together.
        private static int SwapLiveRenderers(Build build)
        {
            int swapped = 0;
            foreach (SpriteRenderer renderer in Resources.FindObjectsOfTypeAll<SpriteRenderer>())
            {
                Sprite sprite = renderer.sprite;
                Material material = renderer.sharedMaterial;
                if (sprite == null || material == null || !build.Sprites.TryGetValue(sprite, out Sprite moved) ||
                    !build.Materials.TryGetValue(material, out Material mapped))
                    continue;
                renderer.sprite = moved;
                renderer.sharedMaterial = mapped;
                swapped++;
            }
            return swapped;
        }
    }
}
