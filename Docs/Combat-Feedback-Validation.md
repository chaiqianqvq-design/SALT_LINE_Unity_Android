# Combat feedback and aiming correction

Based on verified Mac build 11, a516a3015544841774e1dfb9221d8a38131a76ad.

- Apply weapon_offset inverse-bind skinning to sampled iron-sight anchors. Previously, mesh-space anchors were transformed as unskinned points, reversing the ADS alignment relative to the visible gun. Bake current skinned bounds once per weapon for wall clearance. Ray-test all material primitives to raise each aim line above receiver/rear-notch geometry, not just align anchor positions.
- Rifle/pistol shoot tracks are additive rotations and zero pelvis translation. Keep locomotion on layer 0; apply firing deltas only from spine_1 on additive layer 1.
- Host confirms death once, then sends bounded kill feed, local kill/headshot/chain banner and original English radio announcements. Start/end announcements are host events. No Valve sound recordings are included.
- Stable HUD slots 0–8 retained; slot 9 adds movable/scalable movement joystick. Fire diameter +16%, ADS diameter +25%; all scales up to 220%. Movement capture follows the edited joystick position.
- ADS enters in 111 ms, exits in 100 ms. Reduced ADS weapon kick translation and faster visual recoil recovery; weapon damage and slowed movement speeds unchanged.
- Deployed lobby remains protocol 8, backend and EasyTier unchanged. NGO gameplay ProtocolVersion=9 rejects older gameplay schemas. Both players must install this build; no server redeploy required.

Offline asset geometry test and source/project checks are recorded separately. Actual Unity compilation, final iron-sight visibility, firing pose, touch layout, announcements and multiplayer require runtime validation. Synthetic radio voice is a first pass, not final voice acting.
