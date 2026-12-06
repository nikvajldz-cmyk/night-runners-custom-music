Night Tape 1.0.0
NIGHT-RUNNERS Private Alpha 3.3.8, Windows x64
Проверено с ReShade 6.8.0 и Direct3D 11.

1. Закройте игру. Если ReShade ещё нет, скачайте обычный установщик с
   https://reshade.me/. Укажите NIGHT-RUNNERS PRIVATE ALPHA.exe и выберите
   DirectX 10/11/12. Дополнительные наборы эффектов можно пропустить.
2. Распакуйте ZIP в папку игры рядом с NIGHT-RUNNERS PRIVATE ALPHA.exe.
3. Запустите игру и нажмите Home. В верхнем списке пресетов ReShade
   выберите NightTape/02-Street-VHS.ini. Откройте Settings и назначьте
   F8 в настройке Next preset key.

F8 переключает режимы по кругу.

   00-Original    Эффект выключен.
   01-Handycam    Лёгкое смягчение и небольшой цветовой шлейф.
   02-Street-VHS  Заметный видеошум в тенях и дрожание строк.
   03-Worn-Tape   Более сильный шум и короткие срывы строк.

Фильтр смягчает обработку ярких участков, чтобы сохранить цвет фар,
фонарей и разметки. Tape Strength меняет интенсивность VHS-эффекта,
Signal Wear — износ ленты, Highlight Protection — защиту ярких деталей.

Если эффект не появился, добавьте ./reshade-shaders/Shaders в
Settings → Effect search paths и нажмите Reload на вкладке Home.

Для удаления выберите другой пресет или Original, закройте игру и
уберите NightTape и reshade-shaders/Shaders/NightTape.fx.

Night Tape использует ReShade от crosire и участников проекта.
NIGHT-RUNNERS разработана PLANET JEM. Визуальный референс —
JDM Midnight VHS Mixup, https://www.youtube.com/watch?v=Hh0NR4cMZb4

Исходник и обновления
https://github.com/nikvajldz-cmyk/night-runners-custom-music/tree/main/mods/night-tape
