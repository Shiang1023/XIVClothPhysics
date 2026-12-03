using System.Diagnostics;
using System.Threading;
using Dalamud.Game;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace XIVClothPhysics;

// Candidate from cycleapple/Brio api13-tw commit 6d4e3bdb8ba37e6a159047c5bea0b804df42ddb2,
// SkeletonService.cs. Original is always called. Do not suppress native physics.
// The scan and ABI still require validation on the local build. No writes to game pose data.
internal sealed class PostPhysicsProbe : IDisposable {
    const string Signature="48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 56 48 83 EC ?? 48 8B 59 ?? 45 33 E4";
    delegate nint Native(nint a1);
    readonly ISigScanner scanner;
    readonly IGameInteropProvider interop;
    Hook<Native>? hook;
    nint player;
    int active,calls,samples,skipped;
    long nextSample;
    double deadline;
    bool disposed;
    public string Status {get;private set;}="Idle - no hook active";
    internal sealed record Point(int Pose,int Count,float B,float C);
    internal sealed record Observation(Point Before,Point After,int ThreadId,double NativeMs);
    Observation? latest;
    public Observation? Latest=>Volatile.Read(ref latest);
    public int Calls=>Volatile.Read(ref calls);
    public int Samples=>Volatile.Read(ref samples);
    public int Skipped=>Volatile.Read(ref skipped);
    public PostPhysicsProbe(ISigScanner scanner,IGameInteropProvider interop){this.scanner=scanner;this.interop=interop;}
    public bool UpdateTarget(nint address,double now){
        if(disposed||address==0)return false;
        if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16"){Stop();Status="Blocked: unsupported Dalamud assembly";return false;}
        if(Volatile.Read(ref active)!=0){
            if(now>=deadline||address!=Volatile.Read(ref player)){Stop();Status="Finished: hook disabled";return false;}
            return true;
        }
        try {
            if(hook==null){
                if(!scanner.TryScanText(Signature,out var ptr)||ptr==0){Status="Candidate signature not found; no hook installed";return false;}
                hook=interop.HookFromAddress<Native>(ptr,Detour);
            }
            Interlocked.Exchange(ref calls,0);Interlocked.Exchange(ref samples,0);Interlocked.Exchange(ref skipped,0);
            Interlocked.Exchange(ref nextSample,0);Volatile.Write(ref latest,null);
            Volatile.Write(ref player,address);deadline=now+10;
            Volatile.Write(ref active,1);
            hook.Enable();Status="Hook enabled: observing original physics call";
            return true;
        }catch(Exception e){Stop();Status="Hook unavailable: "+e.GetType().Name+" "+e.Message;return false;}
    }
    static Point? Capture(nint address){
        var s=new SkeletonProbe();s.Sample(address);
        if(s.Items.Length==0)return null;
        int b=Array.FindIndex(s.Items,x=>x.Name=="j_sk_f_b_l");
        int c=Array.FindIndex(s.Items,x=>x.Name=="j_sk_f_c_l");
        return b<0||c<0?null:new(s.PoseIndex,s.Items.Length,s.Items[b].Position.X,s.Items[c].Position.X);
    }
    nint Detour(nint a1){
        var original=hook!.Original;
        if(Volatile.Read(ref active)==0)return original(a1);
        Interlocked.Increment(ref calls);
        nint address=Volatile.Read(ref player);
        long now=Stopwatch.GetTimestamp(),next=Interlocked.Read(ref nextSample);
        bool take=address!=0&&now>=next&&Interlocked.CompareExchange(ref nextSample,now+Stopwatch.Frequency/5,next)==next;
        Point? before=null;
        if(take){try{before=Capture(address);}catch{before=null;}}
        long start=Stopwatch.GetTimestamp();
        var result=original(a1);
        double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(take&&Volatile.Read(ref active)!=0&&address==Volatile.Read(ref player)){
            try{
                var after=Capture(address);
                if(before!=null&&after!=null&&before.Pose==after.Pose&&before.Count==after.Count){
                    Volatile.Write(ref latest,new Observation(before,after,Environment.CurrentManagedThreadId,ms));
                    Interlocked.Increment(ref samples);
                }else Interlocked.Increment(ref skipped);
            }catch{Interlocked.Increment(ref skipped);}
        }
        return result;
    }
    public void Stop(){
        bool wasActive=Interlocked.Exchange(ref active,0)!=0;
        Volatile.Write(ref player,0);
        if(wasActive){
            try{hook?.Disable();Status="Stopped: hook disabled";}
            catch(Exception e){Status="Stop failed: "+e.GetType().Name+"; unload/restart";}
        }
    }
    public void Dispose(){if(disposed)return;disposed=true;Stop();hook?.Dispose();hook=null;}
}
