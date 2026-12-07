import json
import math
from pathlib import Path

from PIL import Image
from UnityPy.enums.BuildTarget import BuildTarget
from UnityPy.export.Texture2DConverter import parse_image_data

from read_koto_section import pose_lookup, sha256


def rgba(source):
    return [source[channel] for channel in 'rgba']


def pixel_bytes(assets, texture):
    data = texture.image_data
    stream = texture.m_StreamData
    if not data and stream and stream.path:
        data = assets.stream_span(Path(stream.path).name, stream.offset, stream.size)
    if not data:
        raise ValueError(f'Missing original texture bytes for {texture.m_Name}.')
    return data


def light_points(assets, scene_id):
    scene = assets.load(scene_id)
    poses = pose_lookup(scene)
    for handle in scene.objects.values():
        if handle.type.name != 'Light':
            continue
        light = handle.read_typetree()
        if not light['m_Enabled'] or light['m_Lightmapping'] != 4 or light['m_Type'] not in (0, 2):
            continue
        owner = scene.objects[light['m_GameObject']['m_PathID']].read_typetree()
        transform = next(obj for component in owner['m_Component']
                         if (obj := scene.objects[component['component']['m_PathID']]).type.name in ('Transform', 'RectTransform'))
        pose = poses(transform.path_id)
        if not pose.active:
            continue
        shadow = light['m_Shadows']
        yield {
            'name': owner['m_Name'], 'id': str(handle.path_id), 'type': light['m_Type'],
            'position': pose.position, 'rotation': pose.rotation, 'color': rgba(light['m_Color']),
            'intensity': light['m_Intensity'], 'range': light['m_Range'], 'spotAngle': light['m_SpotAngle'],
            'cullingMask': light['m_CullingMask']['m_Bits'] & 0xffffffff,
            'shadowType': shadow['m_Type'], 'shadowStrength': shadow['m_Strength'],
            'shadowBias': shadow['m_Bias'], 'shadowNormalBias': shadow['m_NormalBias'],
            'shadowNearPlane': shadow['m_NearPlane'],
        }


def dxt1_faces(assets, obj):
    cubemap = obj.read()
    data = pixel_bytes(assets, cubemap)
    size = cubemap.m_Width
    if obj.type.name != 'Cubemap' or cubemap.m_ImageCount != 6 or cubemap.m_TextureFormat != 10 or size != cubemap.m_Height:
        raise ValueError('Expected original six-face DXT1 sky cubemap.')
    mips = [max(1, size >> level) for level in range(cubemap.m_MipCount)]
    lengths = [math.ceil(mip / 4) ** 2 * 8 for mip in mips]
    stride = sum(lengths)
    if len(data) != stride * 6:
        raise ValueError('Original sky cubemap byte count differs from its face/mipmap layout.')
    level = next(index for index, mip in enumerate(mips) if mip <= 1024)
    offset = sum(lengths[:level])
    for side in range(6):
        start = side * stride + offset
        yield parse_image_data(data[start:start + lengths[level]], mips[level], mips[level], 10,
                               (2018, 4, 26, 1), BuildTarget.StandaloneWindows64, flip=True).convert('RGB')


def export_sky(assets, directory, scene, settings):
    source, obj = assets.external('level2', scene, settings['m_SkyboxMaterial'])
    props = obj.read_typetree()['m_SavedProperties']
    textures = dict(props['m_TexEnvs'])
    numbers = dict(props['m_Floats'])
    colors = dict(props['m_Colors'])
    _, first = assets.external(source, obj.assets_file, textures['_Tex']['m_Texture'])
    _, second = assets.external(source, obj.assets_file, textures['_Tex2']['m_Texture'])
    amount = numbers['_BlendCubemaps']
    faces = []
    for index, (a, b) in enumerate(zip(dxt1_faces(assets, first), dxt1_faces(assets, second), strict=True)):
        face = f'sky-{index}.png'
        Image.blend(a, b, amount).save(directory / face)
        faces.append(face)
    return {'faces': faces, 'exposure': numbers['_Exposure'], 'rotation': numbers['_Rotation'],
            'tint': rgba(colors['_Tint']), 'sourceSha256': sha256(obj.get_raw_data())}


def export_koto_lighting(assets, content):
    directory = content / 'lighting'
    directory.mkdir(exist_ok=False)
    scene = assets.load('level2')
    settings = next(obj.read_typetree() for obj in scene.objects.values() if obj.type.name == 'RenderSettings')
    document = {
        'schemaVersion': 1,
        'ambientSky': rgba(settings['m_AmbientSkyColor']),
        'ambientEquator': rgba(settings['m_AmbientEquatorColor']),
        'ambientGround': rgba(settings['m_AmbientGroundColor']),
        'ambientIntensity': settings['m_AmbientIntensity'],
        'ambientMode': settings['m_AmbientMode'],
        'reflectionIntensity': settings['m_ReflectionIntensity'],
        'sky': export_sky(assets, directory, scene, settings),
        'world': list(light_points(assets, 'level2')),
        'garage': list(light_points(assets, 'level3')),
        'tatsumi': list(light_points(assets, 'level1')),
    }
    (directory / 'lighting.json').write_text(json.dumps(document, ensure_ascii=False, separators=(',', ':')) + '\n', encoding='utf-8')
    return {name: len(document[name]) for name in ('world', 'garage', 'tatsumi')}
