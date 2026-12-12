# Авторы и сторонние компоненты

| Где используется | Авторы и наработки |
| --- | --- |
| Custom Music | Мод основан на [NR.CustomMusic](https://github.com/K4ice/NR.CustomMusic) автора K4ice (skvich). Сохранена [оригинальная лицензия MIT](mods/custom-music/LICENSE) и история форка. |
| Render Optimizer | Для ускорения сборки больших моделей подключает общий исходник [Game Logic Optimizer](mods/game-logic-optimizer/mod/MeshCombinePatches.cs) в этом репозитории. |
| Real Names | Марки и модели сопоставлены по игровым идентификаторам и материалам производителей. Ссылки по группам данных находятся в [инструкции Real Names](mods/real-names/README.md). Товарные знаки принадлежат их владельцам. |
| Night Tape | Шейдер и пресеты разработаны для этого каталога. Эффект запускает [ReShade от crosire и участников проекта](https://reshade.me/). Визуальный референс — [JDM Midnight VHS Mixup](https://www.youtube.com/watch?v=Hh0NR4cMZb4). |
| Night Tape Studio | Развивает шейдер Night Tape и использует встроенную панель ReShade. Выбор клавиши Delete вдохновлён модом [Project Viewpoint для Project Zomboid](https://steamcommunity.com/sharedfiles/filedetails/?id=3809306528). |
| Night Tape Studio для BepInEx | Нативный порт эффектов Night Tape, Camcorder и Night Trip с общими исходниками Drive View и отрисовки интерфейса из этого репозитория. Рендер на Direct3D 11 использует [TerraFX.Interop.Windows](https://github.com/terrafx/terrafx.interop.windows) и [MonoMod.RuntimeDetour](https://github.com/MonoMod/MonoMod). [Исходники и инструкция](mods/night-tape/native/) |
| Погода Night Tape Studio | Визуальный ориентир для дождя — [Realistic Rain Weather от AZX777](https://www.nexusmods.com/nightrunners/mods/111). Ориентир для звука — [дождь в салоне от kalinkamalinka348](https://www.youtube.com/watch?v=RblaQUAMEsY). Звук синтезируется в плагине. Файлы NightRain и аудиозапись в сборку не входят. |
| Night Tape Camcorder | Шейдер развивает [Night Tape Studio](mods/night-tape/studio/). Использует [ReShade от crosire и участников проекта](https://reshade.me/). |
| Night Trip | Шейдер и пресеты разработаны для этого каталога. Эффект работает на [ReShade от crosire и участников проекта](https://reshade.me/). |
| Drive View | Использует шейдер [Night Tape Camcorder](mods/night-tape/camcorder/), панель ReShade и штатные камеры, коробку передач и настройки NIGHT-RUNNERS. Отрисовка фона индикатора адаптирована из `KotoMapGui` этого репозитория. |
| Native HUD | Использует штатные камеры и рендерер NIGHT-RUNNERS на [Unity URP](https://docs.unity3d.com/Manual/UniversalRenderPipeline.html). Точки интеграции подключаются через BepInEx, HarmonyX и Il2CppInterop. |
| Koto Prologue World | Мир, свет, полосы трафика, интерьеры и исходные трассы пролога созданы PLANET JEM. Переход, карта и миникарта на основе оригинальных полос, загрузка секторов, локальные инструменты и адаптация игровых систем Кото к 3.3.8 разработаны для этого каталога. Для чтения данных используется [UnityPy 1.25.4 от K0lb3 и участников проекта](https://github.com/K0lb3/UnityPy). |
| Все плагины | Игровые системы, типы и точки интеграции — NIGHT-RUNNERS от [PLANET JEM](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/) на [Unity](https://unity.com/). |
| Загрузчик и связка с IL2CPP | [BepInEx и его авторы](https://github.com/BepInEx/BepInEx), [HarmonyX](https://github.com/BepInEx/HarmonyX), [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop), [MonoMod](https://github.com/MonoMod/MonoMod). |
| Подготовка среды | [Cpp2IL, SamboyCoding и участники](https://github.com/SamboyCoding/Cpp2IL), [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop) и [.NET, Microsoft и участники](https://github.com/dotnet/runtime). |
| BepInEx для 3.3.12 | Сборка загрузчика использует основу [Moon Sweepers BepInEx от Andrew1431](https://github.com/Andrew1431/MoonSweepers-BepInExPack). Для metadata v111 interop генерируется локально с помощью [Il2CppDumper Perfare и участников](https://github.com/Perfare/Il2CppDumper), [Il2CppDumper для v111](https://github.com/AndnixSH/Il2CppDumper) и [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop). Версии и лицензии входят в архив загрузчика. |

Модули публикуются владельцем этого репозитория. Лицензия MIT из папки Custom Music относится к исходнику этого мода и сохраняет его оригинальное авторство. Сторонний загрузчик и его компоненты распространяются отдельно на условиях соответствующих проектов.

В историческом архиве Custom Music 1.3.1 для игры 3.3.7 использовалась адаптация [BepInExPack_MoonSweepers 0.1.0 автора Andrew1431](https://github.com/Andrew1431/MoonSweepers-BepInExPack/releases/tag/v0.1.0). В актуальных ZIP для 3.3.12 загрузчик устанавливается отдельно.
