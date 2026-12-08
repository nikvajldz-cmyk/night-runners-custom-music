# Any Spec 1.1.2

Бесплатный мод для **NIGHT-RUNNERS Private Alpha 3.3.12** на Windows x64. Позволяет участвовать в доступных гонках на сходках на своей машине независимо от её Spec, мощности, веса, привода, двигателя и шин. Например, можно выйти на заезд с требованием Spec C на машине Spec S.

Перед гонкой мод освобождает машину игрока от требований команды. Доступ к гонкам по-прежнему зависит от прогресса карьеры, а сложность соперников выбирается в игре.

## Установка

1. Установите BepInEx 6 IL2CPP x64 с interop-сборками для версии 3.3.12 и закройте игру.
2. Скачайте ZIP и перенесите его папку `BepInEx` в каталог, где находится `NIGHT-RUNNERS PRIVATE ALPHA.exe`. [Выпуск Any Spec 1.1.2](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12/NIGHT-RUNNERS-3.3.12-Any-Spec-1.1.2-Plugin.zip)
3. Запустите игру и проверьте строку `Loading [Any Spec 1.1.2]` в `BepInEx/LogOutput.log`.

Для удаления закройте игру и уберите `BepInEx/plugins/NR.AnySpec.dll`.

## Сборка

Из этого каталога выполните команду с .NET SDK 6 или новее. Укажите путь к своей установке игры с `BepInEx/core` и `BepInEx/interop` для 3.3.12.

```powershell
$nrGameDir = 'D:\Games\NIGHT-RUNNERS 3.3.12'
dotnet build NR.AnySpec.csproj -c Release "-p:GameDir=$nrGameDir"
```

Готовая библиотека `bin/Release/NR.AnySpec.dll` устанавливается в `BepInEx/plugins/`.

## Авторы и инструменты

- PLANET JEM — разработчик NIGHT-RUNNERS. [Страница игры](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/)
- Команда BepInEx и разработчики HarmonyX и Il2CppInterop — загрузчик и подключение плагина к игре. [BepInEx](https://github.com/BepInEx/BepInEx) · [HarmonyX](https://github.com/BepInEx/HarmonyX) · [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop)
