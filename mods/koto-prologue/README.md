# Koto Prologue World 0.1.0 Preview

Свет, трафик, гараж и заезды доступны в отдельной [версии 0.2.0 Gameplay Preview](gameplay/).

Переход между **Mount Haruna (Тоге)** и **Koto City** из оригинального пролога внутри одной запущенной **NIGHT-RUNNERS Private Alpha 3.3.8**. Мод переносит текущую машину в South Kiba, подгружает дорожные сектора из локального кэша и сохраняет точку для возврата на Харуну.

[Скачать установочный ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/koto-prologue-v0.1.0-preview/NIGHT-RUNNERS-3.3.8-Koto-Prologue-F7-Preview.zip) · [Инструкция по подготовке кэша](tools/README-PREPARE-RU.md)

## Установка

Понадобятся Windows x64, собственная копия игры **3.3.8** с рабочим **BepInEx 6 IL2CPP x64** и interop для metadata v111, а также исходный ZIP **Prologue PATREON 1.139**. Для подготовки кэша нужен **Python 3.12 x64**.

1. Закройте игру и распакуйте ZIP релиза рядом с `NIGHT-RUNNERS PRIVATE ALPHA.exe`.
2. Откройте PowerShell в распакованной папке `Tools` и выполните команды, подставив свой путь к архиву пролога.

   ```powershell
   py -3.12 -m pip install -r .\requirements.txt
   py -3.12 .\prepare_koto_content.py 'D:\Downloads\NIGHT-RUNNERS PROLOGUE_PATREON_1.139.zip' '..\BepInEx\plugins\KotoPrologue\Content'
   ```

3. Войдите в карьеру, выедьте на дорогу Харуны, остановитесь и нажмите **F7**. Чтобы вернуться, остановитесь в Кото и нажмите **F7** снова.

В `BepInEx/config/nr.prologue.switch.cfg` можно изменить клавишу. Если кэш подготовлен в другом месте, укажите его путь в `BepInEx/config/nr.prologue.world.cfg`. Запись `KOTO GEOMETRY ready` в `BepInEx/LogOutput.log` подтверждает, что стартовый сектор доступен.

## Что входит в эту сборку

Свободная езда по Кото, подгрузка 32 секторов и возврат на прежнее место на Харуне. Переход в обе стороны проверен в игре на той же машине. Запись в штатный сейв приостанавливается на время визита в Кото и возобновляется после возврата. Заезды, покупка гаража и взаимодействия на Tatsumi PA в версии Preview недоступны.

Архив релиза содержит плагин, настройки, инструкцию и скрипты подготовки кэша. Исходный пролог и его игровые данные каждый подготавливает локально из своей копии.

## Сборка и авторство

Исходники плагина находятся в [`mod`](mod/). Для сборки из корня репозитория укажите путь к копии игры с подготовленным interop.

```powershell
$game = 'D:\Games\NIGHT-RUNNERS-3.3.8'
dotnet build mods/koto-prologue/mod/NR.PrologueWorld.csproj -c Release "-p:GameDir=$game"
```

Готовая DLL появится в `mods/koto-prologue/mod/bin/Release/net6.0/NR.PrologueWorld.dll`.

NIGHT-RUNNERS, мир и оригинальные ассеты созданы **PLANET JEM**. Плагин использует **BepInEx**, **HarmonyX** и **Il2CppInterop**. Локальный импорт использует **UnityPy от K0lb3 и участников проекта**, версия 1.25.4. [Авторы и сторонние компоненты](../../CREDITS.md)
