using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using APIShared.Multiplayer;
using APIShared.Patching;
using BepInEx;
using BepInEx.Bootstrap;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string SiegeDirectionOwner = "BugfixesAndQoL_Serp";
        private const string SiegeDirectionKey = SiegeDirectionOwner + "/fixes-siege-tent-direction-v1";
        private const string SiegeDirectionFixesSha = "56C006DC4FDBBACE99C1082DD745141FC0E7D29DECDFE7E3B152E8E519671DA4";
        private static readonly Guid SiegeDirectionFixesModule = new Guid("335354dd-f147-4b9c-947f-477ec936e480");
        private static readonly Func<bool> WithheldSiegeDirectionReadiness = () => false;
        private static object siegeDirectionFeature;
        private static FieldInfo siegeDirectionReadyField;
        private static Func<bool> siegeDirectionOriginalReady;
        private static Type siegeDirectionCorrection;
        private static long siegeDirectionFirstSession;
        private static ulong siegeDirectionFirstLobby;

        private static void RegisterSiegeDirectionReadiness()
        {
            RegisterSiegeTentQualification();
            Runner.Register("SiegeDirection.Prepare", step => GameSteps.Do(() => PrepareSiegeDirection(step.Arg(0))));
            Runner.Register("SiegeDirection.Restore", _ => GameSteps.Do(RestoreSiegeDirection));
            Runner.Register("SiegeDirection.Expect", step => GameSteps.Do(() => ExpectSiegeDirection(
                bool.Parse(step.Arg(0)), bool.Parse(step.Arg(1)))));
        }

        private static void PrepareSiegeDirection(string mode)
        {
            bool withhold = mode == "withhold" && Runner.Active.Role == "client";
            Runner.Require(GameSteps.MenuReady() && (withhold || (mode == "ready" && Runner.Active.Role == "host")),
                "before joining, only the client withholds readiness and the host leaves readiness intact");
            Runner.Require(Chainloader.PluginInfos.TryGetValue("fixes", out PluginInfo fixes), "Fixes is not loaded");
            Guid module = fixes.Instance.GetType().Assembly.ManifestModule.ModuleVersionId;
            string packageHash;
            using (var file = File.OpenRead(fixes.Location))
            using (var sha = SHA256.Create())
                packageHash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
            Runner.Require(module == SiegeDirectionFixesModule && packageHash == SiegeDirectionFixesSha,
                "expected the reviewed Fixes 1.31.1 package; observed MVID=" + module + " SHA256=" + packageHash);
            Runner.Require(fixes.Instance.Config.TryGetEntry<bool>("AIBuildDistancedSiegeTents", "Enabled", out var option) && option.Value,
                "Fixes' distanced siege tents must be enabled");
            Runner.Require(Chainloader.PluginInfos.TryGetValue(SiegeDirectionOwner, out PluginInfo bugfixes), "BugfixesAndQoL is not loaded");
            siegeDirectionCorrection = bugfixes.Instance.GetType().Assembly.GetType(
                "BugfixesAndQoL.SiegeCrew.FixesSiegeTentDirectionCorrection", true);
            var features = (IEnumerable)ReadSiegeDirectionField(null, typeof(SimulationAgreement), "Features");
            var matches = features.Cast<object>()
                .Where(feature => (string)ReadSiegeDirectionField(feature, feature.GetType(), "Key") == SiegeDirectionKey)
                .ToArray();
            Runner.Require(matches.Length == 1, "expected exactly one siege direction agreement registration");
            siegeDirectionFeature = matches[0];
            Type featureType = siegeDirectionFeature.GetType();
            Runner.Require(!(bool)ReadSiegeDirectionField(siegeDirectionFeature, featureType, "Required"),
                "the siege direction feature must be optional");
            siegeDirectionReadyField = featureType.GetField("Ready", BindingFlags.Instance | BindingFlags.NonPublic);
            Runner.Require(siegeDirectionReadyField?.FieldType == typeof(Func<bool>), "the agreement readiness delegate has changed");
            siegeDirectionOriginalReady = (Func<bool>)siegeDirectionReadyField.GetValue(siegeDirectionFeature);
            Runner.Require(siegeDirectionOriginalReady?.Invoke() == true && SiegeDirectionHookReady(),
                "the production agreement must initially report its applied hook ready");
            if (withhold)
                siegeDirectionReadyField.SetValue(siegeDirectionFeature, WithheldSiegeDirectionReadiness);
            Runner.Require(CurrentSiegeDirectionReady() != withhold, "the current readiness contribution did not match the test role");
            AcceptLog.Info("SIEGE_DIRECTION_PREPARE role=" + Runner.Active.Role + " fixesPackage=1.31.1" +
                " module=" + module + " SHA256=" + packageHash + " hookApplied=True localReady=" + CurrentSiegeDirectionReady());
        }

        private static void RestoreSiegeDirection()
        {
            Runner.Require(Runner.Active.Role == "client" && GameSteps.MenuReady() && siegeDirectionFirstSession != 0,
                "the client can restore its readiness after observing the first mission and returning to the main menu");
            Runner.Require(ReferenceEquals(siegeDirectionReadyField.GetValue(siegeDirectionFeature), WithheldSiegeDirectionReadiness),
                "the test readiness override was replaced");
            siegeDirectionReadyField.SetValue(siegeDirectionFeature, siegeDirectionOriginalReady);
            Runner.Require(CurrentSiegeDirectionReady() && SiegeDirectionHookReady(), "restored production readiness is unavailable");
            AcceptLog.Info("SIEGE_DIRECTION_RESTORED role=client hookApplied=True localReady=True");
        }

        private static void ExpectSiegeDirection(bool expected, bool expectedLocalReady)
        {
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true, "siege direction readiness requires a real multiplayer mission");
            var attempt = ReadSiegeDirectionField(null, typeof(SimulationAgreement), "world");
            Runner.Require(attempt != null, "the multiplayer mission has no admitted simulation agreement");
            var attemptType = attempt.GetType();
            long session = (long)ReadSiegeDirectionField(attempt, attemptType, "Session");
            long epoch = (long)ReadSiegeDirectionField(attempt, attemptType, "Epoch");
            Runner.Require(session == mission.SessionId && epoch == 1, "expected the fresh admission of the current mission");
            var decision = ReadSiegeDirectionField(attempt, attemptType, "Decision");
            Runner.Require(decision != null, "the multiplayer admission has no decision");
            var decisionType = decision.GetType();
            ulong lobby = (ulong)ReadSiegeDirectionField(decision, decisionType, "Lobby");
            long round = (long)ReadSiegeDirectionField(decision, decisionType, "Round");
            ulong host = (ulong)ReadSiegeDirectionField(decision, decisionType, "Host");
            ulong local = (ulong)ReadSiegeDirectionField(decision, decisionType, "Local");
            var peers = (ulong[])ReadSiegeDirectionField(decision, decisionType, "Peers");
            Runner.Require(lobby != 0 && round > 0 && peers.Length == 2 && peers.Distinct().Count() == 2 &&
                peers.Contains(local) && peers.Contains(host) && (host == local) == (Runner.Active.Role == "host"),
                "the admitted decision must belong to this role and the two real peers");
            var enabled = (string)ReadSiegeDirectionField(decision, decisionType, "Enabled");
            bool selected = enabled.Split(';').Contains(SiegeDirectionKey, StringComparer.Ordinal);
            bool agreed = (bool)ReadSiegeDirectionField(null, siegeDirectionCorrection, "agreed");
            bool active = (bool)ReadSiegeDirectionField(null, siegeDirectionCorrection, "active");
            bool activeMp = (bool)ReadSiegeDirectionField(null, siegeDirectionCorrection, "activeMultiplayer");
            bool localReady = CurrentSiegeDirectionReady();
            bool originalReady = siegeDirectionOriginalReady();
            bool hookApplied = SiegeDirectionHookReady();
            AcceptLog.Info("SIEGE_DIRECTION_READINESS role=" + Runner.Active.Role + " lobby=" + lobby + " round=" + round +
                " session=" + session + " epoch=" + epoch + " peers=" + string.Join(",", peers.OrderBy(peer => peer)) +
                " localReady=" + localReady + " originalReady=" + originalReady + " hookApplied=" + hookApplied +
                " selected=" + selected + " agreed=" + agreed + " active=" + active + " activeMultiplayer=" + activeMp);
            Runner.Require(localReady == expectedLocalReady && originalReady && hookApplied,
                "the readiness contribution changed beyond the one-sided test override");
            Runner.Require(selected == expected && agreed == expected && active == expected && activeMp == expected,
                "the admitted feature choice and runtime correction did not match the expected selection " + expected);
            if (expected)
                Runner.Require(siegeDirectionFirstSession != 0 && session != siegeDirectionFirstSession && lobby != siegeDirectionFirstLobby,
                    "restored readiness must take effect in a new multiplayer lobby and mission");
            else
            {
                siegeDirectionFirstSession = session;
                siegeDirectionFirstLobby = lobby;
            }
        }

        private static bool CurrentSiegeDirectionReady() => ((Func<bool>)siegeDirectionReadyField.GetValue(siegeDirectionFeature))();

        private static bool SiegeDirectionHookReady() =>
            (ReadSiegeDirectionField(null, siegeDirectionCorrection, "hook") as SafeIlHook)?.IsApplied == true;

        private static object ReadSiegeDirectionField(object instance, Type type, string name)
        {
            var scope = instance == null ? BindingFlags.Static : BindingFlags.Instance;
            var field = type.GetField(name, scope | BindingFlags.NonPublic);
            Runner.Require(field != null, type.Name + "." + name + " is unavailable");
            return field.GetValue(instance);
        }
    }
}
