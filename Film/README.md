# ByteBridge · знакомство за 49 секунд

Архив исходников ролика предыдущей версии. С версии 0.6.0 в клиент встроена интерактивная презентация из Tester/ui/particles.js. Видео для сборки не требуется. Видео создано из собственных мешей Scenes/parts.js и Film/mesh.mjs. Камера, освещение, частицы и движение рассчитываются в OpenGL. Титры содержат условные примеры, звук синтезируется из сигналов и фильтрованного шума. Сторонние кадры и музыка в дистрибутив не входят.

Для повторного рендера в Linux нужны Node.js, Python 3, OpenGL 3.3 с EGL, FFmpeg с libx264 и AAC, DejaVu Sans Mono. Скрипты запускаются из папки Film. Используйте отдельное виртуальное окружение Python.

```sh
npm ci --prefix ../Scenes
python3 -m pip install numpy scipy Pillow moderngl glcontext
node mesh.mjs
python3 render.py preview
python3 render.py
python3 score.py
ffmpeg -i cache/tour.mp4 -i cache/score.wav -c:v copy -c:a aac -b:a 160k -movflags +faststart -metadata title="ByteBridge • Знакомство с Hardware Tester" cache/ByteBridge-Tour.mp4
```

Команда preview сохраняет контактный лист в cache/sheet.jpg. Для браузерной демонстрации положите копию MP4 рядом с ByteBridge-3D.html и отдавайте по HTTPS с поддержкой диапазонов байтов.
