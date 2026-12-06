namespace XIVClothPhysics;

// Called only on the existing preview update thread. No catch-up reads, worker
// thread, native hooks or claim that a successful read is a new animation frame.
public sealed class GarmentSampleTiming {
    readonly Queue<(double Time,bool Valid)> recent=new();
    double next=-1,first=-1,last=-1;
    int previousRate=-1;
    public long Attempts {get;private set;}
    public long Valid {get;private set;}
    public long Failed=>Attempts-Valid;
    public int ConsecutiveFailures {get;private set;}
    public double LastReadMs {get;private set;}
    public double PeakReadMs {get;private set;}
    public double MeanReadMs {get;private set;}
    public double LastBuildMs {get;private set;}
    public double LastIntervalMs {get;private set;}
    public double LastValidTime {get;private set;}=-1;
    public long SideDetected {get;private set;}
    public long SideCorrected {get;private set;}
    public long SideResets {get;private set;}
    public long SolverSteps {get;private set;}
    public void ForceNext()=>next=-1;
    public void Reset(){
        recent.Clear();next=first=last=LastValidTime=-1;previousRate=-1;
        Attempts=Valid=SideDetected=SideCorrected=SideResets=SolverSteps=0;ConsecutiveFailures=0;
        LastReadMs=PeakReadMs=MeanReadMs=LastBuildMs=LastIntervalMs=0;
    }
    public bool Due(double now,int hz){
        if(!double.IsFinite(now)||now<0||(hz!=0&&hz!=10&&hz!=30&&hz!=60&&hz!=120))
            throw new ArgumentException("Invalid sample time/rate");
        if(previousRate!=hz){previousRate=hz;next=-1;}
        if(hz==0){next=-1;return true;}
        double interval=1.0/hz;
        if(next<0){next=now+interval;return true;}
        if(now+1e-7<next)return false;
        // Preserve deadline phase despite frame quantization. Skip missed slots,
        // never perform several reads of the same preview update.
        double skipped=Math.Max(1,Math.Floor((now+1e-7-next)/interval)+1);
        next+=skipped*interval;return true;
    }
    public void Record(double now,bool valid,double readMs,double buildMs){
        if(first<0)first=now;
        LastIntervalMs=last>=0?Math.Max(0,(now-last)*1000):0;last=now;
        Attempts++;if(valid){Valid++;LastValidTime=now;ConsecutiveFailures=0;}else ConsecutiveFailures++;
        LastReadMs=readMs;PeakReadMs=Math.Max(PeakReadMs,readMs);MeanReadMs+=(readMs-MeanReadMs)/Attempts;
        LastBuildMs=buildMs;
        recent.Enqueue((now,valid));Prune(now);
    }
    void Prune(double now){while(recent.Count>0&&recent.Peek().Time<=now-2)recent.Dequeue();}
    public (double AttemptHz,double ValidHz) Rates(double now){
        Prune(now);double window=Math.Min(2,now-first);
        if(first<0||window<.5)return (0,0);
        // In the initial partial window exclude its left endpoint.
        int attempts=0,valid=0;foreach(var e in recent){if(e.Time<=now-window)continue;attempts++;if(e.Valid)valid++;}
        return (attempts/window,valid/window);
    }
    public double AgeMs(double now)=>LastValidTime<0?double.PositiveInfinity:Math.Max(0,(now-LastValidTime)*1000);
    public void RecordStep(int detected,int corrected,int resets){
        SolverSteps++;SideDetected+=detected;SideCorrected+=corrected;SideResets+=resets;
    }
}
