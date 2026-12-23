using System;
using System.Threading;
using UnityEngine;

namespace InGameTestFramework
{
    public sealed class PingHornTap : MonoBehaviour
    {
        private float[] ring;
        private int rate;
        private long written, writingThrough, discontinuities;
        private long previousEnd = -1;

        internal int Rate => rate;
        internal long Written => Volatile.Read(ref written);
        internal long Discontinuities => Volatile.Read(ref discontinuities);

        internal void Initialize(int sampleRate)
        {
            rate = sampleRate;
            Volatile.Write(ref ring, new float[checked(sampleRate * 30)]);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            try
            {
                float[] target = Volatile.Read(ref ring);
                if (target == null) return;
                if (channels <= 0 || data.Length == 0 || data.Length % channels != 0)
                {
                    Interlocked.Increment(ref discontinuities);
                    return;
                }
                int frames = data.Length / channels;
                long dspFrame = (long)Math.Round(AudioSettings.dspTime * rate);
                if (previousEnd != -1 && Math.Abs(dspFrame - previousEnd) > 1)
                    Interlocked.Increment(ref discontinuities);
                previousEnd = dspFrame + frames;
                long start = written;
                Volatile.Write(ref writingThrough, start + frames);
                int slot = (int)(start % target.Length);
                for (int i = 0; i < data.Length; i += channels)
                {
                    target[slot++] = data[i];
                    if (slot == target.Length) slot = 0;
                }
                Volatile.Write(ref written, start + frames);
            }
            catch { Interlocked.Increment(ref discontinuities); }
            finally { Array.Clear(data, 0, data.Length); }
        }

        internal float[] Read(long start, long end, long expectedDiscontinuities)
        {
            float[] source = Volatile.Read(ref ring);
            Runner.Require(end >= start && end <= Written && start >= Volatile.Read(ref writingThrough) - source.Length &&
                Discontinuities == expectedDiscontinuities, "the muted PCM window lost contiguous DSP frames");
            var result = new float[(int)(end - start)];
            int index = (int)(start % source.Length);
            int tail = Math.Min(result.Length, source.Length - index);
            Array.Copy(source, index, result, 0, tail);
            Array.Copy(source, 0, result, tail, result.Length - tail);
            Runner.Require(start >= Volatile.Read(ref writingThrough) - source.Length && Discontinuities == expectedDiscontinuities,
                "the muted PCM window changed during analysis");
            return result;
        }
    }

    internal sealed class PingHornFingerprint
    {
        // The reference tone repeats after this many exact output samples. Differencing by a period removes it from the horn match.
        internal const int PilotPeriod = 48;
        internal const float PilotAmplitude = 0.016f;
        private const int Stride = 4, CoarseSamples = 24;
        private static readonly double[] PilotSin = PilotBasis(Math.Sin), PilotCos = PilotBasis(Math.Cos);
        private readonly float[] waveform;
        private readonly int[] coarse;
        private readonly double referenceEnergy, coarseEnergy;

        internal PingHornFingerprint(AudioClip original, int rate)
        {
            int count = Math.Min(original.samples, original.frequency);
            Runner.Require(count >= original.frequency * 0.8 && original.channels > 0, "the stock battlehorn has too little PCM");
            var source = new float[count * original.channels];
            Runner.Require(original.GetData(source, 0), "the stock battlehorn PCM is unavailable");
            var resampled = new float[(int)((count - 1L) * rate / original.frequency)];
            for (int i = 0; i < resampled.Length; i++)
            {
                double frame = (double)i * original.frequency / rate;
                int input = (int)frame * original.channels;
                resampled[i] = source[input] + (source[input + original.channels] - source[input]) * (float)(frame % 1);
            }

            waveform = new float[rate / (4 * Stride)];
            int offset = PilotPeriod;
            for (int start = PilotPeriod; start + waveform.Length * Stride < resampled.Length; start += rate / 32)
            {
                double energy = 0;
                for (int i = 0; i < waveform.Length; i++)
                {
                    float difference = resampled[start + i * Stride] - resampled[start + i * Stride - PilotPeriod];
                    energy += difference * difference;
                }
                if (energy > referenceEnergy) { referenceEnergy = energy; offset = start; }
            }
            Runner.Require(referenceEnergy > 0.0001, "the stock battlehorn has no distinguishable waveform");
            for (int i = 0; i < waveform.Length; i++) waveform[i] = resampled[offset + i * Stride] - resampled[offset + i * Stride - PilotPeriod];

            coarse = new int[CoarseSamples];
            for (int sample = 0; sample < coarse.Length; sample++)
            {
                int index = sample * waveform.Length / coarse.Length;
                for (int i = index + 1; i < (sample + 1) * waveform.Length / coarse.Length; i++)
                    if (Math.Abs(waveform[i]) > Math.Abs(waveform[index])) index = i;
                coarse[sample] = index;
                coarseEnergy += waveform[index] * waveform[index];
            }
        }

        internal double Match(float[] pcm)
        {
            double best = 0;
            for (int start = PilotPeriod; start + waveform.Length * Stride < pcm.Length; start++)
            {
                double dot = 0, energy = 0;
                foreach (int i in coarse)
                {
                    int at = start + i * Stride;
                    float sample = pcm[at] - pcm[at - PilotPeriod];
                    dot += sample * waveform[i];
                    energy += sample * sample;
                }
                if (dot <= 0 || energy < 0.000001 || dot * dot < 0.65 * 0.65 * energy * coarseEnergy) continue;
                dot = 0;
                energy = 0;
                for (int i = 0; i < waveform.Length; i++)
                {
                    int at = start + i * Stride;
                    float sample = pcm[at] - pcm[at - PilotPeriod];
                    dot += sample * waveform[i];
                    energy += sample * sample;
                }
                best = Math.Max(best, dot / Math.Sqrt(energy * referenceEnergy));
                if (best >= 0.99) break;
            }
            return best;
        }

        internal static bool HasPilot(float[] pcm, int start, int count)
        {
            double sine = 0, cosine = 0;
            for (int i = 0; i < count; i++)
            {
                int phase = i % PilotPeriod;
                sine += pcm[start + i] * PilotSin[phase];
                cosine += pcm[start + i] * PilotCos[phase];
            }
            return 2 * Math.Sqrt(sine * sine + cosine * cosine) / count >= PilotAmplitude / 8;
        }

        private static double[] PilotBasis(Func<double, double> wave)
        {
            var result = new double[PilotPeriod];
            for (int i = 0; i < PilotPeriod; i++) result[i] = wave(i * (2 * Math.PI / PilotPeriod));
            return result;
        }

        internal static double Residual(float[] pcm, int start, int length)
        {
            double energy = 0;
            for (int i = start + PilotPeriod; i < start + length; i++)
            {
                double difference = pcm[i] - pcm[i - PilotPeriod];
                energy += difference * difference;
            }
            return Math.Sqrt(energy / (length - PilotPeriod));
        }
    }
}
