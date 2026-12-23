using Noesis;

internal static class SerpLocalization
{
    internal static string Get(string key)=>VanillaQoL.OriginalUi.Text("QoL",key);
}

namespace APIShared.Input
{
    internal static class InputState
    {
        internal static bool PhysicalShiftHeld=>UnityEngine.Input.GetKey(UnityEngine.KeyCode.LeftShift) || UnityEngine.Input.GetKey(UnityEngine.KeyCode.RightShift);
        internal static bool IsMouseHeld(int index)=>UnityEngine.Input.GetMouseButton(index);
    }
}

namespace SHCDESE.UI
{
    // Standalone builds have no second scaler attached to Vanilla controls.
    internal static class ToolTipResolutionScale
    {
        internal static bool GetEnabled(DependencyObject target)=>false;
        internal static void SetEnabled(DependencyObject target,bool value)
        {
            if(value)throw new System.InvalidOperationException("No Extender tooltip scaler installed");
        }
    }
}
