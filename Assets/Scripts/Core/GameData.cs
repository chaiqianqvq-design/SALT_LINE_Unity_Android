using System;
using UnityEngine;

namespace SaltLine
{
    // Values transcribed from salt-line v0.13.1 dist-server/server.mjs.
    public static class Rulebook
    {
        public const int TickRate = 30;
        public const int SnapshotStride = 2;
        public const float ViewDelay = .105f;
        public const float RewindWindow = .225f;
        public const int MatchTicks = 7200; // 4 min at 30 Hz
        public const int WinningKills = 12;
        public const int MaxPlayers = 8;
        public const int GraceSeconds = 45;
        public const float PlayerRadius = .29f;
        public const byte Jump = 1, Crouch = 2, Sprint = 4, Aim = 8, Fire = 16, Reload = 32, Trigger = 64;
        public static float EyeHeight(bool crouch) => crouch ? 1.12f : 1.62f;
    }

    [Serializable] public struct ArenaBlock
    {
        public float x,z,w,d,h,bottom;
        public string style;
        public bool Overlaps(float px, float pz, float radius = 0f) =>
            Mathf.Abs(px - x) < w * .5f + radius && Mathf.Abs(pz - z) < d * .5f + radius;
    }
    [Serializable] public struct SpawnPoint { public float x,y,z,yaw; }
    [Serializable] public class ArenaSpec
    {
        public string id, displayName;
        public float width, depth;
        public ArenaBlock[] solids, overhead;
        public SpawnPoint[] spawns;
        public Vector3[] bombSites;
    }
    public static class Arenas
    {
        static readonly string[] MapIds={"junction","tidal","dry-channel","relay-yard"};
        static readonly string[] MapNames={"铸轨街区","潮汐泵厅","风蚀水渠","双站货场"};

        public static int Count => MapIds.Length;
        public static string Id(int index) => MapIds[Mathf.Clamp(index,0,MapIds.Length-1)];
        public static string Name(int index) => MapNames[Mathf.Clamp(index,0,MapNames.Length-1)];
        public static int IndexOf(string id) => Array.IndexOf(MapIds,id);

        public static ArenaSpec Load(int index)
        {
            TextAsset map = Resources.Load<TextAsset>("Maps/" + Id(index));
            if (map == null) throw new InvalidOperationException("Missing map Resources/Maps");
            ArenaSpec arena = JsonUtility.FromJson<ArenaSpec>(map.text);
            if (arena.spawns == null || arena.spawns.Length != 8 || arena.solids == null)
                throw new InvalidOperationException("Corrupt arena data: " + arena.id);
            return arena;
        }
    }
    public enum WeaponClass : byte { Rifle, Sniper, Pistol, Knife }

    public readonly struct WeaponSpec
    {
        public readonly string Name, Model;
        public readonly WeaponClass Kind;
        public readonly int Magazine, Reserve, FireTicks, ReloadTicks, BodyDamage, HeadDamage;
        public readonly float Range, AimFov, Kick, Lift;
        public readonly int AimTicks, ContactTicks;
        public readonly float Mobility, Bloom, SweepDegrees;
        public float CycleSeconds => FireTicks/(float)Rulebook.TickRate;
        public bool Melee => Kind==WeaponClass.Knife;
        public bool Automatic => Kind==WeaponClass.Rifle;
        public WeaponSpec(string name,string model,WeaponClass kind,int magazine,int reserve,
            int fireTicks,int reloadTicks,int bodyDamage,int headDamage,float range,float aimFov,float kick,float lift,
            int aimTicks,float mobility,float bloom,int contactTicks=0,float sweepDegrees=0f)
        {
            AimTicks=aimTicks; Mobility=mobility; Bloom=bloom; ContactTicks=contactTicks; SweepDegrees=sweepDegrees;
            Name=name; Model=model; Kind=kind;
            Magazine=magazine; Reserve=reserve; FireTicks=fireTicks; ReloadTicks=reloadTicks;
            BodyDamage=bodyDamage; HeadDamage=headDamage; Range=range; AimFov=aimFov; Kick=kick; Lift=lift;
        }
    }

    public static class Weapons
    {
        // Gameplay tuning: values use SaltLine's HP and simulation ticks.
        static readonly WeaponSpec[] Catalog=
        {
            new WeaponSpec("AK-47","ak47-vulcan",WeaponClass.Rifle,30,90,4,70,37,100,78f,58f,.068f,1.95f,7,.97f,.46f),
            new WeaponSpec("M4A1-S","m4a1-printstream",WeaponClass.Rifle,20,80,3,63,31,88,77f,61f,.042f,1.15f,6,1f,.31f),
            new WeaponSpec("AWP","awp-dragon-lore",WeaponClass.Sniper,5,20,38,99,105,140,130f,24f,.114f,4.1f,11,.84f,.72f),
            new WeaponSpec("沙漠之鹰","deagle-printstream",WeaponClass.Pistol,7,35,8,56,51,110,58f,65f,.080f,2.65f,4,1.05f,.58f),
            new WeaponSpec("蝴蝶刀","butterfly",WeaponClass.Knife,0,0,15,0,34,34,1.52f,76f,0f,0f,1,1.09f,0f,4,23f),
            new WeaponSpec("蓝宝石爪刀","karambit-sapphire",WeaponClass.Knife,0,0,12,0,29,29,1.40f,76f,0f,0f,1,1.12f,0f,3,32f),
            new WeaponSpec("M9 刺刀","m9",WeaponClass.Knife,0,0,19,0,43,43,1.70f,76f,0f,0f,1,1.06f,0f,5,10f),
        };

        public const byte FirstKnife=4;
        public const byte FirstPistol=3;
        public static int Count => Catalog.Length;
        public static WeaponSpec Get(int id) => Catalog[id>=0&&id<Catalog.Length?id:0];
        public static bool IsPrimary(int weapon) => weapon>=0 && weapon<FirstPistol;
        public static byte SlotWeapon(int slot,byte primary) =>
            slot==0?primary:slot==1?FirstPistol:FirstKnife;
        public static bool CanEquip(byte primary,int weapon) =>
            (NetworkRound.Instance==null || NetworkRound.Instance.AllowsWeapon(weapon)) &&
            (weapon==primary || weapon==FirstPistol || weapon>=FirstKnife && weapon<Count);
    }
}
