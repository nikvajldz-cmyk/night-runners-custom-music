import argparse
import json
import re
import zipfile
from pathlib import Path, PurePosixPath

from read_koto_section import SourceAssets, build_section, write_manifest


def ordered_ids(value):
    return list(dict.fromkeys(value))


def pick_sectors(index, batch, requested):
    sectors = {row['id']: row for row in index['sectors']}
    if requested:
        identifiers = ordered_ids(requested)
    elif batch == 'all':
        identifiers = list(sectors)
    else:
        identifiers = []
        if batch in ('both', 'kiba'):
            identifiers.extend(index['batches']['kiba'])
        if batch in ('both', 'arakawa'):
            identifiers.extend(index['batches']['arakawaBridgeDrag']['sectorIds'])
        identifiers = ordered_ids(identifiers)
    if not identifiers or any(identifier not in sectors for identifier in identifiers):
        raise ValueError('Selection contains no source sectors or an unknown sector ID.')
    return [sectors[identifier] for identifier in identifiers]


def specifications(sector):
    return [(PurePosixPath(item['sourceEntry']).name, item['name'],
             ('collision',) if item['role'] == 'collision' else ('render', 'collision'))
            for item in sector['scenes']]


def build_selected_sectors(assets, selected, destination, include_materials=True):
    for sector in selected:
        sector_id = sector['id']
        if not re.fullmatch(r'C1_AREA_[A-Z0-9,_-]+', sector_id):
            raise ValueError(f'Unsafe directory derived from sector ID: {sector_id}')
        sector_folder = destination / sector_id
        report = build_section(
            assets,
            sector_id,
            specifications(sector),
            sector_folder,
            include_materials=include_materials,
            include_spawn=sector_id == 'C1_AREA_2,3',
        )
        report['sectorId'] = sector_id
        write_manifest(sector_folder, report)
        print(f'{sector_id}: {len(report["meshes"])} meshes, {len(report["instances"])} instances', flush=True)


def main():
    parser = argparse.ArgumentParser(description='Stage selected original Koto sectors, one sector at a time.')
    parser.add_argument('archive', type=Path)
    parser.add_argument('legacy_directory', type=Path)
    parser.add_argument('index', type=Path)
    parser.add_argument('destination', type=Path)
    selection = parser.add_mutually_exclusive_group(required=True)
    selection.add_argument('--batch', choices=('kiba', 'arakawa', 'both', 'all'))
    selection.add_argument('--sector', action='append', help='Exact C1_AREA_* ID. May be supplied more than once.')
    parser.add_argument('--geometry-only', action='store_true')
    args = parser.parse_args()

    index = json.loads(args.index.read_text(encoding='utf-8'))
    if index['schemaVersion'] != 1 or index['sourceArchiveName'] != args.archive.name:
        raise ValueError('Zone index and supplied source archive do not match.')
    selected = pick_sectors(index, args.batch, args.sector)
    with zipfile.ZipFile(args.archive) as archive:
        build_selected_sectors(SourceAssets(archive, args.legacy_directory), selected, args.destination,
                               include_materials=not args.geometry_only)


if __name__ == '__main__':
    main()
