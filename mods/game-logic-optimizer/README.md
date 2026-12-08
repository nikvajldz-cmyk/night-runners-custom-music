# Game Logic Optimizer 1.1.0

Плагин для **NIGHT-RUNNERS PRIVATE ALPHA 3.3.12** под Windows x64. [Скачать ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12/NIGHT-RUNNERS-3.3.12-Game-Logic-Optimizer-1.1.0.zip).

Ускоряет сложные пересборки кузова и салона. Когда игра обрабатывает много групп материалов, плагин запоминает состав исходных мешей и пропускает заведомо пустые проверки. Совпадения обрабатывает штатный код. Порядок подмешей и их преобразования сохраняются.

Ускорение относится к подготовке модели при загрузке и изменении деталей. В Render Optimizer эта функция уже доступна в профилях `Quality` и `MaximumFps`. При совместной установке пересборку перехватывает один плагин.

## Установка

Закройте игру. Нужен BepInEx 6 IL2CPP x64 с interop-сборками для 3.3.12. Распакуйте ZIP рядом с EXE игры. Для отключения задайте `Enabled = false` в `BepInEx/config/nr.gamelogicoptimizer.cfg` или удалите папку `BepInEx/plugins/NR.GameLogicOptimizer`.

Проект `mod/NR.GameLogicOptimizer.csproj` также используется [Render Optimizer](../render-optimizer/). [Инструкции по сборке](../../BUILDING.md).

Игра разработана [PLANET JEM](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/). Для патчей используются [BepInEx](https://github.com/BepInEx/BepInEx), [HarmonyX](https://github.com/BepInEx/HarmonyX) и [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop) с поставляемым BepInEx механизмом нативных перехватов. [Общее авторство](../../CREDITS.md).
