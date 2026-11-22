# 架构与数据面边界

```
          ┌───────────────────────────┐
          │ Node coordinator (HTTP)   │
          │ create/list/join/resume   │
          │ room tokens / host IP     │
          │ NO MOVEMENT, NO DAMAGE    │
          └───────────┬───────────────┘
                      │ REST control plane
              ┌───────┴────────┐
              │                │
       Host / Android       Guest / Android
       NGO StartHost        NGO StartClient
       30Hz simulation      input command stream
       damage + ammo        prediction and replay
       15Hz snapshots       105ms remote interpolate
              ╰───────── UDP ─╯
                    direct IP
```

Source: `dist-server/server.mjs` (`src/shared/junction.ts`, `arena.ts`, `weapons.ts`, `protocol.ts`, `physics.ts`, `match.ts` embedded in compiled bundle). Source assets are extracted from runtime.tar.gz nested in the one-click deploy archive.

NOTE: original `socket.io` server computed positions and hits; this new `Coordinator/server.mjs` deliberately does not. UDP NAT relay and production-grade session authorization do not exist. Host migration is not implemented.

Movement is replayed in client by `Movement.Step` operating on the same `PlayerState` and `ArenaSpec` as host; snapshots carry authoritative `ack` and unacknowledged input is reapplied. The collision model intentionally uses original AABB solid geometry, independent of visual GLB colliders. Hit tracing uses simplified host rewind samples, not the original RTT-aware 225ms max implementation.
