using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    // Events originate only from the host-confirmed death RPC, never from predicted shots.
    public sealed class CombatFeedback : MonoBehaviour
    {
        public struct FeedEntry {public string Killer,Victim;public byte Weapon;public bool Headshot,Local;public float Until;}
        static CombatFeedback instance;
        static readonly List<FeedEntry> feed=new List<FeedEntry>(5);
        public static IReadOnlyList<FeedEntry> Feed=>feed;
        public static string Banner {get;private set;}
        public static float BannerUntil {get;private set;}
        AudioSource announcer;
        readonly Dictionary<string,AudioClip> clips=new Dictionary<string,AudioClip>();
        float nextVoice;

        static CombatFeedback Ensure()
        {
            if(instance==null)instance=new GameObject("Combat Feedback").AddComponent<CombatFeedback>();
            return instance;
        }
        void Awake()
        {
            announcer=gameObject.AddComponent<AudioSource>();
            announcer.playOnAwake=false;announcer.spatialBlend=0f;announcer.priority=24;
            foreach(string name in new[]{"eliminated","headshot","double","chain","start","end"})
                clips[name]=Resources.Load<AudioClip>("Audio/Announcer/"+name);
        }
        void Update()
        {
            feed.RemoveAll(entry=>Time.unscaledTime>=entry.Until);
            announcer.volume=GameSettings.EffectsVolume*.72f;
        }
        public static void Record(string killer,string victim,byte weapon,bool headshot,bool local,int chain)
        {
            var audio=Ensure();
            if(feed.Count==5)feed.RemoveAt(0);
            feed.Add(new FeedEntry {Killer=killer,Victim=victim,Weapon=weapon,Headshot=headshot,
                Local=local,Until=Time.unscaledTime+5.5f});
            if(!local)return;
            Banner=chain>=3?$"连续击杀 ×{chain}":chain==2?"双杀":headshot?"爆头击杀":"确认击杀";
            BannerUntil=Time.unscaledTime+1.6f;
            audio.Speak(chain>=3?"chain":chain==2?"double":headshot?"headshot":"eliminated",chain>1);
        }
        public static void Round(bool start)
        {
            var audio=Ensure();
            if(start){feed.Clear();Banner=null;BannerUntil=0f;}
            audio.Speak(start?"start":"end",true);
        }
        void Speak(string cue,bool important)
        {
            if(GameSettings.EffectsVolume<=0 || (!important && Time.unscaledTime<nextVoice))return;
            if(!clips.TryGetValue(cue,out var clip) || clip==null)return;
            announcer.Stop();announcer.clip=clip;
            announcer.volume=GameSettings.EffectsVolume*.72f;
            announcer.Play();nextVoice=Time.unscaledTime+.65f;
        }
        void OnDestroy()
        {
            if(instance==this){instance=null;feed.Clear();Banner=null;BannerUntil=0;}
        }
    }
}
