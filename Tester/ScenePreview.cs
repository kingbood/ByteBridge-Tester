using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace ByteBridge;
internal sealed partial class Worker {
    // This is a copy of the already verified image. Reducing the live preview must
    // never affect the render target, comparison, frame counter or measured FPS.
    long nextPreviewMs;
    MemoryStream? previewPng;
    char[]? previewLine;

    unsafe void Preview(byte[] pixels) {
        long now=Environment.TickCount64;
        if(now<nextPreviewMs)return;
        var memory=SystemMemory.Read();
        long free=Math.Min(memory.AvailableMiB,memory.CommitMiB);
        bool small=memory.TotalMiB<=4608||free<1536;
        nextPreviewMs=now+(free<512?500:small?250:0);
        int size=small?160:320;
        try {
            fixed(byte* ptr=pixels) {
                if(small) {
                    // Extract overwrites every pixel on the next verified pair.
                    uint* rgba=(uint*)ptr;
                    for(int y=0;y<160;y++)
                        for(int x=0;x<160;x++)rgba[y*160+x]=rgba[y*640+x*2];
                }
                using var image=new Bitmap(size,size,size*4,PixelFormat.Format32bppArgb,(nint)ptr);
                var stream=previewPng??=new MemoryStream();
                stream.SetLength(0);
                image.Save(stream,ImageFormat.Png);
            }
            // Base64 is JSON-safe. Reuse storage instead of allocating two large
            // strings on each frame (base64 and a second escaped JSON string).
            const string prefix="{\"type\":\"preview\",\"png\":\"";
            int bytes=(int)previewPng.Length;
            int length=prefix.Length+4*((bytes+2)/3)+2;
            if(previewLine==null||previewLine.Length<length)
                previewLine=new char[Math.Max(length,previewLine?.Length*2??0)];
            prefix.CopyTo(previewLine);
            Convert.ToBase64CharArray(previewPng.GetBuffer(),0,bytes,previewLine,prefix.Length);
            previewLine[length-2]='"';
            previewLine[length-1]='}';
            Output.WriteLine(previewLine,0,length);
        } catch(ExternalException) {
            // GDI+ encoding is optional. Do not lose the run on a preview failure.
            nextPreviewMs=now+5000;
        }
    }
}
