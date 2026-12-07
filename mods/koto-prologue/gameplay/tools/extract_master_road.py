"""Export original master-scene collision omitted by sector-only streaming."""

import argparse
from pathlib import Path

from extract_roadside_tasks import ExtractedAssets
from read_koto_section import decode_mesh, pose_lookup, sha256, source_entry, write_manifest


ORIGINAL_ARCHIVE = 'NIGHT-RUNNERS PROLOGUE_PATREON_1.139.zip'
SCENE = 'level2'
COLLIDERS = ((15201, 15203, 59677, 'sharedassets2.assets', 700),)


def extract_master_road_from_assets(assets, output_directory):
    """Write a collider-only version 1 manifest from verified Prologue source assets."""
    output_directory = Path(output_directory)
    scene = assets.load(SCENE)
    transforms = pose_lookup(scene)
    output_directory.mkdir(parents=True, exist_ok=True)
    meshes, instances = [], []
    for expected_parent, owner_id, collider_id, expected_source, expected_mesh in COLLIDERS:
        owner = scene.objects[owner_id]
        collider = scene.objects[collider_id]
        fields = collider.read_typetree()
        if collider.type.name != 'MeshCollider' or fields['m_GameObject']['m_PathID'] != owner_id:
            raise ValueError(f'Master road source {collider_id} lost its original owner.')
        tree = owner.read_typetree()
        if not fields['m_Enabled'] or fields['m_IsTrigger'] or fields['m_Convex'] or tree['m_Layer'] != 17:
            raise ValueError(f'Master road source {collider_id} is not the expected solid road collider.')
        transform = next(
            scene.objects[component['component']['m_PathID']]
            for component in tree['m_Component']
            if scene.objects[component['component']['m_PathID']].type.name == 'Transform'
        )
        parent_ref = transform.read_typetree()['m_Father']
        parent = scene.objects[parent_ref['m_PathID']].read_typetree()
        if parent_ref['m_FileID'] or parent['m_GameObject']['m_PathID'] != expected_parent:
            raise ValueError(f'Master road source {collider_id} lost its original area root.')
        pose = transforms(transform.path_id)
        if not pose.active:
            raise ValueError(f'Master road source {collider_id} is inactive.')
        source, mesh = assets.external(SCENE, scene, fields['m_Mesh'])
        if source != expected_source or mesh.path_id != expected_mesh:
            raise ValueError(f'Master road source {collider_id} changed its original mesh reference.')
        mesh_id = f'master-collider-{collider_id}'
        decoded = decode_mesh(assets, source, mesh, mesh_id, output_directory)
        if decoded is None:
            raise ValueError(f'Master road source {collider_id} has an empty mesh.')
        meshes.append(decoded)
        instances.append({
            'kind': 'collision', 'name': tree['m_Name'], 'meshId': mesh_id,
            'sourceEntry': source_entry(SCENE), 'sourceObjectPathId': str(owner_id),
            'sourceObjectSha256': sha256(owner.get_raw_data()), 'sourceColliderPathId': str(collider_id),
            'sourceColliderSha256': sha256(collider.get_raw_data()), 'sourceLayer': tree['m_Layer'],
            'position': pose.position, 'rotation': pose.rotation, 'scale': pose.scale(),
            'convex': False, 'isTrigger': False,
        })
    manifest = {
        'schemaVersion': 1, 'section': 'master-road', 'sourceArchiveName': ORIGINAL_ARCHIVE,
        'scenes': [{'name': 'C1_1', 'sourceEntry': source_entry(SCENE)}],
        'meshes': meshes, 'instances': instances,
    }
    write_manifest(output_directory, manifest)
    return manifest


class ExtractedRoadAssets(ExtractedAssets):
    def __init__(self, directory, shared):
        super().__init__(directory, shared)
        self.decoded_meshes = {}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('donor_directory', type=Path)
    parser.add_argument('shared_assets', type=Path)
    parser.add_argument('destination', type=Path)
    options = parser.parse_args()
    extract_master_road_from_assets(ExtractedRoadAssets(options.donor_directory, options.shared_assets), options.destination)
