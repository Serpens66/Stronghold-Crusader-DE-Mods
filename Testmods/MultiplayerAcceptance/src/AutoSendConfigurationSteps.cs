using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace InGameTestFramework
{
    internal static class AutoSendConfigurationSteps
    {
        private const string Owner = "BugfixesAndQoL_Serp";
        private const string Route = "auto-send/edit-rule";
        private const ushort Protocol = 4;
        private const int Host = 1, Client = 2;

        internal static void Register()
        {
            Runner.Register("AutoSend.ExpectStableRoute", ExpectStableRoute);
            Runner.Register("AutoSend.ExpectConfiguration", ExpectConfiguration);
        }

        private static IEnumerable<Wait> ExpectStableRoute(Step step)
        {
            const string ns = "APIShared.Networking.";
            Type runtime = GameSteps.FindType(ns + "StablePacketRuntime") ?? throw new StepFailure("APIShared packet runtime is unavailable");
            Type key = runtime.Assembly.GetType(ns + "StablePacketKey", throwOnError: true);
            Type transport = runtime.Assembly.GetType(ns + "StablePacketTransport", throwOnError: true);
            ConstructorInfo create = key.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(string), typeof(string), transport, typeof(ushort) }, null);
            MethodInfo capture = runtime.GetMethod("CaptureAgreementKeys", BindingFlags.Static | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo all = capture?.ReturnType.GetField("All", fields);
            FieldInfo required = capture?.ReturnType.GetField("Required", fields);
            Runner.Require(create != null && all?.FieldType == typeof(string[]) && required?.FieldType == typeof(string[]),
                "APIShared route agreement contract has changed");

            object route = create.Invoke(new[] { (object)Owner, Route, Enum.Parse(transport, "AuthenticatedChore"), Protocol });
            string expected = GameSteps.Read(key, route, "AgreementKey", BindingFlags.Instance) as string;
            Runner.Require(!string.IsNullOrEmpty(expected), "APIShared did not encode the expected AutoSend route");
            yield return new Until("AutoSend's stable authenticated Chore route", () =>
            {
                object snapshot = capture.Invoke(null, null);
                return ((string[])all.GetValue(snapshot)).Contains(expected, StringComparer.Ordinal) &&
                    ((string[])required.GetValue(snapshot)).Contains(expected, StringComparer.Ordinal);
            });
            AcceptLog.Info($"AUTOSEND_CONFIGURATION_ROUTE owner={Owner} route={Route} transport=AuthenticatedChore protocol={Protocol}");
        }

        private static IEnumerable<Wait> ExpectConfiguration(Step step)
        {
            int local = step.Int(0);
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require((local == Host || local == Client) && mission?.Mode.IsRealMultiplayer == true &&
                mission.Mode.RealNetworkGameMembers == 2 && mission.LocalPlayerId == local,
                "the AutoSend configuration probe requires the expected player slot of a two-person match");

            object runtime = GameSteps.ResolveStatic("BugfixesAndQoL.AutoSend.AutoSendFeature::runtime");
            Type runtimeType = runtime.GetType();
            var gate = GameSteps.Read(runtimeType, runtime, "sync", BindingFlags.Instance);
            object epochs = GameSteps.Read(runtimeType, runtime, "epochs", BindingFlags.Instance);
            FieldInfo participants = runtimeType.GetField("expectedMask", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo isReady = epochs.GetType().GetMethod("IsReady", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(int) }, null);
            Runner.Require(gate != null && participants?.FieldType == typeof(int) && isReady?.ReturnType == typeof(bool),
                "the AutoSend participant agreement contract has changed");

            int roster = 0, enabled = 0;
            bool localEnabled = false;
            yield return new Until("AutoSend confirmed the human participant preferences", () =>
            {
                lock (gate)
                {
                    roster = (int)participants.GetValue(runtime);
                    if (!(bool)isReady.Invoke(epochs, new object[] { roster })) return false;
                    enabled = (int)GameSteps.Read(epochs.GetType(), epochs, "EnabledMask", BindingFlags.Instance);
                    localEnabled = (bool)GameSteps.Read(runtimeType, runtime, "LocalFeatureEnabled", BindingFlags.Instance);
                    return true;
                }
            });
            Runner.Require(roster == ((1 << Host) | (1 << Client)) && enabled == (1 << Client) && localEnabled == (local == Client),
                $"expected only client slot {Client} enabled, observed roster={roster} enabled={enabled} local={local}:{localEnabled}");
            AcceptLog.Info($"AUTOSEND_CONFIGURATION local={local}:{localEnabled} roster={roster} enabled={enabled} host={Host}:off client={Client}:on");
        }
    }
}
