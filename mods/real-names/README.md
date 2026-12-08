# Real Car and Part Names 1.1.2

[Скачать ZIP](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/download/nr-3.3.12-hud-realnames/NIGHT-RUNNERS-3.3.12-Real-Names-1.1.2.zip)

Бесплатный мод для **NIGHT-RUNNERS Private Alpha 3.3.12** на Windows x64. Подставляет реальные названия машин, комплектаций, кузовов, моторов и тюнинговых деталей в интерфейсе. Например, Nissan Skyline GT-R (BNR34), Toyota Cresta Tourer V (JZX90), Mazda 13B-REW и RAYS Volk Racing TE37.

В [names.json](names.json) есть 81 запись моделей и комплектаций, 55 общих кодов кузовов, 21 двигатель и 3 223 сопоставления деталей. Сверены все 101 варианта машин из каталога 3.3.12. Они используют 66 кодов моделей. Для машин с общим игровым кодом подпись кузова учитывает конкретную модель или исходный кузов. Это различает купе и кабриолеты Porsche 964, Skyline GT-R и Speed Wagon, а также AE86 и Tommykaira ZZ.

Аукцион показывает `Nissan Skyline GT-R Autech 40th (BCNR33)` у обоих игровых вариантов. Полное название четырёхдверной машины — Nissan Skyline GT-R Autech Version 40th Anniversary. Nissan представил её в 1997 году и начал продажи в январе 1998-го. В каталоге игры для обоих вариантов указан 1995 год, и мод использует игровой год. [Nissan Heritage](https://www.nissan-global.com/EN/HERITAGE_COLLECTION/342_skyline_gt-r_autech.html) · [Каталог Autech](https://www.autech.com/history/sv/PDF/skyline_gtr40th_autech_1998.pdf#page=5)

Отдельные купе подписаны как `Nissan Skyline GT-R NISMO 400R (BCNR33)` и `Nissan Skyline GT-R NISMO Z-tune (BNR34)`. Атмосферные R33 с RB25DE получили код ER33. Турбоверсии Toyota Chaser, Mark II и Cresta получили точный код JZX100. Кузова Chaser и Mark II обозначены как hardtop, а Cresta — как sedan. [NISMO 400R](https://www.nismo.co.jp/en/products/complete/400R/spec2.html) · [NISMO Z-tune](https://www.nismo.co.jp/Z-tune/data_e/6.html) · [Брошюра Nissan R33](https://www.nengun.com/oem/nissan/skyline-r33-gts-t-ecr33/skyline-2-door-coupe-november-1997-brochure) · [Toyota Chaser](https://www.toyota-global.com/company/history_of_toyota/75years/vehicle_lineage/car/id60011062/) · [Toyota Mark II](https://gazoo.com/catalog/maker/TOYOTA/MARK_II/199609/) · [Toyota Cresta](https://gazoo.com/catalog/maker/TOYOTA/CRESTA/199609/).

Имена Skyline и Silvia также подставляются в пять реплик Кэйсукэ и Ямато. При переименовании деталей учитываются качество и количество предметов в комплекте. Если у детали подтверждена только марка, мод подставляет название марки. Для остальных деталей отображаются подписи игры.

## Установка

1. Установите BepInEx 6 IL2CPP x64 с interop-сборками для версии 3.3.12 и закройте игру.
2. Скачайте ZIP и перенесите его папку `BepInEx` в каталог, где находится `NIGHT-RUNNERS PRIVATE ALPHA.exe`. При обновлении замените `NR.RealNames.dll` и `names.json` вместе. [Выпуски мода](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases)
3. Запустите игру и проверьте строку `Loading [Real Car and Part Names 1.1.2]` в `BepInEx/LogOutput.log`.

Сопоставления можно исправить в `BepInEx/plugins/NR.RealNames/names.json`. После правки перезапустите игру. Для удаления уберите папку `BepInEx/plugins/NR.RealNames`.

## Сборка

Из этого каталога выполните команду с .NET SDK 6 или новее. Укажите путь к своей установке игры с `BepInEx/core` и `BepInEx/interop` для 3.3.12.

```powershell
$nrGameDir = 'D:\Games\NIGHT-RUNNERS 3.3.12'
dotnet build NR.RealNames.csproj -c Release "-p:GameDir=$nrGameDir"
```

Положите `bin/Release/NR.RealNames.dll` и `names.json` вместе в `BepInEx/plugins/NR.RealNames/`.

## Авторы и источники

- PLANET JEM — разработчик NIGHT-RUNNERS. [Страница игры](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/)
- Команда BepInEx и разработчики HarmonyX и Il2CppInterop — загрузчик и подключение плагина к игре. [BepInEx](https://github.com/BepInEx/BepInEx) · [HarmonyX](https://github.com/BepInEx/HarmonyX) · [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop)
- Модели и двигатели сверялись с каталогами и техническими материалами производителей. [Nissan Heritage](https://www.nissan-global.com/EN/HERITAGE_COLLECTION/) · [Nissan Skyline GT-R Autech](https://www.nissan-global.com/EN/HERITAGE_COLLECTION/342_skyline_gt-r_autech.html) · [NISMO Z-tune](https://www.nismo.co.jp/Z-tune/data_e/6.html) · [NISMO 400R](https://www.nismo.co.jp/en/products/complete/400R/spec2.html) · [Toyota Cresta](https://www.toyota-global.com/company/history_of_toyota/75years/vehicle_lineage/car/id60006213/index.html) · [Porsche 964](https://www.porsche.com/stories/mobility/six-things-you-need-to-know-about-the-964-porsche-911/) · [Honda C30A](https://global.honda/en/tech/engine/car/C30A_NSX_vtec_DOHC/)
- Диски и тюнинг сверялись по каталогам производителей. [RAYS](https://www.rayswheels.co.jp/assets/pdf/pages/media/2022/2022F_all_en.pdf#page=5) · [Enkei RPF1](https://enkei.com/shop/wheels/racing/rpf1/) · [T&E Vertex](https://t-and-e.co.jp/)
