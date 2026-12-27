using System;
using LovePlus.AI;

namespace LovePlus.Demo
{
    public static class LovePlusSpeechTuning
    {
        public static LovePlusAiSpeechAudio Apply(LovePlusAiSpeechAudio audio, float speed, float semitones)
        {
            if (audio == null) throw new ArgumentNullException(nameof(audio));
            if (float.IsNaN(speed) || speed < 0.85f || speed > 1.15f) throw new ArgumentOutOfRangeException(nameof(speed));
            if (float.IsNaN(semitones) || semitones < -2f || semitones > 2f) throw new ArgumentOutOfRangeException(nameof(semitones));
            if (speed == 1f && semitones == 0f) return audio;

            var channels = audio.Channels;
            var samples = audio.Samples;
            var inputFrames = samples.Length / channels;
            var outputFrames = Math.Max(1, Math.Min(audio.SampleRate * 60, (int)Math.Round(inputFrames / (double)speed)));
            var output = new float[outputFrames * channels];
            var pitch = Math.Pow(2, semitones / 12.0);
            var overlap = Math.Max(1, Math.Min(audio.SampleRate * 16 / 1000, outputFrames / 2));
            var search = audio.SampleRate * 8 / 1000;
            var candidateStep = Math.Max(1, audio.SampleRate / 12000);
            var comparisonStep = Math.Max(1, audio.SampleRate / 6000);

            // Each window is resampled at the requested pitch. Advance its source position
            // at the requested speed, and align the overlaps to preserve waveform phase.
            for (var start = 0; start < outputFrames; start += overlap)
            {
                var count = Math.Min(overlap * 2, outputFrames - start);
                var maxSourceStart = Math.Max(0, (int)Math.Floor(inputFrames - 1 - (count - 1) * pitch));
                var nominal = Math.Min(maxSourceStart, (int)Math.Round(start * (double)speed));
                var sourceStart = start == 0 ? 0 : FindAlignedStart(samples, output, channels, inputFrames,
                    start, nominal, Math.Min(overlap, count), pitch, search, maxSourceStart, candidateStep, comparisonStep);

                for (var frame = 0; frame < count; frame++)
                {
                    var position = sourceStart + frame * pitch;
                    var first = Math.Min((int)position, inputFrames - 1);
                    var second = Math.Min(first + 1, inputFrames - 1);
                    var fraction = (float)(position - (int)position);
                    var blend = start > 0 && frame < overlap ? (frame + 1f) / (overlap + 1f) : 1f;
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var sample = Interpolate(samples, channels, first, second, channel, fraction);
                        var target = (start + frame) * channels + channel;
                        output[target] = output[target] * (1f - blend) + sample * blend;
                    }
                }

                if (start + count == outputFrames) break;
            }

            return new LovePlusAiSpeechAudio(output, audio.SampleRate, channels);
        }

        private static int FindAlignedStart(float[] samples, float[] output, int channels, int inputFrames,
            int start, int nominal, int overlap, double pitch, int search, int maxSourceStart,
            int candidateStep, int comparisonStep)
        {
            var best = nominal;
            var bestScore = double.NegativeInfinity;
            var firstOffset = -Math.Min(search, nominal) / candidateStep * candidateStep;
            var lastOffset = Math.Min(search, maxSourceStart - nominal);
            for (var offset = firstOffset; offset <= lastOffset; offset += candidateStep)
            {
                double dot = 0, sourceEnergy = 0;
                for (var frame = 0; frame < overlap; frame += comparisonStep)
                {
                    var position = nominal + offset + frame * pitch;
                    var first = Math.Min((int)position, inputFrames - 1);
                    var second = Math.Min(first + 1, inputFrames - 1);
                    var fraction = (float)(position - (int)position);
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var sample = Interpolate(samples, channels, first, second, channel, fraction);
                        dot += sample * output[(start + frame) * channels + channel];
                        sourceEnergy += sample * sample;
                    }
                }

                // Target energy is constant over candidates. A slight preference for the
                // nominal position avoids drifting on silence and repeating waveforms.
                var score = dot / Math.Sqrt(sourceEnergy + 1e-12);
                score -= Math.Abs(offset) * 1e-5;
                if (score > bestScore)
                {
                    best = nominal + offset;
                    bestScore = score;
                }
            }
            return best;
        }

        private static float Interpolate(float[] samples, int channels, int first, int second, int channel, float fraction) =>
            samples[first * channels + channel] * (1f - fraction) + samples[second * channels + channel] * fraction;
    }
}
