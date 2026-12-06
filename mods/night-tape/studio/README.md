# Night Tape 1.1.0 · Studio

Для **NIGHT-RUNNERS Private Alpha 3.3.8** на Windows x64. В одном ZIP классические пресеты Night Tape и Studio с ручной настройкой прямо в игре.

[Скачать ZIP 1.1.0](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/night-tape-v1.1.0/NIGHT-RUNNERS-3.3.8-Night-Tape-1.1.0.zip) · [Скачать отдельный Night Tape 1.0.0](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/tag/night-tape-v1.0.0)

## Установка

1. Закройте игру. Если ReShade ещё нет, установите обычный [ReShade](https://reshade.me/) для `NIGHT-RUNNERS PRIVATE ALPHA.exe` с вариантом **DirectX 10/11/12**.
2. Распакуйте ZIP в папку с EXE игры. Если Night Tape 1.0.0 уже установлен, достаточно добавить папку `NightTapeStudio` и файл `reshade-shaders/Shaders/NightTapeStudio.fx`. Если вы уже пользовались Studio, сохраните свой `04-My-Tape.ini`.
3. В игре откройте ReShade (по умолчанию **Home**) и на вкладке Home выберите `NightTapeStudio/04-My-Tape.ini`. В **Settings → Overlay key** назначьте **Delete**. Клавиша открытия панели общая для всех пресетов ReShade.
4. В нижней части вкладки Home откройте настройки Night Tape Studio. Выключите **Performance Mode** для редактирования. С включённым **Auto Save** ReShade записывает изменения в выбранный пресет.

В Studio есть настройки экспозиции, контраста, насыщенности, теплоты, защиты фар, виньетки, зерна и шума в тенях. Можно отдельно менять VHS, мягкость кадра, цветовой шлейф, дрожание строк, полосы развёртки и износ ленты.

`04-My-Tape` предназначен для своей настройки, `00-Original` выключает эффект. Классические пресеты лежат в папке `NightTape`. **F8** листает пресеты в текущей папке, если назначена на **Next preset key**.

Запуск шейдера и открытие панели по Delete проверены на Direct3D 11 с ReShade 6.8.0. В архиве есть [текстовая инструкция](README-NIGHT-TAPE-STUDIO-RU.txt). [Исходник Studio](reshade-shaders/Shaders/NightTapeStudio.fx) · [Авторы](../../../CREDITS.md)
