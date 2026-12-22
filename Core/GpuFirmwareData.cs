using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

public readonly record struct FirmwarePci(ushort Vendor,ushort Device,uint? Subsystem){
    public override string ToString()=>$"VEN_{Vendor:X4}&DEV_{Device:X4}"+(Subsystem is uint sub?$"&SUBSYS_{sub:X8}":"");
}
public readonly record struct FirmwareAddress(uint Bus,uint Device,uint Function);
public sealed record FirmwareImage(bool StructureOk,bool? ChecksumOk,int Images,string Sha256);

// No flash operations. Identification, a cached firmware image, and a match
// against a signed catalog are separate observations with different meanings.
public static class GpuFirmwareData {
    public const int MaxImage=4*1024*1024, MaxTable=16*1024*1024;
    public const string CatalogPath="firmware/vbios.json";
    const RegexOptions Options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    const string Name=@"VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})(?:&SUBSYS_([0-9A-F]{8}))?(?:&REV_[0-9A-F]{2})?";
    public static bool IsInstance(string? pnp)=>pnp is { Length:<=300 }&&
        Regex.IsMatch(pnp,@"\APCI\\"+Name+@"\\[A-Z0-9_&-]{1,120}\z",Options);
    public static FirmwarePci? Pci(string? text){
        if(text==null||text.Length>300)return null;
        var m=Regex.Match(text,@"\A(?:PCI\\)?"+Name+@"(?:\\[A-Z0-9_&-]{1,120})?\z",Options);
        if(!m.Success)return null;
        ushort vendor=Convert.ToUInt16(m.Groups[1].Value,16),device=Convert.ToUInt16(m.Groups[2].Value,16);
        if(vendor is 0 or 65535||device is 0 or 65535)return null;
        uint sub=m.Groups[3].Success?Convert.ToUInt32(m.Groups[3].Value,16):0;
        return new(vendor,device,sub is 0 or uint.MaxValue?null:sub);
    }

    // Only compare recognized revision formats. A Windows description, a
    // board name and a driver version are not alternative VBIOS revisions.
    public static string? Version(object? source){
        string? text=source switch{
            string s when s.Length<=512=>s,
            byte[] b when b.Length is >1 and <=1024=>b[1]==0?Encoding.Unicode.GetString(b):Encoding.ASCII.GetString(b),
            _=>null
        };
        if(text==null)return null;
        text=text.Split('\0',2)[0].Trim();
        var m=Regex.Match(text,@"(?<![\w.-])(?:[0-9A-F]{1,4}(?:\.[0-9A-F]{1,4}){3,5}|113-[A-Z0-9]{3,20}-[A-Z0-9]{1,12})(?![\w.-])",Options);
        if(!m.Success||m.Value.All(c=>c is '0' or '.'))return null;
        return m.Value.ToUpperInvariant();
    }
    public static bool? VersionsAgree(params string?[] versions){
        var groups=versions.Select(s=>Version(s)).OfType<string>()
            .GroupBy(s=>s.StartsWith("113-",StringComparison.Ordinal)).Where(g=>g.Count()>1).ToArray();
        return groups.Length==0?null:groups.All(g=>g.Distinct().Count()==1);
    }

    static ushort U16(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(b[offset..]);
    static uint U32(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(b[offset..]);
    static bool Checksum(ReadOnlySpan<byte> bytes){
        uint sum=0;
        foreach(byte b in bytes)sum=unchecked(sum+b);
        return (sum&255)==0;
    }

    // The AMD ACPI VFCT table contains firmware supplied by the platform.
    // Accept only one entry matching the complete bus/device/function and
    // board IDs. Never treat this copy as a direct read of the flash chip.
    public static byte[]? FromVfct(ReadOnlySpan<byte> table,FirmwarePci target,FirmwareAddress address){
        if(target.Vendor!=0x1002||target.Subsystem==null||address.Bus>255||address.Device>31||address.Function>7||
           table.Length is <76 or >MaxTable||!table[..4].SequenceEqual("VFCT"u8)||U32(table,4)!=table.Length||
           !Checksum(table))return null;
        uint start=U32(table,52),end=U32(table,56);
        if(end==0)end=(uint)table.Length;
        if(start<76||start>=end||end>table.Length)return null;
        int offset=(int)start,found=0,size=0;
        while(offset<end){
            if(end-offset<28)return null;
            var header=table[offset..];
            uint length=U32(header,24);
            offset+=28;
            if(length>end-offset)return null;
            if(U32(header,0)==address.Bus&&U32(header,4)==address.Device&&U32(header,8)==address.Function&&
               U16(header,12)==target.Vendor&&U16(header,14)==target.Device&&U32(header,16)==target.Subsystem){
                if(found!=0||length is 0 or >MaxImage)return null;
                found=offset;size=(int)length;
            }
            offset+=(int)length;
        }
        return found==0?null:table.Slice(found,size).ToArray();
    }

    static bool DeviceMatches(ReadOnlySpan<byte> pcir,int header,ushort device){
        if(U16(pcir,6)==device)return true;
        // PCI firmware 3.x can list compatible IDs relative to PCIR.
        if(pcir[12]<3)return false;
        int offset=U16(pcir,8);
        if(offset<header||(offset&1)!=0)return false;
        bool match=false;
        while(offset+2<=pcir.Length){
            ushort id=U16(pcir,offset);
            if(id==0)return match;
            if(id==device)match=true;
            offset+=2;
        }
        return false;
    }

    // Validate every member of a chained expansion ROM. The legacy checksum
    // covers the initial x86 image only. EFI-only images have no such claim.
    public static FirmwareImage Inspect(byte[] image,FirmwarePci target){
        if(image.Length is 0 or >MaxImage)throw new ArgumentOutOfRangeException(nameof(image));
        string hash=Updates.Hash(image);
        FirmwareImage bad=new(false,null,0,hash);
        var remaining=image.AsSpan();
        bool? checksum=null;
        int images=0;
        while(remaining.Length>=512&&images<128){
            if(U16(remaining,0)!=0xaa55)return bad;
            int pointer=U16(remaining,24);
            if(pointer<26||pointer%4!=0||pointer+24>remaining.Length)return bad;
            var pcir=remaining[pointer..];
            if(!pcir[..4].SequenceEqual("PCIR"u8))return bad;
            int size=U16(pcir,16)*512,header=U16(pcir,10);
            if(size==0||size>remaining.Length||header%4!=0||header<(pcir[12]>=3?28:24)||pointer+header>size||
               pcir[15]!=3||U16(pcir,4)!=target.Vendor||!DeviceMatches(pcir[..(size-pointer)],header,target.Device))return bad;
            if(pcir[20]==0){
                int initial=remaining[2]*512;
                if(initial==0||initial>size)return bad;
                checksum=checksum!=false&&Checksum(remaining[..initial]);
            }else if(pcir[20]==3){
                int initial=U16(remaining,2)*512,entry=U16(remaining,22);
                if(U32(remaining,4)!=0xef1||initial==0||initial>size||entry<26||entry>=initial||U16(remaining,12)>1)return bad;
            }else return bad;
            images++;
            bool last=(pcir[21]&128)!=0;
            remaining=remaining[size..];
            if(last){
                // ROM containers may include erased space. The digest covers
                // the entire container, including every padding byte.
                if(remaining.Length>0&&remaining.IndexOfAnyExcept((byte)0,(byte)255)>=0)return bad;
                return new(true,checksum,images,hash);
            }
        }
        return bad;
    }

    // A reference is authoritative only if its bytes are listed by the
    // application's existing offline Sigstore release verification policy.
    // schema=1, entries=[{pci:"VEN_....&DEV_....&SUBSYS_........",bytes,sha256}].
    // Keep comparisons board-specific. A catalog miss is not a counterfeit verdict.
    public static bool? SignedReference(byte[] envelope,string origin,byte[] catalog,FirmwarePci gpu,FirmwareImage image,int size){
        var manifest=Updates.Verify(envelope,origin);
        var item=manifest.Files.SingleOrDefault(f=>f.Path==CatalogPath);
        if(item==null||item.Size!=catalog.Length||item.Sha256!=Updates.Hash(catalog))throw new InvalidDataException();
        return CompareCatalog(catalog,gpu,image,size);
    }
    internal static bool? CompareCatalog(byte[] catalog,FirmwarePci gpu,FirmwareImage image,int size){
        if(gpu.Subsystem==null||!image.StructureOk||image.ChecksumOk==false)return null;
        using var doc=JsonDocument.Parse(catalog);
        var root=doc.RootElement;
        if(root.GetProperty("schema").GetInt32()!=1)throw new InvalidDataException();
        bool known=false,match=false;
        foreach(var entry in root.GetProperty("entries").EnumerateArray()){
            if(!string.Equals(entry.GetProperty("pci").GetString(),gpu.ToString(),StringComparison.OrdinalIgnoreCase))continue;
            string? digest=entry.GetProperty("sha256").GetString();
            int bytes=entry.GetProperty("bytes").GetInt32();
            if(digest==null||!Regex.IsMatch(digest,@"\A[a-f0-9]{64}\z")||bytes is <=0 or >MaxImage)
                throw new InvalidDataException();
            known=true;
            if(bytes==size&&digest==image.Sha256)match=true;
        }
        return known?match:null;
    }
}
