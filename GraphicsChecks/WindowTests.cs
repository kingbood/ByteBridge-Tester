using ByteBridge;
using System.Diagnostics;

static class WindowTests {
    public static void Run(Action<bool,string> check) {
        var inFlight=new Dictionary<int,uint>();
        var scenes=new List<uint>();
        int deepest=0;
        DirectXStress.Pair Submit(uint scene,int slot,int iterations,int extra) {
            check(inFlight.TryAdd(slot,scene),"never overwrite a pending texture pair");
            check(slot is 0 or 1,"two distinct staging pairs");
            deepest=Math.Max(deepest,inFlight.Count);
            return new(scene,slot,extra,Stopwatch.GetTimestamp());
        }
        void Verify(DirectXStress.Pair pair) {
            check(inFlight.Remove(pair.Slot,out uint id)&&id==pair.Scene,"read matching textures");
            scenes.Add(pair.Scene);
        }
        var queue=new DirectXStress.PairWindow(0,Submit,Verify);
        queue.Step(96,0,false);
        check(!queue.Pending&&deepest==1&&queue.Verified==1,"single pair without overlap");
        queue.Step(96,3,true);
        check(queue.Pending&&deepest==2&&queue.Verified==2&&inFlight.Count==1,"unread work has no credit");
        for(int i=0;i<8;i++)queue.Step(96,i,true);
        check(queue.Verified==10&&inFlight.Count==1&&deepest==2,"bounded pipelined verification");
        queue.Step(96,0,false);
        check(queue.Verified==11&&!queue.Pending&&inFlight.Count==0,"backoff checks only pending pair");
        queue.Step(96,0,true);
        check(queue.Drain()&&queue.Verified==13&&!queue.Drain()&&inFlight.Count==0,"end of phase drains once");
        check(scenes.SequenceEqual(Enumerable.Range(1,13).Select(i=>(uint)i)),"no skipped or duplicated scenes");
        queue.Step(96,0,true);
        var checkpoint=queue.Verified;
        check(checkpoint==14&&inFlight.Values.Single()==15,"checkpoint excludes pending work");
        inFlight.Clear(); // device disposed on interruption
        queue=new DirectXStress.PairWindow(checkpoint,Submit,Verify);
        queue.Step(96,0,false);
        check(scenes[^1]==15&&queue.Verified==15,"resume at first unverified pair");
        queue=new DirectXStress.PairWindow(15,Submit,_=>throw new Stop("timeout",protection:true));
        try {queue.Step(96,0,true);throw new Exception("missing stop");}
        catch(Stop stop){check(stop.Protection&&queue.Verified==15,"timeout awards no pair");}
    }
}

namespace ByteBridge {
    // Managed accounting only. No driver device, context or native API calls.
    internal sealed unsafe partial class DirectXStress {
        DirectXStress(Report r){
            report=r;
            Width=r.Plan.Width;
            Height=r.Plan.Height;
        }
        internal static void CheckCreditAfterMismatch(Report r,Task<string?> writer){
            using var renderer=new DirectXStress(r){snapshot=writer};
            renderer.PollSnapshot();
            renderer.CommitPair(new Pair(1,0,0,0),.02);
            renderer.CommitPair(new Pair(2,0,0,0),.02);
        }
    }
}
