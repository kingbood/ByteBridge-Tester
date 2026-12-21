using System.Diagnostics;

namespace ByteBridge;

internal sealed unsafe partial class DirectXStress {
    internal readonly record struct Pair(uint Scene,int Slot,int Extra,long Submitted,double PriorActive=0,uint Pose=0);

    // One immediate context. Commands (including constants, clear and copy)
    // are ordered, but the CPU-owned readback surfaces must never be reused
    // while still queued or mapped. Never submit while draining after backoff.
    internal sealed class PairWindow(uint verified, Func<uint,int,int,int,Pair> submit, Action<Pair> verify) {
        Pair? pending;
        public uint Verified {get;private set;}=verified;
        public bool Pending=>pending.HasValue;
        public void Step(int iterations,int extra,bool pipeline) {
            uint scene=checked(Verified+1);
            long begin=Stopwatch.GetTimestamp();
            var oldest=pending??submit(scene,0,iterations,extra);
            Pair? next=null;
            if(pipeline)next=submit(checked(scene+1),1-oldest.Slot,iterations,extra);
            // Any exception aborts the run. Only commit after checking both
            // complete images. No pending state is saved into checkpoints.
            verify(oldest with {Submitted=Math.Max(oldest.Submitted,begin)});
            Verified=scene;
            pending=next is Pair p?p with {PriorActive=Stopwatch.GetElapsedTime(p.Submitted).TotalSeconds}:null;
        }
        public bool Drain() {
            if(!Pending)return false;
            Step(96,0,false);
            return true;
        }
    }
}
