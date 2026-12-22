namespace ByteBridge;

// Grow on the original fill, never on a verification traversal. A run owns
// its pages until it returns, so a later pass cannot replace earlier data.
internal sealed class RamRun {
    readonly Report report;
    readonly Dictionary<string,double> values;
    readonly bool gentle,resuming;
    readonly RamReserve? reserve;
    readonly RamSweep sweep;
    readonly List<uint[]> pages;
    int planned;
    readonly int required,hold;
    readonly RamTeam team;
    readonly RamEstimate? estimate;
    int position,stage,work;
    double? holdStart;
    double nextEstimate;
    internal bool Holding=>stage==4;
    internal bool AutoDone=>stage==6&&report.Plan.RamAutoTime;
    void Stage(int id){values["ramStage"]=stage=id;position=0;}
    readonly long baseline;
    readonly Func<uint[]> allocate;
    int filled;
    bool growing=true;
    int Size=>pages.Count*RamBudget.PageMiB;
    public string Phase=>stage is 0 or 2||stage is 1 or 6&&sweep.Filling?"fill":"verify";

    internal RamRun(Report report,long physical,long commit,bool gentle,Func<uint[]>? allocate=null,bool calibrate=true,RamReserve? reserve=null) {
        this.report=report;
        this.gentle=gentle;
        values=report.Results;
        this.allocate=allocate??Allocate;
        var plan=report.Plan;
        var budget=RamBudget.Select(plan,physical,commit,gentle);
        this.reserve=gentle?null:reserve;
        this.reserve?.Sample(physical);
        resuming=report.Resume!=null;
        baseline=report.Passes;
        if(resuming){
            if(gentle||!RamBudget.ValidCheckpoint(baseline,values))
                throw new Stop("Не удалось подтвердить предыдущую проверку ОЗУ. Начните новый тест.");
            planned=(int)values["bufferMiB"];
            if(planned+(this.reserve?.Current??384)>physical||planned+384>commit)
                throw new Stop("Для прежнего буфера ОЗУ не хватает памяти. Закройте лишние программы и повторите продолжение.");
            budget=RamBudget.Select(plan,(long)values["availableRamMiB"],(long)values["availableCommitMiB"],false);
            // Old releases used a smaller budget. A resumed run always rechecks
            // all requested patterns in the new allocation before completion.
            values.TryAdd("ramLimit",planned==budget.Target?0:RamBudget.Physical);
            values["ramSeriesBase"]=baseline;
        }else{
            if(this.reserve!=null){
                values["ramLegacyMiB"]=budget.Planned;
                values["ramReserveMiB"]=values["ramReservePeakMiB"]=this.reserve.Current;
                values["ramPressure"]=this.reserve.Low?1:0;
                budget=RamBudget.Select(plan,physical,commit,false,this.reserve.Current);
            }
            planned=budget.Planned;
            values["availableRamMiB"]=physical;
            values["availableCommitMiB"]=commit;
            values["ramLimit"]=budget.Limit;
        }
        required=plan.RamPattern==0?12:2;
        if(gentle)report.Miss("Полная нагрузка ОЗУ без термодатчика CPU недоступна");
        if(plan.RamMiB>0)values["ramRequestedMiB"]=plan.RamMiB;
        else values["ramRequestedPercent"]=plan.RamPercent==0?RamBudget.DefaultPercent:plan.RamPercent;
        if(required==2)values["ramPatternStart"]=plan.RamPattern+1;
        values["ramProof"]=1;
        values["ramTargetMiB"]=budget.Target;
        values["ramPlannedMiB"]=planned;
        values["ramPatterns"]=required;
        values["bufferMiB"]=values["ramFilledMiB"]=values["ramFirstReadMiB"]=0;
        values["ramCheckedMiB"]=values["ramCompletedPatterns"]=values["ramCoveragePct"]=0;
        team=new(report,gentle);
        hold=plan.LocalTask=="ram"?(plan.RamAutoTime?5:Math.Clamp(plan.Seconds/60,1,10)):
            plan.Level switch {3=>60,2=>30,_=>10};
        values["ramEngine"]=2;
        values["ramControllerMiB"]=values["ramControllerDone"]=0;
        values["ramRetentionMiB"]=values["ramRetentionDone"]=values["ramHoldSec"]=0;
        values["ramHoldTargetSec"]=hold;
        values.Remove("ramEtaSec");
        if(calibrate&&plan.LocalTask=="ram"&&!gentle&&!resuming)estimate=new(plan);
        Stage(estimate==null?1:0);
        Observe(physical,commit);
        pages=new(planned/RamBudget.PageMiB);
        sweep=new RamSweep(gentle);
        sweep.Restore(baseline);
    }
    static uint[] Allocate()=>GC.AllocateUninitializedArray<uint>(RamBudget.PageMiB*RamSweep.WordsPerMiB);

    void Observe(long physical,long commit) {
        values["ramMinMiB"]=Math.Min(physical,values.GetValueOrDefault("ramMinMiB",physical));
        values["commitMinMiB"]=Math.Min(commit,values.GetValueOrDefault("commitMinMiB",commit));
        GpuMemoryBudget.Check(physical,commit);
    }

    bool Grow(long physical,long commit) {
        reserve?.Sample(physical,filled);
        if(reserve!=null&&values.ContainsKey("ramReserveMiB")){
            values["ramReservePeakMiB"]=Math.Max(values["ramReservePeakMiB"],reserve.Current);
            if(reserve.Low)values["ramPressure"]=1;
        }
        int limit=reserve?.Low==true?RamReserve.Pressure:RamBudget.ExpansionLimit(physical,commit,reserve?.Current??384);
        if(limit==0){
            try{
                pages.Add(allocate());
                values["bufferMiB"]=Size;
                return true;
            }catch(OutOfMemoryException){limit=RamBudget.Allocation;}
        }
        if(resuming||Size<RamBudget.MinMiB)
            throw new Stop("Не удалось выделить буфер ОЗУ с запасом для Windows. Закройте лишние программы и повторите тест.");
        values["ramLimit"]=limit;
        return false;
    }

    // Start the hold after the last write has joined. No work runs until
    // the entire monotonic interval has elapsed, even after a delayed poll.
    internal bool PollHold(double seconds,long physical,long commit) {
        if(!Holding)throw new InvalidOperationException();
        Observe(physical,commit);
        holdStart??=seconds;
        double waited=Math.Clamp(seconds-holdStart.Value,0,hold);
        values["ramHoldSec"]=Math.Floor(waited);
        UpdateEstimate(seconds);
        if(waited<hold)return true;
        Stage(5);
        return false;
    }

    void UpdateEstimate(double seconds){
        if(estimate==null||seconds<nextEstimate||stage==6)return;
        nextEstimate=seconds+.5;
        int goal=growing?planned:Size;
        int operations=required*2+3;
        values["ramEtaSec"]=estimate.Remaining(goal,seconds,hold-(int)values["ramHoldSec"],
            1-work/(double)(goal*operations));
    }

    void Stress(){
        var page=pages[position/RamBudget.PageMiB];
        var op=stage switch {2=>RamOp.Scatter,3=>RamOp.Invert,5=>RamOp.Retained,_=>throw new InvalidOperationException()};
        team.Work(page,(long)position*RamSweep.WordsPerMiB,0,op);
        position++;
        if(stage==3)values["ramControllerMiB"]=position;
        if(stage==5)values["ramRetentionMiB"]=position;
        if(position<Size)return;
        if(stage==3)values["ramControllerDone"]=1;
        if(stage==5){
            values["ramRetentionDone"]=1;
            if(estimate!=null)values["ramEtaSec"]=0;
        }
        Stage(stage+1);
    }

    // One bounded unit, including during allocation. The worker returns to
    // the same sensor, power and time checks after every MiB.
    internal void Step(long physical,long commit,double seconds) {
        Observe(physical,commit);
        if(stage==0){
            if(pages.Count==0)Grow(physical,commit);
            if(!estimate!.Sample(team,pages[0]))return;
            values["ramEstimateCostUs"]=estimate.MicrosecondsPerMiB;
            values["ramEstimateStartSec"]=Math.Round(seconds,2);
            if(!report.Plan.RamAutoTime){
                int fit=estimate.Fit(planned,seconds,hold);
                if(fit<planned){planned=fit;values["ramLimit"]=5;}
                values["ramPlannedMiB"]=planned;
            }
            Stage(1);
            UpdateEstimate(seconds);
            return;
        }
        UpdateEstimate(seconds);
        if(stage!=6)work++;
        if(stage is >=2 and <=5){Stress();return;}
        if(growing){
            if(filled==Size&&!Grow(physical,commit)){
                growing=false;
                sweep.EndFirstFill();
                return;
            }
            const int words=RamSweep.WordsPerMiB;
            team.Work(pages[^1],(long)filled*words,sweep.FirstPattern(report.Plan),RamOp.Fill);
            values["ramFilledMiB"]=++filled;
            if(filled==planned){
                growing=false;
                sweep.EndFirstFill();
            }
            return;
        }
        long prior=report.Passes;
        sweep.Step(pages,report,team);
        if(report.Passes==prior)return;
        if(!gentle&&stage==1&&report.Passes-baseline>=required)Stage(2);
        if(!gentle)report.Checkpoint?.Invoke(seconds,null);
        if(gentle&&report.Passes>=Math.Min(8,required))
            throw new Stop("Выполнена только малая выборка ОЗУ. Для полной проверки нужна температура CPU.");
    }

    internal void Finish() {
        if(gentle)throw new Stop("Проверена только малая выборка ОЗУ без интенсивной нагрузки. Термодатчик CPU недоступен.");
        if(report.Passes-baseline<required||growing||values["ramCheckedMiB"]!=Size)
            throw new Stop($"Не хватило времени. Полностью проверено шаблонов ОЗУ: {values["ramCompletedPatterns"]} из {required}. Увеличьте длительность или уменьшите объём.");
        if(stage!=6||values["ramControllerMiB"]!=Size||values["ramRetentionMiB"]!=Size)
            throw new Stop("Не хватило времени на проверку смешанного доступа и удержания данных. Выберите больше времени или меньший объём.");
    }
}
