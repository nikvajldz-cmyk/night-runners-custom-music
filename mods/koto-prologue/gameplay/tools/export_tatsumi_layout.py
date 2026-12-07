"""Read Tatsumi's authored parking and NPC anchors from local Prologue 1.139 data."""

import argparse
import hashlib
import json
import struct
import zipfile
from functools import lru_cache
from pathlib import Path

import UnityPy


ROOT = 'NIGHT-RUNNERS PROLOGUE PATREON_Data'
MANAGER = 25778


def asset(data):
    return next(iter(UnityPy.load(data).files.values()))


def multiply(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz)


def rotate(vector, rotation):
    x, y, z, w = rotation
    vx, vy, vz = vector
    dx, dy, dz = 2 * (y * vz - z * vy), 2 * (z * vx - x * vz), 2 * (x * vy - y * vx)
    return (vx + w * dx + y * dz - z * dy, vy + w * dy + z * dx - x * dz, vz + w * dz + x * dy - y * dx)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path, help='User-provided Prologue ZIP or its original *_Data folder.')
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    if args.source.is_dir():
        manager_bytes = (args.source / 'globalgamemanagers.assets').read_bytes()
        scene_bytes = (args.source / 'level1').read_bytes()
    else:
        with zipfile.ZipFile(args.source) as archive:
            manager_bytes = archive.read(f'{ROOT}/globalgamemanagers.assets')
            scene_bytes = archive.read(f'{ROOT}/level1')
    write_tatsumi_layout(manager_bytes, scene_bytes, args.output)


def write_tatsumi_layout(manager_bytes, scene_bytes, output):
    managers = asset(manager_bytes)
    scene = asset(scene_bytes)
    scripts = {obj.path_id: obj.read_typetree()['m_ClassName'] for obj in managers.objects.values() if obj.type.name == 'MonoScript'}
    transforms = {}
    owners = {}
    for obj in scene.objects.values():
        if obj.type.name != 'Transform':
            continue
        fields = obj.read_typetree()
        game_object = fields['m_GameObject']['m_PathID']
        transforms[obj.path_id] = fields
        owners[game_object] = obj.path_id

    @lru_cache(maxsize=None)
    def pose(objid):
        fields = transforms[objid]
        location = tuple(fields['m_LocalPosition'][axis] for axis in 'xyz')
        rotation = tuple(fields['m_LocalRotation'][axis] for axis in 'xyzw')
        scale = tuple(fields['m_LocalScale'][axis] for axis in 'xyz')
        parent = fields['m_Father']['m_PathID']
        if not parent:
            return location, rotation, scale
        p, q, s = pose(parent)
        relative = rotate(tuple(a * b for a, b in zip(location, s)), q)
        return tuple(a + b for a, b in zip(p, relative)), multiply(q, rotation), tuple(a * b for a, b in zip(s, scale))

    @lru_cache(maxsize=None)
    def name(objid):
        fields = transforms[objid]
        game_object = scene.objects[fields['m_GameObject']['m_PathID']]
        return game_object.read_typetree()['m_Name']

    def row(objid):
        location, rotation, _ = pose(objid)
        return {'sourceTransform': objid, 'name': name(objid), 'position': location, 'rotation': rotation}

    def script_identity(obj):
        raw = obj.get_raw_data()
        if len(raw) < 32:
            return '', raw
        reference_file, script_id = struct.unpack_from('<iq', raw, 16)
        if not 1 <= reference_file <= len(scene.externals) or scene.externals[reference_file - 1].name != 'globalgamemanagers.assets':
            return '', raw
        return scripts.get(script_id, ''), raw

    parking = []
    for obj in scene.objects.values():
        if obj.type.name != 'MonoBehaviour':
            continue
        kind, raw = script_identity(obj)
        if kind != 'meetSpot_ParkingSpace':
            continue
        _, game_object = struct.unpack_from('<iq', raw)
        name_size, = struct.unpack_from('<i', raw, 28)
        fields = (32 + name_size + 3) & ~3
        _, _, kind_id, _, anchor, traffic_spawn = struct.unpack_from('<iqiiqf', raw, fields)
        item = row(owners[game_object])
        item['sourceComponent'] = obj.path_id
        item['type'] = kind_id
        item['trafficSpawn'] = traffic_spawn
        if anchor:
            item['racer'] = row(anchor)
        parking.append(item)

    kind, raw = script_identity(scene.objects[MANAGER])
    if kind != 'meetSpot' or len(parking) != 42:
        raise ValueError('The local donor scene did not contain the expected original Tatsumi manager and 42 slots.')
    _, manager_owner = struct.unpack_from('<iq', raw)
    manager_id = owners[manager_owner]
    parents = [objid for objid, fields in transforms.items()
               if fields['m_Father']['m_PathID'] == manager_id and name(objid) == 'meetSpot_characters']
    if len(parents) != 1:
        raise ValueError('The original Tatsumi walking-character anchoring group was missing.')
    characters = [row(child['m_PathID']) for child in transforms[parents[0]]['m_Children']]
    if len(characters) != 7:
        raise ValueError('The original Tatsumi walking-character group did not contain seven anchors.')

    result = {'schemaVersion': 1, 'sourceSceneSha256': hashlib.sha256(scene_bytes).hexdigest(),
              'parking': parking, 'characters': characters}
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(f'Read {len(parking)} original parking slots and {len(characters)} character anchors.')


if __name__ == '__main__':
    main()
