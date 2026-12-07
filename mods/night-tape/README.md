# Night Tape 1.0.0

Бесплатный фильтр старой видеокамеры для **NIGHT-RUNNERS Private Alpha 3.3.8** на Windows x64. Размытие цвета, шум в тенях и дрожание строк имитируют запись на кассету. Шейдер смягчает обработку светлых участков, чтобы сохранить цвет фар, фонарей и разметки. Проверено на Direct3D 11 с ReShade 6.8.0.

[Скачать установочный ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/night-tape-v1.0.0/NIGHT-RUNNERS-3.3.8-Night-Tape-1.0.0.zip) · [Инструкция в текстовом виде](README-RU.txt)

[Night Tape Studio](studio/) и [Night Tape Camcorder](camcorder/) доступны отдельными версиями.

## Установка

1. Закройте игру. Если ReShade ещё нет, скачайте обычный установщик с [официального сайта ReShade](https://reshade.me/). Укажите `NIGHT-RUNNERS PRIVATE ALPHA.exe`, выберите **DirectX 10/11/12** и завершите установку. Дополнительные наборы эффектов можно пропустить.
2. Распакуйте ZIP рядом с `NIGHT-RUNNERS PRIVATE ALPHA.exe`. В папке игры появятся `NightTape` и `reshade-shaders/Shaders/NightTape.fx`.
3. Запустите игру, нажмите **Home** и в верхнем списке пресетов ReShade выберите `NightTape/02-Street-VHS.ini`. В ReShade откройте **Settings → Next preset key** и назначьте **F8**.

| Режим | Картинка |
| --- | --- |
| Original | Эффект выключен |
| Handycam | Лёгкое смягчение, небольшой цветовой шлейф |
| Street VHS | Заметный видеошум в тенях, растекание цвета и мягкое дрожание строк |
| Worn Tape | Мягче картинка, сильнее шум и короткие срывы строк |

В окне ReShade можно настроить интенсивность обработки, износ ленты и защиту ярких участков. Если эффект не появился, добавьте `./reshade-shaders/Shaders` в **Settings → Effect search paths** и нажмите **Reload** на вкладке **Home**.

Чтобы удалить мод, выберите другой пресет или Original, закройте игру и уберите папку `NightTape` и файл `reshade-shaders/Shaders/NightTape.fx`.

## Исходник и авторство

В архив входят [исходник шейдера](reshade-shaders/Shaders/NightTape.fx), четыре пресета и инструкция. Шейдер обрабатывает готовый кадр, а запускает его **ReShade от crosire и участников проекта**, который устанавливается отдельно. [ReShade](https://reshade.me/) · [Сведения об авторах каталога](../../CREDITS.md)

Игра — **NIGHT-RUNNERS от PLANET JEM**. Визуальный референс ночной видеосъёмки — ролик **JDM Midnight VHS Mixup**. [NIGHT-RUNNERS](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/) · [Референс](https://www.youtube.com/watch?v=Hh0NR4cMZb4)
