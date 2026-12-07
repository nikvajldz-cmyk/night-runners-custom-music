import argparse
import json
import shutil
import zipfile
from pathlib import Path
from uuid import uuid4

from read_koto_section import (SourceAssets, build_section, is_builtin_cube, pose_lookup, sha256,
                               source_entry, write_manifest, xyz)


INTERIORS = {
    'garage': ('Car Garage', 'level3', 6614, (
        ('spawn', 2948), ('newNightSpawn', 2104), ('exit', 2108),
        ('bed', 2177), ('computer', 2141), ('multiplayer', 2125), ('carSpawn', 3184), ('parkingBay', 2280),
    )),
    'tatsumi': ('C1_TATSUMI', 'level1', 25778, (
        ('spawn', 14030), ('introSpawn', 20017), ('meetStart', 12536),
    )),
}


def stage_garage_dependency(archive, dependency_folder):
    entry = archive.getinfo(source_entry('sharedassets3.assets'))
    destination = dependency_folder / 'sharedassets3.assets'
    if destination.is_file():
        return
    dependency_folder.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_name(f'{destination.name}.{uuid4().hex}.tmp')
    try:
        with archive.open(entry) as source, temporary.open('wb') as local:
            shutil.copyfileobj(source, local, 4 * 1024 * 1024)
        if temporary.stat().st_size != entry.file_size:
            raise ValueError(f'Incomplete original entry {entry.filename}.')
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)


def waypoint_rows(scene, level, markers):
    world = pose_lookup(scene)
    rows = []
    for role, transform_id in markers:
        transform = scene.objects[transform_id]
        owner_id = transform.read_typetree()['m_GameObject']['m_PathID']
        obj = scene.objects[owner_id]
        pose = world(transform_id)
        rows.append({
            'role': role,
            'name': obj.read_typetree()['m_Name'],
            'position': pose.position,
            'rotation': pose.rotation,
            'sourceAffineBasis': pose.columns,
            'sourceEntry': source_entry(level),
            'sourceObjectPathId': str(owner_id),
            'sourceTransformPathId': str(transform_id),
            'sourceTransformSha256': sha256(transform.get_raw_data()),
        })
    return rows


def active_primitives(scene, level):
    world = pose_lookup(scene)
    for obj in scene.objects.values():
        kind = obj.type.name
        if kind not in ('BoxCollider', 'MeshCollider'):
            continue
        collider = obj.read_typetree()
        if not collider['m_Enabled']:
            continue
        owner_obj = scene.objects[collider['m_GameObject']['m_PathID']]
        owner = owner_obj.read_typetree()
        transform = next(scene.objects[entry['component']['m_PathID']] for entry in owner['m_Component']
                         if scene.objects[entry['component']['m_PathID']].type.name == 'Transform')
        pose = world(transform.path_id)
        if not pose.active:
            continue
        builtin_cube = kind == 'MeshCollider' and is_builtin_cube(scene, collider['m_Mesh'])
        if kind == 'MeshCollider' and not builtin_cube:
            continue
        yield {
            'shape': 'box',
            'name': owner['m_Name'],
            'position': pose.position,
            'rotation': pose.rotation,
            'scale': pose.scale(),
            'center': [0, 0, 0] if builtin_cube else xyz(collider['m_Center']),
            'size': [1, 1, 1] if builtin_cube else xyz(collider['m_Size']),
            'sourceLayer': owner['m_Layer'],
            'convex': collider.get('m_Convex', True),
            'isTrigger': collider['m_IsTrigger'],
            'sourceEntry': source_entry(level),
            'sourceColliderType': kind,
            'sourceObjectPathId': str(owner_obj.path_id),
            'sourceColliderPathId': str(obj.path_id),
            'sourceColliderSha256': sha256(obj.get_raw_data()),
            'sourceBuiltinMeshPathId': '10202' if builtin_cube else '',
        }


def build_interior(assets, interior_id, destination, with_materials):
    scene_name, level, manager_id, markers = INTERIORS[interior_id]
    scene = assets.load(level)
    manager = scene.objects[manager_id]
    output = build_section(assets, scene_name, [(level, scene_name, ('render', 'collision'))], destination,
                           include_materials=with_materials, separate_builtin_cubes=True)
    output['interiorId'] = interior_id
    output['sourceManagerPathId'] = str(manager_id)
    output['sourceManagerSha256'] = sha256(manager.get_raw_data())
    output['waypoints'] = waypoint_rows(scene, level, markers)
    output['spawn'] = output['waypoints'][0]
    output['primitiveColliders'] = list(active_primitives(scene, level))
    write_manifest(destination, output)
    return output


def main():
    parser = argparse.ArgumentParser(description='Read original Night-Runners Prologue interior geometry locally.')
    parser.add_argument('archive', type=Path)
    parser.add_argument('legacy_directory', type=Path)
    parser.add_argument('additional_dependencies', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('--interior', choices=(*INTERIORS, 'both'), default='both')
    parser.add_argument('--geometry-only', action='store_true')
    args = parser.parse_args()
    selected = INTERIORS if args.interior == 'both' else [args.interior]
    with zipfile.ZipFile(args.archive) as archive:
        if 'garage' in selected:
            stage_garage_dependency(archive, args.additional_dependencies)
        assets = SourceAssets(archive, args.legacy_directory, args.additional_dependencies)
        for identifier in selected:
            directory = args.destination / INTERIORS[identifier][0]
            output = build_interior(assets, identifier, directory, with_materials=not args.geometry_only)
            print(json.dumps({
                'name': output['section'],
                'meshes': len(output['meshes']),
                'renderers': sum(row['kind'] == 'render' for row in output['instances']),
                'meshColliders': sum(row['kind'] == 'collision' for row in output['instances']),
                'primitiveColliders': len(output['primitiveColliders']),
                'materials': len(output.get('materials', [])),
                'textures': len(output.get('textures', [])),
            }), flush=True)


if __name__ == '__main__':
    main()
