using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;
public record UpdateFile(string Path,string Sha256,long Size);
public record UpdateManifest(string Channel,string Origin,string Version,string Notes,UpdateFile[] Files);
public static class Updates {
    // Anchor to the exact release workflow, branch and immutable GitHub IDs.
    // The TUF-verified public Sigstore root ships with the client. An installed
    // slot must remain independently verifiable even when GitHub is offline.
    const string Repo="https://github.com/kingbood/ByteBridge-Tester";
    const string Ref="refs/heads/beta-dx11";
    const string Signer=Repo+"/.github/workflows/beta.yml@"+Ref;
    static Sigstore.InMemoryTrustRootProvider Root(){
        using var stream=typeof(Updates).Assembly.GetManifestResourceStream("ByteBridge.SigstoreRoot")!;
        using var text=new StreamReader(stream);
        return new(Sigstore.TrustedRoot.Deserialize(text.ReadToEnd()));
    }
    static readonly Lazy<Sigstore.InMemoryTrustRootProvider> Trust=new(Root);
    static async Task Authenticate(byte[] data,string json){
        var policy=new Sigstore.VerificationPolicy{
            RequireTransparencyLog=true,
            RequireSignedCertificateTimestamps=true,
            CertificateIdentity=new Sigstore.CertificateIdentity{
                Issuer="https://token.actions.githubusercontent.com",
                SubjectAlternativeName=Signer,
                Extensions=new Sigstore.CertificateExtensionPolicy{
                    SourceRepositoryUri=Repo,SourceRepositoryRef=Ref,
                    SourceRepositoryIdentifier="1496818474",
                    SourceRepositoryOwnerIdentifier="149076030",
                    RunnerEnvironment="github-hosted"
                }
            }
        };
        var bundle=Sigstore.SigstoreBundle.Deserialize(json);
        if(bundle.MessageSignature==null)throw new CryptographicException();
        using var input=new MemoryStream(data,false);
        await new Sigstore.SigstoreVerifier(Trust.Value).VerifyStreamAsync(input,bundle,policy);
    }
    public static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static UpdateManifest Verify(byte[] envelope,string origin,string? channel=null) {
        if(envelope.Length>512*1024)throw new InvalidDataException();
        using var doc=JsonDocument.Parse(envelope);
        var data=doc.RootElement.GetProperty("payload").GetBytesFromBase64();
        var proof=doc.RootElement.GetProperty("bundle").GetRawText();
        try {Task.Run(()=>Authenticate(data,proof)).GetAwaiter().GetResult();}
        catch(Exception ex){throw new CryptographicException("Invalid release signature",ex);}
        var m=JsonSerializer.Deserialize<UpdateManifest>(data,JsonSerializerOptions.Web)!;
        if(m.Channel!="beta"||channel!=null&&m.Channel!=channel||m.Origin!=origin||
           !Version.TryParse(m.Version,out var v)||v.Build<0||v.Revision!=-1||m.Version!=v.ToString(3)||
           m.Notes.Length>1500||m.Files.Length is <1 or >1000||m.Files.Sum(x=>x.Size)>350_000_000)
            throw new InvalidDataException();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in m.Files) {
            if(file.Size is <0 or >100_000_000||file.Path.Length>170||!paths.Add(file.Path)||
               !Regex.IsMatch(file.Sha256,@"\A[a-f0-9]{64}\z")||
               file.Path.Split('/').Any(s=>!Regex.IsMatch(s,@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z")||s.EndsWith('.')))
                throw new InvalidDataException();
        }
        foreach(string name in new[]{"ByteBridge.exe","ByteBridge.dll","ui/index.html","ui/app.js"})
            if(!paths.Contains(name))throw new InvalidDataException();
        return m;
    }
    public static bool Complete(UpdateManifest m,string folder){
        if(new DirectoryInfo(folder).LinkTarget!=null)return false;
        var expected=m.Files.Select(f=>Path.Combine(folder,f.Path.Replace('/',Path.DirectorySeparatorChar))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        expected.Add(Path.Combine(folder,"release.json"));
        bool Walk(string dir){
            foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                if(item.LinkTarget!=null)return false;
                if(item is DirectoryInfo sub){if(!Walk(sub.FullName))return false;}
                else if(!expected.Contains(item.FullName))return false;
            }
            return true;
        }
        return Walk(folder)&&m.Files.All(f=>Matches(Path.Combine(folder,f.Path),f));
    }
    public static bool Matches(string path,UpdateFile f){
        var info=new FileInfo(path);
        if(!info.Exists||info.Length!=f.Size||info.LinkTarget!=null)return false;
        using var input=File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(input))==f.Sha256;
    }
    public static async Task Stage(UpdateManifest m,string current,string target,
        Func<string,CancellationToken,Task<Stream>> download,Action<int> progress,CancellationToken ct) {
        if(Directory.Exists(target))throw new IOException();
        Directory.CreateDirectory(target);
        long total=m.Files.Sum(f=>f.Size),done=0;
        var buffer=new byte[81920];
        foreach(var f in m.Files){
            ct.ThrowIfCancellationRequested();
            string src=Path.Combine(current,f.Path),dest=Path.Combine(target,f.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if(Matches(src,f)) File.Copy(src,dest);
            else {
                using var input=await download(f.Sha256,ct);
                using var zip=new GZipStream(input,CompressionMode.Decompress);
                using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write);
                long count=0;
                int n;
                while((n=await zip.ReadAsync(buffer,ct))>0){
                    count+=n;
                    if(count>f.Size)throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0,n),ct);
                }
            }
            if(!Matches(dest,f))throw new InvalidDataException();
            done+=f.Size;
            progress((int)(done*100/total));
        }
    }
}
