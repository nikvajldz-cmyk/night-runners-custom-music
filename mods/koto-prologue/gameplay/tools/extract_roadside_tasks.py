"""Extract the original C1 time-trial and ETC volumes from a staged Prologue 1.139 donor."""

import argparse
from functools import cache
import json
import math
from pathlib import Path
import struct

from read_koto_section import Environment, MeshHandler, pose_lookup


SOURCE_IDS = (62874, 62875, 62876, 76787, 76791, 76795, 76832, 76828, 76801, 76810)
# The authored challenge volumes sit above car height. Each matching solid original road
# collider was identified from the master scene at the original volume's XZ center.
GROUND_COLLIDERS = {
    1: (59687, 377), 2: (59544, 324), 3: (59546, 488), 4: (59698, 335),
    5: (59533, 424), 6: (59576, 415), 7: (59570, 370), 8: (59567, 378),
    9: (59670, 447), 10: (59588, 372),
}


class Reader:
    def __init__(self, data):
        self.data = data
        self.position = 28
        self.string()  # Serialized MonoBehaviour name.

    def read(self, format_):
        values = struct.unpack_from('<' + format_, self.data, self.position)
        self.position += struct.calcsize('<' + format_)
        return values[0] if len(values) == 1 else values

    def string(self):
        length = self.read('i')
        if length < 0 or self.position + length > len(self.data):
            raise ValueError('Invalid original serialized string.')
        value = self.data[self.position:self.position + length].decode('utf-8')
        self.position += (length + 3) & ~3
        return value

    def reference(self):
        return self.read('iq')

    def references(self):
        count = self.read('i')
        if count < 0 or count > (len(self.data) - self.position) // 12:
            raise ValueError('Invalid original serialized reference list.')
        return [self.reference() for _ in range(count)]


class RoadsideSource:
    def __init__(self, scene, scripts):
        self.objects = scene.objects
        self.pose = pose_lookup(scene)
        self.transform_by_object = {}
        self.owner_by_transform = {}
        self.script_names = {
            obj.path_id: obj.read().m_ClassName for obj in scripts.objects.values()
            if obj.type.name == 'MonoScript'
        }
        for obj in self.objects.values():
            if obj.type.name != 'Transform':
                continue
            group, owner = struct.unpack_from('<iq', obj.get_raw_data())
            if not group:
                self.transform_by_object[owner] = obj.path_id
                self.owner_by_transform[obj.path_id] = owner

    def record(self, path_id, script):
        obj = self.objects[path_id]
        data = obj.get_raw_data()
        group, owner = struct.unpack_from('<iq', data)
        script_group, script_id = struct.unpack_from('<iq', data, 16)
        if obj.type.name != 'MonoBehaviour' or group or script_group != 1 or self.script_names.get(script_id) != script:
            raise ValueError(f'Original {path_id} is not the expected {script}.')
        return owner, Reader(data), bool(data[12])

    def point(self, transform, local=(0, 0, 0), digits=7):
        pose = self.pose(transform)
        return [round(a + b, digits) for a, b in zip(pose.position, pose.direction(local))]

    def children(self, transform):
        tree = self.objects[transform].read_typetree()
        for child in tree['m_Children']:
            if child['m_FileID']:
                raise ValueError(f'Original transform {transform} has an external child.')
            yield child['m_PathID']

    def name(self, owner):
        return self.objects[owner].read_typetree()['m_Name']


def challenge_header(reader):
    reader.reference()  # Map icon.
    kind, meetspot_id, save_id, _ = reader.read('iiii')
    if kind not in (0, 1) or meetspot_id != 1:
        raise ValueError('Unexpected original C1 challenge type or owner.')
    reader.string()
    reader.read('i')
    times = []
    for _ in range(3):
        minutes, seconds, milliseconds = reader.read('iii')
        times.append(minutes * 60 + seconds + milliseconds / 1000)
    opened, closed = reader.read('ff')
    return kind == 1, save_id, opened, closed, min(times[:2])


def axis_box(asset, game_object):
    transform = asset.transform_by_object[game_object]
    collider, tree = read_trigger(asset, game_object, 'BoxCollider')
    center = tuple(tree['m_Center'][name] for name in 'xyz')
    world = asset.point(transform, center, digits=7)
    half_axes = []
    for axis, name in enumerate('xyz'):
        point = list(center)
        point[axis] += tree['m_Size'][name] / 2
        half = [round(a - b, 7) for a, b in zip(asset.point(transform, point, digits=7), world)]
        if math.hypot(*half) <= .01:
            raise ValueError(f'Trigger {collider} has a degenerate axis.')
        half_axes.append(half)
    return {'colliderSourceId': collider, 'center': world, 'halfAxes': half_axes}


def finish_sphere(asset, game_object):
    transform = asset.transform_by_object[game_object]
    collider, tree = read_trigger(asset, game_object, 'SphereCollider')
    local = tuple(tree['m_Center'][name] for name in 'xyz')
    center = asset.point(transform, local, digits=7)
    radii = []
    for axis in range(3):
        point = list(local)
        point[axis] += tree['m_Radius']
        radii.append(math.dist(center, asset.point(transform, point, digits=7)))
    return {
        'colliderSourceId': collider, 'center': center, 'radius': round(max(radii), 5),
        'authoredVerticalBand': round(radii[1], 5),
    }


def active_triggers(asset, game_object, collider_type):
    raw = asset.objects[game_object].get_raw_data()
    count, = struct.unpack_from('<i', raw)
    matches = []
    for group, ref in struct.iter_unpack('<iq', raw[4:4 + 12 * count]):
        if not group and asset.objects[ref].type.name == collider_type:
            data = asset.objects[ref].read_typetree()
            if data['m_IsTrigger'] and data['m_Enabled']:
                matches.append((ref, data))
    return matches


def read_trigger(asset, game_object, collider_type):
    matches = active_triggers(asset, game_object, collider_type)
    if len(matches) != 1:
        raise ValueError(f'Expected one active {collider_type} trigger on object {game_object}.')
    return matches[0]


def trial_start_box(asset, root):
    pending = [asset.transform_by_object[root]]
    boxes = []
    while pending:
        transform = pending.pop()
        game_object = asset.owner_by_transform[transform]
        if active_triggers(asset, game_object, 'BoxCollider'):
            boxes.append(game_object)
        pending.extend(asset.children(transform))
    if len(boxes) != 1:
        raise ValueError(f'Expected one authored start box under trial object {root}.')
    return axis_box(asset, boxes[0])


def local_ref(reader):
    file_index, path_id = reader.reference()
    if file_index:
        raise ValueError(f'Unexpected external challenge reference {file_index}/{path_id}.')
    return path_id


def road_height(vertices, mesh, triangle_lists, x, z, minimum, maximum):
    heights = []
    for submesh, faces in zip(mesh.m_SubMeshes, triangle_lists, strict=True):
        base = submesh.baseVertex or 0
        for face in faces:
            (ax, ay, az), (bx, by, bz), (cx, cy, cz) = (vertices[i + base] for i in face)
            ux, uy, uz = bx - ax, by - ay, bz - az
            vx, vy, vz = cx - ax, cy - ay, cz - az
            determinant = ux * vz - vx * uz
            if determinant >= -1e-6:
                continue
            px, pz = x - ax, z - az
            u = (px * vz - pz * vx) / determinant
            v = (ux * pz - uz * px) / determinant
            if min(u, v, 1 - u - v) < -1e-6:
                continue
            y = ay + uy * u + vy * v
            if minimum <= y <= maximum:
                heights.append(y)
    return max(heights, default=None)


def road_start(assets, scene, asset, site_id, authored):
    collider_id, mesh_id = GROUND_COLLIDERS[site_id]
    collider = scene.objects[collider_id]
    record = collider.read_typetree()
    owner = record['m_GameObject']['m_PathID']
    terrain = asset.objects[owner].read_typetree()
    transform = asset.transform_by_object[owner]
    if (collider.type.name != 'MeshCollider' or not record['m_Enabled'] or record['m_IsTrigger'] or
            terrain['m_Layer'] != 17 or not asset.pose(transform).active):
        raise ValueError(f'Original challenge {site_id} is missing the expected active road collider.')
    source, reader = assets.external('level2', scene, record['m_Mesh'])
    if source != 'sharedassets2.assets' or reader.path_id != mesh_id:
        raise ValueError(f'Original challenge {site_id} changed its road source.')
    mesh = reader.read()
    if mesh.m_StreamData and mesh.m_StreamData.path:
        raise ValueError(f'Original challenge {site_id} changed its embedded road source.')
    parsed = MeshHandler(mesh)
    parsed.process()
    vertices = [asset.point(transform, v) for v in parsed.m_Vertices]
    x, y, z = authored['center']
    floor = road_height(vertices, mesh, parsed.get_triangles(), x, z, y - 8.5, y - 4.0)
    if floor is None:
        raise ValueError(f'Original challenge {site_id} no longer meets its authored road.')
    return {'colliderSourceId': collider_id, 'meshSourceId': mesh_id, 'floorY': round(floor, 6)}


def read_roadside_from_assets(assets):
    scene = assets.load('level2')
    asset = RoadsideSource(scene, assets.load('globalgamemanagers.assets'))
    tasks = []
    for source_id in SOURCE_IDS:
        owner, reader, enabled = asset.record(source_id, 'meetspot_challenge')
        if not enabled or not asset.pose(asset.transform_by_object[owner]).active:
            raise ValueError(f'Original roadside task {source_id} is inactive.')
        is_trial, save_id, opened, closed, reference = challenge_header(reader)
        reader.references()
        reader.references()
        trial_start = local_ref(reader)
        reader.references()
        reader.reference()
        trial_finish = local_ref(reader)
        reader.read('f')
        reader.reference()
        speed_target, speed_minimum, _ = reader.read('iii')
        raw_name = asset.name(owner)
        name = raw_name.removeprefix('ETC_').removesuffix('_TIMETRIAL').replace('_', ' ').title()
        task = {'id': save_id, 'sourceId': source_id, 'name': name}
        if not is_trial:
            if trial_start or trial_finish or not 0 < speed_minimum < speed_target:
                raise ValueError(f'Invalid original ETC layout for {name}.')
            task.update({
                'kind': 'etc', 'start': axis_box(asset, owner),
                'minimumKph': speed_minimum, 'targetKph': speed_target,
            })
        else:
            if not trial_start or not trial_finish:
                raise ValueError(f'Missing original time-trial endpoints for {name}.')
            if not opened.is_integer() or not closed.is_integer():
                raise ValueError(f'Unexpected fractional opening hours for {name}.')
            finish_object, finish_reader, finish_enabled = asset.record(trial_finish, 'raceCheckpoint')
            finish_reader.read('i')
            if not finish_enabled or local_ref(finish_reader) != source_id:
                raise ValueError(f'Original finish is linked to another trial for {name}.')
            task.update({
                'kind': 'trial', 'start': trial_start_box(asset, owner),
                'finish': finish_sphere(asset, finish_object), 'finishSourceId': trial_finish,
                'openHour': int(opened), 'closeHour': int(closed),
                'referenceSeconds': round(reference, 3),
            })
        task['roadStart'] = road_start(assets, scene, asset, save_id, task['start'])
        tasks.append(task)

    if sorted(t['id'] for t in tasks) != list(range(1, 11)):
        raise ValueError('Original C1 roadside tasks must include five ETCs and five trials.')
    return {'schemaVersion': 2, 'scene': 'C1_1', 'tasks': sorted(tasks, key=lambda t: t['id'])}


def extract_roadside_from_assets(assets, output_path):
    """Write the runtime cache using the same verified SourceAssets instance as the world importer."""
    data = read_roadside_from_assets(assets)
    Path(output_path).write_text(json.dumps(data, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    return data


class ExtractedAssets:
    def __init__(self, directory, shared=None):
        self.directory = Path(directory)
        self.shared = Path(shared) if shared is not None else self.directory
        self.environment = Environment()

    @cache
    def load(self, name):
        path = self.directory / name
        return self.environment.load_file(str(path if path.is_file() else self.shared / name))

    def external(self, scene_name, scene, pointer):
        source = scene.externals[pointer['m_FileID'] - 1].path if pointer['m_FileID'] else scene_name
        return source, self.load(source).objects[pointer['m_PathID']]


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('donor_directory', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('--shared-assets', type=Path)
    options = parser.parse_args()
    extract_roadside_from_assets(ExtractedAssets(options.donor_directory, options.shared_assets), options.destination)
