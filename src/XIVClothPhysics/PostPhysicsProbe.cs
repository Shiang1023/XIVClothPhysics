using System.Diagnostics;
using System.Threading;
using Dalamud.Game;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace XIVClothPhysics;

// Taiwan ClientStructs e95eb0de7 hkaPose.SyncModelSpace() member signature.
// Observe the real engine call; never call sync ourselves, change flags or write pose data.
// Only one hook, no previous physics hook active in this version.
internal sealed class PostPhysicsProbe : IDisposable {
    const string Signature="48 83 EC 18 80 79 38 00";
    delegate void Native(nint pose);
    readonly ISigScanner scanner;
    readonly IGameInteropProvider interop;
    Hook<Native>? hook;
    sealed record Target(nint Player,nint[] Poses);
    Target? target;
    int active,calls,matched,samples,skipped,beforeOk,afterOk,frameworkOk,frameworkAttempts;
    long nextSample,stopAt;
    double deadline,nextFramework;
    bool disposed;
    public string Status {get;private set;}="Idle - no hook active";
    internal sealed record Point(int Pose,int Count,string Space,float B,float C);
    internal sealed record CaptureResult(Point? Value,string Reason);
    internal sealed record Observation(CaptureResult Before,CaptureResult After,int ThreadId,double NativeMs);
    Observation? latest;
    CaptureResult? frameworkLatest;
    public Observation? Latest=>Volatile.Read(ref latest);
    public CaptureResult? FrameworkLatest=>Volatile.Read(ref frameworkLatest);
    public int Calls=>Volatile.Read(ref calls);
    public int Matched=>Volatile.Read(ref matched);
    public int Samples=>Volatile.Read(ref samples);
    public int Skipped=>Volatile.Read(ref skipped);
    public int BeforeOk=>Volatile.Read(ref beforeOk);
    public int AfterOk=>Volatile.Read(ref afterOk);
    public int FrameworkOk=>Volatile.Read(ref frameworkOk);
    public int FrameworkAttempts=>Volatile.Read(ref frameworkAttempts);
    public int TargetCount=>Volatile.Read(ref target)?.Poses.Length??0;
    public PostPhysicsProbe(ISigScanner scanner,IGameInteropProvider interop){this.scanner=scanner;this.interop=interop;}
    public bool UpdateTarget(nint address,double now){
        if(disposed||address==0){Stop();return false;}
        if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16"){Stop();Status="Blocked: unsupported Dalamud assembly";return false;}
        try{
            var poses=SkeletonProbe.BasePoseAddresses(address);
            if(poses.Length==0){Stop();Status="No local base-pose addresses";return false;}
            if(Volatile.Read(ref active)!=0){
                var old=Volatile.Read(ref target);
                if(now>=deadline){Stop();if(Status.StartsWith("Stopped"))Status="Finished: hook disabled";return false;}
                if(old==null||old.Player!=address||!old.Poses.SequenceEqual(poses)){Stop();Status="Stopped: player or pose identity changed";return false;}
                if(now>=nextFramework){nextFramework=now+1;var f=Capture(address,0,false);Volatile.Write(ref frameworkLatest,f);Interlocked.Increment(ref frameworkAttempts);if(f.Value!=null)Interlocked.Increment(ref frameworkOk);}
                return true;
            }
            if(hook==null){
                if(!scanner.TryScanText(Signature,out var ptr)||ptr==0){Status="SyncModelSpace signature not found; no hook installed";return false;}
                // Scanner resolves the candidate; source signature is not proof of runtime ABI.
                hook=interop.HookFromAddress<Native>(ptr,Detour);
            }
            Interlocked.Exchange(ref calls,0);Interlocked.Exchange(ref matched,0);Interlocked.Exchange(ref samples,0);Interlocked.Exchange(ref skipped,0);
            Interlocked.Exchange(ref beforeOk,0);Interlocked.Exchange(ref afterOk,0);Interlocked.Exchange(ref frameworkOk,0);Interlocked.Exchange(ref frameworkAttempts,0);
            Interlocked.Exchange(ref nextSample,0);Volatile.Write(ref latest,null);Volatile.Write(ref frameworkLatest,null);
            Volatile.Write(ref target,new Target(address,poses));deadline=now+10;nextFramework=now;
            Interlocked.Exchange(ref stopAt,Stopwatch.GetTimestamp()+10*Stopwatch.Frequency);
            Volatile.Write(ref active,1);hook.Enable();Status="Hook enabled: observing natural SyncModelSpace calls";return true;
        }catch(Exception ex){Stop();Status="Hook unavailable: "+ex.GetType().Name+" "+ex.Message;return false;}
    }
    static CaptureResult Capture(nint address,nint pose,bool allowLocal){
        try{
            var s=new SkeletonProbe();s.Sample(address,pose,allowLocal);
            if(s.Items.Length==0)return new(null,s.Status);
            int b=Array.FindIndex(s.Items,x=>x.Name=="j_sk_f_b_l"),c=Array.FindIndex(s.Items,x=>x.Name=="j_sk_f_c_l");
            if(b<0||c<0)return new(null,$"Pose {s.PoseIndex}: B/C bones missing");
            return new(new Point(s.PoseIndex,s.Items.Length,s.Space,s.Items[b].Position.X,s.Items[c].Position.X),s.Status);
        }catch(Exception ex){return new(null,"Capture exception: "+ex.GetType().Name);}
    }
    void Detour(nint pose){
        var original=hook!.Original;
        if(Volatile.Read(ref active)==0||Stopwatch.GetTimestamp()>=Interlocked.Read(ref stopAt)){original(pose);return;}
        Interlocked.Increment(ref calls);
        var t=Volatile.Read(ref target);
        if(t==null||Array.IndexOf(t.Poses,pose)<0){original(pose);return;}
        Interlocked.Increment(ref matched);
        long now=Stopwatch.GetTimestamp(),next=Interlocked.Read(ref nextSample);
        bool take=now>=next&&Interlocked.CompareExchange(ref nextSample,now+Stopwatch.Frequency/5,next)==next;
        if(!take){original(pose);return;}
        var before=Capture(t.Player,pose,true);
        long start=Stopwatch.GetTimestamp();
        original(pose);
        double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(Volatile.Read(ref active)==0||!ReferenceEquals(t,Volatile.Read(ref target)))return;
        var after=Capture(t.Player,pose,false);
        if(before.Value!=null)Interlocked.Increment(ref beforeOk);
        if(after.Value!=null)Interlocked.Increment(ref afterOk);
        if(before.Value is { } b&&after.Value is { } a&&b.Pose==a.Pose&&b.Count==a.Count)Interlocked.Increment(ref samples);
        else Interlocked.Increment(ref skipped);
        Volatile.Write(ref latest,new Observation(before,after,Environment.CurrentManagedThreadId,ms));
    }
    public void Stop(){
        bool wasActive=Interlocked.Exchange(ref active,0)!=0;
        Volatile.Write(ref target,null);
        if(wasActive)try{hook?.Disable();Status="Stopped: hook disabled";}catch(Exception e){Status="Stop failed: "+e.GetType().Name+"; unload/restart";}
    }
    public void Dispose(){if(disposed)return;disposed=true;Stop();hook?.Dispose();hook=null;}
}
