# Сборка модов

Для сборки плагинов BepInEx требуются Windows x64, .NET SDK 6 или новее и локальная копия **NIGHT-RUNNERS Private Alpha 3.3.8** с BepInEx 6 IL2CPP, который поддерживает metadata v111 и подготовил interop-сборки этой игры.

Для сборки любого проекта укажите путь к этой копии игры:

```powershell
$game = 'D:\Games\NIGHT-RUNNERS-3.3.8'
dotnet build mods/render-optimizer/mod/NR.RenderOptimizer.csproj -c Release "-p:GameDir=$game"
dotnet build mods/custom-music/NR.CustomMusic.csproj -c Release "-p:GameDir=$game" -p:SkipCopy=true
```

Скопируйте команду первого примера для остальных проектов, заменив путь к `.csproj`. Результат находится в `bin/Release` соответствующего проекта. `SkipCopy=true` у Custom Music оставляет DLL в каталоге сборки.

Для сборки ZIP-архивов используйте PowerShell 7:

```powershell
pwsh -File tools/Package-Mods.ps1 -GameDir $game
```

Готовые ZIP появятся в `dist`. Для одного мода задайте `-Mod custom-music`, `any-spec`, `real-names`, `game-logic-optimizer`, `render-optimizer`, `drive-view` или `native-hud`. ZIP Drive View также включает шейдер Camcorder из этого репозитория и требует ReShade при запуске игры.

## Night Tape

ReShade компилирует `NightTape.fx` при запуске игры. Выполните из корня репозитория, чтобы собрать установочный ZIP из исходника, пресетов и инструкции:

```powershell
$tape = 'mods/night-tape'
Compress-Archive -Path "$tape/NightTape", "$tape/reshade-shaders", "$tape/README-RU.txt" `
    -DestinationPath 'NIGHT-RUNNERS-3.3.8-Night-Tape-1.0.0.zip'
```

Перед выпуском проверьте компиляцию шейдера, переключение всех четырёх пресетов и возврат к исходному кадру в Original.

Для Night Tape 1.1.0 команды ниже собирают оба комплекта в один ZIP. Запускайте их из корня репозитория.

```powershell
$tape = 'mods/night-tape'
$stage = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "night-tape-$([guid]::NewGuid())")).FullName
Copy-Item -LiteralPath "$tape/NightTape", "$tape/reshade-shaders", "$tape/README-RU.txt", `
    "$tape/studio/NightTapeStudio", "$tape/studio/README-NIGHT-TAPE-STUDIO-RU.txt" -Destination $stage -Recurse
Copy-Item -LiteralPath "$tape/studio/reshade-shaders/Shaders/NightTapeStudio.fx" -Destination "$stage/reshade-shaders/Shaders"
Compress-Archive -Path "$stage/*" -DestinationPath 'NIGHT-RUNNERS-3.3.8-Night-Tape-1.1.0.zip'
```

Для Studio проверьте открытие панели по Delete, настройку ползунков и сохранение изменений в My Tape.

Camcorder собирается отдельным ZIP из двух пресетов, шейдера и инструкции. В папке `dist` можно хранить готовые архивы всех модов.

```powershell
$camcorder = 'mods/night-tape/camcorder'
New-Item -ItemType Directory -Path dist -Force | Out-Null
Compress-Archive -Path "$camcorder/NightTapeCamera", "$camcorder/reshade-shaders", "$camcorder/README.md" `
    -DestinationPath 'dist/NIGHT-RUNNERS-3.3.8-Night-Tape-Camcorder-1.0.0.zip'
```

## Koto Prologue World

Соберите плагин и упакуйте его отдельно. Кэш карты создаётся локально из исходного архива пролога по [инструкции мода](mods/koto-prologue/).

```powershell
dotnet build mods/koto-prologue/mod/NR.PrologueWorld.csproj -c Release "-p:GameDir=$game"
pwsh -File mods/koto-prologue/Package-Koto.ps1
```

Для актуального Gameplay Preview соберите `mods/koto-prologue/gameplay/mod/NR.PrologueWorld.csproj` с тем же `GameDir`. Положите DLL из `bin/Release/net6.0` в `BepInEx/plugins/KotoPrologue`, Python-скрипты и зависимости из `gameplay/tools` в `Tools`, а `gameplay/README.md` в корень установочного ZIP. Карта, свет и спринты готовятся по инструкции из своей копии пролога.

## Обновление версии

В плагинах BepInEx версия сборки и атрибут `BepInPlugin` меняются вместе. Для каждой новой версии обновляйте README мода, проверяйте содержимое ZIP и публикуйте отдельный тег в формате `<мод>-v<версия>`. Перед выпуском сверяйте версию игры, запуск без ошибок и работу основной функции.

Для Render Optimizer проверяйте выбранный профиль, сохранение Graphics → Render scale и загрузку роликов. Для Quality сравнивайте графические параметры с отключённым плагином при том же пресете. Для MaximumFps записывайте настройки сцены и фактический масштаб рядом с каждым замером FPS.

В исходниках хранятся код модов, документы и их настройки. Путь к игре, установочные файлы игры, interop, BepInEx, сейвы, тестовые логи и пользовательские треки остаются локальными.
