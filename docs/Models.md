# 3D-модели ByteBridge 1.1.1

## Плавность просмотра на слабых компьютерах

При вращении мышью программа снимает прежнее ограничение в 8 кадров/с для экономного режима. Если кадры приходят с большой задержкой, сначала снижается плотность фоновых частиц и разрешение холста, затем включается ещё более лёгкий режим. Поставьте анимацию на паузу, чтобы рассмотреть маркировку. Пока мышь отпущена, программа повышает разрешение неподвижного кадра. Во время аппаратной проверки приоритет остаётся за диагностикой. Сцена сравнения кадров DirectX 11 работает отдельно.

Форму и грани лопастей задают вручную в [vane.json](../Scenes/vane.json) и [impellers.json](../Scenes/impellers.json). В общей модели теперь 60 треугольников на лопасть, в моделях с отдельными профилями 50. Сохранены изгибы профиля и узкие кромки, которые отражают свет. В [detailing.json](../Scenes/detailing.json) заданы гравировка ободков, плоские дорожки, контакт и головка винта. Сетки ножек, полос контактов и отверстий сокета находятся в [devices.js](../Scenes/devices.js).

### Контрольная отрисовка

| Сцена | Треугольники | Команды WebGL | Автоповорот, кадров/с | Вращение мышью, кадров/с |
|---|---:|---:|---:|---:|
| Общая видеокарта | 30 652 → 15 752 | 36 → 7 | 4,57 → 8,77 | 3,80 → 11,63 |
| ASUS TUF 4070 | 38 620 → 21 952 | 46 → 17 | 2,59 → 7,66 | 2,13 → 8,52 |

Сравнение версий 1.1.0 и 1.1.1 в Chromium 156 с программной отрисовкой SwiftShader. Размер окна 1366 × 768, масштаб 100 %. Замеры по 8 секунд после прогрева с настройками по умолчанию. Считаются отправленные кадры WebGL. В результат входят фон, шейдер, адаптивное разрешение холста (747 × 367 → 542 × 267) и изменение ограничения частоты. Эти цифры относятся к интерфейсу в тестовой среде. На физической видеокарте результат зависит от драйвера и оборудования.

После определения устройства тестер выбирает модель автоматически. Можно вращать её и менять масштаб. В браузере доступно демо без доступа к устройствам. В Windows список обновляется, когда процесс диагностики определит выбранную деталь. Для неизвестных деталей остаётся общая модель. При отсутствии WebGL 2 используется упрощённый точечный вид без надписей.

### До и после

Одинаковый ракурс общей модели на паузе. Во время движения разрешение меняется в зависимости от скорости отрисовки.

**1.1.0**

![Модель с исходной сеткой](models/1.1.0.png)

**1.1.1**

![Новые лопасти и ободки, частицы позади карты](models/1.1.1.png)

[Открыть обновлённую сцену и повернуть видеокарту](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=1.1.1#gpu)

## Фотографии и ракурсы

У этих семи исполнений отдельные контуры кожуха, рисунки задних пластин, вентиляторы и компоновка охлаждения. Двойной щелчок по сцене возвращает исходный вид.

| Открыть в 3D | Галереи ASUS, MSI, Sapphire и обзор Guru3D |
| --- | --- |
| [Palit JetStream RTX 2060 SUPER](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/jet2060s) | [Перед](https://www.guru3d.com/data/publish/220/1bada4f2842732b335790771597c9b8abe418f/img_8699.jpg) · [Сзади](https://www.guru3d.com/data/publish/220/1bada4f2842732b335790771597c9b8abe418f/img_8700.jpg) · [Порты](https://www.guru3d.com/data/publish/220/1bada4f2842732b335790771597c9b8abe418f/img_8695.jpg) · [Сверху](https://www.guru3d.com/data/publish/220/1bada4f2842732b335790771597c9b8abe418f/img_8696.jpg) · [Радиатор](https://www.guru3d.com/data/publish/220/1bada4f2842732b335790771597c9b8abe418f/img_20190708_111727.jpg) · [Плата](https://www.guru3d.com/data/publish/220/1bada4f2842732b335790771597c9b8abe418f/img_20190708_112108.jpg) |
| [ASUS Dual RTX 4060 OC](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/dual4060) | [Перед](https://dlcdnwebimgs.asus.com/gain/1f8129e1-1bd3-4518-941e-5ea01dd7ab20/) · [Сзади](https://dlcdnwebimgs.asus.com/gain/e8a673ef-b5b6-4b0f-98bc-ead5f131f3ec/) · [Порты](https://dlcdnwebimgs.asus.com/gain/f4d51563-dac1-409d-a22a-535deddf2e9b/) · [Сверху](https://dlcdnwebimgs.asus.com/gain/5c4dfad8-3e7c-49d6-87b0-1f1a57176312/) · [Торец](https://dlcdnwebimgs.asus.com/gain/bedd3c6a-5c2b-4e1d-91da-857cec821707/) |
| [ASUS TUF Gaming RTX 4060 Ti OC](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/tuf4060ti) | [Перед](https://dlcdnwebimgs.asus.com/gain/53bcc836-1d90-4bd3-a975-a7258d81c755/) · [Сзади](https://dlcdnwebimgs.asus.com/gain/d2799b68-7434-43a9-a719-63096fb7d86b/) · [Порты](https://dlcdnwebimgs.asus.com/gain/faa89c77-14aa-4e9e-8f41-cdd198a682e0/) · [Сверху](https://dlcdnwebimgs.asus.com/gain/6b9f2a46-8335-4620-9f5f-e2ea4fb5ec7f/) · [Торец](https://dlcdnwebimgs.asus.com/gain/77283f6f-2f94-4c20-bf58-a2815ac3fe7d/) |
| [ASUS TUF Gaming RTX 4070 OC](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/tuf4070) | [Перед](https://dlcdnwebimgs.asus.com/gain/c9b4d87a-1925-473d-aefe-cefdb25b0c6d/) · [Сзади](https://dlcdnwebimgs.asus.com/gain/1c0f7412-2cdc-4a2a-bd11-ee1ac06d1088/) · [Порты](https://dlcdnwebimgs.asus.com/gain/4ccdda6b-704f-4a4b-9cea-3b482f1bd35d/) · [Сверху](https://dlcdnwebimgs.asus.com/gain/c4c7dbf3-a20b-4f5a-a3b7-dcec603a7eca/) · [Торец](https://dlcdnwebimgs.asus.com/gain/05acaf26-5939-4c8b-b79a-f82322c81c5e/) |
| [MSI Ventus 2X RTX 3060 12G OC](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/ventus3060) | [Перед](https://storage-asset.msi.com/global/picture/product/product_16104439091980d8c8b7e0e21310e8b85b97cab353.webp) · [Сзади](https://storage-asset.msi.com/global/picture/product/product_1610443911a5b054b23cd67964e2f70c752f31c671.webp) · [Порты](https://storage-asset.msi.com/global/picture/product/product_16104439076d7542303e949b6cd04bfc548e7b72d0.webp) · [Под углом](https://storage-asset.msi.com/global/picture/product/product_16104439091f604cc0c971b267b62a1ce937d362d0.webp) |
| [MSI Ventus 2X Black RTX 4060 OC](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/ventus4060) | [Перед](https://storage-asset.msi.com/global/picture/product/product_1689728820676b2fd219bbb5d305ebef481361e93e.webp) · [Сзади](https://storage-asset.msi.com/global/picture/product/product_16897288234a59edeba0d727bab1e5d0ba113e0e95.webp) · [Порты](https://storage-asset.msi.com/global/picture/product/product_1689728825cbfdde6cee68bd627811ee96a95d4046.webp) · [Под углом](https://storage-asset.msi.com/global/picture/product/product_1689728822eb7add0b7cae993b88ba3c45dcd2c94a.webp) |
| [Sapphire Pulse RX 6600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/pulse6600) | [Перед](https://media.cdn.sapphiretech.com.cn/-/media/sites/sapphire/pim/product-images/11310_01_rx6600_pulse_8ggddr6/11310_01_rx6600_pulse_c01_800x500.ashx?v=2c60ec1fcf4c4d3787cefd9cc8e14558) · [Сзади](https://media.cdn.sapphiretech.com.cn/-/media/sites/sapphire/pim/product-images/11310_01_rx6600_pulse_8ggddr6/11310_01_rx6600_pulse_c05_800x500.ashx?v=408ccdad08df41b7905280919f0384e3) · [Порты](https://media.cdn.sapphiretech.com.cn/-/media/sites/sapphire/pim/product-images/11310_01_rx6600_pulse_8ggddr6/11310_01_rx6600_pulse_c02_374x256.ashx?v=388daa9df3494c459dd78e9c48432fba) · [Сверху](https://media.cdn.sapphiretech.com.cn/-/media/sites/sapphire/pim/product-images/11310_01_rx6600_pulse_8ggddr6/11310_01_rx6600_pulse_c04_800x500.ashx?v=665da7ab6adc4c7d82bd7ff2adabb535) · [Под углом](https://media.cdn.sapphiretech.com.cn/-/media/sites/sapphire/pim/product-images/11310_01_rx6600_pulse_8ggddr6/11310_01_rx6600_pulse_c03_800x500.ashx?v=b029779114a244da9db3d6569bf9d1a3) |

Фотографии и рендеры служат визуальными ориентирами. Для некоторых сторон доступны только косые ракурсы. Трубки за кожухом, скрытые части платы, крепёж, маркировка и мелкие зазоры реконструированы. Для точного совпадения с конкретной ревизией нужны обмеры или заводские 3D-файлы. Клиент создаёт геометрию локально, без запросов к фотогалереям.

## Автоматический выбор

Заголовок в Windows показывает фактическое название от драйвера или системы. Ручной выбор отключён. В браузере по ссылке можно открыть конкретный пример.

В [расширенном каталоге](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/nvidia-rtx-5090-founders-edition-32-gb) используется 1 633 строки из [PC Part Dataset](https://github.com/docyx/pc-part-dataset/blob/main/data/json/video-card.json), лицензия MIT в Licenses/PCPartDataset.txt. Поля [индекса](../Scenes/gpu-index.json) по порядку — производитель, чип, серия, объём в ГБ, длина в мм, цвет, частота Boost и признак LHR. Пустое значение означает отсутствие данных. Сохранены также прежние профили и ссылки, частично пересекающиеся со справочником.

Выбор основан на названии, PCI Device ID и доступном SUBSYS. Полный код платы имеет приоритет для известных записей. Производитель платы и графический чип сами по себе не подтверждают ревизию охлаждения. Несколько исполнений могут использовать общую геометрию. Тип корпуса, габариты, число вентиляторов и оформление рассчитываются по правилам серии. Каталог не покрывает все региональные варианты. Визуальный выбор не попадает в отчёт, задание или отпечаток.

Это разработанные для ByteBridge наглядные модели. Размеры нормализованы для камеры. Раскладка элементов, вентиляторы, гравировка, число контактов и обратная сторона могут отличаться от конкретной ревизии. По ним нельзя судить о совместимости, комплектности и состоянии детали. Не воспроизводятся уникальные номера. Обороты анимации условные. На графическом этапе Windows-клиент переключается на проверяемые кадры Direct3D.

## Примеры прямых ссылок

### Видеокарты

- [Palit JetStream RTX 2060 SUPER](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/jet2060s)
- [ASUS Dual RTX 4060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/dual4060)
- [ASUS TUF Gaming RTX 4060 Ti](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/tuf4060ti)
- [ASUS TUF Gaming RTX 4070](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/tuf4070)
- [ASUS TUF Gaming RTX 3070](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/tuf3070)
- [MSI Ventus 2X RTX 3060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/ventus3060)
- [MSI Ventus 2X RTX 3060 Ti](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/ventus3060ti)
- [MSI Ventus 2X Black RTX 4060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/ventus4060)
- [Gigabyte Gaming OC RTX 3060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/gaming3060)
- [MSI Ventus 3X RTX 3090](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/ventus3090)
- [MSI Ventus XS GTX 1660 SUPER](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/xs1660s)
- [MSI Ventus XS GTX 1650](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/xs1650)
- [MSI Mech 2X RX 6600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/mech6600)
- [MSI Mech 2X RX 6600 XT](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/mech6600xt)
- [Sapphire Pulse RX 6600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/pulse6600)
- [Sapphire Pulse RX 6600 XT](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/pulse6600xt)
- [Sapphire Pulse RX 7600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/pulse7600)

### Процессоры

- [Intel Core i5-10400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i510400f) · 1200
- [Intel Core i5-10400](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i510400) · 1200
- [Intel Core i5-11400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i511400f) · 1200
- [Intel Core i3-10100F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i310100f) · 1200
- [Intel Core i5-12400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i512400f) · 1700
- [Intel Core i5-12400](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i512400) · 1700
- [Intel Core i5-13400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i513400f) · 1700
- [Intel Core i5-14400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i514400f) · 1700
- [Intel Core i3-12100F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/i312100f) · 1700
- [AMD Ryzen 5 3600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/53600) · AM4
- [AMD Ryzen 5 5600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/55600) · AM4
- [AMD Ryzen 5 5600X](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/55600x) · AM4
- [AMD Ryzen 7 5700X](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/75700x) · AM4
- [AMD Ryzen 7 5800X3D](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/75800x3d) · AM4
- [AMD Ryzen 5 7500F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/57500f) · AM5
- [AMD Ryzen 5 7600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/57600) · AM5
- [AMD Ryzen 7 7700](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/77700) · AM5
- [AMD Ryzen 7 7800X3D](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/77800x3d) · AM5

### Оперативная память

- [Kingston FURY Beast DDR4](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/beast)

### SSD

- [Kingston NV3 · M.2 2280](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/nv3)
- [Kingston A400 · SATA 2.5″](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/a400)

### Жёсткие диски

- [Seagate BarraCuda · 3.5″](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/barracuda)

### Материнские платы

- [MSI B550M PRO-VDH WIFI](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.9.1#model/b550m)

## Справочные материалы

Изображения в клиент не загружаются. Для сравнения внешнего вида, семейств и размеров использованы страницы производителей и обзор Palit.

- [Palit JetStream 2060 SUPER, фотографии Guru3D](https://www.guru3d.com/review/palit-geforce-rtx-2060-super-jetstream-review/)
- [ASUS Dual 4060](https://www.asus.com/motherboards-components/graphics-cards/dual/dual-rtx4060-o8g/), [TUF 4060 Ti](https://www.asus.com/motherboards-components/graphics-cards/tuf-gaming/tuf-rtx4060ti-o8g-gaming/), [TUF 4070](https://www.asus.com/motherboards-components/graphics-cards/tuf-gaming/tuf-rtx4070-o12g-gaming/), [TUF 3070](https://www.asus.com/motherboards-components/graphics-cards/tuf-gaming/tuf-rtx3070-o8g-gaming/)
- [Gigabyte Gaming OC](https://www.gigabyte.com/Graphics-Card/GV-N3060GAMING-OC-12GD-rev-20)
- [MSI Ventus 2X](https://www.msi.com/Graphics-Card/GeForce-RTX-3060-VENTUS-2X-12G-OC), [2X Black](https://www.msi.com/Graphics-Card/GeForce-RTX-4060-VENTUS-2X-BLACK-8G-OC), [3X](https://www.msi.com/Graphics-Card/GeForce-RTX-3090-VENTUS-3X-24G-OC), [XS](https://www.msi.com/Graphics-Card/GeForce-GTX-1660-SUPER-VENTUS-XS-OC), [MECH](https://www.msi.com/Graphics-Card/Radeon-RX-6600-MECH-2X-8G), [B550M](https://www.msi.com/Motherboard/B550M-PRO-VDH-WIFI)
- [Sapphire Pulse 6600](https://www.sapphiretech.com/en/consumer/pulse-radeon-rx-6600-8g-gddr6), [Pulse 7600](https://www.sapphiretech.com/en/consumer/pulse-radeon-rx-7600-8g-gddr6)
- [Intel i5-10400F](https://www.intel.com/content/www/us/en/products/sku/199278/intel-core-i510400f-processor-12m-cache-up-to-4-30-ghz/specifications.html), [i5-12400F](https://www.intel.com/content/www/us/en/products/sku/134587/intel-core-i512400f-processor-18m-cache-up-to-4-40-ghz/specifications.html), [AMD AM4](https://www.amd.com/en/products/processors/desktops/ryzen/5000-series/amd-ryzen-5-5600x.html), [AMD AM5](https://www.amd.com/en/products/processors/desktops/ryzen/7000-series/amd-ryzen-5-7500f.html)
- [Kingston FURY](https://www.kingston.com/en/memory/gaming/kingston-fury-beast-ddr4-memory), [NV3](https://www.kingston.com/en/ssd/nv3-nvme-pcie-ssd), [A400](https://www.kingston.com/en/ssd/a400-solid-state-drive), [Seagate BarraCuda](https://www.seagate.com/products/hard-drives/barracuda-hard-drive/)
- [PCI ID Repository](https://pci-ids.ucw.cz/v2.2/pci.ids) для четырёх конкретных соответствий SUBSYS в Scenes/catalog.js.

## Разработка

После изменения каталога выполните `npm ci --prefix Scenes`, `node --test Scenes/catalog.test.js Scenes/signature.test.js`, `npm run build --prefix Scenes`, затем штатную сборку. Каталог предназначен только для локального интерфейса.

## Дополнительные референсы

- [NVIDIA 5090](https://www.nvidia.com/en-us/geforce/graphics-cards/50-series/rtx-5090/), [4090](https://www.nvidia.com/en-us/geforce/graphics-cards/40-series/rtx-4090/), [3080](https://www.nvidia.com/en-us/geforce/graphics-cards/30-series/rtx-3080-3080ti/), [20 Series](https://www.nvidia.com/en-us/geforce/graphics-cards/rtx-2080-ti/)
- [AMD Radeon](https://www.amd.com/en/products/graphics/desktops/radeon/7000-series/amd-radeon-rx-7900xtx.html), [ASRock Challenger](https://www.newegg.com/asrock-challenger-d-rx6600-cld-8g-amd-radeon-rx-6600-8gb-gddr6/p/N82E16814930066)
- [Palit GameRock](https://www.palit.com/palit/vgapc.php?fanseries=gr&lang=en), [KFA2](https://kfa2.com/en/category/graphics-cards/50-series/), [ROG Strix](https://rog.asus.com/graphics-cards/graphics-cards/rog-strix/rog-strix-rtx4090-o24g-gaming-model/), [MSI Gaming Trio](https://www.msi.com/Graphics-Card/GeForce-RTX-4090-GAMING-X-TRIO-24G)
