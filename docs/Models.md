# 3D-модели ByteBridge 0.8.8

Откройте категорию и список «3D-модель». До проверки можно изучить любой профиль категории, вращать его и менять масштаб. В браузере доступно демо без доступа к устройствам. В Windows список обновляется, когда процесс диагностики определит выбранную деталь. Для неизвестных деталей остаётся общая модель. При отсутствии WebGL 2 используется упрощённый точечный вид без надписей.

## Автоматический выбор

Заголовок в Windows показывает фактическое название от драйвера или системы. Меню «3D-иллюстрация» меняет только вид сцены. Поиск понимает несколько слов, например `Palit 2060 Super`. Enter выбирает первый результат.

В [расширенном каталоге](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/nvidia-rtx-5090-founders-edition-32-gb) используется 1 633 строки из [PC Part Dataset](https://github.com/docyx/pc-part-dataset/blob/main/data/json/video-card.json), лицензия MIT в Licenses/PCPartDataset.txt. Поля [индекса](../Scenes/gpu-index.json) по порядку — производитель, чип, серия, объём в ГБ, длина в мм, цвет, частота Boost и признак LHR. Пустое значение означает отсутствие данных. Сохранены также прежние профили и ссылки, частично пересекающиеся со справочником.

Выбор основан на названии, PCI Device ID и доступном SUBSYS. Полный код платы имеет приоритет для известных записей. Производитель платы и графический чип сами по себе не подтверждают ревизию охлаждения. Несколько исполнений могут использовать общую геометрию. Тип корпуса, габариты, число вентиляторов и оформление рассчитываются по правилам серии. Каталог не покрывает все региональные варианты. Визуальный выбор не попадает в отчёт, задание или отпечаток.

Это разработанные для ByteBridge наглядные модели. Размеры нормализованы для камеры. Раскладка элементов, вентиляторы, гравировка, число контактов и обратная сторона могут отличаться от конкретной ревизии. По ним нельзя судить о совместимости, комплектности и состоянии детали. Не воспроизводятся уникальные номера. Обороты анимации условные. На графическом этапе Windows-клиент переключается на проверяемые кадры Direct3D.

## Примеры прямых ссылок

### Видеокарты

- [Palit JetStream RTX 2060 SUPER](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/jet2060s)
- [ASUS Dual RTX 4060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/dual4060)
- [ASUS TUF Gaming RTX 4060 Ti](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/tuf4060ti)
- [ASUS TUF Gaming RTX 4070](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/tuf4070)
- [ASUS TUF Gaming RTX 3070](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/tuf3070)
- [MSI Ventus 2X RTX 3060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/ventus3060)
- [MSI Ventus 2X RTX 3060 Ti](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/ventus3060ti)
- [MSI Ventus 2X Black RTX 4060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/ventus4060)
- [Gigabyte Gaming OC RTX 3060](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/gaming3060)
- [MSI Ventus 3X RTX 3090](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/ventus3090)
- [MSI Ventus XS GTX 1660 SUPER](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/xs1660s)
- [MSI Ventus XS GTX 1650](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/xs1650)
- [MSI Mech 2X RX 6600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/mech6600)
- [MSI Mech 2X RX 6600 XT](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/mech6600xt)
- [Sapphire Pulse RX 6600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/pulse6600)
- [Sapphire Pulse RX 6600 XT](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/pulse6600xt)
- [Sapphire Pulse RX 7600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/pulse7600)

### Процессоры

- [Intel Core i5-10400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i510400f) · 1200
- [Intel Core i5-10400](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i510400) · 1200
- [Intel Core i5-11400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i511400f) · 1200
- [Intel Core i3-10100F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i310100f) · 1200
- [Intel Core i5-12400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i512400f) · 1700
- [Intel Core i5-12400](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i512400) · 1700
- [Intel Core i5-13400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i513400f) · 1700
- [Intel Core i5-14400F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i514400f) · 1700
- [Intel Core i3-12100F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/i312100f) · 1700
- [AMD Ryzen 5 3600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/53600) · AM4
- [AMD Ryzen 5 5600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/55600) · AM4
- [AMD Ryzen 5 5600X](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/55600x) · AM4
- [AMD Ryzen 7 5700X](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/75700x) · AM4
- [AMD Ryzen 7 5800X3D](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/75800x3d) · AM4
- [AMD Ryzen 5 7500F](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/57500f) · AM5
- [AMD Ryzen 5 7600](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/57600) · AM5
- [AMD Ryzen 7 7700](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/77700) · AM5
- [AMD Ryzen 7 7800X3D](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/77800x3d) · AM5

### Оперативная память

- [Kingston FURY Beast DDR4](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/beast)

### SSD

- [Kingston NV3 · M.2 2280](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/nv3)
- [Kingston A400 · SATA 2.5″](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/a400)

### Жёсткие диски

- [Seagate BarraCuda · 3.5″](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/barracuda)

### Материнские платы

- [MSI B550M PRO-VDH WIFI](https://kingbood.github.io/ByteBridge/ByteBridge-3D.html?v=0.8.8#model/b550m)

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

После изменения каталога выполните `npm ci --prefix Scenes`, `node --test Scenes/catalog.test.js`, `npm run build --prefix Scenes`, затем штатную сборку. Каталог предназначен только для локального интерфейса.

## Дополнительные референсы

- [NVIDIA 5090](https://www.nvidia.com/en-us/geforce/graphics-cards/50-series/rtx-5090/), [4090](https://www.nvidia.com/en-us/geforce/graphics-cards/40-series/rtx-4090/), [3080](https://www.nvidia.com/en-us/geforce/graphics-cards/30-series/rtx-3080-3080ti/), [20 Series](https://www.nvidia.com/en-us/geforce/graphics-cards/rtx-2080-ti/)
- [AMD Radeon](https://www.amd.com/en/products/graphics/desktops/radeon/7000-series/amd-radeon-rx-7900xtx.html), [ASRock Challenger](https://www.newegg.com/asrock-challenger-d-rx6600-cld-8g-amd-radeon-rx-6600-8gb-gddr6/p/N82E16814930066)
- [Palit GameRock](https://www.palit.com/palit/vgapc.php?fanseries=gr&lang=en), [KFA2](https://kfa2.com/en/category/graphics-cards/50-series/), [ROG Strix](https://rog.asus.com/graphics-cards/graphics-cards/rog-strix/rog-strix-rtx4090-o24g-gaming-model/), [MSI Gaming Trio](https://www.msi.com/Graphics-Card/GeForce-RTX-4090-GAMING-X-TRIO-24G)
