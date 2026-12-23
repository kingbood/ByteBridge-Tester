using System.Net.Http;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ByteBridge;

// Pinned to the standard installer referenced by pawnio.eu and Microsoft WinGet.
internal static class PawnPackage {
    const string Url="https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    const string Digest="1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    const int Size=3410960;
    static string Hash(Stream stream){
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    internal static async Task Download(string file,CancellationToken cancel){
#if NETFRAMEWORK
        // Legacy Framework hosts can default to TLS 1.0, which GitHub rejects.
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
#endif
        using var client=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=4}){
            MaxResponseContentBufferSize=Size,Timeout=TimeSpan.FromSeconds(60)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ByteBridge-Tester/1.6.53");
        using var response=await client.GetAsync(Url,cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var data=await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        using var bytes=new MemoryStream(data,false);
        if(data.Length!=Size||Hash(bytes)!=Digest)throw new InvalidDataException();
        using var target=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        await target.WriteAsync(data,0,data.Length,cancel).ConfigureAwait(false);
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
        if(stream.Length!=Size||Hash(stream)!=Digest)throw new InvalidDataException();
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
