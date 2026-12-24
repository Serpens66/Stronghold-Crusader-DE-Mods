using System;
using VanillaQoL;

namespace BugfixesAndQoL
{
    internal enum SpriteSheetMergeMode { Automatic, On, Off }

    internal static class SpriteSheetMergePolicy
    {
        // User decision 2026-10-22: Automatic merges only with at least 8 GB graphics memory.
        public const int AutomaticMinimumGraphicsMemoryMb = 8192;
        // Technical floor for an explicit "On": Vanilla needs about 2.4 GB, the merge adds about 1.6 GB.
        public const int MinimumGraphicsMemoryMb = 6144;

        public static bool IsDefinedMode(SpriteSheetMergeMode mode) =>
            mode == SpriteSheetMergeMode.Automatic || mode == SpriteSheetMergeMode.On || mode == SpriteSheetMergeMode.Off;

        // Returns null when the merge should run, otherwise the reason it is skipped.
        public static string Refusal(SpriteSheetMergeMode mode, int graphicsMemoryMb)
        {
            if (mode == SpriteSheetMergeMode.Off) return "disabled in the settings";
            int required = mode == SpriteSheetMergeMode.Automatic ? AutomaticMinimumGraphicsMemoryMb : MinimumGraphicsMemoryMb;
            return graphicsMemoryMb < required
                ? "graphics memory " + graphicsMemoryMb + " MB < " + required + " MB (" + mode + ")"
                : null;
        }
    }
}

// Standalone binding for the single startup registration used by the source-linked
// renderer. The original sprite arrays remain owned by Unity. No other mod consumes
// a LordGraphicVariants origin registry in this installation.
namespace APIShared.Presentation
{
    internal interface IUiFrameWorkRegistration { void SetContinuous(bool value); }
}

namespace APIShared
{
    internal sealed class ApiShared
    {
        internal static ApiShared ForMod(string owner)
        {
            if(owner!=Plugin.PluginGuid)throw new ArgumentException(nameof(owner));
            return new ApiShared();
        }
        internal ApiShared Ui=>this;
        internal bool TryRegisterBeforeRender(string key,Action callback,
            out Presentation.IUiFrameWorkRegistration registration,out string reason,int priority)
        {
            if(key!="sprite-sheet-startup" || callback==null)throw new ArgumentException(nameof(key));
            registration=new RenderWork(callback);
            reason=null;
            return true;
        }
    }
}
