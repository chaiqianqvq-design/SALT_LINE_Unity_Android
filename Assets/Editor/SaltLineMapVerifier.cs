#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using SaltLine;

public static class SaltLineMapVerifier
{
    [MenuItem("SALT LINE/3. Verify source map and weapon data")]
    public static void Verify()
    {
        ArenaSpec a=Arenas.Load(0),b=Arenas.Load(1);
        if(a.solids.Length!=28 || b.solids.Length!=41)throw new System.Exception("Source geometry mismatch");
        if(a.spawns.Length!=8 || b.spawns.Length!=8)throw new System.Exception("Source spawn mismatch");
        if(Weapons.Carbine.Magazine!=40||Weapons.Awm.Magazine!=5||Weapons.Awm.HeadDamage!=140)
            throw new System.Exception("Weapon config mismatch");
        for(int i=0;i<2;i++)
        {
            var ar=Arenas.Load(i);
            foreach(var sp in ar.spawns)
            {
                var s=PlayerState.Spawn(sp);
                for(int tick=1;tick<=Rulebook.TickRate;tick++)
                    Movement.Step(ref s,new PlayerInput{sequence=tick,yaw=sp.yaw},ar);
                if(Vector3.Distance(s.pos,new Vector3(sp.x,sp.y,sp.z))>.01f)
                    throw new System.Exception("Idle spawn drift: "+ar.id);
            }
        }
        Debug.Log("SALT LINE static map tests passed: 2 arenas, 69 solids, 16 spawns, 2 weapons.");
    }
}
#endif
