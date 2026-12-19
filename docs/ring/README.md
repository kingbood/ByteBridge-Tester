# ByteBridge Flow

Эскиз для 3D-этапа проверки видеокарты. Два потока металлических нитей вращаются вокруг общего центра. Свет проходит по изгибам, отдельные волокна переходят в частицы. Восьмисекундный цикл показывает один и тот же ракурс в двух темах.

![Движение в тёмной и светлой темах](flow.webp)

[Тёмная тема · MP4](https://raw.githubusercontent.com/kingbood/ByteBridge-Tester/design/bytebridge-flow/docs/ring/dark.mp4) · [Светлая тема · MP4](https://raw.githubusercontent.com/kingbood/ByteBridge-Tester/design/bytebridge-flow/docs/ring/light.mp4)

Это предварительная визуализация. Скорость движения и цвет не кодируют загрузку, температуру или результат проверки. В рабочую версию тестера эскиз пока не встроен.

## Воспроизведение

Для рендера в C++ используется проекция трёхмерных линий с буфером глубины. Второй параметр задаёт тему (0 или 1). Для повторения ролика нужны GCC и FFmpeg.

```sh
g++ -Ofast ring.cpp -o ring
./ring 1280 0 240 | ffmpeg -f rawvideo -pix_fmt rgb24 -s 1280x720 -r 30 -i - -pix_fmt yuv420p -c:v libx264 -preset veryfast -crf 16 -movflags +faststart dark.mp4
```
