namespace ByteBridge;

internal sealed unsafe partial class DirectXStress {
    // IDXGIOutput coordinates are a hint for WGL, never proof of selection.
    struct DisplayOutput {
        public fixed char Name[32];
        public int Left,Top,Right,Bottom,Attached,Rotation;
        public nint Monitor;
    }
    static (int X,int Y) OutputAnchor(nint adapter){
        for(uint i=0;i<32;i++){
            nint output=0;
            try{
                if(((delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Slot(adapter,7))(adapter,i,&output)<0||output==0)break;
                DisplayOutput desc=default;
                if(((delegate* unmanaged[Stdcall]<nint,DisplayOutput*,int>)Slot(output,7))(output,&desc)>=0&&desc.Attached!=0)
                    return (desc.Left,desc.Top);
            }finally{Release(output);}
        }
        return default;
    }
    static (int? Bus,int? Device,int? Function,int? Count,uint? Type) Location(uint low,int high){
        try{
            OpenAdapter adapter=new(){Low=low,High=high};
            if(D3DKMTOpenAdapterFromLuid(&adapter)!=0)return default;
            try{
                uint count=0;
                QueryInfo query=new(){Handle=adapter.Handle,Type=30,Data=&count,Size=sizeof(uint)};
                int? physical=D3DKMTQueryAdapterInfo(&query)==0?(int)count:null;
                uint flags=0;
                query=new(){Handle=adapter.Handle,Type=15,Data=&flags,Size=sizeof(uint)};
                uint? type=D3DKMTQueryAdapterInfo(&query)==0?flags:null;
                AdapterAddress address=default;
                query=new(){Handle=adapter.Handle,Type=6,Data=&address,Size=(uint)sizeof(AdapterAddress)};
                if(D3DKMTQueryAdapterInfo(&query)!=0||address.Bus>255||address.Device>31||address.Function>7)
                    return (null,null,null,physical,type);
                return ((int)address.Bus,(int)address.Device,(int)address.Function,physical,type);
            }finally{D3DKMTCloseAdapter(&adapter.Handle);}
        }catch(EntryPointNotFoundException){return default;}
    }
    internal static PhysicalGpu[] PhysicalAdapters(Card[] cards){
        static void Check(int hr,string op){
            if(hr<0)throw new Stop($"DXGI · {op} (0x{hr:X8}).");
        }
        Guid iid=new("770aae78-f26f-4dba-a829-253c83d1b387");
        nint factory=0;
        var devices=new List<PhysicalGpu>();
        try{
            Check(CreateDXGIFactory1(&iid,&factory),"DXGI");
            var enumerate=(delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Slot(factory,12);
            for(uint index=0;index<128;index++){
                nint current=0;
                try{
                    int hr=enumerate(factory,index,&current);
                    if((uint)hr==0x887a0002)break;
                    Check(hr,"EnumAdapters1");
                    AdapterDesc desc=default;
                    Check(((delegate* unmanaged[Stdcall]<nint,AdapterDesc*,int>)Slot(current,10))(current,&desc),"GetDesc1");
                    long id=((long)desc.High<<32)|desc.Low;
                    if(id==0||(desc.Flags&3)!=0)continue;
                    var pci=Location(desc.Low,desc.High);
                    var output=OutputAnchor(current);
                    var interop=new List<nint>();
                    foreach(var card in cards){
                        if(card.Vendor==desc.Vendor&&card.Luid==null&&(card.Bus==null||pci.Bus==null)&&
                           OpenCl.SharesAdapter(card,current))interop.Add(card.Id);
                    }
                    devices.Add(new PhysicalGpu(id,new string(desc.Description,0,128).TrimEnd('\0',' '),desc.Vendor,desc.Device,
                        desc.Subsystem,(long)(desc.DedicatedVideo>>20),(long)(desc.Shared>>20),
                        pci.Bus,pci.Device,pci.Function,desc.Flags,pci.Count){
                        Interop=interop.ToArray(),X=output.X,Y=output.Y,AdapterType=pci.Type
                    });
                }finally{Release(current);}
            }
        }finally{Release(factory);}
        return devices.ToArray();
    }
    void ConfirmDevice(){
        if(device==0)throw new Stop("Direct3D 11 · нет устройства.");
        nint dxgi=0,adapter=0;
        Guid iid=new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); // IDXGIDevice
        try{
            Check(((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)Slot(device,0))(device,&iid,&dxgi),"IDXGIDevice");
            Check(((delegate* unmanaged[Stdcall]<nint,nint*,int>)Slot(dxgi,7))(dxgi,&adapter),"GetAdapter");
            // GetDesc uses the same prefix as GetDesc1 through AdapterLuid.
            AdapterDesc actual=default;
            Check(((delegate* unmanaged[Stdcall]<nint,AdapterDesc*,int>)Slot(adapter,8))(adapter,&actual),"GetDesc");
            GpuSelection.Confirm(Luid,((long)actual.High<<32)|actual.Low,"Direct3D 11");
            if(!MatchesPci(PciId,actual.Vendor,actual.Device,actual.Subsystem))
                throw new Stop("Direct3D 11 · изменился идентификатор PCI.",protection:true);
        }finally{Release(adapter);Release(dxgi);}
    }
}
