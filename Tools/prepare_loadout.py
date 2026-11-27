#!/usr/bin/env python3
"""Prepare the supplied GLBs for SaltLine's Unity importer. Original ZIP stays intact."""
import json
import struct
import sys
from pathlib import Path
from zipfile import ZipFile

MODELS = ("ct-sas", "t-phoenix", "ak47-vulcan", "awp-dragon-lore", "m4a1-printstream",
          "deagle-printstream", "butterfly", "karambit-sapphire", "m9")
ACTORS = ("ct-sas", "t-phoenix")
ACTOR_ACTIONS = {"idle", "crouchIdle", "crouchMove", "run_n", "run_e", "run_s", "run_w",
                 "shoot", "reload", "jump"}


def decode(data):
    magic, version, file_size, length, kind = struct.unpack_from("<4s4I", data)
    if (magic, version, file_size, kind) != (b"glTF", 2, len(data), 0x4E4F534A):
        raise ValueError("Invalid GLB header")
    bin_length, bin_kind = struct.unpack_from("<II", data, 20 + length)
    if bin_kind != 0x004E4942 or 28 + length + bin_length != len(data):
        raise ValueError("Invalid GLB binary payload")
    doc = json.loads(data[20:20 + length])
    if len(doc["buffers"]) != 1 or "uri" in doc["buffers"][0]:
        raise ValueError("Expected an embedded GLB buffer")
    return doc, bytearray(data[28 + length:])


def encode(doc, payload):
    doc["buffers"][0]["byteLength"] = len(payload)
    data = json.dumps(doc, separators=(",", ":"), ensure_ascii=True).encode()
    data += b" " * (-len(data) % 4)
    return (struct.pack("<4s4I", b"glTF", 2, 28 + len(data) + len(payload), len(data), 0x4E4F534A)
            + data + struct.pack("<II", len(payload), 0x004E4942) + payload)


def retarget(model, model_bytes, motion, motion_bytes, select, allowed):
    targets = {node["name"]: i for i, node in enumerate(model["nodes"])}
    cache = {}
    clips = []
    for original in motion["animations"]:
        if not select(original["name"]):
            continue
        clip = {"name": original["name"].replace("/", "_"), "samplers": [], "channels": []}
        for channel in original["channels"]:
            target = channel["target"]
            bone = motion["nodes"][target["node"]]["name"]
            path = target["path"]
            if bone not in targets or not allowed(bone, path):
                continue
            index = len(clip["samplers"])
            sampler = original["samplers"][channel["sampler"]].copy()
            for direction in ("input", "output"):
                key = sampler[direction]
                if key not in cache:
                    accessor = motion["accessors"][key].copy()
                    view = motion["bufferViews"][accessor["bufferView"]].copy()
                    if "sparse" in accessor or view["buffer"] != 0:
                        raise ValueError("Unexpected animation buffer layout")
                    offset = view.get("byteOffset", 0)
                    model_bytes.extend(b"\0" * (-len(model_bytes) % 4))
                    view["byteOffset"] = len(model_bytes)
                    model_bytes.extend(motion_bytes[offset:offset + view["byteLength"]])
                    accessor["bufferView"] = len(model["bufferViews"])
                    model["bufferViews"].append(view)
                    cache[key] = len(model["accessors"])
                    model["accessors"].append(accessor)
                sampler[direction] = cache[key]
            clip["samplers"].append(sampler)
            clip["channels"].append({"sampler": index, "target": {"node": targets[bone], "path": path}})
        if clip["channels"]:
            clips.append(clip)
    model["animations"] = clips
    model_bytes.extend(b"\0" * (-len(model_bytes) % 4))
    return len(clips)


def main():
    output = Path(__file__).resolve().parents[1] / "Assets/Resources/Models/Loadout"
    output.mkdir(parents=True, exist_ok=True)
    with ZipFile(sys.argv[1]) as archive:
        motion, timestamps = decode(archive.read("animations.glb"))
        blade, blade_bytes = decode(archive.read("butterfly-animations.glb"))
        for name in MODELS:
            source = archive.read(name + ".glb")
            model, binary = decode(source)
            if name in ACTORS:
                count = retarget(model, binary, motion, timestamps,
                    lambda clip: clip.split("/")[0] in {"rifle", "pistol", "knife"}
                        and clip.split("/")[-1] in ACTOR_ACTIONS,
                    lambda bone, path: path == "rotation" or (bone == "pelvis" and path == "translation"))
                if count != 29:
                    raise ValueError(f"{name}: expected 29 remapped clips, got {count}")
                source = encode(model, binary)
            elif name == "butterfly":
                count = retarget(model, binary, blade, blade_bytes, lambda clip: True,
                    lambda bone, path: bone in {"front", "rear", "blade", "lock"} and path == "rotation")
                if count != 6:
                    raise ValueError(f"{name}: expected six hinge clips, got {count}")
                source = encode(model, binary)
            (output / (name + ".glb")).write_bytes(source)
            print(f"{name}: {len(model.get('animations', []))} embedded clips")


if __name__ == "__main__":
    main()
