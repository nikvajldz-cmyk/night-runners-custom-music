import json
import re
import struct

from read_koto_section import pose_lookup


FILENAME = 'koto-traffic-graph.json'
EXPECTED_LANES = 287
TRAFFIC_ROOT_NAME = 'AREA123_TRAFFIC WAYPOINTS_2'


def read_array(data, offset):
    count, = struct.unpack_from('<i', data, offset)
    offset += 4
    if not 0 <= count <= (len(data) - offset) // 12:
        raise ValueError('Invalid count in the original traffic route.')
    end = offset + count * 12
    return list(struct.iter_unpack('<iq', data[offset:end])), end


def read_lane(data):
    name_length, = struct.unpack_from('<i', data, 28)
    if not 0 <= name_length <= len(data) - 44:
        raise ValueError('Invalid name in the original traffic route.')
    offset = (32 + name_length + 3) & ~3
    disabled, reverse, no_spawn = struct.unpack_from('<iii', data, offset)
    following, offset = read_array(data, offset + 12)
    _, offset = read_array(data, offset)
    _, offset = read_array(data, offset)
    points, _ = read_array(data, offset)
    return disabled, reverse, no_spawn, following, points


def scene_traffic_origin(scene, world):
    transforms = []
    for item in scene.objects.values():
        if item.type.name != 'GameObject':
            continue
        value = item.read_typetree()
        if value['m_Name'] != TRAFFIC_ROOT_NAME:
            continue
        for component in value['m_Component']:
            reference = component['component']
            if reference['m_FileID'] == 0 and scene.objects[reference['m_PathID']].type.name == 'Transform':
                transforms.append(reference['m_PathID'])
    if len(transforms) != 1:
        raise ValueError('Could not resolve the single Tatsumi scene-space traffic origin.')
    return world(transforms[0]).position


def extract_koto_traffic(assets, content):
    """Write only the lane data from the caller's own validated Prologue 1.139 archive."""
    scripts = assets.load('globalgamemanagers.assets')
    waypoint_scripts = {
        item.path_id for item in scripts.objects.values()
        if item.type.name == 'MonoScript' and item.read().m_ClassName == 'RCC_AIWaypointsContainer'
    }
    scene = assets.load('level1')
    world = pose_lookup(scene)
    origin = scene_traffic_origin(scene, world)
    lanes = {}
    for item in scene.objects.values():
        if item.type.name != 'MonoBehaviour' or item.byte_size < 44:
            continue
        data = item.get_raw_data()
        file_id, script_id = struct.unpack_from('<iq', data, 16)
        if script_id not in waypoint_scripts or not 0 < file_id <= len(scene.externals):
            continue
        if scene.externals[file_id - 1].path != 'globalgamemanagers.assets':
            continue
        disabled, reverse, no_spawn, following, points = read_lane(data)
        if disabled or len(points) < 2:
            continue
        if reverse or any(file_id or target not in scene.objects for file_id, target in points):
            raise ValueError(f'Unsupported original lane data in {item.path_id}.')
        _, game_object_id = struct.unpack_from('<iq', data)
        name = scene.objects[game_object_id].read_typetree()['m_Name'].strip()
        if re.search(r'ai_route|position_route|debug', name, re.IGNORECASE):
            continue
        coordinates = [tuple(round(value - offset, 3) for value, offset in zip(world(target).position, origin))
                       for _, target in points]
        lanes[item.path_id] = {
            'id': item.path_id,
            'name': name,
            'spawn': not no_spawn,
            'points': coordinates,
            'successors': [target for file_id, target in following if not file_id and target != item.path_id],
        }
    if len(lanes) != EXPECTED_LANES:
        raise ValueError(f'Expected {EXPECTED_LANES} source traffic lanes, found {len(lanes)}.')
    for entry in lanes.values():
        entry['successors'] = list(dict.fromkeys(target for target in entry['successors'] if target in lanes))
    target = content / FILENAME
    target.write_text(json.dumps({'schemaVersion': 1, 'lanes': list(lanes.values())}, separators=(',', ':')) + '\n',
                      encoding='utf-8')
    return len(lanes)
