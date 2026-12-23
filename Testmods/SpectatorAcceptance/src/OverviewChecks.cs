using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using APIShared.ModSettings;
using CrusaderDE;

using static InGameTestFramework.GameSteps;
namespace InGameTestFramework
{
    internal static class OverviewChecks
    {
        // Check the rows actually used by the table, not just the list of known players.
        internal static IEnumerable<Wait> OverviewRows(Step step)
        {
            Type runtime = FindType("Spectator.LordOverview.OverviewRuntime")
                ?? throw new StepFailure("Lord overview unavailable");
            object Field(string name) => Read(runtime, null, name, BindingFlags.Static);
            void Command(string name)
            {
                MethodInfo method = runtime.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
                Runner.Require(method != null, "missing overview command " + name);
                method.Invoke(null, null);
            }
            if (step.Arg(0) == "settings")
            {
                Command("OpenOverview");
                yield return new Until("visible overview panel", () => (Field("panel") as Noesis.FrameworkElement)?.IsVisible == true);
                yield return new Delay(350);
                Command("OpenSettingsMenu");
                yield return new Until("visible overview settings", () =>
                    (Field("settingsWindow") as Noesis.FrameworkElement)?.IsVisible == true);
                yield break;
            }
            if (step.Arg(0) == "close")
            {
                Command("Close");
                Runner.Require((int)Field("shown") == 0, "overview did not close");
                yield break;
            }
            string columns = step.Arg(0);
            string expected = step.Arg(1);
            long session = (long)Field("session");
            Runner.Require(session > 0, "no overview session");
            Command("OpenOverview");
            string actual = null, roster = null, previous = null;
            yield return new Until("visible overview with " + columns + " and players " + expected, () =>
            {
                if ((int)Field("shown") == 0 || (long)Field("lastSampleSession") != session) return false;
                var metrics = Field("realizedColumns") as Array;
                if (metrics == null) return false;
                actual = string.Join(",", metrics.Cast<object>());
                var rows = ((System.Collections.IEnumerable)Field("orderedRows")).Cast<object>();
                roster = string.Join(",", rows.Select(row =>
                {
                    int id = (int)Read(row.GetType(), row, "Player", BindingFlags.Instance);
                    bool alive = (bool)Read(row.GetType(), row, "Alive", BindingFlags.Instance);
                    return id.ToString(System.Globalization.CultureInfo.InvariantCulture) + (alive ? "" : "-");
                }).OrderBy(id => id, StringComparer.Ordinal));
                if (previous != actual + ":" + roster)
                {
                    previous = actual + ":" + roster;
                    AcceptLog.Info("OVERVIEW_SAMPLE session=" + session + " " + previous);
                }
                return actual == columns && roster == expected;
            });
            yield return new Delay(850);
            var panel = Field("panel") as Noesis.FrameworkElement;
            Runner.Require(panel?.IsVisible == true && panel.ActualWidth > 0 && panel.ActualHeight > 0 &&
                (long)Field("session") == session, "overview not visible after layout");
            AcceptLog.Info("OVERVIEW_ROWS session=" + session + " columns=" + actual + " players=" + roster);
        }

    }
}
