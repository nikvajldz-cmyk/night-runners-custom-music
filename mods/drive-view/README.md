# Drive View 1.1.1

[Скачать ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12/NIGHT-RUNNERS-3.3.12-Drive-View-1.1.1.zip)

Управление камерой и графикой из панели ReShade для **NIGHT-RUNNERS Private Alpha 3.3.12** на Windows x64. Плагин BepInEx связывает сохранённые настройки пресета с игрой. В кокпите справа внизу отображается `R`, `N` или номер текущей передачи.

## Установка

1. Установите **BepInEx 6 IL2CPP x64** с interop для 3.3.12 и **ReShade 6.8**. Для ReShade выберите DirectX 10/11/12 и `NIGHT-RUNNERS PRIVATE ALPHA.exe`. [Установщик ReShade](https://reshade.me/)
2. Закройте игру и распакуйте ZIP в папку с EXE. В архив включены оба шейдера и готовый пресет.
3. Запустите игру. В ReShade на вкладке **Home** выберите `NightTapeCamera/03-Drive-View-FOV.ini`. В нём уже выбран угол **100°**. Панель открывается по **Home** или назначенной в **Settings → Overlay key** клавише **Delete**.
4. Отключите **Performance Mode** для редактирования ползунков. Включите **Auto Save** во вкладке **Settings** или сохраняйте пресет вручную. Игра подхватывает сохранённые значения примерно за секунду.

## Настройки

- В **Drive View | 1st person (cockpit)** выберите **Fixed angle** в поле **Cockpit FOV mode**. Ползунок **Cockpit angle** задаёт точный вертикальный угол из салона от **35° до 110°**. Режим **Stock** возвращает штатный угол, а **Legacy offset** применяет прибавку из прежних пресетов.
- В **Drive View | 3rd person (chase)** ползунок **Chase FOV offset** добавляет до 25° к штатному углу обеих камер сзади.
- **Show current gear in cockpit** включает индикатор передачи машины игрока в режиме кокпита.
- **Render scale**, **Shadows**, **Reflections** и **Ambient occlusion** используют штатные настройки графики. Доступность зависит от профиля игры. **Game setting** возвращает управление выбранным параметром игре.
- **Night Tape Camcorder** управляет мягкостью, светом, цветом и лентой. **Drive View · Extra detail** добавляет регулируемую резкость перед Camcorder и по умолчанию выключен.

Камеру и индикатор можно оставить с обычной картинкой, выключив оба видеоэффекта. Выключение **Drive View · Game settings** возвращает камеру и графику к штатным настройкам.

Drive View использует Night Tape Camcorder. Способ отрисовки фона индикатора адаптирован из `KotoMapGui` того же репозитория. [Авторы и зависимости](https://github.com/nikvajldz-cmyk/night-runners-custom-music/blob/main/CREDITS.md)
