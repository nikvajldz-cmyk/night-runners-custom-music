# Real Car and Part Names 1.0.0

Бесплатный мод для **NIGHT-RUNNERS Private Alpha 3.3.8** на Windows x64. Подставляет реальные названия машин, комплектаций, кузовов, моторов и тюнинговых деталей в интерфейсе. Например, Nissan Skyline GT-R (BNR34), Toyota Cresta Tourer V (JZX90), Mazda 13B-REW и RAYS Volk Racing TE37.

В [names.json](names.json) есть 80 записей моделей и комплектаций, 55 кузовов, 21 двигатель и 3 188 сопоставлений деталей. Три варианта Porsche 964 с общим игровым кодом различаются по исходному кузову. Мод сохраняет игровой год выпуска, уровень качества детали и количество предметов в комплекте, если экран показывает эти данные. Для деталей с подтверждённой маркой мод может заменить только бренд. Остальные названия берутся из игры.

## Установка

1. Установите BepInEx 6 IL2CPP x64 с interop-сборками для версии 3.3.8 и закройте игру.
2. Скачайте ZIP и перенесите его папку `BepInEx` в каталог, где находится `NIGHT-RUNNERS PRIVATE ALPHA.exe`. [Выпуск Real Names 1.0.0](https://github.com/nikvajldz-cmyk/night-runners-custom-music/releases/tag/real-names-v1.0.0)
3. Запустите игру и проверьте строку `Loading [Real Car and Part Names 1.0.0]` в `BepInEx/LogOutput.log`.

Сопоставления можно исправить в `BepInEx/plugins/NR.RealNames/names.json`. После правки перезапустите игру. Для удаления уберите папку `BepInEx/plugins/NR.RealNames`.

## Сборка

Из этого каталога выполните команду с .NET SDK 6 или новее. Укажите путь к своей установке игры с `BepInEx/core` и `BepInEx/interop` для 3.3.8.

```powershell
$nrGameDir = 'D:\Games\NIGHT-RUNNERS 3.3.8'
dotnet build NR.RealNames.csproj -c Release "-p:GameDir=$nrGameDir"
```

Положите `bin/Release/NR.RealNames.dll` и `names.json` вместе в `BepInEx/plugins/NR.RealNames/`.

## Авторы и источники

- PLANET JEM — разработчик NIGHT-RUNNERS. [Страница игры](https://store.steampowered.com/app/2707900/NIGHTRUNNERS_PROLOGUE/)
- Команда BepInEx и разработчики HarmonyX и Il2CppInterop — загрузчик и подключение плагина к игре. [BepInEx](https://github.com/BepInEx/BepInEx) · [HarmonyX](https://github.com/BepInEx/HarmonyX) · [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop)
- Модели и двигатели сверялись с каталогами и техническими материалами производителей. [Nissan Heritage](https://www.nissan-global.com/EN/HERITAGE_COLLECTION/) · [NISMO 400R](https://www.nismo.co.jp/en/products/complete/400R/spec2.html) · [Toyota Cresta](https://www.toyota-global.com/company/history_of_toyota/75years/vehicle_lineage/car/id60006213/index.html) · [Porsche 964](https://www.porsche.com/stories/mobility/six-things-you-need-to-know-about-the-964-porsche-911/) · [Honda C30A](https://global.honda/en/tech/engine/car/C30A_NSX_vtec_DOHC/)
- Диски и тюнинг сверялись по каталогам производителей. [RAYS](https://www.rayswheels.co.jp/assets/pdf/pages/media/2022/2022F_all_en.pdf#page=5) · [Enkei RPF1](https://enkei.com/shop/wheels/racing/rpf1/) · [T&E Vertex](https://t-and-e.co.jp/)
