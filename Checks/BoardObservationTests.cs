using ByteBridge;
using Device=ByteBridge.BoardObservation.Device;

static class BoardObservationTests {
    public static void Run() {
        int n=0;
        void Require(bool ok,string name){
            if(!ok)throw new Exception("Board observation: "+name);
            n++;
        }
        void Reject(Action action,string name){
            try {action();}
            catch(Stop ex){Require(!ex.Fault&&!ex.Protection,name);return;}
            throw new Exception("Accepted "+name);
        }
        static Report Make(int level=1)=>new(new Plan("mb",Plan.Levels["mb"][level-1]){Level=level});
        static Device[] Devices(int code=0)=>[new("PRIVATE-PCI-ID",code,true),new("PRIVATE-USB-ID",0,true)];
        static BoardObservation Simulate(Report report,Device[]? transient=null,Device[]? final=null){
            var observation=new BoardObservation(report);
            observation.Scan(Devices());
            observation.Tick(0);
            for(int step=1;!observation.Ended;step++){
                observation.Tick(step*1.003);
                if(observation.Due)observation.Scan(observation.Ended&&final!=null?final:transient!=null&&report.Results["boardPnpScans"]==1?transient:Devices());
            }
            return observation;
        }
        Reject(()=>new BoardObservation(new(new Plan("mb",0))),"legacy snapshot cannot become a timed check");
        Reject(()=>new BoardObservation(new(new Plan("mb",300){Level=3})),"wrong duration");
        Reject(()=>new BoardObservation(new(new Plan("cpu",900){Level=1})),"wrong component");
        foreach(var (level,duration,scans) in new[]{(1,300,6),(2,1800,41),(3,3600,121)}){
            var r=Make(level);
            var view=Simulate(r);
            view.Complete((0,0));
            Require(r.Elapsed==duration&&r.Results["boardObservationSec"]==duration,"observed duration");
            Require(r.Results["boardPnpScans"]==scans&&r.Results["boardPnpDevices"]==2,"initial, periodic and final inventories");
            Require(r.Results["pnpGroupErrors"]==0&&r.Results["boardPnpErrors"]==0&&
                r.Results["wheaEvents"]==0&&r.Results["boardPnpEvents"]==0,"separate errors and events");
            Require(r.Samples[0].Sec==0&&r.Samples[^1].Sec==duration&&
                r.Samples.All(s=>s==new Sample(s.Sec,"pnp")),"only PnP timestamps");
            Require(r.Samples.Count<=duration/15+1&&r.Samples.Count>=duration/17,"sparse samples");
            Require(r.Samples.Skip(1).Select((s,i)=>(s.Sec,Gap:s.Sec-r.Samples[i].Sec))
                .All(pair=>pair.Gap is >0 and <20&&(pair.Sec==duration||pair.Gap>=14.999999)),"signed checkpoint timing");
            Require(r.Samples.Any(s=>s.Sec!=Math.Floor(s.Sec)),"real subsecond timestamps");
            string json=Wire.Json(r);
            Require(!json.Contains("PRIVATE-")&&json.Length<60000,"paths stay private, bounded report");
        }
        var changes=Make();
        var changed=Simulate(changes,[new("private-pci-id",0,true),new("other",0,false)]);
        changed.Complete(null);
        Require(changes.Results["boardPnpAdded"]==2&&changes.Results["boardPnpRemoved"]==2,"case insensitive sets, hotplug is not a fault");
        Require(!changes.Results.ContainsKey("wheaEvents")&&!changes.Results.ContainsKey("boardPnpEvents")&&
            changes.Missing.Any(s=>s.Contains("WHEA")),"missing log is not zero issues");
        var unplugged=Make();
        Simulate(unplugged,final:[new("PRIVATE-PCI-ID",0,true)]).Complete((0,0));
        Require(unplugged.Facts["Опрошено устройств PnP"]=="1"&&unplugged.Results["boardPnpDevices"]==1&&
            unplugged.Results["boardPnpRemoved"]==1,"latest count reflects hotplug, retaining disconnect evidence");
        var bad=Make();
        var failed=Simulate(bad,[new("a",22,true),new("b",28,false),new("c",0,false)]);
        Reject(()=>failed.Complete((0,0)),"prior device issue despite healthy final poll");
        Require(bad.Results["pnpGroupErrors"]==1&&bad.Results["boardPnpErrors"]==2,"peak unique issue counts");
        Reject(()=>Simulate(Make()).Complete((1,0)),"WHEA recorded");
        Reject(()=>Simulate(Make()).Complete((0,1)),"kernel PnP warning");
        foreach(var set in new Device[][]{[],[new("",0,false)],[new("same",0,true),new("SAME",0,true)],[new("x",null,true)]})
            Reject(()=>new BoardObservation(Make()).Scan(set),"missing or ambiguous inventory");
        var clock=new BoardObservation(Make());
        clock.Scan(Devices());
        Reject(()=>clock.Scan(Devices()),"duplicate poll");
        clock.Tick(0);
        Reject(()=>clock.Tick(5),"interrupted observation");
        Reject(()=>clock.Complete((0,0)),"premature completion");
        Console.WriteLine($"{n} board observation checks passed");
    }
}
