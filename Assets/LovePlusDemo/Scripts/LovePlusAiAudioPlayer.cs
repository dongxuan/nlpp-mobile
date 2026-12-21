using System;
using UnityEngine;
using LovePlus.AI;

namespace LovePlus.Demo
{
    // Synthesized speech lip-sync player for the AI Girlfriend Demo only, isolated from original voice tracks.
    public sealed class LovePlusAiAudioPlayer : MonoBehaviour
    {
        private AudioSource source;
        private Action<int> mouth;
        private AudioClip clip;
        private LovePlusAiLipSyncTrack mouthTrack;
        private bool driveMouth = true;
        public bool IsPlaying => source != null && source.isPlaying;
        public void Initialize(AudioSource template, Action<int> applyMouth)
        {
            mouth = applyMouth;
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 0;
            source.outputAudioMixerGroup = template.outputAudioMixerGroup;
            source.volume = template.volume; source.mute = template.mute;
        }
        public void Play(LovePlusAiSpeechAudio audio, string spokenTextJa = null, bool enableMouth = true)
        {
            Stop();
            var samples = audio.Samples;
            clip = AudioClip.Create("AI synthesized speech", samples.Length / audio.Channels, audio.Channels, audio.SampleRate, false);
            clip.SetData(samples, 0);
            driveMouth = enableMouth;
            mouthTrack = new LovePlusAiLipSyncTrack(audio, spokenTextJa);
            source.clip = clip; source.Play();
        }
        private void LateUpdate()
        {
            // An inactive AI player must not keep writing a closed mouth after the original owner resumes.
            if (mouthTrack == null || !driveMouth) return;
            mouth?.Invoke(IsPlaying && !source.mute && source.volume > .001f ? mouthTrack.MouthAt(source.timeSamples) : 0);
        }
        public void Stop()
        {
            if (source != null) { source.Stop(); source.clip = null; }
            var ownedMouth = mouthTrack != null; mouthTrack = null;
            if (ownedMouth) mouth?.Invoke(0);
            if (clip != null) { if (Application.isPlaying) Destroy(clip); else DestroyImmediate(clip); clip = null; }
        }
        private void OnDisable() => Stop();
    }
}
