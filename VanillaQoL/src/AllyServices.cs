global using APIShared.Events;
using System;
using CrusaderDE;
using Noesis;
using APIShared.Presentation;
using VanillaQoL;
namespace SHCDESE.Interop
{
public enum eGoods : Int16
{
    _SE_REQUIRE_HORSE = -1,

    STORED_NULL,
    STORED_WOOD_LOGS,
    STORED_WOOD_PLANKS,
    STORED_RAW_HOPS,
    STORED_STONE_BLOCKS,
    STORED_COW_HIDES,
    STORED_IRON_INGOTS,
    STORED_PITCH_RAW,
    STORED_PITCH_REFINED,
    STORED_RAW_WHEAT,
    STORED_FOOD_BREAD,
    STORED_FOOD_CHEESE,
    STORED_FOOD_MEAT,
    STORED_FOOD_FRUIT,
    STORED_FOOD_ALE,
    STORED_GOLD,
    STORED_FLOUR,
    STORED_BOWS,
    STORED_CROSSBOWS,
    STORED_SPEARS,
    STORED_PIKES,
    STORED_MACES,
    STORED_SWORDS,
    STORED_LEATHER_ARMOUR,
    STORED_METAL_ARMOUR,
    Count
}

}
namespace SHCDESE.UI
{
    internal static class KeyboardCaptureBinding
    {
        private static readonly DependencyProperty PreviousKeyboardStateProperty=DependencyProperty.RegisterAttached(
            "PreviousKeyboardState",typeof(bool),typeof(KeyboardCaptureBinding),new PropertyMetadata(false));
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBox,object> inputs=new System.Runtime.CompilerServices.ConditionalWeakTable<TextBox,object>();
        internal static bool GetEnabled(TextBox box)=>inputs.TryGetValue(box,out _);
        internal static void SetEnabled(TextBox box,bool use)
        {
            if(use==GetEnabled(box))return;
            if(use){inputs.Add(box,new object());box.GotFocus+=Capture;box.LostFocus+=Restore;}
            else{inputs.Remove(box);box.GotFocus-=Capture;box.LostFocus-=Restore;}
        }
        static void Capture(object target,RoutedEventArgs args)
        {
            ((TextBox)target).SetValue(PreviousKeyboardStateProperty,FatControler.instance.NoesisHasKeyboard);
            FatControler.instance.SetNoesisKeyboardState(true);
        }
        static void Restore(object target,RoutedEventArgs args)=>FatControler.instance.SetNoesisKeyboardState(
            (bool)((TextBox)target).GetValue(PreviousKeyboardStateProperty));
    }
}
namespace APIShared.Presentation
{
    internal static class PlayerPerspectiveAPI
    {
        internal static int GetControlledPlayerId()=>GameData.Instance?.lastGameState?.spectatorMode==0?GameData.Instance.playerID:-1;
        internal static int GetViewedPlayerId()=>GetControlledPlayerId();
    }
}
namespace SHCDESE.API
{
    internal sealed class GamePlayerManagerAPI
    {
        internal static readonly GamePlayerManagerAPI Instance=new GamePlayerManagerAPI();
        internal bool GetNoesisHasKeyboard()=>FatControler.instance.NoesisHasKeyboard;
        internal void SetNoesisHasKeyboard(bool value)=>FatControler.instance.SetNoesisKeyboardState(value);
    }
    internal sealed class UnityMainThreadDispatcher
    {
        internal static readonly UnityMainThreadDispatcher Instance=new UnityMainThreadDispatcher();
        internal void EnqueueDeferred(Action callback)=>Shared.UnityMainThreadDispatch.TryEnqueue(callback);
    }
}
namespace SHCDESE.NoesisUtil
{
    public interface INoesisElementBindingAware {void OnNoesisElementBound(FrameworkElement element);}
}
namespace APIShared.Localization
{
    internal static class UiText{internal static string Get(string key)=>OriginalUi.Text("UI",key);}
}
namespace APIShared.Internal
{
    internal static class UnityMainThreadDispatch
    {
        internal static int thread;
        internal static bool IsMainThread=>thread==Environment.CurrentManagedThreadId;
    }
    internal static class NativeApiLog{internal static void Error(BepInEx.Logging.ManualLogSource logger,string message)=>logger.LogError(message);}
    internal sealed class ApiSharedRuntime
    {
        internal static readonly ApiSharedRuntime ProcessInstance=new ApiSharedRuntime();
        internal BepInEx.Logging.ManualLogSource Logger=>Plugin.Log;
    }
    internal static class APISharedPlugin{internal const string PluginGuid=Plugin.PluginGuid;}
}
namespace APIShared.Events
{
    internal enum PresentationOperation{GuiChecks}
    internal sealed class PresentationPostEventArgs{internal bool OriginalCompleted=>true;}
    internal static class PresentationEvents
    {
        internal static event Action<PresentationPostEventArgs> completed;
        static readonly PresentationPostEventArgs args=new PresentationPostEventArgs();
        internal static bool TryRegister(PresentationOperation op,string owner,string id,object before,Action<PresentationPostEventArgs> after,out string reason,int order=0)
        {completed+=after;reason=null;return true;}
        internal static void Gui()=>completed?.Invoke(args);
    }
    internal sealed class AllyPanelButtonPostEventArgs
    {
        internal HUD_AlliesPanel Panel;
        internal string Button;
        internal bool OriginalCompleted=>true;
        internal bool WasSkipped=>false;
        internal bool WasClaimed=>false;
        internal Exception CompletionException=>null;
    }
    internal static class AllyPanelButtonEvents
    {
        internal static Action<AllyPanelButtonPostEventArgs> completed;
        internal static bool TryRegister(string owner,string id,object before,Action<AllyPanelButtonPostEventArgs> after,out string reason)
        {completed+=after;reason=null;return true;}
    }
}
namespace BugfixesAndQoL
{
    internal static class BugfixesAndQoLPlugin{internal const string PluginGuid=Plugin.PluginGuid;}
}
namespace BugfixesAndQoL.AutoSend
{
    internal sealed partial class AutoSendRuntime
    {
    }
}
