# Night Tape Camcorder 1.0.0

Пресет видеокамеры для **NIGHT-RUNNERS Private Alpha 3.3.8** на Windows x64. Он добавляет мягкость SD-видео, небольшие ореолы вокруг ярких огней и слабый след соседнего поля в движении. Пропорции кадра сохраняются. Проверено в **ReShade 6.8.0** на Direct3D 11.

[Скачать ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/night-tape-camcorder-v1.0.0/NIGHT-RUNNERS-3.3.8-Night-Tape-Camcorder-1.0.0.zip)

## Установка

1. Если ReShade ещё не установлен, добавьте его к `NIGHT-RUNNERS PRIVATE ALPHA.exe` с вариантом **DirectX 10/11/12**. [Официальный установщик ReShade](https://reshade.me/)
2. Распакуйте ZIP рядом с EXE игры. В нём находятся папка `NightTapeCamera`, шейдер `reshade-shaders/Shaders/NightTapeCamcorder.fx` и инструкция.
3. В игре откройте панель ReShade и на вкладке **Home** выберите `NightTapeCamera/01-Camcorder.ini`. Клавиша открытия по умолчанию **Home**. Если нужна **Delete**, назначьте её в **Settings → Overlay key**.
4. Чтобы редактировать параметры, выключите **Performance Mode**. Если игра уже работала во время распаковки, сначала нажмите **Reload** на вкладке **Home**.

В разделе **Night Tape Camcorder** можно настроить мягкость SD-кадра (**SD Amount**), отклик на тени и свет (**Camera Response**), ореолы (**Halo Strength**) и смешивание полей (**Field Blend**). Значение `0` у **Field Blend** убирает след соседнего поля. Пресет `00-Original.ini` показывает исходный кадр для сравнения.

Camcorder обрабатывает готовый кадр. Сильная мягкость SD может сделать мелкие элементы HUD менее чёткими.

Camcorder развивает [Night Tape Studio](../studio/) и использует ReShade от crosire и участников проекта. [Авторы и зависимости](../../../CREDITS.md)
