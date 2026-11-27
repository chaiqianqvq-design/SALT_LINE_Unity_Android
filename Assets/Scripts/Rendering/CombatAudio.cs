using System;
using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    // Original procedural sound bank. All samples are synthesized once and played through a bounded pool.
    public sealed class CombatAudio : MonoBehaviour
    {
        public enum Cue { Shot, Swing, Equip, Reload, Step }
        const int SampleRate=24000;
        static CombatAudio instance;
        readonly Dictionary<int,AudioClip> clips=new Dictionary<int,AudioClip>();
        readonly AudioSource[] voices=new AudioSource[20];
        readonly AudioLowPassFilter[] filters=new AudioLowPassFilter[20];
        AudioSource music,ambience;
        int next, map=-1;

        public static void Play(Cue cue,Vector3 position,bool local,int variant=0)
        {
            Ensure().PlayVoice(cue,position,local,variant);
        }

        public static void SetScene(int arena,bool inMatch)
        {
            Ensure().UpdateLoops(arena,inMatch);
        }

        static CombatAudio Ensure()
        {
            if(instance==null) instance=new GameObject("SaltLine Audio").AddComponent<CombatAudio>();
            return instance;
        }

        void Awake()
        {
            for(int i=0;i<voices.Length;i++)
            {
                var emitter=new GameObject("Voice "+i);
                emitter.transform.SetParent(transform,false);
                voices[i]=emitter.AddComponent<AudioSource>();
                voices[i].playOnAwake=false;
                voices[i].rolloffMode=AudioRolloffMode.Logarithmic;
                voices[i].minDistance=2.5f;
                voices[i].maxDistance=60f;
                voices[i].dopplerLevel=0;
                filters[i]=emitter.AddComponent<AudioLowPassFilter>();
                filters[i].enabled=false;
            }
            music=LoopSource("Menu Music",BuildLoop(-1));
            ambience=LoopSource("Environment",null);
        }

        AudioSource LoopSource(string label,AudioClip clip)
        {
            GameObject emitter=new GameObject(label);
            emitter.transform.SetParent(transform,false);
            var audio=emitter.AddComponent<AudioSource>();
            audio.playOnAwake=false;
            audio.loop=true;
            audio.clip=clip;
            return audio;
        }

        void UpdateLoops(int arena,bool inMatch)
        {
            music.volume=GameSettings.MusicVolume*.31f;
            ambience.volume=GameSettings.EffectsVolume*.25f;
            if(inMatch==music.isPlaying)
            {
                if(inMatch)music.Stop();
                else music.Play();
            }
            if(!inMatch)
            {
                if(ambience.isPlaying)ambience.Stop();
                return;
            }
            if(arena!=map || ambience.clip==null)
            {
                if(ambience.clip!=null) Destroy(ambience.clip);
                map=arena;
                ambience.clip=BuildLoop(arena);
            }
            if(!ambience.isPlaying)ambience.Play();
        }

        void PlayVoice(Cue cue,Vector3 position,bool local,int variant)
        {
            if(GameSettings.EffectsVolume<=0) return;
            Camera camera=Camera.main;
            if(camera==null)
            {
                var listeners=FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
                if(listeners.Length!=0)camera=listeners[0].GetComponent<Camera>();
            }
            Vector3 offset=camera==null?Vector3.zero:position-camera.transform.position;
            if(!local && offset.sqrMagnitude>65f*65f)return;
            int index=next;
            for(int i=0;i<voices.Length;i++)
            {
                int candidate=(next+i)%voices.Length;
                if(!voices[candidate].isPlaying){index=candidate;break;}
            }
            next=(index+1)%voices.Length;
            AudioSource voice=voices[index];
            voice.Stop();
            voice.transform.position=position;
            voice.spatialBlend=local?0f:1f;
            voice.pitch=1f+(cue==Cue.Shot?.008f:.035f)*((index%5)-2);
            voice.priority=local?32:96;
            bool occluded=false;
            var world=WorldFactory.Instance;
            if(!local && camera!=null && world!=null && world.Arena!=null && offset.sqrMagnitude>.01f)
            {
                float distance=offset.magnitude;
                occluded=Movement.WorldRay(world.Arena,camera.transform.position,offset/distance,distance)<distance-.15f;
            }
            filters[index].enabled=occluded;
            filters[index].cutoffFrequency=1600f;
            float gain=cue==Cue.Shot?.62f:cue==Cue.Step?.27f:.35f;
            voice.volume=gain*GameSettings.EffectsVolume*(occluded?.42f:1f);
            int key=(int)cue*32+Mathf.Clamp(variant,0,31);
            if(!clips.TryGetValue(key,out AudioClip clip))
            {
                clip=BuildCue(cue,variant);
                clips.Add(key,clip);
            }
            voice.clip=clip;
            voice.Play();
        }

        static AudioClip BuildCue(Cue cue,int variant)
        {
            if(cue==Cue.Shot)return BuildShot(variant);
            if(cue==Cue.Equip)return BuildEquip(Weapons.Get(variant).Kind);
            float length=cue==Cue.Step?.21f:.28f;
            var pcm=new float[Mathf.CeilToInt(SampleRate*length)];
            var random=new System.Random(711+(int)cue*23+variant);
            float low=0,previous=0;
            for(int i=0;i<pcm.Length;i++)
            {
                float t=i/(float)SampleRate;
                float n=(float)random.NextDouble()*2f-1f;
                low+=(n-low)*.045f;
                float bright=n-previous;
                previous=n;
                float value;
                switch(cue)
                {
                    case Cue.Swing:
                        value=low*Mathf.Sin(Mathf.PI*Mathf.Clamp01(t/.22f))*.58f;
                        break;
                    case Cue.Step:
                        float grit=variant==2?.56f:.22f;
                        value=(low*.88f+bright*grit)*Mathf.Exp(-t*(variant==2?17f:31f));
                        break;
                    default:
                        float contact=variant==2?420f:1370f;
                        float click=bright*.34f*Mathf.Exp(-t*68f);
                        float ring=Mathf.Sin(2f*Mathf.PI*contact*t)*Mathf.Exp(-t*(variant==1?27f:51f))*.32f;
                        float latch=t>.084f && cue==Cue.Reload?low*.42f*Mathf.Exp(-(t-.084f)*53f):0f;
                        value=click+ring+latch;
                        break;
                }
                float window=Mathf.Min(1f,Mathf.Min(i/15f,(pcm.Length-1-i)/240f));
                pcm[i]=Mathf.Clamp(value,-.8f,.8f)*window;
            }
            return CreateClip(cue+" "+variant,pcm);
        }

        static AudioClip BuildEquip(WeaponClass kind)
        {
            float weight=kind==WeaponClass.Sniper?1.15f:kind==WeaponClass.Rifle?1f:.77f;
            int length=Mathf.CeilToInt(SampleRate*.24f*weight);
            var pcm=new float[length];
            var noise=new System.Random(500+(int)kind);
            float cloth=0f;
            for(int i=0;i<length;i++)
            {
                float t=i/(float)SampleRate;
                cloth+=((float)noise.NextDouble()*2f-1f-cloth)*.055f;
                float lift=Mathf.Sin(Mathf.PI*Mathf.Clamp01(t/(.16f*weight)));
                float settle=t-.095f*weight;
                float thump=settle>0f?Mathf.Sin(2*Mathf.PI*105f*settle)*
                    Mathf.Clamp01(settle*250f)*Mathf.Exp(-settle*42f):0f;
                pcm[i]=cloth*lift*.83f+thump*.30f*weight;
            }
            return CreateClip("Equip "+kind,pcm);
        }

        static AudioClip BuildShot(int variant)
        {
            var profile=variant switch
            {
                // AK: dry crack and a short mechanical rattle.
                0=>(length:.40f,pitch:114f,edge:.43f,body:.46f,tail:.23f,bodyDecay:38f,tailDecay:14f,metal:.16f),
                // Suppressed M4: rounded burst with a short action click.
                1=>(length:.26f,pitch:183f,edge:.19f,body:.26f,tail:.09f,bodyDecay:64f,tailDecay:28f,metal:.22f),
                // AWP: low report and a longer, darker reflection tail.
                2=>(length:.76f,pitch:66f,edge:.52f,body:.58f,tail:.42f,bodyDecay:20f,tailDecay:7.2f,metal:.05f),
                // Pistol: sharp leading edge and a hollow midrange slap.
                _=>(length:.36f,pitch:154f,edge:.57f,body:.37f,tail:.17f,bodyDecay:45f,tailDecay:17f,metal:.12f)
            };
            var pcm=new float[Mathf.CeilToInt(SampleRate*profile.length)];
            var random=new System.Random(1201+variant);
            float bass=0f,mid=0f,previous=0f;
            for(int i=0;i<pcm.Length;i++)
            {
                float time=i/(float)SampleRate;
                float noise=(float)random.NextDouble()*2f-1f;
                mid+=(noise-mid)*.15f;
                bass+=(noise-bass)*.031f;
                float crack=(noise-previous)*profile.edge*Mathf.Exp(-time*(variant==1?320f:210f));
                previous=noise;
                float phase=2f*Mathf.PI*(profile.pitch*time+2.5f*(1f-Mathf.Exp(-time*32f)));
                float body=(Mathf.Sin(phase)*.48f+mid*.90f+bass*.70f)*
                    profile.body*Mathf.Exp(-time*profile.bodyDecay);
                float echoTime=Mathf.Max(0f,time-(variant==2?.048f:.026f));
                float tail=(mid*.72f+bass*1.3f)*profile.tail*
                    Mathf.Clamp01(echoTime*90f)*Mathf.Exp(-echoTime*profile.tailDecay);
                float clickTime=Mathf.Max(0f,time-(variant==1?.038f:.055f));
                float action=(noise*.55f+Mathf.Sin(2f*Mathf.PI*1430f*clickTime)*.45f)*
                    profile.metal*Mathf.Clamp01(clickTime*900f)*Mathf.Exp(-clickTime*120f);
                float window=Mathf.Min(1f,Mathf.Min(i/12f,(pcm.Length-1-i)/240f));
                pcm[i]=Mathf.Clamp(crack+body+tail+action,-.88f,.88f)*window;
            }
            return CreateClip("Shot "+variant,pcm);
        }

        static AudioClip BuildLoop(int arena)
        {
            const int length=8;
            var pcm=new float[SampleRate*length];
            var rng=new System.Random(377+arena);
            float low=0;
            for(int i=0;i<pcm.Length;i++)
            {
                float t=i/(float)SampleRate;
                float envelope=Mathf.Min(1f,Mathf.Min(t,length-t)*3f);
                low+=((float)rng.NextDouble()*2f-1f-low)*.012f;
                if(arena==-1)
                {
                    float pump=.55f+.45f*Mathf.Sin(2*Mathf.PI*.25f*t);
                    pcm[i]=(Mathf.Sin(2*Mathf.PI*55f*t)*.14f+
                        Mathf.Sin(2*Mathf.PI*82.5f*t)*.054f*pump+Mathf.Sin(2*Mathf.PI*110f*t)*.035f*pump)*envelope;
                }
                else if(arena==1)
                    pcm[i]=(low*.31f+Mathf.Sin(2f*Mathf.PI*57f*t)*.13f)*envelope;
                else
                    pcm[i]=low*(.5f+.24f*Mathf.Sin(2f*Mathf.PI*.375f*t))*envelope;
            }
            return CreateClip(arena==-1?"SaltLine Menu":"SaltLine Ambience",pcm);
        }

        static AudioClip CreateClip(string label,float[] pcm)
        {
            AudioClip clip=AudioClip.Create(label,pcm.Length,1,SampleRate,false);
            clip.SetData(pcm,0);
            return clip;
        }

        void OnDestroy()
        {
            foreach(var clip in clips.Values) Destroy(clip);
            if(music!=null && music.clip!=null)Destroy(music.clip);
            if(ambience!=null && ambience.clip!=null)Destroy(ambience.clip);
            if(instance==this)instance=null;
        }
    }
}
