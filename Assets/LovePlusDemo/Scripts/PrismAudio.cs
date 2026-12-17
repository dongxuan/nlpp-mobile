using System;
using System.IO;
using System.Collections.Generic;
using LovePlus.Content;
using UnityEngine;

namespace LovePlus.Demo.Experiments
{
    // Audio in the optional player-built supplement is mono Vorbis or legacy PCM16, 22050 Hz.
    internal sealed class PrismAudio : IDisposable
    {
        const int Rate=22050;
        readonly AudioSource music,effects,left,right;
        readonly Dictionary<string,AudioClip> clips=new Dictionary<string,AudioClip>();
        readonly string path;
        int loopStart;
        string track;
        bool available;
        static readonly string[] Voices={"MANAKA","RINKO","NENE","SHALON","MIMI","NYAMI","DEXY","RUKIA","HIKARI","SHIORI","PASTEL"};
        static readonly string[] StageTracks={"BGM2_023","BGM2_024","BGM2_025","BGM2_026","BGM2_029","BGM2_029","BGM2_028","BGM_MG1_003","BGM_MG1_004","BGM2_030","BGM_MG1_002"};

        static AudioSource Source(GameObject host,float volume,float pan)
        {
            var s=host.AddComponent<AudioSource>();
            s.playOnAwake=false;
            s.volume=volume;
            s.panStereo=pan;
            return s;
        }

        internal PrismAudio(GameObject host,string file,Vector3 volume)
        {
            path=file;
            music=Source(host,volume.x*.65f,0);
            effects=Source(host,volume.y,0);
            left=Source(host,volume.z,-.37f);
            right=Source(host,volume.z,.37f);
        }

        readonly Dictionary<string,string> sequences=new Dictionary<string,string>();
        string portable;

        void IndexAudio()
        {
            sequences.Clear();
            var root=LovePlusResources.ActiveRomDirectoryPath;
            portable=string.IsNullOrEmpty(root)?null:Path.Combine(root,"audio/portable");
            if(portable==null) return;
            foreach(var bank in new[]{"LP2_CTR","LP2_CTR_MG1_PUZZLE"})
            {
                var dir=Path.Combine(portable,"sequences",bank);
                if(!Directory.Exists(dir)) continue;
                foreach(var file in Directory.EnumerateFiles(dir,"*_layer00*.ogg"))
                {
                    var name=Path.GetFileName(file);
                    int start=name.IndexOf('_')+1,end=name.IndexOf("_layer00",StringComparison.Ordinal);
                    if(start>0 && end>start)
                        sequences[name.Substring(start,end-start)]=Path.Combine(dir,name.Substring(0,end)+"_layer00");
                }
            }
        }

        AudioClip ReadClip(string id,out int loop)
        {
            loop=-1;
            if(portable!=null)
            {
                string stem;
                if(id.StartsWith("STRM_",StringComparison.Ordinal)) stem=Path.Combine(portable,"streams",id);
                else sequences.TryGetValue(id,out stem);
                if(stem!=null)
                {
                    if(File.Exists(stem+".ogg"))
                        return LovePlusVorbisDecoder.Decode(File.ReadAllBytes(stem+".ogg"),id);
                    if(File.Exists(stem+".loop.ogg"))
                    {
                        var body=LovePlusVorbisDecoder.DecodeToPcm(File.ReadAllBytes(stem+".loop.ogg"));
                        loop=0;
                        if(!File.Exists(stem+".intro.ogg")) return LovePlusVorbisDecoder.CreateClip(id,body);
                        var intro=LovePlusVorbisDecoder.DecodeToPcm(File.ReadAllBytes(stem+".intro.ogg"));
                        if(intro.Channels!=body.Channels || intro.SampleRate!=body.SampleRate)
                            throw new InvalidDataException("Inconsistent BGM segments");
                        loop=intro.Frames;
                        var joined=AudioClip.Create(id,intro.Frames+body.Frames,body.Channels,body.SampleRate,false);
                        if(joined.SetData(intro.Samples,0) && joined.SetData(body.Samples,loop)) return joined;
                        UnityEngine.Object.Destroy(joined);
                        throw new InvalidDataException("Cannot assemble BGM");
                    }
                }
            }
            if(!File.Exists(path)) return null;
            using var pack=new LovePlusResources.Supplement(path);
            var clip=Decode(pack,id);
            var marker=pack.LoadBytes("Audio/"+id+".loop");
            if(marker!=null && int.TryParse(System.Text.Encoding.ASCII.GetString(marker),out int sample))
                loop=sample;
            return clip;
        }

        AudioClip Decode(LovePlusResources.Supplement pack,string id)
        {
            var ogg=pack.LoadBytes("Audio/"+id+".ogg");
            if(ogg!=null)
            {
                var pcm=LovePlusVorbisDecoder.DecodeToPcm(ogg);
                if(pcm.Channels!=1 || pcm.SampleRate!=Rate)
                    throw new System.IO.InvalidDataException("Unexpected duel audio format");
                return LovePlusVorbisDecoder.CreateClip(id,pcm);
            }
            var data=pack.LoadBytes("Audio/"+id+".pcm");
            if(data==null || data.Length%2!=0 || data.Length<2) return null;
            var samples=new float[data.Length/2];
            for(int i=0;i<samples.Length;i++)
                samples[i]=unchecked((short)(data[2*i]|data[2*i+1]<<8))/32768f;
            var clip=AudioClip.Create(id,samples.Length,1,Rate,false);
            if(clip.SetData(samples,0)) return clip;
            UnityEngine.Object.Destroy(clip);
            return null;
        }

        internal void Reload()
        {
            Clear();
            try { IndexAudio(); }
            catch(IOException ex) { Debug.LogWarning(ex.Message); }
            foreach(int n in new[]{1,2,3,5,6,8,9,10,11,12,13,15,16,21,22,23})
            {
                string id="SAR_SE_PZL"+n.ToString("D2");
                try
                {
                    var clip=ReadClip(id,out _);
                    if(clip) clips[id]=clip;
                }
                catch(Exception ex) { Debug.LogWarning(id+" "+ex.Message); }
            }
            available=clips.Count>0;
        }

        internal void Cue(int number)
        {
            if(available && effects.volume>0 && clips.TryGetValue("SAR_SE_PZL"+number.ToString("D2"),out var clip))
                effects.PlayOneShot(clip);
        }

        internal void Voice(bool mine,int character,int number)
        {
            var source=mine?left:right;
            if(source.volume<=0) return;
            string id="STRM_VX_"+(mine?"P1_":"P2_")+Voices[character]+"_"+number.ToString("D2");
            if(!clips.TryGetValue(id,out var clip))
            {
                try { clip=ReadClip(id,out _); }
                catch(Exception ex) { Debug.LogWarning(ex.Message); }
                clips[id]=clip;
            }
            if(clip) { source.clip=clip; source.Play(); }
        }

        internal void Stage(int opponent) => Music(StageTracks[opponent]);

        internal void Music(string name)
        {
            if(track==name) return;
            track=name;
            music.Stop();
            var old=music.clip;
            music.clip=null;
            if(old) UnityEngine.Object.Destroy(old);
            if(name==null || music.volume<=0) return;
            try
            {
                var clip=ReadClip(name,out loopStart);
                if(!clip) return;
                music.clip=clip;
                music.loop=loopStart>=0 && loopStart<clip.samples;
                lastSample=0;
                music.Play();
            }
            catch(Exception ex) { Debug.LogWarning(ex.Message); }
        }

        int lastSample;
        internal void Update()
        {
            if(!music.loop || !music.isPlaying || loopStart==0) return;
            int now=music.timeSamples;
            if(now<lastSample && now+loopStart<music.clip.samples) music.timeSamples=now+loopStart;
            lastSample=music.timeSamples;
        }

        internal void Pause(bool paused)
        {
            foreach(var s in new[]{music,effects,left,right})
                if(paused) s.Pause(); else s.UnPause();
        }

        void Clear()
        {
            available=false;
            Music(null);
            left.Stop(); right.Stop(); effects.Stop();
            left.clip=right.clip=null;
            foreach(var clip in clips.Values) if(clip) UnityEngine.Object.Destroy(clip);
            clips.Clear();
        }

        public void Dispose() => Clear();
    }
}
