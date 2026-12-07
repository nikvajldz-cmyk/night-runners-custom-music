import json
import math
from pathlib import Path, PurePosixPath

from UnityPy.helpers.MeshHelper import MeshHandler

from export_koto_lighting import pixel_bytes
from read_koto_section import sha256, write_packed


def local_asset(entry):
    return PurePosixPath(entry).name


def bc6h_bytes(width, height, mips):
    return sum(math.ceil(max(1, width >> i) / 4) * math.ceil(max(1, height >> i) / 4) * 16 for i in range(mips))


class BakeExporter:
    def __init__(self, assets, directory):
        self.assets = assets
        self.directory = directory
        self.slots = {}
        self.textures = {}
        self.directory.mkdir(parents=True)
        (directory / 'textures').mkdir()

    def lightmap_slot(self, scene_name, scene, index):
        if scene_name not in self.slots:
            settings = next((o.read_typetree() for o in scene.objects.values() if o.type.name == 'LightmapSettings'), None)
            if not settings or settings.get('m_LightmapsMode') != 0:
                raise ValueError(f'Original non-directional lightmaps missing for {scene_name}.')
            self.slots[scene_name] = settings['m_Lightmaps']
        source = self.slots[scene_name]
        if not 0 <= index < len(source):
            raise ValueError(f'Original lightmap slot out of range in {scene_name}.')
        row = source[index]
        if row['m_DirLightmap']['m_PathID'] or row['m_ShadowMask']['m_PathID']:
            raise ValueError(f'Unexpected directional channel in {scene_name}.')
        filename, obj = self.assets.external(scene_name, scene, row['m_Lightmap'])
        key = (filename, obj.path_id)
        if key in self.textures:
            return self.textures[key]

        texture = obj.read()
        raw = pixel_bytes(self.assets, texture)
        width, height, mips = texture.m_Width, texture.m_Height, texture.m_MipCount
        if obj.type.name != 'Texture2D' or texture.m_TextureFormat != 24 or texture.m_ColorSpace != 0 or not 1 <= mips <= 13:
            raise ValueError(f'Unexpected original lightmap encoding {filename}:{obj.path_id}.')
        if not 1 <= width <= 4096 or not 1 <= height <= 4096 or len(raw) != bc6h_bytes(width, height, mips):
            raise ValueError(f'Invalid original BC6H lightmap size {filename}:{obj.path_id}.')
        signature = sha256(raw)
        name = 'lm-' + signature[:24] + '.bc6'
        target = self.directory / 'textures' / name
        if not target.exists():
            target.write_bytes(raw)
        result = {'file': name, 'width': width, 'height': height, 'mips': mips,
                  'sourcePathId': str(obj.path_id), 'sourceSha256': signature}
        self.textures[key] = result
        return result

    def write_group(self, manifest_path):
        manifest = json.loads(manifest_path.read_text(encoding='utf-8'))
        mesh_rows = {row['id']: row for row in manifest['meshes']}
        destination = self.directory / manifest_path.parent.name
        destination.mkdir()
        uv_files = {}
        binding_rows = []
        missing_uv = 0
        for item in manifest['instances']:
            if item['kind'] != 'render':
                continue
            scene_name = local_asset(item['sourceEntry'])
            scene = self.assets.load(scene_name)
            owner_id = int(item['sourceObjectPathId'])
            source_owner = scene.objects[owner_id].read_typetree()
            renderer = next(obj for row in source_owner['m_Component']
                            if (obj := scene.objects[row['component']['m_PathID']]).type.name == 'MeshRenderer').read_typetree()
            index = renderer.get('m_LightmapIndex', 65535)
            if index >= 65534:
                continue

            mesh_id = item['meshId']
            if mesh_id not in uv_files:
                info = mesh_rows[mesh_id]
                source_mesh = self.assets.load(local_asset(info['sourceEntry'])).objects[int(info['sourcePathId'])]
                mesh = MeshHandler(source_mesh.read())
                mesh.process()
                values = mesh.m_UV1 or mesh.m_UV0
                if not values:
                    uv_files[mesh_id] = None
                else:
                    if len(values) != info['vertexCount'] or any(len(uv) < 2 or not all(map(math.isfinite, uv[:2])) for uv in values):
                        raise ValueError(f'Invalid original lightmap UVs for {source_mesh.path_id}.')
                    name = f'{mesh_id}.uv2-f32le'
                    write_packed(destination / name, 'f', (value for uv in values for value in uv[:2]))
                    uv_files[mesh_id] = name
            if uv_files[mesh_id] is None:
                missing_uv += 1
                continue
            offset = renderer['m_LightmapTilingOffset']
            binding_rows.append({'sourceEntry': item['sourceEntry'], 'sourceObjectPathId': item['sourceObjectPathId'],
                                 'meshId': mesh_id, 'scaleOffset': [offset[key] for key in 'xyzw'],
                                 'atlas': self.lightmap_slot(scene_name, scene, index)})
        output = {'schemaVersion': 1, 'bindings': binding_rows,
                  'uvFiles': {key: name for key, name in uv_files.items() if name is not None},
                  'skippedMissingUv': missing_uv}
        (destination / 'bakes.json').write_text(json.dumps(output, ensure_ascii=False, separators=(',', ':')) + '\n', encoding='utf-8')
        print(f'{manifest_path.parent.name}: {len(binding_rows)} renderer lightmaps; no UV {missing_uv}', flush=True)
        return len(binding_rows)


def export_koto_bakes(assets, sectors, interiors, play_directory, only=None):
    exporter = BakeExporter(assets, play_directory / 'lighting' / 'bakes')
    groups = sorted(list(sectors.glob('*/manifest.json')) + list(interiors.glob('*/manifest.json')))
    selection = [path for path in groups if not only or path.parent.name in only]
    if not selection or (only and len(selection) != len(only)):
        raise ValueError('The requested Koto lightmap groups are not present in the local geometry cache.')
    bindings = sum(exporter.write_group(path) for path in selection)
    return len(selection), bindings, len(exporter.textures)
