using System;
using UnityEngine;
using Unity.Netcode;

namespace SaltLine
{
    // Both the host and predicted clients use the same swept map collision and fixed tick.
    public struct PlayerInput : INetworkSerializable
    {
        public int sequence;
        public float strafe, forward, yaw, pitch;
        public byte flags, equip; // equip=0 keeps the current item; other values are catalog index + 1.
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref sequence); s.SerializeValue(ref strafe); s.SerializeValue(ref forward);
            s.SerializeValue(ref yaw); s.SerializeValue(ref pitch); s.SerializeValue(ref flags);
            s.SerializeValue(ref equip);
        }
        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        public bool IsValid() => sequence > 0 && Mathf.Abs(strafe) <= 1f && Mathf.Abs(forward) <= 1f &&
            Mathf.Abs(yaw) <= Mathf.PI + .001f && Mathf.Abs(pitch) <= 1.5f && flags <= 127 && equip <= Weapons.Count &&
            Finite(strafe) && Finite(forward) && Finite(yaw) && Finite(pitch);
    }

    public struct AmmoState : INetworkSerializable
    {
        public ushort Loaded, Reserve;
        public AmmoState(int weapon)
        {
            var spec=Weapons.Get(weapon);
            Loaded=(ushort)spec.Magazine;
            Reserve=(ushort)spec.Reserve;
        }
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Loaded);
            serializer.SerializeValue(ref Reserve);
        }
    }

    public struct PlayerState : INetworkSerializable
    {
        public Vector3 pos;
        public float vy, yaw, pitch;
        public bool grounded, crouch, connected;
        public byte hp, weapon, primary;
        public ushort kills, deaths;
                internal AmmoState primaryAmmo, pistol;
        public int reloadUntil, equipUntil, nextAttack, respawnAt, tick, ack;
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref pos); s.SerializeValue(ref vy); s.SerializeValue(ref yaw);
            s.SerializeValue(ref pitch); s.SerializeValue(ref grounded); s.SerializeValue(ref crouch);
            s.SerializeValue(ref connected); s.SerializeValue(ref hp); s.SerializeValue(ref weapon);
            s.SerializeValue(ref primary);
            s.SerializeValue(ref kills); s.SerializeValue(ref deaths);
            primaryAmmo.NetworkSerialize(s); pistol.NetworkSerialize(s);
            s.SerializeValue(ref reloadUntil); s.SerializeValue(ref equipUntil);
            s.SerializeValue(ref nextAttack); s.SerializeValue(ref respawnAt);
            s.SerializeValue(ref tick); s.SerializeValue(ref ack);
        }

        public static PlayerState Spawn(SpawnPoint sp,byte primary)
        {
            if(!Weapons.IsPrimary(primary))primary=0;
            return new PlayerState { pos=new Vector3(sp.x,sp.y,sp.z),yaw=sp.yaw,
                grounded=true,connected=true,hp=100,weapon=primary,primary=primary,
                primaryAmmo=new AmmoState(primary),pistol=new AmmoState(Weapons.FirstPistol) };
        }

        public AmmoState CurrentAmmo() => weapon==primary?primaryAmmo:
            weapon==Weapons.FirstPistol?pistol:default;

        public void SetCurrentAmmo(AmmoState value)
        {
            if(weapon==primary)primaryAmmo=value;
            else if(weapon==Weapons.FirstPistol)pistol=value;
        }

        public int Ammo => CurrentAmmo().Loaded;
        public int Reserve => CurrentAmmo().Reserve;
    }

    public static class Movement
    {
        const float ContactSkin=.002f;
        const float StandingHeight=1.76f;
        const float CrouchedHeight=1.27f;
        const float Gravity=17.2f;
        const float JumpSpeed=6.55f;

        public static void Step(ref PlayerState body, PlayerInput input, ArenaSpec arena)
        {
            const float dt=1f/Rulebook.TickRate;
            body.yaw=input.yaw;
            body.pitch=input.pitch;
            bool wantsCrouch=(input.flags&Rulebook.Crouch)!=0;
            body.crouch=wantsCrouch||(body.crouch&&!CanStand(arena,body.pos));
            float height=body.crouch?CrouchedHeight:StandingHeight;

            WeaponClass held=Weapons.Get(body.weapon).Kind;
            bool aiming=held!=WeaponClass.Knife && (input.flags&Rulebook.Aim)!=0;
            bool sprint=(input.flags&Rulebook.Sprint)!=0 && input.forward>.25f && !aiming &&
                (input.flags&Rulebook.Fire)==0 && !body.crouch;
            float mobility=held==WeaponClass.Sniper?.88f:held==WeaponClass.Knife?1.05f:
                held==WeaponClass.Pistol?1.02f:1f;
            float speed=(body.crouch?2.25f:aiming?2.60f:sprint?6.10f:4.25f)*mobility;
            float length=Mathf.Max(1f,Mathf.Sqrt(input.strafe*input.strafe+input.forward*input.forward));
            float sn=Mathf.Sin(input.yaw),cs=Mathf.Cos(input.yaw);
            float dx=(cs*input.strafe+sn*input.forward)*speed*dt/length;
            float dz=(-sn*input.strafe+cs*input.forward)*speed*dt/length;

            if(body.grounded && !body.crouch && (input.flags&Rulebook.Jump)!=0)
            {
                body.vy=JumpSpeed;
                body.grounded=false;
            }
            float oldY=body.pos.y;
            if(!body.grounded)body.vy-=Gravity*dt;
            if(body.vy>0f)
            {
                float rise=body.vy*dt;
                ClampRise(arena.solids,false,body.pos,height,ref rise);
                ClampRise(arena.overhead,true,body.pos,height,ref rise);
                body.pos.y+=rise;
                if(rise<body.vy*dt)body.vy=0f;
            }

            // Sweep each horizontal component so contact stops at the wall and leaves the
            // tangential component free. The source boxes stay shared by both simulations.
            body.pos.x+=SweepAxis(arena,body.pos,height,dx,true);
            body.pos.z+=SweepAxis(arena,body.pos,height,dz,false);

            if(body.vy>0f)
            {
                body.grounded=false;
                return;
            }
            float floor=0f;
            FindFloor(arena.solids,body.pos,oldY,ref floor);
            FindFloor(arena.overhead,body.pos,oldY,ref floor);
            float desiredY=body.pos.y+body.vy*dt;
            if(body.grounded && floor<body.pos.y-ContactSkin)
            {
                body.vy=-Gravity*dt;
                desiredY=body.pos.y+body.vy*dt;
            }
            body.pos.y=Mathf.Max(desiredY,floor);
            body.grounded=body.pos.y<=floor+ContactSkin;
            if(body.grounded)
            {
                body.pos.y=floor;
                body.vy=0f;
            }
        }

        static bool CanStand(ArenaSpec arena,Vector3 feet)
        {
            return !OverlapsBody(arena.solids,false,feet,StandingHeight)
                && !OverlapsBody(arena.overhead,true,feet,StandingHeight);
        }

        static bool OverlapsBody(ArenaBlock[] blocks,bool overhead,Vector3 feet,float height)
        {
            foreach(var block in blocks)
                if(feet.y<block.h-ContactSkin && feet.y+height>(overhead?block.bottom:0f)+ContactSkin &&
                   block.Overlaps(feet.x,feet.z,Rulebook.PlayerRadius-ContactSkin))
                    return true;
            return false;
        }

        static void ClampRise(ArenaBlock[] blocks,bool overhead,Vector3 feet,float height,ref float rise)
        {
            float head=feet.y+height;
            foreach(var block in blocks)
            {
                float underside=overhead?block.bottom:0f;
                if(underside<head-ContactSkin || !block.Overlaps(feet.x,feet.z,Rulebook.PlayerRadius-ContactSkin))
                    continue;
                rise=Mathf.Min(rise,Mathf.Max(0f,underside-ContactSkin-head));
            }
        }

        static void FindFloor(ArenaBlock[] blocks,Vector3 feet,float previousY,ref float floor)
        {
            foreach(var block in blocks)
                if(previousY>=block.h-ContactSkin &&
                   block.Overlaps(feet.x,feet.z,Rulebook.PlayerRadius*.7f))
                    floor=Mathf.Max(floor,block.h);
        }

        static float SweepAxis(ArenaSpec arena,Vector3 feet,float height,float delta,bool xAxis)
        {
            if(Mathf.Abs(delta)<.000001f)return 0f;
            float distance=Mathf.Abs(delta);
            float direction=Mathf.Sign(delta);
            ClampAxis(arena.solids,false,feet,height,xAxis,direction,ref distance);
            ClampAxis(arena.overhead,true,feet,height,xAxis,direction,ref distance);
            return distance*direction;
        }

        static void ClampAxis(ArenaBlock[] blocks,bool overhead,Vector3 feet,float height,
            bool xAxis,float direction,ref float distance)
        {
            float axis=xAxis?feet.x:feet.z;
            float tangent=xAxis?feet.z:feet.x;
            float pad=Rulebook.PlayerRadius-ContactSkin;
            foreach(var block in blocks)
            {
                float underside=overhead?block.bottom:0f;
                if(feet.y>=block.h-ContactSkin || feet.y+height<=underside+ContactSkin)continue;
                float tangentCenter=xAxis?block.z:block.x;
                float tangentHalf=(xAxis?block.d:block.w)*.5f+pad;
                if(Mathf.Abs(tangent-tangentCenter)>=tangentHalf)continue;
                float center=xAxis?block.x:block.z;
                float half=(xAxis?block.w:block.d)*.5f+pad;
                float along=(center-axis)*direction;
                // Moving away is allowed if a spawn or correction is slightly inside the margin.
                if(along<0f)continue;
                distance=Mathf.Min(distance,Mathf.Max(0f,along-half));
            }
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
