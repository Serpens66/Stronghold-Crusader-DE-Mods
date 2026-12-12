using BepInEx;

[assembly: System.Reflection.AssemblyVersion(ProtonGcRecovery.Plugin.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(ProtonGcRecovery.Plugin.Version + ".0")]

namespace ProtonGcRecovery
{
    [BepInPlugin(Guid, "Proton GC Recovery", Version)]
    [BepInProcess("Stronghold Crusader Definitive Edition.exe")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "ProtonGcRecovery_Serp";
        internal const string Version = "0.1.2";

        private void Awake() => StartRecovery();

        partial void StartRecovery();
    }
}
