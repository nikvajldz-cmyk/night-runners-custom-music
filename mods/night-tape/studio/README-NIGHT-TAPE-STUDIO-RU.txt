Night Tape 1.1.0 · классический Night Tape и Studio
NIGHT-RUNNERS Private Alpha 3.3.8
Windows x64, ReShade 6.8.0, Direct3D 11

Установка

1. Закройте игру. Если ReShade ещё не установлен, скачайте обычный
   установщик с https://reshade.me/. Укажите NIGHT-RUNNERS PRIVATE ALPHA.exe
   и выберите DirectX 10/11/12.
2. При новой установке распакуйте ZIP рядом с NIGHT-RUNNERS PRIVATE ALPHA.exe.
   Если Night Tape 1.0.0 уже стоит, достаточно скопировать NightTapeStudio
   и файл reshade-shaders/Shaders/NightTapeStudio.fx. Если уже настраивали
   Studio, сохраните свою копию 04-My-Tape.ini.
3. Запустите игру и откройте ReShade текущей клавишей, обычно Home.
   В верхнем списке на вкладке Home выберите NightTapeStudio/04-My-Tape.ini.
4. В Settings откройте Overlay key, нажмите Delete и закройте окно той же
   клавишей. Если хотите блокировать управление игрой, пока открыто окно,
   выберите для Input processing режим Block all input when overlay is visible.
5. Нажмите Delete и вернитесь на вкладку Home. В нижней части окна откройте
   Night Tape Studio. Auto Save сохраняет изменения в выбранном пресете.
   Для редактирования ползунков выключите Performance Mode.

Настройки меняются сразу в игре

Color and light   Общая сила, экспозиция, контраст, насыщенность, теплота,
                  защита фар от искажений ленты и виньетка.
Tape              Сила VHS, мягкость, цветовой шлейф, дрожание строк,
                  помехи у нижнего края, износ ленты и полосы развёртки.
Grain             Сила и размер зерна, шум в тенях. Обычное зерно можно
                  использовать и при нулевой силе VHS.

Чтобы сохранить свою картинку, меняйте 04-My-Tape. Кнопка + рядом со
списком пресетов создаёт ещё один, а Inherit current preset копирует
текущие настройки. 00-Original выключает шейдер. 01-Handycam,
02-Street-VHS и 03-Worn-Tape дают три отправные точки для настройки.
Если F8 назначена на Next preset key, она листает пресеты в текущей папке.

Если Studio не появилась, проверьте в Settings → Effect search paths
путь ./reshade-shaders/Shaders и нажмите Reload на вкладке Home.
Для ползунков нужен активный пресет Studio, например 04-My-Tape.

У классических пресетов своя папка NightTape. Переключайтесь между
папками через выбор пресета на вкладке Home. Выбранный пресет сам включает
нужный шейдер.
Клавиша открытия окна общая для всех пресетов ReShade. Вернуть Home
можно через Settings → Overlay key.
Чтобы удалить Studio, переключитесь на нужный пресет, закройте игру и
удалите только NightTapeStudio и reshade-shaders/Shaders/NightTapeStudio.fx.

Night Tape Studio развивает шейдер Night Tape для этого каталога.
Панель открывает ReShade от crosire и участников проекта.
Клавиша Delete вдохновлена Project Viewpoint для Project Zomboid.
https://steamcommunity.com/sharedfiles/filedetails/?id=3809306528
