# Native HUD 1.0.0

Плагин для **NIGHT-RUNNERS Private Alpha 3.3.8** на Windows x64. Экранные приборы, радар и текст рисуются в полном разрешении вывода. Масштаб мира меняется через штатные **Resolution** и **Render Scale**.

## Установка

Скопируйте папку `BepInEx` из архива в папку с `NIGHT-RUNNERS PRIVATE ALPHA.exe` и перезапустите игру. Требуется **BepInEx 6 IL2CPP x64** с interop-сборками для 3.3.8. [Скачать ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/native-hud-v1.0.0/NIGHT-RUNNERS-3.3.8-Native-HUD-1.0.0.zip)

- **Resolution** задаёт бюджет разрешения мира. Например, при выводе 1920×1080 выбор 1280×720 задаст примерно 67% для мира, а интерфейс будет отрисован в 1920×1080. Пропорции дисплея сохраняются.
- **Render Scale** регулирует масштаб мира. Если оба пункта снижают качество, применяется более низкий из двух масштабов.
- В оконном режиме **Resolution** также управляет миром. Чтобы вернуть этому пункту управление размерами окна, поставьте `MapWindowedResolution = false` в `BepInEx/config/nr.nativehud.cfg` и перезапустите игру.

Камера интерфейса использует полное разрешение текущего вывода и при пониженном **Render Scale**. Camcorder и другие эффекты ReShade обрабатывают уже собранный кадр и могут дополнительно смягчать HUD.

## Сборка

Из корня репозитория выполните команду с .NET SDK 6 или новее. Укажите путь к своей установке 3.3.8 с `BepInEx/core` и `BepInEx/interop`.

```powershell
$game = 'D:\Games\NIGHT-RUNNERS-3.3.8'
dotnet build mods/native-hud/mod/NR.NativeHud.csproj -c Release "-p:GameDir=$game"
pwsh -File tools/Package-Mods.ps1 -GameDir $game -Mod native-hud
```

Плагин подключается к штатному рендереру игры через BepInEx, HarmonyX и Il2CppInterop. [Авторы и зависимости](../../CREDITS.md)
