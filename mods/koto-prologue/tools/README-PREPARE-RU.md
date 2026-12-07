# Подготовка локального кэша Koto

Для Koto Prologue World на **NIGHT-RUNNERS Private Alpha 3.3.8**. Команда берёт данные из своего исходного ZIP **Prologue PATREON_1.139** и собирает 32 сектора свободной езды. Проверенный состав архива определяется по исходным файлам карты, поэтому имя ZIP можно менять.

## Подготовка на Windows

Понадобится **Python 3.12 x64**. Распакуй сборку рядом с EXE игры и открой PowerShell в её папке `Tools`.

```powershell
py -3.12 -m pip install -r .\requirements.txt
py -3.12 .\prepare_koto_content.py 'D:\Downloads\NIGHT-RUNNERS PROLOGUE_PATREON_1.139.zip' '..\BepInEx\plugins\KotoPrologue\Content'
```

Замени путь к ZIP на свой. Папку `Content` команда создаст сама. Готовый результат появится после записи всех секторов. Исходные зависимости, распакованные временно для обработки, очищаются после подготовки.

В `BepInEx/config/nr.prologue.world.cfg` укажи папку, в которой появились `koto-sector-index.json` и `sector-caches`. Для пути из команды выше настройка выглядит так.

```ini
[Map]
ContentDirectory = BepInEx/plugins/KotoPrologue/Content
```

Флаг `--smoke` подготавливает один стартовый сектор Южной Кибы для проверки команды. Для свободной езды по всей карте запускай команду без этого флага. Проверенная версия декодера — [UnityPy 1.25.4](https://pypi.org/project/UnityPy/1.25.4/).
