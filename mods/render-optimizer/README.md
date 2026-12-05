# Render Optimizer

Плагин для **NIGHT-RUNNERS PRIVATE ALPHA 3.3.8**, Windows x64, проверен на DirectX 11.

| Профиль | Для чего | Архив |
| --- | --- | --- |
| Quality 1.3.0 | Штатная графика и ускорение сложной сборки машин | [Скачать Quality](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/render-optimizer-v1.3.0/NIGHT-RUNNERS-3.3.8-Render-Optimizer-1.3.0-Quality.zip) |
| MaximumFps 1.2.0 | Меньше нагрузки от света, теней, трафика и отражений на слабых ПК | [Скачать MaximumFps](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/render-optimizer-v1.3.0/NIGHT-RUNNERS-3.3.8-Render-Optimizer-1.2.0-Maximum-FPS.zip) |

## Установка

1. Закройте игру. Требуется BepInEx 6 IL2CPP x64 с interop-сборками для 3.3.8.
2. Распакуйте выбранный архив рядом с `NIGHT-RUNNERS PRIVATE ALPHA.exe`. Оставьте одну копию `NR.RenderOptimizer.dll` в `BepInEx/plugins`.
3. Запустите игру. Строка `Graphics profile` в `BepInEx/LogOutput.log` показывает выбранный профиль.

Режим меняется параметром `Profile` в `BepInEx/config/nr.renderoptimizer.cfg`. Затем перезапустите игру. Масштаб рендера во всех профилях задаёт **Graphics → Render scale**.

## Quality

Игра использует свои параметры LOD, теней, освещения, зеркал, отражений, тумана, AO, облаков и текстур. Оптимизация работает во время пересборки кузова и салона. Она заранее исключает меши, где отсутствует искомый материал, а совпадения обрабатывает штатная функция. Состав меша, порядок подмешей и преобразования остаются штатными.

`[Loading] MeshCombine` включает ускорение пересборки. Если активен отдельный [Game Logic Optimizer](../game-logic-optimizer/), пересборку обрабатывает он. Производительность рендера и ускорение сборки моделей измеряются отдельно.

## MaximumFps

Доступен также через `Profile = MaximumFps` в 1.3.0. Для трафика раньше включаются упрощённые модели, урезаются дальность и количество дорогих источников света, оптимизируются зеркала и отражения. При остановке в свободной езде отражение на кузове обновляется реже, когда камера и машина стоят на месте. Видеовставки, выезд и смена сцен идут штатным путём.

## Сборка и авторство

Проект `mod/NR.RenderOptimizer.csproj` использует общий исходник [Game Logic Optimizer](../game-logic-optimizer/mod/MeshCombinePatches.cs). При сборке сохраняйте оба каталога. [Сборка всех модов](../../BUILDING.md).

Игра и её графические системы созданы [PLANET JEM](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/). Плагин использует [BepInEx](https://github.com/BepInEx/BepInEx), [HarmonyX](https://github.com/BepInEx/HarmonyX) и [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop). [Общее авторство](../../CREDITS.md).
