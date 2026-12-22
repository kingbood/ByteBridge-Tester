using ByteBridge;
using System.Text.Json;
static class StorageEvidenceTests {
    public static void Run(){
        int checks=0;
        void Require(bool ok,string reason){if(!ok)throw new Exception("Storage v2 · "+reason);checks++;}
        void Reject(Action action){try{action();}catch(Stop){checks++;return;}throw new Exception("Invalid cursor accepted");}
        const long m=DiskReadProfile.BlockBytes;
        foreach(bool ssd in new[]{true,false}){
            string kind=ssd?"ssd":"hdd";
            foreach(var (id,seconds,write,extended) in new[]{("surface",86400,false,true),("mixed",60,false,false),
                ("file",ssd?60:120,true,false),("sequential",60,false,true),("random",ssd?60:120,false,false)}){
                var p=new Plan(kind,seconds,write,extended){LocalTask=id};
                Require(p.Valid()&&p.Isolated,id);
                Require(!(p with{Write=!write}).Valid()&&!(p with{Level=1}).Valid()&&!(p with{Seconds=seconds-1}).Valid(),"isolation");
            }
            foreach(int sector in new[]{512,4096}){
                // Include very large drives and small capacities with a short
                // final block. Check addressing without scanning every byte.
                foreach(long capacity in new[]{16*m+sector,512*m+sector,2L*1024*1024*m+sector,24L*1024*1024*m+sector}){
                    var probe=new DiskReadProfile(capacity,sector,ssd,false,false,true);
                    var offsets=new HashSet<long>();
                    while(!probe.Complete){
                        var block=probe.Next();
                        Require(block.Offset>=m&&block.Offset+block.Count<=capacity-m&&block.Offset%4096==0&&offsets.Add(block.Offset),"4K range");
                        probe.Advance(.4);
                    }
                    Require(probe.UniqueBytes==offsets.Count*4096L,"exact 4K bytes");
                    if(capacity>2L*1024*1024*m)Require(offsets.Max()>1L*1024*1024*m,"64-bit addresses");
                }
                long size=16384*m+sector;
                var profile=new DiskReadProfile(size,sector,ssd,false,true);
                var seen=new HashSet<long>();
                for(int i=0;i<16382;i++){
                    var b=profile.Next();
                    Require(b.Offset>=m&&b.Offset+b.Count<=size-m&&b.Offset%sector==0&&seen.Add(b.Offset),"unique LBA");
                    profile.Advance(i switch {101=>1001.1,900=>400,799=>50,_=>.375});
                    if(i==8191){
                        var c=JsonSerializer.Deserialize<DiskReadProfile.Cursor>(Wire.Json(profile.Save()),Wire.Opt)!;
                        Require(c.Completed==8192,"save position");
                        var resumed=new DiskReadProfile(size,sector,ssd,false,true);
                        Reject(()=>resumed.Restore(c with {ZoneOps=new long[16]}));
                        resumed.Restore(c);
                        Require(resumed.Next()==profile.Next(),"resume position");profile=resumed;
                    }
                }
                var v=new Dictionary<string,double>();
                profile.Publish(v);
                Require(v["readAreas"]==16&&v["readOver50Ms"]==3&&v["readOver1000Ms"]==1&&v["slowReads"]==2,"map");
                Require(v["readP999Ms"]>=v["readP99Ms"]&&v["readP999Ms"]<=v["readMaxMs"],"percentiles");
                Require(Enumerable.Range(0,16).Sum(i=>v["area"+i+"Ops"])==profile.Completed,"map total");
                var random=new DiskReadProfile(size,sector,ssd,false,false,true);
                seen.Clear();
                while(!random.Complete){
                    var b=random.Next();
                    Require(b.Count==4096&&b.Offset%4096==0&&seen.Add(b.Offset),"random address");
                    random.Advance(.125);
                }
                random.Publish4K(v,2,false);
                Require(v["disk4kOps"]==(ssd?4096:1024)&&v["disk4kIOPS"]==8000&&v["disk4kMiBs"]==31.25,"4K QD1");
                Require(v["readOps"]==16382&&v["readUniqueMiB"]==16382,"extra reads not added to coverage");
                var full=new DiskReadProfile(size,sector,ssd,true);
                while(!full.Complete)full.Advance(1);
                v.Clear();full.Publish(v);
                Require(v["readCoveragePct"]==100&&v["readUniqueMiB"]==size/(double)m&&v["extendedComplete"]==1,"tail");
            }
        }
        Console.WriteLine(checks+" storage v2 checks passed");
    }
}
