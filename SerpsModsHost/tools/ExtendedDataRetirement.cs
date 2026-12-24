using BepInEx;

// Keep the delivered identity and filename so an in-place update replaces the
// old plugin. No runtime callbacks, save handlers, hooks or asset patches.
[BepInPlugin("ExtendedData_Serp", "Extended Data (retired)", "1.0.33")]
[BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class ExtendedDataRetirement : BaseUnityPlugin
{
    // SaveLoadDialogEvents checks this before publishing its requester.
    public const bool UsesApiSharedSaveLoadDialog = true;
}
