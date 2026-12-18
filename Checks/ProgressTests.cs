using ByteBridge;
using System.Text.Json;
static class ProgressTests {
    public static void Run(){
        int checks=0;
        void Require(bool ok){if(!ok)throw new Exception("Recovery check "+checks);checks++;}
        T RoundTrip<T>(T v)=>JsonSerializer.Deserialize<T>(Wire.Json(v),Wire.Opt)!;
        var now=DateTimeOffset.UtcNow;
        foreach(var p in Laptop.Plans(1,"both")){
            bool disk=p.Kind is "ssd" or "hdd";
            var profile=new DiskReadProfile(300L*1048576,512,true,false,true);
            for(int i=0;i<137;i++)profile.Advance(i+1);
            var cp=RoundTrip(new TestProgress(p,"A",now.AddHours(-2),now.AddHours(-1),75,disk?137:0,
                new(){["stopC"]=70},[new Sample(73,"test",40)],disk?profile.Save():null));
            var r=new Report(p);
            cp.Apply(r,"A",now);
            Require(r.Elapsed==75&&r.Samples.Count==1&&r.Results["resumeCount"]==1&&r.Resume!=null);
            Require(!Wire.Json(r).Contains("written"));
            foreach(var bad in new[]{cp with{Device="B"},cp with{Written=now.AddDays(-2)},cp with{Seconds=p.Seconds},cp with{Plan=p with{Seconds=8}}}){
                try{bad.Apply(new Report(p),"A",now);Require(false);}catch(Stop){Require(true);}
            }
            if(disk){
                var after=new DiskReadProfile(300L*1048576,512,true,false,true);
                after.Restore(cp.Disk!);
                Require(after.Next()==profile.Next()&&after.Completed==137&&after.Rate==profile.Rate);
                var a=new Dictionary<string,double>();var b=new Dictionary<string,double>();
                profile.Publish(a,false);after.Publish(b,false);Require(Wire.Json(a)==Wire.Json(b));
            }
            if(p.Kind=="mb"){
                var board=new BoardObservation(r);
                void Scan()=>board.Scan([new("id",0,true)]);
                Scan();Require(board.Tick(75)!=null);
                for(int s=76;s<=300;s++){board.Tick(s);if(board.Due)Scan();}
                board.Complete((0,0));Require(r.Results["boardPnpScans"]==6);
            }
            if(p.Kind=="gpu")Require(TestProgress.LastPoint(p)==870);
            if(p.Kind=="ram"){
                var sweep=new RamSweep(false);sweep.Restore(8);
                var buf=new uint[256];
                for(int i=0;i<4;i++)sweep.Step(buf,r);
                Require(r.Passes==10);
            }
        }
        foreach(bool ssd in new[]{false,true}){
            var d=new DiskReadProfile(2048L*1048576,4096,ssd,true);
            for(int i=0;i<640;i++)d.Advance(.4);
            var after=new DiskReadProfile(d.Size,4096,ssd,true);
            after.Restore(RoundTrip(d.Save()));Require(d.Next()==after.Next());
        }
        var plans=Laptop.Plans(1,"both");
        var job=PagesJob.ForNotebookHistory();
        var c=new LaptopProgress(plans,"GPU",job,"device",1000);
        var boardReport=new Report(plans[0]){Elapsed=300,Model="Board"};
        boardReport.Finish("completed","");
        Require(c.Accept(plans[0],JsonSerializer.SerializeToElement(boardReport,Wire.Opt)));
        c.Disks["ssd"]="disk A";
        var snapshot=RoundTrip(c.Capture(new(){["screen"]="ok"}));
        var back=LaptopProgress.Open(snapshot,null,2000)!;
        Require(back.Next==1&&back.Target?.Id==job.Id&&back.Target.History&&back.Disks["ssd"]=="disk A");
        Require(back.Matches(plans,"GPU","device",2500)&&!back.Matches(plans,"GPU","wrong",2500));
        Require(LaptopProgress.Open(snapshot,null,90000000)==null);
        Require(LaptopProgress.Open(snapshot,job,3000)==null);
        Console.WriteLine($"{checks} recovery checks passed");
    }
}
