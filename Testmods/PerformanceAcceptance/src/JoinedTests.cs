using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using APIShared.Presentation;
using HarmonyLib;
using SHCDESE.API;

namespace InGameTestFramework
{
    public sealed partial class TestModule
    {
        private static FieldInfo built, reused, spectatorOnly;

        private static void VerifyOwners()
        {
            var owner = AccessTools.TypeByName("xCara.SpeedAndInputDE.SpeedPart");
            Runner.Require(owner != null, "Missing Speed & Input");
            var state = owner.Assembly.GetType("xCara.SpeedAndInputDE.State");
            built = AccessTools.Field(state, "Built");
            reused = AccessTools.Field(state, "Reused");
            spectatorOnly = AccessTools.Field(owner.Assembly.GetType("xCara.SpeedAndInputDE.Export"), "OnlySpectator");
            var registration = (RadarRefreshRegistration)AccessTools.Field(owner, "radar").GetValue(null);
            var pan = AccessTools.Field(typeof(RadarRefreshRegistration), "PanInterval");
            var ticks = AccessTools.Field(typeof(RadarRefreshRegistration), "NormalTicks");
            var prefixes = Harmony.GetPatchInfo(AccessTools.Method(typeof(GameTriggerManager), "Update")).Prefixes;
            string[] owners = prefixes.Select(p => p.owner).ToArray();
            Runner.Require(registration != null && (int)pan.GetValue(registration) == 33 &&
                (int)ticks.GetValue(registration) > 0 && (int)pan.GetValue(radar) == 33,
                "Missing tick request or pan consent");
            Runner.Require(owners.Count(id=>id=="APIShared.ScriptExtenderFixes.IdleTriggerScan")==1 &&
                !owners.Contains("xcara.speedandinputde"), "Duplicate or missing trigger owner");
            AcceptLog.Info($"JOIN_OWNERS prefixes={string.Join(",",owners)} ticks={ticks.GetValue(registration)} pan={pan.GetValue(registration)} onlySpectator={spectatorOnly.GetValue(null)}");
        }

        private static long ReadLong(FieldInfo field) => (long)field.GetValue(null);

        // Independent local camera paths in a real two-peer session. No shared
        // simulation writes, no speed change, and no trigger/selection overrides.
        private static IEnumerable<Wait> PairedPan(Step step)
        {
            bool host = Runner.Active.Role == "host";
            Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer &&
                !SinglePlayerTickScheduling.IsAccelerated(Director.instance) &&
                (int)AccessTools.Field(typeof(RadarRefreshRegistration),"Interval").GetValue(radar)==100,
                "Expected the active host option and ordinary MP clock");
            int startTick = Ticks;
            while (Ticks - startTick < 120) yield return NextFrame.Instance;
            focus = 400; // Center of the native 800x800 world grid for all map sizes.
            Move(0);
            yield return new Delay(600);
            long previousBuilt = ReadLong(built), previousReused = ReadLong(reused);
            try
            {
                foreach (int pan in new[] { 0, 33, 33, 0 })
                {
                    radar.SetPanInterval(pan);
                    yield return new Delay(300);
                    Runner.Require(RadarPresentation.TryGetDisplayedProjection(out var before), "MP radar missing");
                    int tick=Ticks, changes=0, frames=0, lastX=-1, lastY=-1;
                    long start=Stopwatch.GetTimestamp();
                    var w = new Window();
                    current=w;
                    try
                    {
                        while (Ticks-tick<360)
                        {
                            int pos=(Ticks-tick)%72;
                            int offset=pos<18 ? pos : pos<54 ? 36-pos : pos-72;
                            Move(host ? offset : -offset);
                            int x=GameMap.instance.ScreenCentreTileX, y=GameMap.instance.ScreenCentreTileY;
                            if (x!=lastX || y!=lastY) changes++;
                            lastX=x; lastY=y;
                            frames++;
                            yield return NextFrame.Instance;
                        }
                    }
                    finally { current=null; }
                    double seconds=(Stopwatch.GetTimestamp()-start)*TickMs/1000;
                    Runner.Require(RadarPresentation.TryGetDisplayedProjection(out var after),"Missing MP upload");
                    AcceptLog.Info(FormattableString.Invariant($"JOIN_MP role={Runner.Active.Role} pan={pan} ticks={Ticks-tick} seconds={seconds:F3} moves={changes} frames={frames} draws={after.Sequence-before.Sequence} skips={w.Skips} scans={w.Scans} copies={w.Copies} wrong={w.Wrong}"));
                    Runner.Require(changes>40 && after.Sequence>before.Sequence && w.Wrong==0 && w.Copies>0 &&
                        w.Skips>0 && w.Scans==0, "MP camera, selection or empty trigger pass");
                }
            }
            finally { radar.SetPanInterval(33); }
            Runner.Require(ReadLong(built)==previousBuilt && ReadLong(reused)==previousReused &&
                !SinglePlayerTickScheduling.IsAccelerated(Director.instance) &&
                FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "SP state path active in MP");
            yield return new Delay(500);
        }
    }
}
