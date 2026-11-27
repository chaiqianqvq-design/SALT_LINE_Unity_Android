#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using SaltLine;
using UnityEditor;
using UnityEngine;

public static class SaltLineMapVerifier
{
    [MenuItem("SALT LINE/3. Verify source map and weapon data")]
    public static void Verify()
    {
        var solidCounts = new Dictionary<string, int> {
            { "junction", 28 }, { "tidal", 41 }, { "dry-channel", 27 }
        };
        if (Arenas.Count != solidCounts.Count)
            throw new InvalidOperationException("Source arena count mismatch");
        VerifyLoadout();
        for (int i = 0; i < Arenas.Count; i++)
        {
            ArenaSpec arena = Arenas.Load(i);
            if (!solidCounts.TryGetValue(arena.id, out int solids) ||
                arena.solids.Length != solids || arena.spawns.Length != 8)
                throw new InvalidOperationException("Source geometry or spawn count mismatch: " + arena.id);
            for (int spawnIndex = 0; spawnIndex < arena.spawns.Length; spawnIndex++)
            {
                SpawnPoint spawn = arena.spawns[spawnIndex];
                var state = PlayerState.Spawn(spawn, Weapons.DefaultRifle(spawnIndex % 2 == 0));
                for (int tick = 1; tick <= Rulebook.TickRate; tick++)
                    Movement.Step(ref state, new PlayerInput { sequence = tick, yaw = spawn.yaw }, arena);
                if (Vector3.Distance(state.pos, new Vector3(spawn.x, spawn.y, spawn.z)) > .01f)
                    throw new InvalidOperationException("Idle spawn drift: " + arena.id);
            }
        }
        Debug.Log($"SALT LINE data checks passed: {Arenas.Count} arenas and {Weapons.Count} weapons.");
    }

    static void VerifyLoadout()
    {
        if (Weapons.Count != 7)
            throw new InvalidOperationException("Equipment count mismatch");
        var models = new HashSet<string>(StringComparer.Ordinal);
        for (byte i = 0; i < Weapons.Count; i++)
        {
            WeaponSpec item = Weapons.Get(i);
            if (string.IsNullOrEmpty(item.Model) || !models.Add(item.Model))
                throw new InvalidOperationException("Invalid or duplicate equipment model: " + item.Name);
            var state = PlayerState.Spawn(default, i);
            if (state.weapon != i || state.Ammo != item.Magazine || state.Reserve != item.Reserve)
                throw new InvalidOperationException("Spawn inventory mismatch: " + item.Name);
        }
    }
}
#endif
