# Сборка модов

Плагины рассчитаны на Windows x64. Для сборки нужны .NET SDK 6 или новее и локальная копия **NIGHT-RUNNERS Private Alpha 3.3.12** с BepInEx 6 IL2CPP и interop этой версии игры.

```powershell
$game = 'D:\Games\NIGHT-RUNNERS-3.3.12'
dotnet build mods/render-optimizer/mod/NR.RenderOptimizer.csproj -c Release "-p:GameDir=$game"
dotnet build mods/custom-music/NR.CustomMusic.csproj -c Release "-p:GameDir=$game" -p:SkipCopy=true
```

Для другого плагина замените путь к `.csproj`. Результат лежит в `bin/Release` соответствующего проекта. `SkipCopy=true` оставляет DLL Custom Music в каталоге сборки.

## Установочные ZIP

Запустите упаковку в PowerShell 7 из корня репозитория.

```powershell
pwsh -File tools/Package-Mods.ps1 -GameDir $game
```

Готовые архивы появятся в `dist`. Параметр `-Mod` позволяет собрать один архив. Доступны `custom-music`, `any-spec`, `real-names`, `game-logic-optimizer`, `render-optimizer`, `render-optimizer-max`, `drive-view`, `native-hud`, `night-tape`, `night-tape-bepinex` и `night-trip`.

ZIP Night Tape для ReShade собирает Classic, Studio и Camcorder. Drive View также включает шейдер Camcorder, поскольку он нужен его пресету. Night Tape Studio для BepInEx собирается из проекта в `mods/night-tape/native`.

## Проверка перед выпуском

- Сверьте версию игры, успешную загрузку плагинов и работу их основных функций.
- Для Render Optimizer проверьте оба профиля, `Graphics → Render scale` и проигрывание игровых видео.
- Для Native HUD проверьте независимое изменение размеров буферов интерфейса и мира.
- Для Drive View проверьте штатный FOV, фиксированный FOV из салона и показ передачи.
- Для Night Tape Studio на Direct3D 11 включите защиту HUD и проверьте полупрозрачные приборы, миникарту, меню и карточку соперника. При движении мира его эффекты должны быть видны сквозь прозрачный интерфейс. Проверьте смену разрешения, отключение защиты, реакцию предпросмотра в гараже и часы загрузки.
- Для эффектов ReShade проверьте компиляцию, выбор пресетов и возврат к исходному кадру.

Версия DLL и атрибут `BepInPlugin` меняются вместе. Теги выпусков включают версию игры, например `nr-3.3.12` и `nr-3.3.12-hud-realnames`. В Git хранятся исходники, инструкции и настройки. Файлы игры, interop, сохранения, логи, профили и пользовательские треки остаются локальными.
