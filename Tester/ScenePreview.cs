using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace ByteBridge;
internal sealed partial class Worker {
    // This is a copy of the already verified image. Reducing the live preview must
    // never affect the render target, comparison, frame counter or measured FPS.
    long nextPreviewMs;
    MemoryStream? previewPng;
    char[]? previewLine;

    // A single private copy. If the encoder is busy, drop the preview,
    // never a verified frame or sensor check. No queue of stale bitmaps.
    byte[]? previewCopy;
    Task? encoding;
    void FinishPreview(){
        encoding?.GetAwaiter().GetResult();
        encoding=null;
        previewPng?.Dispose();
        previewPng=null;
        previewCopy=null;
        previewLine=null;
    }
    void Preview(byte[] pixels) {
        if(encoding is {IsCompleted:false})return;
        long now=Environment.TickCount64;
        if(now<nextPreviewMs)return;
        var memory=SystemMemory.Read();
        long free=Math.Min(memory.AvailableMiB,memory.CommitMiB);
        if(free<320)return;
        int source=pixels.Length==640*640*4?640:320;
        int size=free<512?160:free<1536?320:source;
        nextPreviewMs=now+(size==160?500:size==320?125:80);
        var copy=previewCopy??=new byte[pixels.Length];
        if(size==source)Buffer.BlockCopy(pixels,0,copy,0,pixels.Length);
        else {
            var input=MemoryMarshal.Cast<byte,uint>(pixels.AsSpan());
            var target=MemoryMarshal.Cast<byte,uint>(copy.AsSpan());
            int ratio=source/size;
            for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)target[y*size+x]=input[(y*source+x)*ratio];
        }
        encoding=Task.Run(()=>Encode(copy,size,now));
    }
    unsafe void Encode(byte[] pixels,int size,long now) {
        try {
            fixed(byte* ptr=pixels) {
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
            if(Environment.TickCount64-now>500||!Monitor.TryEnter(Output))return;
            try { Output.WriteLine(previewLine,0,length); }
            finally { Monitor.Exit(Output); }
        } catch(Exception e) when(e is ExternalException or IOException or ArgumentException or OutOfMemoryException) {
            // GDI+ encoding is optional. Do not lose the run on a preview failure.
            nextPreviewMs=now+5000;
        }
    }
}
