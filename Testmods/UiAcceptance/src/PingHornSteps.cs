using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using APIShared;
using APIShared.Patching;
using APIShared.Presentation;
using CrusaderDE;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;

namespace UiAcceptance
{
    internal static class PingHornSteps
    {
        private const float TestGain = 0.5f, CaptureVolume = 1f;
        private const double HornMatch = 0.86, HornAbsent = 0.72;
        private static readonly MethodInfo Sfx = typeof(ConfigSettings).GetProperty(nameof(ConfigSettings.Settings_SFXVolume)).GetGetMethod();
        private static readonly MethodInfo Master = typeof(MyAudioManager).GetMethod(nameof(MyAudioManager.GetMasterVolume), Type.EmptyTypes);
        private static readonly MethodInfo Clamp = typeof(Mathf).GetMethod(nameof(Mathf.Clamp01), new[] { typeof(float) });
        private static readonly MethodInfo Play = typeof(AudioSource).GetMethod(nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) });
        private static Probe current;
        private static IUiFrameWorkRegistration captureWork;
        private static bool patchApplied;

        private sealed class Probe
        {
            internal object View;
            internal FieldInfo SourceField;
            internal AudioListener Listener;
            internal AudioSource Source;
            internal AudioClip Pilot;
            internal PingHornTap Tap;
            internal PingHornFingerprint Fingerprint;
            internal AudioSpeakerMode SpeakerMode;
            internal float PreviousVolume;
            internal int MainThread, Channels;
            internal long Session, Start, Continuity, CapturedFrames;
            internal double PilotResidualLimit;
            internal string CaptureFailure;
            internal bool Recording, Qualified, WindowOpen;

            internal bool SafeSource() => Thread.CurrentThread.ManagedThreadId == MainThread &&
                Recording && CaptureFailure == null && UiAcceptancePlugin.Missions.Current?.SessionId == Session &&
                AudioListener.volume == CaptureVolume && Listener != null &&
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
            bool qualified = false;
            try
            {
                var probe = Prepare();
                int rate = probe.Tap.Rate;
                yield return new Until("recorded source DSP calibration frames", () => FramesReady(probe, rate / 4));
                long start = probe.Tap.Written;
                long continuity = probe.Tap.Discontinuities;
                yield return new Until("one half-second of continuous reference PCM", () => FramesReady(probe, start + rate / 2));
                var calibration = probe.Tap.Read(start, start + rate / 2, continuity);
                Runner.Require(probe.SafeSource() && probe.CapturedFrames > 0 &&
                    PingHornFingerprint.HasPilot(calibration, 0, calibration.Length / 2) &&
                    PingHornFingerprint.HasPilot(calibration, calibration.Length / 2, calibration.Length / 2),
                    "unqualified audio probe: the Unity recorder did not yield recognizable continuous reference PCM");
                Runner.Require(probe.Fingerprint.Match(calibration) < HornAbsent,
                    "the reference tone alone matched the battlehorn waveform");
                probe.PilotResidualLimit = Math.Max(0.00015,
                    PingHornFingerprint.Residual(calibration, 0, calibration.Length) * 3);
                probe.Qualified = qualified = true;
                AcceptLog.Info($"PING_HORN_DSP_QUALIFIED session={probe.Session} sampleRate={rate} frames={calibration.Length} " +
                    $"rendererFrames={probe.CapturedFrames} channels={probe.Channels} output=unity-audio-renderer-muted");
            }
            finally { if (!qualified) CloseMuted(); }
        }

        private static Probe Prepare()
        {
            float previousVolume = AudioListener.volume;
            AudioListener.volume = 0;
            Runner.Require(AudioListener.volume == 0, "Unity refused to mute its output before starting the recorder");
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

            if (captureWork == null)
                Runner.Require(ApiShared.ForMod(UiAcceptancePlugin.Guid).Ui.TryRegisterBeforeRender("ping-horn-audio-renderer",
                    PumpCapture, out captureWork, out string reason, 900), reason);
            AudioSpeakerMode speakerMode = AudioSettings.GetConfiguration().speakerMode;
            var probe = new Probe { View = view, SourceField = sourceField, Listener = listener,
                Fingerprint = fingerprint, Session = mission.SessionId, MainThread = Thread.CurrentThread.ManagedThreadId,
                PreviousVolume = previousVolume, SpeakerMode = speakerMode, Channels = CaptureChannels(speakerMode) };
            Volatile.Write(ref current, probe);
            var gameObject = new GameObject("UiAcceptance muted PingTest audio");
            gameObject.SetActive(false);
            var source = gameObject.AddComponent<AudioSource>();
            probe.Source = source;
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.loop = true;
            source.ignoreListenerVolume = false;
            source.bypassEffects = false;
            var tap = gameObject.AddComponent<PingHornTap>();
            tap.Initialize(rate);
            probe.Tap = tap;

            var samples = new float[PingHornFingerprint.PilotPeriod * 100];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = PingHornFingerprint.PilotAmplitude * (float)Math.Sin((i % PingHornFingerprint.PilotPeriod) *
                    (2 * Math.PI / PingHornFingerprint.PilotPeriod));
            var pilot = AudioClip.Create("UiAcceptance audio reference", samples.Length, 1, rate, false);
            probe.Pilot = pilot;
            Runner.Require(pilot.SetData(samples, 0), "Unity refused the reference tone");
            source.clip = pilot;
            // Unity returns silence to the physical output while this recorder owns the mix.
            Runner.Require(AudioRenderer.Start(), "Unity refused to start its muted audio recording mode");
            probe.Recording = true;
            sourceField.SetValue(view, source);
            gameObject.SetActive(true);
            AudioListener.volume = CaptureVolume;
            Runner.Require(probe.SafeSource(), "the dedicated source is not safely attached to the Unity recorder");
            captureWork.SetContinuous(true);
            source.Play();
            return probe;
        }

        private static int CaptureChannels(AudioSpeakerMode speakerMode) => speakerMode switch
        {
            AudioSpeakerMode.Mono => 1,
            AudioSpeakerMode.Stereo or AudioSpeakerMode.Prologic => 2,
            AudioSpeakerMode.Quad => 4,
            AudioSpeakerMode.Surround => 5,
            AudioSpeakerMode.Mode5point1 => 6,
            AudioSpeakerMode.Mode7point1 => 8,
            _ => throw new InvalidOperationException("Unsupported Unity capture speaker mode: " + speakerMode)
        };

        private static void PumpCapture()
        {
            var probe = Volatile.Read(ref current);
            if (probe == null || !probe.Recording || probe.CaptureFailure != null) return;
            try
            {
                Runner.Require(probe.SafeSource() && AudioSettings.GetConfiguration().speakerMode == probe.SpeakerMode,
                    "Unity's audio configuration, mission or test source changed during capture");
                int frames = AudioRenderer.GetSampleCountForCaptureFrame();
                using (var buffer = new NativeArray<float>(checked(frames * probe.Channels), Allocator.Temp,
                    NativeArrayOptions.UninitializedMemory))
                    Runner.Require(AudioRenderer.Render(buffer), "Unity AudioRenderer.Render failed");
                probe.CapturedFrames += frames;
            }
            catch (Exception error)
            {
                probe.CaptureFailure = error.Message;
                CloseMuted();
                AcceptLog.Warn("PING_HORN_CAPTURE_CLOSED reason=" + error.Message);
            }
        }

        private static bool FramesReady(Probe probe, long frames)
        {
            Runner.Require(probe.CaptureFailure == null, probe.CaptureFailure);
            return probe.Tap.Written >= frames;
        }

        private static void Open()
        {
            try
            {
                var probe = RequireProbe();
                Runner.Require(!probe.WindowOpen, "a ping horn window is already open");
                probe.Start = probe.Tap.Written;
                probe.Continuity = probe.Tap.Discontinuities;
                probe.WindowOpen = true;
            }
            catch { CloseMuted(); throw; }
        }

        private static IEnumerable<Wait> Expect(Step step)
        {
            bool verified = false;
            try
            {
                var probe = RequireProbe();
                string expected = step.Arg(0);
                Runner.Require(probe.WindowOpen && (expected == "present" || expected == "absent"),
                    "an open horn window and present/absent are required");
                long end = probe.Tap.Written + probe.Tap.Rate * 17L / 10;
                yield return new Until("contiguous PCM beyond the real ping", () => FramesReady(probe, end));
                VerifyWindow(probe, expected, step.Arg(1), end);
                probe.WindowOpen = false;
                verified = true;
            }
            finally { if (!verified) CloseMuted(); }
        }

        private static void VerifyWindow(Probe probe, string expected, string label, long end)
        {
            Runner.Require(probe.SafeSource(), "the Unity recorder lost its qualified source");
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
            AcceptLog.Info(FormattableString.Invariant($"PING_HORN_PCM label={label} expected={expected} frames={pcm.Length} continuous=True stockWaveformScore={score:F4} output=unity-audio-renderer-muted"));
            Runner.Require(expected == "present" ? score >= HornMatch : score < HornAbsent,
                FormattableString.Invariant($"the stock battlehorn waveform did not match {expected}: score={score:F4}"));
        }

        private static Probe RequireProbe()
        {
            var probe = Volatile.Read(ref current);
            Runner.Require(probe != null && probe.Qualified && probe.SafeSource(),
                probe?.CaptureFailure ?? "the muted Unity recorder is unqualified");
            return probe;
        }

        private static void Finish()
        {
            bool restored = false;
            try
            {
                var probe = RequireProbe();
                Runner.Require(!probe.WindowOpen, "the last horn window was not checked");
                probe.Qualified = false;
                captureWork.SetContinuous(false);
                probe.Source.Stop();
                Runner.Require(!probe.Source.isPlaying && ReferenceEquals(probe.SourceField.GetValue(probe.View), probe.Source),
                    "the test source could not be stopped and restored");
                probe.Source.clip = null;
                probe.SourceField.SetValue(probe.View, null);
                UnityEngine.Object.Destroy(probe.Source.gameObject);
                UnityEngine.Object.Destroy(probe.Pilot);
                AudioListener.volume = probe.PreviousVolume;
                Runner.Require(probe.SourceField.GetValue(probe.View) == null && AudioListener.volume == probe.PreviousVolume,
                    "the original audio state could not be restored while Unity's recording output was muted");
                Runner.Require(AudioRenderer.Stop(), "Unity refused to release its muted recording mode");
                probe.Recording = false;
                Volatile.Write(ref current, null);
                restored = true;
                AcceptLog.Info("PING_HORN_CAPTURE_FINISHED audioStateRestored=True");
            }
            finally { if (!restored) CloseMuted(); }
        }

        private static void CloseMuted()
        {
            // On failure retain recorder ownership until process exit. Never reopen the physical output here.
            AudioListener.volume = 0;
            captureWork?.SetContinuous(false);
            var probe = Volatile.Read(ref current);
            if (probe == null) return;
            probe.CaptureFailure ??= "the Unity recorder was closed after an unsuccessful test step";
            probe.Qualified = probe.WindowOpen = false;
            try { if (probe.Source != null) probe.Source.Stop(); }
            catch (Exception error) { AcceptLog.Warn("PING_HORN_SOURCE_STOP_FAILED " + error.Message); }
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
