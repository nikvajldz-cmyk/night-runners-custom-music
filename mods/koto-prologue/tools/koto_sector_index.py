import argparse
import json
import math
import re
import struct
import zipfile
from pathlib import Path, PurePosixPath

from UnityPy.helpers.MeshHelper import MeshHandler

from read_koto_section import SourceAssets, cross, dot, pose_lookup, sha256, source_entry


ZONE_PATTERN = re.compile(rb'C1_AREA_[0-9A-Z,_.-]+')
ZONE_COUNT = 32
ROLE_ORDER = {'world': 0, 'buildings': 1, 'collision': 2}


def scene_role(name):
    if name.endswith('_BUILDINGS'):
        return 'buildings'
    if name.endswith('_COLLIDERS'):
        return 'collision'
    return 'world'


def build_level_names(assets):
    managers = assets.load('globalgamemanagers')
    settings = next(x for x in managers.objects.values() if x.type.name == 'BuildSettings')
    scenes = settings.read_typetree()['scenes']
    entries = {}
    for index, path in enumerate(scenes):
        stem = PurePosixPath(path).stem
        if stem.startswith('C1_AREA_'):
            entries[stem] = {
                'role': scene_role(stem),
                'name': stem,
                'scenePath': path,
                'buildIndex': index,
                'sourceEntry': source_entry(f'level{index}'),
            }
    return entries


def zone_objects(assets):
    scripts = assets.load('globalgamemanagers.assets')
    ids = {obj.path_id for obj in scripts.objects.values()
           if obj.type.name == 'MonoScript' and obj.read().m_ClassName == 'sceneZone'}
    scene = assets.load('level2')
    zones = {}
    for obj in scene.objects.values():
        if obj.type.name != 'MonoBehaviour':
            continue
        component = obj.read(check_read=False)
        script = component.m_Script
        if script.m_PathID not in ids or not script.m_FileID or not component.m_Enabled:
            continue
        if scene.externals[script.m_FileID - 1].path != 'globalgamemanagers.assets':
            continue
        owner = scene.objects[component.m_GameObject.m_PathID]
        if not owner.read_typetree()['m_IsActive']:
            continue
        data = obj.get_raw_data()
        scene_names = []
        for match in ZONE_PATTERN.finditer(data, 32):
            if match.start() % 4 == 0 and struct.unpack_from('<i', data, match.start() - 4)[0] == len(match[0]):
                scene_names.append(match[0].decode('ascii'))
        if len(scene_names) not in (2, 3):
            raise ValueError(f'Unexpected number of serialized scene names in zone {obj.path_id}.')
        zones[obj.path_id] = (scene_names, owner, data)
    if len(zones) != ZONE_COUNT:
        raise ValueError(f'Expected {ZONE_COUNT} original active scene zones, got {len(zones)}.')
    return scene, zones


def neighbor_pointer_list(data, zones):
    matches = []
    for offset in range(32, len(data) - 15, 4):
        length = struct.unpack_from('<i', data, offset)[0]
        if length <= 0 or length >= len(zones) or offset + 4 + 12 * length > len(data):
            continue
        pointers = [struct.unpack_from('<iq', data, offset + 4 + index * 12) for index in range(length)]
        if all(file_id == 0 and target in zones for file_id, target in pointers):
            root_file, root_id = struct.unpack_from('<iq', data, offset - 12)
            if root_file != 0:
                raise ValueError('An authored zone has a nonlocal collision root.')
            matches.append((offset, [target for _, target in pointers], root_id))
    if len(matches) != 1:
        raise ValueError(f'Expected one scene-zone adjacency array, got {len(matches)}.')
    return matches[0]


def convex_footprint(points):
    points = sorted({(x, z) for x, _, z in points})
    if len(points) < 3:
        raise ValueError('Trigger has no usable XZ footprint.')

    def half(sequence):
        chain = []
        for item in sequence:
            while len(chain) >= 2:
                a, b = chain[-2:]
                if (b[0] - a[0]) * (item[1] - a[1]) - (b[1] - a[1]) * (item[0] - a[0]) > 0:
                    break
                chain.pop()
            chain.append(item)
        return chain

    return half(points)[:-1] + half(reversed(points))[:-1]


def supporting_planes(points, triangles):
    center = tuple(sum(axis) / len(points) for axis in zip(*points))
    planes = {}
    for triangle in triangles:
        a, b, c = (points[i] for i in triangle)
        u = tuple(b[i] - a[i] for i in range(3))
        v = tuple(c[i] - a[i] for i in range(3))
        normal = cross(u, v)
        length = math.sqrt(dot(normal, normal))
        if length < 1e-7:
            continue
        normal = tuple(value / length for value in normal)
        limit = dot(normal, a)
        if dot(normal, center) > limit:
            normal = tuple(-value for value in normal)
            limit = -limit
        if any(dot(normal, point) > limit + 0.02 for point in points):
            continue
        plane = (*normal, limit)
        planes[tuple(round(x, 6) for x in plane)] = plane
    return list(planes.values())


def trigger_geometry(assets, scene, owner, world):
    components = [scene.objects[x['component']['m_PathID']] for x in owner.read_typetree()['m_Component']]
    transforms = [x for x in components if x.type.name == 'Transform']
    colliders = [x for x in components if x.type.name == 'MeshCollider']
    if len(transforms) != 1 or len(colliders) != 1:
        raise ValueError(f'Unexpected component count on trigger owner {owner.path_id}.')
    transform, collider = transforms[0], colliders[0]
    tree = collider.read_typetree()
    if not tree['m_Enabled'] or not tree['m_IsTrigger'] or not tree['m_Convex']:
        raise ValueError(f'Trigger collider {collider.path_id} is not an active convex source volume.')
    mesh_source, mesh_obj = assets.external('level2', scene, tree['m_Mesh'])
    mesh = mesh_obj.read()
    if mesh.m_StreamData and mesh.m_StreamData.path:
        assets.load(Path(mesh.m_StreamData.path).name)
    decoded = MeshHandler(mesh)
    decoded.process()
    if not decoded.m_Vertices:
        raise ValueError(f'No original vertices for trigger mesh {mesh_obj.path_id}.')
    pose = world(transform.path_id)
    if not pose.active:
        raise ValueError(f'Trigger owner {owner.path_id} is inactive in its hierarchy.')
    points = [tuple(x + y for x, y in zip(pose.position, pose.direction(v))) for v in decoded.m_Vertices]
    triangles = [tuple(index + (submesh.baseVertex or 0) for index in triangle)
                 for submesh, group in zip(mesh.m_SubMeshes, decoded.get_triangles(), strict=True)
                 for triangle in group]
    return {
        'sourceEntry': source_entry('level2'),
        'sourceObjectPathId': str(owner.path_id),
        'sourceTransformPathId': str(transform.path_id),
        'sourceColliderPathId': str(collider.path_id),
        'sourceMeshEntry': source_entry(mesh_source),
        'sourceMeshPathId': str(mesh_obj.path_id),
        'sourceMeshSha256': sha256(mesh_obj.get_raw_data()),
        'position': pose.position,
        'rotation': pose.rotation,
        'worldAffineBasis': pose.columns,
        'min': [min(axis) for axis in zip(*points)],
        'max': [max(axis) for axis in zip(*points)],
        'footprintXZ': convex_footprint(points),
        'planes': supporting_planes(points, triangles),
        'convex': True,
        'isTrigger': True,
    }


def extract_sectors(assets):
    names = build_level_names(assets)
    scene, zones = zone_objects(assets)
    world = pose_lookup(scene)
    sectors = []
    for path_id, (references, owner, raw) in zones.items():
        records = sorted((names[name] for name in references), key=lambda x: ROLE_ORDER[x['role']])
        roles = {record['role'] for record in records}
        if not {'world', 'collision'} <= roles or len(roles) != len(records):
            raise ValueError(f'Incomplete or overlapping source scene records for {path_id}.')
        offset, neighbors, collision_root = neighbor_pointer_list(raw, zones)
        collision_object = scene.objects.get(collision_root)
        if collision_object and collision_object.type.name != 'GameObject':
            raise ValueError(f'Unexpected embedded collision root for {path_id}.')
        sectors.append({
            'id': records[0]['name'],
            'name': owner.read_typetree()['m_Name'],
            'sourceZonePathId': str(path_id),
            'sourceZoneSha256': sha256(raw),
            'sourceNeighborOffset': offset,
            'embeddedCollisionRootPathId': str(collision_root) if collision_root else '',
            'embeddedCollisionRootName': collision_object.peek_name() if collision_object else '',
            'scenes': records,
            'trigger': trigger_geometry(assets, scene, owner, world),
            'neighborIds': [zones[target][0][0] for target in neighbors],
        })
    sectors.sort(key=lambda row: row['scenes'][0]['buildIndex'])
    expected = {row['name'] for row in names.values()}
    actual = {entry['name'] for row in sectors for entry in row['scenes']}
    if actual != expected:
        raise ValueError(f'Streaming zone coverage differs from BuildSettings: {expected ^ actual}.')
    return sectors


def contains(trigger, point, slack=0.15):
    if not all(a - slack <= x <= b + slack for a, x, b in zip(trigger['min'], point, trigger['max'])):
        return False
    polygon = trigger['footprintXZ']
    x, _, z = point
    for [a, b], [c, d] in zip(polygon, polygon[1:] + polygon[:1]):
        if (c - a) * (z - b) - (d - b) * (x - a) < -slack * math.hypot(c - a, d - b):
            return False
    return all(dot(plane[:3], point) <= plane[3] + slack for plane in trigger['planes'])


def route_batches(sectors, routes):
    kiba = next(row for row in sectors if row['id'] == 'C1_AREA_2,3')
    race = next(row for row in routes if row['label'] == 'ARAKAWA BRIDGE DRAG')
    grid = race['start_grid']
    start = [sum(slot['xyz'][axis] for slot in grid) / len(grid) for axis in range(3)]
    end = race['checkpoints'][0]['xyz']
    points = [start, *(row['xyz'] for row in race['ai_route']['waypoints'][:-1]), end]
    ids, uncovered = [], []
    for start_pos, end_pos in zip(points, points[1:]):
        count = math.ceil(math.dist(start_pos, end_pos) / 5)
        for step in range(count + 1):
            t = step / count
            point = [a + t * (b - a) for a, b in zip(start_pos, end_pos)]
            active = [row['id'] for row in sectors if contains(row['trigger'], point)]
            if not active:
                uncovered.append(point)
            ids.extend(name for name in active if name not in ids)
    return {
        'kiba': [kiba['id'], *kiba['neighborIds']],
        'arakawaBridgeDrag': {
            'sectorIds': ids,
            'tracePoints': points,
            'uncoveredTracePointCount': len(uncovered),
            'uncoveredTraceSamples': uncovered[::10],
            'sourceRaceEntry': source_entry(race['scene_asset']),
            'sourceRacePathId': str(race['id']),
        },
    }


def main():
    parser = argparse.ArgumentParser(description='Read original Koto scene-zone graph and trigger bounds from Prologue.')
    parser.add_argument('archive', type=Path)
    parser.add_argument('legacy_directory', type=Path)
    parser.add_argument('routes', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    with zipfile.ZipFile(args.archive) as archive:
        sectors = extract_sectors(SourceAssets(archive, args.legacy_directory))
    routes = json.loads(args.routes.read_text(encoding='utf-8'))
    batches = route_batches(sectors, routes)
    document = {'schemaVersion': 1, 'sourceArchiveName': args.archive.name, 'sectors': sectors, 'batches': batches}
    args.destination.write_text(json.dumps(document, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print('Original scene zones:', len(sectors))
    print('Kiba:', ', '.join(batches['kiba']))
    print('Arakawa:', ', '.join(batches['arakawaBridgeDrag']['sectorIds']))
    print('Arakawa unmatched samples:', batches['arakawaBridgeDrag']['uncoveredTracePointCount'])


if __name__ == '__main__':
    main()
