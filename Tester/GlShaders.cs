namespace ByteBridge;
internal sealed unsafe partial class GlFlight {
    const string Common="#version 330 core\n#define RING_GL 1\n";
    const string Vertex=Common+"#define RING_VS 1\n"+RingScene.Source;
    const string Fragment=Common+RingScene.Source;
}
