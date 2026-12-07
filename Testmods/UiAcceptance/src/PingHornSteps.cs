using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using APIShared.Patching;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;

namespace UiAcceptance
{
    internal static class PingHornSteps
    {
        private const float TestGain = 0.5f;
        private const double HornMatch = 0.86, HornAbsent = 0.72;
        private static readonly MethodInfo Sfx = typeof(ConfigSettings).GetProperty(nameof(ConfigSettings.Settings_SFXVolume)).GetGetMethod();
        private static readonly MethodInfo Master = typeof(MyAudioManager).GetMethod(nameof(MyAudioManager.GetMasterVolume), Type.EmptyTypes);
        private static readonly MethodInfo Clamp = typeof(Mathf).GetMethod(nameof(Mathf.Clamp01), new[] { typeof(float) });
        private static readonly MethodInfo Play = typeof(AudioSource).GetMethod(nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) });
        private static Probe current;
        private static bool patchApplied;

        private sealed class Probe
        {
            internal object View;
            internal FieldInfo SourceField;
            internal AudioListener Listener;
            internal AudioSource Source;
            internal PingHornTap Tap;
            internal PingHornFingerprint Fingerprint;
            internal int MainThread;
            internal long Session, Start, Continuity;
            internal double PilotResidualLimit;
            internal bool Qualified, WindowOpen;

            internal bool SafeSource() => Thread.CurrentThread.ManagedThreadId == MainThread &&
                UiAcceptancePlugin.Missions.Current?.SessionId == Session && AudioListener.volume == 0 && Listener != null &&
                Listener.isActiveAndEnabled && Source != null && Source.isActiveAndEnabled && Tap != null && Tap.isActiveAndEnabled &&
                ReferenceEquals(SourceField.GetValue(View), Source) && !Source.ignoreListenerVolume && !Source.bypassEffects &&
                Source.outputAudioMixerGroup == null && AudioSettings.outputSampleRate == Tap.Rate;
        }

        internal static void Register()
        {
            Runner.Register("PingHorn.Start", _ => Start());
            Runner.Register("PingHorn.Open", _ => GameSteps.Do(Open));
            Runner.Register("PingHorn.Expect", Expect);
            Runner.Register("PingHorn.Finish", _ => GameSteps.Do(Finish));
        }

        private static IEnumerable<Wait> Start()
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            Runner.Require(current == null && mission?.Mode.IsRealMultiplayer == true,
                "the horn probe requires one active real multiplayer mission");
            AudioListener listener = Camera.main == null ? null : Camera.main.GetComponent<AudioListener>();
            Runner.Require(listener != null && listener.isActiveAndEnabled &&
                UnityEngine.Object.FindObjectsOfType<AudioListener>().Count(item => item.isActiveAndEnabled) == 1,
                "the live main camera must have the single active Unity audio listener");

            object runtime = GameSteps.ResolveStatic("PingTest.PingPlugin::runtime");
            object view = GameSteps.Read(runtime.GetType(), runtime, "view", BindingFlags.Instance);
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type viewType = view.GetType();
            var sourceField = viewType.GetField("audio", privateInstance);
            var playSound = viewType.GetMethod("PlaySound", privateInstance, null, Type.EmptyTypes, null);
            Runner.Require(viewType.FullName == "PingTest.PingView" && playSound?.ReturnType == typeof(void) &&
                sourceField?.FieldType == typeof(AudioSource) && sourceField.GetValue(view) == null,
                "PingTest must still be using its original, unused audio source slot");
            ValidateGain(PatchProcessor.GetOriginalInstructions(playSound).ToList());
            Runner.Require(Harmony.GetPatchInfo(playSound) == null, "PingTest audio already has an external managed patch");
            UiAcceptancePlugin.Harmony.Patch(playSound, transpiler: new HarmonyMethod(typeof(PingHornSteps), nameof(TranspileGain)));
            Runner.Require(Volatile.Read(ref patchApplied), "the guarded PingTest gain patch did not qualify");

            int rate = AudioSettings.outputSampleRate;
            Runner.Require(rate >= 8000 && rate <= 192000, "the Unity audio output rate is unavailable");
            AudioClip horn = Resources.Load<AudioClip>("fx/battlehorn");
            Runner.Require(horn != null, "the stock battlehorn asset is missing");
            var fingerprint = new PingHornFingerprint(horn, rate);

            // This process-only output guard stays closed until the test game exits, including on failure.
            AudioListener.volume = 0;
            Runner.Require(AudioListener.volume == 0, "Unity refused to mute its output for the audio probe");
            var gameObject = new GameObject("UiAcceptance muted PingTest audio");
            gameObject.SetActive(false);
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.loop = true;
            source.ignoreListenerVolume = false;
            source.bypassEffects = false;
            var tap = gameObject.AddComponent<PingHornTap>();
            tap.Initialize(rate);

            var samples = new float[PingHornFingerprint.PilotPeriod * 100];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = PingHornFingerprint.PilotAmplitude * (float)Math.Sin((i % PingHornFingerprint.PilotPeriod) *
                    (2 * Math.PI / PingHornFingerprint.PilotPeriod));
            var pilot = AudioClip.Create("UiAcceptance audio reference", samples.Length, 1, rate, false);
            Runner.Require(pilot.SetData(samples, 0), "Unity refused the reference tone");
            source.clip = pilot;
            sourceField.SetValue(view, source);
            var probe = new Probe { View = view, SourceField = sourceField, Listener = listener, Source = source,
                Tap = tap, Fingerprint = fingerprint, Session = mission.SessionId, MainThread = Thread.CurrentThread.ManagedThreadId };
            Volatile.Write(ref current, probe);
            gameObject.SetActive(true);
            Runner.Require(probe.SafeSource(), "the dedicated source is not safely attached to the muted Unity path");
            source.Play();

            yield return new Until("muted source DSP calibration frames before audio qualification", () => tap.Written >= rate / 4);
            long start = tap.Written;
            long continuity = tap.Discontinuities;
            yield return new Until("one half-second of continuous muted reference PCM", () => tap.Written >= start + rate / 2);
            var calibration = tap.Read(start, start + rate / 2, continuity);
            Runner.Require(probe.SafeSource() && PingHornFingerprint.HasPilot(calibration, 0, calibration.Length / 2) &&
                PingHornFingerprint.HasPilot(calibration, calibration.Length / 2, calibration.Length / 2),
                "unqualified audio probe: the independent Unity mute left no recognizable continuous reference PCM");
            Runner.Require(fingerprint.Match(calibration) < HornAbsent, "the reference tone alone matched the battlehorn waveform");
            probe.PilotResidualLimit = Math.Max(0.00015, PingHornFingerprint.Residual(calibration, 0, calibration.Length) * 3);
            probe.Qualified = true;
            AcceptLog.Info($"PING_HORN_DSP_QUALIFIED session={probe.Session} sampleRate={rate} frames={calibration.Length} output=muted-before-speaker");
        }

        private static void Open()
        {
            var probe = RequireProbe();
            Runner.Require(!probe.WindowOpen, "a ping horn window is already open");
            probe.Start = probe.Tap.Written;
            probe.Continuity = probe.Tap.Discontinuities;
            probe.WindowOpen = true;
        }

        private static IEnumerable<Wait> Expect(Step step)
        {
            var probe = RequireProbe();
            string expected = step.Arg(0);
            Runner.Require(probe.WindowOpen && (expected == "present" || expected == "absent"), "an open horn window and present/absent are required");
            long end = probe.Tap.Written + probe.Tap.Rate * 17L / 10;
            yield return new Until("contiguous PCM beyond the real ping", () => probe.Tap.Written >= end);
            Runner.Require(probe.SafeSource(), "the muted Unity probe lost its qualified source");
            var pcm = probe.Tap.Read(probe.Start, end, probe.Continuity);
            int quarter = probe.Tap.Rate / 4;
            Runner.Require(PingHornFingerprint.HasPilot(pcm, pcm.Length - quarter, quarter),
                "the reference tone did not survive through the end of the observation");
            double score = probe.Fingerprint.Match(pcm);
            if (expected == "absent")
            {
                for (int i = 0; i <= pcm.Length - quarter; i += quarter)
                    Runner.Require(PingHornFingerprint.HasPilot(pcm, i, quarter) &&
                        PingHornFingerprint.Residual(pcm, i, quarter) <= probe.PilotResidualLimit,
                        "the horn absence window contained missing reference PCM or additional audio");
                Runner.Require(PingHornFingerprint.Residual(pcm, pcm.Length - quarter, quarter) <= probe.PilotResidualLimit,
                    "the end of the horn absence window contained additional audio");
            }
            AcceptLog.Info(FormattableString.Invariant($"PING_HORN_PCM label={step.Arg(1)} expected={expected} frames={pcm.Length} continuous=True stockWaveformScore={score:F4} output=muted-before-speaker"));
            Runner.Require(expected == "present" ? score >= HornMatch : score < HornAbsent,
                FormattableString.Invariant($"the stock battlehorn waveform did not match {expected}: score={score:F4}"));
            probe.WindowOpen = false;
        }

        private static Probe RequireProbe()
        {
            var probe = Volatile.Read(ref current);
            Runner.Require(probe != null && probe.Qualified && probe.SafeSource(), "the muted Unity audio path is unqualified");
            return probe;
        }

        private static void Finish()
        {
            var probe = RequireProbe();
            Runner.Require(!probe.WindowOpen, "the last horn window was not checked");
            probe.Qualified = false;
            probe.Source.Stop();
        }

        private static int ValidateGain(List<CodeInstruction> instructions)
        {
            var positions = Enumerable.Range(2, instructions.Count - 3).Where(i => instructions[i - 2].Calls(Sfx) &&
                instructions[i - 1].Calls(Master) && instructions[i].opcode == OpCodes.Mul && instructions[i + 1].Calls(Clamp)).ToArray();
            if (positions.Length != 1 || instructions.Count(code => code.Calls(Play)) != 1 ||
                instructions.FindIndex(code => code.Calls(Play)) <= positions[0])
                throw new InvalidOperationException("PingTest gain and original one-shot IL no longer match the inspected contract");
            return positions[0];
        }

        private static IEnumerable<CodeInstruction> TranspileGain(IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(UiAcceptancePlugin.Guid, "PingHornGain", instructions, code =>
            {
                var edited = code.ToList();
                int gain = ValidateGain(edited);
                edited[gain].opcode = OpCodes.Call;
                edited[gain].operand = typeof(PingHornSteps).GetMethod(nameof(Gain), BindingFlags.Static | BindingFlags.NonPublic);
                return edited;
            }, UiAcceptancePlugin.Log, applied => Volatile.Write(ref patchApplied, applied));

        private static float Gain(float sfx, float master)
        {
            var probe = Volatile.Read(ref current);
            if (probe == null || UiAcceptancePlugin.Missions.Current?.SessionId != probe.Session) return sfx * master;
            return probe.Qualified && probe.WindowOpen && probe.SafeSource() ? TestGain : 0;
        }
    }
}
