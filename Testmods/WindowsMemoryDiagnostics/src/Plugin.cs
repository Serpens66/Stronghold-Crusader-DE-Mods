using BepInEx;

[assembly: System.Reflection.AssemblyVersion("0.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.1.0.0")]

namespace WindowsMemoryDiagnostics
{
    [BepInPlugin("WindowsMemoryDiagnostics_Serp", "Windows Memory Diagnostics", "0.1.0")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        private void Awake() => StartDiagnostics();

        partial void StartDiagnostics();
    }
}
