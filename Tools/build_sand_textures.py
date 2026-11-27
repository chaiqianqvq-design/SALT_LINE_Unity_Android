#!/usr/bin/env python3
"""Build a tileable, physically paired diffuse, relief, and normal set for dry sand."""
from pathlib import Path

import numpy as np
from PIL import Image

SIZE = 2048
METRES_PER_TILE = 3.4
OUTPUT = Path(__file__).resolve().parents[1] / "Assets" / "Resources" / "Textures"
rng = np.random.default_rng(63814)
coords = np.arange(SIZE, dtype=np.float32) / SIZE


def noise(frequency):
    grid = rng.normal(0, 1, (frequency, frequency)).astype(np.float32)
    samples = coords * frequency
    cells = samples.astype(np.int32)
    weight = samples - cells
    weight = weight * weight * (3 - 2 * weight)
    next_cells = (cells + 1) % frequency
    rows = grid[:, cells] * (1 - weight) + grid[:, next_cells] * weight
    return rows[cells, :] * (1 - weight[:, None]) + rows[next_cells, :] * weight[:, None]


def byte_image(path, pixels):
    Image.fromarray(np.rint(np.clip(pixels, 0, 255)).astype(np.uint8)).save(
        OUTPUT / path, compress_level=5
    )


def main():
    broad = noise(5) * .55 + noise(13) * .28
    warp = noise(6) * .38 + noise(17) * .19
    phase = 2 * np.pi * (coords[None, :] * 3 + coords[:, None] * 25 + warp)
    ridge = .5 + .5 * np.sin(phase)
    grains = rng.normal(0, 1, (SIZE, SIZE)).astype(np.float32)
    small = noise(320) * .77 + grains * .36
    flecks = rng.random((SIZE, SIZE), dtype=np.float32)
    contrast = broad * 8 + (ridge - .5) * 5 + small * 5.1
    contrast += np.where(flecks > .989, 13, np.where(flecks < .016, -17, 0))
    diffuse = np.stack([181 + contrast, 154 + .93 * contrast, 112 + .8 * contrast], axis=-1)

    height = .0028 * ridge**2 + .0009 * np.clip(small, -2, 2) + .0018 * broad
    spacing = METRES_PER_TILE / SIZE
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) / (2 * spacing)
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) / (2 * spacing)
    normals = np.stack([-dx, dy, np.ones_like(height)], axis=-1)
    normals /= np.linalg.norm(normals, axis=-1, keepdims=True)
    byte_image("sand-base.png", diffuse)
    byte_image("sand-normal.png", (normals + 1) * 127.5)
    byte_image("sand-height.png", 127 + height * 15800)


if __name__ == "__main__":
    main()
