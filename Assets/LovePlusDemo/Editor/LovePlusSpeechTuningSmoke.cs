using System;
using LovePlus.AI;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusSpeechTuningSmoke
    {
        public static void Run()
        {
            const int rate = 24000;
            const int channels = 2;
            const int frequency = 220;
            var samples = new float[rate * channels];
            for (var frame = 0; frame < rate; frame++)
            {
                var sample = (float)(0.65 * Math.Sin(2 * Math.PI * frequency * frame / rate));
                samples[frame * channels] = sample;
                samples[frame * channels + 1] = -0.5f * sample;
            }

            var audio = new LovePlusAiSpeechAudio(samples, rate, channels);
            Need(ReferenceEquals(audio, LovePlusSpeechTuning.Apply(audio, 1, 0)), "Default tuning should return the original audio.");
            CheckTuning(audio, 0.85f, 0, frequency);
            CheckTuning(audio, 1, 2, frequency);
            CheckTuning(audio, 1.15f, -2, frequency);

            const int minRate = 8000;
            var silence = new LovePlusAiSpeechAudio(new float[minRate * 60], minRate);
            var bounded = LovePlusSpeechTuning.Apply(silence, 0.85f, 0);
            Need(bounded.Samples.Length == silence.Samples.Length, "Slowing long audio must keep the 60-second limit.");
            var shortAudio = new LovePlusAiSpeechAudio(new[] { 0.2f });
            Need(LovePlusSpeechTuning.Apply(shortAudio, 1.15f, 2).Samples.Length == 1, "Single-frame input must remain playable.");
        }

        private static void CheckTuning(LovePlusAiSpeechAudio audio, float speed, float semitones, int frequency)
        {
            var output = LovePlusSpeechTuning.Apply(audio, speed, semitones);
            Need(output.SampleRate == audio.SampleRate && output.Channels == audio.Channels, "Playback format changed.");
            Need(Math.Abs(output.Duration - audio.Duration / speed) <= 1d / audio.SampleRate, "Unexpected tuned duration.");
            var margin = output.SampleRate / 10;
            var first = margin;
            var end = output.Samples.Length / output.Channels - margin;
            var crossings = 0;
            for (var frame = first; frame < end; frame++)
            {
                var sample = output.Samples[frame * output.Channels];
                var previous = output.Samples[(frame - 1) * output.Channels];
                if (previous < 0 && sample >= 0) crossings++;
                Need(Math.Abs(sample * 0.5f + output.Samples[frame * output.Channels + 1]) < 1e-6f,
                    "Stereo channels lost alignment.");
            }

            var heardFrequency = crossings * (double)output.SampleRate / (end - first);
            var expectedFrequency = frequency * Math.Pow(2, semitones / 12.0);
            Need(Math.Abs(heardFrequency - expectedFrequency) < 4, "Tuning changed pitch by an unexpected amount.");
        }

        private static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
