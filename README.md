# Моды для NIGHT-RUNNERS 3.3.12

Моды для **NIGHT-RUNNERS Private Alpha 3.3.12** на Windows x64. В некоторых раздачах папка сборки названа **3.3.1.2**, в данных игры версия записана как **3.3.12**.

**[Скачать Night Tape Studio 2.2.8 с BepInEx и готовым interop · 65,6 МиБ](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12-tape-2.2.8/NR-3.3.12-NightTape-2.2.8-Weather-BepInEx.zip)**

В комплекте Night Tape Classic, Night Tape Studio, Camcorder, Night Trip, резкость, Drive View, дождь и зима. Только для **Private Alpha 3.3.12, Windows x64, Direct3D 11 SDR**. Остальные игровые моды в этот ZIP не входят.

1. Закройте игру. Если уже есть моды, сохраните копию загрузчика и папки BepInEx.
2. Для чистой установки распакуйте полный ZIP рядом с **NIGHT-RUNNERS PRIVATE ALPHA.exe**. Генерировать interop и устанавливать отдельный ReShade не нужно.
3. Если BepInEx с interop уже работает, [скачайте только плагин](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12-tape-2.2.8/NIGHT-RUNNERS-3.3.12-Night-Tape-Studio-BepInEx-2.2.8.zip) и замените NR.NightTapeStudio.dll. Оставьте одну копию плагина и отключите отдельный NightRain.
4. На Харуне откройте **Delete → Drive View → Погода** и выберите «Дождь» или «Зима». Для мокрых отражений неона включите подсветку машины и выставьте влажность дороги и «Отражения SSR» выше нуля.

[Релиз Night Tape Studio 2.2.8 с отражением неона](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/tag/nr-3.3.12-tape-2.2.8) · [Общий пак с Night Tape Studio 2.2.4](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/tag/nr-3.3.12-tape-2.2.4) · [Инструкция для общего пака](docs/all-mods/README-RU.txt) · [Отдельные моды для 3.3.12](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/tag/nr-3.3.12) · [Архив модов для 3.3.8](https://github.com/nikvajldz-cmyk/night-runners-custom-music/tree/d765fd2980e8ddc7551438f73f91200f21351902)

| Мод | Что меняет | Инструкция |
| --- | --- | --- |
| Custom Music 1.3.4 | MP3, OGG и WAV в штатном плеере, отдельные плейлисты для игровых ситуаций, перемешивание и отключение штатной музыки | [Custom Music](mods/custom-music/) |
| Any Spec 1.1.2 | Ослабляет ограничения автомобилей по Spec и комплектации в заездах на сходках | [Any Spec](mods/any-spec/) |
| Real Names 1.1.2 | Реальные названия машин, кузовов, двигателей, комплектаций и деталей, в том числе Autech 40th, NISMO 400R и Z-tune | [Real Names](mods/real-names/) |
| Game Logic Optimizer 1.1.0 | Ускоряет сборку больших моделей кузова и салона | [Game Logic Optimizer](mods/game-logic-optimizer/) |
| Render Optimizer 1.4.0 · Quality | Сохраняет штатное качество и использует оптимизацию сборки машин | [Render Optimizer](mods/render-optimizer/) |
| Render Optimizer 1.4.0 · MaximumFps | Снижает нагрузку от света, теней, трафика и отражений на слабых ПК | [Render Optimizer](mods/render-optimizer/) |
| Native HUD 1.2.1 | Настраивает чёткость интерфейса независимо от мира, использует отдельный проход HUD новой версии игры | [Native HUD](mods/native-hud/) |
| Drive View 1.1.1 | Раздельный FOV камер из салона и сзади, фиксированный FOV до 110°, передача в кокпите | [Drive View](mods/drive-view/) |
| Night Tape Studio 2.2.8 · BepInEx | Эффекты VHS, Camcorder и Night Trip в меню Delete, погода на Харуне, живой предпросмотр в гараже, настройки Drive View, VHS поверх мира с последующим наложением штатного HUD, защита 3D-карточки соперника | [Night Tape Studio для BepInEx](mods/night-tape/native/) |
| Night Tape 1.2.0 | Classic, Studio и Camcorder с VHS, шумом, мягкостью SD и настройкой через ReShade | [Night Tape](mods/night-tape/) |
| Night Trip 1.0.0 | Три пресета с цветовыми шлейфами, волнами и двоением кадра | [Night Trip](mods/night-tape/night-trip/) |

## Порядок установки

Для общей установки распакуйте ZIP рядом с EXE и следуйте `README-RU.txt`. Пак включает BepInEx и скрипт подготовки interop из собственной копии игры. Для установки отдельных модов используйте шаги ниже.

1. Распакуйте **BepInEx IL2CPP x64 для 3.3.12** в каталог игры и подготовьте interop из своей копии по инструкции в архиве. Для подготовки нужен .NET 10 SDK. Metadata v111 использовалась и в 3.3.8, а interop для 3.3.12 генерируется заново. [Скачать BepInEx](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12/NIGHT-RUNNERS-3.3.12-BepInEx-6-IL2CPP-x64.zip)
2. Закройте игру и распакуйте выбранные плагины в папку с `NIGHT-RUNNERS PRIVATE ALPHA.exe`. Сохраните свои пресеты и конфиги, если хотите перенести настройки.
3. Выберите один профиль Render Optimizer. Оба используют одну DLL и включают Game Logic Optimizer. Отдельный Game Logic можно использовать самостоятельно.
4. Для **Night Tape Studio 2.2.8** запустите игру через Direct3D 11. Откройте **Delete → Drive View → Погода** и выберите дождь или зиму. Отключите отдельный NightRain, если он установлен.
5. Для прежних пакетов Night Tape 1.2.0, Night Trip 1.0.0 и Drive View 1.1.1 нужен ReShade. [Установщик ReShade](https://reshade.me/)

[Сборка и правила выпусков](BUILDING.md) · [Авторы и сторонние наработки](CREDITS.md)

Репозиторий вырос из форка мода K4ice (skvich). История и оригинальная лицензия сохранены. [NR.CustomMusic K4ice](https://github.com/K4ice/NR.CustomMusic) · [MIT](mods/custom-music/LICENSE)
