using ByteBridge;
using System.Text.Json;

static class LevelTests {
    public static void Run(){
        var id=new string('a',32);var key=new string('b',64);
        int checks=0;
        void Require(bool pass){
            if(!pass)throw new Exception("Test level #"+checks);
            checks++;
        }
        foreach(var (kind,times) in Plan.Levels){
            Require(times.Length==3&&times[0]<times[1]&&times[1]<times[2]);
            for(int i=1;i<=3;i++){
                var plan=new Plan(kind,times[i-1]){Level=i,GpuMode=kind=="gpu"?2:0,RenderWidth=kind=="gpu"?1280:0};
                Require(plan.Valid());
                Require(!(plan with{Seconds=plan.Seconds+1}).Valid());
                Require(!(plan with{Level=4}).Valid()&&!(plan with{Level=-1}).Valid());
                Require(!(plan with{Combined=true}).Valid()&&!(plan with{Scenario=true}).Valid());
                Require(!(plan with{Write=true}).Valid()&&!(plan with{Extended=true}).Valid()&&!(plan with{DxProbe=true}).Valid());
                Require((plan with{LocalSensors=true}).Valid()==(kind=="mb"));
                Require(JsonSerializer.Deserialize<Plan>(Wire.Json(plan),Wire.Opt)==plan);
                var arg=$"{kind}/{id}/{key}/{plan.Seconds}/{plan.GpuMode}/{plan.RenderWidth}/{i}";
                Require(Launch.Parse(["bytebridge://order/"+arg]).Pages?.SellerPlan==plan);
                Require(Launch.Parse(["ByteBridge-order-"+arg.Replace('/','-')+".exe"]).Pages?.SellerPlan==plan);
                Require(PagesJob.Parse("bytebridge://pages/"+arg)==null);
                Require(PagesJob.Parse("bytebridge://order/"+arg[..^1]+(i==3?1:3))==null);
                if(kind=="gpu"){
                    var (a,b,c,d,e)=RenderControl.Schedule(plan.Seconds);
                    Require(a+b+c+d+e==plan.Seconds&&c==plan.Seconds/2);
                    Require(!(plan with{GpuMode=0}).Valid()&&!(plan with{RenderWidth=0}).Valid());
                }
            }
        }
        Require(!new Plan("psu",60).Valid()&&!new Plan("gpu",60){Combined=true}.Valid());
        Require(!new Plan("gpu",60){Combined=true,Scenario=true}.Valid());
        Require(new Plan("gpu",1800){GpuMode=1,RenderWidth=640}.Valid());
        Require(!Wire.Json(new Plan("cpu",900)).Contains("level"));
        Console.WriteLine($"{checks} level, profile binding and combined rejection checks passed");
    }
}
