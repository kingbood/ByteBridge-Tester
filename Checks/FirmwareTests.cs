using ByteBridge;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

static class FirmwareTests {
    const string Id="VEN_1002&DEV_67DF&SUBSYS_12341462";
    static readonly FirmwarePci Target=new(0x1002,0x67df,0x12341462);
    static readonly FirmwareAddress Location=new(2,1,0);
    static void Check(bool ok,string detail){
        if(!ok)throw new Exception("VBIOS · "+detail);
    }
    static void U16(byte[] data,int offset,ushort value)=>BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset),value);
    static void U32(byte[] data,int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset),value);
    static void Sum(byte[] data,int slot){
        data[slot]=0;
        data[slot]=unchecked((byte)-data.Sum(x=>(int)x));
    }
    static byte[] Rom(bool last=true,bool efi=false){
        byte[] image=new byte[512];
        U16(image,0,0xaa55);image[2]=1;U16(image,24,32);
        "PCIR"u8.CopyTo(image.AsSpan(32));
        U16(image,36,Target.Vendor);U16(image,38,Target.Device);U16(image,42,24);
        image[47]=3;U16(image,48,1);
        if(efi){image[52]=3;U32(image,4,0xef1);U16(image,22,128);}
        if(last)image[53]=128;
        Sum(image,511);
        return image;
    }
    static byte[] Vfct(byte[] image,bool duplicate=false){
        var data=new byte[76+(28+image.Length)*(duplicate?2:1)];
        "VFCT"u8.CopyTo(data);
        U32(data,4,(uint)data.Length);U32(data,52,76);
        for(int p=76;p<data.Length;p+=28+image.Length){
            U32(data,p,Location.Bus);U32(data,p+4,Location.Device);U32(data,p+8,Location.Function);
            U16(data,p+12,Target.Vendor);U16(data,p+14,Target.Device);U32(data,p+16,Target.Subsystem!.Value);
            U32(data,p+24,(uint)image.Length);image.CopyTo(data,p+28);
        }
        Sum(data,9);
        return data;
    }
    public static void Run(){
        string pnp=@"PCI\"+Id+@"&REV_E7\4&16FF234&0&23";
        Check(GpuFirmwareData.IsInstance(pnp)&&GpuFirmwareData.Pci(pnp)==Target,"device identity");
        Check(!GpuFirmwareData.IsInstance(Id)&&!GpuFirmwareData.IsInstance(pnp+@"\other"),"reject non-instance");
        Check(GpuFirmwareData.Pci("VEN_1002&DEV_67DF&SUBSYS_00000000")?.Subsystem==null,"no board");
        Check(GpuFirmwareData.Version(Encoding.Unicode.GetBytes("Version 80.04.aB.00.01\0"))=="80.04.AB.00.01","registry binary");
        Check(GpuFirmwareData.VersionsAgree("80.04.AB.00.01","80.04.ab.00.01",null)==true,"matching revisions");
        Check(GpuFirmwareData.VersionsAgree("80.04.AB.00.01","80.04.AB.00.02")==false,"different revisions");
        Check(GpuFirmwareData.VersionsAgree("80.04.AB.00.01","113-ABC123-001")==null,"incomparable revisions");
        Check(GpuFirmwareData.VersionsAgree(null,"Unknown","00.00.00.00")==null,"missing revisions");
        var image=Rom();
        var result=GpuFirmwareData.Inspect(image,Target);
        Check(result is {StructureOk:true,ChecksumOk:true,Images:1}&&result.Sha256.Length==64,"legacy image");
        Check(GpuFirmwareData.Inspect(Rom(efi:true),Target) is {StructureOk:true,ChecksumOk:null},"EFI-only");
        Check(GpuFirmwareData.Inspect([..Rom(false),..Rom(efi:true)],Target) is {StructureOk:true,ChecksumOk:true,Images:2},"chain");
        var flipped=Rom();flipped[100]^=1;
        Check(GpuFirmwareData.Inspect(flipped,Target) is {StructureOk:true,ChecksumOk:false},"bad checksum");
        Check(!GpuFirmwareData.Inspect(image,Target with {Device=7}).StructureOk,"other device");
        Check(!GpuFirmwareData.Inspect(Rom(false),Target).StructureOk,"missing next member");
        Check(!GpuFirmwareData.Inspect([..image,..image],Target).StructureOk,"unexpected member");
        foreach(int slot in new[]{0,24,32,36,38,42,47,48,52}){
            var invalid=Rom();invalid[slot]^=255;
            Check(!GpuFirmwareData.Inspect(invalid,Target).StructureOk,"invalid ROM offset "+slot);
        }
        var table=Vfct(image);
        Check(GpuFirmwareData.FromVfct(table,Target,Location)?.SequenceEqual(image)==true,"ACPI image");
        Check(GpuFirmwareData.FromVfct(table,Target,Location with {Device=0})==null,"other bus address");
        Check(GpuFirmwareData.FromVfct(table,Target with {Subsystem=1},Location)==null,"other board");
        Check(GpuFirmwareData.FromVfct(Vfct(image,true),Target,Location)==null,"ambiguous table");
        table[9]^=1;
        Check(GpuFirmwareData.FromVfct(table,Target,Location)==null,"ACPI checksum");
        U32(table,100,uint.MaxValue);Sum(table,9);
        Check(GpuFirmwareData.FromVfct(table,Target,Location)==null,"oversized record");

        // Test the post-signature lookup separately. A local file with the
        // right digest is not a trusted reference without a signed release.
        byte[] catalog=JsonSerializer.SerializeToUtf8Bytes(new{schema=1,entries=new[]{new{pci=Id,bytes=image.Length,sha256=result.Sha256}}});
        Check(GpuFirmwareData.CompareCatalog(catalog,Target,result,image.Length)==true,"digest lookup");
        Check(GpuFirmwareData.CompareCatalog(catalog,Target,result with {Sha256=new string('a',64)},image.Length)==false,"unknown digest");
        Check(GpuFirmwareData.CompareCatalog(catalog,Target with {Subsystem=7},result,image.Length)==null,"unknown board");
        Check(GpuFirmwareData.CompareCatalog(catalog,Target,result with {ChecksumOk=false},image.Length)==null,"invalid image");
        bool denied=false;
        try{GpuFirmwareData.SignedReference("{}"u8.ToArray(),"",catalog,Target,result,image.Length);}
        catch(KeyNotFoundException){denied=true;}
        Check(denied,"unsigned catalog");
    }
}
