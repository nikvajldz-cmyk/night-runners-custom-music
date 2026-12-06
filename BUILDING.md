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

Готовые ZIP появятся в `dist`. Для одного мода задайте `-Mod custom-music`, `any-spec`, `real-names`, `game-logic-optimizer` или `render-optimizer`. Для самостоятельной установки передайте этот ZIP человеку с рабочим загрузчиком 3.3.8.

## Night Tape

ReShade компилирует `NightTape.fx` при запуске игры. Выполните из корня репозитория, чтобы собрать установочный ZIP из исходника, пресетов и инструкции:

```powershell
$tape = 'mods/night-tape'
Compress-Archive -Path "$tape/NightTape", "$tape/reshade-shaders", "$tape/README-RU.txt" `
    -DestinationPath 'NIGHT-RUNNERS-3.3.8-Night-Tape-1.0.0.zip'
```

Перед выпуском проверьте компиляцию шейдера, переключение всех четырёх пресетов и возврат к исходному кадру в Original.

## Обновление версии

В плагинах BepInEx версия сборки и атрибут `BepInPlugin` меняются вместе. Для каждой новой версии обновляйте README мода, проверяйте содержимое ZIP и публикуйте отдельный тег в формате `<мод>-v<версия>`. Перед выпуском сверяйте версию игры, запуск без ошибок и работу основной функции.

Для Render Optimizer проверяйте выбранный профиль, сохранение Graphics → Render scale и загрузку роликов. Для Quality сравнивайте графические параметры с отключённым плагином при том же пресете. Для MaximumFps записывайте настройки сцены и фактический масштаб рядом с каждым замером FPS.

В исходниках хранятся код модов, документы и их настройки. Путь к игре, установочные файлы игры, interop, BepInEx, сейвы, тестовые логи и пользовательские треки остаются локальными.
