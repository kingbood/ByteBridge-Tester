using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ByteBridge;

// Pinned to the standard installer referenced by pawnio.eu and Microsoft WinGet.
internal static class PawnPackage {
    const string Url="https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    const string Digest="1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    const int Size=3410960;
    internal static async Task Download(string file,CancellationToken cancel){
        using var client=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=4}){
            MaxResponseContentBufferSize=Size,Timeout=TimeSpan.FromSeconds(60)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ByteBridge-Tester/1.6.10");
        var data=await client.GetByteArrayAsync(Url,cancel);
        if(data.Length!=Size||Convert.ToHexString(SHA256.HashData(data))!=Digest)throw new InvalidDataException();
        await using var target=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        await target.WriteAsync(data,cancel);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoW {
        public uint Size;
        public IntPtr Path,Handle,Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public uint Size;
        public IntPtr Policy,Sip;
        public uint UI,Revocation,Choice;
        public IntPtr File;
        public uint Action;
        public IntPtr State,Url;
        public uint Flags,Context;
        public IntPtr Settings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData data);

    // Keep the verified file locked against writes/deletion through process exit.
    internal static unsafe void Verify(FileStream stream){
        stream.Position=0;
        if(stream.Length!=Size||Convert.ToHexString(SHA256.HashData(stream))!=Digest)throw new InvalidDataException();
        stream.Position=0;
        var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        fixed(char* path=stream.Name){
            var file=new FileInfoW{Size=(uint)sizeof(FileInfoW),Path=(IntPtr)path,Handle=stream.SafeFileHandle.DangerousGetHandle()};
            // No trust prompts. Check revocation through the chain except the root.
            var trust=new TrustData{Size=(uint)sizeof(TrustData),UI=2,Choice=1,File=(IntPtr)(&file),Flags=0x80,Action=1};
            try{
                if(WinVerifyTrust(new IntPtr(-1),ref action,ref trust)!=0)throw new CryptographicException();
            }finally{
                trust.Action=2;
                WinVerifyTrust(new IntPtr(-1),ref action,ref trust);
                GC.KeepAlive(stream);
            }
        }
    }
}
