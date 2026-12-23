using System.Runtime.InteropServices;
namespace ByteBridge;

// Worker-thread-only window. Never draw into the desktop or use a swap interval.
internal sealed unsafe class GlContext:IDisposable {
    nint window,dc,rc,lib;
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern nint CreateWindowExW(uint ex,string kind,string name,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32")] static extern nint GetDC(nint window);
    [DllImport("user32")] static extern int ReleaseDC(nint window,nint dc);
    [DllImport("user32")] static extern int DestroyWindow(nint window);
    [DllImport("gdi32")] static extern int ChoosePixelFormat(nint dc,byte* format);
    [DllImport("gdi32")] static extern int SetPixelFormat(nint dc,int index,byte* format);
    [DllImport("opengl32")] static extern nint wglCreateContext(nint dc);
    [DllImport("opengl32")] static extern int wglMakeCurrent(nint dc,nint rc);
    [DllImport("opengl32")] static extern int wglDeleteContext(nint rc);
    [DllImport("opengl32",ExactSpelling=true)] static extern nint wglGetProcAddress(string name);
    [DllImport("OpenCL",ExactSpelling=true)] static extern int clGetDeviceInfo(nint device,uint key,nuint n,nint* data,nuint* actual);
    [DllImport("OpenCL",ExactSpelling=true)] static extern nint clGetExtensionFunctionAddressForPlatform(nint platform,string name);
    [DllImport("OpenCL",ExactSpelling=true)] static extern nint clGetExtensionFunctionAddress(string name);
    public nint Get(string name){
        var p=wglGetProcAddress(name);
        if(p is 0 or 1 or 2 or 3 or -1)NativeLibrary.TryGetExport(lib,name,out p);
        return p!=0?p:throw new Stop("Драйвер не поддерживает OpenGL 3.3 · "+name);
    }
    public GlContext(Card card,Report r){
        try{
            lib=NativeLibrary.Load("opengl32.dll",typeof(GlContext).Assembly,DllImportSearchPath.System32);
            if(card.Id==0)throw new Stop("OpenGL · нет устройства OpenCL для проверки привязки.");
            window=CreateWindowExW(0,"STATIC","ByteBridge GL",0x80000000,card.DisplayX,card.DisplayY,8,8,0,0,0,0);
            if(window==0||(dc=GetDC(window))==0)throw new Stop("Не удалось открыть окно OpenGL.");
            byte* fmt=stackalloc byte[40];new Span<byte>(fmt,40).Clear();
            fmt[0]=40;fmt[2]=1;fmt[4]=0x24;fmt[9]=32;fmt[23]=24;
            int pixel=ChoosePixelFormat(dc,fmt);
            if(pixel==0||SetPixelFormat(dc,pixel,fmt)==0||(rc=wglCreateContext(dc))==0||wglMakeCurrent(dc,rc)==0)
                throw new Stop("Не удалось создать контекст OpenGL. Проверьте драйвер видеокарты.");
            var info=(delegate* unmanaged[Stdcall]<uint,nint>)Get("glGetString");
            string renderer=Marshal.PtrToStringAnsi(info(0x1F01))??"";
            r.Field("OpenGL · адаптер",renderer);
            string version=Marshal.PtrToStringAnsi(info(0x1F02))??"";
            r.Field("OpenGL · версия",version);
            // A vendor name alone cannot identify the active Optimus adapter.
            nint platform=0,device=0;
            nuint len=0;
            if(clGetDeviceInfo(card.Id,0x1031,(nuint)sizeof(nint),&platform,null)==0&&platform!=0){
                nint ptr=0;
                try{ptr=clGetExtensionFunctionAddressForPlatform(platform,"clGetGLContextInfoKHR");}
                catch(EntryPointNotFoundException){}
                if(ptr==0)ptr=clGetExtensionFunctionAddress("clGetGLContextInfoKHR");
                if(ptr!=0){
                    nint* props=stackalloc nint[]{0x1084,platform,0x2008,rc,0x200B,dc,0};
                    var query=(delegate* unmanaged[Stdcall]<nint*,uint,nuint,nint*,nuint*,int>)ptr;
                    if(query(props,0x2006,(nuint)sizeof(nint),&device,&len)!=0||len!=(nuint)sizeof(nint))device=0;
                }
            }
            if(device==0||device!=card.Id)
                throw new Stop($"OpenGL выбрал «{renderer}». Совпадение с {card.Name} не подтверждено. В параметрах графики Windows выберите для ByteBridge.exe нужную видеокарту, если она доступна, и перезапустите приложение.");
            if(!Version.TryParse(version.Split(' ')[0],out var supported)||supported<new Version(3,3))
                throw new Stop("Драйвер не подтвердил OpenGL 3.3 для выбранной видеокарты.");
            r.Field("Привязка OpenGL","CL_CURRENT_DEVICE_FOR_GL_CONTEXT_KHR");
        }catch{Dispose();throw;}
    }
    public void Dispose(){
        if(rc!=0){wglMakeCurrent(0,0);wglDeleteContext(rc);rc=0;}
        if(dc!=0){ReleaseDC(window,dc);dc=0;}
        if(window!=0){DestroyWindow(window);window=0;}
        if(lib!=0){NativeLibrary.Free(lib);lib=0;}
    }
}
