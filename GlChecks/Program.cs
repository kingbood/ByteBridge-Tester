using ByteBridge;
using System.Runtime.InteropServices;
using System.Diagnostics;

// Surfaceless Mesa test only. Production is Windows WGL with adapter binding.
unsafe class Program {
    const string Lib="libEGL.so.1";
    [DllImport(Lib)] static extern nint eglGetDisplay(nint d);
    [DllImport(Lib)] static extern int eglInitialize(nint d,int* a,int* b);
    [DllImport(Lib)] static extern int eglBindAPI(int api);
    [DllImport(Lib)] static extern int eglChooseConfig(nint d,int* attributes,nint* cfg,int count,int* found);
    [DllImport(Lib)] static extern nint eglCreateContext(nint d,nint cfg,nint share,int* attrs);
    [DllImport(Lib)] static extern int eglMakeCurrent(nint d,nint w,nint r,nint gl);
    [DllImport(Lib)] static extern nint eglGetProcAddress(string name);
    static void Main(){
        nint d=eglGetDisplay(0),cfg=0;int found=0;
        int* attrs=stackalloc int[]{0x3033,1,0x3040,8,0x3038};
        if(eglInitialize(d,null,null)==0||eglBindAPI(0x30a2)==0||
           eglChooseConfig(d,attrs,&cfg,1,&found)==0||found!=1)throw new Exception("No EGL context");
        nint context=eglCreateContext(d,cfg,0,null);
        if(context==0||eglMakeCurrent(d,0,0,context)==0)throw new Exception("No GL context");
        var r=new Report(new Plan("gpu",120){RenderWidth=640,GpuMode=2,Flow99=true,Level=1});
        foreach(string key in new[]{"dxNoWorkSleepSec","dxFullSleepSec","dxBudgetSleepSec","dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})r.Results[key]=0;
        int previews=0;
        var gl=new GlFlight(r,eglGetProcAddress,buf=>{
            if(buf.Length!=320*320*4||buf[3]!=0||!buf.Any(b=>b!=0))throw new Exception("Preview");
            previews++;
        },320);
        var timer=Stopwatch.StartNew();
        var v=r.Results;
        while(previews<1&&timer.Elapsed.TotalSeconds<10)gl.Warmup(1,false,true,true);
        while(!gl.Warmup(0,true,false,false)){}
        if(v["dxFrames"]!=0||previews==0)throw new Exception("Warmup credited");
        for(int i=0;i<5;i++)if(!gl.Pump(0,false,96,false,false).Empty)throw new Exception("Work at rest");
        int pairs=0;
        while(true){
            if(timer.Elapsed.TotalSeconds>20)throw new Exception("Deadline");
            bool drain=pairs>=6;
            var tick=gl.Pump(1,true,96,drain,true);
            if(tick.Verified)pairs++;
            if(drain&&tick.Empty)break;
        }
        if(v["dxFrames"]!=pairs||v["dxPixels"]!=pairs*640*360||v["dxErrors"]!=0||v["dxQueueDepth"]>2||v["dxStressDraws"]<1)
            throw new Exception("Credit mismatch");
        Console.WriteLine($"GL checked {pairs} pairs, {v["dxStressDraws"]} extra draws, {previews} previews");
    }
}
