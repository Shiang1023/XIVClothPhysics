using System.Diagnostics;
using System.Threading;
using Dalamud.Game;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace XIVClothPhysics;

// Candidate from cycleapple/Brio api13-tw 6d4e3bd. Always call the original.
// Unlike V0.4B, use the native pose accessor after the physics function, not Framework.Update.
// This is still an experimental GPose-derived approach outside GPose, not a verified render barrier.
internal sealed class PostPhysicsProbe : IDisposable {
    const string Signature="48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 56 48 83 EC ?? 48 8B 59 ?? 45 33 E4";
    delegate nint Native(nint a1);
    readonly ISigScanner scanner;
    readonly IGameInteropProvider interop;
    Hook<Native>? hook;
    sealed class BoneState {
        public bool HasBaseline,HasWritten;
        public float Baseline,Original,Written;
    }
    sealed class Session(SkeletonProbe.WriteTarget target,float offset,long now) {
        public readonly SkeletonProbe.WriteTarget Target=target;
        public readonly float Offset=offset;
        public readonly long EndWrite=now+3*Stopwatch.Frequency, End=now+4*Stopwatch.Frequency;
        public readonly BoneState B=new(),C=new();
        public int Done,Busy;
    }
    Session? session;
    int active,calls,writes,skipped,matches,misses,restored,replaced,unsynced,ready;
    string lastGate="Not sampled";
    public string LastGate=>Volatile.Read(ref lastGate);
    public int Unsynced=>Volatile.Read(ref unsynced);
    public int Ready=>Volatile.Read(ref ready);
    bool disposed,disableFailed;
    string status="Idle - no hook active";
    public string Status=>Volatile.Read(ref status);
    void SetStatus(string s)=>Volatile.Write(ref status,s);
    internal sealed record Reading(string Name,float Before,float Target,float After,byte ModelSync,byte LocalSync,int ThreadId);
    Reading? latest;
    public Reading? Latest=>Volatile.Read(ref latest);
    public int Calls=>Volatile.Read(ref calls);
    public int Writes=>Volatile.Read(ref writes);
    public int Skipped=>Volatile.Read(ref skipped);
    public int Matches=>Volatile.Read(ref matches);
    public int Misses=>Volatile.Read(ref misses);
    public int Restored=>Volatile.Read(ref restored);
    public int Replaced=>Volatile.Read(ref replaced);
    public PostPhysicsProbe(ISigScanner scanner,IGameInteropProvider interop){this.scanner=scanner;this.interop=interop;}
    public bool UpdateTarget(nint player,double now,int side,float offset){
        if(disposed||disableFailed||player==0){Stop();return false;}
        var s=Volatile.Read(ref session);
        if(Volatile.Read(ref active)!=0&&s!=null){
            if(Volatile.Read(ref s.Done)!=0){Stop();return false;}
            if(Stopwatch.GetTimestamp()>=s.End){SetStatus(Writes==0?"Finished: no writes accepted; see gate diagnostics":"Timeout; recovery may be incomplete. Redraw if needed.");Stop();return false;}
            if(player!=s.Target.Player){SetStatus("Player changed; redraw if needed");Stop();return false;}
            var gate=SkeletonProbe.InspectTarget(s.Target,out var reason);
            if(gate==SkeletonProbe.TargetState.Invalid){SetStatus("Framework stopped: "+reason+"; redraw if needed");Stop();return false;}
            return true;
        }
        try{
            if(!float.IsFinite(offset)||!SkeletonProbe.TryWriteTarget(player,side,out var target)||target==null){
                SetStatus("Blocked: outfit/race/pose/chain check failed");return false;
            }
            if(hook==null){
                if(!scanner.TryScanText(Signature,out var ptr)||ptr==0){SetStatus("Physics signature not found; no hook installed");return false;}
                hook=interop.HookFromAddress<Native>(ptr,Detour);
            }
            Interlocked.Exchange(ref calls,0);Interlocked.Exchange(ref writes,0);Interlocked.Exchange(ref skipped,0);
            Interlocked.Exchange(ref matches,0);Interlocked.Exchange(ref misses,0);Interlocked.Exchange(ref restored,0);Interlocked.Exchange(ref replaced,0);
            Interlocked.Exchange(ref unsynced,0);Interlocked.Exchange(ref ready,0);Volatile.Write(ref lastGate,"Not sampled");
            Volatile.Write(ref latest,null);
            Volatile.Write(ref session,new Session(target,Math.Clamp(offset,.005f,.05f),Stopwatch.GetTimestamp()));
            Volatile.Write(ref active,1);hook.Enable();SetStatus("Running: native post-physics single-side offset");return true;
        }catch(Exception ex){SetStatus("Hook unavailable: "+ex.GetType().Name+" "+ex.Message);Stop();return false;}
    }
    bool Apply(Session s,int bone,BoneState state,string name){
        if(Volatile.Read(ref active)==0||!ReferenceEquals(s,Volatile.Read(ref session)))return false;
        if(!SkeletonProbe.TryAccessX(s.Target,bone,out var addr,out var x))return false;
        if(!state.HasBaseline){state.Baseline=x;state.HasBaseline=true;}
        float goal=state.Baseline+(s.Target.Side==0?1:-1)*s.Offset;
        if(MathF.Abs(goal-x)>.075f)return false;
        if(!state.HasWritten||MathF.Abs(x-state.Written)>.0001f)state.Original=x;
        state.Written=goal;state.HasWritten=true;
        if(!SkeletonProbe.TryWriteX(s.Target,addr,goal,out var after,out var model,out var local)){
            Interlocked.Increment(ref misses);return false;
        }
        Interlocked.Increment(ref writes);
        if(MathF.Abs(after-goal)<=.0001f)Interlocked.Increment(ref matches);else Interlocked.Increment(ref misses);
        Volatile.Write(ref latest,new Reading(name,x,goal,after,model,local,Environment.CurrentManagedThreadId));
        return MathF.Abs(after-goal)<=.0001f;
    }
    bool Recover(Session s,int bone,BoneState state){
        if(!state.HasWritten)return true;
        if(Volatile.Read(ref active)==0||!SkeletonProbe.TryAccessX(s.Target,bone,out var addr,out var x))return false;
        if(MathF.Abs(x-state.Written)>.0001f){Interlocked.Increment(ref replaced);state.HasWritten=false;return true;}
        if(!SkeletonProbe.TryWriteX(s.Target,addr,state.Original,out var after,out _,out _)||
           MathF.Abs(after-state.Original)>.0001f)return false;
        Interlocked.Increment(ref restored);state.HasWritten=false;return true;
    }
    nint Detour(nint a1){
        var original=hook!.Original;
        var result=original(a1);
        if(Volatile.Read(ref active)==0)return result;
        var s=Volatile.Read(ref session);
        if(s==null||Volatile.Read(ref s.Done)!=0||Stopwatch.GetTimestamp()>=s.End)return result;
        Interlocked.Increment(ref calls);
        if(Interlocked.CompareExchange(ref s.Busy,1,0)!=0){Interlocked.Increment(ref skipped);return result;}
        try{
            if(Volatile.Read(ref active)==0||!ReferenceEquals(s,Volatile.Read(ref session)))return result;
            var gate=SkeletonProbe.InspectTarget(s.Target,out var reason);
            Volatile.Write(ref lastGate,reason);
            if(gate==SkeletonProbe.TargetState.Unsynchronized){
                Interlocked.Increment(ref unsynced);Interlocked.Increment(ref skipped);
                return result; // never invoke native accessor or write on this sample
            }
            if(gate==SkeletonProbe.TargetState.Invalid){
                Interlocked.Increment(ref skipped);SetStatus("Stopped after physics: "+reason+"; redraw if needed.");
                Volatile.Write(ref s.Done,1);return result;
            }
            Interlocked.Increment(ref ready);
            if(Stopwatch.GetTimestamp()>=s.EndWrite&&Writes==0){
                SetStatus("Finished: no writes accepted; see gate diagnostics");Volatile.Write(ref s.Done,1);return result;
            }
            bool ok=true;
            if(Stopwatch.GetTimestamp()<s.EndWrite){
                string suffix=s.Target.Side==0?"_l":"_r";
                ok=Apply(s,s.Target.B,s.B,"j_sk_f_b"+suffix)&&Apply(s,s.Target.C,s.C,"j_sk_f_c"+suffix);
                if(ok)return result;
                Interlocked.Increment(ref skipped);
            }
            // Automatic recovery occurs on this same candidate native callback, never Framework.
            bool rb=Recover(s,s.Target.B,s.B),rc=Recover(s,s.Target.C,s.C);
            SetStatus(rb&&rc?(ok?"Finished: matching values restored or replaced":"Stopped after write check; recovery attempted"):"Stopped: recovery incomplete; redraw/relog");
            Volatile.Write(ref s.Done,1);
        }catch(Exception ex){Interlocked.Increment(ref skipped);SetStatus("Native probe stopped: "+ex.GetType().Name+"; redraw/relog");Volatile.Write(ref s.Done,1);}
        finally{Volatile.Write(ref s.Busy,0);}
        return result;
    }
    public void Stop(){
        bool wasActive=Interlocked.Exchange(ref active,0)!=0;
        var s=Interlocked.Exchange(ref session,null);
        if(wasActive){
            if(s!=null&&Volatile.Read(ref s.Done)==0&&Status.StartsWith("Running"))SetStatus("Stopped manually; redraw/relog if needed");
            try{hook?.Disable();}catch(Exception e){disableFailed=true;SetStatus("Hook disable failed: "+e.GetType().Name+"; restart game");}
        }
    }
    public void Dispose(){if(disposed)return;disposed=true;Stop();hook?.Dispose();hook=null;}
}
