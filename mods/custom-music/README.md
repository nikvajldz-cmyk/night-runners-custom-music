# Custom Music 1.3.4

Бесплатный неофициальный мод для **NIGHT-RUNNERS Private Alpha 3.3.12** на Windows x64. Он добавляет MP3, OGG и WAV во встроенный плеер и позволяет выбрать музыку отдельно для гаража, поездок, сходок и гонок.

[Скачать плагин 1.3.4](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12/NIGHT-RUNNERS-3.3.12-Custom-Music-1.3.4-Plugin.zip)

## Установка

1. Закрой игру. Установи совместимый **BepInEx 6 IL2CPP x64 с готовыми interop-обёртками для 3.3.12**. Загрузчик устанавливается отдельно. [Релизы проекта](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases)
2. Распакуй ZIP плагина рядом с `NIGHT-RUNNERS PRIVATE ALPHA.exe`, чтобы библиотека оказалась по пути `BepInEx/plugins/NR.CustomMusic/NR.CustomMusic.dll`. При обновлении можешь сохранить свой `BepInEx/config/nr.custommusic.cfg`.
3. Добавь музыку в `CustomMusic` рядом с EXE. Мод создаст эту папку и подпапки плейлистов при первом запуске. После добавления файлов перезапусти игру.

## Плейлисты

| Папка | Когда играет |
| --- | --- |
| `CustomMusic` | Общий список для гаража, поездок, сходок и гонок. Список можно изменить параметром `Playlists` |
| `CustomMusic/Garage` | В гараже |
| `CustomMusic/Cruise` | Во время свободной езды |
| `CustomMusic/Meetspot` | На сходках гонщиков |
| `CustomMusic/Race` | Во время гонки |
| `CustomMusic/RaceWin` | После победы |
| `CustomMusic/RaceLoss` | После поражения |
| `CustomMusic/MainMenu` | В главном меню |
| `CustomMusic/Loading` | На загрузочных экранах |

Мод индексирует файлы в фоне. Когда плеер выбирает текущий или готовит следующий трек, мод читает нужный файл с диска. Штатный плеер отвечает за паузу, перемотку, переходы и громкость. В каждом плейлисте со своими треками ещё не сыгравшие треки имеют равные шансы. Новый круг начинается после того, как проиграл весь список. Кнопка предыдущего трека возвращает по истории воспроизведения.

## Настройки

Изменения в `BepInEx/config/nr.custommusic.cfg` применяются после перезапуска. В [примере конфига](nr.custommusic.cfg) собраны значения по умолчанию.

| Параметр | Что делает |
| --- | --- |
| `MusicFolder` | Папка музыки. Относительный путь считается от папки игры |
| `Playlists` | Плейлисты для треков из корня `CustomMusic` через запятую |
| `DisableOriginalMusic = true` | Отключает штатный саундтрек во всех плейлистах |
| `ReplaceOriginal = true` | Заменяет штатные треки там, где есть свои. Учитывается, когда `DisableOriginalMusic = false` |
| `ShuffleTracks = false` | Возвращает штатный алгоритм выбора следующего трека |
| `Weight` | Вес своего трека при `ShuffleTracks = false` |
| `Verbose = true` | Включает подробные записи в `BepInEx/LogOutput.log` |

Запись `Indexed` показывает количество найденных файлов. Если плеер не открыл файл, журнал покажет `Failed to load`, и мод исключит этот трек из текущего сеанса.

## Как отключить штатную музыку

Закрой игру и открой `BepInEx/config/nr.custommusic.cfg`. В разделе `[General]` поставь `DisableOriginalMusic = true`, сохрани файл и запусти игру. В плейлистах без своих треков будет тихо.

Чтобы снова смешивать свои и штатные треки, поставь `DisableOriginalMusic = false` и `ReplaceOriginal = false`, затем перезапусти игру.

## Сборка

Нужен .NET SDK 6 или новее и собственная копия 3.3.12 с совместимым BepInEx и папкой `BepInEx/interop`. Скопируй `GameDir.props.example` в `GameDir.props` и укажи папку игры. Выполни эту команду в папке мода для сборки без копирования DLL в игру.

```powershell
dotnet build NR.CustomMusic.csproj -c Release -p:SkipCopy=true
```

Библиотека появится в `bin/Release/NR.CustomMusic.dll`. Плагин обращается к игровому плееру через BepInEx и Il2CppInterop, подключает изменения выбора треков через HarmonyX и загружает аудио через Unity Addressables и UnityWebRequest. [BepInEx](https://github.com/BepInEx/BepInEx) · [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop) · [HarmonyX](https://github.com/BepInEx/HarmonyX)

## Авторство и лицензия

Оригинальный `NR.CustomMusic` создал **K4ice (skvich)**. Этот форк добавляет раздельные плейлисты, загрузку по запросу, полное отключение штатного саундтрека и перемешивание с равными шансами. Код распространяется по лицензии MIT. [Оригинальный проект](https://github.com/K4ice/NR.CustomMusic) · [Лицензия](LICENSE)
