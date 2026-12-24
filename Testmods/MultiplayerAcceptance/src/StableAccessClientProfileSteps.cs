using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using APIShared.ModSettings;
using CrusaderDE;
using MessagePack;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string ClientRescueSetting = "EnableTrappedUnitRescue";
        private static StableAccessClientProfile stableClientProfile;

        private static void RegisterStableAccessClientProfileChecks()
        {
            Runner.Register("StableAccess.ClientProfileOff", _ => GameSteps.Do(() =>
            {
                Runner.Require(Runner.Active.Role == "client" && Runner.Active.QuitWhenDone &&
                    stableClientProfile == null && OutsideStableAccessSession(),
                    "the client preset requires a test process that ends after the multiplayer scenario");
                var profile = new StableAccessClientProfile(GameSteps.ResolveStatic(StableSettingsModel));
                profile.Prepare();
                stableClientProfile = profile;
            }));
            Runner.Register("StableAccess.ExpectClientProfile", step => GameSteps.Do(() =>
            {
                var mission = FrameworkPlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.IsHost == false &&
                    mission.Mode.RealNetworkGameMembers == 2, "the expected host rule must be observed in the two-human client mission");
                Runner.Require(bool.TryParse(step.Arg(0), out bool expected), "expected true or false for the effective rule");
                string setting = step.Arg(1, StableAccessSetting);
                var profile = stableClientProfile ?? throw new StepFailure("the private stall preset was not prepared");
                profile.CheckRule(setting, expected);
            }));
            Runner.Register("StableAccess.VerifyClientProfileFile", _ => GameSteps.Do(() =>
            {
                Runner.Require(OutsideStableAccessSession(), "the client must leave the final test lobby");
                var profile = stableClientProfile ?? throw new StepFailure("the private client preset was not prepared");
                profile.VerifyProfileFile();
            }));
        }

        private static bool OutsideStableAccessSession() => FatControler.currentScene == Enums.SceneIDS.FrontEnd &&
            FrameworkPlugin.Missions.Current == null && Platform_Multiplayer.Instance?.activeLobby == null;

        private sealed class StableAccessClientProfile
        {
            private readonly object model, controller, storage;
            private readonly IModSettingsWorkingCopyEndpoint endpoint;
            private readonly MethodInfo applyWorkingSnapshot;
            private readonly Dictionary<string, PropertyInfo> liveRules;
            private readonly string path;
            private readonly byte[] originalFile;
            private readonly long successfulWrites, failedWrites;

            internal StableAccessClientProfile(object model)
            {
                this.model = model;
                endpoint = model as IModSettingsWorkingCopyEndpoint ?? throw new StepFailure("the stable settings preset is unavailable");
                controller = GameSteps.Read(model.GetType(), model, "presetController", BindingFlags.Instance);
                applyWorkingSnapshot = controller?.GetType().GetMethod("ApplyWorkingSnapshot", BindingFlags.Public | BindingFlags.Instance,
                    null, new[] { typeof(Dictionary<string, byte[]>), typeof(bool) }, null);
                liveRules = new[] { StableAccessSetting, ClientRescueSetting }.ToDictionary(name => name, name => model.GetType().GetProperty(name));
                Runner.Require(applyWorkingSnapshot?.ReturnType == typeof(void) && liveRules.Values.All(rule => rule?.PropertyType == typeof(bool) && rule.CanRead) &&
                    !endpoint.IsMissionPresetActive, "the nonpersistent personal preset contract is unavailable");

                storage = GameSteps.Read(controller.GetType(), controller, "storage", BindingFlags.Instance);
                path = (string)GameSteps.Read(storage.GetType(), storage, "FilePath", BindingFlags.Instance);
                Runner.Require(!string.IsNullOrEmpty(path) && Path.IsPathRooted(path), "the client profile path is unavailable");
                RequireNoPendingWrite();
                originalFile = ReadFile();
                successfulWrites = ReadWriteCount("SuccessfulWrites");
                failedWrites = ReadWriteCount("FailedWrites");
            }

            internal void Prepare()
            {
                Apply(liveRules.Keys.ToDictionary(name => name, _ => MessagePackSerializer.Serialize(false)));
                foreach (string name in liveRules.Keys) CheckRule(name, false);
            }

            internal void CheckRule(string name, bool effective)
            {
                RequireUnchangedFile();
                Runner.Require(ReadPrivateSettings().Values.All(value => !MessagePackSerializer.Deserialize<bool>(value)),
                    "both private client rules must remain off");
                Runner.Require(liveRules.TryGetValue(name, out var rule) && (bool)rule.GetValue(model) == effective,
                    $"the effective client rule {name} must be {effective}");
                AcceptLog.Info($"AI_STABLE_CLIENT_PROFILE setting={name} private=False effective={effective} profileBytesUnchanged=True pendingWrite=False");
            }

            internal void VerifyProfileFile()
            {
                RequireUnchangedFile();
                AcceptLog.Info("AI_STABLE_CLIENT_PROFILE_FILE profileBytesUnchanged=True pendingWrite=False");
            }

            private void Apply(Dictionary<string, byte[]> values)
            {
                // The normal setter and public working-snapshot wrapper may queue a personal write.
                applyWorkingSnapshot.Invoke(controller, new object[] { values, false });
            }

            private Dictionary<string, byte[]> ReadPrivateSettings()
            {
                var values = endpoint.System_CreatePlayerMissionPresetSnapshot();
                var selected = new Dictionary<string, byte[]>();
                foreach (string name in liveRules.Keys)
                {
                    Runner.Require(values.TryGetValue(name, out byte[] value) && value != null,
                        $"the player's own rule {name} is missing from its preset snapshot");
                    selected.Add(name, value);
                }
                return selected;
            }

            private void RequireNoPendingWrite() => Runner.Require(
                !(bool)GameSteps.Read(controller.GetType(), controller, "personalStorageWritePending", BindingFlags.Instance),
                "the client preset has a pending personal write");

            private long ReadWriteCount(string name) => (long)GameSteps.Read(storage.GetType(), storage, name, BindingFlags.Instance);

            private void RequireUnchangedFile()
            {
                RequireNoPendingWrite();
                byte[] current = ReadFile();
                Runner.Require((originalFile == null ? current == null : current != null && originalFile.SequenceEqual(current)) &&
                    ReadWriteCount("SuccessfulWrites") == successfulWrites && ReadWriteCount("FailedWrites") == failedWrites,
                    "the client profile bytes or write counters changed during the fixture");
            }

            private byte[] ReadFile()
            {
                try { return File.ReadAllBytes(path); }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
            }
        }
    }
}
