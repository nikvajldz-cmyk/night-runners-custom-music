import argparse
import hashlib
import json
import os
import re
import shutil
import tempfile
import zipfile
from functools import cache
from importlib.metadata import version
from pathlib import Path, PurePosixPath

from build_koto_batch import build_selected_sectors, pick_sectors
from koto_sector_index import extract_sectors
from read_koto_section import DATA, SMALL_ZIP_ENTRY_LIMIT, SourceAssets, source_entry


SUPPORTED_UNITYPY = '1.25.4'
TESTED_DONOR_LAYOUT_SHA256 = '73e1df62d0434d27faeb731838113b943f9742f2f69448f5549f1fe31953baec'
TESTED_GLOBAL_MANAGER_SHA256 = '2e6b7c8067fd446dad5ad986306a1a57655b597dcb59d06f8a37188e88f68709'
DONOR_ENTRY = re.compile(
    r'globalgamemanagers(?:\.assets)?|resources\.assets(?:\.resS)?'
    r'|sharedassets[0-9]+\.assets(?:\.resS)?|level[0-9]+'
    r'|il2cpp_data/Metadata/global-metadata.dat|Resources/unity_builtin_extra',
    re.IGNORECASE,
)


def verified_entries(archive):
    manager_name = source_entry('globalgamemanagers').casefold()
    managers = [entry for entry in archive.infolist() if entry.filename.casefold() == manager_name
                or entry.filename.casefold().endswith('/' + manager_name)]
    if len(managers) != 1:
        raise ValueError('Ожидается исходный архив Prologue PATREON_1.139 с одной папкой данных игры.')
    prefix = managers[0].filename[:-len(manager_name)]
    data_prefix = (prefix + DATA + '/').casefold()
    entries = {}
    candidates = []
    for entry in archive.infolist():
        if entry.is_dir() or not entry.filename.casefold().startswith(data_prefix):
            continue
        inner = entry.filename[len(prefix):].casefold()
        if inner in entries:
            raise ValueError(f'Архив дублирует путь {inner}.')
        entries[inner] = entry
        relative = entry.filename[len(data_prefix):]
        if DONOR_ENTRY.fullmatch(relative):
            candidates.append((relative.casefold(), entry.file_size, entry.CRC))
    signature = json.dumps(sorted(candidates), separators=(',', ':')).encode('ascii')
    if hashlib.sha256(signature).hexdigest() != TESTED_DONOR_LAYOUT_SHA256:
        raise ValueError('Состав файлов карты отличается от проверенной сборки Prologue PATREON_1.139.')
    if hashlib.sha256(archive.read(managers[0])).hexdigest() != TESTED_GLOBAL_MANAGER_SHA256:
        raise ValueError('Файл globalgamemanagers отличается от проверенной сборки.')
    return entries


class PreparationSources(SourceAssets):
    def __init__(self, archive, entries, temporary_sources, available_sources=None):
        super().__init__(archive, available_sources or temporary_sources)
        self.entries = entries
        self.temporary_sources = temporary_sources

    @cache
    def source(self, name):
        entry, existing = super().source(name)
        if existing is not None or entry.file_size <= SMALL_ZIP_ENTRY_LIMIT:
            return entry, existing

        relative = PurePosixPath(name)
        if not relative.parts or '\\' in name or ':' in name or relative.is_absolute() or '..' in relative.parts:
            raise ValueError(f'Недопустимый путь к зависимости {name}.')
        temporary = self.temporary_sources.joinpath(*relative.parts)
        temporary.parent.mkdir(parents=True, exist_ok=True)
        print(f'Читаю зависимость {name} ({entry.file_size / 1024**2:.0f} МБ).', flush=True)
        with self.archive.open(entry) as incoming, temporary.open('xb') as output:
            shutil.copyfileobj(incoming, output, 8 * 1024 * 1024)
        if temporary.stat().st_size != entry.file_size:
            raise ValueError(f'Неполная зависимость {name}.')
        return entry, temporary

    def close_files(self):
        for item in self.environment.files.values():
            reader = getattr(item, 'reader', item)
            stream = getattr(reader, 'stream', None)
            if stream is not None:
                stream.close()


def write_content(archive, assets, directory, smoke):
    sectors = extract_sectors(assets)
    archive_name = Path(archive.filename).name
    center = next(sector for sector in sectors if sector['id'] == 'C1_AREA_2,3')
    index = {
        'schemaVersion': 1,
        'sourceArchiveName': archive_name,
        'sectors': sectors,
        'batches': {'kiba': [center['id'], *center['neighborIds']]},
    }
    directory.mkdir()
    (directory / 'koto-sector-index.json').write_text(
        json.dumps(index, ensure_ascii=False, indent=2) + '\n', encoding='utf-8',
    )
    selected = pick_sectors(index, 'all', [center['id']] if smoke else None)
    cache_directory = directory / 'sector-caches'
    build_selected_sectors(assets, selected, cache_directory)
    for sector in selected:
        manifest = json.loads((cache_directory / sector['id'] / 'manifest.json').read_text(encoding='utf-8'))
        if manifest['sectorId'] != sector['id'] or manifest['sourceArchiveName'] != archive_name:
            raise ValueError(f'Некорректный локальный манифест {sector["id"]}.')
    return len(selected)


def filesystem_path(path):
    value = str(path)
    if os.name != 'nt' or value.startswith('\\\\?\\'):
        return path
    if value.startswith('\\\\'):
        return Path('\\\\?\\UNC\\' + value[2:])
    return Path('\\\\?\\' + value)


def prepare(archive_path, destination, smoke, available_sources):
    if version('UnityPy') != SUPPORTED_UNITYPY:
        raise ValueError(f'Установи проверенный UnityPy {SUPPORTED_UNITYPY}.')
    destination = destination.resolve()
    target = filesystem_path(destination)
    if target.exists():
        raise FileExistsError(f'Папка уже существует. Укажи новый путь для кэша. {destination}')
    with zipfile.ZipFile(archive_path) as archive:
        entries = verified_entries(archive)
        target.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='.koto-local-', dir=target.parent) as work:
            workspace = Path(work)
            if workspace.parent != target.parent or not workspace.name.startswith('.koto-local-'):
                raise ValueError('Не удалось проверить расположение временной папки подготовки.')
            assets = PreparationSources(archive, entries, workspace / 'source-files', available_sources)
            try:
                finished = workspace / 'Content'
                count = write_content(archive, assets, finished, smoke)
            finally:
                assets.close_files()
            if target.exists():
                raise FileExistsError(f'Папка появилась во время подготовки. {destination}')
            finished.rename(target)
    return count


def main():
    parser = argparse.ArgumentParser(description='Подготавливает кэш Koto из локального архива Prologue PATREON_1.139.')
    parser.add_argument('archive', type=Path)
    parser.add_argument('destination', type=Path, help='Новая папка Content.')
    parser.add_argument('--smoke', action='store_true', help='Собирает стартовый сектор для проверки.')
    parser.add_argument('--existing-legacy', type=Path, help='Папка уже распакованных файлов Prologue.')
    args = parser.parse_args()
    try:
        count = prepare(args.archive, args.destination, args.smoke, args.existing_legacy)
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        parser.exit(1, f'{error}\n')
    print(f'Готово. Секторов {count}. Кэш {args.destination.resolve()}')


if __name__ == '__main__':
    main()
