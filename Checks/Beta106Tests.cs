using ByteBridge;
static class Beta106Tests {
    public static void Run(){
        var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
        static Sample SampleAt(double a,double? b,double sec)=>new(sec,"render",Math.Max(a,b??a),Mhz:936,Load:99){
            CoreSources=new(a,b,null)};
        foreach(var test in new[]{"aligned","lag","lost","persistent","hot","driver","vram","stable","aux","amd","invalid","hold","fault"}){
            var r=new Report(plan){GraphicsApi="DirectX 11",Vendor=test=="amd"?"AMD":"NVIDIA"};
            var channels=new GpuCoreReadings(r);
            var guard=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            var control=new FlightGovernor(2);
            Sample? last=null;
            void Poll(Sample first,Sample? second=null,bool driver=false){
                var s=channels.Resolve(first,guard,()=>second??throw new Exception("Unexpected retry"));
                guard.Check(s);guard.ObserveRest(s,last);
                if(last!=null)guard.CheckRise(last,s);
                control.Observe(s,guard,guard.Resting||driver,driver);
                last=s;
            }
            for(int i=1;i<=30;i++)Poll(SampleAt(55+i%2,56+i%2,i*.25));
            if(control.Duty!=1||last!.CoreSources!.PrimaryC!=(test=="amd"?55:56))throw new Exception("Primary/ramp");
            if(test=="amd")continue;
            if(test=="stable"){
                for(int i=31;i<=510;i++){
                    Poll(SampleAt(55+i%2,56+i%2,i*.25));
                    if(control.Duty!=1||!control.Overlap)throw new Exception("Unnecessary pacing");
                }
                continue;
            }
            try{
                var first=SampleAt(64,56,7.75);
                var next=SampleAt(60,60,7.75);
                if(test=="lag")next=SampleAt(64,64,7.75);
                if(test=="hot")next=SampleAt(100,100,7.75);
                if(test=="lost")next=SampleAt(60,null,7.75);
                if(test=="invalid")next=SampleAt(60,double.NaN,7.75);
                if(test=="vram")first=first with{MemoryC=82};
                if(test=="aux")next=next with{Hotspot=86};
                if(test=="persistent")next=first;
                if(test is "hold" or "fault"){
                    Poll(SampleAt(63,56,7.75),SampleAt(63,56,7.75));
                    var v=r.Results;
                    v["dxWarmupSec"]=15;r.Elapsed=135;v["dxFrames"]=233;v["dxPixels"]=233*1920*1080;v["dxErrors"]=0;
                    try{Engine.ValidateDxWindow(r,true,guard);throw new Exception("Hold accepted");}
                    catch(Stop)when(Engine.CanRecheck(r,guard)){}
                    if(Engine.AllowOpenGl(r))throw new Exception("Premature continuation");
                    for(int i=1;i<=3;i++)Poll(SampleAt(57,57,7.75+i*.15));
                    if(guard.Resting)throw new Exception("Recheck did not clear");
                    v["dxHoldCleared"]=1;
                    r.Finish("incomplete","Hold",test=="fault");
                    if(Engine.AllowOpenGl(r)!=(test=="hold"))throw new Exception("Unsafe transition");
                    continue;
                }
                Poll(first,next,test=="driver");
                if(test is ("aligned" or "lag")&&(last.Temp!=64||last.CoreSources?.BeforeRetry?.Lhm!=64||
                    guard.Resting||!channels.Consistent))throw new Exception("Lost peak");
                if(test=="driver"&&control.Overlap)throw new Exception("Ignored limit");
                if(test=="persistent"&&(!guard.Resting||control.Duty!=0))throw new Exception("Ignored mismatch");
                if(test is not ("aligned" or "lag" or "persistent" or "driver"))throw new Exception("Missing protection "+test);
            }catch(Stop e)when(e.Protection&&test is ("hot" or "lost" or "invalid" or "vram" or "aux")){}
        }
        Console.WriteLine("Beta 1.0.6 primary, retry, steady dispatch, hard stops and transition checks passed");
    }
}
