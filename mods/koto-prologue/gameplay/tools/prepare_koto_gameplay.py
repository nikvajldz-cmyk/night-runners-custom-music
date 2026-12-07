import argparse
import json
import tempfile
import zipfile
from importlib.metadata import version
from pathlib import Path

from build_koto_interiors import INTERIORS, build_interior
from export_koto_bakes import export_koto_bakes
from export_koto_lighting import export_koto_lighting
from export_tatsumi_layout import write_tatsumi_layout
from extract_koto_traffic import extract_koto_traffic
from extract_master_road import extract_master_road_from_assets
from extract_original_sprints import extract_original_sprints_from_assets
from extract_roadside_tasks import extract_roadside_from_assets
from prepare_koto_content import SUPPORTED_UNITYPY, PreparationSources, filesystem_path, verified_entries
from read_koto_section import source_entry


def add_gameplay(archive_path, content, upgrade=False):
    if version('UnityPy') != SUPPORTED_UNITYPY:
        raise ValueError(f'Установи проверенный UnityPy {SUPPORTED_UNITYPY}.')
    content = filesystem_path(content.resolve())
    index_path = content / 'koto-sector-index.json'
    index = json.loads(index_path.read_text(encoding='utf-8'))
    if index['schemaVersion'] != 1 or len(index['sectors']) != 32:
        raise ValueError('В папке Content должен лежать полный локальный кэш 32 секторов Кото.')
    if len(list((content / 'sector-caches').glob('*/manifest.json'))) != 32:
        raise ValueError('В исходном кэше не хватает дорожных секторов.')
    target = content / 'gameplay'
    if upgrade and not target.is_dir():
        raise FileNotFoundError(f'Для обновления нужна существующая папка {target}.')
    if not upgrade and target.exists():
        raise FileExistsError(f'Кэш игровых возможностей уже существует. {target}')
    with zipfile.ZipFile(archive_path) as archive, tempfile.TemporaryDirectory(prefix='.koto-gameplay-', dir=content) as work:
        staging = Path(work)
        if staging.parent != content or not staging.name.startswith('.koto-gameplay-'):
            raise ValueError('Не удалось проверить расположение временной папки подготовки.')
        entries = verified_entries(archive)
        assets = PreparationSources(archive, entries, staging / 'sources')
        finished = staging / 'gameplay'
        finished.mkdir()
        try:
            sprints = finished / 'koto-original-sprints.json'
            courses = extract_original_sprints_from_assets(assets, index, sprints)
            print(f'Оригинальные спринты: {len(courses)} записей', flush=True)
            if upgrade:
                sprints.replace(target / sprints.name)
                return
            lights = export_koto_lighting(assets, finished)
            print(f'Оригинальные источники света: {lights}', flush=True)
            extract_koto_traffic(assets, finished)
            extract_master_road_from_assets(assets, finished / 'master-road')
            extract_roadside_from_assets(assets, finished / 'koto-roadside-tasks.json')
            for identifier, info in INTERIORS.items():
                destination = finished / 'interior-caches' / info[0]
                build_interior(assets, identifier, destination, with_materials=True)
                print(f'Интерьер готов: {info[0]}', flush=True)
            managers = archive.read(entries[source_entry('globalgamemanagers.assets').casefold()])
            level = archive.read(entries[source_entry('level1').casefold()])
            write_tatsumi_layout(managers, level, finished / 'interior-caches' / 'C1_TATSUMI' / 'tatsumi-placement.json')
            groups, bindings, atlases = export_koto_bakes(assets, content / 'sector-caches', finished / 'interior-caches', finished)
            print(f'Карты света: {groups} групп, {bindings} объектов, {atlases} текстур', flush=True)
        finally:
            assets.close_files()
        if target.exists():
            raise FileExistsError(f'Кэш игровых возможностей появился во время подготовки. {target}')
        finished.rename(target)


def main():
    parser = argparse.ArgumentParser(description='Добавляет игровой кэш Кото к уже подготовленной карте 3.3.8.')
    parser.add_argument('archive', type=Path)
    parser.add_argument('content', type=Path, help='Существующая папка Content с 32 дорожными секторами.')
    parser.add_argument('--upgrade', action='store_true', help='Добавить оригинальные спринты в существующую папку gameplay.')
    args = parser.parse_args()
    try:
        add_gameplay(args.archive, args.content, args.upgrade)
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        parser.exit(1, f'{error}\n')
    print(f'Готово. Кэш {args.content.resolve() / "gameplay"}')


if __name__ == '__main__':
    main()
