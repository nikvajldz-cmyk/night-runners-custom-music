# Drive View 1.0.0

Управление камерой и графикой из панели ReShade для **NIGHT-RUNNERS Private Alpha 3.3.8** на Windows x64. Плагин BepInEx связывает сохранённые настройки пресета с игрой. В кокпите справа внизу отображается `R`, `N` или номер текущей передачи.

[Скачать ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/drive-view-v1.0.0/NIGHT-RUNNERS-3.3.8-Drive-View-1.0.0.zip)

## Установка

1. Установите **BepInEx 6 IL2CPP x64** с interop для 3.3.8 и **ReShade 6.8**. Для ReShade выберите DirectX 10/11/12 и `NIGHT-RUNNERS PRIVATE ALPHA.exe`. [Установщик ReShade](https://reshade.me/)
2. Закройте игру и распакуйте ZIP в папку с EXE. В архив включены оба шейдера и готовый пресет.
3. Запустите игру. В ReShade на вкладке **Home** выберите `NightTapeCamera/02-Drive-View.ini`. Панель открывается по **Home** или назначенной в **Settings → Overlay key** клавише **Delete**.
4. Отключите **Performance Mode** для редактирования ползунков. Включите **Auto Save** во вкладке **Settings** или сохраняйте пресет вручную. Игра подхватывает сохранённые значения примерно за секунду.

## Настройки

- **Cockpit FOV** и **Chase FOV** добавляют до 25° к штатному вертикальному углу обзора. Ползунок Chase действует на обе камеры сзади. Значение `0` возвращает штатный угол.
- **Show current gear in cockpit** включает индикатор передачи машины игрока в режиме кокпита.
- **Render scale**, **Shadows**, **Reflections** и **Ambient occlusion** используют штатные настройки графики. Доступность зависит от профиля игры. **Game setting** возвращает управление выбранным параметром игре.
- **Night Tape Camcorder** управляет мягкостью, светом, цветом и лентой. **Drive View · Extra detail** добавляет регулируемую резкость перед Camcorder и по умолчанию выключен.

Камеру и индикатор можно оставить с обычной картинкой, выключив оба видеоэффекта. Выключение **Drive View · Game settings** возвращает камеру и графику к штатным настройкам.

## Сборка

Из корня репозитория выполните команду с PowerShell 7 и .NET SDK 6 или новее. Укажите путь к игре с готовыми interop-сборками.

```powershell
$game = 'D:\Games\NIGHT-RUNNERS-3.3.8'
pwsh -File tools/Package-Mods.ps1 -GameDir $game -Mod drive-view
```

Drive View использует [Night Tape Camcorder](../night-tape/camcorder/). Способ отрисовки фона индикатора адаптирован из `KotoMapGui` этого репозитория. [Авторы и зависимости](../../CREDITS.md)
