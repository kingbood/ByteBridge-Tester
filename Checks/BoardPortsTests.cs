using ByteBridge;
using System.Text.Json;

static class BoardPortsTests {
    public static void Run(){
        int checks=0;
        void Require(bool ok,string tag){checks++;if(!ok)throw new Exception("Ports: "+tag);}
        void Reject(Action run){try{run();}catch(Stop){checks++;return;}throw new Exception("Unexpected port claim accepted");}
        var local=new Plan("mb",0){LocalTask="ports",LocalSensors=true};
        Require(local.Valid()&&local.Isolated&&!(local with {Level=1}).Valid()&&!(local with {Kind="gpu"}).Valid(),"plan");
        var statuses=new Dictionary<string,int>{{"UsbA1",1},{"UsbA2",2},{"M21",3},{"Hdmi1",4},{"Pcie1",5},{"Dimm32",6}};
        var review=BoardPorts.Decode(new BoardPorts(2,statuses).Encode());
        var r=new Report(local);
        review.Apply(r);
        foreach(var name in new[]{"Absent","Unavailable","Detected","Passed","Failed","Uncertain"})
            Require(r.Results["mbPort"+name]==1,name);
        Require(r.Results["mbFormat"]==2&&r.Results["mbPortCount"]==6&&r.Results["mbPortM21"]==3,"all marks");
        var skipped=new Report(new Plan("mb",300){Level=1});
        new BoardPorts(0,new()).Apply(skipped);
        Require(skipped.Results["mbPortCount"]==0&&skipped.Results["mbPortFailed"]==0,"skipped");
        foreach(var name in new[]{"UsbA","UsbA0","UsbA01","UsbA33","M2","Ps20","bad1","UsbA1\n","serial","<b>1"})
            Reject(()=>new BoardPorts(2,new(){{name,5}}).Apply(r));
        foreach(int state in new[]{-1,0,7,10})Reject(()=>new BoardPorts(1,new(){{"M21",state}}).Apply(r));
        Reject(()=>new BoardPorts(3,new()).Apply(r));
        Reject(()=>new BoardPorts(1,Enumerable.Range(0,65).ToDictionary(n=>(n<32?"Lan":n<64?"UsbC":"Fan")+(n%32+1),n=>3)).Apply(r));
        Reject(()=>BoardPorts.Decode("private"));
        using var dup=JsonDocument.Parse("""{"ports":{"UsbA1":5,"UsbA1":2},"format":1}""");
        Reject(()=>BoardPorts.Read(dup.RootElement));
        var input=new BoardObservation.Device(@"ACPI\DEMO",24,false,"Mouse");
        var software=new BoardObservation.Device(@"DEMO_VIRTUAL\DEMO",28,false);
        Require(input.Advisory&&software.Advisory,"display non-board issues");
        Require(!(input with{Monitored=true}).Advisory&&!(input with{Code=10}).Advisory&&
            !(software with{Instance=@"PCI\A"}).Advisory&&!(input with{Class="System"}).Advisory,"keep blocking errors");
        var b=new BoardObservation(skipped);
        b.Scan([input,software,new(@"PCI\ROOT",0,true)]);
        Require(BoardObservation.OnlyAdvisories(k=>skipped.Results.GetValueOrDefault(k,-1))&&TestProgress.Safe(skipped),"advisories preserved");
        skipped.Results.Remove("mbPnpCode28");
        Require(!TestProgress.Safe(skipped),"partial evidence");
        Console.WriteLine(checks+" board connector and peripheral checks passed");
    }
}
