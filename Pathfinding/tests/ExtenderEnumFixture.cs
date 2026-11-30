using System.Globalization;
using System.Reflection;

internal static class ExtenderEnumFixture
{
    internal static string GameDirectory { get; } = Environment.GetEnvironmentVariable("SHCDE_GAME_DIR") ??
        @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";

    internal static string ExtenderDirectory { get; } = Environment.GetEnvironmentVariable("SHCDESE_EXTENDER_DIR") ??
        Path.Combine(GameDirectory, "BepInEx", "plugins", "000shcdese");

    // The fixture supplies game boundary doubles, but takes actual enum members and
    // underlying types from the selected assembly. Release worktrees need no Extender clone.
    internal static string Read(params string[] names)
    {
        var extender = Assembly.LoadFrom(Path.Combine(ExtenderDirectory, "SHCDESE.dll"));
        var declarations = new List<string>();
        foreach (string name in names)
        {
            var type = extender.GetType(name, throwOnError: true)!;
            string flags = type.IsDefined(typeof(FlagsAttribute), inherit: false) ? "[System.Flags] " : "";
            string fields = string.Join(", ", type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(field => field.Name + " = " + Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture)));
            declarations.Add($"namespace {type.Namespace} {{ {flags}public enum {type.Name} : {Enum.GetUnderlyingType(type).FullName} {{ {fields} }} }}");
        }
        return string.Join(Environment.NewLine, declarations);
    }
}
