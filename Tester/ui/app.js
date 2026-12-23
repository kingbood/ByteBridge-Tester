'use strict'
const $=id=>document.getElementById(id)
const host=window.chrome?.webview
const demo=!host
const send=(action,fields={})=>host?.postMessage({action,...fields})
let scene
const shapes={
 computer:'M3 4h18v13H3zM12 17v4M7 21h10',
 zoom:'M20 20l-5-5M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0ZM10 7v6M7 10h6',
 reset:'M3 5v5h5M4 10a8.6 8.6 0 1 1 .6 6',

 gpu:'M2 5h19v13H2zM5 18v2h9v-2M1 3v17M21 10h2M10.5 11.5a3 3 0 1 1-6 0 3 3 0 0 1 6 0M18.5 11.5a3 3 0 1 1-6 0 3 3 0 0 1 6 0',
 cpu:'M5 5h14v14H5z M9 9h6v6H9z M9 2v3m6-3v3M9 19v3m6-3v3M2 9h3m-3 6h3m14-6h3m-3 6h3',
 ram:'M2 6h20v11H2z M5 10v3m5-3v3m4-3v3m5-3v3M5 17v2h5v-2m4 0v2h5v-2',
 ssd:'M2 13l4-9h12l4 9v6H2zM2 13h20M6 16h.1M10 16h.1M12 16h6',
 hdd:'M4 3h16v18H4zM17 11a5 5 0 1 1-10 0 5 5 0 0 1 10 0M12 11h.1M17 18l-3-4',
 mb:'M3 3h18v18H3z M6 6h7v7H6z M17 6v7M7 17h10',
 moon:'M20 14A9 9 0 0 1 10 3a9 9 0 1 0 10 11Z',
 sun:'M17 12a5 5 0 1 1-10 0 5 5 0 1 1 10 0M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1',
 profile:'M16 8a4 4 0 1 1-8 0 4 4 0 1 1 8 0M4 21a8 6 0 0 1 16 0',
 help:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M9 9a3 3 0 1 1 4.5 2.6Q12 12 12 14M12 17h.01',
 pause:'M8 5v14M16 5v14',play:'M7 4l13 8-13 8Z',stop:'M6 6h12v12H6z',
 shield:'M12 2l8 3v6q0 7-8 11Q4 18 4 11V5Z M8.5 11.5l2.5 2.5 5-5',
 temp:'M9 14V5a3 3 0 1 1 6 0v9a5 5 0 1 1-6 0ZM12 10v8M18 6h2M18 10h1',
 load:'M4 18a10 10 0 1 1 16 0ZM12 14l5-6M6 12h1m5-6v1',
 mhz:'M2 12h4L9 4l5 16 3-8h5',watts:'M14 2L4 14h7l-1 8 10-12h-7Z',
 check:'M5 12l5 5L20 6',close:'M6 6l12 12M6 18L18 6',time:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0 M12 6v6l4 2',
 file:'M5 3h9l5 5v13H5Z M14 3v6h5 M9 13h6M9 17h5',right:'M9 6l6 6-6 6',lock:'M5 10h14v11H5z M8 10V7a4 4 0 1 1 8 0v3'
}
const icon=(name,size=19)=>`<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="${['play','stop'].includes(name)?'currentColor':'none'}" stroke="currentColor" stroke-width="${name==='pause'?2.8:1.85}" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${shapes[name]}"/></svg>`
const esc=value=>String(value??'—').replace(/[<>&"']/g,s=>({'<':'&lt;','>':'&gt;','&':'&amp;','"':'&quot;',"'":'&#39;'})[s])
const profiles={
 gpu:['Видеокарта','видеокарты','Графический процессор',['Определение и проба OpenCL','VRAM до прогрева','Вычисления OpenCL','Рендеринг DirectX 11','VRAM после прогрева','Бенчмарки OpenCL и 3D'],'OpenCL · DirectX 11'],
 cpu:['Процессор','процессора','Центральный процессор',['Определение процессора','Плавный прогрев','FP32, FP64 и целые числа','Бенчмарк SHA-256','Формирование отчёта'],'Intel / AMD · x64'],
 ram:['Оперативная память','оперативной памяти','Оперативная память',['Поиск модулей','Запись и сверка шаблонов','Формирование отчёта'],'Модули и доступная ОЗУ'],
 ssd:['SSD','SSD','Твердотельный накопитель',['Определение SSD','Чтение SMART','Выборочное чтение','Формирование отчёта'],'SATA / NVMe'],
 hdd:['HDD','HDD','Жёсткий диск',['Определение HDD','Чтение SMART','Выборочное чтение','Формирование отчёта'],'SMART · чтение'],
 mb:['Материнская плата','материнской платы','Материнская плата',['Определение модели','BIOS и процессор','Слоты и контроллеры','Формирование отчёта'],'Инвентаризация Windows']
}
const keys={ temp:['Температура','°C','#ed7946','temp'],hotspot:['Hotspot','°C','#ed7946','temp'],load:['Загрузка','%','var(--blue)','load'],mhz:['Частота ядра','МГц','#8262de','mhz'],watts:['Мощность','Вт','var(--blue)','watts'],rpm:['Вентилятор','об/мин','#5685ce','load'],memoryMhz:['Частота памяти','МГц','#7654d9','mhz'],memoryC:['Память','°C','#ed7946','temp'],rate:['Скорость','МиБ/с','var(--blue)','mhz'],sec:['Время','с','#7493ab','time'],passes:['Проходы','','#427ed6','check'],errors:['Ошибки','','#e58638','help']}
const labels={
 ataKingstonE7:'Индикатор ресурса Kingston SA400 · E7',spareLost:'Сокращение резерва NVMe, п. п.',
 smartBinding:'Связь SMART и диска',smartSource:'Источник SMART',hostReadsGiB:'Чтение за срок службы, ГиБ',
 diskStartC:'Температура в начале, °C',diskPeakC:'Пик температуры диска, °C',diskEndC:'Температура в конце, °C',
 diskQueueDepth:'Глубина очереди',diskSectorBytes:'Логический сектор, байт',diskReadVersion:'Версия методики чтения',
 readIoSec:'Время запросов, с',readWallMiBs:'С учётом пауз, МиБ/с',readP999Ms:'Задержка p99,9, мс',
 readAreas:'Затронуто областей из 16',readOver50Ms:'Чтения от 50 мс',readOver1000Ms:'Чтения от 1 с',
 disk4kOps:'4 КиБ · операций',disk4kErrors:'4 КиБ · ошибки',disk4kIOPS:'4 КиБ · операций/с',disk4kMaxMs:'4 КиБ · максимум, мс',
 disk4kMiBs:'4 КиБ · МиБ/с',disk4kSec:'4 КиБ · длительность, с',disk4kP50Ms:'4 КиБ · медиана, мс',disk4kP95Ms:'4 КиБ · p95, мс',disk4kP99Ms:'4 КиБ · p99, мс',
 nvmeErrorLogEntries:'Записи журнала NVMe',nvmeBusyMinutes:'Занятость NVMe, мин',nvmeHostReadCommands:'NVMe · команды чтения',nvmeHostWriteCommands:'NVMe · команды записи',
 nvmeSensorMaxC:'NVMe · максимум по датчикам, °C',ataReallocationEvents:'События переназначения',ataSpinRetries:'Повторные раскрутки',ataStartStopCycles:'Циклы запуска и остановки',
 ataLoadUnloadCycles:'Циклы парковки головок',ataNormalizedMinMargin:'Минимальный запас до порога SMART',ataMarginAttribute:'Атрибут с наименьшим запасом',
 windowsPredictFailure:'Windows · прогноз отказа',ataLifeRemainingPct:'Остаток ресурса по SMART, %',fileCheckedMiB:'Сверено в файле, МиБ',fileErrors:'Ошибки сверки файла',
 dx12Available:'Поддержка DirectX 12',dx12Batches:'DirectX 12 · кадры',dx12Checks:'DirectX 12 · пиксели',dx12Errors:'DirectX 12 · ошибки',dx12Sec:'DirectX 12 · время сверки, с',
 rtBatches:'DXR · серии',rtChecks:'DXR · лучи',rtHits:'DXR · попадания',rtMisses:'DXR · промахи',rtErrors:'DXR · ошибки',rtSec:'DXR · время сверки, с',
 vkAvailable:'Поддержка теста Vulkan',vkBatches:'Vulkan · серии',vkChecks:'Vulkan · значения',vkErrors:'Vulkan · ошибки',vkSec:'Vulkan · время сверки, с',
 vbiosPciMatch:'VBIOS · совпадение PCI',vbiosSubsystemMatch:'VBIOS · совпадение SUBSYS',vbiosVersionMatch:'VBIOS · совпадение версий',vbiosChecksumOk:'VBIOS · контрольная сумма',vbiosReferenceMatch:'VBIOS · совпадение с эталоном',
 vramInitialCheckedMiB:'VRAM · 12 шаблонов до прогрева, МиБ',vramWarmCheckedMiB:'VRAM · 12 шаблонов после прогрева, МиБ',vramLastPageMiB:'Последний блок VRAM, МиБ',
 ataThresholdCount:'Порогов SMART производителя',ataThresholdRestores:'Опросов с восстановлением порогов по ID',storageElevationNeeded:'Нужно повышение прав',
 cpuBufferSweeps:'Полных сверок буфера',cpuBufferCheckedMiB:'Проверенный буфер, МиБ',cpuFocusedErrors:'Ошибки сверки',cacheKiBPerWorker:'Размер на поток, КиБ',readBlockKiB:'Размер блока, КиБ',ramPatternStart:'Первый шаблон пары',
 activeSec:'Активная работа, с',vramStepMiB:'Шаг выделения VRAM, МиБ',vramTargetReached:'Достигнута цель с учётом шага (1 — да)',vramBudgetCoveragePct:'Проверено от доступного бюджета, %',vramAlignedRequestMiB:'Цель проверки, МиБ',ramRequestedMiB:'Запрошено ОЗУ, МиБ',
 computeDispatches:'Запуски ядра FP32',gpuLoadZeroDrops:'Падения загрузки GPU до 0%',gpuFirstZeroSec:'Первое падение до 0%, с',gpuFirstClockDropSec:'Первое падение частоты, с',
 dxSensorWaitSec:'Ожидание свежей температуры, с',dxSensorWaits:'Пауз до обновления температуры',dxTimedPairs:'Сверено пар за время замера',dxWarmupPairs:'Сверено пар при прогреве',
 dxLoadSamples:'Замеры загрузки за время теста',dxLoadFullSamples:'Замеры при 100%',localErrors:'Всего расхождений',firstErrorSec:'Первое расхождение, с',firstTemperatureRiseSec:'Первый резкий рост температуры, с',
 gpuLoadMissing:'Пропуски замеров загрузки GPU',gpuClockMissing:'Пропуски замеров частоты GPU',
 gpuSensorDisagreement:'Расхождения показаний датчиков',gpuPerformanceDrops:'Падения частоты под нагрузкой',
 gpuTemperatureRise:'Быстрый рост температуры GPU',gpuTemperatureRetries:'Попытки восстановить контроль температуры',
 gpuTemperatureRecoveries:'Возвраты показаний температуры',gpuIncompleteStages:'Неподтверждённые этапы',
 gfxRuleMismatch:'Бенчмарк · нарушений правил модели',gfxPairMismatch:'Бенчмарк · различий между кадрами',
 gpuThrottleWarnings:'Предупреждения контроля троттлинга',gpuPowerLost:'Пропадало питание от сети',gpuProtectionStop:'Защитная остановка',
 vramInitialErrors:'Несовпадения VRAM до прогрева',vramWarmErrors:'Несовпадения VRAM после прогрева',
 glRuleMismatch:'OpenGL · нарушений правил модели',glPairMismatch:'OpenGL · различий между кадрами',
 dxCoreSpreadC:'DirectX 11 · макс. расхождение температур ядра, °C',
 dxSensorRetries:'DirectX 11 · повторные опросы датчиков',
 dxSensorAligned:'DirectX 11 · подтверждено при повторном опросе',
 dxReviewReadSec:'DirectX 11 · время повторного опроса, с',
 glCoreSpreadC:'OpenGL · макс. расхождение температур ядра, °C',
 glSensorRetries:'OpenGL · повторные опросы датчиков',
 glSensorAligned:'OpenGL · подтверждено при повторном опросе',
 glReviewReadSec:'OpenGL · время повторного опроса, с',
 glLoad:'Средняя загрузка OpenGL, %',glLoadPeak:'Пик загрузки, %',glPeakC:'Максимум ядра, °C',glMeanC:'Средняя температура, °C',glHighSec:'Загрузка от 90%, с',gl99Sec:'Загрузка от 99%, с',glFrames:'Сверено пар',glErrors:'Ошибки',glFps:'Средний FPS',glSec:'Замер OpenGL, с',glWarmupSec:'Проверка стабильности, с',
 dxSpikeChecks:'Перепроверки скачка температуры',dxSpikeRecoveries:'Возвраты после перепроверки',gpuVerifyingRise:'Перепроверка температуры',dxRestC:'Пауза охлаждения в 3D, °C',dxTrackedSamples:'Замеры 3D с согласованными показаниями ядра',dxRisingSamples:'Предупреждения о росте температуры',gpuCoreSpreadC:'Макс. расхождение датчиков ядра, °C',dxRestEvents:'Паузы для охлаждения GPU',gpuRestC:'Начало паузы охлаждения, °C',dxClockDropSamples:'Снижений частоты при высокой загрузке',gpuEmergencyC:'Аварийная отсечка ядра, °C',dxFlow99:'Цель 99–100%',dx99RequestedSec:'Запрос полной нагрузки, с',dx99Sec:'GPU от 99% суммарно, с',dx99LongestSec:'GPU от 99% непрерывно, с',
 dxFlowVersion:'Версия сцены ByteBridge Flow',dxCalLoad:'Средняя загрузка на прогреве, %',dxCalReady:'Нагрузка стабилизировалась при прогреве (1 — да)',
 dxCalPairs:'Сверено пар на прогреве вне зачёта',dxCalBatch:'Отрисовок в пакете при подборе',dxCalLatencyMs:'Задержка при подборе, мс',dxCalIterations:'Итераций при подборе',
 vramPlannedMiB:'Планируемый буфер, МиБ',vramRequiredMiB:'Минимум для оценки VRAM, МиБ',vramProbeMiB:'Пробное выделение без зачёта, МиБ',
 dxWarmupDraws:'Отрисовки при прогреве вне зачёта',dxWarmupReady:'Цель достигнута при прогреве (1 — да)',dxContinuous:'Непрерывный 3D-режим (1 — да)',gpuShared:'Общая память с ОЗУ (1 — да)',
 dxDutyAvg:'Средняя доля подачи команд',dxDutySamples:'Замеры подачи команд',dxRiseCuts:'Снижений при быстром или устойчивом нагреве',dxHeatHolds:'Замеры с удержанием ограничения',dxReserveSamples:'Замеры с запасом не более 10 °C',dxSensorGapSamples:'Задержки датчиков',dxLimitedSamples:'Замеры с ограничениями драйвера',
 dxLoadPeak:'Максимальная измеренная загрузка 3D, %',dxPendingSec:'Время с командами в очереди, с',dxPauseEvents:'Пауз из-за ограничения нагрузки',
 dxWatchSamples:'Замеры под наблюдением из-за роста температуры',dxMaxDuty:'Максимальная доля подачи команд',dxPacingSec:'Дополнительные паузы между пакетами, с',
 dxFirstOverlapSec:'Начало параллельной обработки, с',dxQueueStarts:'Запусков очереди',dxPairLatencySec:'Время последней пары, с',renderWallSec:'Прошло с начала стресс-теста 3D, с',
 dxWarmupSec:'Прогрев 3D вне зачётного времени, с',dxParallelBatches:'Пакеты, отправленные во время сверки на CPU',dxSleepSec:'Паузы подачи команд 3D, с',dxMapWaitSec:'Ожидание чтения кадров, с',dxCpuCheckSec:'Сверка на CPU, с',dxStressDraws:'Дополнительные отрисовки без сверки',dx70Sec:'GPU от 70%, с',dx70LongestSec:'GPU от 70% подряд, с',dxObservedSec:'Загрузка GPU измерена, с',dxHighSec:'Загрузка GPU от 90%, с',dxTargetSec:'В целевом диапазоне, с',dxLongestHighSec:'От 90% непрерывно, с',dxCoolingSec:'Время ограничения подачи команд, с',
  hotspotStopC:'Остановка по Hotspot, °C',vramStopC:'Остановка по видеопамяти, °C',
  cpuEngine:'Версия теста CPU',benchBytes:'Обработано в бенчмарке, байт',benchWorkSec:'Активное время бенчмарка, с',
 cpuCacheL1KiB:'Буфер для L1, КиБ',cpuCacheL2KiB:'Буфер для L2, КиБ',cpuCacheL3KiB:'Буфер для L3, КиБ',
 cpuCacheDetectedKiB:'Размер кэша по данным Windows, КиБ',cpuCacheLimited:'Размер блока ограничен',
 cpuPeakWorkers:'Максимум потоков',cpuSse2Checks:'Сверено результатов SSE2',cpuCacheLevel:'Уровень кэша',
 cpuCacheL1Checks:'Сверки L1',cpuCacheL2Checks:'Сверки L2',cpuCacheL3Checks:'Сверки L3',
 cpuLowBatches:'Блоки при низкой нагрузке',cpuHighBatches:'Блоки при высокой нагрузке',
 cpuMixedMiB:'Буфер CPU и ОЗУ, МиБ',cpuMixedChecks:'Сверки CPU и ОЗУ',
 cpuLogicalTotal:'Логических процессоров',cpuLogicalTested:'Проверено логических процессоров',
 cpuPhysicalTotal:'Физических ядер',cpuPhysicalTested:'Проверено физических ядер',cpuLogicalSkipped:'Пропущено логических процессоров',
 cpuCoreErrors:'Ошибки при проверке ядер',cpuCoreSec:'Проверка ядер, с',cpuCoreBatches:'Блоков при проверке ядер',
 cpuCoreAvailable:'Проверка ядер доступна',cpuCoreComplete:'Все логические процессоры проверены',
 cpuFpuChecks:'Сверено результатов FPU',cpuAvxChecks:'Сверено результатов AVX',cpuAvx2Checks:'Сверено результатов AVX2',cpuAvx512Checks:'Сверено результатов AVX-512F',cpuVectorErrors:'Ошибки FPU и векторных инструкций',
  gpuPciePeakGen:'PCIe · поколение под нагрузкой, пик',gpuPciePeakWidth:'PCIe · линий под нагрузкой, пик',gpuMemoryBusBits:'Шина видеопамяти, бит',gpuVramPeakUsedMiB:'Занято VRAM, пик, МиБ',
  vramAddressRounds:'Проходы VRAM с кодом Грея',vramWalkingRounds:'Проходы VRAM с бегущим битом',
  readUniqueMiB:'Прочитано без повторов, МиБ',readSec:'Этап чтения, с',
  boardObservationSec:'Наблюдение за платой, с',boardPnpScans:'Опросы PnP',boardPnpDevices:'Устройств в последнем опросе PnP',boardPnpAdded:'Обнаружено подключений',boardPnpRemoved:'Обнаружено отключений',boardPnpErrors:'Пик числа устройств с ошибками PnP',boardPnpEvents:'Предупреждения и ошибки Kernel-PnP',
  cpuFp64Checks:'Элементов матрицы FP64 сверено',cpuFp64Errors:'Ошибки матрицы FP64',cpuFaultWorker:'Номер задания CPU',cpuFaultElement:'Элемент с расхождением',
  ramInversions:'Циклы инверсии ОЗУ',ramRestoredMiB:'Сверено после инверсий с повторами, МиБ',ramFaultOffset:'Смещение ошибки в буфере, байт',ramFaultBits:'Битов с расхождением',ramFaultPattern:'Шаблон при ошибке',
  vramRetentionRounds:'Проверки удержания VRAM',vramHostCoverageKiB:'Уникальные участки VRAM, сверенные на CPU, КиБ',
  gpuComputeUnits:'Вычислительные блоки OpenCL',gpuPcieMaxGen:'Максимум PCIe · поколение',gpuPcieMaxWidth:'Максимум PCIe · линии',gpuMemoryBusyPeakPct:'Активность контроллера памяти · пик, %',gpuCorePeakMv:'Пиковое напряжение GPU, мВ',
  readOps:'Операции чтения',readIOPS:'Операций в секунду активного чтения',readMeanMs:'Средняя задержка, мс',readP50Ms:'Медиана задержки, мс',readP95Ms:'Задержка P95, мс',readP99Ms:'Задержка P99, мс',readWorstOffset:'Смещение самого долгого чтения, байт',
  sataCrcRaw:'Ошибки передачи SATA за всё время',nvmeWarningMinutes:'Выше порога предупреждения NVMe, мин',nvmeCriticalMinutes:'Критический нагрев NVMe, мин',
  gfxVersion:'Методика ByteBridge DX11',gfxFps:'Бенчмарк DX11, FPS',gfxPairs:'Сверено пар в бенчмарке',gfxErrors:'Ошибки графического бенчмарка',gfxSec:'Бенчмарк DX11, с',gfxIterations:'Итерации шейдера',clBenchActiveSec:'Активные вычисления OpenCL, с',
  dxProfileSec:'Выше или на пороге режима, с',dxProfileLongestSec:'Наибольший отрезок подряд, с',dxOverlapPairs:'Пар с перекрытием',dxQueueDepth:'Максимум пакетов в работе',vramTotalMiB:'Всего VRAM, МиБ',vramCheckedMiB:'Проверено в буфере, МиБ',vramCoveragePct:'Охват VRAM, %',
  sceneFrames:"Сверено кадров в стресс-тесте",sceneFps:"Последнее окно, FPS",sceneAvg:"Средняя скорость, FPS",sceneMin:"Минимум, FPS",sceneMax:"Максимум, FPS",sceneMs:"Время кадра в последнем окне, мс",sceneElapsed:"Время серии 3D, с",gpuUsedMiB:"Занято VRAM, МиБ",gpuTotalMiB:"Объём VRAM, МиБ",gpuLimitW:"Лимит мощности, Вт",fan0Pct:"Вентилятор 0, %",fan1Pct:"Вентилятор 1, %",fan0Rpm:"Вентилятор 0, об/мин",fan1Rpm:"Вентилятор 1, об/мин",
  wheaEvents:'Предупреждения и ошибки WHEA',displayResets:'Сбросы видеодрайвера',diskEvents:'Ошибки и повторы операций диска',
  dxPairMismatch:'Различий между кадрами',dxInvalidA:'Нарушений в A',dxInvalidB:'Нарушений в B',dxRuleMismatch:'Точек с нарушением правил',dxSceneId:'Номер сцены',dxX:'Координата X',dxY:'Координата Y',
  ramAfterDxMiB:'Свободная ОЗУ после запуска DirectX, МиБ',commitAfterDxMiB:'Запас выделения после запуска DirectX, МиБ',videoBudgetMiB:'Доступный бюджет VRAM, МиБ',vramLimit:'Код ограничения буфера VRAM',dxMode:'Режим 3D (1–3)',dxCooling:'Снижение нагрузки (1 — активно)',dxCoolingSamples:'Замеры при снижении нагрузки',dxMaxIterations:'Максимум итераций шейдера',dxLoad:'Средняя загрузка GPU на этапе DirectX, %',dxFrames:'DirectX 11 · проверено пар кадров',dxPixels:'Сравнено пикселей',dxErrors:'Несовпадения DirectX 11',dxFps:'Проверено пар/с',dxWidth:'Ширина кадра, пикс.',dxHeight:'Высота кадра, пикс.',dxHresult:'Код ошибки DirectX 11',dxActiveSec:'Время рендеринга и сверки, с',
  vramPatterns:'Шаблоны VRAM',vramSegments:'Сегменты буфера VRAM',vramHostWords:'Сверено слов VRAM на CPU',
  powerFlags:'Опросы с лимитом мощности',slowdownFlags:'Опросы с аппаратным замедлением или сигналом питания',minTjMarginC:'Минимальный запас до TjMax, °C',clockChangePct:'Изменение медианной частоты, %',sensorLosses:'Потери сигнала датчика',
  cpuIntegerChecks:'Целочисленные сверки CPU',cpuIntegerErrors:'Несовпадения целых чисел CPU',ramPatterns:'Требуется шаблонов',ramCompletedPatterns:'Проверено шаблонов',
 ramEngine:'Версия теста памяти',ramStage:'Текущий этап ОЗУ',ramThreadLimit:'Лимит потоков ОЗУ',ramWorkers:'Потоков ОЗУ одновременно, пик',
 ramHoldTargetSec:'Запланированная пауза, с',ramHoldSec:'Фактическая пауза, с',ramEtaSec:'Оценка остатка первого цикла, с',
 ramEstimateCostUs:'Замер на МиБ, мкс',ramEstimateStartSec:'Замер закончен, с',
 ramControllerDone:'Проверка при смешанном доступе',ramControllerMiB:'Смешанный доступ, МиБ',ramRetentionMiB:'Повторная сверка после паузы, МиБ',ramRetentionDone:'Сверка после паузы',
 ramEccMode:'Коррекция ошибок по SMBIOS',ramWheaCorrected:'События памяти WHEA, исправлено',ramWheaUncorrected:'События памяти WHEA, не исправлено',
 ramProof:'Версия отчёта ОЗУ',ramSeriesBase:'Проходы до возобновления',ramRequestedPercent:'Запрошено от свободной ОЗУ, %',ramTargetMiB:'Цель проверки, МиБ',
 ramPlannedMiB:'Предел с учётом запаса, МиБ',ramFilledMiB:'Первая запись, МиБ',ramFirstReadMiB:'Первая сверка, МиБ',
 ramCheckedMiB:'Сверенный буфер ОЗУ, МиБ',ramCoveragePct:'От свободной ОЗУ на старте, %',ramLimit:'Ограничение объёма',
 ramReserveMiB:'Начальный запас ОЗУ, МиБ',ramReservePeakMiB:'Максимальный запас ОЗУ, МиБ',
 ramPressure:'Нехватка памяти по данным Windows',ramLegacyMiB:'Объём по прежнему расчёту, МиБ',
 ramMinMiB:'Минимум свободной ОЗУ, МиБ',commitMinMiB:'Минимальный запас выделения Windows, МиБ',
 ramVerifiedMiB:'Суммарно сверено с повторами, МиБ',
  smartSamples:'Замеры SMART',readMaxMs:'Самое долгое чтение, мс',slowReads:'Чтения от 250 мс',readCoveragePct:'Доля диска, прочитанная напрямую, %',readErrors:'Ошибки чтения',extendedMiB:'Последовательно прочитано, МиБ',extendedReadMiBs:'Последовательное чтение, МиБ/с',extendedComplete:'Чтение всего диска завершено',availableSpare:'Доступный резерв, %',spareThreshold:'Порог резерва, %',unsafeShutdowns:'Аварийные выключения',
  "vramInitialRounds": "VRAM до прогрева · проходы",
  "vramWarmRounds": "VRAM после прогрева · проходы",
  "vramErrors": "Несовпадения VRAM за проверку",
  "computeErrors": "Несовпадения FP32 GPU",
  "integerErrors": "Несовпадения целых чисел GPU / CPU",
  "integerRuns": "Целочисленные сверки GPU / CPU",
  "tempSamples": "Замеры температуры в цикле",
  "idleC": "До старта, °C",
  "meanC": "Средняя за цикл, °C",
  "marginC": "Запас до остановки, °C",
  "stressLoad": "Средняя загрузка под нагрузкой, %",
  "stressWatts": "Средняя мощность под нагрузкой, Вт",
  "stressMhz": "Средняя частота под нагрузкой, МГц",
  "rateChangePct": "Изменение скорости за этап нагрузки, %",
  "throttleReads": "Опросы флагов ограничений",
  "thermalFlags": "Опросы с тепловым ограничением",
  vramSec:'VRAM до прогрева, с',stressSec:'Вычислительная нагрузка, с',renderSec:'Этап DirectX 11, с',warmVramSec:'VRAM после прогрева, с',benchSec:'Бенчмарк, с',rampSec:'Прогрев, с',fillSec:'Запись в ОЗУ, с',verifySec:'Сверка ОЗУ, с',
  "ramErrors": "Несовпадения в ОЗУ",
  "shaErrors": "Несовпадения SHA-256",
  "cpuFloatChecks": "Сверки FP32 CPU",
  "cpuFloatErrors": "Несовпадения FP32 CPU",
  "pnpGroupErrors": "Ошибки PnP в проверенных группах",
  "readFailureOffset": "Смещение ошибки чтения, байт",
  gpuPreflightErrors:"Несовпадения в пробе OpenCL",availableRamMiB:"Свободная ОЗУ до теста, МиБ",availableCommitMiB:"Запас выделения Windows, МиБ",vramBufferMiB:'Буфер VRAM, МиБ',vramRounds:'Сверок VRAM',activeSec:'Время выполнения задач, с',checkedGflops:'OpenCL со сверкой, GFLOP/s',stopC:'Порог остановки, °C',sha256MiBs:'SHA-256, МиБ/с',workers:'Параллельные задачи',bufferMiB:'Буфер ОЗУ, МиБ',powerOnHours:'Наработка, ч',powerCycles:'Включений',hostWritesGiB:'Записано хостом, ГиБ',percentageUsed:'Использовано ресурса по SMART, %',mediaErrors:'Ошибки носителя',criticalWarning:'Critical Warning',reallocated:'Переназначенные секторы',pending:'Нестабильные секторы',uncorrectable:'Неисправимые секторы',readErrorRateRaw:'Частота ошибок чтения, RAW',writeMiBs:'Запись, МиБ/с',writtenMiB:'Объём записи, МиБ',fileReadMiBs:'Чтение файла, МиБ/с',sampleMiB:'Выборка, МиБ',sampleReadMiBs:'Чтение выборки, МиБ/с'}
let conf={},kind='gpu',seconds=900,state='idle',samples=[],result,idx=0,device={},demoTimer=null,transfer='',paused=matchMedia('(prefers-reduced-motion: reduce)').matches,locked=false,write=false
const time=sec=>(sec>=3600?[Math.floor(sec/3600),Math.floor(sec%3600/60),Math.floor(sec%60)]:[Math.floor(sec/60),Math.floor(sec%60)]).map(n=>String(n).padStart(2,'0')).join(':')
const display=v=>v==null?'—':typeof v==='number'?v.toLocaleString('ru-RU',{maximumFractionDigits:2}):esc(v)
const counted=(n,one,few,many)=>display(n)+' '+(n%100>=11&&n%100<=14?many:n%10===1?one:n%10>=2&&n%10<=4?few:many)
const local=()=>!demo&&!locked&&!conf.online
const disk=()=>kind==='ssd'||kind==='hdd'
const levelNames=['','Basic','Standard','Pro']
const levelTimes=(k=kind)=>conf.levels?.[k]
const extended=()=>disk()&&local()&&!level&&(partTest?['sequential','surface'].includes(partTest):seconds===3600)
const sequential=()=>disk()&&(level===3||extended())
const lengthText=n=>{
 const h=Math.floor(n/3600),m=Math.floor(n%3600/60),s=n%60
 return [h&&h+' ч',m&&m+' мин',s&&s+' с'].filter(Boolean).join(' ')||'Без нагрузки'
}
const glWindowSeconds=600,gpuRestSeconds=60
const graphicsExtra=glWindowSeconds+gpuRestSeconds
const restTime=v=>Math.max(0,Math.ceil((v?.gpuRestPlanSec||0)-(v?.gpuRestSec||0)))
const gpuWallSec=(s,v)=>s.sec+(s.phase==='gpuRest'?0:v?.gpuRestSec||0)+(v?.glExtensionSec||0)
let singleTest=null
const ringTest=id=>['dx','dx12','auto','gl'].includes(id)
const localGpuTests={
 auto:['DirectX · автоматически','Проверяем DirectX 12 на выбранной карте. Если он недоступен, запускаем DirectX 11. Ошибка в ходе теста сохраняется в отчёте.'],
 vram:['Видеопамять (VRAM)','Запись и сверка 12 шаблонов без 3D-нагрузки. Процент рассчитывается от доступной памяти.'],
 compute:['Точность вычислений GPU','Видеокарта решает задачи с целыми и дробными числами через OpenCL. Тестер сверяет ответы с эталоном.'],
 dx12:['3D-нагрузка (DirectX 12)','Рендерим кольцо ByteBridge Flow и сверяем пары кадров. Дополнительно проверяем контрольный рисунок 256 × 256 по эталону CPU.'],
 vulkan:['Вычисления · Vulkan','Видеокарта выполняет целочисленные и дробные вычисления. Каждый ответ сравнивается с эталоном.'],
 rt:['Трассировка лучей','Строим сцену и проверяем, куда попал каждый луч, включая промахи. Используется аппаратная трассировка DXR 1.1.'],
 dx:['3D-нагрузка (DirectX 11)','Нагрузка на графическое ядро и сверка пар кадров в DirectX 11.'],
 gl:['3D-нагрузка (OpenGL)','Нагрузка на графическое ядро и сверка пар кадров в OpenGL.']
}
const canChooseGpu=()=>kind==='gpu'&&local()&&!conf.buyer&&!conf.pages&&!conf.laptopId&&!series&&state==='idle'
let graphicsCards=null,graphicsPending=false,graphicsChoice=0
const chosenCard=()=>graphicsCards?.[graphicsChoice]
const hasTest=id=>id==='full'||(chosenCard()?ProUI.supported(chosenCard(),id):!['rt','dx12','vulkan'].includes(id))
let desktopTest='vram',desktopSeconds=300,desktopWidth=1920
let memoryUnit='%',memoryValues={'%':80,'МиБ':512}
const presetKey='bb.local.diagnostics.v1'
function restorePreset(){
 try{
   const p=JSON.parse(localStorage.getItem(presetKey))
   if(!p||!Object.hasOwn(localGpuTests,p.id)||!Number.isInteger(p.minutes)||p.minutes<1||p.minutes>60||
     !gpuWidths.includes(p.width)||!['%','МиБ'].includes(p.unit)||!Number.isInteger(p.amount)||
     (p.unit==='%'?p.amount<1||p.amount>100:p.amount<32||p.amount>32768))return
   desktopTest=p.id;desktopSeconds=p.minutes*60;desktopWidth=p.width
   memoryUnit=p.unit;memoryValues[p.unit]=p.amount
 }catch{}
}
function savePreset(){
 try{localStorage.setItem(presetKey,JSON.stringify({id:desktopTest,minutes:desktopSeconds/60,width:desktopWidth,unit:memoryUnit,amount:memoryValues[memoryUnit]}))}catch{}
}
const desktopHome=()=>local()&&!conf.buyer&&!conf.pages&&!conf.laptopId&&!series&&!conf.resumeKind&&state==='idle'
const focused=['integer','fpu','cache','memory']
const otherCpu=['cores','variable','maximum','benchmark']
const diskTests={
 smart:['Состояние SMART','Считывает состояние, температуру и доступные счётчики ошибок. Без сканирования поверхности.'],
 sample:['Выборочное чтение','Читает отдельные блоки в разных областях накопителя. Измеряет скорость и задержки без записи.'],
 random:['Случайное чтение 4 КиБ','Читает по одному блоку в разных зонах диска без записи. Измеряет задержки и число операций в секунду при глубине очереди 1.'],
 sequential:['Последовательное чтение','Читает диск по порядку до конца или до заданного времени. В отчёт попадёт только прочитанная часть.'],
 mixed:['Смешанное чтение','Сначала измеряем отклик на запросы 4 КиБ, затем читаем блоки по 1 МиБ в разных областях. Повторы не увеличивают покрытие.'],
 surface:['Весь накопитель','Последовательно читаем все доступные логические адреса. Показываем карту задержек по 16 областям и точный процент покрытия.'],
 file:['Запись и сверка файла','Создаём отдельный временный файл 64 МиБ, записываем случайные данные и сверяем каждый блок по SHA-256. После теста файл удаляется.']
}
const componentTests={
 gpu:localGpuTests,
 cpu:{
  cpu:['Стресс-тест процессора','Меняет нагрузку, проверяет вычисления, кэш, работу с ОЗУ и отдельные ядра. В конце измеряет скорость SHA-256.'],
  integer:['Целые числа','Проверяет умножение 64-битных чисел. Каждое произведение сверяет с расчётом по частям.'],
  fpu:['Дробные числа · FPU','Проверяет точность FP32 и умножение матриц FP64 по независимым эталонам.'],
  cache:['Кэш процессора','Сверяет данные в блоках под размер кэша или заданный объём на поток. Локализовать дефект кэша этим тестом нельзя.'],
  memory:['Процессор и ОЗУ','Проверяет вычисления и буфер в ОЗУ. При нехватке памяти буфер уменьшается.'],
  vector:['Инструкции CPU','Добавляет к основной нагрузке выбранный набор инструкций. В списке только доступные на этом компьютере.'],
  cores:['Проверка по ядрам','По очереди запускает вычисления на каждом доступном логическом процессоре. Отчёт покажет время, объём работы и ошибки каждого.'],
  variable:['Смена нагрузки','Чередует низкую и высокую нагрузку и проверяет точность вычислений при переходах.'],
  maximum:['Максимальная нагрузка','Поддерживает высокую нагрузку на выбранных потоках с учётом температуры. Проверяет точность вычислений.'],
  benchmark:['Бенчмарк SHA-256','Измеряет скорость обработки данных в МиБ/с. Для сравнения запусков выберите одинаковое число потоков.']
 },
 ram:{
  ram:['Тест памяти','Сверяет данные по шаблонам, при смешанном доступе и после паузы.'],
  windows:['Диагностика Windows','Для проверки памяти вне работающей Windows потребуется перезагрузка. Сначала сохраните открытые документы.']
 },
 ssd:diskTests,hdd:diskTests,
 mb:{
  board:['Устройства и ошибки','Проверяет данные платы и BIOS, состояния PCIe, SATA, USB, сети и звука в Windows. Физические разъёмы проверяются вручную.'],
  ports:['Проверка разъёмов','Выберите гнездо на ПК или ноутбуке. Подключите устройство и проверьте его работу. Если подходящего устройства нет, можно пропустить этот разъём.'],
  observe:['Наблюдение за устройствами','Каждые 30 секунд проверяет список устройств Windows. В конце сверяет события WHEA и Kernel-PnP в системном журнале.'],
  bios:['Сведения о BIOS','Показывает доступные сведения о прошивке и режиме загрузки. Настройки BIOS сохраняются без изменений.']
 }
}
const selection={cpu:'cpu',ram:'ram',ssd:'smart',hdd:'smart',mb:'board'}
const currentChoice=()=>kind==='gpu'?desktopTest:selection[kind]
const minutes={integer:5,fpu:5,cache:5,memory:5,cpu:5,vector:5,cores:5,variable:5,maximum:5,benchmark:1,ram:5,ssd:10,hdd:10,observe:5}
const deviceGroup={cpu:'Процессор',gpu:'Видеокарты',ram:'ОЗУ',ssd:'Накопители',hdd:'Накопители',mb:'Плата'}
const ramSettings={mode:'time',unit:'auto',percent:80,mib:512,pattern:0,threads:0}
// Local hints only. The worker always measures again before choosing a
// buffer. A different pattern or thread count needs its own calibration.
const ramKey=(pattern,threads)=>'bb.ram.v2.'+pattern+'.'+threads
function rememberRamSpeed(r){
 const x=r.results||{},p=r.plan||{}
 if(p.localTask!=='ram'||x.ramEngine!==2||r.state!=='diagnostic'||r.errors||RamView.incomplete(x))return
 if(!(x.ramEstimateCostUs>0&&x.ramEstimateStartSec>=0))return
 try{
  localStorage.setItem(ramKey(p.ramPattern||0,p.ramThreads||0),JSON.stringify(
   {at:Date.now(),us:x.ramEstimateCostUs,start:x.ramEstimateStartSec}))
 }catch{}
}
function ramPreview(){
 const hint=$('ramHint')
 if(!hint||kind!=='ram')return
 const {unit,mode,pattern,threads}=ramSettings
 const volume=mode==='volume',mib=volume&&unit==='mib'
 const field=$(volume?'partAmount':'partMinutes')
 if(!field)return
 const note=!volume?'До 80% свободной ОЗУ.':mib?'64–131 072 МиБ, шаг 16.':unit==='percent'?'1–90% свободной ОЗУ.':'До 80% свободной ОЗУ.'
 const label=volume?' Лимит 60 мин.':''
 const show=s=>setText('ramHint',s)
 if(!field.validity.valid)return show(note+label)
 const {total,used,commit}=systemValues
 if(!(total>0&&Number.isFinite(used)))return show(note+' Прогноз после старта.'+label)
 const free=total-used,available=Math.min(free,Number.isFinite(commit)?commit:free)
 if(available<512)return show('Мало памяти. Для старта нужно 512 МиБ.'+label)
 const pct=volume&&unit==='percent'?ramSettings.percent:80
 const target=mib?ramSettings.mib:Math.floor(free*pct/1600)*16
 if(target<64)return show('Получится менее 64 МиБ. Увеличьте процент.'+label)
 // The engine refines the physical reserve (320–384 MiB) at launch.
 const room=Math.min(free-320,Number.isFinite(commit)?commit-384:Infinity)
 const cap=Math.min(131072,target,Math.floor(room/16)*16)
 const amount=n=>display(n)+' МиБ · '+Math.round(n*100/free)+'% свободной'
 let prev
 try{prev=JSON.parse(localStorage.getItem(ramKey(pattern,threads)))}catch{}
 const start=prev?.start
 if(!(prev&&Number.isFinite(prev.us)&&prev.us>0&&Number.isFinite(start)&&start>=0&&start<60&&
      Number.isFinite(prev.at)&&Date.now()>=prev.at&&Date.now()-prev.at<86400000))
  return show((mib?'':'Цель '+pct+'%. ')+'До '+amount(cap)+'. Замер при старте.'+label)
 // Same conservative ramp and headroom as RamEstimate.Fit.
 const work=t=>.18*Math.min(10,t)+.36*Math.max(0,Math.min(15,t-10))+
     .55*Math.max(0,Math.min(20,t-25))+.78*Math.max(0,t-45)
 const cost=prev.us/800000
 if(!volume){
  const mins=minutes.ram
  const fit=Math.floor((work(60*mins-Math.min(10,mins))-work(start))/cost/16)*16
  if(fit<64)return show('На 64 МиБ может не хватить времени.')
  return show('По замеру ≈ '+amount(Math.min(cap,fit))+'. Уточним при старте.')
 }
 const needed=work(start)+cost*cap
 if(needed>work(3595))return show('До '+display(cap)+' МиБ. Можно не успеть за 60 мин.')
 let lo=0,hi=3595
 while(hi-lo>1){
  const mid=(hi+lo)>>1
  if(work(mid)<needed)lo=mid
  else hi=mid
 }
 show(amount(cap)+' · ≈ '+time(hi+5)+'. Уточним при старте.'+label)
}
let partTest=null
const ramByVolume=()=>partTest==='ram'&&(state==='done'?result?.plan?.ramAutoTime===true:ramSettings.mode==='volume')
const soloDuration=()=>ramByVolume()?' · По объёму':seconds?' · '+(disk()?'до ':'')+lengthText(seconds):''
const soloName=()=>singleTest?localGpuTests[singleTest][0]:partTest?componentTests[kind][partTest][0]:''
async function configurePart(id){
 if(!desktopHome()||kind==='gpu'||currentChoice()!==id||cpuPermission())return
 const boardReview=id==='ports'?await BoardView.open(null,false):null
 if(id==='ports'&&(!boardReview||!desktopHome()||currentChoice()!==id))return
 if(id==='windows')return $('memoryDiagnostic').click()
 if(id==='bios')return InspectorUI.open('BIOS')
 const [label,details]=componentTests[kind][id]
 const plan={kind,localTask:kind==='cpu'?'cpu':id,seconds:0}
 const mins=$('partMinutes')
 if(mins)plan.seconds=mins.valueAsNumber*60
 if(['sample','random','file'].includes(id))plan.seconds=kind==='ssd'?60:120
 if(id==='file')plan.write=true
 if(id==='surface')plan.seconds=86400
 if(id==='sequential'||id==='surface')plan.extended=true
 if(kind==='cpu'){
   if(focused.includes(id)){
     plan.cpuWork=id
     plan.steady=$('operandMode').value==='fixed'
     if(id==='cache'){
       const size=$('cacheSize').value
       if(/^L[123]$/.test(size))plan.cacheLevel=Number(size[1])
       else plan.cacheKiB=Number(size)
     }
     if(id==='memory')plan.ramMiB=Number($('mixSize').value)
   }
   if(otherCpu.includes(id)){
     plan.cpuWork=id
     plan.steady=false
   }
   plan.cpuThreads=id==='cores'?0:Number($('partThreads').value)
   plan.cpuProfile=id==='vector'?$('partProfile').value:'auto'
 }
 if(kind==='ram'){
   if($('testSetup').querySelector('input:invalid'))return
   if(ramSettings.mode==='volume'){
     plan.ramAutoTime=true
     plan.seconds=3600
     if(ramSettings.unit==='mib')plan.ramMiB=$('partAmount').valueAsNumber
     if(ramSettings.unit==='percent')plan.ramPercent=$('partAmount').valueAsNumber
   }
   plan.ramThreads=Number($('ramThreads').value)
   plan.ramPattern=Number($('ramPattern').value)
 }
 const info=[plan.ramAutoTime?'По объёму · до 60 мин':plan.seconds?(disk()?'До ':'')+lengthText(plan.seconds):'Разовый опрос',
   kind==='cpu'?(id==='cores'?'По одному потоку':'Потоки · '+(plan.cpuThreads||'авто')):'',
   focused.includes(id)?$('operandMode').selectedOptions[0].textContent:id==='vector'?CpuView.profile(plan.cpuProfile):'',
   plan.cacheLevel?'Кэш L'+plan.cacheLevel:'',
   plan.cacheKiB?plan.cacheKiB+' КиБ на поток':plan.cpuWork==='memory'?plan.ramMiB+' МиБ':'',
   kind==='ram'?'Потоки · '+(plan.ramThreads||'авто'):'',
   kind==='ram'?$('ramPattern').selectedOptions[0].textContent+(plan.ramPattern?' и инверсия':''):'',
   kind==='ram'?'Цель · '+(plan.ramMiB?display(plan.ramMiB)+' МиБ':(plan.ramPercent||80)+'% свободной ОЗУ'):''].filter(Boolean).join(' · ')
 const warn=disk()?id==='file'?'Понадобится от 2 ГиБ свободного места на выбранном диске. Сделайте резервную копию важных данных. Скорость чтения файла может зависеть от кэша Windows.':id==='smart'?'Если дисков несколько, выберите нужный после запуска.':'Сделайте резервную копию важных данных. При признаках неисправности откажитесь от нагрузки. Запись отключена.':kind==='mb'?'Нагрузка не создаётся.':kind==='ram'?
   (plan.ramAutoTime?'Тест завершится после полного цикла. Пауза 5 с входит в лимит. ':'Пауза '+Math.min(10,plan.seconds/60)+' с входит в выбранное время. Объём зависит от измеренной скорости. ')+
   'Сохраните работу. Тестер оставит запас памяти для Windows. Без температуры CPU возможна только неполная проверка до 128 МиБ.':
   'Сохраните работу и проверьте охлаждение перед нагрузкой.'
 modal(label,'<p>'+esc(details)+'</p><p><b>'+esc(info)+'</b></p><p>'+warn+'</p>'+
   (boardReview?'<p>'+esc(BoardView.intro(boardReview))+'</p>':'')+
   '<label><input id="allowLocal" type="checkbox">'+(id==='file'?'Разрешаю запись и сверку временного файла 64 МиБ':plan.extended?'Разрешаю последовательное чтение диска и локальный сбор показаний':'Разрешаю локальную проверку и сбор показаний')+' без отправки на сайт</label>',
   [['Назад',null,'secondary'],['Запустить',()=>{
    if(!desktopHome()||currentChoice()!==id||!$('allowLocal').checked)return false
    partTest=id;seconds=plan.seconds;level=0
    componentClock.stop();clockSec=0;gpuStats={};readingCache.clear();lastPointAt=0;state='running';samples=[];result=null;idx=0;render()
    send('start',{plan,consent:true,localConsent:true,extendedConsent:!!plan.extended,...(id==='file'?{fileConsent:true}:{}),...(boardReview?{boardReview}:{}),share:false})
   }]])
 const start=$('dialogActions').lastChild
 start.disabled=true
 $('allowLocal').onchange=()=>start.disabled=!$('allowLocal').checked
}
function partSettings(box,id){
 const field=(title,html)=>'<label>'+title+html+'</label>'
 const byVolume=id==='ram'&&ramSettings.mode==='volume'
 const timed=!byVolume&&[...focused,...otherCpu,'cpu','vector','ram','sequential','mixed','observe'].includes(id)
 const key=disk()?kind:id
 const choices=(name,list)=>'<select id="'+name+'">'+list.map(([val,text])=>'<option value="'+esc(val)+'">'+esc(text)+'</option>').join('')+'</select>'
 const profiles=(conf.cpuProfiles||['fpu']).filter(p=>p!=='auto')
 let html=timed?'<fieldset><legend>'+(disk()?'Лимит времени':'Длительность')+', мин</legend>'+[1,5,10].map(v=>'<button data-minute="'+v+'">'+v+'</button>').join('')+'<input id="partMinutes" type="number" aria-label="Минуты от 1 до 60" required min="1" max="60" value="'+minutes[key]+'"></fieldset>':''
 if(kind==='cpu'){
   if(id==='cache')html+=field('Кэш',choices('cacheSize',[['L1','L1 · авто'],['L2','L2 · авто'],['L3','L3 · авто'],[16,'16 КиБ на поток'],[256,'256 КиБ на поток'],[2048,'2 МиБ на поток']]))
   if(id==='memory')html+=field('Буфер ОЗУ',choices('mixSize',[64,128,256,512,1024].map(n=>[n,n+' МиБ'])))
   if(focused.includes(id))html+=field('Данные',choices('operandMode',[['vary','Менять каждый проход'],['fixed','Повторять один набор']]))
   if(id==='vector')html+=field('Набор инструкций',choices('partProfile',profiles.map(x=>[x,CpuView.profile(x)])))
   if(id!=='cores')html+=field('Потоки',choices('partThreads',[[0,'Авто · '+(conf.maxCpuThreads||1)],...Array.from({length:conf.maxCpuThreads||1},(_,i)=>[i+1,i+1])]))
 }
 if(id==='ram'){
   const threads=Math.min(8,conf.maxCpuThreads||1)
   const modes='<div class="ramModes" role="group" aria-label="Режим проверки ОЗУ">'+
     [['time','По времени'],['volume','По объёму']].map(([value,label])=>
       '<button data-ram-mode="'+value+'" aria-pressed="'+(value===ramSettings.mode)+'">'+label+'</button>').join('')+'</div>'
   if(byVolume)html='<fieldset><legend>Объём ОЗУ</legend>'+
     '<button data-ram="auto">Авто</button><button data-ram="percent" aria-label="Процент свободной ОЗУ">%</button><button data-ram="mib">МиБ</button>'+
     '<input id="partAmount" type="number" aria-describedby="ramHint" required></fieldset>'
   html=modes+html+'<div class="ramChoices">'+
     field('Шаблоны',choices('ramPattern',[[0,'Все 12 шаблонов'],[4,'Псевдослучайные'],[6,'Бегущий бит'],[8,'Адресный']]))+
     field('Потоки',choices('ramThreads',[[0,'Авто'],...Array.from({length:threads},(_,i)=>[i+1,i+1])]))+'</div>'+
     '<small id="ramHint" aria-live="polite">'+(byVolume?'':'Цель — до 80% свободной ОЗУ. Объём зависит от скорости и времени.')+'</small>'
 }
 if(id==='sample'||id==='random')html+='<small>До '+(kind==='ssd'?'1 минуты':'2 минут')+' · только чтение</small>'
 if(id==='smart')html+='<small>Два опроса SMART · без записи</small>'
 if(id==='ports')html+='<small>Наблюдение Windows и ручные отметки · без изменения настроек</small>'
 if(id==='surface')html+='<small>До завершения, максимум 24 часа. Скрытые блоки и резерв контроллера недоступны.</small>'
 if(id==='mixed')html+='<small>Один запрос за раз · без записи</small>'
 if(id==='file')html+='<small>Только с вашего согласия. Файлы пользователя не меняются.</small>'
 box.insertAdjacentHTML('beforeend',html)
 const timeBox=$('partMinutes'),ram=$('partAmount')
 function validate(){
   if(ram&&!ram.disabled&&ram.validity.valid)ramSettings[ramSettings.unit]=ram.valueAsNumber
   $('action').disabled=!!box.querySelector('input:invalid')||id==='vector'&&!profiles.length
   if(timeBox&&timeBox.validity.valid)minutes[key]=timeBox.valueAsNumber
   if(id==='ram')ramPreview()
   for(const b of box.querySelectorAll('[data-minute]'))b.setAttribute('aria-pressed',String(+b.dataset.minute===timeBox.valueAsNumber))
   for(const b of box.querySelectorAll('[data-ram]'))b.setAttribute('aria-pressed',String(b.dataset.ram===ramSettings.unit))
 }
 for(const b of box.querySelectorAll('[data-minute]'))b.onclick=()=>{timeBox.value=b.dataset.minute;validate()}
 if(id==='ram'){
   for(const button of box.querySelectorAll('[data-ram-mode]'))button.onclick=()=>{
     if(ramSettings.mode===button.dataset.ramMode)return
     ramSettings.mode=button.dataset.ramMode
     desktopView()
     box.querySelector('[data-ram-mode][aria-pressed=true]').focus()
   }
   const threads=$('ramThreads')
   if(ramSettings.threads>=threads.options.length)ramSettings.threads=0
   threads.value=ramSettings.threads
   threads.onchange=()=>{ramSettings.threads=Number(threads.value);ramPreview()}
   const pattern=$('ramPattern')
   pattern.value=ramSettings.pattern
   pattern.onchange=()=>{ramSettings.pattern=Number(pattern.value);ramPreview()}
 }
 if(ram){
   function setUnit(unit){
     const auto=unit==='auto',mib=unit==='mib'
     ramSettings.unit=unit
     ram.disabled=auto
     ram.min=mib?64:1
     ram.max=mib?131072:90
     ram.step=mib?16:1
     ram.placeholder=auto?'80%':''
     ram.value=auto?'':ramSettings[unit]
     ram.setAttribute('aria-label',mib?'Объём ОЗУ в МиБ':'Процент свободной ОЗУ')
     validate()
   }
   for(const b of box.querySelectorAll('[data-ram]'))b.onclick=()=>setUnit(b.dataset.ram)
   setUnit(ramSettings.unit)
 }
 for(const input of box.querySelectorAll('input'))input.oninput=validate
 validate()
}
function desktopView(){
 const home=desktopHome(),box=$('testSetup'),menu=$('testMenu')
 document.body.classList.toggle('desktopHome',home)
 $('marketTools').hidden=!home
 $('openGuide').onclick=()=>send('market',{route:'guide'})
 $('openBuy').onclick=()=>send('market',{route:'buy'})
 $('openSell').onclick=()=>send('market',{route:'sell',kind})
 box.hidden=menu.hidden=!home
 menu.replaceChildren()
 if(!home){box.replaceChildren();return}
 const gpu=kind==='gpu'
 if(gpu&&graphicsCards===null&&!graphicsPending){graphicsPending=true;send('graphicsInventory')}
 if(gpu&&!hasTest(desktopTest)&&graphicsCards!==null)desktopTest=Object.keys(localGpuTests).find(hasTest)||'full'
 const selected=currentChoice(),isolated=gpu&&selected!=='full'
 const item=(text,mark,id,handler)=>{
   const el=document.createElement('button')
   if(id){
     el.dataset.test=id
     el.setAttribute('aria-pressed',String(selected===id))
   }
   el.onclick=handler||(()=>{if(gpu)desktopTest=id;else selection[kind]=id;setup(kind)})
   el.innerHTML=icon(mark,18)+'<span>'+esc(text)+'</span>'
   menu.append(el)
   return el
 }
 const short={vram:'Видеопамять',compute:'Вычисления GPU',dx:'3D · DirectX 11',gl:'3D · OpenGL',cpu:'Стресс-тест',vector:'Инструкции CPU',integer:'Целые числа',fpu:'Дробные числа',cache:'Кэш',memory:'CPU и ОЗУ',cores:'По ядрам',variable:'Смена нагрузки',maximum:'Макс. нагрузка',benchmark:'Бенчмарк',random:'Чтение 4 КиБ',ram:'Тест памяти',windows:'Тест Windows',sample:'Выборочное чтение',sequential:'Чтение по порядку',board:'Устройства',observe:'Наблюдение',bios:'Версия BIOS'}
 const marks={vram:'ram',compute:'cpu',smart:'shield',bios:'file',windows:'ram'}
 Object.assign(short,{auto:'DirectX · авто',dx12:'3D · DirectX 12',vulkan:'Vulkan',rt:'Трассировка лучей'})
 Object.assign(short,{surface:'Весь накопитель',mixed:'Смешанное чтение',file:'Запись и сверка'})
 short.ports='Разъёмы'
 menu.classList.toggle('many',kind==='cpu'||gpu||disk())
 menu.innerHTML='<div class="menuHead">Выбор теста</div>'
 for(const [id,[label]] of Object.entries(componentTests[kind]))if(!gpu||hasTest(id))item(short[id]||label,marks[id]||kind,id)
 item('Полная проверка','shield','full')
 menu.insertAdjacentHTML('beforeend','<div class="menuHead">Инструменты</div>')
 item(kind==='ram'?'Модули памяти':'Характеристики','file',null,()=>InspectorUI.open(deviceGroup[kind]))
 if(kind==='ram')item('Тест до Windows','ram',null,()=>openBootRam()).id='bootRam'
 item('Датчики','time',null,()=>InspectorUI.sensors())
 item('Диагностика PRO','play',null,()=>ProUI.open()).id='deskPro'
 item('Свой сценарий','play',null,()=>TesterAccount.mayBuild()?Builder.open():TesterAccount.open(true)).id='deskScenario'
 TesterAccount.decorate()
 const descriptions={
   cpu:'Вычисления, кэш, работа с ОЗУ, проверка ядер и замер скорости SHA-256.',
   ram:'Запись и сверка 12 шаблонов. Цель — до 80% свободной ОЗУ с запасом для Windows.',
   mb:'BIOS, контроллеры, события Windows и наблюдение за устройствами. Перед запуском можно проверить отдельные разъёмы.',
   ssd:'SMART, ресурс SSD, отклик 4 КиБ и карта чтения. В профилях продажи запись отключена.',
   hdd:'SMART, состояние секторов, отклик 4 КиБ и карта чтения. В профилях продажи запись отключена.',
   gpu:'VRAM до и после прогрева, VBIOS, вычисления, DirectX 11, OpenGL и бенчмарк. Дополнительные тесты выбираются по возможностям карты.'
 }
 const [title,description]=selected!=='full'?componentTests[kind][selected]:['Полная проверка'+(gpu?' GPU':''),descriptions[kind]]
 const graphics=isolated&&ringTest(desktopTest)
 box.innerHTML='<div class="deskKicker">'+esc(profiles[kind][0])+'</div><h1 id="testName">'+esc(title)+'</h1><p>'+esc(description)+'</p>'+
   (isolated?'<fieldset><legend>Длительность, мин</legend>'+[60,300,600].map(n=>'<button data-sec="'+n+'" aria-pressed="'+(n===desktopSeconds)+'">'+n/60+'</button>').join('')+
    '<input aria-label="Время в минутах от 1 до 60" title="От 1 до 60 минут" type="number" id="deskMinutes" min="1" max="60" required value="'+desktopSeconds/60+'"></fieldset>'+
    (desktopTest==='vram'?'<fieldset><legend>Объём видеопамяти</legend><input id="deskAmount" aria-label="Объём видеопамяти" type="number" required>'+['%','МиБ'].map(u=>'<button data-unit="'+u+'">'+u+'</button>').join('')+'</fieldset><small id="memoryHint"></small>':'')+
    (graphics?'<label>Разрешение<select id="deskSize">'+gpuSizeOptions(desktopWidth)+'</select></label>':''):'')+
    (gpu?ProUI.selector():'')
 if($('gpuDevice'))$('gpuDevice').onchange=e=>{graphicsChoice=Number(e.target.value);ProUI.remember(chosenCard());setup(kind)}
 if($('gpuDetails'))$('gpuDetails').onclick=ProUI.details
 function validate(){
   const valid=Array.from(box.querySelectorAll('input')).every(x=>x.validity.valid)
   $('action').disabled=!valid
   if(!valid)return
   desktopSeconds=$('deskMinutes').valueAsNumber*60
   box.querySelectorAll('[data-sec]').forEach(x=>x.setAttribute('aria-pressed',String(Number(x.dataset.sec)===desktopSeconds)))
   if($('deskAmount'))memoryValues[memoryUnit]=$('deskAmount').valueAsNumber
 }
 for(const b of box.querySelectorAll('[data-sec]'))b.onclick=()=>{
   $('deskMinutes').value=Number(b.dataset.sec)/60;validate()
 }
 if(isolated)$('deskMinutes').oninput=validate
 if($('deskAmount')){
   const amount=$('deskAmount')
   function switchUnit(u){
     memoryUnit=u
     const pct=u==='%'
     amount.min=pct?1:32;amount.max=pct?100:32768;amount.value=memoryValues[u]
     box.querySelectorAll('[data-unit]').forEach(x=>x.setAttribute('aria-pressed',String(x.dataset.unit===u)))
     setText('memoryHint',(pct?'Цель до 80% доступного бюджета. Для встроенной графики — доля общего буфера.':'32–32 768 МиБ.')+' Шаг 1 МиБ при измеренном бюджете дискретной карты, иначе 16 МиБ. Объём зависит от ОЗУ и драйвера.')
     validate()
   }
   amount.oninput=validate
   for(const b of box.querySelectorAll('[data-unit]'))b.onclick=()=>switchUnit(b.dataset.unit)
   switchUnit(memoryUnit)
 }
 if(isolated){
   const reset=document.createElement('button')
   reset.id='resetPreset';reset.textContent='Сбросить настройки'
   reset.onclick=()=>{desktopSeconds=300;desktopWidth=1920;memoryUnit='%';memoryValues={'%':80,'МиБ':512};try{localStorage.removeItem(presetKey)}catch{};desktopView()}
   box.append(reset)
 }
 if(graphics)$('deskSize').onchange=e=>desktopWidth=Number(e.target.value)
 const full=selected==='full'
 $('options').hidden=!full
 if(!full)$('resumeInfo').hidden=true
 if(!full&&!gpu)partSettings(box,selected)
 if((disk()||kind==='cpu'||kind==='ram'&&selected!=='windows')&&conf.elevated===false&&!conf.hardwareService){
   const note=document.createElement('small')
   note.id='storageNote'
   note.textContent=kind==='cpu'?'Для чтения температуры CPU может потребоваться доступ к PawnIO.':kind==='ram'?'Если нет температуры CPU, откройте вкладку с правами администратора.':'Для SMART и чтения может потребоваться доступ администратора.'
   const open=document.createElement('button')
   open.id='storageAdmin'
   if(kind==='ram'||kind==='cpu'){open.title=note.textContent;note.hidden=true;open.dataset.ramAdmin=''}
   open.textContent=kind==='ram'?'Открыть ОЗУ от имени администратора':'Открыть '+kind.toUpperCase()+' от имени администратора'
   open.onclick=()=>{
     if(!desktopHome()||(!disk()&&kind!=='ram'&&kind!=='cpu')||conf.elevated!==false)return
     open.disabled=true
     send('openStorageAdmin',{kind})
   }
   box.append(note,open)
   if(conf.hardwareSetup){
     open.textContent='Подключить датчики и SMART'
     open.title='Один запрос Windows для установки локальной службы и драйвера PawnIO. Тестер останется без прав администратора.'
     open.onclick=()=>hardwareSetup()
     note.textContent='Для всех запусков достаточно одной установки службы ByteBridge Hardware.'
   }
 }
 const action=$('action')
 action.innerHTML=icon('play',17)+(full?'Начать полную проверку':selected==='ports'?'Выбрать разъём':selected==='windows'?'Открыть диагностику Windows':selected==='bios'?'Показать BIOS':'Начать тест')
 action.onclick=full?chooseScope:gpu?()=>configureGpuTest(desktopTest,true):()=>configurePart(selected)
}
const plansOpenGL=()=>!singleTest&&kind==='gpu'&&!probing&&!demo&&renderWidth>=1920&&!flow99Plan()&&(!conf.buyer||gpuMode>1)
const levelTime=(n,i)=>plansOpenGL()?lengthText(n+graphicsExtra):((disk()&&(i===3||!i))?'до ':'')+lengthText(n)
const duration=()=>levelTime(seconds,level)
function completedLevel(r){
 const p=r?.plan
 if(p?.kind==='ram'&&RamView.incomplete(r.results)||CpuView.incomplete(r))return ''
 if(!p||demo||p.kind!==kind||r.state!=='completed'||r.errors>0||p.dxProbe||p.write||p.extended||
   ![1,2,3].includes(p.level)||p.seconds!==levelTimes(p.kind)?.[p.level-1])return ''
 if(disk()&&p.level===3&&r.results?.extendedComplete!==1)return ''
 if(p.kind==='gpu'&&(gpuNotices.failed(r.results)||r.results?.gpuProtectionStop===1))return ''
 return levelNames[p.level]
}
function optionsView(){
 if(soloName()){$('options').textContent=soloName()+soloDuration();return}
 const timings=levelTimes(),canPick=state==='idle'&&!conf.buyer&&!series
 const quick=[...(conf.options[kind]||[])]
 if(disk()&&local()&&!quick.includes(3600))quick.push(3600)
 if(canPick&&(timings||(!locked&&kind!=='gpu'&&quick.length>1))){
   const label=timings?'Уровень проверки':disk()?'Режим чтения':'Длительность'
   const variants=timings?'<optgroup label="Уровень проверки">'+timings.map((n,i)=>'<option value="level'+(i+1)+'">'+levelNames[i+1]+' · '+levelTime(n,i+1)+'</option>').join('')+'</optgroup>':''
   const localModes=!(desktopHome()&&currentChoice()==='full'&&timings)&&!locked&&!conf.online&&!demo?'<optgroup label="Локально · без уровня">'+quick.sort((a,b)=>a-b).map(n=>'<option value="'+n+'">'+(disk()?(n===3600?'Последовательно · ':'Выборка · '):'')+levelTime(n,0)+'</option>').join('')+'</optgroup>':''
   $('options').innerHTML='<span>'+label+'</span><select id="duration" aria-label="'+label+'">'+variants+localModes+'</select>'
   $('duration').value=level?'level'+level:String(seconds)
   $('duration').onchange=e=>{
     const v=e.target.value
     level=v.startsWith('level')?Number(v.slice(5)):0
     seconds=level?timings[level-1]:Number(v)
     render()
   }
   return
 }
 const name=state==='done'?completedLevel(result):levelNames[level]
 $('options').innerHTML=icon(conf.buyer?'lock':'time',16)+(probing?'Совместимость DirectX 11':
   (name?name+' · ':'')+duration()+(kind==='gpu'?' · '+renderWidth+' × '+renderWidth*9/16:''))
}
function levelSettings(){
 if(conf.buyer)return '<section class="notice fixedLevel">'+icon('lock',16)+'<div><b>Параметры продавца зафиксированы</b><p>'+
    (level?levelNames[level]+' · ':'')+duration()+(kind==='gpu'?' · '+modeLabels[gpuMode]+' · '+(gpuMode>1&&renderWidth>=1920?'DirectX 11 + OpenGL':'полная нагрузка')+' · '+renderWidth+' × '+renderWidth*9/16:'')+
    '</p>Если условия не позволяют безопасно повторить проверку, тест остановится.</div></section>'
 if(!level)return ''
 return '<fieldset class="levelPicker"><legend>Уровень проверки</legend><div>'+
   levelTimes().map((n,i)=>'<label><input type="radio" name="testLevel" value="'+(i+1)+'" '+(level===i+1?'checked':'')+'><span>'+levelNames[i+1]+'<small>'+levelTime(n,i+1)+'</small></span></label>').join('')+
   '</div><p id="levelHint" aria-live="polite"></p></fieldset>'
}
function levelHint(){
 if(flow99Plan())return 'Локальная диагностика без паспорта. После проверки сохраните JSON.'
 const note=kind==='gpu'?'Уровень задаёт длительность проверки. Загрузка измеряется датчиком GPU.':
   kind==='mb'?'Наблюдаем за составом и ошибками устройств PnP без стресс-теста.':
   disk()?(level===3?'Нужно прочитать все доступные адреса диска за 24 часа.':'Читаем выборку участков диска без записи.'):
   kind==='ram'?'Повторная сверка данных после паузы '+([0,10,30,60][level])+' с.':'Дольше проверяем стабильность вычислений под нагрузкой.'
 return note+' В паспорт попадёт только пройденный уровень.'
}
// Keep a bounded graph without losing observed peaks or the latest measurement.
const graphLimit=4000
// Interpolate display time only. Never synthesize sensor readings or report samples.
function displayClock(tick){
 let timer,origin,last=-1
 function update(){
  const elapsed=Math.floor((performance.now()-origin)/1000)
  if(elapsed>last){last=elapsed;tick(elapsed)}
 }
 return {
  start(sec=0){clearInterval(timer);last=-1;origin=performance.now()-sec*1000;timer=setInterval(update,100);update()},
  sync(sec){if(!Number.isFinite(sec)||sec<0)return
   if(!timer){this.start(sec);return}
   origin=Math.min(origin,performance.now()-sec*1000);update()
  },
  stop(){clearInterval(timer);timer=null}
 }
}
let clockSec=0
const gpuValues=()=>state==='done'?result?.results:gpuStats
const dualCycle=()=>kind==='gpu'&&gpuValues()?.dualApi===1
const extraGL=()=>dualCycle()?(gpuValues().glExtensionSec||glWindowSeconds)+(gpuValues().gpuRestPlanSec||0):0
const gpuExtra=()=>kind==='gpu'?warmupSeconds(gpuValues()?.profileWarmup??gpuValues()?.dxWarmupSec)+extraGL():0
const isWarmup=()=>kind==='gpu'&&state==='running'&&samples.at(-1)?.phase==='gpuWarmup'
function ramVolumeClock(sec){
 const eta=gpuStats.ramEtaSec
 if(gpuStats.ramStage===0)return 'Измеряем скорость · '+time(sec)
 if(Number.isFinite(eta)&&eta>0){
   if(eta>seconds-sec)return 'До лимита '+time(Math.max(0,seconds-sec))
   return 'Осталось ≈ '+time(Math.ceil(eta))
 }
 return 'Прошло '+time(sec)
}
// The volume test stops at the first complete cycle. Count measured checks
// (patterns, mixed access, readback) instead of counting down the safety cap.
function ramVolumeProgress(x,complete){
 if(!x||!x.ramPatterns)return {pct:0,label:'—'}
 const total=x.ramPatterns+2
 const count=(x.ramCompletedPatterns||0)+Number(RamView.controller(x))+Number(RamView.retention(x))
 return {pct:complete?100:Math.min(99,Math.floor(count*100/total)),label:count+' из '+total}
}
const wholeDrive=()=>disk()&&(level===3||partTest==='surface')
function driveClock(sec){
 if(gpuStats.disk4kActive)return 'Отклик 4 КиБ · '+(gpuStats.disk4kOps||0)+' запросов'
 const pct=gpuStats.readCoveragePct
 if(!(pct>0))return 'Подготовка чтения…'
 const estimate=sec*(100-pct)/pct
 const shown=pct<.01?'< 0,01':pct<100?display(Math.min(99.99,pct)):'100'
 return 'Прочитано '+shown+'%'+(sec>=15&&estimate>0&&estimate<seconds-sec?' · осталось ≈ '+time(Math.ceil(estimate)):'')
}
const clockStatus=sec=>wholeDrive()?driveClock(sec):ramByVolume()?ramVolumeClock(sec):kind==='gpu'&&samples.at(-1)?.phase==='gpuRest'?'До DirectX 11 · '+time(restTime(gpuStats)):isWarmup()?(ringTest(singleTest)?'Прогрев 3D · '+time(Math.max(0,gpuExtra()-sec)):'Прогрев 3D · до 1 мин'):(disk()?'До лимита ':'Осталось ')+time(Math.max(0,seconds+gpuExtra()-sec))
const componentClock=displayClock(sec=>{
 if(state!=='running'||demo||probing){componentClock.stop();return}
 clockSec=Math.min(seconds+gpuExtra()||Infinity,sec)
 if(!seconds)return
 const elapsed=time(clockSec)
 $('sceneInfo').innerHTML=icon('time',15)+' '+elapsed+(ramByVolume()?'':' / '+time(seconds+gpuExtra()))
 if(kind==='gpu'&&!$('gpuHud').hidden)setText('gpuTime','GPU  /  '+elapsed)
 const phase=$('steps').querySelector('.live small')
 if(phase)phase.textContent=time(Math.max(0,clockSec-Number(phase.dataset.start)))
 if(samples.length)setText('status',clockStatus(clockSec))
 if(ramByVolume())return
 const pct=wholeDrive()?Math.min(99,Math.floor(gpuStats.readCoveragePct||0)):Math.min(99,Math.floor((FlowHUD.progress($('dxLive'))??Math.max(0,clockSec-gpuExtra()+extraGL())/(seconds+extraGL()))*100))
 setText('percent',pct+'%');$('bar').style.width=pct+'%'
 $('bar').parentElement.setAttribute('aria-valuenow',pct)
 if((kind==='mb'||disk())&&!$('componentChart').hidden)partChart.render({kind,seconds,samples,elapsed:clockSec,state,device})
 FlowHUD.tick()
})
function graphSamples(source){
 if(source.length<=graphLimit)return source
 const keep=new Set([0,source.length-1]),phases=new Set(),peaks={}
 const stride=Math.ceil(source.length/(graphLimit-60))
 source.forEach((s,i)=>{
   if(i%stride===0||!phases.has(s.phase))keep.add(i)
   phases.add(s.phase)
   for(const k of ['temp','hotspot','memoryC','load','mhz','memoryMhz','watts','rpm','rate']){
     const key=k==='rate'?k+s.phase:k
     if(Number.isFinite(s[k])&&(!(key in peaks)||s[k]>source[peaks[key]][k]))peaks[key]=i
   }
 })
 for(const i of Object.values(peaks))keep.add(i)
 return source.filter((_,i)=>keep.has(i))
}
const phaseIndex=phase=>{
 if(kind==='gpu')return ({vram:1,stress:2,gpuRest:3,gpuWarmup:3,render:3,warmVram:4,bench:5})[phase]??0
 if(kind==='mb'&&(phase==='pnp'||phase==='read'))return 2
 if(disk())return ({smart:1,write:2,extended:2,read:write?3:2})[phase]??0
 return ({ramp:1,stress:2,bench:3,verify:1,fill:1})[phase]??0
}
const setText=(id,text)=>{$(id).textContent=text}
function holdPreview(){
 const phase=samples.at(-1)?.phase
 return !demo&&state==='running'&&(conf.lowMemory||singleTest==='vram'||phase==='bench'||isWarmup()||(kind==='gpu'&&phase==='render'))
}
function toggleMotion(){
 scene.update(paused||holdPreview(),state==='running',samples.at(-1)?.load);document.body.classList.toggle('paused',paused)
 $('motion').innerHTML=icon(paused?'play':'pause',16)
 $('motion').setAttribute('aria-label',paused?'Включить анимацию':'Приостановить анимацию')
}
$('motion').onclick=()=>{if(!scene)return;paused=!paused;toggleMotion()}
if(!demo){
 $('profile').title='Войти или зарегистрироваться · правой кнопкой выбрать браузер'
 $('profile').oncontextmenu=e=>{e.preventDefault();send('openProfile',{choose:true})}
}
$('systemInfo').innerHTML=icon('computer',20)
$('profile').innerHTML=icon('profile',21)
$('profile').onclick=()=>demo?window.open('https://kingbood.github.io/ByteBridge/#profile','_blank','noopener,noreferrer'):TesterAccount.open()||send('openProfile')
$('help').innerHTML=icon('help',21)
$('close').innerHTML=icon('close')
$('reset').innerHTML=icon('reset',17);$('reset').onclick=()=>scene?.reset()
$('zoom').innerHTML=icon('zoom',17);$('zoom').onclick=()=>scene?.zoom()
function theme(dark) {
 document.documentElement.classList.toggle('dark',dark)
 scene?.setTheme(dark)
 if($('passportPanel')&&result)mountPassport(result)
 $('theme').innerHTML=icon(dark?'sun':'moon',21)
 $('theme').title=dark?'Светлая тема':'Тёмная тема'
}
theme(document.documentElement.classList.contains('dark'))
$('theme').onclick=()=>{
 const dark=!document.documentElement.classList.contains('dark')
 theme(dark)

 try{localStorage.setItem('bb.tester.theme',dark?'dark':'light')}catch{}
}
$('more').innerHTML='Подробнее'+icon('right',15)
const {models,resolve}=window.bbModels
let previewModel=null,visualTicket=0
function visuals(device=null,example=null){
 const ticket=++visualTicket
 previewModel=demo?example:null
 const model=device?resolve(kind,device).item:previewModel
 const loader=$('modelWait')
 loader.hidden=false
 try{scene.select(kind,model)}
 catch(error){console.warn(error);scene.select(kind)}
 finally{requestAnimationFrame(()=>requestAnimationFrame(()=>{if(ticket===visualTicket)loader.hidden=true}))}
}
const modeLabels=['','Базовая сверка','Стандартная сверка','Сверка с Hotspot и VRAM']
const modeRanges=[null,[40,60],[70,85],[90,100]]
const modeTargets=modeRanges.map(range=>range?range.join('–')+'%':'')
let renderWidth=1920,gpuMode=1,probing=false,level=0,flow99Selected=false
const flow99Available=()=>conf.flow99===true&&kind==='gpu'&&local()&&!conf.buyer&&!conf.laptopId&&!series&&!probing
const flow99Plan=()=>flow99Available()&&level===1&&seconds===1200
// The native worker owns mode selection. A requested profile is not a measured result.
const isFlow99Run=()=>kind==='gpu'&&!dualCycle()&&!probing&&(flow99Selected||gpuStats.dxFlow99===1||result?.results?.dxFlow99===1)
const gpuTargetLabel=()=>'100%'
const flow99Finished=r=>r?.state==='diagnostic'&&r.results?.dxFlow99===1
function setup(k,preferred=null,keepSeries=false) {
 FlowHUD.reset($('dxLive'))
 partChart.reset()
 panel.reset()
 componentClock.stop()
 if(!keepSeries)resetSeries()
 singleTest=null;partTest=null;lastPointAt=0
 probing=false;renderWidth=1920;gpuMode=1;gpuStats={};flow99Selected=false
 kind=k;state='idle';result=null;device={};samples=[];idx=0;transfer='';write=false
 const p=profiles[k],seller=conf.buyer?conf.sellerPlan:null
 clockSec=0
 level=conf.buyer?(seller?.level||0):levelTimes()?(flow99Available()?1:2):0
 seconds=seller?.seconds??(level?levelTimes()?.[level-1]:conf.seconds??conf.options[k][0])
 if(k==='gpu'&&seller){
   renderWidth=seller.renderWidth||640;gpuMode=seller.gpuMode||1
 }
 const pending=conf.progress?.find(x=>x.plan.kind===k)
 if(pending&&!seller&&!keepSeries){
  const saved=pending.plan
  seconds=saved.seconds;level=saved.level||0
  gpuMode=saved.gpuMode||1;renderWidth=saved.renderWidth||640
 }
 setText('heading','Проверка '+p[1])
 const notebookTab=$('notebook')
 $('tabs').innerHTML=Object.entries(profiles).map(([v,d])=>`<button data-kind="${v}" class="${v===k?'active':''}" aria-pressed="${v===k}">${icon(v,20)}${d[0]}</button>`).join('')
 $('tabs').querySelectorAll('button').forEach(b=>b.onclick=()=>setup(b.dataset.kind))
 $('tabs').append(notebookTab)
 visuals(null,preferred)
 setText('chipLabel',k.toUpperCase()+'   /   '+p[4])
 setText('model',p[2])
 optionsView()
 $('manual').hidden=$('logs').hidden=demo
 toggleMotion();render()
}
let gpuStats={}
const panel=window.componentPanel()
const partChart=window.componentChart($('componentChart'))

function renderApi(){
 if(singleTest==='gl'||gpuStats.glRunning)return 'OpenGL'
 if(singleTest==='dx12'||singleTest==='auto'&&(gpuStats.dx12Available===1||gpuStats.dx12Checks>0||result?.graphicsApi==='DirectX 12'))return 'DirectX 12'
 return 'DirectX 11'
}
function updateHud(live,s){
 const hud=$('gpuHud')
 hud.hidden=kind!=='gpu'||!live||!s
 if(hud.hidden)return
 const v=gpuStats, dx=s.phase==='render', n=Number.isFinite
 const unit=(x,u='')=>n(x)?display(x)+u:'—'
 const row=(label,x,cap,u,color,extra='')=>'<div class="hudRow"><span>'+label+'</span><b>'+unit(x,u)+extra+'</b></div>'
 const fan=i=>{
   const rpm=v['fan'+i+'Rpm'],pct=v['fan'+i+'Pct']
   return row('Fan '+i,pct,100,'%', '#82dcd1',n(rpm)?' · '+display(rpm)+' RPM':'')
 }
 const id=device.facts?.['PCI ID']?.match(/VEN_([0-9a-f]{4})&DEV_([0-9a-f]{4})/i)
 const used=v.gpuUsedMiB,total=v.gpuTotalMiB
 $('gpuTime').textContent=(demo?'ДЕМО · ':'')+'GPU  /  '+time(Math.max(clockSec,s.sec))
 $('gpuReadings').innerHTML='<div class="hudId">'+renderApi()+' · '+renderWidth+' × '+(renderWidth*9/16)+''+(id?' · '+id[1]+'-'+id[2]:'')+'</div>'+
 (isWarmup()?'<div>Прогрев 3D · вне зачёта</div>':dx&&!demo?'<div>'+'Цель · '+gpuTargetLabel()+'</div>':'')+
 (v.gfxVersion===1&&s.phase==='bench'?'<div class="hudFps">Бенчмарк DX11 · '+unit(v.gfxFps,' FPS')+'</div>':dx?'<div class="hudFps"><strong>'+unit(v.sceneFps)+'</strong> FPS · '+unit(v.sceneMs,' мс')+'</div><div>Мин '+unit(v.sceneMin)+' · Макс '+unit(v.sceneMax)+' · Сред '+unit(v.sceneAvg)+'</div><div>'+unit(v.sceneFrames,' кадров')+' · '+unit(v.dxFrames,' пар')+' · '+time(v.sceneElapsed||0)+'</div>':
 '<div>'+(v.sceneFrames?unit(v.sceneAvg,' FPS в среднем')+' · '+unit(v.sceneFrames,' кадров'):'FPS появится на этапе 3D')+'</div>')+
 row('GPU',s.temp,v.stopC||100,' °C','#ffab60',n(v.stopC)?' / '+v.stopC:'')+row('Hotspot',s.hotspot,v.hotspotStopC||100,' °C','#ff8262',n(v.hotspotStopC)&&n(s.hotspot)?' / '+v.hotspotStopC:'')+row('Нагрузка',s.load,100,'%','#65baff')+
 row('VRAM °C',s.memoryC,v.vramStopC||100,' °C','#ffab60',n(v.vramStopC)&&n(s.memoryC)?' / '+v.vramStopC:'')+row('VRAM',n(used)&&total?Math.round(100*used/total):null,100,'%','#68dfae',n(used)?' · '+display(used)+' МиБ':'')+
 fan(0)+fan(1)+row('Питание',s.watts,v.gpuLimitW,' Вт','#b99bff',v.gpuLimitW&&n(s.watts)?' · '+Math.round(100*s.watts/v.gpuLimitW)+'% лим.':'')+
 '<div class="hudId">Ядро '+unit(s.mhz,' МГц')+' · VRAM '+unit(s.memoryMhz,' МГц')+'</div><small>FPS со сверкой и паузами · — нет данных</small>'
}

function render(){
 const run=state==='running',end=state==='done',last=samples.at(-1)
 const pass=!CpuView.incomplete(result)&&!(kind==='ram'&&RamView.incomplete(result?.results))&&(result?.state==='completed'||flow99Finished(result)||soloName()&&result?.state==='diagnostic'&&!result?.errors)&&!(kind==='gpu'&&(result?.errors>0||gpuNotices.failed(result?.results)))
 const studio=document.body.classList.contains('gpuDashboard')
 updateHud(run&&!studio,last)
 const in3d=run&&!demo&&kind==='gpu'&&last?.phase==='render'
 const calibrating=run&&!demo&&kind==='gpu'&&isWarmup()
 document.body.classList.toggle('dxScene',in3d||calibrating&&!$('dxLive').hidden)
 if(!in3d&&!calibrating)clearPreview($('dxLive'))
 const secs=(end&&result?result.elapsed+(result.results?.glExtensionSec||0)+(result.results?.gpuRestSec||0):null)??Math.max(clockSec,last?.sec||0)
 $('systemInfo').hidden=!local()||run&&!studio
 $('notebook').hidden=$('systemInfo').hidden||conf.notebookDetected!==true
 $('systemInfo').disabled=run
 document.body.dataset.test=state
 $('history').hidden=demo||kind==='mb'||!samples.length
 $('watch').disabled=run
 $('manual').disabled=$('logs').disabled=run
 $('dxDiagnostic').hidden=!(local()&&kind==='gpu'&&state==='idle')
 $('memoryDiagnostic').hidden=!(local()&&kind==='ram'&&state==='idle')
 const point=conf.progress?.find(x=>x.plan.kind===kind)
 $('resumeInfo').hidden=!point||state!=='idle'
 if(point)setText('resumeInfo','Сохранено '+time(point.at)+' из '+time(point.plan.seconds+warmupSeconds(point.dxWarmupSec))+(conf.live?'. Продолжить можно с интернетом. Для нового теста запросите задание на сайте.':'. Нажмите «Начать проверку», чтобы продолжить или начать заново.'))
 $('safety').innerHTML=icon('shield',17)+(kind==='mb'?'Наблюдение без нагрузки. Настройки BIOS не меняются.':disk()&&level?(level===3?'Без записи. Полное чтение может занять до 24 часов.':'Без записи. Тест охватывает выборку участков диска.'):extended()?'Без записи. За час может быть прочитана только часть диска.':kind==='hdd'?'Без записи на диск. Тест охватывает только выборку секторов.':kind==='ssd'?'Пробная запись включается только с вашего согласия.':kind==='ram'?'Тест охватывает только выделенную память.':'Контроль температуры и автоматическая остановка нагрузки.')
 if(disk()&&(partTest||desktopHome()&&currentChoice()!=='full'))$('safety').innerHTML=icon('shield',17)+((partTest||currentChoice())==='file'?'Запись только во временный файл 64 МиБ.':'Только чтение. Данные на диске не изменяются.')
 if(kind==='gpu'&&(singleTest||desktopHome()&&desktopTest!=='full')){
   $('safety').innerHTML=icon('time',17)+'Термозащита включена. При сбоях остановите тест вручную.'
 }else if(kind==='gpu'&&!demo&&(run||end)){
   const v=end?result.results||{}:gpuStats
   if(Number.isFinite(v.hotspotStopC)&&Number.isFinite(v.vramStopC)&&Number.isFinite(v.stopC)){
     const reserve=Math.min(v.stopC-(last?.temp??0),v.hotspotStopC-(last?.hotspot??0),v.vramStopC-(last?.memoryC??0))
     const hint=run&&reserve<=0?'Предел достигнут · ':run&&v.dxCooling?'Снижаем нагрузку · ':''
 $('safety').innerHTML=icon('shield',17)+hint+'Пороги остановки · GPU '+v.stopC+' °C · Hotspot '+v.hotspotStopC+' °C · VRAM '+v.vramStopC+' °C'
   }
 }
 document.body.classList.toggle('running',run)
 scene.update(paused||holdPreview()||$('inspector').open,run,last?.load)
 $('tabs').querySelectorAll('button').forEach(b=>b.disabled=locked||run)
 if((run||end)&&$('options').dataset.state!==state)optionsView()
 $('options').hidden=false
 $('options').dataset.state=state
 let percent=pass?100:seconds?Math.min(99,Math.floor((FlowHUD.progress($('dxLive'))??Math.max(0,secs-gpuExtra()+extraGL())/(seconds+extraGL()))*100)):run?25:0
 if(wholeDrive()&&(run||end&&!pass))percent=Math.min(99,Math.floor((end?result?.results:gpuStats)?.readCoveragePct||0))
 const volume=ramByVolume()?ramVolumeProgress(end?result.results:gpuStats,pass):null
 if(volume)percent=volume.pct
 setText('percent',volume?volume.label:percent+'%')
 $('bar').style.width=percent+'%'
 const track=$('bar').parentElement
 track.setAttribute('aria-valuenow',percent)
 if(volume)track.setAttribute('aria-valuetext','Завершено проверок · '+volume.label)
 else track.removeAttribute('aria-valuetext')
 setText('stepTitle',end?(pass?'Проверка завершена':result?.state==='fault'?'Обнаружена ошибка':'Неполная проверка'):studio?'Проверка GPU':run?'Идёт проверка':'Этапы проверки')
 $('stepTitle').toggleAttribute('data-isolated',!!soloName())
 if(soloName()&&(end||run))setText('stepTitle',volume?'Готово проверок':soloName())
 const stages=[...profiles[kind][3]]
 const dual=dualCycle()||state==='idle'&&plansOpenGL()||studio&&!last&&plansOpenGL()
 if(dual){
   stages[0]='Проверка OpenCL'
   stages[5]='Бенчмарк'
   stages.splice(3,1,'DirectX 11','OpenGL')
   if(last?.phase==='gpuRest')stages[3]='Отдых перед DirectX 11'
   if(isWarmup())stages[gpuStats.glRunning?4:3]=gpuStats.handoff?'Переход к OpenGL':gpuStats.glRunning?'OpenGL · проверка стабильности':'DirectX 11 · прогрев'
 }else if(isWarmup())stages[3]='Прогрев перед 3D'
 if(disk()&&gpuStats.disk4kActive)stages[2]='Случайное чтение 4 КиБ'
 else if(sequential())stages[2]='Последовательное чтение'
 if(kind==='mb'&&level)stages[2]='Наблюдение за PnP'
 if(write)stages.splice(2,0,'Запись и сверка файла')
 if(soloName())stages.splice(0,stages.length,volume?'Шаблоны, смешанный доступ и сверка после паузы':soloName())
 const outcomes=end&&!demo&&!soloName()?stageEvidence(result):null
 // Progress can move on while a mismatch remains recorded on its own step.
 const issues=kind==='gpu'&&run?[gpuStats.gpuPreflightErrors,gpuStats.vramInitialErrors,
   gpuStats.computeErrors||gpuStats.integerErrors,gpuStats.dxErrors,...(dual?[gpuStats.glErrors]:[]),
   gpuStats.vramWarmErrors,gpuStats.gfxErrors]:[]
 $('steps').innerHTML=stages.map((s,i)=>{
   const outcome=outcomes?.[i],failed=soloName()?result?.state==="fault":outcome?.fault||issues[i]>0,active=run&&(soloName()||i===idx)
   const done=soloName()?pass:outcome?outcome.ok:!failed&&(pass||i<idx)
   const phaseStart=active&&last?(gpuStats.glRunning&&Number.isFinite(gpuStats.apiSec)?last.sec-gpuStats.apiSec+(isWarmup()?0:gpuStats.dxWarmupSec||0):samples.find(sample=>sample.phase===last.phase)?.sec):0
   return `<div class="step ${done?'ok':active?'live':''}${failed?' failed':''}"><span>${done?icon('check',15):failed?'!':i+1}</span>${s}${active&&seconds?'<small title="Время этапа" data-start="'+(phaseStart??secs)+'">'+time(Math.max(0,secs-(phaseStart??secs)))+'</small>':''}</div>`
 }).join('')
 setText('sceneStatus',end?(pass?'Завершено':'Остановлено'):run?(last?.phase==='gpuRest'?'Отдых · '+time(restTime(gpuStats)):isWarmup()?'Прогрев · вне зачёта':last?.phase==='render'?renderApi()+' · сверка кадров':last?'Измерение показателей':'Инициализация'):'Ожидание запуска')
 $('sceneInfo').innerHTML=icon('time',15)+' '+(volume?time(secs):seconds?(run||end?time(secs)+' / ':'')+time(seconds+gpuExtra()):duration())
 let button=$('action')
 button.disabled=false; button.classList.toggle('danger',run)
 button.innerHTML=run?icon('stop',16)+'Остановить тест':end?icon('file')+'Открыть отчёт':icon('play',17)+(demo?'Запустить демо':canChooseGpu()?'Выбрать тест':'Начать проверку')
 button.onclick=run?cancel:end?report:canChooseGpu()?chooseGpuTest:chooseScope
 desktopView()
 const remaining=partTest&&!seconds?'Опрос устройства…':clockStatus(secs)
 setText('status',run?(last?remaining:'Чтение сведений об устройстве…'):end?(transfer==='waitingTab'?'Ожидаем исходную вкладку сайта…':transfer==='manualTab'?'Откройте ссылку в исходном браузере.':transfer==='browser'?'Сводка передана во вкладку сайта.':transfer==='copied'?'Ссылка скопирована':transfer==='sent'?'Отчёт принят сервером':transfer==='retry'?'Не удалось отправить отчёт':transfer==='sending'?'Отправка отчёта…':result.reason.slice(0,125)):demo?'Демонстрация без нагрузки на оборудование':conf.online?(conf.buyer?'Заказ № ':'Объявление № ')+conf.listing:'Устройство определится при запуске')
 if(probing){
   const ok=result?.state==='diagnostic'
   setText('sceneInfo','3 пары кадров')
   setText('stepTitle','Совместимость DirectX 11')
   setText('sceneStatus',run?'Короткая проверка':ok?'Проверка завершена':'Остановлено')
   const pct=Math.floor((result?.results?.dxFrames||0)*100/3)
   setText('percent',pct+'%')
   $('bar').style.width=pct+'%'
   document.querySelector('.track').setAttribute('aria-valuenow',pct)
   setText('steps','Только сверка кадров. Без оценки и паспорта.')
 }
 if(singleTest&&run){
   const x=gpuStats
   setText('stepTitle',localGpuTests[singleTest][0])
   setText('sceneStatus',singleTest==='vram'?(x.vramBufferMiB?'Буфер '+x.vramBufferMiB+' МиБ · проходов '+(x.vramRounds||0):'Подготовка буферов'):
     singleTest==='compute'?'Целочисленных сверок '+(x.integerRuns||0):singleTest==='rt'?'Проверено лучей '+display(x.rtChecks||0):singleTest==='vulkan'?'Сверено значений '+display(x.vkChecks||0):singleTest==='dx12'||x.dx12Checks?'Сверено пикселей '+display(x.dx12Checks||0):'Сверено пар кадров '+(x.dxFrames||0))
 }
 metrics()
 $('options').hidden=run||desktopHome()&&currentChoice()!=='full'
 const planSec=probing?0:seconds+(kind==='gpu'&&dual?graphicsExtra:0)
 const hasTimeline=studio||kind==='gpu'&&end&&$('flowChart')?.hidden===false
 $('componentChart').hidden=hasTimeline
 const chartSec=volume?(end?Math.max(1,Math.ceil(secs)):Math.max(60,Math.ceil(secs/60)*60)):planSec
 if(!hasTimeline)partChart.render({kind,seconds:chartSec,samples,elapsed:secs,state,device,level,write})
 if(!studio)panel.render({kind,samples,elapsed:secs,state,device,level,write,dual,planSec,
    renderWidth,seconds,result,byVolume:!!volume,partTest,singleLabel:soloName()||null,stats:end?result?.results||{}:gpuStats,probing})
 if((in3d||calibrating)&&!probing)FlowHUD.refresh()
 if(end&&series?.finish){
   button.textContent='Итоги сценария';button.onclick=scenarioSummary
   setText('status',series.finish.state==='completed'?'Сценарий завершён':series.finish.state==='fault'?'Завершено с замечаниями':'Сценарий остановлен')
 }
}
function metrics() {
 if(kind==='mb'){
    const facts=result?.facts??device?.facts??{}
    $('metrics').innerHTML=['Ревизия','BIOS','Слоты RAM по SMBIOS','Установлено модулей'].map((k,i)=>`<div class="card metric"><div class="metriclabel">${icon(i<2?'mb':'ram')}${k}</div><b style="overflow-wrap:anywhere">${esc(facts[k])}</b></div>`).join('')
    return
 }
 const last=samples.at(-1)
 const drawing=kind==='gpu'&&last?.phase==='render'
 const fields=kind==='gpu'||kind==='cpu'?['temp','load','mhz',drawing?'rate':'watts']:kind==='ram'?['temp','memoryC','rate','sec']:['temp','rate','errors','sec']
 $('metrics').innerHTML=fields.map(k=>{
    const [label,unit,tone,pic]=drawing&&k==='rate'?[renderApi(),'пар/с','var(--blue)','gpu']:keys[k]
    let value=k==='errors'?result?.results?.readErrors:last?.[k]
    let nums=samples.slice(-80).filter(s=>!drawing||k!=='rate'||s.phase==='render').map(s=>s[k]).filter(Number.isFinite)
    const mx=Math.max(1,...nums),mn=Math.min(0,...nums)
    let line=nums.length<2?'M0 26H102':'M'+nums.map((n,i)=>[100*i/(nums.length-1),34-(n-mn)/(mx-mn)*29].join(',')).join(' L')
    let graph=`<svg viewBox="0 0 102 40" class="chart" preserveAspectRatio="none"><defs><linearGradient id="t${k}" x2="0" y2="1"><stop stop-color="${tone}" stop-opacity=".24"/><stop offset="1" stop-color="${tone}" stop-opacity="0"/></linearGradient></defs><path d="${line} L100 40H0Z" fill="${nums.length<2?'none':'url(#t'+k+')'}"/><path d="${line}" stroke-width="2" fill="none" stroke="${tone}" ${nums.length<2?'stroke-dasharray="4 5" opacity=".36"':''}/></svg>`
    return `<div class="card metric" style="--tone:${tone}"><div class="metriclabel">${icon(pic,18)}${kind==='ram'&&k==='temp'?'Температура CPU':kind==='ram'&&k==='memoryC'?'Температура ОЗУ':label}</div><div class="value">${value==null?'—':display(Math.round(value))}<small>${unit}</small></div>${graph}</div>`
 }).join('')
}
function cancel(){
 if(!demo) send('cancel')
 else {clearInterval(demoTimer);receive({type:'cancelled'})}
}
const dialog=$('dialog')
function brandTitle(withProduct=false){
 const brand=document.querySelector('header .brand').cloneNode(true)
 if(!withProduct)brand.querySelector('.software').remove()
 return brand
}
function modal(title,body,buttons=[],onclose=null) {
 $('close').hidden=false
 dialog.classList.remove('report')
 $('dialogTitle').replaceChildren(title);$('content').innerHTML=body;$('dialogActions').replaceChildren()
 for(const [text,fn,style] of buttons) {
    const b=document.createElement('button');b.textContent=text;b.className=style||'primary'
    b.onclick=()=>{if(fn?.()!==false)dialog.close()}
    $('dialogActions').append(b)
 }
 const close=()=>{dialog.close();onclose?.()}
 $('close').onclick=close
 dialog.oncancel=e=>{e.preventDefault();close()}
 if(!dialog.open)dialog.showModal()
 $('content').scrollTop=0
}
function gpuModeHint(){
 if(flow99Plan())return 'Цель на 10 минут в DirectX 11 — загрузка GPU 99–100%. Экспериментальная высокая нагрузка. При согласованных показаниях ядра по нескольким каналам GPU может нагреться до 90 °C. У отдельных моделей допустимый предел ниже. Убедитесь в исправности охлаждения. При перегреве или потере датчика тест остановится раньше. Оставайтесь рядом.'
 return 'DirectX 11 → OpenGL (+10 мин). Перед DirectX 11 — минута отдыха. Нагрузка до 100%. Верхний предел ядра — 100 °C, аварийная отсечка — 105 °C. Ограничения устройства имеют приоритет. Проверьте охлаждение и оставайтесь рядом. Без показаний загрузки её уровень не подтверждается.'
}
function gpuSettings(){
 if(conf.buyer)return ''
 return `<section class="gpuPlan"><b>Нагрузка на видеокарту</b>
 <div>${level?'':'<label>Весь цикл<select id="gpuMinutes">'+[1200,1800].map(t=>'<option value="'+t+'" '+(t===seconds?'selected':'')+'>'+(t/60+11)+' мин</option>').join('')+'</select></label>'}
 <label>Разрешение 3D<select id="gpuSize">${gpuSizeOptions(renderWidth)}</select></label></div>
 <p id="modeHint">${gpuModeHint()}</p>
 <output aria-live="polite" id="gpuHint"></output>
 <p>Фактическая загрузка может отличаться от цели. При полосах или мерцании нажмите «Остановить тест».</p></section>`
}
function chooseGpuTest(){
 if(!canChooseGpu())return
 modal('Что проверить на видеокарте?',`<button class="choice" id="gpuFull"><b>Полная проверка</b> · все этапы</button>
 <p>После отдельной проверки откроется паспорт с её результатами. Подтверждение для продажи выдаёт сервер.</p>
 ${Object.entries(localGpuTests).filter(([id])=>hasTest(id)).map(([id,[label]])=>'<button class="choice" data-test="'+id+'">'+label+'</button>').join('')}`,[['Отмена',null,'secondary']])
 $('gpuFull').onclick=()=>{dialog.close();chooseScope()}
 for(const b of $('content').querySelectorAll('[data-test]'))b.onclick=()=>configureGpuTest(b.dataset.test)
}
function configureGpuTest(id,fromHome=false){
 if(!ProUI.ready())return ProUI.details()
 if(!canChooseGpu()||!Object.hasOwn(localGpuTests,id)||!hasTest(id))return
 const graphics=ringTest(id),card=chosenCard()
 const [title,description]=localGpuTests[id]
 const memory=id==='vram'?(memoryUnit==='%'?{vramPercent:memoryValues['%']}:{vramMiB:memoryValues['МиБ']}):{}
 const summary=id==='vram'?'<p><b>Запрошено '+memoryValues[memoryUnit]+' '+memoryUnit+'</b>. Для дискретной карты цель ограничена 80% доступного бюджета. Объём зависит от ОЗУ и драйвера. Минимум 32 МиБ. Для дискретной карты с известным бюджетом процент округляется вверх до целого МиБ.</p>':''
 modal(title,`<section class="gpuPlan"><p>${description}</p>${summary}<div>
 <label>Длительность<select id="localTime">${Array.from({length:60},(_,i)=>'<option value="'+(i+1)*60+'">'+(i+1)+' мин</option>').join('')}</select></label>
 ${graphics?'<label>Разрешение<select id="localSize">'+gpuSizeOptions(1920)+'</select></label>':''}</div>
 <p>${card?'Проверяем '+esc(card.name):'Если видеокарт несколько, выберите нужную перед началом нагрузки.'}</p></section>
 <p><b>Термозащита включена.</b> Тестер подаёт нагрузку без регулирования. ${graphics?'Прогрев на полной мощности занимает 10 с сверх выбранного времени. В среднюю загрузку входят все замеры после прогрева.':''} Порог ядра GPU — 100 °C или ниже по ограничениям устройства. У Hotspot и VRAM свои пределы. Без свежей температуры через 0,2 с подача команд приостанавливается, через 2 с тест останавливается.</p>
 <p>Сохраните работу, закройте игры и проверьте охлаждение. Возможны зависание и потеря данных. Оставайтесь рядом. При сбоях изображения остановите тест.</p>
 <label><input id="allowLocal" type="checkbox">Согласен на нагрузку и сбор локальных показаний без отправки на сайт</label>`,
 [['Назад',()=>{if(fromHome)return true;chooseGpuTest();return false},'secondary'],['Запустить',()=>{
   if(!canChooseGpu()||!$('allowLocal').checked)return false
   singleTest=id;seconds=Number($('localTime').value);level=0;gpuMode=graphics?3:1
   renderWidth=graphics?Number($('localSize').value):0
   desktopTest=id;desktopSeconds=seconds;if(graphics)desktopWidth=renderWidth;savePreset()
   if(graphics)FlowHUD.begin($('dxLive'),seconds,0)
   componentClock.stop();clockSec=0;gpuStats={};readingCache.clear();lastPointAt=0;state='running';samples=[];result=null;idx=0;render()
   send('start',{plan:{kind:'gpu',seconds,localGpu:id,renderWidth,gpuMode,...memory},...(card?{graphicsKey:card.key}:{}),consent:true,localConsent:true,share:false})
 }]])
 if(fromHome){
   $('localTime').value=String(desktopSeconds)
   if(graphics)$('localSize').value=String(desktopWidth)
 }
 const startButton=$('dialogActions').lastChild
 startButton.disabled=true
 $('allowLocal').onchange=()=>startButton.disabled=!$('allowLocal').checked
}
function chooseScope(){
 if(!local()||!conf.notebookDetected||conf.laptopId||series)return consent()
 const single={gpu:'видеокарту',cpu:'процессор',ram:'оперативную память',ssd:'SSD',hdd:'HDD',mb:'материнскую плату'}[kind]
 modal('Обнаружен ноутбук',`<p>Проверить только ${single} или весь ноутбук?</p>
 <p>Для отдельного теста сохраним выбранные настройки. Для паспорта ноутбука проверим комплектующие по очереди с паузами.</p>`,[
  ['Только '+single,()=>{dialog.close();consent();return false}],
  ['Весь ноутбук',()=>{dialog.close();$('notebook').click();return false},'secondary']
 ])
}
function hardwareSetup(){
 modal('Подключить датчики и SMART','<p>Windows запросит права администратора один раз. Если драйвера PawnIO нет, программа скачает его с GitHub, проверит подпись и установит. Локальная служба ByteBridge Hardware будет запускаться вместе с Windows. Она читает датчики CPU, ОЗУ и SMART, а также проверяет чтение диска. Содержимое блоков не передаётся тестеру. Запись временного файла выполняет сам тестер с правами пользователя.</p><p>Удалить службу можно через ByteBridgeHardwareSetup.exe.</p>',
   [['Отмена',null,'secondary'],['Установить службу',()=>send('installHardware')]])
}
function cpuPermission(){
 if(kind!=='cpu'||!desktopHome()||conf.hardwareService||conf.elevated!==false||cpuAccess!=='denied'||
    hardware.some(d=>d.cpu&&Number.isFinite(d.temp)&&performance.now()-d.at<5500))return false
 if(conf.hardwareSetup&&!conf.hardwareService){hardwareSetup();return true}
 modal('Нужен доступ к температуре CPU','<p>Windows ограничила доступ к драйверу PawnIO. Откройте вкладку CPU от имени администратора и подтвердите запрос Windows. В новом окне выберите тест и параметры. Нагрузка сама не запустится.</p>',
    [['Отмена',null,'secondary'],['Открыть CPU от имени администратора',()=>send('openStorageAdmin',{kind:'cpu'})]])
 return true
}
function consent(){
 if(canChooseGpu()&&!ProUI.ready())return ProUI.details()
 if(cpuPermission())return
 if(demo){start();return}
 let boardReview=null
 const boardResume=kind==='mb'&&(conf.resumeKind==='mb'||conf.progress?.some(x=>x.plan?.kind==='mb'))
 const target=conf.buyer?'заказ':'объявление'
 const desc={
   mb:'Проверим сведения о BIOS и контроллерах. Отметки о разъёмах попадут в паспорт отдельно от автоматических измерений.',
   gpu:'Сверим 12 шаблонов в выделенном буфере VRAM до и после прогрева. Сравним результаты FP32 и целочисленных вычислений OpenCL, затем пары кадров DirectX 11 и OpenGL при поддержке обоих движков. При длительной полной нагрузке верхний предел ядра может достигать 100 °C. У устройства возможен более низкий предел. Прогрев перед 3D займёт дополнительно до минуты. Он не входит в замеры стресс-теста. При перегреве или отсутствии достоверной температуры 2 секунды тест прекратится. Ошибки сверки сохранятся в отчёте. При них тест может продолжиться без положительной оценки.',
   ram:'Цель — до 80% свободной ОЗУ. Проверим 12 шаблонов, нагрузим контроллер памяти и повторно сверим данные после паузы. Пауза входит во время теста. Без температуры CPU доступна только малая выборка с неполным итогом.',
   cpu:'Сразу запустим полную нагрузку выбранного профиля. Изменения частоты и троттлинг запишем в отчёт. Сверим FP32, FP64, целые числа и SHA-256. Проверим кэш, работу с ОЗУ и доступные ядра. Проверим FPU и доступные инструкции SSE2, AVX, AVX2 и AVX-512F. При перегреве или отсутствии достоверной температуры 2 секунды тест прекратится. Ошибки сверки сохранятся в отчёте. При них тест может продолжиться без положительной оценки.'
 }[kind]||(level?'Сначала прочитаем SMART. Если диск уже сбоит, откажитесь от нагрузки.':extended()?'Последовательное чтение без записи. По истечении часа остановимся, даже если прочитана только часть диска. Доля покрытия будет в отчёте.':'Сначала прочитаем SMART, затем проверим скорость чтения выборки секторов.')
 if(conf.buyer&&(kind==='gpu'&&!conf.sellerPlan||conf.sellerPlan?.kind&&conf.sellerPlan.kind!==kind||!Number.isFinite(seconds)||level&&levelTimes()?.[level-1]!==seconds))
   return modal('Нет параметров продавца','<p>Обновите страницу заказа и запустите сверку заново. Исходные параметры не удалось подтвердить.</p>',[['Закрыть',null]])
 modal('Перед запуском',`${levelSettings()}${kind==='gpu'?gpuSettings():''}${conf.updateStatus?'<p role="status">'+esc(conf.updateStatus)+(/не удалось/i.test(conf.updateStatus)?' '+helpLink(BBRecovery.byId('update')):'')+'</p>':''}<div class="notice"><b>${conf.buyer?'Сверка с паспортом продавца · ':''}${profiles[kind][0]}${kind==='gpu'||level||conf.buyer?'':' · '+duration()}</b><br>${desc}</div>
 ${kind==='mb'?'<section class="boardInvite"><button type="button" class="link" id="boardOpen">Проверить разъёмы</button><small id="boardSummary" role="status">'+BoardView.intro(null)+'</small>'+(boardResume?'<small>При продолжении сохранятся отметки первоначального запуска. Изменения применятся только к новой проверке.</small>':'')+'</section>':'<p>Сохраните работу, закройте игры, проверьте охлаждение и питание. На неисправной системе возможны зависание и потеря данных. Оставайтесь у компьютера.</p>'}
 <p>В отчёт войдут модель, характеристики, хеш доступного идентификатора, показания датчиков и результаты${kind==='mb'&&!level?'':', включая число аппаратных ошибок в журнале Windows за время теста'}. Файлы, экран и звук не собираются.</p>
 ${disk()?'<p><b>Сначала сохраните резервную копию на другом носителе.</b> Если диск уже сбоит, откажитесь от нагрузки.</p>':''}
 ${disk()&&(extended()||level)?'<label id="readConsent" '+(sequential()?'':'hidden')+'><input id="allowExtended" type="checkbox">Разрешаю последовательное чтение выбранного диска до '+(level?'24 часов':'60 минут')+' без записи</label>':kind==='ssd'&&!conf.buyer?'<label><input id="allowWrite" type="checkbox">Разрешить запись и сверку 64 МиБ в новом временном файле на выбранном SSD</label>':''}
 ${conf.history&&level?'<label><input type="checkbox" id="saveHistory">Сохранить сводку в «Мои тесты» на ByteBridge</label><p>Откроется браузер профиля или браузер по умолчанию. Сводка без подписи сервера останется в этом браузере. Для передачи разрешите доступ к локальной сети. Паспорт действует 7 дней.</p>':''}
 <label><input type="checkbox" id="allowTest">Согласен на диагностику и сбор указанных данных</label>
 ${conf.pages?'<label><input type="checkbox" id="allowSend">Вернуть сводку проверки в '+target+' № '+esc(conf.listing)+' через '+esc(conf.origin)+'</label><p>Оставьте исходную вкладку открытой. Если результат не появился, вставьте в неё ссылку из тестера. Сводка включает модель, результаты, поминутные максимумы температуры и хеш идентификатора детали, если он доступен. Серийный номер не передаётся. Файл установки содержит одноразовый ключ, не пересылайте его.</p>':conf.online?'<label><input type="checkbox" id="allowSend">Передать отчёт и хеш идентификатора устройства, если доступен. '+target+' № '+esc(conf.listing)+' на '+esc(conf.origin)+'</label>':'<p>Проверка локальная. Данные не отправляются.</p>'}
 ${conf.live?'<p>Во время теста сервер получает контрольные замеры. При отмене они останутся на сервере без итогового отчёта. Назначение задания и получатель заданы сервером.</p>':''}`,[['Отмена',null,'secondary'],['Запустить',()=>{if(!approved())return false
   if(kind==='gpu'&&!conf.buyer){if($('gpuMinutes'))seconds=+$('gpuMinutes').value;renderWidth=+$('gpuSize').value}
   start(boardReview)}]])
 const approved=()=>$('allowTest').checked&&(!conf.online||$('allowSend').checked)&&(!sequential()||$('allowExtended').checked)
 const refresh=()=>$('dialogActions').lastChild.disabled=!approved()
 const resetApproval=()=>{
   for(const id of ['allowTest','allowSend','allowExtended'])if($(id))$(id).checked=false
   refresh()
 }
 if($('boardOpen'))$('boardOpen').onclick=async()=>{
   const next=await BoardView.open(boardReview,true)
   if(!next||!dialog.open||!$('boardSummary'))return
   boardReview=next
   setText('boardOpen',Object.keys(next.ports).length?'Изменить отметки о разъёмах':'Проверить разъёмы')
   setText('boardSummary',BoardView.intro(next))
   resetApproval()
 }
 if($('levelHint')){
   setText('levelHint',levelHint())
   for(const input of document.querySelectorAll('input[name=testLevel]'))input.onchange=()=>{
     level=Number(input.value)
     seconds=levelTimes()[level-1]
     if($('duration'))$('duration').value='level'+level
     setText('levelHint',levelHint())
     if($('readConsent'))$('readConsent').hidden=!sequential()
     if($('gpuSize'))$('gpuSize').onchange()
     resetApproval();render()
   }
 }
 if(kind==='gpu'&&!conf.buyer){
   const hint=()=>{
     const w=+$('gpuSize').value,t=$('gpuMinutes')?+$('gpuMinutes').value:seconds
     setText('modeHint',gpuModeHint())
     setText('gpuHint','Память '+lengthText(t/10)+' · Вычисления '+lengthText(t/5)+(flow99Plan()?'':' · Отдых 1 мин')+' · DirectX 11 '+lengthText(t/2)+(flow99Plan()?'':' · OpenGL 10 мин')+' · Горячая память '+lengthText(t/10)+' · Скорость '+lengthText(t/10)+'. '+(w>=2560?'Больше расход памяти. Если её мало, выберите Full HD.':'Разрешение монитора не изменится.'))
     resetApproval()
   }

   if($('gpuMinutes'))$('gpuMinutes').onchange=hint
   $('gpuSize').onchange=hint;hint()
 }
 for(const box of $('content').querySelectorAll('input[type=checkbox]'))box.onchange=refresh
 refresh()
}
function start(boardReview=null) {
 const graphicsKey=canChooseGpu()?chosenCard()?.key:null
 if(canChooseGpu()&&!ProUI.ready())return ProUI.details()
 readingCache.clear();lastPointAt=0
 if(kind==='gpu'&&!demo)FlowHUD.begin($('dxLive'),seconds,plansOpenGL()?graphicsExtra:0)
 const archive=conf.history&&level&&$('saveHistory')?.checked
 write=!demo&&!level&&kind==='ssd'&&!extended()&&!!$('allowWrite')?.checked
 componentClock.stop();clockSec=0;gpuStats={};state='running';samples=[];result=null;idx=0;render()
 if(!demo){
   const plan=level?{kind,seconds,level}:{kind,seconds,write}
   if(kind==='gpu'){plan.renderWidth=renderWidth;plan.gpuMode=gpuMode}
   if(extended())plan.extended=true
   send('start',{plan,consent:true,share:!!conf.online,...(graphicsKey?{graphicsKey}:{}),...(kind==='mb'&&boardReview?{boardReview}:{}),...(archive?{archive:true}:{}),...(sequential()?{extendedConsent:true}:{})})
   return
 }
 const names={gpu:'NVIDIA GeForce RTX 4070',cpu:'AMD Ryzen 7 7700',ram:'ОЗУ · 32 ГиБ',ssd:'NVMe SSD · 1 ТБ',hdd:'HDD · 2 ТБ',mb:'Системная плата B650'}
 const chosen=previewModel
 const example=chosen||models.find(x=>x.kind===kind)
 receive({type:'identified',model:example?.name||names[kind],facts:{'Режим':'Пример интерфейса'}})
 if(example)visuals(null,example)
 let i=0
 demoTimer=setInterval(()=>{
    i++
    const p=i/60, sec=Math.floor(p*seconds)
    const phase=({gpu:p<.1?'vram':p<.3?'stress':p<.8?'render':p<.9?'warmVram':'bench',cpu:p<.2?'ramp':p<.8?'stress':'bench',ram:'verify',ssd:p<.2?'smart':sequential()?'extended':'read',hdd:p<.2?'smart':sequential()?'extended':'read',mb:'pnp'})[kind]
    const sample={sec,phase,temp:Math.round(34+(kind==='gpu'||kind==='cpu'?34:8)*(1-Math.exp(-p*4))+Math.sin(i)),load:Math.round(33+Math.min(p*160,49)+Math.sin(i)*6),mhz:2190+i%5*60,watts:Math.round(109+p*64+13*Math.cos(i)),rpm:1250+i*5,memoryC:43,rate:380}
    if(phase==='render')sample.rate=28+i%4
    const counters={gpuUsedMiB:2460+i,gpuTotalMiB:12288,fan0Pct:41,fan1Pct:42,fan1Rpm:1350,gpuLimitW:285}
    if(kind==='gpu'){
      sample.hotspot=sample.temp+9;sample.memoryMhz=1313
      if(i>=30)Object.assign(counters,{sceneFps:58+i%3,sceneAvg:59,sceneMin:57,sceneMax:60,sceneMs:1000/(58+i%3),sceneFrames:Math.min(i-29,15)*884,dxFrames:Math.min(i-29,15)*442,sceneElapsed:Math.min(i-29,15)*15})
    }
    receive({type:'sample',sample,counters})
    if(i===60) {clearInterval(demoTimer);receive({type:'done',report:{...device,plan:{kind,seconds},state:'completed',reason:'Пример интерфейса. Оборудование не проверялось.',samples,results:{},missing:[]}})}
 },350)
}
function metricLabel(k){
 if(kind==='gpu'&&ringTest(singleTest)){
   if(k==='renderSec')return 'Этап '+renderApi()+', с'
   if(k==='dxFullQueue')return 'Постоянная подача команд GPU'
   if(k==='dxIndependentMonitor')return 'Независимый опрос датчиков'
   if(labels[k])return labels[k].replaceAll('DirectX 11',renderApi())
 }
 if(k.startsWith('mb')&&BoardView.label(k))return BoardView.label(k)
 if(k.endsWith('Delta'))return 'Изменение за тест · '+(labels[k.slice(0,-5)]||k.slice(0,-5))
 const area=/^area(\d+)(Ops|MaxMs)$/.exec(k)
 if(area)return 'Область '+(+area[1]+1)+' · '+(area[2]==='Ops'?'операций':'максимум, мс')
 if(/^minute\d+$/.test(k))return 'Минута '+k.substring(6)+' · максимум, °C'
 if(k==='earlyRate'||k==='lateRate')return (k==='earlyRate'?'Медиана в первую минуту нагрузки':'Медиана в последнюю минуту нагрузки')+(kind==='gpu'?', GFLOP/s':', МиБ/с')
 return labels[k]||k
}
const ramLimits=['Без ограничений','Запас ОЗУ для Windows','Запас выделения Windows','Нет температуры CPU','Не удалось выделить весь объём','Лимит времени','Windows сообщает о нехватке памяти']
function reading(k,v){
 if(k.startsWith('mb')&&BoardView.value(k,v)!=null)return esc(BoardView.value(k,v))
 if(k==='ataKingstonE7')return v===1?'Подтверждён профилем':'Недоступен'
 if(k==='smartSource')return ({1:'ATA SMART',2:'NVMe · драйвер',3:'NVMe · журнал 02h'})[v]||'Нет данных'
 if(k==='smartBinding')return v===2?'Сверен серийный номер':v===1?'Сверен дескриптор':'Не подтверждена'
 if(k==='windowsPredictFailure')return v===0?'Нет предупреждения':'Есть предупреждение'
 if(['ramPressure','cpuCoreAvailable','cpuCoreComplete','cpuCacheLimited'].includes(k))return v===1?'Да':v===0?'Нет':'Нет данных'
 if(k==='ramLimit')return ramLimits[v]||'Нет данных'
 if(k==='ramStage')return RamView.stages[v]||'Нет данных'
 if(k==='ramEccMode')return RamView.ecc(v)
 if(k==='ramRetentionDone'||k==='ramControllerDone')return v===1?'Завершена':'Не завершена'
 if(k==='cpuCacheLevel')return v>=1&&v<=3?'L'+v:'Заданный размер'
 if(['cpuSse2Checks','cpuAvxChecks','cpuAvx2Checks','cpuAvx512Checks','cpuFpuChecks'].includes(k)&&v===0)return 'Пропущено'
 if(['dxFlow99','gpuProtectionStop','gpuPowerLost'].includes(k))return v===1?'Да':'Нет'
 if(k==='extendedComplete'&&v!=null)return v===1?'Да':'Нет'
 if(k==='dxHresult'&&Number.isInteger(v))return '0x'+(v>>>0).toString(16).toUpperCase().padStart(8,'0')
 if(k==='readCoveragePct'&&Number.isFinite(v))return v.toLocaleString('ru-RU',{maximumFractionDigits:6})
 if(k.endsWith('Sec')&&v>0&&v<.01)return '&lt; 0,01'
 return display(v)
}
function rows(obj){return '<dl>'+Object.entries(obj).map(([k,v])=>'<div><dt>'+esc(metricLabel(k))+'</dt><dd>'+reading(k,v)+'</dd></div>').join('')+'</dl>'}
function readings(){
 if(!samples.length)return '<p>Здесь появятся показания, которые вернёт устройство.</p>'
 let out={}
 const visible={gpu:['temp','hotspot','memoryC','load','mhz','memoryMhz','watts','rpm'],cpu:['temp','load','mhz','watts','rate'],ram:['temp','memoryC','rate'],ssd:['temp','rate'],hdd:['temp','rate'],mb:[]}
 for(const k of visible[kind]){
   const [label,unit]=keys[k],nums=samples.map(s=>s[k]).filter(Number.isFinite)
   out[(kind==='ram'&&k==='temp'?'Температура CPU':label)+', '+unit]=nums.length?Math.max(...nums):null
 }
 if(kind==='gpu'){
   for(const [name,phases] of [['OpenCL, GFLOP/s',['stress','bench']],[renderApi()+', пар/с',['render']]]){
     const rates=samples.filter(s=>phases.includes(s.phase)).map(s=>s.rate).filter(Number.isFinite)
     out[name]=rates.length?Math.max(...rates):null
   }
 }
 return rows(out)
}
$('more').onclick=()=>modal('Показатели и характеристики','<p>Максимумы по полученным замерам. Прочерк означает отсутствие данных.</p>'+readings()+rows(device.facts||{}))
// A completed stage requires its own observations. Later progress cannot fill gaps.
function stageEvidence(r){
 const x=r.results||{},facts=r.facts||{},complete=r.state==='completed'||flow99Finished(r)
 const stages=[]
 const fields=(source,keys)=>Object.fromEntries(keys.split(' ').filter(k=>Object.hasOwn(source,k)).map(k=>[k,source[k]]))
 const hasPhase=k=>x[k+'Sec']>0||samples.some(s=>s.phase===k)
 function stage(name,keys,ok,fault=false,summary='',note='',extra={}){
    const data={...extra,...fields(x,keys)}
    stages.push({name,data,summary,note,ok:!!ok&&!fault,fault,partial:Object.keys(data).length>0})
 }
 const model=r.model?{'Модель':r.model}:{}
 if(kind==='gpu'){
   stage('Определение и проба OpenCL','gpuPreflightErrors gpuComputeUnits gpuPcieMaxGen gpuPcieMaxWidth gpuPciePeakGen gpuPciePeakWidth gpuMemoryBusBits gpuVramPeakUsedMiB availableRamMiB availableCommitMiB',r.model&&x.gpuPreflightErrors===0,x.gpuPreflightErrors>0,'','Пробное вычисление сверяется с эталоном до основной нагрузки.',model)
   const coverage=x.vramBufferMiB===x.vramCheckedMiB&&x.vramCheckedMiB>0&&
     (x.gpuShared===1?x.vramCheckedMiB>=128&&x.vramCheckedMiB<=256&&x.vramTotalMiB==null:
      x.gpuShared===0&&x.vramCheckedMiB<=x.vramTotalMiB&&2*x.vramCheckedMiB>=x.vramTotalMiB)
   const vram=warm=>{
     const key=warm?'vramWarmRounds':'vramInitialRounds'
     const rounds=x[key]
     const issue=warm?'vramWarmErrors':'vramInitialErrors'
     const split=Number.isFinite(x.vramInitialErrors)||Number.isFinite(x.vramWarmErrors)
     const failure=split?x[issue]>0:x.vramErrors>0&&(warm?hasPhase('warmVram')||hasPhase('bench'):!hasPhase('warmVram')&&!hasPhase('bench'))
     const timing=warm?'warmVramSec':'vramSec'
     const data=rounds!=null||x[timing]>0||failure?' vramTotalMiB vramRequiredMiB vramPlannedMiB vramProbeMiB vramBufferMiB vramCheckedMiB vramCoveragePct vramSegments vramPatterns vramHostWords vramRetentionRounds vramAddressRounds vramWalkingRounds vramHostCoverageKiB vramErrors':''
     stage(warm?'VRAM после прогрева':'VRAM до прогрева',key+' '+timing+' '+issue+data,
       rounds>=12&&(!x.gpuProof||coverage)&&x.vramPatterns===12&&x.vramHostWords>0&&x.vramErrors!=null,failure,
       rounds==null?'':counted(rounds,'проход','прохода','проходов'),
       'Минимум 12 шаблонов в выделенном буфере. '+(x.gpuShared===1?'Видеокарта использует ОЗУ. Для проверки выделяется отдельный буфер, процент физической видеопамяти неприменим.':'Память, занятую системой, проверить нельзя.'))
   }
   vram(false)
   stage('Вычисления OpenCL','stressSec computeErrors integerRuns integerErrors stressLoad stressMhz stressWatts',
     x.integerRuns>0&&x.integerErrors===0&&x.computeErrors===0&&(complete||hasPhase('gpuWarmup')||hasPhase('render')),
     x.computeErrors>0||x.integerErrors>0,'','Сверяются операции FP32 и целые числа. Счётчики вычислений включают бенчмарк.')
   const minimum=Math.ceil(Math.min(60,(r.plan?.seconds??seconds)/8))
   const planSec=(r.plan?.seconds??seconds)/2
   const sustained=x.dualApi?x.renderSec>=600&&x.dxHighSec>=Math.floor(x.renderSec)*.8&&x.dxObservedSec>=x.renderSec*.9-.01&&x.dxLongestHighSec>=60:x.dxFlow99===1?flow99Measured(x,planSec)&&x.dx99LongestSec===planSec&&x.sceneFrames===2*x.dxFrames:
     !x.gpuProof||x.dxObservedSec>=planSec*.9&&x.dxObservedSec<=planSec+2&&
     x.dxProfileSec>=planSec*.8&&x.dxProfileSec<=x.dxObservedSec&&x.dxProfileLongestSec>=60&&
     x.dxProfileLongestSec<=x.dxProfileSec&&x.sceneFrames===2*x.dxFrames
   stage(x.dxFlowVersion===1?'Стресс-тест DirectX 11 · ByteBridge Flow 1':'Стресс-тест DirectX 11','dxCoreSpreadC dxSensorRetries dxSensorAligned dxReviewReadSec dxFlowVersion dxCalLoad dxCalReady dxCalPairs dxCalBatch dxCalIterations dxCalLatencyMs dxWarmupSec dxWarmupReady dxWarmupDraws renderSec dxProfileSec dxProfileLongestSec dxQueueDepth dxOverlapPairs dxParallelBatches dxLoad dxLoadPeak dxObservedSec dxHighSec dxLongestHighSec dxTargetSec dxCoolingSec dxWatchSamples dxRiseCuts dxHeatHolds dxReserveSamples dxSensorGapSamples dxLimitedSamples dxPendingSec dxPauseEvents dxDutyAvg dxSleepSec dxMapWaitSec dxCpuCheckSec dxStressDraws dxCoolingSamples dxMaxIterations gpuMemoryBusyPeakPct gpuCorePeakMv sceneFrames sceneAvg sceneMin sceneMax sceneMs dxActiveSec dxFrames dxPixels dxErrors dxFps dxHresult'+(x.dxFrames!=null?' dxWidth dxHeight':''),
     sustained&&x.dxFrames>=minimum&&x.dxPixels===x.dxFrames*(x.dxWidth??640)*(x.dxHeight??360)&&x.dxErrors===0&&x.dxActiveSec>0&&(complete||hasPhase('warmVram')),
     x.dxErrors>0||x.dxHresult!=null,x.dxFrames==null?'':counted(x.dxFrames,'пара','пары','пар'),
     (x.dualApi?'Для каждого движка нужна загрузка от 90% не менее 80% времени, включая минуту подряд. ':x.dxFlow99===1?'Цель — удерживать 99–100% все 10 минут по данным датчика. ':x.gpuProof?'Нужны замеры за 90% этапа и загрузка от '+[0,40,70,90][x.dxMode]+'% не менее 80% времени, включая минуту подряд. ':'')+(x.dxContinuous===1?'Дополнительные отрисовки создают нагрузку и не входят в FPS. ':'')+'Два кадра одной сцены сравниваются попиксельно. Минимум '+minimum+' пар. Скорость включает сверку. Во время чтения кадров, сравнения на процессоре и пауз для охлаждения загрузка GPU может снижаться. Повторяемый дефект в обоих кадрах может остаться незамеченным.',
     facts['Direct3D · первое расхождение']?{'Первое расхождение':facts['Direct3D · первое расхождение']}:{})
   if(x.dualApi===1)stage('Стресс-тест OpenGL','glCoreSpreadC glSensorRetries glSensorAligned glReviewReadSec glPairMismatch glRuleMismatch glWarmupSec glSec glLoad glLoadPeak glObservedSec glHighSec glLongestHighSec gl99Sec glPeakC glMeanC glFrames glFps glErrors',
      x.glVerified===1&&x.glObservedSec>=540&&x.glHighSec>=480&&x.glLongestHighSec>=60&&x.glErrors===0,x.glErrors>0,
      x.glFrames==null?'':counted(x.glFrames,'пара','пары','пар'),'Отдельный замер после DirectX 11. Нужна нагрузка от 90% минимум 8 из 10 минут, включая минуту подряд.')
   vram(true)
   stage('Бенчмарк OpenCL','clBenchActiveSec checkedGflops',x.checkedGflops>0,false,
     x.checkedGflops==null?'':display(x.checkedGflops)+' GFLOP/s','Скорость собственных вычислений ByteBridge. Не эквивалентна баллам 3DMark.')
   const measured=x.gfxVersion===1&&x.gfxIterations===96&&x.gfxSec>=30&&x.gfxSec<=33&&
     x.gfxPairs>=30&&x.gfxErrors===0&&x.gfxFps>0
   if(x.gpuProof)stage('Графический бенчмарк DX11','gfxVersion dxWidth dxHeight gfxIterations gfxSec gfxPairs gfxFps gfxErrors gfxRuleMismatch gfxPairMismatch',
     measured,x.gfxErrors>0,
     measured?display(x.gfxFps)+' FPS':'',
     'ByteBridge DX11 v1 · вращающийся тор · 96 итераций · 30 с. Два кадра на каждую сверенную пару, делённые на время со сверкой и паузами. В играх FPS будет другим.')
   return stages
 }
 stage(profiles[kind][3][0],'',!!r.model,false,'','',model)
 if(kind==='cpu'){
   stage('Плавный прогрев','rampSec workers idleC stopC',hasPhase('ramp')&&hasPhase('stress'))
   stage(x.cpuFpuChecks!=null?'Сверка CPU · FPU и векторные инструкции':x.cpuFp64Checks!=null?'FP32, FP64 и целые числа':'FP32 и целые числа','stressSec cpuPeakWorkers cpuCoreAvailable cpuCoreComplete cpuLogicalTotal cpuLogicalTested cpuLogicalSkipped cpuPhysicalTotal cpuPhysicalTested cpuCoreSec cpuCoreBatches cpuCoreErrors cpuCacheL1KiB cpuCacheL1Checks cpuCacheL2KiB cpuCacheL2Checks cpuCacheL3KiB cpuCacheL3Checks cpuLowBatches cpuHighBatches cpuMixedMiB cpuMixedChecks cpuFpuChecks cpuSse2Checks cpuAvxChecks cpuAvx2Checks cpuAvx512Checks cpuVectorErrors cpuFp64Checks cpuFp64Errors cpuFaultWorker cpuFaultElement cpuFloatChecks cpuFloatErrors cpuIntegerChecks cpuIntegerErrors stressLoad stressMhz stressWatts',
     (x.cpuFp64Checks==null||(x.cpuFp64Checks>0&&x.cpuFp64Errors===0))&&!x.cpuVectorErrors&&!x.cpuCoreErrors&&x.cpuFloatChecks>0&&x.cpuFloatErrors===0&&x.cpuIntegerChecks>0&&x.cpuIntegerErrors===0&&hasPhase('bench'),
     x.cpuCoreErrors>0||x.cpuVectorErrors>0||x.cpuFp64Errors>0||x.cpuFloatErrors>0||x.cpuIntegerErrors>0,'','Счётчики сверок включают все этапы нагрузки.'+(x.cpuCoreAvailable!=null&&!CpuView.complete(x)?' Отдельно проверить все ядра не удалось.':''))
   stage('Бенчмарк SHA-256','benchSec sha256MiBs shaErrors',x.sha256MiBs>0&&x.shaErrors===0,x.shaErrors>0)
 }else if(kind==='ram'){
   stage('Запись и сверка ОЗУ','ramThreadLimit ramWorkers ramControllerDone ramControllerMiB ramHoldTargetSec ramHoldSec ramRetentionDone ramRetentionMiB ramEccMode ramWheaCorrected ramWheaUncorrected ramRequestedPercent ramTargetMiB ramPlannedMiB bufferMiB ramFilledMiB ramFirstReadMiB ramCheckedMiB ramCoveragePct ramLimit ramReserveMiB ramReservePeakMiB ramLegacyMiB ramPressure ramCompletedPatterns ramPatterns ramMinMiB commitMinMiB ramVerifiedMiB ramInversions ramRestoredMiB ramFaultOffset ramFaultBits ramFaultPattern ramErrors fillSec verifySec availableRamMiB availableCommitMiB',
     complete&&!RamView.incomplete(x)&&r.passes>=12&&x.ramErrors===0&&x.ramVerifiedMiB>0&&(!x.ramProof||x.ramCompletedPatterns===12&&x.ramCheckedMiB>0&&x.ramCheckedMiB===x.bufferMiB),
     x.ramErrors>0,x.ramProof?display(x.ramCheckedMiB||0)+' МиБ сверено':x.bufferMiB?display(x.bufferMiB)+' МиБ':'',
     'Буфер показывает размер выборки за проход. Повторные сверки тех же адресов входят только в суммарный объём.',
     r.passes?{'Полных проходов':r.passes}:{})
 }else if(kind==='mb'){
   stage('BIOS и процессор','',facts.BIOS&&facts['Установленный процессор'],false,'','',
     Object.fromEntries(Object.entries(facts).filter(([k])=>['BIOS','Установленный процессор'].includes(k))))
   const errors=Object.keys(x).filter(k=>k.endsWith('ошибки PnP'))
   stage(level?'Наблюдение за PnP':'Слоты и контроллеры','pnpGroupErrors boardObservationSec boardPnpScans boardPnpDevices boardPnpAdded boardPnpRemoved boardPnpErrors boardPnpEvents',
     x.pnpGroupErrors===0&&(!level||complete&&x.boardPnpScans>=2&&(x.mbPnpBlocking??x.boardPnpErrors)===0),
     errors.some(k=>x[k]>0)||x.pnpGroupErrors>0||(x.mbPnpBlocking??x.boardPnpErrors)>0,x.boardPnpScans==null?'':counted(x.boardPnpScans,'опрос','опроса','опросов'),
     'Windows показывает обнаруженные устройства и проблемы PnP. Порты и слоты требуют отдельной проверки.',
     {...Object.fromEntries(Object.entries(facts).filter(([k])=>k.includes('PnP')||k.includes('SMBIOS')||k.endsWith('· устройств'))),...Object.fromEntries(errors.map(k=>[k,x[k]]))})
 }else if(disk()){
   const bad=facts.SMART==='Caution'||['criticalWarning','mediaErrors','pending','reallocated','uncorrectable','sataCrcRawDelta','windowsPredictFailure'].some(k=>x[k]>0)||
     x.percentageUsed>=100||x.ataLifeRemainingPct===0||x.availableSpare<x.spareThreshold
   stage('SMART','smartSamples smartBinding smartSource diskStartC diskPeakC diskEndC windowsPredictFailure sataCrcRaw sataCrcRawDelta nvmeWarningMinutes nvmeCriticalMinutes powerOnHours powerCycles percentageUsed ataLifeRemainingPct ataKingstonE7 hostReadsGiB hostWritesGiB criticalWarning mediaErrors availableSpare spareThreshold unsafeShutdowns pending reallocated uncorrectable readErrorRateRaw',
     x.smartSamples>0&&(complete||hasPhase('read')||hasPhase('write')||hasPhase('extended')),bad,'',
     'Набор SMART зависит от контроллера и прошивки.',facts.SMART?{SMART:facts.SMART}:{})
   if(write)stage('Запись и сверка файла','writtenMiB writeMiBs fileReadMiBs fileCheckedMiB fileErrors',x.writtenMiB===64&&x.fileReadMiBs>0,
     r.errors>0&&x.fileReadMiBs==null,'','Скорость повторного чтения файла может зависеть от кэша Windows.')
   const seq=sequential()
   stage(seq?'Последовательное чтение':'Выборочное чтение',
     (seq?'extendedComplete extendedMiB extendedReadMiBs':'sampleMiB sampleReadMiBs')+' readCoveragePct readUniqueMiB readSec readWallMiBs readOps readIOPS readMeanMs readP50Ms readP95Ms readP99Ms readP999Ms readWorstOffset readMaxMs slowReads readErrors readFailureOffset disk4kOps disk4kSec disk4kIOPS disk4kP99Ms disk4kMaxMs disk4kErrors',
     complete&&x.readErrors===0&&!x.disk4kErrors&&(seq?x.extendedComplete===1:x.sampleMiB>0),
     x.readErrors>0||x.disk4kErrors>0||x.readFailureOffset!=null,x.readCoveragePct==null?'':reading('readCoveragePct',x.readCoveragePct)+' %',
     'Указана доля доступных логических адресов диска. Долгое чтение само по себе не доказывает неисправность.'+
       (seq&&x.extendedComplete===0?' Остальная часть диска не проверена.':''))
 }
 return stages
}
function helpLink(entry){
 return 'Что делать дальше, смотрите в <a class="recovery-link" data-recovery="'+entry.id+'" href="#bb-help-'+entry.id+'" aria-label="Инструкции · '+esc(entry.title)+'">инструкции</a>.'
}
document.addEventListener('click',e=>{
 const a=e.target.closest('a[data-recovery]')
 if(a)BBRecovery.open(e,a.dataset.recovery)
})
function disclosure(title,body,detail='',tone='',open=false){
 return '<details '+(open?'open ':'')+'class="'+tone+'"><summary><span>'+esc(title)+'</span><small>'+detail+'</small></summary>'+body+'</details>'
}
function diskOverview(r){
 const x=r.results||{}
 const status=r.facts?.SMART==='Good'?'Без предупреждений':r.facts?.SMART==='Caution'?'Есть предупреждение':'Нет подтверждения'
 let html='<div class="diskSummary"><strong>SMART · '+status+'</strong>'
 if(Number.isFinite(x.diskStartC)&&Number.isFinite(x.diskEndC))html+='<p>Температура '+display(x.diskStartC)+' → '+display(x.diskEndC)+' °C. Максимум '+display(x.diskPeakC)+' °C.</p>'
 if(x.disk4kOps>0)html+='<p>4 КиБ · '+display(x.disk4kOps)+' запросов · '+display(x.disk4kIOPS)+' операций/с'+(Number.isFinite(x.disk4kP99Ms)?' · p99 '+display(x.disk4kP99Ms)+' мс':'')+'.</p>'
 if(x.readAreas>0){
   html+='<p><b>Покрытие '+reading('readCoveragePct',x.readCoveragePct)+'%</b> · '+display(x.readUniqueMiB)+' МиБ без повторов. '+(x.disk4kOps?'Дополнительные запросы 4 КиБ в покрытие не входят.':'')+'</p>'
   const detail=[]
   html+='<div class="readAreas" role="group" aria-label="Задержки чтения по областям">'
   for(let z=0;z<16;z++){
     const n=x['area'+z+'Ops'],ms=x['area'+z+'MaxMs']
     const desc=(z+1)+' · '+(n?display(n)+' запросов, максимум '+display(ms)+' мс':'нет измерений')
     html+='<span tabindex="0" data-lag="'+(!n?'blank':ms>=250?'slow':ms>=50?'delay':'quick')+'" title="'+esc(desc)+'" aria-label="'+esc(desc)+'">'+(z+1)+'</span>'
     detail.push('<li>'+esc(desc)+'</li>')
   }
   html+='</div><small>Пиковый отклик в каждой из 16 областей. Синий — до 50 мс, жёлтый — от 50 мс, оранжевый — от 250 мс, серый — нет данных. Задержка может быть вызвана нагрузкой Windows.</small>'+
    '<details><summary>Посмотреть время по областям</summary><ul>'+detail.join('')+'</ul></details>'
 }
 return html+'</div>'
}
function evidence(r){
 const x=r.results||{},complete=r.state==='completed'

 if(r.plan?.localGpu||r.plan?.localTask){
   const fields={integer:['workers','cpuIntegerChecks','cpuFocusedErrors'],fpu:['workers','cpuFloatChecks','cpuFp64Checks','cpuFocusedErrors'],cache:['workers','cpuCacheLevel','cpuCacheDetectedKiB','cpuCacheLimited','cacheKiBPerWorker','cpuCacheL1Checks','cpuCacheL2Checks','cpuCacheL3Checks','cpuBufferSweeps','cpuBufferCheckedMiB','cpuFocusedErrors'],memory:['workers','cpuMixedMiB','cpuMixedChecks','ramRequestedMiB','bufferMiB','cpuBufferSweeps','cpuBufferCheckedMiB','cpuIntegerChecks','cpuFocusedErrors'],random:['readBlockKiB','readOps','readIOPS','readMeanMs','readP95Ms','readErrors'],cpu:['workers','cpuIntegerChecks','cpuFloatChecks','cpuFp64Checks','cpuFpuChecks','cpuSse2Checks','cpuAvxChecks','cpuAvx2Checks','cpuAvx512Checks','cpuVectorErrors'],
    cores:['cpuLogicalTested','cpuLogicalTotal','cpuLogicalSkipped','cpuPhysicalTested','cpuPhysicalTotal','cpuCoreSec','cpuCoreBatches','cpuCoreErrors'],
    variable:['cpuPeakWorkers','cpuLowBatches','cpuHighBatches','cpuIntegerChecks','cpuFp64Checks','cpuFocusedErrors'],
    maximum:['cpuPeakWorkers','cpuHighBatches','cpuIntegerChecks','cpuFp64Checks','cpuFocusedErrors'],
    benchmark:['sha256MiBs'],ram:['ramWorkers','ramTargetMiB','bufferMiB','ramCheckedMiB','ramCoveragePct','ramCompletedPatterns','ramControllerDone','ramRetentionDone','ramErrors'],board:['pnpGroupErrors'],observe:['boardPnpScans','boardPnpAdded','boardPnpRemoved','boardPnpErrors','wheaEvents','boardPnpEvents'],smart:['smartSamples','percentageUsed','mediaErrors','pending','reallocated','uncorrectable'],sample:['sampleMiB','sampleReadMiBs','readMeanMs','readErrors'],sequential:['extendedMiB','extendedReadMiBs','readCoveragePct','readErrors']}
   const primary=Object.fromEntries((fields[r.plan.cpuWork||r.plan.localTask]||[]).filter(k=>Number.isFinite(x[k])).map(k=>[k,x[k]]))
   if(r.plan.localTask==='ram')primary['Выбранные шаблоны']=({4:'Псевдослучайные данные',6:'Бегущий бит',8:'Адрес'})[r.plan.ramPattern]||'Все 12'
   if(disk()){
     if(r.facts?.SMART)primary.SMART=r.facts.SMART
     for(const k of ['smartSource','smartBinding','powerOnHours','powerCycles','ataLifeRemainingPct','ataKingstonE7','hostReadsGiB','hostWritesGiB','mediaErrors','sataCrcRawDelta','readUniqueMiB','readCoveragePct','readIOPS','readP95Ms','readP99Ms','readP999Ms','readMaxMs','slowReads','readWallMiBs','disk4kIOPS','disk4kP99Ms','fileCheckedMiB','writeMiBs','fileReadMiBs','fileErrors','readErrors'])
       if(Number.isFinite(x[k]))primary[k]=x[k]
   }
   if(r.plan.localTask==='board')Object.assign(primary,Object.fromEntries(['BIOS','Опрошено устройств PnP','Установлено модулей'].filter(k=>r.facts?.[k]!=null).map(k=>[k,r.facts[k]])))
   if(r.plan.localTask==='cpu'&&r.plan.cpuWork!=='benchmark'&&Number.isFinite(x.activeSec)){
     primary.activeSec=x.activeSec
     if(Number.isFinite(r.elapsed)&&r.elapsed>0)primary['Доля активного времени, %']=Math.round(1000*x.activeSec/r.elapsed)/10
     if(Number.isFinite(x.stressLoad))primary['Загрузка на основном этапе, %']=x.stressLoad
   }
   if(focused.includes(r.plan.cpuWork))primary['Данные']=r.plan.steady?'Повтор одного набора':'Переменные'
   else if(!r.plan.cpuWork&&r.plan.localTask==='cpu')primary['Профиль']=CpuView.profile(r.plan.cpuProfile)
   const partial=['sequential','surface'].includes(r.plan.localTask)&&x.extendedComplete===0?'<p>Прочитана часть накопителя. Полное чтение не подтверждено.</p>':''
   const missing=r.missing?.filter(v=>v!=='Полный цикл выбранного профиля')||[]
   return partial+(Object.keys(primary).length?rows(primary):'')+
     disclosure('Показания и параметры',rows({...x,...r.facts}))+
     (missing.length?disclosure('Ограничения','<ul>'+missing.map(t=>'<li>'+esc(labels[t]||t)+'</li>').join('')+'</ul>',String(missing.length),'missing'):'')
 }
 if(r.plan?.dxProbe)return '<h3>Подробности</h3>'+disclosure('Измерения DirectX',rows({...x,...r.facts}), '', '',true)
 const stages=stageEvidence(r).map(stage=>{
   const label=stage.fault?'Ошибка':stage.ok?'Готово':stage.partial?'Частично':'Нет данных'
   const detail=(stage.summary&&!stage.fault?stage.summary+' · ':'')+label
   return disclosure(stage.name,(stage.note?'<p>'+esc(stage.note)+'</p>':'')+(stage.partial?rows(stage.data):'<p>Измерения этого этапа не получены.</p>'),
     detail,stage.fault?'failed':stage.ok?'measured':'',stage.fault)
 }).join('')
 let sensors=''
 if(kind==='mb'){
   const board=Object.fromEntries(Object.entries(r.facts||{}).filter(([k])=>k==='Датчики платы'||k.startsWith('Датчики платы · ')))
   if(Object.keys(board).length)sensors=disclosure('Датчики платы',rows(board),'Снимок','',true)
 }else{
   const fields=['idleC','meanC','tempSamples','stopC','hotspotStopC','vramStopC','marginC','minTjMarginC','sensorLosses','throttleReads','thermalFlags','powerFlags','slowdownFlags','clockChangePct','earlyRate','lateRate','rateChangePct']
   if(kind==='gpu')fields.push(...gpuNotices.fields,'gpuProtectionStop')
   const measured=Object.fromEntries(fields.filter(k=>x[k]!=null).map(k=>[k,x[k]]))
   const source=Object.fromEntries(Object.entries(r.facts||{}).filter(([k])=>['Датчик температуры','Контроль троттлинга','Термозащита GPU'].includes(k)))
   const gpu=kind==='gpu'?gpuNotices.result(r):null
   const flagged=x.sensorLosses>0||x.thermalFlags>0||x.slowdownFlags>0||gpu?.messages.length>0
   const stopped=gpu?gpu.protection:flagged
   const drift=['cpu','gpu'].includes(kind)?'<p>Скорость и частота сравниваются в первую и последнюю минуты вычислительной нагрузки. Снижение частоты само по себе не доказывает троттлинг.</p>':''
   sensors=disclosure('Датчики и ограничения нагрузки',rows({...source,...measured})+drift+'<b>Максимумы по замерам</b>'+readings(),
      stopped?'Остановка':flagged?'Предупреждения':x.powerFlags>0?'Лимит мощности':'',stopped?'failed':'',!!(flagged||stopped))
 }
 const events=Object.fromEntries(['wheaEvents','displayResets','diskEvents','boardPnpEvents'].filter(k=>x[k]!=null).map(k=>[k,x[k]]))
 const count=Object.values(events).reduce((a,b)=>a+b,0)
 const system=Object.keys(events).length?disclosure('Системные события Windows',rows(events)+'<p>События за время проверки на всём компьютере. Связь с выбранным устройством не установлена.</p>',display(count),count?'failed':'',!!count):''
 const missing=r.missing?.length?disclosure('Не проверено или недоступно','<ul>'+r.missing.map(t=>'<li>'+esc(labels[t]||t)+'</li>').join('')+'</ul>',String(r.missing.length),'missing',!complete):''
 return '<h3>Этапы проверки</h3>'+stages+'<h3>Подробности</h3>'+sensors+system+missing+
   disclosure('Характеристики и идентификация',rows({...r.facts,...(r.deviceId?{'Device ID':r.deviceId}:{})}))+
   disclosure('Все измерения',rows({'Выполнено, с':r.elapsed,'Ошибки сверки':r.passes||r.errors?r.errors:null,'Проходов':r.passes,...Object.fromEntries(Object.entries(x).filter(([k])=>! /^(fpsBin|dxMin|mhzBin|tBin)\d+$/.test(k)))}))
}
function dxEvidence(r){
 const x=r.results||{},f=r.facts||{}
 if(!x.dxErrors)return ''
 const details=['Direct3D · первое расхождение','DX · ожидание','DX · кадр A','DX · кадр B','DX · сохранение']
 return '<div class="notice"><b>Расхождение само по себе не доказывает поломку видеокарты.</b>'+
   (x.dxPairMismatch!=null?'<p>Различий между кадрами — '+esc(x.dxPairMismatch)+'. Точек с нарушением правил — '+esc(x.dxRuleMismatch)+'. Одна точка может попасть в оба счётчика.</p>':'')+
   details.filter(k=>f[k]).map(k=>'<p><b>'+esc(k.replace(/^(DX|Direct3D) · /,''))+'</b> '+esc(f[k])+'</p>').join('')+
   (f['DX · снимки']?'<button class="link" id="dxOpen">Открыть кадры</button><p>A и B — исходные кадры. В point.bmp отмечена первая проблемная точка. Снимки хранятся только на компьютере.</p>':'')+'</div>'
}
let comparisonCard=null
function bbPassportView(h,data){
 if(!data)return null
 const el=(c,...children)=>h("div",{className:"bc-"+c},...children)
 const head=()=>el("head",el("left","Продавец"),el("mid","Сверка"),el("right","Покупатель"))
 const pair=([label,left,mid,right],i)=>h("div",{className:"bc-pair",key:i},
   el("label",label),el("row",el("left",left),el("mid",mid),el("right",right)))
 return el("card",
   el("brand","BYTEBRIDGE / СВЕРКА "+kind.toUpperCase()),
   el("logo",h("span",null,"HARDWARE"),h("span",null,"Passport")),
   el("status",data.status,el("health",data.health)),
   head(),...data.rows.map(pair),
   el("note",(kind==='gpu'?"FPS измерен в тестовой сцене DirectX 11 со сверкой кадров. В играх частота кадров будет другой. ":"")+"В центре показана разница относительно продавца. Показатели зависят от компьютера и условий проверки. Различия сами по себе не доказывают подмену."),
   ...(data.groups?.length?[h("details",{className:"bc-full"},
     h("summary",null,"Полное сравнение · "+data.groups.reduce((n,g)=>n+g[1].length,0)+" показателей"),
     el("note","Прочерк означает, что измерения нет. Если данные есть только в одном отчёте, сверить их нельзя."),
     ...data.groups.map(([name,rows])=>h("div",{className:"bc-group",key:name},el("title",name),head(),...rows.map(pair))))]:[]))
}
function cardHtml(){
 if(!comparisonCard||!conf.buyer||(comparisonCard.kind&&comparisonCard.kind!==kind))return ''
 const element=(tag,props,...children)=>{
   const node=document.createElement(tag)
   if(props?.className)node.className=props.className
   node.append(...children)
   return node
 }
 try{return bbPassportView(element,comparisonCard).outerHTML}catch{return ''}
}
function flow99Measured(x,d){
 const {dxObservedSec:seen,dx99Sec:total,dx99LongestSec:run}=x
 return [seen,total,run].every(Number.isFinite)&&seen>0&&seen<=d&&run>=0&&run<=total&&total<=seen
}
function flow99Evidence(x,d){
 const load=n=>Number.isFinite(n)&&n>=0&&n<=100?display(n)+'%':'—'
 const duration=flow99Measured(x,d)?
   'Загрузка 99–100% · суммарно '+time(x.dx99Sec)+' из '+time(d)+' · подряд до '+time(x.dx99LongestSec):
   'Нет достоверных данных о времени при 99–100%.'
 return '<p><b>DirectX 11 · цель 99–100%</b><br>Средняя загрузка '+load(x.dxLoad)+' · максимум '+load(x.dxLoadPeak)+'<br>'+duration+'</p>'+
   (Number.isFinite(x.dxRestC)?'<p>К концу 3D порог паузы — '+display(x.dxRestC)+' °C, возврат при '+display(x.dxRestC-6)+' °C. Пауз за тест — '+display(x.dxRestEvents||0)+'.</p>':'')+
   (x.dxCoolingSamples>0?'<p>В записи есть паузы подачи команд.</p>':'')+
   disclosure('Как измерена нагрузка','<p>Учитываем время между двумя замерами от 99%. Показания ниже цели и пропуски дольше двух секунд прерывают серию. Прогрев и время запроса полной нагрузки в результат не входят.</p>'+
    rows(Object.fromEntries(['dxWarmupSec','dxObservedSec','dx99Sec','dx99LongestSec','dx99RequestedSec','dxCoolingSec','gpuEmergencyC','dxRestC','dxTrackedSamples','dxRisingSamples','dxRestEvents','dxSpikeChecks','dxSpikeRecoveries','dxClockDropSamples','gpuCoreSpreadC'].filter(k=>Number.isFinite(x[k])).map(k=>[k,x[k]]))))
}
function gpuEvidence(r){
 const {plan:p,results:x}=r
 if(!p||p.kind!=='gpu'||p.dxProbe||!Number.isFinite(p.seconds)||p.seconds<=0)return ''
 const d=p.seconds/2,observed=x?.dxObservedSec,high=x?.dxHighSec,longest=x?.dxLongestHighSec
 if(x?.dxFlow99===1)return flow99Evidence(x,d)
 if(![observed,high,longest].every(Number.isFinite)||observed<=0||observed>d||high<0||high>observed||longest<0||longest>high)
    return '<p>Нет данных о длительности высокой нагрузки.</p>'
 const sustained=r.state==='completed'&&!gpuNotices.failed(x)&&observed>=d*.9&&high>=d*.8&&longest>=60
 const total=x.dx70Sec,run=x.dx70LongestSec
 const measured=[total,run].every(Number.isFinite)&&run>=longest&&run<=total&&total<=observed&&total+.001>=high+x.dxTargetSec
 const passed=measured&&r.state==='completed'&&!gpuNotices.failed(x)&&r.errors===0&&r.severity!=='critical'&&!x.thermalFlags&&!x.displayResets&&!x.wheaEvents&&observed>=d*.9&&total>=d*.8&&run>=60
 const adaptive=x.dxMode===2&&Number.isInteger(x.dxPulseCount)?'<p><b>Адаптивный стресс-тест · '+(!measured?'нет данных':passed?'подтверждён':'не подтверждён')+'</b>'+
    (measured?'<br>GPU ≥ 70% · суммарно '+time(total)+' из '+time(d)+' · непрерывно до '+time(run):'')+
    '</p>':''
 const success=adaptive&&passed
 const full='<p><b>Длительная нагрузка '+(sustained?'подтверждена':'не подтверждена')+'</b><br>GPU ≥ 90% · суммарно '+time(high)+' из '+time(d)+' · непрерывно до '+time(longest)+'</p>'
 const rule='<p>Для адаптивного теста нужны завершённая проверка без ошибок, замеры за 90% этапа DirectX и загрузка от 70% хотя бы 80% этапа, включая минуту подряд.</p>'
 const profile=!x.dualApi&&!adaptive&&x.dxMode<3&&Number.isFinite(x.dxProfileSec)&&Number.isFinite(x.dxProfileLongestSec)?
    '<p>GPU ≥ '+(x.dxMode===2?70:40)+'% · суммарно '+time(x.dxProfileSec)+' из '+time(d)+' · непрерывно до '+time(x.dxProfileLongestSec)+'</p>':''
 return profile+adaptive+(success?'':full)+
    disclosure('Как измерена нагрузка',(adaptive?rule:'')+rows(Object.fromEntries(['dxWarmupSec','dxObservedSec','dxHighSec','dxLongestHighSec','dx99Sec','dx99LongestSec','dxTargetSec','dxCoolingSec'].filter(k=>Number.isFinite(x[k])).map(k=>[k,x[k]])))+
    (success?'':'<p>Для подтверждения длительной нагрузки от 90% требуется завершить тест, получить показания за 90% времени DirectX и удерживать загрузку от 90% минимум 80% этапа, включая минуту подряд. Пропуски свыше двух секунд не учитываются.</p>'))
}
function directXLoadSummary(r){
 if(r.results?.dxFlow99===1)return ''
 const {dxLoad,dxMode,dxCoolingSamples}=r.results||{}
 if(r.plan?.dxProbe)return ''
 if(r.results?.dualApi===1){
   const v=r.results,load=n=>Number.isFinite(n)?display(n)+'%':'нет замеров'
   const metric=(api,mean,high,peak,errors)=>'<p><b>'+api+'</b> · в среднем '+load(mean)+
       (Number.isFinite(peak)?' · пик '+display(peak)+' °C':'')+
       '<br>GPU ≥ 90% · '+(Number.isFinite(high)?time(high):'нет замеров')+
       (Number.isFinite(errors)?' · ошибок '+display(errors):'')+'</p>'
   return metric('DirectX 11',v.dxRawLoad??v.dxLoad,v.dxHighSec,v.dxPeakC,v.dxErrors)+
     metric('OpenGL',v.glLoad,v.glHighSec,v.glPeakC,v.glErrors)
 }
 if(!Number.isInteger(dxMode)||!modeRanges[dxMode]||!Number.isFinite(dxLoad)||dxLoad<0||dxLoad>100)return ''
 if(r.results.dxFixedQueue===1)return '<p><b>Средняя загрузка GPU на этапе DirectX 11</b><br>'+display(dxLoad)+'%. Цель — 100%. Загрузка измерена по датчику.</p>'
 const legacy=dxMode===3&&r.results.dxAdaptive!==1
 const [low,high]=legacy?[90,95]:modeRanges[dxMode]
 const status=dxLoad<low?' · ниже цели':dxLoad>high?' · выше цели':''
 const pulses=r.results.dxPulseCount
 const extra=Number.isInteger(pulses)?'<br>Не хватает части термодатчиков. '+(pulses?'Коротких попыток повысить нагрузку до 100% — '+pulses+'. Это число попыток, фактическое время от 90% указано отдельно.':'Условия для короткого повышения нагрузки до 100% не выполнены.'):''
 let note=dxCoolingSamples>0?'Для защиты тестер временно снижал нагрузку. ':''
 if(dxLoad<low)note+='Низкая загрузка сама по себе не указывает на неисправность.'
 const flow=r.results.dxFlowVersion===1
 const calibration=flow&&Number.isFinite(r.results.dxCalLoad)?
   '<p><b>Подбор нагрузки</b> · в среднем '+display(r.results.dxCalLoad)+'%. '+(r.results.dxCalReady===0?'При прогреве не удалось удержать нагрузку. ':'')+'Прогрев не входит в итоговый замер.</p>':''
 return calibration+'<p><b>Средняя загрузка GPU на этапе DirectX 11'+(flow?' · ByteBridge Flow 1':'')+'</b><br>'+display(dxLoad)+'% при цели '+(legacy?'90–95%':modeTargets[dxMode])+status+extra+(note?'<br>'+note:'')+'</p>'
}
function ramCycleSummary(x){
 if(x.ramEngine!==2)return ''
 const partial=amount=>amount>0&&x.bufferMiB>0?' · '+display(amount)+' из '+display(x.bufferMiB)+' МиБ':''
 const mode=RamView.ecc(x.ramEccMode)
 const events=RamView.hasEvents(x)?'События памяти WHEA за время теста · исправлено '+display(x.ramWheaCorrected)+', не исправлено '+display(x.ramWheaUncorrected)+'.':
   'Нет данных о событиях памяти WHEA за время теста.'
 const steps=[
   RamView.controller(x)?'Смешанный доступ · сверено '+display(x.ramControllerMiB)+' МиБ':'Смешанный доступ · сверка не завершена'+partial(x.ramControllerMiB),
   RamView.retention(x)?'После паузы '+display(x.ramHoldSec)+' с повторно сверено '+display(x.ramRetentionMiB)+' МиБ':'Сверка после паузы не завершена'+partial(x.ramRetentionMiB)
 ]
 return '<p>'+steps.join('. ')+'.</p><p>Коррекция ошибок по SMBIOS · '+mode+'. '+events+'</p>'
}
function cpuDetails(r,x){
 const rows=Array.isArray(r.cpuCores)?r.cpuCores.filter(c=>c&&typeof c==='object'):[];
 if(!rows.length&&x.cpuCoreAvailable==null)return '';
 const counts=[CpuView.physical(x)&&('ядра '+CpuView.physical(x)), CpuView.logical(x)&&('логические процессоры '+CpuView.logical(x))].filter(Boolean).join(' · ');
 const labels={pending:'Не проверено',tested:'Проверено',restricted:'Доступ ограничен',unavailable:'Нет данных',error:'Ошибка'};
 const number=n=>Number.isSafeInteger(n)&&n>=0?String(n):'—';
 const row=c=>'<tr><td>'+number(c.group)+':'+number(c.number)+'</td><td>'+number(c.physical)+'</td><td>'+number(c.efficiencyClass)+'</td><td>'+(Number.isFinite(c.sec)&&c.sec>=0?c.sec.toLocaleString('ru-RU',{maximumFractionDigits:3}):'—')+'</td><td>'+number(c.batches)+'</td><td>'+number(c.errors)+'</td><td>'+(Object.hasOwn(labels,c.state)?labels[c.state]:'Нет данных')+'</td></tr>';
 const table=rows.length?'<div class="coreTable" tabindex="0"><table><thead><tr><th>Группа и №</th><th>Ядро</th><th>Класс</th><th>Сек.</th><th>Блоки</th><th>Ошибки</th><th>Статус</th></tr></thead><tbody>'+rows.map(row).join('')+'</tbody></table></div><p>В каждой строке один логический процессор Windows. У одного ядра их может быть несколько. Нумерация начинается с нуля. Класс эффективности сообщает Windows.</p>':'';
 const msg=x.cpuCoreAvailable===0?'Проверка отдельных ядер недоступна на этом компьютере.':!CpuView.complete(x)?'Проверка всех логических процессоров не завершена.':'';
 return '<details class="cpuDetails"><summary>Проверка по ядрам · '+CpuView.status(x)+'</summary>'+(counts?'<p>'+counts+'</p>':'')+(msg?'<p>'+msg+'</p>':'')+table+'</details>';
}
function ramMemorySummary(r){
 const x=r.results||{}
 if(!x.ramProof)return x.bufferMiB?'<p>Буфер ОЗУ · '+display(x.bufferMiB)+' МиБ · проходов '+display(r.passes||0)+'</p>':''
 const tested=x.ramCheckedMiB>0?'Сверено '+display(x.ramCheckedMiB)+' МиБ':'Полная сверка буфера не завершена'
 const pct=x.ramCheckedMiB>0&&Number.isFinite(x.ramCoveragePct)?' · '+display(x.ramCoveragePct)+'% свободной ОЗУ на старте':''
 const memory=[
   x.availableRamMiB>0?'Свободно на старте '+display(x.availableRamMiB)+' МиБ':'',
   x.ramTargetMiB>0?'Цель '+display(x.ramTargetMiB)+' МиБ':'',
   x.bufferMiB>0?'Выделено '+display(x.bufferMiB)+' МиБ':'',
   x.ramWorkers>0?'Потоки · пик '+display(x.ramWorkers):'',
   x.ramPatterns?'Шаблоны '+display(x.ramCompletedPatterns||0)+' из '+display(x.ramPatterns):'',
   Number.isFinite(r.passes)?'Проходы '+display(r.passes):''
 ].filter(Boolean).join(' · ')
 const reserve=[
   x.ramReserveMiB>0?'Запас для Windows на старте '+display(x.ramReserveMiB)+' МиБ':'',
   x.ramReservePeakMiB>x.ramReserveMiB?'пик '+display(x.ramReservePeakMiB)+' МиБ':'',
   Number.isFinite(x.ramLegacyMiB)?'по прежнему расчёту можно было выделить до '+display(x.ramLegacyMiB)+' МиБ':''
 ].filter(Boolean).join(' · ')
 const reason=x.ramLimit>0&&ramLimits[x.ramLimit]?'<p>Ограничение объёма · '+ramLimits[x.ramLimit]+'.</p>':''
 return '<p><b>'+tested+pct+'</b></p><p>'+memory+'</p>'+(reserve?'<p>'+reserve+'</p>':'')+reason+ramCycleSummary(x)+
   '<p>Повторные проходы не увеличивают охват. Windows управляет физической памятью, поэтому определить конкретную планку по этому тесту нельзя.</p>'
}
function gpuMemorySummary(x){
 if(!x.vramBufferMiB||!x.vramLimit)return ''
 const source=['','свободная ОЗУ','запас выделения Windows','безопасный бюджет VRAM','общая память или неизвестный бюджет','предел тестера','ограничение OpenCL','выбранный объём'][x.vramLimit]||'доступная память'
 const coverage=x.gpuShared===0&&Number.isFinite(x.vramCoveragePct)?' ('+display(x.vramCoveragePct)+'%)':''
 const tested=x.vramCheckedMiB>0?'Проверено '+display(x.vramCheckedMiB)+' МиБ'+coverage+'.':'Проверенный объём не подтверждён.'
 const step=x.vramStepMiB||16, target=x.vramAlignedRequestMiB??Math.floor(x.vramRequestedMiB/step)*step
 const fraction=x.gpuShared===0&&x.videoBudgetMiB>0&&x.vramCheckedMiB>0?' Это '+display(x.vramBudgetCoveragePct??Math.floor(10000*x.vramCheckedMiB/x.videoBudgetMiB)/100)+'% доступного бюджета.':''
 const verdict=target>0?'<p><b>'+(x.vramCheckedMiB>=target?'Цель достигнута':'Цель не достигнута')+'</b> · '+display(x.vramCheckedMiB||0)+' из '+display(target)+' МиБ.'+fraction+'</p>':''
 if(singleTest==='vram')return verdict+'<p><b>'+(x.gpuShared===1?'Буфер GPU в общей ОЗУ':'Буфер VRAM')+'</b> · '+(x.vramRequestedMiB?'Запрошено '+(x.vramRequestedPercent?display(x.vramRequestedPercent)+'% ≈ ':'')+display(x.vramRequestedMiB)+' МиБ. ':'')+'Выделено '+display(x.vramBufferMiB)+' МиБ. '+
  (Number.isFinite(x.vramWrittenMiB)?'Записано '+display(x.vramWrittenMiB)+' МиБ. ':'')+
  (Number.isFinite(x.vramComparedMiB)?'Сверено '+display(x.vramComparedMiB)+' МиБ. ':'')+tested+
  (Number.isFinite(x.videoBudgetMiB)?' Доступный бюджет '+display(x.videoBudgetMiB)+' МиБ.':'')+
  ' Ограничение · '+source+'. '+(coverage?'Процент в скобках рассчитан от всей VRAM. ':'')+'Физические адреса неизвестны.</p>'+
  (x.vramLimit===1&&x.vramGoalRamMiB>x.ramAfterDxMiB?'<p>Для цели '+display(x.vramGoalMiB)+' МиБ нужно от '+display(x.vramGoalRamMiB)+' МиБ свободной ОЗУ. При запуске было '+display(x.ramAfterDxMiB)+' МиБ. Освободите ещё хотя бы '+display(x.vramGoalRamMiB-x.ramAfterDxMiB)+' МиБ и дайте компьютеру остыть. При следующем запуске бюджет будет рассчитан заново.</p>':'')+
  (Number.isFinite(x.workerCpuPeakPct)?'<p>Пик загрузки CPU процессом теста · '+display(x.workerCpuPeakPct)+'%.'+(Number.isFinite(x.workerCpuMeanPct)?' Средняя за измеренный интервал · '+display(x.workerCpuMeanPct)+'%.':'')+' В шапке показана загрузка всей системы.</p>':'')
 const required=x.vramRequiredMiB>0?' Для оценки нужно '+display(x.vramRequiredMiB)+' МиБ.':''
 const help=x.vramLimit<=2?'Закройте лишние программы и вкладки. Оставьте вкладку объявления открытой.':
   x.vramLimit===3?'Закройте игры и графические приложения.':''
 const insufficient=x.vramRequiredMiB>0&&!(x.vramCheckedMiB>=x.vramRequiredMiB)
 const stages=Number.isFinite(x.vramWarmCheckedMiB)?'<p>Все 12 шаблонов до прогрева · '+display(x.vramInitialCheckedMiB)+' МиБ. После прогрева · '+display(x.vramWarmCheckedMiB)+' МиБ. Проверялся один и тот же буфер.</p>':''
 return (x.vramStepMiB===1?verdict:'')+stages+'<p><b>Буфер VRAM</b> · '+display(x.vramBufferMiB)+' МиБ. '+tested+required+
  (insufficient?' Ограничение · '+source+'. '+help:'')+' Проверка не охватывает память, занятую системой.</p>'
}
function mountPassport(r){
 const root=$('passportPanel')
 if(!root)return
 if(conf.online)r.fromListing=true
 const details=PassportView.data(r,soloName()||'Полная проверка · '+profiles[kind][0],r.serverReceipt)
 const image=$('passportImage')
 image.setAttribute('aria-label',[details.status,details.id,details.code,details.model,details.label,details.note,...details.fields.map(row=>row.join(' '))].join('. '))
 const copy=$('passportCopy')
 copy.onclick=async()=>{
  try{await navigator.clipboard.writeText(details.code);copy.textContent='Номер скопирован'}catch{copy.textContent=details.code;copy.style.userSelect='text'}
 }
 const link=$('passportExport')
 PassportView.draw(image,details).then(()=>{
   link.disabled=false
   link.onclick=()=>send('savePassport',{image:image.toDataURL('image/png').split(',')[1]})
 }).catch(()=>{link.textContent='Изображение недоступно'})
 if($('passportSell'))$('passportSell').onclick=()=>send('market',{route:details.verified?'draft':'sell',kind})
 if($('passportBuy'))$('passportBuy').onclick=()=>send('market',{route:'buy'})
}
function passportPanel(r,ok){
 if(!ok||demo||series||conf.buyer||conf.laptopId||r.plan?.dxProbe||r.plan?.flow99||!r.plan)return ''
 const approved=r.serverReceipt&&conf.online&&!conf.pages&&r.state==='completed'
 if(conf.online&&!approved&&r.state!=='completed')return ''
 const text=approved?'Открыть черновик с паспортом':'Продать проверенное комплектующее'
 const market=approved?'<div class="passportLinks"><button id="passportSell">'+text+'</button></div>':conf.online?'':'<div class="passportLinks"><button id="passportSell">'+text+'</button><button id="passportBuy">Купить проверенное комплектующее</button></div>'
 const about=conf.online&&!approved?(conf.pages?'Демонстрационная проверка без подписи сервера. Откройте исходное объявление, чтобы увидеть результат.':'Подтверждение сервера ещё не получено. До подтверждения доступна локальная копия.') :approved?'Добавьте фотографии и цену. Публикацию подтверждаете вы.':'Для продажи запустите полную проверку из черновика. Сервер подтвердит результат. Локальный паспорт останется на компьютере.'
 return '<section id="passportPanel"><canvas id="passportImage" role="img"></canvas><div class="passportTools"><button class="link" id="passportCopy">Скопировать номер</button><button class="link" id="passportExport" disabled>Сохранить паспорт PNG</button></div>'+market+'<small>'+about+'</small></section>'
}
function report(){
 const r=result
 const actions=[]
 if(!demo)actions.push(['Сохранить JSON',()=>send('save'),'secondary'])
 if(local()&&!series&&kind==='cpu'&&conf.elevated===false&&r.facts?.['Доступ к PawnIO']==='denied')
    actions.push(conf.hardwareSetup?['Подключить датчики и SMART',()=>{setup('cpu');hardwareSetup()}]:['Открыть CPU от имени администратора',()=>{setup('cpu');send('openStorageAdmin',{kind:'cpu'})}])
 if(transfer==='archiveRetry')actions.push(['Повторить сохранение',()=>{send('retryHistory');return false}])
 if(conf.online&&transfer==='retry')actions.push(['Отправить ещё раз',()=>send('send')])
 if(conf.online&&!demo)actions.push(['Вернуться на ByteBridge',()=>{send('returnToSite');return false}])
 if(series?.finish)actions.push(['К сценарию',()=>{scenarioSummary();return false}])
 else if(!conf.online)actions.push(['Новая проверка',()=>setup(kind)])
 const gpu=kind==='gpu'?gpuNotices.result(r):null
 const cycleIncomplete=kind==='ram'&&RamView.incomplete(r.results)||CpuView.incomplete(r)
 const incomplete=!['completed','diagnostic'].includes(r.state)||cycleIncomplete||gpu?.hardware||gpu?.protection,fault=r.state==='fault'
 const stopped=gpu?gpu.protection:r.severity==='critical'
 const title=demo?'Пример отчёта':stopped?'Защитная остановка':r.severity==='review'?'Нужна диагностика':gpu?.hardware?'Требуется диагностика':cycleIncomplete&&!fault?'Проверка неполная':soloName()&&r.state==='diagnostic'?soloName():flow99Finished(r)?'Диагностика видеокарты':r.state==='diagnostic'?'Совместимость DirectX 11':fault?'Ошибка проверки':!incomplete?'Отчёт о проверке':
   r.elapsed>0||r.passes||r.results?.gpuPreflightErrors?'Проверка неполная':'Проверка не началась'
 const next=incomplete&&!demo?BBRecovery.resolve(r):null
 const passed=completedLevel(r)
 const award=passed?'<span class="passedLevel" title="Пройденный уровень">'+icon('check',15)+passed+'</span>':''
 const summary='<div class="notice '+(incomplete?'warning':'')+'"><div class="reportHead"><b>'+esc(r.model||profiles[kind][0])+'</b>'+award+'</div><p>'+esc(r.reason)+'</p>'+
   (r.results?.resumeCount?'<span>Проверка с перерывами · простой исключён</span>':'')+
   (!r.plan?.dxProbe&&r.elapsed>0?'<span>Выполнено '+time(r.elapsed+(r.results?.glExtensionSec||0)+(r.results?.gpuRestSec||0))+(seconds?(r.plan?.ramAutoTime||disk()&&(level===3||!level)?' · лимит ':' из ')+time(seconds+gpuExtra()):'')+'</span>':'')+'</div>'
 const followup=next?'<p><b>'+esc(next.steps[0])+'</b><br>'+helpLink(next)+'</p>':''
 const archiveNotice={archiving:'Сохраняем в «Мои тесты». Оставьте тестер и вкладку открытыми.',archived:'Сохранено в «Мои тесты» в браузере.',archiveRetry:'Сохранение не подтверждено. Повторите попытку или сохраните JSON.'}[transfer]
 const transport=transfer==='paused'?'<p>Прогресс сохранён. Откройте тестер, чтобы продолжить проверку.</p>':
   transfer==='reopened'?'<p>Проверьте черновик в исходном профиле браузера. <button class="link" id="manualReturn">Скопировать адрес отчёта</button></p>':
   archiveNotice?'<p role="status">'+archiveNotice+'</p>':transfer==='retry'?'<p>Отправка не удалась. Сохраните локальный отчёт перед повторной отправкой. '+helpLink(BBRecovery.byId(conf.pages?'return':'send'))+'</p>':
   conf.pages&&['browser','copied','waitingTab','manualTab'].includes(transfer)?'<p>'+({browser:'Отчёт передан в исходный браузер. Откройте вкладку объявления или заказа.',waitingTab:'Вернитесь во вкладку ByteBridge и оставьте тестер открытым. Разрешите сайту доступ к локальной сети для получения отчёта.',manualTab:'Вкладка не ответила.',copied:'Ссылка скопирована. Вставьте её в адресную строку исходного браузера.'}[transfer])+(transfer==='copied'?'':' Если открылся другой браузер, <button class="link" id="manualReturn">скопируйте адрес</button> и вставьте его в браузере, где начали проверку.')+'</p>':''
 const missingCount=r.missing?.filter(item=>!r.plan?.localTask||item!=='Полный цикл выбранного профиля').length||0
 const tools=demo?'':'<div class="tools"><button class="link" id="reportDetails">'+(missingCount?'Ограничения · '+missingCount:'Подробности')+icon('right',14)+'</button><button class="link" id="reportLogs">Журналы</button><button class="link" id="reportManual">Инструкция</button></div>'
 const planInfo=soloName()?'<p>'+esc(soloName())+soloDuration()+' · самостоятельная проверка</p>':kind==='gpu'&&!r.plan?.dxProbe&&r.plan?.seconds?'<p><b>Нагрузка GPU</b> · '+esc(lengthText(r.plan.seconds+(r.results?.dualApi?600:0)+(r.results?.gpuRestPlanSec||0)))+(r.results?.dualApi?' · DirectX 11 → OpenGL':gpuExtra()?' + прогрев '+time(gpuExtra())+' вне зачёта':'')+' · '+(r.results?.dxFlow99===1?'Локально, без паспорта':modeLabels[r.plan.gpuMode||1])+(r.results?.dualApi?' · ':' · DirectX 11 · ')+esc(r.plan.renderWidth||640)+' × '+esc((r.plan.renderWidth||640)*9/16)+'</p>':''
 const severityNote=stopped?'<p>Нагрузка остановлена. Не повторяйте тест до выяснения причины. Оценка не выставлена.</p>':
   PassportView.scopeOnly(r)?'<p>'+(r.plan.level===3?'Прочитаны все доступные логические адреса.':'Проверена выборка. Для чтения всего диска выберите Pro.')+' Проверка записи в этот профиль не входит.</p>':
   r.severity==='review'?'<p>Сверка с моделью требует разбора. Оценка не выставлена. Сохраните отчёт и доступные снимки.</p>':
   r.severity==='warning'&&!gpu?.messages.length?'<p>Проверка завершена с замечаниями. '+(r.results?.rateChangePct<=-5?'Скорость снизилась на '+esc(Math.abs(r.results.rateChangePct))+'%. ':'')+(r.missing?.length?'Список недоступных показателей есть в подробностях.':'')+'</p>':''
 const incident=partTest&&r.facts?.['Первое расхождение']?'<p><b>Первое расхождение</b><br>'+esc(r.facts['Первое расхождение'])+'</p>':''
 const warningNote=gpu?.messages.length?'<p><b>Предупреждения GPU</b><br>'+gpu.messages.map(esc).join(' · ')+'</p>':''
 const limits=r.results||{}
 const protection=singleTest&&limits.gpuMonitorOnly?'<p>Температура GPU · только мониторинг.'+(Number.isFinite(limits.gpuPeakC)?' Пик '+display(limits.gpuPeakC)+' °C.':'')+'</p>':kind==='gpu'&&Number.isFinite(limits.hotspotStopC)&&Number.isFinite(limits.vramStopC)?
    '<p><b>'+esc(limits.dxFlow99===1?'Термозащита GPU':r.facts?.['Термозащита GPU']||'Термозащита GPU')+'</b><br>Пороги остановки · GPU '+esc(limits.stopC)+' °C · Hotspot '+limits.hotspotStopC+' °C · VRAM '+limits.vramStopC+' °C</p>':''
 const verified=limits.dx12Checks?'DirectX 12 · контрольных пикселей '+display(limits.dx12Checks)+(limits.dxFrames?' · пар кадров '+display(limits.dxFrames):''):limits.rtChecks?'DXR · проверено лучей '+display(limits.rtChecks):limits.vkChecks?'Vulkan · сверено значений '+display(limits.vkChecks):null
 const localLoad=singleTest&&ringTest(singleTest)&&Number.isFinite(limits.dxLoad)?'<p>Средняя загрузка GPU '+display(limits.dxLoad)+'%'+(Number.isFinite(limits.dxLoadPeak)?' · пик '+display(limits.dxLoadPeak)+'%':'')+
    (limits.dxLoadSamples?'<br>Замеров при 100% — '+display(limits.dxLoadFullSamples)+' из '+display(limits.dxLoadSamples)+'. Прогрев '+display(limits.dxWarmupSec)+' с учтён отдельно.':'')+
    (limits.dxSensorWaitSec>0?'<br>Ожидание свежей температуры — '+display(limits.dxSensorWaitSec)+' с':'')+'</p>':''
 const measured=singleTest?protection+localLoad+'<p>Расхождений: '+esc(r.errors??0)+' · '+(verified|| (singleTest==='vram'?'Полных проходов: '+esc(r.results?.vramRounds??0):singleTest==='compute'?'Проходов: '+esc(r.passes??0):'Пар кадров: '+esc(r.results?.dxFrames??0)))+'</p>':kind==='gpu'?protection+directXLoadSummary(r)+gpuEvidence(r):''
 const componentInfo=kind==='gpu'?gpuMemorySummary(limits):kind==='ram'?ramMemorySummary(r):kind==='cpu'?cpuDetails(r,r.results||{}):disk()?diskOverview(r):kind==='mb'?BoardView.summary(r):''
 modal(title,passportPanel(r,!incomplete&&!stopped)+(incomplete?summary+cardHtml():cardHtml()+summary)+warningNote+incident+planInfo+measured+componentInfo+severityNote+followup+dxEvidence(r)+transport+tools+(demo?readings():evidence(r))+
   '<p>Результат относится к этой проверке и не гарантирует дальнейшую исправность.</p>',actions)
 dialog.classList.add('report')
 mountPassport(r)
 if($('manualReturn'))$('manualReturn').onclick=()=>send('copyReturn')
 if(!demo){
   if($('dxOpen'))$('dxOpen').onclick=()=>send('dxEvidence')
   $('reportDetails').onclick=()=>{
     const target=$('content').querySelector('.missing')||$('content').querySelector('h3:last-of-type + details')||$('content').querySelector('details')
     if(!target)return
     target.open=true
     target.querySelector('summary').focus()
     target.scrollIntoView({block:'start'})
   }
   $('reportLogs').onclick=()=>send('logs')
   $('reportManual').onclick=()=>send('manual')
 }
}

$('manual').onclick=()=>send('manual')
$('logs').onclick=()=>send('logs')
$('dxDiagnostic').onclick=()=>{
 if(!local()||kind!=='gpu'||state!=='idle')return
 modal('Совместимость DirectX 11','<p>Программа проверит три пары кадров, включая сцену № 1991 с исправленным швом. Это краткая нагрузка на видеокарту. Сохраните работу и подключите питание.</p><p><b>При перегреве, зависаниях или искажениях изображения не запускайте проверку. Если ошибка повторится, сохраните JSON и прекратите диагностику.</b></p><p>При расхождении кадры сохранятся на компьютере. Результат останется локальным, без оценки и паспорта.</p>',[
   ['Отмена',null,'secondary'],['Проверить три пары',()=>{
     if(!local()||kind!=='gpu'||state!=='idle')return
     probing=true;state='running';samples=[];result=null;idx=0;render()
     send('start',{plan:{kind:'gpu',seconds:0,dxProbe:true,write:false},consent:true,share:false,probeConsent:true})
   }]
 ])
}
$('memoryDiagnostic').onclick=()=>{
 if(!local()||kind!=='ram'||state!=='idle')return
 modal('Диагностика памяти Windows','<p>Для отдельной проверки ОЗУ Windows предложит перезагрузить компьютер сейчас или при следующем запуске. Заранее сохраните работу и закройте приложения.</p><p>Результаты останутся в журнале событий Windows и не попадут в паспорт ByteBridge.</p>',[
   ['Отмена',null,'secondary'],['Открыть диалог Windows',()=>{if(local()&&kind==='ram'&&state==='idle')send('memoryDiagnostic')}]
 ])
}
$('help').onclick=()=>modal(brandTitle(true),'<p><b>Версия 1.0 · сборка '+esc(conf.build||'1.6.52')+' · Windows 10 и 11 x64</b></p><p>Откройте «Мой компьютер», чтобы посмотреть характеристики и датчики без стресс-теста. Во время проверки и после неё доступны «Графики».</p><p>Для объявления выберите уровень проверки. Basic занимает меньше времени, Standard выбран по умолчанию. Pro длится дольше, для дисков он требует чтения всех доступных адресов. Уровень появится в отчёте после завершения без ошибок. При сверке заказа параметры продавца зафиксированы.</p><p>В локальном режиме выберите комплектующее сверху и тест слева. Используйте «Свой сценарий», чтобы запустить несколько этапов с паузами для охлаждения. Для объявления или заказа она уже задана. Перед нагрузкой сохраните работу и проверьте питание.</p><p>Модель в 3D условная. Потяните её мышью для поворота, дважды нажмите для сброса ракурса. Анимация реагирует на нагрузку. В отдельных тестах DirectX 11, DirectX 12 и OpenGL отображается проверенный кадр кольца. FPS учитывает только сверенные пары. Во всех тестах GPU команды подаются без регулирования нагрузки.</p><p>Для GPU нужны OpenCL, DirectX 11 и доступ к температуре выбранного адаптера. Для датчиков CPU и SPD может потребоваться PawnIO. Если Windows ограничила доступ, откройте нужную вкладку от имени администратора. Программа не устанавливает драйвер и не меняет частоты или напряжение.</p><p>Esc останавливает проверку, когда нет открытого окна. Сохранить отчёт можно по её окончании. В локальном режиме доступны последовательное чтение накопителя и отдельная диагностика ОЗУ средствами Windows.</p>'+ (demo?'<p class="notice">Браузер показывает ускоренный пример с вымышленными показателями. Реальная проверка доступна только в установленном клиенте Windows.</p>':''),local()&&state==='idle'&&!document.querySelector('#nb.testing')?[['Свой сценарий',()=>{dialog.close();Builder.open();return false},'secondary'],...(!conf.portable?[['Обновления',()=>{updateSettings();return false}]]:[])]:[])
function updateSettings(){
 modal('Обновления',`<div class="notice"><b>ByteBridge Tester 1.0 · сборка ${esc(conf.build||'1.6.52')}</b><p>${esc(conf.updateStatus||'Проверяем при каждом запуске.')}</p></div>
 <label><input type="checkbox" id="automatic" ${conf.automatic?'checked':''}> Устанавливать автоматически при запуске</label>
 <p>Тестер проверяет обновления при запуске с сайта и с ярлыка. Во время теста обновления отключены.</p>`,
 [['Отмена',null,'secondary'],['Сохранить и проверить',()=>{
   send('updateCheck',{automatic:$('automatic').checked})
   waitForUpdate('Проверяем обновления…');return false
 }]])
}
function waitForUpdate(message){
 modal(brandTitle(), '<p role="status">'+esc(message)+'</p><progress id="updateProgress" max="100"></progress>')
 $('close').hidden=true
 dialog.oncancel=e=>e.preventDefault()
}
function offerUpdate(m){
 $('bootWait').hidden=true
 const decide=accept=>{send('updateChoice',{accept});waitForUpdate(accept?'Подготовка обновления…':'Продолжаем запуск…');return false}
 modal('Доступно обновление','<div class="notice"><b>ByteBridge Hardware Tester</b><p>'+esc(m.current)+' → '+esc(m.version)+'</p></div><p>'+esc(m.notes)+'</p><p>После проверки файлов тестер перезапустится с тем же заданием.</p>',
 [['Позже',()=>decide(false),'secondary'],['Обновить и перезапустить',()=>decide(true)]],()=>decide(false))
}

// Keep the incoming test plan untouched. No device activity during onboarding.
const tour=$('tour')
$('watch').innerHTML=icon('play',17)
$('watch').onclick=()=>showTour(false)
function showTour(first){
 if(state==='running'||tour.open||dialog.open)return
 scene?.update(true,false)
 $('skip').firstElementChild.textContent=first?'Пропустить':'Закрыть'
 let dispose
 tour.onclose=()=>{
   dispose?.()
   if(first)enter()
   else toggleMotion()
 }
 tour.showModal()
 tour.focus({preventScroll:true})
 $('skip').onclick=()=>tour.close()
 try{dispose=window.startPresentation(tour,!!conf.lowMemory)}
 catch(error){console.warn(error);tour.close()}
}
function enter(){
 scene??=window.createHardwareScene($('picture'))
 if(conf.lowMemory)scene.lowMemory()
 const preview=location.hash.slice(1)
 const sample=demo?models.find(x=>preview==='model/'+x.id):null
 const storage=local()&&conf.elevated&&!conf.resumeKind&&['ssd','hdd','ram','cpu'].includes(conf.storageTab)?conf.storageTab:null
 setup(conf.kind||storage||(conf.resumeKind!=='laptop'&&conf.resumeKind)||sample?.kind||conf.progress?.[0]?.plan.kind||(demo&&Object.hasOwn(profiles,preview)?preview:'gpu'),sample)
 if(!demo&&(locked||conf.resumeKind&&conf.resumeKind!=='laptop'))consent()
}
$('systemInfo').onclick=()=>InspectorUI.open()
$('history').onclick=()=>InspectorUI.history(samples)
let series=null,restTicker
function resetSeries(){
 clearInterval(restTicker)
 series=null
}
function stageName(plan){
 return profiles[plan.kind][0]
}
function selectStage(index,plan,entry=null){
 clearInterval(restTicker)
 InspectorUI.close()
 series.index=index
 setup(plan.kind,null,true)
 level=plan.level||0
 seconds=plan.seconds
 renderWidth=plan.renderWidth||640
 gpuMode=plan.gpuMode||1
 state=entry?'done':'running'
 if(!entry&&kind==='gpu')FlowHUD.begin($('dxLive'),seconds,0)
 if(entry){
   result=entry.report;samples=graphSamples(result.samples||[]);result.samples=samples;device=result
   setText('model',result.model||profiles[kind][2])
   visuals(result)
   send('scenarioSelect',{index})
 }
 setText('heading',(index+1)+' / '+series.plans.length+' · '+stageName(plan))
 render()
}
function startScenario(plans,restSeconds){
 if(!local()||state==='running')return
 if(!TesterAccount.mayBuild()){TesterAccount.open(true);return}
 series={plans,entries:[],index:0,finish:null}
 comparisonCard=null
 selectStage(0,plans[0])
 send('scenario',{plans,restSeconds,share:false,consent:true})
}
function scenarioRest(m){
   componentClock.stop()
 InspectorUI.close()
 const until=performance.now()+m.seconds*1000
 samples=[];idx=0;gpuStats={}
 render()
 const tick=()=>setText('status','Пауза для охлаждения · '+time(Math.max(0,Math.ceil((until-performance.now())/1000))))
 setText('stepTitle','Пауза для охлаждения')
 setText('steps','Далее · '+(m.index+1)+' / '+series.plans.length+' · '+stageName(series.plans[m.index]))
 setText('sceneStatus','Без нагрузки')
 setText('sceneInfo','Пауза')
 setText('percent','')
 clearInterval(restTicker);tick();restTicker=setInterval(tick,500)
}
function scenarioSummary(){
 const {finish,plans,entries}=series
 const rows=plans.map((p,i)=>{
   const entry=entries[i]
   const label=entry?(entry.passed?'Завершено':'Остановлено'):i===series.interrupted?'Прервано':'Не запускалось'
   const detail=[p.seconds?time(p.seconds):'Без нагрузки',p.cpuProfile?(CpuView.profile(p.cpuProfile))+' · потоки '+(p.cpuThreads||'авто'):'',
     p.gpuMode?modeLabels[p.gpuMode]+' · '+p.renderWidth+' × '+p.renderWidth*9/16:'',entry?.report.model].filter(Boolean).join(' · ')
   return '<button class="scenarioRow" data-stage="'+i+'" '+(entry?'':'disabled')+'><span>'+ (i+1)+'. '+esc(stageName(p))+'<small>'+esc(detail)+'</small></span><b class="'+(entry?.passed?'ok':entry?'failed':'')+'">'+label+(entry?' ›':'')+'</b></button>'
 }).join('')
 modal(finish.state==='completed'?'Сценарий завершён':finish.state==='fault'?'Завершено с замечаниями':'Сценарий остановлен',
   '<p>'+esc(finish.reason)+'</p>'+rows+'<p>Выберите завершённый этап для просмотра отчёта. Результаты остаются на компьютере.</p>',
   [['Сохранить JSON',()=>{send('saveScenario');return false},'secondary'],['Новая проверка',()=>setup(kind)]])
 $('content').querySelectorAll('[data-stage]:enabled').forEach(button=>button.onclick=()=>{
   const i=+button.dataset.stage
   selectStage(i,plans[i],entries[i]);report()
 })
}
function finishScenario(m){
   componentClock.stop()
 clearInterval(restTicker)
 InspectorUI.close()
 if(dialog.open)dialog.close()
 series.interrupted=series.index;series.finish=m
 const i=series.entries.length-1
 if(i>=0)selectStage(i,series.plans[i],series.entries[i])
 else {
   state='done';samples=[]
   result={state:'incomplete',reason:m.reason,elapsed:0,results:{},facts:{},plan:series.plans[0]}
   render()
 }
 scenarioSummary()
}
function offerRecovery(items){
 const choose=index=>send('resumeChoice',{index})
 const describe=item=>{
  const part=item.stage||item.kind
  const label=profiles[part]?.[0]||'Паспорт'
  const stage=item.kind==='laptop'?'Ноутбук · '+item.index+' из '+item.total+' этапов · ':''
  return stage+label+(item.level?' · '+levelNames[item.level]:'')
 }
 const detail=item=>(item.server?(item.buyer?'Заказ № ':'Объявление № ')+item.draft:item.draft?'Черновик № '+item.draft:'Локальная проверка')+
   (item.seconds?' · '+time(item.at)+' из '+time(item.seconds):'')
 const one=items.length===1
 const list=items.map((item,i)=>'<button type="button" class="secondary recoveryItem" data-index="'+i+'" aria-pressed="'+(i===0)+'"><b>'+esc(describe(item))+'</b><small>'+esc(detail(item))+'</small></button>').join('')
 let selected=0
 modal(one?'Незавершённая проверка':'Незавершённые проверки',list+
  '<p>Проверьте питание и устраните причину остановки. Нагрузка начнётся только после подтверждения условий. Для отчёта из объявления понадобится тот же профиль браузера.</p>',[
  ['Позже',()=>choose(-1),'secondary'],['Продолжить',()=>choose(selected)]
 ],()=>choose(-1))
 const rows=$('content').querySelectorAll('.recoveryItem')
 rows.forEach((row,i)=>row.onclick=()=>{
  selected=i
  rows.forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)))
 })
}
// The host waits for previewRead before forwarding another checked frame.
// Keep one canvas, no data-URI image cache, and close every decoded bitmap.
let previewGeneration=0
function clearPreview(canvas){
 previewGeneration++
 FlowHUD.clear(canvas)
 if(canvas.hidden)return
 canvas.hidden=true
 canvas.width=canvas.height=0
}
function drawPreview(canvas,bitmap){
 if(canvas.width!==bitmap.width||canvas.height!==bitmap.height){
  canvas.width=bitmap.width
  canvas.height=bitmap.height
 }
 const ctx=canvas.getContext('2d')
 ctx.clearRect(0,0,canvas.width,canvas.height)
 ctx.drawImage(bitmap,0,0)
}
async function presentPreview(png){
 const generation=previewGeneration
 let bitmap
 try{
  if(document.hidden||!png)return
  let bytes
  if(Uint8Array.fromBase64)bytes=Uint8Array.fromBase64(png)
  else{
   const binary=atob(png)
   bytes=new Uint8Array(binary.length)
   for(let i=0;i<binary.length;i++)bytes[i]=binary.charCodeAt(i)
  }
  bitmap=await createImageBitmap(new Blob([bytes],{type:'image/png'}))
  if(generation===previewGeneration)receive({type:'previewFrame',bitmap})
 }catch{/* Preview failure does not invalidate a checked frame. */}
 finally{
  bitmap?.close()
  send('previewRead')
 }
}
let meterExpiry,systemAt=0,hardwareAt=0,lastPointAt=0,systemValues={},hardware=[],selectedGpu=null
const readingCache=new Map()
function readMeter(id,field,raw,stamp){
 const now=performance.now(),k=id+'|'+field
 if(stamp>0&&Number.isFinite(raw)&&raw>=0&&now-stamp<4500){
   readingCache.set(k,{v:raw,stamp})
   return {v:raw,age:0}
 }
 const last=readingCache.get(k)
 if(last&&now-last.stamp<15000)return {v:last.v,age:Math.max(1,Math.floor((now-last.stamp)/1000))}
 readingCache.delete(k)
 return {}
}
const meterFields={
 temp:['Температура','°C',0,100,'#4fc9a2'],volts:['Напряжение','В',3,2,'#90bce9'],
 watts:['Мощность','Вт',1,150,'#e7ac54'],load:['Загрузка','%',0,100,'#69afff'],
 mhz:['Частота ядра','МГц',0,5000,'#a296ff'],used:['Занято памяти','МиБ',0,null,'#ebaf58']
}
function updateMeters(){
 const live=state==='running'&&performance.now()-lastPointAt<3500?samples.at(-1):null
 const sensors=hardware
 const processor=sensors.find(d=>d.cpu)
 const adapters=sensors.filter(d=>!d.cpu)
 const active=adapters.find(d=>d.id===selectedGpu)||adapters.find(d=>/NVIDIA|Radeon RX/i.test(d.name))||adapters[0]
 const cpu={...processor,load:systemValues.cpu??processor?.load}
 if(live&&kind==='cpu')Object.assign(cpu,live,{name:device.model})
 if(live&&kind==='ram')cpu.temp=live.temp
 if(live?.cpuC!=null)cpu.temp=live.cpuC
 if(live&&kind==='gpu'&&singleTest&&gpuStats.headerCpuC!=null){
   cpu.temp=gpuStats.headerCpuC??cpu.temp
   cpu.watts=gpuStats.headerCpuW
   cpu.volts=gpuStats.headerCpuV
   cpu.mhz=gpuStats.headerCpuMHz
 }
 if(!cpu.mhz)cpu.mhz=systemValues.cpuMhz
 if(!(cpu.watts>0))cpu.watts=null
 const testingGpu=state==='running'&&kind==='gpu'
 const gpu=testingGpu?{...live,name:device.model||'GPU',volts:live&&(gpuStats.headerGpuV??live.volts),used:live&&gpuStats.gpuUsedMiB,total:gpuStats.gpuTotalMiB}:active||{name:'GPU · Windows',load:systemValues.gpu}
 const cpuLive=live&&kind==='cpu'
 const cpuClock=cpu.mhz===systemValues.cpuMhz
 function meterTime(key,f){
   if(key==='meterRam'||key==='meterCpu'&&(f==='load'&&!cpuLive||f==='mhz'&&cpuClock))return systemAt
   if(key==='meterGpu')return testingGpu?lastPointAt:active?active.at:systemAt
   if(cpuLive||live&&f==='temp'&&(live.cpuC!=null||kind==='ram'||gpuStats.headerCpuC!=null))return lastPointAt
   return processor?.at||0
 }
 function draw(key,name,data,fields){
   const el=$(key)
   if(!el)return
   const picker=key==='meterGpu'&&!testingGpu&&adapters.length>1
   const title=name||el.dataset.fallback
   const html='<div class="meterHead">'+icon(el.dataset.symbol,14)+'<b title="'+esc(title)+'">'+esc(title)+'</b>'+
    (picker?'<button type="button" title="Следующая видеокарта в мониторинге" aria-label="Следующая видеокарта в мониторинге">'+(adapters.indexOf(active)+1)+'/'+adapters.length+' ›</button>':'')+'</div><div class="meterReadings">'+fields.map(f=>{
      const [label,unit,precision,scale,color]=meterFields[f]
      const id=key==='meterGpu'?(testingGpu?'test:'+title:active?.id||title):key
      const {v,age}=readMeter(id,f,data[f],meterTime(key,f)),valid=Number.isFinite(v)
      const max=f==='used'?data.total:scale
      const pct=valid&&max>0?Math.min(100,v/max*100):0
      const str=valid?v.toFixed(precision).replace('.',','):'—'
      let hint=label+' · '+str+' '+unit+(f==='used'&&max?' из '+Math.round(max)+' МиБ':'')
      if(key==='meterCpu'&&f==='load')hint='Вся система · '+str+'%'+(live&&singleTest&&Number.isFinite(gpuStats.workerCpuPct)?' · процесс теста '+gpuStats.workerCpuPct+'%':'')
      if(age)hint+=' · последнее показание, '+age+' с назад'
      if(!valid)hint=label+' · '+(key==='meterCpu'&&cpuAccess==='denied'?'Нет доступа к PawnIO. Для чтения датчиков CPU нужны права администратора.':'Датчик не передал данные. Опрос продолжается.')
      return '<span class="meterValue m-'+f+(age?' staleReading':'')+'" title="'+esc(hint)+'" style="--pct:'+pct+'%;--tone:'+color+'"><strong>'+(age?'≈':'')+str+'</strong><small>'+unit+'</small><i></i></span>'
    }).join('')+'</div>'
   if(el._html===html)return
   el._html=html;el.innerHTML=html
 }
 draw('meterCpu',cpu.name||hardware.find(d=>d.cpu)?.name,cpu,['temp','volts','watts','load','mhz'])
 draw('meterRam','ОЗУ',{load:systemValues.ram,used:systemValues.used,total:systemValues.total},['load','used'])
 draw('meterGpu',gpu.name,gpu,['temp','volts','load','mhz','used'])
}
$('meterGpu').onclick=e=>{
 if(!e.target.closest('button'))return
 const cards=hardware.filter(x=>!x.cpu)
 if(cards.length>1){selectedGpu=cards[Number(e.target.textContent.split('/')[0])%cards.length].id;updateMeters()}
}
let cpuAccess=''
updateMeters()
let bootReports=[]
function openBootRam(badFile=false){
 if(!desktopHome())return
 const mib=p=>Number(p/256).toLocaleString('ru-RU',{maximumFractionDigits:3})+' МиБ'
 const options=bootReports.map((r,i)=>'<option value="'+i+'">RAM-'+esc(r.id.slice(0,10).toUpperCase())+' · '+esc(mib(r.allocatedPages))+'</option>').join('')
 modal('ByteBridge Memory Test',`
 <p>Экспериментальная проверка до запуска Windows. Отдельный модуль для UEFI x64 запускается вручную с флешки. Подготовка описана в инструкции из архива ByteBridge-RAM-x64.zip.</p>
 <p>После проверки нажмите S, затем Y для сохранения. Вернитесь в Windows и откройте тестер с подключённой флешкой.</p>
 <label><input id="scanBootRam" type="checkbox"> При открытии тестера искать отчёты BBRAM на съёмных дисках</label>
 <p>Импортированный отчёт не подписан. Он не подтверждает, на каком компьютере выполнялась проверка, и не подходит для продажи.</p>
 ${badFile?'<p role="alert">Файл повреждён или имеет неизвестный формат. Выберите другой отчёт.</p>':''}
 ${options?'<label>Отчёт<select id="bootList">'+options+'</select></label><div class="passportPanel"><canvas id="bootCard" style="max-width:100%;width:360px;height:auto"></canvas></div><button id="saveBootCard" disabled>Сохранить паспорт PNG</button>':''}`,
 [['Закрыть'],['Открыть JSON',()=>{send('importBootRam');return false}]])
 const toggle=$('scanBootRam')
 try{toggle.checked=localStorage.getItem('bb.bootram.scan')==='yes'}catch{}
 toggle.onchange=()=>{
   try{localStorage.setItem('bb.bootram.scan',toggle.checked?'yes':'no')}catch{}
   if(toggle.checked)send('importBootRam',{scan:true})
 }
 if(!options)return
 const list=$('bootList'),canvas=$('bootCard'),save=$('saveBootCard')
 async function draw(){
   const r=bootReports[Number(list.value)]
   const note=r.state==='mismatch'?'Обнаружено расхождение':r.state==='cancelled'?'Пользователь остановил проверку':'В проверенном объёме ошибок нет'
   const fields=[['Доступно до запуска',mib(r.availablePages)],['Цель',mib(r.targetPages)],['Выделено',mib(r.allocatedPages)],
     ['Сверено хотя бы раз',mib(r.verifiedPages)],['Все 12 шаблонов',mib(r.fullPages)],['Шаблоны',r.patternsCompleted+' / 12'],['Ошибки',String(r.errors)]]
   if(r.faultAddress)fields.push(['Первое расхождение',r.faultAddress])
   save.disabled=true
   await PassportView.draw(canvas,{verified:false,code:'RAM-U'+r.id.slice(0,12).toUpperCase(),date:'Импорт из UEFI',model:'Оперативная память',status:'Самостоятельная проверка',label:'ByteBridge Memory Test · устройство неизвестно',fields,note})
   canvas.setAttribute('aria-label',note+'. '+fields.map(f=>f.join(' ')).join('. '))
   save.disabled=false
   save.onclick=()=>send('saveBootPassport',{image:canvas.toDataURL('image/png').split(',')[1]})
 }
 list.onchange=draw
 draw()
}
function receive(m){
 if(m.type==='proCompare'){window.ProCompare?.receive(m);return}
 if(m.type?.startsWith('pro')&&ProUI.receive(m))return
 if(m.type==='accountState'){TesterAccount.update(m.account);ProUI.permissions();return}
 if(m.type==='scenarioDenied'){
   if(series&&!series.finish){setup(kind);TesterAccount.open(true)}
   return
 }
 if(m.type==='notebookDetected'){
  if(local()){conf.notebookDetected=true;$('notebook').hidden=$('systemInfo').hidden}
  return
 }
 if(m.type==='boardProbe'){BoardView.receive(m);return}
 if(m.type==='bootRamFiles'){
   if(!desktopHome())return
   if(m.scan&&!m.reports.length)return
   bootReports=m.reports
   if(!m.scan||(!dialog.open||$('scanBootRam'))&&bootReports.length)openBootRam(!m.scan&&!bootReports.length)
   return
 }
 if(m.type==='graphicsInventory'){
   graphicsCards=m.devices||[];graphicsPending=false;graphicsChoice=ProUI.preferred();ProUI.inventory()
   if(canChooseGpu()&&desktopHome()&&!dialog.open)desktopView()
   return
 }
 if(m.type==='headerDevices'){
   cpuAccess=m.data?.access||cpuAccess
   hardwareAt=performance.now()
   const fresh=(m.data?.devices||[]).map(d=>({...d,at:hardwareAt}))
   const keep=hardware.filter(d=>!fresh.some(v=>v.id===d.id)&&
       (m.mode==='headerCpu'&&!d.cpu||m.mode==='headerGpu'&&d.cpu||hardwareAt-d.at<15000))
   hardware=[...fresh,...keep]
   updateMeters();return
 }
 if(m.type==='headerStats'){
   systemAt=performance.now();systemValues=m;updateMeters();ramPreview()
   clearTimeout(meterExpiry);meterExpiry=setTimeout(()=>{systemValues={};updateMeters();ramPreview()},5500)
   return
 }
 if(m.type==='memoryWait'){
   if(!m.seconds){render();return}
   setText('safety','Ожидание памяти · ОЗУ '+m.ram+' / '+m.ramNeeded+' МиБ · Запас Windows '+m.commit+' / '+m.commitNeeded+' МиБ · '+m.seconds+' с')
   return
 }
 if(m.type==='flowWindow')return FlowHUD.windowMode(m.fullscreen===true)
 if(m.type==='preview')return presentPreview(m.png)
 if(m.type==='resumeOffers')return offerRecovery(m.items)
 if(window.notebookMessage?.(m))return
 if(m.type.startsWith('scenario')&&(!series||series.finish))return
 if(['done','problem','cancelled','scenarioResult','scenarioDone'].includes(m.type))scene?.warning?.clear()
 if(['done','problem','cancelled'].includes(m.type))InspectorUI.close()
 switch(m.type) {
  case 'scenarioStep':
   if(dialog.open)dialog.close()
   selectStage(m.index,m.plan);break
  case 'scenarioResult':series.entries[m.index]=m;break
  case 'scenarioRest':scenarioRest(m);break
  case 'scenarioDone':finishScenario(m);break
  case 'inspection':InspectorUI.packet(m);break
  case 'previewFrame':
   if(state==='running'&&(document.body.classList.contains('dxScene')||isWarmup())){
     scene?.warning?.clear()
     $('dxLive').setAttribute('aria-label','Проверенный кадр '+renderApi())
     drawPreview($('dxLive'),m.bitmap)
     $('dxLive').hidden=false
     document.body.classList.add('dxScene')
     FlowHUD.frame($('dxLive'))
   }
   break
  case 'offer':offerUpdate(m);break
  case 'updating':
   $('bootWait').hidden=true
   if(!$('updateProgress'))waitForUpdate('Подготовка обновления…')
   $('updateProgress').value=m.percent
   $('content').querySelector('[role=status]').textContent=m.percent===100?'Проверяем запуск новой версии…':'Подготовка и проверка файлов · '+m.percent+'%'
   break
  case 'updateEnd':
   if($('updateProgress')&&dialog.open)dialog.close()
   $('close').hidden=false
   if(m.manual){
    Object.assign(conf,{automatic:m.automatic,updateStatus:m.status})
    updateSettings()
   }else if(!conf.options)$('bootWait').hidden=false
   break
  case 'saveWarning':
   $('saveWarning').hidden=false;break
  case 'init':
   if(m.build)setText('buildVersion','v1.0 · '+m.build)
   $('bootWait').hidden=true
   conf=m;locked=!!m.kind;cpuAccess=m.cpuAccess||""
    TesterAccount.update(m.account)
   if(desktopHome())restorePreset()
   try{if(desktopHome()&&localStorage.getItem('bb.bootram.scan')==='yes')send('importBootRam',{scan:true})}catch{}
   setText('mode',demo?'Демо · без нагрузки':conf.buyer?'Проверка заказа':conf.pages?'Возврат на ByteBridge':conf.online?'Объявление подключено':'Локальный режим')
   $('mode').hidden=local()
   $('mode').className=demo?'preview':conf.online?'connected':''
   if(conf.online&&!demo){
     const button=document.createElement('button')
     button.id='mode'
     button.className='connected siteReturn'
     button.textContent='Вернуться на ByteBridge'
     button.title='Открыть '+(conf.buyer?'заказ':'объявление')+' в исходном браузере'
     button.onclick=()=>send('returnToSite')
     $('mode').replaceWith(button)
   }
   if(demo&&location.hash==='#intro')showTour(true)
   else {
    enter()
    if(m.laptopId||m.resumeKind==='laptop')window.restoreNotebook?.(m)
   }
   break
  case 'hardwareSetup':
   if(m.ok){conf.hardwareService=true;cpuAccess='open';if($('storageAdmin'))$('storageAdmin').hidden=true;if($('storageNote'))$('storageNote').hidden=true}
   modal(m.ok?'Служба подключена':'Настройка датчиков не завершена',m.ok?'<p>Права администратора для окна тестера больше не требуются. Можно запускать проверку.</p>':'<p>'+esc(m.message||'Установка отменена или служба не ответила.')+'</p>',[['Закрыть',null]])
   break
  case 'storageAdmin':
   if($('storageAdmin')){
     $('storageAdmin').disabled=false
     $('storageNote').hidden=false
     setText('storageNote',m.opened?'Выберите нужный тест в новом окне. Проверка не запустится автоматически.':'Открытие отменено. Текущее окно осталось без повышения прав.')
   }
   break
  case 'pick':
   componentClock.stop()
   modal('Выберите устройство','<p>Обнаружено несколько устройств этой категории.</p>'+m.names.map((n,i)=>`<button class="choice" data-idx="${i}">${esc(n)}</button>`).join(''),[],cancel)
   $('content').querySelectorAll('button').forEach(b=>b.onclick=()=>{send('choose',{index:+b.dataset.idx});dialog.close()})
   break
  case 'gpuSelected':
   gpuMode=m.mode
   flow99Selected=m.flow99===true
   if(flow99Selected)setText('model',device.model||'GPU')
   else if(m.mode<2)setText('model',(device.model||'GPU')+' · нагрузка ограничена по показаниям датчиков')
   break
  case 'identified':if(!demo&&!probing&&state==='running')componentClock.sync(0);device=m;FlowHUD.identify(m.model);visuals(m);setText('model',m.model||profiles[kind][2]);panel.identify(device);break
  case 'phase':idx=phaseIndex(m.phase);render();break
  case 'heartbeat':if((kind==='mb'||disk())&&state==='running'&&Number.isFinite(m.sec)){componentClock.sync(m.sec)}break
  case 'sample':
   gpuStats=m.counters||{}
   if(Number.isFinite(m.passes))panel.passes(m.passes)
   if(!singleTest&&kind==='gpu'&&!demo&&!probing&&state==='running'&&(m.sample.phase==='stress'||m.sample.phase==='gpuRest'))
     scene?.warning?.sync(m.sample.phase==='gpuRest'?restTime(gpuStats):seconds*.3-m.sample.sec+(gpuStats.gpuRestPlanSec||0),paused)
   else if(m.sample.phase!=='gpuWarmup')scene?.warning?.clear()
   if(m.sample.phase==='handoff')m.sample={...m.sample,phase:'gpuWarmup'}
   if(kind==='gpu')m.sample={...m.sample,sec:gpuWallSec(m.sample,gpuStats)}
   if((!singleTest||ringTest(singleTest))&&kind==='gpu'&&!demo&&!probing&&state==='running'){
    const hud=singleTest?{...gpuStats,soloApi:renderApi(),apiSec:m.sample.sec,apiDuration:seconds}:gpuStats
    FlowHUD.sample($('dxLive'),m.sample,hud,renderWidth,device.model)
   }
   samples.push(m.sample);lastPointAt=performance.now();updateMeters()
   if(!demo&&!probing&&state==="running")componentClock.sync(m.sample.sec)
   if(samples.length>graphLimit)samples=graphSamples(samples);idx=m.sample.phase==='afterGl'?4:phaseIndex(m.sample.phase)+(dualCycle()&&(gpuStats.glRunning||['warmVram','bench'].includes(m.sample.phase))?1:0)
   render();InspectorUI.sample(m.sample);break
  case 'done':
   if(!soloName()||ringTest(singleTest))FlowHUD.end($('dxLive'),m.report)
   if(m.report?.state==='completed'&&conf.progress)conf.progress=conf.progress.filter(x=>x.plan.kind!==kind)

   componentClock.stop()
   if(dialog.open)dialog.close()
   comparisonCard=null;result=m.report;state='done';samples=graphSamples(result.samples||[]);result.samples=samples;device=result
   if(!demo&&kind==='ram')rememberRamSpeed(result)
   if(!demo&&result.state!=='completed'){paused=true;toggleMotion()}
   render()
   if(!demo||kind==='mb')report()
   break
  case 'transfer':
   if(m.comparison)comparisonCard=m.comparison
   if(result&&conf.online&&!conf.buyer&&!conf.pages&&m.state==='sent'&&/^[a-f0-9-]{36}$/i.test(m.receipt||'')){result.serverReceipt=m.receipt;result.passportFace=m.face}
   transfer=m.state;render()
   if(dialog.open&&dialog.classList.contains('report')&&result){
     const scroll=m.comparison?0:$('content').scrollTop,opened=[...$('content').querySelectorAll('details')].map(d=>d.open)
     report()
     $('content').querySelectorAll('details').forEach((d,i)=>d.open=opened[i])
     $('content').scrollTop=scroll
   }
   break
  case 'cancelled':
   componentClock.stop()
   if(dialog.open)dialog.close()
   setup(kind);$('status').innerHTML='Проверка остановлена. Итоговый отчёт не отправлен. '+helpLink(BBRecovery.byId('cancel'));break
  case 'problem':
   FlowHUD.reset($('dxLive'))
   clearPreview($('dxLive'))
   componentClock.stop()
   $('bootWait').hidden=true
   if(m.fatal||!conf.options){$('mode').hidden=false;setText('mode','Нет подключения');setText('status',m.reason);setText('action','Запуск недоступен');$('action').disabled=true}
   else if(state==='running')setup(kind)
   modal('Проверка недоступна','<p>'+esc(m.reason)+'</p><p>'+helpLink(BBRecovery.resolve(m))+'</p>');break
 }
}
document.addEventListener('keydown',e=>{if(e.key==='Escape'&&!dialog.open&&!$('inspector').open&&state==='running')cancel()})
if(host){host.addEventListener('message',e=>receive(e.data));send('ready')}
else receive({type:'init',levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]},options:{gpu:[1200,1800],cpu:[900,120,300,600],ram:[900,300,600],ssd:[60],hdd:[120],mb:[0]}})
