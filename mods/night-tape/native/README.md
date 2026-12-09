# Night Tape Studio 2.0.7 для BepInEx

Для **NIGHT-RUNNERS Private Alpha 3.3.12** на Windows x64. Нужны Direct3D 11 в режиме SDR и BepInEx 6 IL2CPP с interop для версии 3.3.12.

[Скачать Night Tape Studio 2.0.7](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12-tape-2.0.7/NIGHT-RUNNERS-3.3.12-Night-Tape-Studio-BepInEx-2.0.7.zip) · [Подготовить BepInEx и interop](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/tag/nr-3.3.12)

## Установка

1. Закройте игру. Если раньше использовали ReShade, уберите его прокси-DLL из папки игры. Обычно это `dxgi.dll`.
2. Распакуйте ZIP рядом с `NIGHT-RUNNERS PRIVATE ALPHA.exe`. DLL появится в `BepInEx/plugins/NightTapeStudio`.
3. Запустите игру в Direct3D 11. При необходимости добавьте игре параметр запуска `-force-d3d11`.
4. Нажмите **Delete**. В панели можно включать Night Trip, резкость, Night Tape Classic, Camcorder и Night Tape Studio. Стрелки меняют порядок эффектов. Нажатие на название открывает его настройки и пресеты.

Верхний список задаёт пресет всего кадра. **F8** меняет пресет выбранного эффекта. Выбор активного пресета или изменение ползунка включает выбранный слой. У каждого VHS-эффекта и Night Trip есть собственный **My Tape**. Панель сохраняет настройки и набор эффектов в `BepInEx/config/nr.nighttape.studio.cfg`.

**Защита HUD** обрабатывает кадр мира до наложения штатного интерфейса. Night Tape отдельно записывает мир и два штатных прохода HUD на чёрный и белый фон. Разница между ними даёт прозрачность, которую плагин использует при наложении HUD на обработанный мир. Буферы мира и HUD приводятся к ориентации итогового кадра Direct3D 11. Приборы и миникарта сохраняют исходную резкость и прозрачность. Индикатор передачи, панель Delete и область 3D-карточки соперника защищаются отдельно. **Рваные полосы VHS** управляют нижней полосой и короткими срывами строк всех VHS-эффектов.

На дороге эффекты применяются к кадру мира. В гараже **Delete** открывает живой предпросмотр рядом с настройками. Когда панель закрыта, гараж отображается штатно. Хранилище, пауза, фоторежим и переходы сохраняют штатные меню и анимации.

Часы перехода и надпись «Часов до рассвета» сохраняются до конца штатной анимации, даже если дорога уже появилась.

В **Drive View** можно настроить угол камеры в салоне до 110°, смещение внешней камеры, показ передачи, масштаб рендера, тени, отражения и AO. У Studio и Camcorder есть настройки цвета, света, ленты и зерна. У Camcorder также доступны детализация SD, отклик камеры, ореолы и смешивание полей.

Настройка `BlockDrivingControls` управляет блокировкой вождения, пока панель открыта. Для удаления закройте игру и уберите `BepInEx/plugins/NightTapeStudio/NR.NightTapeStudio.dll`.

## Запись в OBS

В свойствах источника **«Захват игры»** включите захват сторонних оверлеев. Если VHS по-прежнему пропадает в записи, выберите **«Захват окна»**, окно NIGHT-RUNNERS и метод **Windows 10 (1903 и новее)**. Проверьте результат на дороге. [Документация OBS](https://obsproject.com/kb/game-capture-source)

## Сборка

Из корня репозитория укажите путь к своей установке 3.3.12 с BepInEx и готовым interop.

```powershell
$game = 'D:\Games\NIGHT-RUNNERS-3.3.12'
dotnet build mods/night-tape/native/NightTapeStudio.csproj -c Release "-p:GameDir=$game"
```

Результат появится в `mods/night-tape/native/bin/Release/NR.NightTapeStudio.dll`.

## Авторы и компоненты

Шейдеры и пресеты адаптированы из [Night Tape](../), [Studio](../studio/), [Camcorder](../camcorder/), [Night Trip](../night-trip/) и [Drive View](../../drive-view/) из этого каталога. Для панели используется общий вспомогательный код Unity IMGUI. Плагин интегрируется с игрой через BepInEx, HarmonyX и Il2CppInterop. Нативный рендерер использует TerraFX.Interop.Windows и MonoMod.RuntimeDetour. [Авторы и сторонние компоненты](https://github.com/nikvajldz-cmyk/night-runners-custom-music/blob/nr-3.3.12-tape-2.0.7/CREDITS.md) · [TerraFX.Interop.Windows](https://github.com/terrafx/terrafx.interop.windows) · [MonoMod](https://github.com/MonoMod/MonoMod)
