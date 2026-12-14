using System.Drawing.Imaging;
namespace ByteBridge;
internal sealed partial class Worker {
    // Only the checked torus is shown. Background pixels encode frame/position signatures.
    static unsafe void Preview(byte[] pixels) {
        fixed(byte* ptr=pixels) {
            using var image=new Bitmap(320,320,1280,PixelFormat.Format32bppArgb,(nint)ptr);
            using var stream=new MemoryStream();
            image.Save(stream,ImageFormat.Png);
            Send(new{type="preview",png=Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length)});
        }
    }
}
