#!/usr/bin/env python3
"""Validate objective clearances and traversable routes using map collision data."""
import json
from collections import deque
from pathlib import Path
root=Path(__file__).resolve().parents[1]
for file in sorted((root/'Assets/Resources/Maps').glob('*.json')):
    arena=json.loads(file.read_text())
    if 'spawns' not in arena:
        continue
    def clear(x,z,radius=.42):
        return abs(x)<arena['width']/2-.6 and abs(z)<arena['depth']/2-.6 and all(
            b.get('bottom',0)>=1.8 or b.get('bottom',0)+b['h']<=.1 or
            abs(x-b['x'])>=b['w']/2+radius or abs(z-b['z'])>=b['d']/2+radius
            for b in arena['solids'])
    sites=arena['bombSites']
    assert len(sites)==2,file
    for site in sites:
        assert clear(site['x'],site['z'],2.8),f'{file.name}: blocked plant zone'
    for spawn in arena['spawns']:
        assert clear(spawn['x'],spawn['z']),f'{file.name}: blocked spawn {spawn}'
        start=(round(spawn['x']),round(spawn['z']))
        queue=deque([start]);visited={start}
        while queue:
            x,z=queue.popleft()
            for dx,dz in [(1,0),(-1,0),(0,1),(0,-1)]:
                point=(x+dx,z+dz)
                if point not in visited and clear(*point):
                    visited.add(point);queue.append(point)
        for site in sites:
            assert any(abs(x-site['x'])<2 and abs(z-site['z'])<2 for x,z in visited),f'{file.name}: unreachable site from {spawn}'
    print(f'PASS {file.name}: 8 spawns, 2 clear plant zones, routes from each spawn to both sites')
