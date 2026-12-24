using System;
using System.IO;
using System.Reflection;

namespace InGameTestFramework
{
    public interface ITestModule
    {
        void Register(Scenario scenario, string directory);
    }

    public static class Modules
    {
        public static void Load(Scenario scenario, string directory)
        {
            GameSteps.Register();
            InputSteps.Register();
            ProbeSteps.Register();
            string folder = Path.Combine(directory, "Modules");
            if (!Directory.Exists(folder)) return;
            var files = Directory.GetFiles(folder, "*.dll");
            Array.Sort(files, StringComparer.Ordinal);
            // Resolve sibling references before invoking a module's first registration.
            var assemblies = Array.ConvertAll(files, file => Assembly.LoadFrom(file));
            foreach (Assembly assembly in assemblies)
            {
                Type type = assembly.GetType("InGameTestFramework.TestModule", true);
                ((ITestModule)Activator.CreateInstance(type)).Register(scenario, directory);
                AcceptLog.Info("MODULE " + assembly.GetName().Name);
            }
        }
    }
}
