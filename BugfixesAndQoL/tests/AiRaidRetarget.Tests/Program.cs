using System;
using System.IO;
using BugfixesAndQoL;
using SHCDESE.Interop;
using System.Collections.Generic;
using Target = BugfixesAndQoL.AiRaidRetargetFixRuntime.BuildingTarget;
using System.Reflection;

internal static class Program
{
    private static void ImportTests()
    {
        foreach (int length in new[] { 254, 314 })
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string tail = @"\CustomLords\Türme\Ü.lordjson";
            root += new string('ä', length - root.Length - tail.Length);
            string file = root + tail;
            string alt = file.Replace("CustomLords", "ExtendedLords");
            void Write(string path, string body)
            {
                Shared.PersonalDataIO.EnsureDirectory(path.Substring(0, path.LastIndexOf('\\')));
                Shared.PersonalDataIO.Publish(path, System.Text.Encoding.UTF8.GetBytes(body), true);
            }
            void Reject(string value)
            {
                try { RaidFocusImport.Resolve(value, root); }
                catch (FormatException) { return; }
                catch (FileNotFoundException) { return; }
                throw new Exception("accepted " + value);
            }
            const string entry = "*=@Türme/Ü";
            const string food = "{\"aictactics\":{\"RaidTargetPolicy\":\"NearestReachable\",\"AICTactics_RaidFocus\":\"food\"}}";
            Reject(entry);
            Reject("*=@../Ü");
            Write(file, food);
            if (RaidFocusImport.Resolve(entry + ",2=Native", root.Replace('\\', '/')) != "*=Food,2=Native") throw new Exception(file);
            Reject(entry + ",*=Food");
            Write(alt, food);
            Reject(entry);
            Shared.PersonalDataIO.Delete(file);
            if (RaidFocusImport.Resolve(entry, root) != "*=Food") throw new Exception(alt);
            foreach (var json in new[] { "{}", "null", "{\"aictactics\":{\"RaidTargetPolicy\":42}}",
                food.Replace("food", "Random"), food.Replace("\"food\"", "\"Food\",\"RaidFocus\":\"Industry\"") })
            {
                Write(alt, json);
                Reject(entry);
            }
            Write(alt, food.Replace("NearestReachable", "Native"));
            if (RaidFocusImport.Resolve(entry, root) != "*=Native") throw new Exception(alt);
            Shared.PersonalDataIO.Delete(alt);
        }
        Console.WriteLine("PASS: lord import, ambiguity, invalid fields and Unicode paths (254/314)");
    }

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
        ImportTests();
        HardeningTests.Run();
        CheckProfiles();
    }

    private static void CheckProfiles()
    {
        void Check(bool success, string name)
        {
            if (!success) throw new InvalidOperationException(name);
        }
        foreach (var invalid in new[] { "0=Food", "2=Unknown", "1=2", "1=Food,01=Industry", "1=Food,", "*=Food,*=Native", new string('1',513) })
            Check(!RaidFocusProfiles.TryParse(invalid, out var bad) && bad.ForLord(1) == RaidFocus.Native, invalid);
        Check(RaidFocusProfiles.TryParse("", out var empty) && empty.ForLord(5) == RaidFocus.Native, "no profile");
        Check(RaidFocusProfiles.TryParse("*=Food, 2=industry,3=Native,4=HighValue", out var profiles), "profiles");
        Check(profiles.ForLord(0) == RaidFocus.Native && profiles.ForLord(3) == RaidFocus.Native &&
            profiles.ForLord(4) == RaidFocus.HighValue && profiles.ForLord(7) == RaidFocus.Food, "fallback");
        var first = new List<Target> {
            new Target(3, 10, (int)eStructs.STRUCT_ARMOURY),
            new Target(2, 11, (int)eStructs.STRUCT_MILL),
            new Target(1, 12, (int)eStructs.STRUCT_QUARRY),
            new Target(4, 13, (int)eStructs.STRUCT_MILL)
        };
        var second = new List<Target>(first);
        AiRaidRetargetFixRuntime.Prioritize(first, profiles.ForLord(3));
        Check(first[0].Id == 3 && first[1].Id == 2, "native");
        AiRaidRetargetFixRuntime.Prioritize(first, profiles.ForLord(1));
        AiRaidRetargetFixRuntime.Prioritize(second, profiles.ForLord(2));
        Check(first[0].Id == 2 && first[1].GlobalId == 13 && first[2].Id == 3 && first[3].Id == 1, "stable ties and fallback");
        Check(second[0].Id == 1 && second[1].Id == 3 && second[2].Id == 2 && second[3].Id == 4, "independent groups");
        AiRaidRetargetFixRuntime.Prioritize(first, profiles.ForLord(4));
        Check(first[0].Id == 3 && first[1].Id == 2, "strategic buildings");
        Console.WriteLine("PASS raid profiles, invalid input, native order, ties and independent groups.");
    }
}
