using ByteBridge;
using System.Text.Json;

public static class NotebookChecksTests {
    public static void Run(){
        int count=0;
        void Require(bool good){if(!good)throw new Exception("Notebook profile "+count);count++;}
        Require(Laptop.IsNotebook(2,[10],false));
        Require(!Laptop.IsNotebook(0,[],true));
        Require(!Laptop.IsNotebook(1,[3],true,true));
        Require(!Laptop.IsNotebook(2,[13],true,true));
        Require(Laptop.IsNotebook(0,[9],false));
        Require(Laptop.IsNotebook(0,[],true,true));
        foreach(var disk in new[]{"ssd","hdd","both"})foreach(var mode in new[]{1,2,3}){
            var quick=NotebookChecks.Quick(disk,mode,true);
            Require(quick.All(p=>p.Valid()&&p.Isolated&&!p.Write&&p.Level==0&&!p.Combined));
            Require(quick[0].LocalTask=="ports"&&quick[^3].CpuProfile=="auto"&&quick[^2].RamPercent==80&&quick[^1].VramPercent==80);
            Require(quick.Sum(p=>p.Seconds)==(disk=="ssd"?240:disk=="hdd"?300:360));
            foreach(int level in new[]{1,2}){
                var plans=Laptop.Plans(level,disk,mode);
                Require(plans.All(p=>p.Valid()&&!p.Isolated&&!p.Write&&p.Level==level&&p.Seconds==Plan.Levels[p.Kind][level-1]));
                Require(plans.Select(p=>p.Kind).SequenceEqual(quick.Select(p=>p.Kind)));
            }
            foreach(var p in quick){
                JsonElement Stage(string state,long errors=0,int trip=0)=>JsonSerializer.SerializeToElement(new{plan=p,state,errors,severity="warning",results=new{gpuProtectionStop=trip}},Wire.Opt);
                Require(NotebookChecks.Finished(p,Stage("diagnostic")));
                Require(!NotebookChecks.Finished(p,Stage("incomplete")));
                Require(!NotebookChecks.Finished(p,Stage("diagnostic",1)));
                Require(!NotebookChecks.Finished(p,Stage("diagnostic",0,1)));
                Require(!Laptop.Passed(p,Stage("diagnostic")));
            }
        }
        foreach(var bad in new[]{"{\"keys\":161}","{\"keys\":-1}","{\"keys\":\"1\"}","{\"typed\":1}","{\"keys\":1,\"keys\":1}","[]","{\"audio\":3}","{\"colors\":6}","{\"movement\":2}","{\"clicks\":1.1}"}){
            try{NotebookChecks.Inspection(JsonDocument.Parse("{\"inspectionTests\":"+bad+"}").RootElement);Require(false);}catch(Stop){Require(true);}
        }
        var values=NotebookChecks.Inspection(JsonSerializer.SerializeToElement(new{inspectionTests=new{keys=160,clicks=2,colors=5,movement=1,audio=2}}));
        var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var cycle=new LaptopProgress(Laptop.Plans(1,"ssd"),"gpu",null,"test",now){InspectionTests=values,Ports=new BoardPorts(2,new(){{"UsbA1",2}})};
        var snapshot=cycle.Capture(Laptop.Manual.ToDictionary(k=>k,_=>"unknown"));
        var restored=LaptopProgress.Open(snapshot,null,now+1);
        Require(restored?.InspectionTests?["keys"]==160&&restored.Ports?.Ports["UsbA1"]==2);
        Require(LaptopProgress.Open(snapshot with{InspectionTests=new(){{"keys",999}}},null,now+1)==null);
        Console.WriteLine($"{count} notebook express, full profiles and inspection checks passed");
    }
}
