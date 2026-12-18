namespace ExtendedData
{
    internal static class TrailIntegration { internal const string Owner = "APIShared_Serp"; internal static ExtendedDataSettingsViewModel Settings; }
    internal static class TrailLog
    {
        internal static void Error(object log, string site, params object[] details) {}
        internal static void Warning(object log, string site, params object[] details) {}
    }
}
namespace APIShared.Localization
{
    internal static class UiText { public static string Get(string key, params object[] args) => key; }
}
namespace ExtendedData
{
    internal static class TrailMissionSettingsCoordinator
    {
        internal static string[] GetMissingMentionedMods(Core.ModSettingsDefinition document) =>
            document.Mods.Keys.Where(id => id.StartsWith("absent")).ToArray();
    }
}
namespace CrusaderDE
{
    internal static class HUD_ConfirmationPopup
    {
        internal static Action Accept, Cancel;
        internal static void ShowConfirmationMessage(string title, Action yes, Action no, string body, bool MPConf, bool tall)
        {
            Accept = yes;
            Cancel = no;
        }
    }
}
