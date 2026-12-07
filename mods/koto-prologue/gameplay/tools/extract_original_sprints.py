"""Prepare local sprint descriptors from the original Prologue donor files."""

import argparse
import json
import math
from pathlib import Path
import struct

from extract_roadside_tasks import ExtractedAssets, RoadsideSource, local_ref
from koto_sector_index import contains


SPRINT_IDS = (43123, 40242, 40241, 41200, 41644, 40817, 41806, 41808, 41807, 41805)


class SprintSource(RoadsideSource):
    def transform(self, reference):
        obj = self.objects[reference]
        if obj.type.name == 'Transform':
            return reference
        if obj.type.name == 'MonoBehaviour':
            group, reference = struct.unpack_from('<iq', obj.get_raw_data())
            if group:
                raise ValueError('An original sprint point has an external owner.')
        return self.transform_by_object[reference]

    def placement(self, reference):
        transform = self.transform(reference)
        origin = self.point(transform)
        front = self.point(transform, (0, 0, 1))
        yaw = math.degrees(math.atan2(front[0] - origin[0], front[2] - origin[2]))
        return {'id': reference, 'xyz': [round(value, 3) for value in origin], 'yaw_degrees': round(yaw, 5)}

    def descendant_checkpoints(self, parent, validators):
        pending = [self.transform(parent)]
        while pending:
            transform = pending.pop()
            if transform in validators:
                yield validators[transform]
            pending.extend(reversed(tuple(self.children(transform))))


def local_ids(reader):
    refs = reader.references()
    if any(group or not identifier for group, identifier in refs):
        raise ValueError('An original sprint has an unexpected external or empty reference.')
    return [identifier for _, identifier in refs]


def original_route(asset, route):
    _, reader, _ = asset.record(route, 'RCC_AIWaypointsContainer')
    reader.read('iii')
    for _ in range(3):
        reader.references()
    return [asset.placement(point)['xyz'] for point in local_ids(reader)]


def original_outro(asset, start_object):
    _, reader, _ = asset.record(start_object, 'raceSpot_startObject')
    for _ in range(7):
        reader.reference()
    grid = local_ids(reader)
    reader.reference()
    for _ in range(4):
        reader.references()
    reader.reference()
    reader.reference()
    reader.references()
    reader.references()
    for _ in range(3):
        reader.reference()
    outro = local_ref(reader)
    reader.reference()
    reader.references()
    player, opponent, drive_away = (local_ref(reader) for _ in range(3))
    return [asset.placement(slot) for slot in grid], {
        'outro': asset.placement(outro), 'player': asset.placement(player),
        'opponent': asset.placement(opponent), 'driveAway': asset.placement(drive_away),
    }


def finish_details(asset, checkpoints):
    finish = []
    for path_id in checkpoints:
        owner, reader, _ = asset.record(path_id, 'raceCheckpoint')
        reader.read('i')
        for _ in range(4):
            reader.reference()
        reader.read('iii')
        for _ in range(3):
            reader.reference()
        is_finish, _, _ = reader.read('iii')
        if not is_finish:
            continue
        reader.reference()
        reader.read('i')
        flyby = asset.placement(local_ref(reader))
        end = asset.placement(local_ref(reader))
        transform = asset.transform_by_object[owner]
        colliders = []
        game_object = asset.objects[owner].read_typetree()
        for component in game_object['m_Component']:
            reference = component['component']
            collider = asset.objects[reference['m_PathID']]
            if not reference['m_FileID'] and collider.type.name == 'BoxCollider':
                colliders.append(collider.read_typetree())
        if len(colliders) != 1 or not colliders[0]['m_IsTrigger']:
            raise ValueError('The original sprint finish lost its authored gate volume.')
        width = math.dist(asset.point(transform), asset.point(transform, (1, 0, 0))) * colliders[0]['m_Size']['x']
        finish.append((path_id, flyby, end, width))
    if len(finish) != 1 or finish[0][0] != checkpoints[-1]:
        raise ValueError('An original sprint has no unique finish after its intermediate gates.')
    return finish[0]


def course_sectors(sectors, trace):
    selected, missed = {}, []
    for start, end in zip(trace, trace[1:]):
        steps = max(1, math.ceil(math.dist(start, end) / 5))
        for index in range(steps + 1):
            position = [a + (b - a) * index / steps for a, b in zip(start, end)]
            matches = [row['id'] for row in sectors if contains(row['trigger'], position)]
            if not matches:
                missed.append(position)
            selected.update(dict.fromkeys(matches))
    return list(selected), missed


def extract_original_sprints_from_assets(assets, sector_index, destination):
    """Prepare descriptors only. The game must still validate the mounted race corridor."""
    sector_index = json.loads(Path(sector_index).read_text(encoding='utf-8')) if isinstance(sector_index, (str, Path)) else sector_index
    if sector_index.get('schemaVersion') != 1 or len(sector_index.get('sectors', ())) != 32:
        raise ValueError('A full original C1 sector index is required for sprint preparation.')
    asset = SprintSource(assets.load('sharedassets0.assets'), assets.load('globalgamemanagers.assets'))
    validators = {}
    for obj in asset.objects.values():
        if obj.type.name != 'MonoBehaviour':
            continue
        script_group, script = struct.unpack_from('<iq', obj.get_raw_data(), 16)
        if script_group == 1 and asset.script_names.get(script) == 'raceCheckpoint':
            validators[asset.transform(obj.path_id)] = obj.path_id

    courses = []
    for source_id in SPRINT_IDS:
        _, reader, _ = asset.record(source_id, 'raceSpot')
        *_, kind = reader.read('iiiii')
        if kind != 4:
            raise ValueError(f'Original race {source_id} is not a sprint.')
        name = reader.string()
        reader.read('iii')
        power, *_ = reader.read('ffff')
        _, rounds, *_ = reader.read('iiiii')
        parent = local_ref(reader)
        gates = local_ids(reader) or list(asset.descendant_checkpoints(parent, validators))
        ai_route = local_ref(reader)
        for _ in range(3):
            reader.reference()
        reader.read('f')
        reader.references()
        stage = local_ref(reader)
        reader.reference()
        return_to_road = local_ref(reader)
        start_grid, outro = original_outro(asset, stage)
        if len(start_grid) != 2:
            raise ValueError(f'Original sprint {name} does not have two starting slots.')
        finish, flyby, end, width = finish_details(asset, gates)
        mid = [(a + b) / 2 for a, b in zip(*(slot['xyz'] for slot in start_grid))]
        waypoints = original_route(asset, ai_route)
        sectors, missed = course_sectors(sector_index['sectors'], [mid, *waypoints])
        courses.append({
            'name': name, 'raceSourcePathId': source_id, 'raceType': kind, 'rounds': rounds,
            'racerPlayerPower': power, 'startStage': asset.placement(stage), 'startGrid': start_grid,
            'returnToDrive': asset.placement(return_to_road), 'waypoints': waypoints, 'sectorIds': sectors,
            'intermediateGates': [asset.placement(gate) for gate in gates[:-1]], 'finish': asset.placement(finish),
            'flybyPlacement': flyby, 'flybyEnd': end, 'authoredColliderWidth': width, 'presentation': outro,
            'uncoveredTriggerSamples': missed,
        })
    Path(destination).write_text(json.dumps(courses, ensure_ascii=False, separators=(',', ':')) + '\n', encoding='utf-8')
    return courses


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('donor_directory', type=Path)
    parser.add_argument('sector_index', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    extract_original_sprints_from_assets(ExtractedAssets(args.donor_directory), args.sector_index, args.destination)
