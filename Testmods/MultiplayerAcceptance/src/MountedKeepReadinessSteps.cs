using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using APIShared.Multiplayer;
using APIShared.Simulation;
using BepInEx.Bootstrap;
using CrusaderDE;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string GroundRescueKey = "BugfixesAndQoL_Serp/trapped-unit-rescue-v2";
        private const string MountedRescueKey = "BugfixesAndQoL_Serp/trapped-unit-mounted-v1";
        private static readonly Func<bool> WithheldRescueReadiness = () => false;
        private static MountedReadiness groundRescueReadiness, mountedRescueReadiness, withheldRescueReadiness;
        private static string mountedKeepPhase;
        private static bool mountedKeepTicksRegistered;
        private static volatile MountedKeepTrial mountedKeepTrial;

        internal static void RegisterMountedKeepChecks()
        {
            Runner.Register("MountedKeep.Prepare", step => GameSteps.Do(() => PrepareMountedKeep(step.Arg(0))));
            Runner.Register("MountedKeep.Arm", _ => ArmMountedKeep());
            Runner.Register("MountedKeep.Observe", _ => ObserveMountedKeep());
            Runner.Register("MountedKeep.RestoreReadiness", _ => RestoreMountedKeepReadiness());
        }

        private static void PrepareMountedKeep(string phase)
        {
            Runner.Require(GameSteps.MenuReady() && Platform_Multiplayer.Instance?.activeLobby == null && mountedKeepTrial == null &&
                withheldRescueReadiness == null && (phase == "ground" || phase == "mounted" || phase == "restored" || IsMountedSettingPhase(phase)),
                "prepare one mounted readiness phase before joining a fresh lobby");
            RequireMountedFixes();
            groundRescueReadiness ??= new MountedReadiness(GroundRescueKey);
            mountedRescueReadiness ??= new MountedReadiness(MountedRescueKey);
            Runner.Require(groundRescueReadiness.Unchanged && groundRescueReadiness.Ready &&
                mountedRescueReadiness.Unchanged && mountedRescueReadiness.Ready,
                "both original readiness contributions must be ready before withholding one");
            if (Runner.Active.Role == "client" && (phase == "ground" || phase == "mounted"))
            {
                withheldRescueReadiness = phase == "ground" ? groundRescueReadiness : mountedRescueReadiness;
                withheldRescueReadiness.Withhold();
            }
            if (IsMountedSettingPhase(phase)) CheckMountedGateBetweenMissions();
            mountedKeepPhase = phase;
            CheckLocalMountedReadiness(phase);
            AcceptLog.Info($"MOUNTED_KEEP_READINESS phase={phase} role={Runner.Active.Role} " +
                $"localGround={groundRescueReadiness.Ready} localMounted={mountedRescueReadiness.Ready}");
        }

        private static IEnumerable<Wait> RestoreMountedKeepReadiness()
        {
            Runner.Require(Runner.Active.Role == "client" && mountedKeepTrial == null && withheldRescueReadiness != null,
                "restore the client delegate after observing the completed mission");
            yield return new Until("the client left the old lobby", () => GameSteps.MenuReady() && Platform_Multiplayer.Instance?.activeLobby == null);
            withheldRescueReadiness.Restore();
            withheldRescueReadiness = null;
            CheckLocalMountedReadiness("restored");
            AcceptLog.Info("MOUNTED_KEEP_READINESS_RESTORED localGround=True localMounted=True");
        }

        private static void CheckLocalMountedReadiness(string phase)
        {
            bool client = Runner.Active.Role == "client";
            Runner.Require(groundRescueReadiness.Ready == (!client || phase != "ground") &&
                mountedRescueReadiness.Ready == (!client || phase != "mounted"),
                "a readiness contribution changed beyond the single client override");
        }

        private static System.Reflection.Assembly RequireMountedFixes()
        {
            Runner.Require(Chainloader.PluginInfos.TryGetValue("fixes", out var fixes), "Fixes is required on both peers");
            var assembly = fixes.Instance.GetType().Assembly;
            Runner.Require(assembly.ManifestModule.ModuleVersionId == SiegeDirectionFixesModule &&
                fixes.Instance.Config.TryGetEntry<bool>("Pathfinding", "EnableMountedUnitsKeepRecovery", out var option) && option.Value,
                "the audited Fixes 1.31.1 mounted Keep recovery must be installed and enabled on both peers");
            return assembly;
        }

        private static IEnumerable<Wait> ArmMountedKeep()
        {
            Runner.Require(mountedKeepPhase != null && mountedKeepTrial == null, "prepare exactly one mounted Keep phase first");
            yield return new Until("the published Cyclades isolated-wall world", () => MatchIsolatedWallLobby(out int player, out _) && player == MountedKeepOwner);
            if (!mountedKeepTicksRegistered)
            {
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "mounted-keep-wall-mp", OnMountedKeepTick, out string why), why);
                mountedKeepTicksRegistered = true;
            }
            mountedKeepTrial = new MountedKeepTrial(mountedKeepPhase);
            mountedKeepPhase = null;
        }

        private static void OnMountedKeepTick(int tick) => mountedKeepTrial?.OnTick(tick);

        private static IEnumerable<Wait> ObserveMountedKeep()
        {
            var trial = mountedKeepTrial ?? throw new StepFailure("the mounted Keep trial was not armed");
            try
            {
                yield return new Until("the native rooftop recovery outcome", () => trial.Done);
                trial.Check();
            }
            finally { mountedKeepTrial = null; }
        }

        private sealed class MountedReadiness
        {
            private readonly object feature;
            private readonly FieldInfo readinessField;
            private readonly Func<bool> original;

            internal MountedReadiness(string key)
            {
                var registry = (IEnumerable)GameSteps.Read(typeof(SimulationAgreement), null, "Features", BindingFlags.Static);
                feature = registry.Cast<object>().Single(entry => (string)ReadMounted(entry, "Key") == key);
                readinessField = feature.GetType().GetField("Ready", BindingFlags.Instance | BindingFlags.NonPublic);
                Runner.Require(readinessField?.FieldType == typeof(Func<bool>) && !(bool)ReadMounted(feature, "Required"),
                    "the optional readiness feature contract differs: " + key);
                original = Current;
            }

            private Func<bool> Current => (Func<bool>)readinessField.GetValue(feature);
            internal bool Ready => Current?.Invoke() == true;
            internal bool Unchanged => ReferenceEquals(Current, original);

            internal void Withhold() => readinessField.SetValue(feature, WithheldRescueReadiness);

            internal void Restore()
            {
                Runner.Require(ReferenceEquals(Current, WithheldRescueReadiness), "the test readiness override was replaced");
                readinessField.SetValue(feature, original);
            }
        }

        private static object ReadMounted(object owner, string name) => GameSteps.Read(owner.GetType(), owner, name, BindingFlags.Instance);

        private static readonly HashSet<ulong> MountedKeepLobbies = new HashSet<ulong>();
        private static readonly HashSet<long> MountedKeepSessions = new HashSet<long>();

        private static long CheckMountedKeepAdmission(string phase, bool ground, bool mounted)
        {
            var context = FrameworkPlugin.Missions.Current;
            Runner.Require(context?.Mode.IsRealMultiplayer == true && context.Mode.RealNetworkGameMembers == 2,
                "mounted Keep acceptance requires the identified two-human game");
            var attempt = GameSteps.Read(typeof(SimulationAgreement), null, "world", BindingFlags.Static);
            Runner.Require(attempt != null && (long)ReadMounted(attempt, "Session") == context.SessionId &&
                (long)ReadMounted(attempt, "Epoch") == 1, "the agreement must belong to a fresh mission");
            var decision = ReadMounted(attempt, "Decision");
            Runner.Require(decision != null, "the real multiplayer mission has no agreement decision");
            ulong lobby = (ulong)ReadMounted(decision, "Lobby");
            long round = (long)ReadMounted(decision, "Round");
            ulong host = (ulong)ReadMounted(decision, "Host"), local = (ulong)ReadMounted(decision, "Local");
            var peers = (ulong[])ReadMounted(decision, "Peers");
            Runner.Require(lobby != 0 && round > 0 && peers.Length == 2 && peers.Distinct().Count() == 2 &&
                peers.Contains(local) && peers.Contains(host) && (host == local) == (Runner.Active.Role == "host") &&
                MountedKeepLobbies.Add(lobby) && MountedKeepSessions.Add(context.SessionId),
                "the admission must match this role, both peers and a new lobby and session");
            var selected = ((string)ReadMounted(decision, "Enabled")).Split(';');
            var feature = GameSteps.ResolveStatic("BugfixesAndQoL.TrappedUnitRescue.TrappedUnitRescueFeature::processOwner");
            var featureType = feature.GetType();
            // Capability agreement stays ON when only the host's correction setting is OFF.
            bool mountedAgreement = mounted || IsMountedSettingPhase(phase);
            Runner.Require(selected.Contains(GroundRescueKey) == ground && selected.Contains(MountedRescueKey) == mountedAgreement &&
                (bool)GameSteps.Read(featureType, null, "agreedGround", BindingFlags.Static) == ground &&
                (bool)GameSteps.Read(featureType, null, "agreedMounted", BindingFlags.Static) == mountedAgreement &&
                (bool)ReadMounted(feature, "Active") == ground,
                "the agreed and active ground and mounted states were not independent");
            if (IsMountedSettingPhase(phase)) CheckMountedHostSetting(phase, feature);
            CheckLocalMountedReadiness(phase);
            AcceptLog.Info($"MOUNTED_KEEP_ADMITTED phase={phase} lobby={lobby} round={round} session={context.SessionId} ground={ground} mounted={mounted}");
            return context.SessionId;
        }
    }
}
