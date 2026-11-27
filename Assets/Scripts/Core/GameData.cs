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
        public const byte Jump = 1, Crouch = 2, Sprint = 4, Aim = 8, Fire = 16, Reload = 32;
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
    }
    public static class Arenas
    {
        static readonly string[] MapIds={"junction","tidal","dry-channel"};
        static readonly string[] MapNames={"铸轨街区","潮汐泵厅","风蚀水渠"};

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
    public enum Gun : byte { Carbine = 0, Awm = 1 }
    public struct WeaponSpec
    {
        public readonly int Magazine, Reserve, FireTicks, ReloadTicks, BodyDamage, HeadDamage;
        public readonly float Range, AimFov, Recoil;
        public WeaponSpec(int magazine, int reserve, int fireTicks, int reloadTicks, float range,
            int bodyDamage, int headDamage, float aimFov, float recoil)
        {
            Magazine = magazine; Reserve = reserve; FireTicks = fireTicks; ReloadTicks = reloadTicks;
            Range = range; BodyDamage = bodyDamage; HeadDamage = headDamage; AimFov = aimFov; Recoil = recoil;
        }
    }
    public static class Weapons
    {
        public static readonly WeaponSpec Carbine = new WeaponSpec(40,200,4,45,65,34,62,.75f,.037f);
        public static readonly WeaponSpec Awm = new WeaponSpec(5,35,34,86,120,105,140,.325f,.075f);
        public static WeaponSpec Get(Gun gun) => gun == Gun.Awm ? Awm : Carbine;
    }
}
