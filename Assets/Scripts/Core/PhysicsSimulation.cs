using System;
using UnityEngine;
using Unity.Netcode;

namespace SaltLine
{
    // This uses the same X/Z axes, movement speeds, jump/gravity and AABB collision order as the web game.
    // It intentionally does NOT use PhysX for network movement, so the input replay is repeatable.
    public struct PlayerInput : INetworkSerializable
    {
        public int sequence;
        public float strafe, forward, yaw, pitch;
        public byte flags, equip; // equip=0 no change, 1 carbine, 2 AWM
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref sequence); s.SerializeValue(ref strafe); s.SerializeValue(ref forward);
            s.SerializeValue(ref yaw); s.SerializeValue(ref pitch); s.SerializeValue(ref flags);
            s.SerializeValue(ref equip);
        }
        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        public bool IsValid() => sequence > 0 && Mathf.Abs(strafe) <= 1f && Mathf.Abs(forward) <= 1f &&
            Mathf.Abs(yaw) <= Mathf.PI + .001f && Mathf.Abs(pitch) <= 1.5f && flags <= 63 && equip <= 2 &&
            Finite(strafe) && Finite(forward) && Finite(yaw) && Finite(pitch);
    }

    public struct PlayerState : INetworkSerializable
    {
        public Vector3 pos;
        public float vy, yaw, pitch;
        public bool grounded, crouch, connected;
        public byte hp, weapon;
        public ushort kills, deaths, ammoCarbine, ammoAwm, reserveCarbine, reserveAwm;
        public int reloadUntil, equipUntil, nextCarbineShot, nextAwmShot, respawnAt, tick, ack;
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref pos); s.SerializeValue(ref vy); s.SerializeValue(ref yaw);
            s.SerializeValue(ref pitch); s.SerializeValue(ref grounded); s.SerializeValue(ref crouch);
            s.SerializeValue(ref connected); s.SerializeValue(ref hp); s.SerializeValue(ref weapon);
            s.SerializeValue(ref kills); s.SerializeValue(ref deaths);
            s.SerializeValue(ref ammoCarbine); s.SerializeValue(ref ammoAwm);
            s.SerializeValue(ref reserveCarbine); s.SerializeValue(ref reserveAwm);
            s.SerializeValue(ref reloadUntil); s.SerializeValue(ref equipUntil);
            s.SerializeValue(ref nextCarbineShot); s.SerializeValue(ref nextAwmShot);
            s.SerializeValue(ref respawnAt); s.SerializeValue(ref tick); s.SerializeValue(ref ack);
        }
        public static PlayerState Spawn(SpawnPoint sp)
        {
            return new PlayerState { pos = new Vector3(sp.x,sp.y,sp.z),yaw=sp.yaw,
                grounded=true,connected=true,hp=100,ammoCarbine=40,ammoAwm=5,reserveCarbine=200,
                reserveAwm=35,weapon=0 };
        }
        public int Ammo => weapon == 1 ? ammoAwm : ammoCarbine;
        public int Reserve => weapon == 1 ? reserveAwm : reserveCarbine;
    }

    public static class Movement
    {
        public static void Step(ref PlayerState body, PlayerInput input, ArenaSpec arena)
        {
            const float dt = 1f / Rulebook.TickRate;
            body.yaw = input.yaw;
            body.pitch = input.pitch;
            body.crouch = (input.flags & Rulebook.Crouch) != 0;
            bool sprint = (input.flags & Rulebook.Sprint) != 0 && input.forward > .25f &&
                (input.flags & (Rulebook.Aim | Rulebook.Fire | Rulebook.Crouch)) == 0;
            float speed = body.crouch ? 2.4f : (input.flags & Rulebook.Aim) != 0 ? 2.9f : sprint ? 7.2f : 4.8f;
            float length = Mathf.Max(1f, Mathf.Sqrt(input.strafe * input.strafe + input.forward * input.forward));
            float sn = Mathf.Sin(input.yaw), cs = Mathf.Cos(input.yaw);
            float dx = (cs * input.strafe + sn * input.forward) * speed * dt / length;
            float dz = (-sn * input.strafe + cs * input.forward) * speed * dt / length;
            if (body.grounded && !body.crouch && (input.flags & Rulebook.Jump) != 0)
            { body.vy = 6.55f; body.grounded = false; }
            if (!body.grounded) body.vy -= 17.2f * dt;
            float y = Mathf.Max(0, body.pos.y + body.vy * dt);
            float foot = Mathf.Max(body.pos.y, y);
            if (!SolidAt(arena, body.pos.x + dx,body.pos.z,foot,Rulebook.PlayerRadius)) body.pos.x += dx;
            if (!SolidAt(arena, body.pos.x,body.pos.z + dz,foot,Rulebook.PlayerRadius)) body.pos.z += dz;
            float floor = 0f;
            foreach (ArenaBlock block in arena.solids)
                if (body.pos.y >= block.h - .002f && block.Overlaps(body.pos.x,body.pos.z,Rulebook.PlayerRadius * .7f))
                    floor = Mathf.Max(floor, block.h);
            body.pos.y = Mathf.Max(y, floor);
            body.grounded = body.pos.y <= floor + .002f && body.vy <= 0;
            if (body.grounded) body.vy = 0f;
        }
        private static bool SolidAt(ArenaSpec a,float x,float z,float foot,float pad)
        {
            foreach (ArenaBlock b in a.solids)
                if (foot < b.h - .002f && b.Overlaps(x,z,pad)) return true;
            return false;
        }
        public static Vector3 Forward(float yaw,float pitch)
        {
            float h = Mathf.Cos(pitch);
            return new Vector3(Mathf.Sin(yaw) * h,-Mathf.Sin(pitch),Mathf.Cos(yaw) * h);
        }
        public static float RayAabb(Vector3 origin,Vector3 dir,Vector3 min,Vector3 max,float range)
        {
            float near=0, far=range;
            for(int i=0;i<3;i++)
            {
                float d=dir[i];
                if(Mathf.Abs(d)<1e-8f) { if(origin[i]<min[i] || origin[i]>max[i]) return float.PositiveInfinity; continue; }
                float t1=(min[i]-origin[i])/d,t2=(max[i]-origin[i])/d;
                near=Mathf.Max(near,Mathf.Min(t1,t2));
                far=Mathf.Min(far,Mathf.Max(t1,t2));
                if(far<near) return float.PositiveInfinity;
            }
            return near;
        }
        public static float WorldRay(ArenaSpec a,Vector3 from,Vector3 dir,float range)
        {
            if(dir.y<0) range=Mathf.Min(range,Mathf.Clamp(-from.y/dir.y,0,range));
            foreach(ArenaBlock b in a.solids) range=Mathf.Min(range,RayAabb(from,dir,
                new Vector3(b.x-b.w/2,0,b.z-b.d/2),new Vector3(b.x+b.w/2,b.h,b.z+b.d/2),range));
            foreach(ArenaBlock b in a.overhead) range=Mathf.Min(range,RayAabb(from,dir,
                new Vector3(b.x-b.w/2,b.bottom,b.z-b.d/2),new Vector3(b.x+b.w/2,b.h,b.z+b.d/2),range));
            return range;
        }
    }
}
