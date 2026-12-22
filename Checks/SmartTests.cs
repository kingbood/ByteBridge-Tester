using ByteBridge;
using System.Buffers.Binary;

// Synthetic Windows replies and SMART pages only. No device I/O.
public static class SmartTests {
    public static void Run() {
        int count=0;
        void Require(bool ok,string key) {
            if(!ok)throw new Exception("SMART · "+key);
            count++;
        }
        void Refuse(Action action,string expected) {
            try {action();}
            catch(Stop ex){Require(ex.Message.Contains(expected),expected+" / "+ex.Message);return;}
            throw new Exception("SMART should reject · "+expected);
        }
        static void Set(byte[] a,int i,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(i),value);
        static uint Get(byte[] a,int i)=>BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(i));
        Require(SmartIdentity.MatchWindows(2,"ABC-799",123,"2","ABC-799","123"),"matches");
        Require(!SmartIdentity.MatchWindows(2,"ABC-799",123,"3","ABC-799","123"),"other number");
        Require(!SmartIdentity.MatchWindows(2,"ABC-799",123,"2","ABC-799","122"),"other size");
        Require(!SmartIdentity.MatchWindows(2,"ABC-799",123,"2","ABC-798","123"),"other serial");
        Require(SmartIdentity.MatchWindows(2,null,123,"2","UNKNOWN","123"),"unknown serial");
        Require(!SmartIdentity.MatchWindows(2,null,123,"2","UNKNOWN",null),"insufficient identifiers");
        Require(SmartIdentity.SameSerial(" ABCD75 ","BADC57",true)==true,"ATA swapped words");
        string encoded=Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes("BADC57".PadRight(20)));
        Require(SmartIdentity.SameSerial(encoded,"ABCD75",true)==true,"padded ATA hex");
        Require(SmartIdentity.SameSerial(encoded,"ABCD75",false)==false,"NVMe exact");
        Require(SmartIdentity.SameSerial("ABCD75","BADC57",false)==false,"NVMe no swapping");
        Require(SmartIdentity.SameSerial("ABC-799","0000000000",true)==null,"placeholder serial");
        byte[] drive=new byte[12];
        Set(drive,0,7);Set(drive,4,3);
        Require(SmartIdentity.IsPhysicalDrive(drive,3)&&!SmartIdentity.IsPhysicalDrive(drive,4),"device number");
        Set(drive,8,1);
        Require(!SmartIdentity.IsPhysicalDrive(drive,3)&&!SmartIdentity.IsPhysicalDrive(drive.AsSpan(0,8),3),"not a partition");
        byte[] info=new byte[64];
        Set(info,0,40);Set(info,4,64);Set(info,24,44);Set(info,28,11);
        "ABC-799\0"u8.CopyTo(info.AsSpan(44));
        Require(SmartIdentity.Descriptor(info)==(11u,"ABC-799"),"descriptor serial");
        Set(info,24,uint.MaxValue);
        Require(SmartIdentity.Descriptor(info).Serial==null,"no serial");
        Set(info,24,64);
        Refuse(()=>SmartIdentity.Descriptor(info),"дескриптор");
        Set(info,24,63);info[63]=55;
        Refuse(()=>SmartIdentity.Descriptor(info),"дескриптор");
        Refuse(()=>SmartIdentity.Descriptor(info.AsSpan(0,32)),"дескриптор");
        byte[] failure=new byte[516];
        failure[4]=1;
        Require(!SmartIdentity.PredictFailure(failure),"no interpretation of vendor bytes");
        failure[1]=0x20;
        Require(SmartIdentity.PredictFailure(failure),"nonzero Windows failure prediction");
        Refuse(()=>SmartIdentity.PredictFailure(failure.AsSpan(0,515)),"прогноз");

        var ata=new AtaThresholds([(5,10),(194,0),(231,3)]);
        var dropped=ata.Missing([(5,0,100),(194,0,33),(231,0,72)],out var margin);
        Require(dropped.Count==2&&margin.HasValue&&margin.Value.Id==231&&margin.Value.Points==69,"normalized margin");
        Refuse(()=>ata.Missing([(5,0,10),(231,0,95)]),"Предупреждение");
        Refuse(()=>new AtaThresholds([(5,0),(5,10)]),"Дублируются");
        Refuse(()=>ata.Missing([(5,0,90),(231,0,90),(194,10,90)]),"Изменились");
        Require(SmartTrend.KingstonLife(true,true,0xE7,[92,0,0,0,0,0],92)==92,"SA400 E7 matches decoded Life");
        Require(SmartTrend.KingstonLife(true,true,0xE7,[0],0)==0,"SA400 zero is reported");
        Require(SmartTrend.KingstonLife(false,true,0xE7,[92],92)==null,"not an SA400 profile");
        Require(SmartTrend.KingstonLife(true,false,0xE7,[92],92)==null,"unknown E7 interpretation");
        Require(SmartTrend.KingstonLife(true,true,0xE8,[92],92)==null,"different attribute");
        Require(SmartTrend.KingstonLife(true,true,0xE7,[92],91)==null,"inconsistent Life");
        Require(SmartTrend.KingstonLife(true,true,0xE7,[92],null)==null,"no vendor estimate");
        Require(SmartTrend.KingstonLife(true,true,0xE7,[101],101)==null,"invalid percentage");
        Require(SmartTrend.KingstonLife(true,true,0xE7,[],0)==null,"missing payload");

        var reply=NvmeHealth.Query();
        Require(reply.Length==560&&Get(reply,0)==50&&Get(reply,8)==3&&Get(reply,12)==2&&
                Get(reply,16)==2&&Get(reply,24)==40&&Get(reply,28)==512,"NVMe query layout");
        Set(reply,0,48);Set(reply,4,48);
        Refuse(()=>NvmeHealth.Parse(reply,out _),"резерве");
        int p=48;
        Set(reply,p+1,303);
        reply[p+3]=94;reply[p+4]=10;reply[p+5]=68;
        int n=0;
        for(int i=32;i<=176;i+=16)Set(reply,p+i,(uint)++n);
        Set(reply,p+32,2097152);Set(reply,p+48,1048576);Set(reply,p+160,0);
        Set(reply,p+192,7);Set(reply,p+196,2);
        reply[p+200]=0x33;reply[p+201]=1;
        reply[p+214]=0x3B;reply[p+215]=1;
        var sample=NvmeHealth.Parse(reply,out double? temp);
        Require(temp==30&&sample["nvmeSensorMaxC"]==42,"composite and optional sensors");
        Require(sample["hostReadsGiB"]==1000&&sample["hostWritesGiB"]==500,"1000 units of 512 bytes");
        Require(sample["powerOnHours"]==7&&sample["powerCycles"]==6&&sample["unsafeShutdowns"]==8,"lifetime counters");
        Require(sample["nvmeBusyMinutes"]==5&&sample["nvmeHostReadCommands"]==3&&sample["nvmeHostWriteCommands"]==4,"commands");
        Require(sample["nvmeWarningMinutes"]==7&&sample["nvmeCriticalMinutes"]==2&&sample["nvmeErrorLogEntries"]==10,"time and log");
        Require(sample["percentageUsed"]==68&&sample["availableSpare"]==94&&sample["spareThreshold"]==10,"wear");
        Refuse(()=>NvmeHealth.Parse(reply.AsSpan(0,559),out _),"неполная");
        Set(reply,24,uint.MaxValue);
        Refuse(()=>NvmeHealth.Parse(reply,out _),"неполная");
        Set(reply,24,40);Set(reply,8,2);
        Refuse(()=>NvmeHealth.Parse(reply,out _),"формат");
        Set(reply,8,3);reply[p+168]=1;
        Refuse(()=>NvmeHealth.Parse(reply,out _),"слишком велик");
        reply[p+168]=0;reply[p+3]=101;
        Refuse(()=>NvmeHealth.Parse(reply,out _),"резерве");
        reply[p+3]=94;reply[p+5]=255;reply[p+1]=reply[p+2]=0;
        var worn=NvmeHealth.Parse(reply,out double? missingTemp);
        Require(missingTemp==null&&worn["percentageUsed"]==255,"exhausted endurance not clipped, no synthetic temperature");
        Refuse(()=>SmartTrend.Check(worn,true,true,true,null),"ресурс");
        Refuse(()=>SmartTrend.Check(new Dictionary<string,double>{{"ataLifeRemainingPct",92},{"percentageUsed",79}},
            true,false,true,0),"расхода");
        SmartTrend.Check(new Dictionary<string,double>{{"ataLifeRemainingPct",92},{"percentageUsed",8}},true,false,true,0);

        var values=new Dictionary<string,double>();
        SmartTrend.Observe(values,sample,3,2);
        SmartTrend.Check(values,true,true,true,0);
        Require(!values.ContainsKey("mediaErrorsDelta"),"one poll cannot prove a delta");
        sample["nvmeErrorLogEntries"]+=3;
        sample["availableSpare"]--;
        sample.Remove("nvmeSensorMaxC");
        SmartTrend.Observe(values,sample,3,2);
        SmartTrend.Check(values,true,true,true,0);
        Require(values["nvmeErrorLogEntriesDelta"]==3&&values["spareLost"]==1&&
                values["mediaErrorsDelta"]==0&&!values.ContainsKey("nvmeSensorMaxC"),"deltas and missing optional sensor");
        var resumed=new Dictionary<string,double>(values);
        sample["nvmeErrorLogEntries"]++;
        SmartTrend.Observe(resumed,sample,3,2);
        Require(resumed["nvmeErrorLogEntriesDelta"]==4,"resume baseline");
        Refuse(()=>SmartTrend.Observe(resumed,sample,2,2),"источник");
        Refuse(()=>SmartTrend.Observe(resumed,sample,3,1),"источник");
        sample["mediaErrors"]=1;
        SmartTrend.Observe(resumed,sample,3,2);
        Refuse(()=>SmartTrend.Check(resumed,true,true,true,null),"неисправимые");
        Require(resumed["mediaErrorsDelta"]==1,"failed measurements retained");
        sample.Remove("mediaErrors");
        Refuse(()=>SmartTrend.Observe(resumed,sample,3,2),"Пропал");
        Require(!resumed.ContainsKey("mediaErrors")&&!resumed.ContainsKey("mediaErrorsDelta"),"no stale count");
        Refuse(()=>SmartTrend.Check(new Dictionary<string,double>{{"windowsPredictFailure",1}},true,false,true,0),"прогноз");
        Refuse(()=>SmartTrend.Check(new Dictionary<string,double>{{"ataLifeRemainingPct",0}},true,false,true,0),"ресурса");
        var partial=new Dictionary<string,double>{{"powerOnHours",1234},{"powerCycles",14}};
        Refuse(()=>SmartTrend.Check(partial,true,false,true,0),"ключевые показатели");
        Require(partial.Count==2&&partial["powerOnHours"]==1234,"partial SMART stays visible");
        foreach(var key in new[]{"windowsPredictFailure","mediaErrors","ataLifeRemainingPct","percentageUsed","ataNormalizedMinMargin"}) {
            double value=key switch {"ataLifeRemainingPct"=>83,"ataNormalizedMinMargin"=>21,_=>0};
            SmartTrend.Check(new Dictionary<string,double>(partial){{key,value}},true,false,true,0);
            count++;
        }
        Console.WriteLine($"{count} SMART protocol, identity, health and trend checks passed");
    }
}
