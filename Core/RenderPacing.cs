namespace ByteBridge;

// Map may return quickly because the previous pair was already on the GPU
// during the scheduler's sleep. That does not make the *next* pair cheaper.
// Pace submissions from verified, non-overlapped pairs, never from FPS/load
// estimates. Only the sensor decides whether there is room to speed up.
public sealed class RenderPacing {
    double reference;
    int underTarget;
    public bool Queued {get;private set;}
    public void Observe(bool room) {
        if(!Queued||!room){underTarget=0;return;}
        // A faster clock can make the old baseline too conservative. Ease
        // the floor at sensor cadence, never once per (possibly tiny) read.
        if(++underTarget>=2)reference*=.97;
    }

    // Extra seconds to add to the normal duty wait. Never cancels a pause.
    public double ExtraDelay(double cost,double duty,bool overlap) {
        bool draining=Queued&&!overlap;
        Queued=overlap;
        if(!overlap) {
            underTarget=0;
            // A drain reads an already submitted pair without a new draw.
            if(!draining&&cost is >0 and <.190)
                reference=reference>0 ? .75*reference+.25*cost : cost;
            else if(cost>=.190)reference=0;
            return 0;
        }
        // The original slot is cost/duty. Enforce at least reference/duty
        // even if readback completes during the previous scheduled wait.
        if(cost>reference && cost<.190)reference+=.25*(cost-reference);
        return Math.Max(0,reference-cost)/duty;
    }
}
