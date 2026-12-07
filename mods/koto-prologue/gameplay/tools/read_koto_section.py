import argparse
import hashlib
import json
import math
import os
import shutil
import sys
import zipfile
import zlib
from array import array
from dataclasses import dataclass
from functools import cache
from pathlib import Path
from uuid import uuid4

from UnityPy.environment import Environment
from UnityPy.enums.MeshTopology import MeshTopology
from UnityPy.helpers.MeshHelper import MeshHandler


DATA = 'NIGHT-RUNNERS PROLOGUE PATREON_Data'
SECTIONS = {
    'tunnel': (
        ('level42', 'C1_AREA_TUNNEL_1,8', ('render',)),
        ('level72', 'C1_AREA_TUNNEL_1,8_COLLIDERS', ('collision',)),
    ),
    'kiba': (
        ('level13', 'C1_AREA_2,3', ('render', 'collision')),
        ('level33', 'C1_AREA_2,3_BUILDINGS', ('render', 'collision')),
        ('level63', 'C1_AREA_2,3_COLLIDERS', ('collision',)),
    ),
}
UNITY_AXES = ((1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0))
SMALL_ZIP_ENTRY_LIMIT = 32 * 1024 * 1024


def source_entry(name):
    return f'{DATA}/{name}'


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def crc32_file(path):
    checksum = 0
    with path.open('rb') as file:
        while block := file.read(8 * 1024 * 1024):
            checksum = zlib.crc32(block, checksum)
    return checksum


class SourceAssets:
    def __init__(self, archive, legacy_directory, additional_directory=None):
        self.archive = archive
        self.legacy_directory = legacy_directory
        self.additional_directory = additional_directory
        self.environment = Environment()
        self.entries = {entry.filename.casefold(): entry for entry in archive.infolist()}
        self.decoded_meshes = {}
        self.decoded_textures = {}

    @cache
    def source(self, name):
        entry = self.entries[source_entry(name).casefold()]
        legacy_file = self.legacy_directory / name
        if not legacy_file.is_file() and self.additional_directory is not None:
            legacy_file = self.additional_directory / name
        if legacy_file.is_file():
            if legacy_file.stat().st_size != entry.file_size or crc32_file(legacy_file) != entry.CRC:
                raise ValueError(f'Staged dependency is different from the archive: {name}')
            return entry, legacy_file
        return entry, None

    @cache
    def load(self, name):
        entry, legacy_file = self.source(name)
        if legacy_file:
            stream = legacy_file.open('rb')
            try:
                return self.environment.load_file(stream, name=name)
            except Exception:
                stream.close()
                raise
        if entry.file_size > SMALL_ZIP_ENTRY_LIMIT:
            raise FileNotFoundError(f'Stage just the source ZIP entry {entry.filename} before loading it.')
        return self.environment.load_file(self.archive.read(entry), name=name)

    def stream_span(self, name, offset, size):
        entry, legacy_file = self.source(name)
        if offset < 0 or size <= 0 or offset + size > entry.file_size:
            raise ValueError(f'Invalid asset stream range: {name} at {offset} + {size}.')
        with legacy_file.open('rb') if legacy_file else self.archive.open(entry) as stream:
            stream.seek(offset)
            data = stream.read(size)
        if len(data) != size:
            raise ValueError(f'Truncated asset stream: {name} at {offset} + {size}.')
        return data

    def external(self, scene_name, file, pointer):
        file_id = pointer['m_FileID']
        name = file.externals[file_id - 1].path if file_id else scene_name
        return name, self.load(name).objects[pointer['m_PathID']]


def xyz(value):
    return tuple(value[axis] for axis in 'xyz')


def xyzw(value):
    return tuple(value[axis] for axis in 'xyzw')


def dot(u, v):
    return sum(a * b for a, b in zip(u, v))


def cross(u, v):
    a, b, c = u
    x, y, z = v
    return (b * z - c * y, c * x - a * z, a * y - b * x)


def q_rotate(q, v):
    xyz_q = q[:3]
    first = cross(xyz_q, v)
    second = cross(xyz_q, first)
    return tuple(v[i] + 2 * (q[3] * first[i] + second[i]) for i in range(3))


def q_multiply(p, q):
    first = p[:3]
    second = q[:3]
    mixed = cross(first, second)
    imaginary = tuple(first[i] * q[3] + second[i] * p[3] + mixed[i] for i in range(3))
    return (*imaginary, p[3] * q[3] - dot(first, second))


def normalized(q):
    length = math.sqrt(dot(q, q))
    if not math.isfinite(length) or length == 0:
        raise ValueError('A scene transform had an invalid rotation.')
    return tuple(value / length for value in q)


@dataclass(frozen=True)
class Pose:
    position: tuple
    rotation: tuple
    columns: tuple
    active: bool

    def direction(self, vector):
        return tuple(sum(vector[j] * self.columns[j][i] for j in range(3)) for i in range(3))

    def compose(self, position, rotation, scale, active):
        moved = self.direction(position)
        basis = tuple(self.direction(q_rotate(rotation, axis)) for axis in UNITY_AXES)
        return Pose(
            tuple(self.position[i] + moved[i] for i in range(3)),
            normalized(q_multiply(self.rotation, rotation)),
            tuple(tuple(entry * scale[i] for entry in basis[i]) for i in range(3)),
            self.active and active,
        )

    def scale(self):
        vectors = tuple(q_rotate(self.rotation, axis) for axis in UNITY_AXES)
        lengths = tuple(dot(column, direction) for column, direction in zip(self.columns, vectors))
        for column, direction, length in zip(self.columns, vectors, lengths):
            if not all(math.isclose(c, d * length, rel_tol=2e-5, abs_tol=2e-5) for c, d in zip(column, direction)):
                raise ValueError('A source transform is sheared and would require its original hierarchy.')
        return lengths


ROOT_POSE = Pose((0, 0, 0), (0, 0, 0, 1), UNITY_AXES, True)


def pose_lookup(scene):
    @cache
    def world(transform_id):
        if transform_id == 0:
            return ROOT_POSE
        transform_obj = scene.objects[transform_id]
        if transform_obj.type.name != 'Transform':
            raise ValueError(f'Object {transform_id} is not a Transform.')
        transform = transform_obj.read_typetree()
        owner = scene.objects[transform['m_GameObject']['m_PathID']].read_typetree()
        parent = transform['m_Father']
        if parent['m_FileID']:
            raise ValueError('A source transform has an external parent.')
        return world(parent['m_PathID']).compose(
            xyz(transform['m_LocalPosition']),
            normalized(xyzw(transform['m_LocalRotation'])),
            xyz(transform['m_LocalScale']),
            owner['m_IsActive'],
        )

    return world


def unused_lod_renderers(scene, components, groups):
    with_geometry = {
        values['MeshRenderer'][0] for values in components.values()
        if 'MeshRenderer' in values and 'MeshFilter' in values
        and values['MeshFilter'][1]['m_Mesh']['m_PathID']
    }
    all_ids, keep = set(), set()
    for group in groups:
        levels = []
        for level in group['m_LODs']:
            renderer_ids = set()
            for item in level['renderers']:
                reference = item['renderer']
                if reference['m_FileID']:
                    raise ValueError(f'LODGroup in {scene.name} has an external renderer.')
                if reference['m_PathID']:
                    renderer_ids.add(reference['m_PathID'])
            levels.append(renderer_ids)
        for level in levels:
            all_ids.update(level)
        keep.update(next((level for level in levels if level & with_geometry), set()))
    return all_ids - keep


def is_builtin_cube(scene, pointer):
    return (
        pointer['m_PathID'] == 10202 and pointer['m_FileID'] != 0
        and scene.externals[pointer['m_FileID'] - 1].path.casefold() == 'library/unity default resources'
    )


def scene_instances(assets, name, kind, include_materials=False, separate_builtin_cubes=False):
    scene = assets.load(name)
    objects = {}
    components = {}
    lod_groups = []
    for obj in scene.objects.values():
        kind_name = obj.type.name
        if kind_name == 'GameObject':
            objects[obj.path_id] = obj
        elif kind_name in ('Transform', 'MeshFilter', 'MeshRenderer', 'MeshCollider'):
            fields = obj.read_typetree()
            object_id = fields['m_GameObject']['m_PathID']
            components.setdefault(object_id, {})[kind_name] = (obj.path_id, fields)
        elif kind == 'render' and kind_name == 'LODGroup':
            group = obj.read_typetree()
            if group.get('m_Enabled', True):
                lod_groups.append(group)

    excluded_renderers = unused_lod_renderers(scene, components, lod_groups)
    world = pose_lookup(scene)
    for object_id, fields in sorted(components.items()):
        if kind == 'render':
            if not ('MeshRenderer' in fields and 'MeshFilter' in fields):
                continue
            if not fields['MeshRenderer'][1]['m_Enabled'] or fields['MeshRenderer'][0] in excluded_renderers:
                continue
            renderer = fields['MeshRenderer'][1]
            if renderer.get('m_StaticBatchInfo', {}).get('subMeshCount', 0):
                raise ValueError(f'Static batch in {name}:{object_id} requires explicit slicing.')
            mesh_ref = fields['MeshFilter'][1]['m_Mesh']
        else:
            if 'MeshCollider' not in fields or not fields['MeshCollider'][1]['m_Enabled']:
                continue
            collider = fields['MeshCollider'][1]
            mesh_ref = collider['m_Mesh']
            if separate_builtin_cubes and is_builtin_cube(scene, mesh_ref):
                continue
        if not mesh_ref['m_PathID']:
            continue
        pose = world(fields['Transform'][0])
        if not pose.active:
            continue

        source_name, mesh_obj = assets.external(name, scene, mesh_ref)
        game_object = objects[object_id]
        owner = game_object.read_typetree()
        instance = {
            'name': owner['m_Name'],
            'kind': kind,
            'sourceLayer': owner['m_Layer'],
            'position': pose.position,
            'rotation': pose.rotation,
            'scale': pose.scale(),
            'sourceEntry': source_entry(name),
            'sourceObjectPathId': str(object_id),
            'sourceObjectSha256': sha256(game_object.get_raw_data()),
        }
        if kind == 'render' and include_materials:
            instance['materialPointers'] = renderer['m_Materials']
        if kind == 'collision':
            instance['sourceColliderPathId'] = str(fields['MeshCollider'][0])
            instance['convex'] = collider['m_Convex']
            instance['isTrigger'] = collider['m_IsTrigger']
        yield source_name, mesh_obj, instance


def kiba_spawn(assets):
    scene = assets.load('level2')
    transform_id = 43801
    object_id = 15206
    transform = scene.objects[transform_id]
    owner = scene.objects[object_id]
    if transform.read_typetree()['m_GameObject']['m_PathID'] != object_id:
        raise ValueError('South Kiba spawn is no longer attached to the original exit object.')
    pose = pose_lookup(scene)(transform_id)
    return {
        'name': owner.read_typetree()['m_Name'],
        'position': pose.position,
        'rotation': pose.rotation,
        'sourceAffineBasis': pose.columns,
        'sourceEntry': source_entry('level2'),
        'sourceObjectPathId': str(object_id),
        'sourceTransformPathId': str(transform_id),
        'sourceTransformSha256': sha256(transform.get_raw_data()),
    }


def temporary_sibling(path):
    return path.with_name(f'.koto-{uuid4().hex[:12]}.tmp')


def write_packed(path, typecode, data):
    packed = array(typecode, data)
    if packed.itemsize != 4:
        raise RuntimeError('32-bit host array types are required.')
    if sys.byteorder != 'little':
        packed.byteswap()
    temporary = temporary_sibling(path)
    try:
        with temporary.open('xb') as file:
            packed.tofile(file)
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def reuse_file(previous, target):
    if previous.resolve() == target.resolve():
        return
    temporary = temporary_sibling(target)
    try:
        try:
            os.link(previous, temporary)
        except OSError:
            shutil.copyfile(previous, temporary)
        temporary.replace(target)
    finally:
        temporary.unlink(missing_ok=True)


def decode_mesh(assets, source_name, obj, mesh_id, destination, include_attributes=False):
    mesh_key = (source_name, obj.path_id, include_attributes)
    reused = assets.decoded_meshes.get(mesh_key)
    if reused:
        previous, previous_entry = reused
        result = dict(previous_entry, id=mesh_id)
        for name, value in previous_entry.items():
            if name.endswith('File'):
                target_name = value.replace(previous_entry['id'], mesh_id, 1)
                reuse_file(previous / value, destination / target_name)
                result[name] = target_name
        return result
    if obj.type.name != 'Mesh':
        raise ValueError(f'Non-Mesh object behind pointer {source_name}:{obj.path_id}')
    mesh = obj.read()
    if mesh.m_StreamData and mesh.m_StreamData.path:
        stream = mesh.m_StreamData
        mesh.m_VertexData.m_DataSize = assets.stream_span(Path(stream.path).name, stream.offset, stream.size)
        stream.path = ''

    parsed = MeshHandler(mesh)
    parsed.process()
    vertices = parsed.m_Vertices
    if not vertices and not parsed.m_VertexCount and not any(sub.indexCount for sub in mesh.m_SubMeshes):
        return None
    if not vertices or len(vertices) != parsed.m_VertexCount:
        raise ValueError(f'Invalid vertices in mesh {source_name}:{obj.path_id}.')
    if any(len(point) != 3 or not all(map(math.isfinite, point)) for point in vertices):
        raise ValueError(f'A source mesh has invalid positions: {source_name}:{obj.path_id}')

    groups = parsed.get_triangles()
    indices = []
    submeshes = []
    for submesh, triangles in zip(mesh.m_SubMeshes, groups, strict=True):
        if submesh.topology != MeshTopology.Triangles or submesh.indexCount != 3 * len(triangles):
            raise ValueError(f'Expected native triangle submesh in {source_name}:{obj.path_id}')
        base = submesh.baseVertex or 0
        submeshes.append({'startIndex': len(indices), 'indexCount': submesh.indexCount})
        indices.extend(index + base for triangle in triangles for index in triangle)
    if not indices or min(indices) < 0 or max(indices) >= len(vertices):
        raise ValueError(f'Invalid triangle indices in mesh {source_name}:{obj.path_id}.')

    position_file = f'{mesh_id}.positions-f32le'
    index_file = f'{mesh_id}.triangles-i32le'
    write_packed(destination / position_file, 'f', (c for point in vertices for c in point))
    write_packed(destination / index_file, 'i', indices)
    entry = {
        'id': mesh_id,
        'name': mesh.m_Name,
        'sourceEntry': source_entry(source_name),
        'sourcePathId': str(obj.path_id),
        'sourceSha256': sha256(obj.get_raw_data()),
        'vertexCount': len(vertices),
        'indexCount': len(indices),
        'positionFile': position_file,
        'indexFile': index_file,
    }
    if include_attributes:
        entry['submeshes'] = submeshes
        for prefix, attribute, columns in (
            ('normal', parsed.m_Normals, 3),
            ('uv0', parsed.m_UV0, 2),
            ('color', parsed.m_Colors, 4),
        ):
            if not attribute:
                continue
            if len(attribute) != len(vertices) or any(len(value) < columns for value in attribute):
                raise ValueError(f'Invalid {prefix} attribute length in mesh {source_name}:{obj.path_id}.')
            values = [channel for value in attribute for channel in value[:columns]]
            if not all(map(math.isfinite, values)):
                raise ValueError(f'Invalid {prefix} component in mesh {source_name}:{obj.path_id}.')
            path = f'{mesh_id}.{prefix}-f32le'
            write_packed(destination / path, 'f', values)
            entry[prefix + 'File'] = path
    assets.decoded_meshes[mesh_key] = (destination, entry)
    return entry


class SourceMaterials:
    def __init__(self, assets, destination):
        self.assets = assets
        self.destination = destination
        self.materials = {}
        self.textures = {}

    def texture_id(self, material_source, material_file, texture_env):
        if not texture_env or not texture_env['m_Texture']['m_PathID']:
            return ''
        source, obj = self.assets.external(material_source, material_file, texture_env['m_Texture'])
        key = (source, obj.path_id)
        if key in self.textures:
            return self.textures[key]['id']
        texture_id = f'texture-{len(self.textures):03d}'
        png = f'{texture_id}.png'
        reused = self.assets.decoded_textures.get(key)
        if reused:
            previous, previous_entry = reused
            reuse_file(previous / previous_entry['pngFile'], self.destination / png)
            self.textures[key] = dict(previous_entry, id=texture_id, pngFile=png)
            return texture_id
        if obj.type.name != 'Texture2D':
            raise ValueError(f'Material property points to unsupported texture object {source}:{obj.path_id}.')
        texture = obj.read()
        original_data = texture.image_data
        stream = texture.m_StreamData
        if not original_data and stream and stream.path:
            stream_name = Path(stream.path).name
            original_data = self.assets.stream_span(stream_name, stream.offset, stream.size)
            texture.image_data = original_data
        if not original_data:
            raise ValueError(f'Texture has no pixel stream: {source}:{obj.path_id}.')
        image = texture.image.convert('RGBA')
        if image.size != (texture.m_Width, texture.m_Height):
            raise ValueError(f'Decoded texture size differs: {source}:{obj.path_id}.')
        png_path = self.destination / png
        temporary = temporary_sibling(png_path)
        try:
            image.save(temporary, format='PNG')
            temporary.replace(png_path)
        finally:
            temporary.unlink(missing_ok=True)
        details = {
            'id': texture_id,
            'name': texture.m_Name,
            'sourceEntry': source_entry(source),
            'sourcePathId': str(obj.path_id),
            'sourceSha256': sha256(obj.get_raw_data()),
            'originalPixelBytesSha256': sha256(original_data),
            'pngFile': png,
            'width': image.width,
            'height': image.height,
            'colorSpace': texture.m_ColorSpace,
        }
        if stream and stream.path:
            details['sourceStreamEntry'] = source_entry(Path(stream.path).name)
            details['sourceStreamOffset'] = stream.offset
            details['sourceStreamSize'] = stream.size
        self.textures[key] = details
        self.assets.decoded_textures[key] = (self.destination, details)
        return texture_id

    def material_id(self, scene_name, scene, pointer):
        if not pointer['m_PathID']:
            return ''
        source, obj = self.assets.external(scene_name, scene, pointer)
        key = (source, obj.path_id)
        if key in self.materials:
            return self.materials[key]['id']
        if obj.type.name != 'Material':
            raise ValueError(f'Renderer points to non-Material object {source}:{obj.path_id}.')

        material = obj.read_typetree()
        values = material['m_SavedProperties']
        colors = dict(values['m_Colors'])
        floats = dict(values['m_Floats'])
        texture_envs = dict(values['m_TexEnvs'])
        base_env = texture_envs.get('_BaseMap') or texture_envs.get('_MainTex')
        emission_env = texture_envs.get('_EmissionMap')
        material_file = obj.assets_file
        shader_name = ''
        if material['m_Shader']['m_PathID']:
            shader_source, shader = self.assets.external(source, material_file, material['m_Shader'])
            if shader.type.name != 'Shader':
                raise ValueError(f'Unexpected shader object {shader_source}:{shader.path_id}.')
            tree = shader.read_typetree(check_read=False)
            shader_name = tree.get('m_ParsedForm', {}).get('m_Name') or tree.get('m_Name', '')

        rgba = colors.get('_BaseColor') or colors.get('_Color') or dict.fromkeys('rgba', 1.0)
        emission = colors.get('_EmissionColor') or dict.fromkeys('rgba', 0.0)
        material_id = f'material-{len(self.materials):03d}'
        self.materials[key] = {
            'id': material_id,
            'name': material['m_Name'],
            'sourceEntry': source_entry(source),
            'sourcePathId': str(obj.path_id),
            'sourceSha256': sha256(obj.get_raw_data()),
            'shaderName': shader_name,
            'baseColor': [rgba[channel] for channel in 'rgba'],
            'baseTextureId': self.texture_id(source, material_file, base_env),
            'textureScale': [base_env['m_Scale'][axis] for axis in 'xy'] if base_env else [1.0, 1.0],
            'textureOffset': [base_env['m_Offset'][axis] for axis in 'xy'] if base_env else [0.0, 0.0],
            'emissionColor': [emission[channel] for channel in 'rgba'],
            'emissionTextureId': self.texture_id(source, material_file, emission_env),
            'renderQueue': material['m_CustomRenderQueue'],
            'surfaceMode': floats.get('_Mode', 0.0),
            'cutoff': floats.get('_Cutoff', 0.5),
        }
        return material_id


def build_section(assets, section, specifications, destination, include_materials=False,
                  include_spawn=False, separate_builtin_cubes=False):
    destination.mkdir(parents=True, exist_ok=True)
    mesh_by_source = {}
    instances = []
    empty_mesh_instances = []
    scenes = []
    materials = SourceMaterials(assets, destination) if include_materials else None
    for scene_name, scene_id, kinds in specifications:
        entry = source_entry(scene_name)
        zip_entry, _ = assets.source(scene_name)
        scenes.append({'name': scene_id, 'sourceEntry': entry, 'sourceSha256': sha256(assets.archive.read(zip_entry))})
        for kind in kinds:
            for asset_name, obj, instance in scene_instances(
                assets, scene_name, kind, include_materials, separate_builtin_cubes,
            ):
                mesh_key = (asset_name, obj.path_id)
                if mesh_key not in mesh_by_source:
                    mesh_id = f'mesh-{len(mesh_by_source):03d}'
                    mesh_by_source[mesh_key] = decode_mesh(
                        assets, asset_name, obj, mesh_id, destination, include_materials,
                    )
                entry = mesh_by_source[mesh_key]
                if entry is None:
                    instance.pop('materialPointers', None)
                    instance['sourceMeshEntry'] = source_entry(asset_name)
                    instance['sourceMeshPathId'] = str(obj.path_id)
                    empty_mesh_instances.append(instance)
                    continue
                instance['meshId'] = entry['id']
                if materials and kind == 'render':
                    material_slots = instance.pop('materialPointers')
                    scene = assets.load(scene_name)
                    instance['materialIds'] = [materials.material_id(scene_name, scene, pointer) for pointer in material_slots]
                instances.append(instance)

    for kind in ('render', 'collision'):
        if not any(instance['kind'] == kind for instance in instances):
            raise ValueError(f'No {kind} instances were decoded.')
    report = {
        'schemaVersion': 1,
        'section': section,
        'sourceArchiveName': Path(assets.archive.filename).name,
        'scenes': scenes,
        'meshes': [row for row in mesh_by_source.values() if row is not None],
        'instances': instances,
    }
    if include_spawn:
        report['spawn'] = kiba_spawn(assets)
    if empty_mesh_instances:
        report['emptyMeshInstances'] = empty_mesh_instances
    if materials:
        report['materials'] = list(materials.materials.values())
        report['textures'] = list(materials.textures.values())
    return report


def write_manifest(destination, document):
    target = destination / 'manifest.json'
    temporary = temporary_sibling(target)
    try:
        temporary.write_text(json.dumps(document, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
        temporary.replace(target)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description='Read exact Koto geometry from a local Prologue archive.')
    parser.add_argument('archive', type=Path)
    parser.add_argument('legacy_directory', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('--section', choices=tuple(SECTIONS), default='tunnel')
    parser.add_argument('--materials', action='store_true', help='Read local textures and material metadata.')
    args = parser.parse_args()
    with zipfile.ZipFile(args.archive) as archive:
        assets = SourceAssets(archive, args.legacy_directory)
        report = build_section(assets, args.section, SECTIONS[args.section], args.destination, args.materials, args.section == 'kiba')
    write_manifest(args.destination, report)
    print(f'{len(report["meshes"])} source meshes and {len(report["instances"])} instances in {args.destination}')


if __name__ == '__main__':
    main()
