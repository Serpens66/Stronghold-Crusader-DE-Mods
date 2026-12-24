using System;
using System.IO;
using System.Reflection;

internal static class Program
{
    private static int Main()
    {
        string game = Environment.GetEnvironmentVariable("RAID_TEST_GAME_DIR");
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            string fileName = new AssemblyName(args.Name).Name + ".dll";
            foreach (string directory in new[] {
                Environment.GetEnvironmentVariable("RAID_TEST_API_SHARED_DIR"),
                Environment.GetEnvironmentVariable("RAID_TEST_EXTENDER_DIR"),
                Path.Combine(game, "BepInEx", "core"),
                Path.Combine(game, "Stronghold Crusader Definitive Edition_Data", "Managed") })
            {
                string file = Path.Combine(directory, fileName);
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        Run();
        return 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Run()
    {
        ActivationTests.Run();
        HardeningTests.Run();
    }
}
