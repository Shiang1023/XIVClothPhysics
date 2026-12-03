using System.Diagnostics;
using System.Threading;
using Dalamud.Game;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace XIVClothPhysics;

// Natural SyncModelSpace callback previously observed on Taiwan API13 in v0.4C3.
// Original always runs. No forced sync, native accessor or sync flag edits.
// A synchronized cache is not proof of the final skinning stage.
internal sealed class PostPhysicsProbe : IDisposable {
    const string Signature="48 83 EC 18 80 79 38 00";
    delegate void Native(nint pose);
    readonly ISigScanner scanner;
    readonly IGameInteropProvider interop;
    Hook<Native>? hook;
    sealed class BoneState {
        public bool HasBaseline,HasWritten;
        public float Baseline,Original,Written;
    }
    sealed class Session(SkeletonProbe.WriteTarget target,float offset,int axis,int mask,long now) {
        public readonly SkeletonProbe.WriteTarget Target=target;
        public readonly float Offset=offset;
        public readonly int Axis=axis, Mask=mask;
        public readonly long EndWrite=now+3*Stopwatch.Frequency, End=now+4*Stopwatch.Frequency;
        public readonly BoneState A=new(),B=new();
        public int Done,Busy;
        public long NextWrite;
    }
    Session? session;
    int active,calls,writes,skipped,matches,misses,restored,replaced,unsynced,ready,matched,transitions,throttled,aWrites,bWrites;
    public int AWrites=>Volatile.Read(ref aWrites);
    public int BWrites=>Volatile.Read(ref bWrites);
    public int Matched=>Volatile.Read(ref matched);
    public int Transitions=>Volatile.Read(ref transitions);
    public int Throttled=>Volatile.Read(ref throttled);
    string lastGate="Not sampled";
    public string LastGate=>Volatile.Read(ref lastGate);
    public int Unsynced=>Volatile.Read(ref unsynced);
    public int Ready=>Volatile.Read(ref ready);
    bool disposed,disableFailed;
    string status="Idle - no hook active";
    public string Status=>Volatile.Read(ref status);
    void SetStatus(string s)=>Volatile.Write(ref status,s);
    internal sealed record Reading(string Name,float Before,float Target,float After,byte ModelSync,byte LocalSync,int ThreadId);
    Reading? latestA,latestB;
    public Reading? LatestA=>Volatile.Read(ref latestA);
    public Reading? LatestB=>Volatile.Read(ref latestB);
    public int Calls=>Volatile.Read(ref calls);
    public int Writes=>Volatile.Read(ref writes);
    public int Skipped=>Volatile.Read(ref skipped);
    public int Matches=>Volatile.Read(ref matches);
    public int Misses=>Volatile.Read(ref misses);
    public int Restored=>Volatile.Read(ref restored);
    public int Replaced=>Volatile.Read(ref replaced);
    public PostPhysicsProbe(ISigScanner scanner,IGameInteropProvider interop){this.scanner=scanner;this.interop=interop;}
    public bool UpdateTarget(nint player,double now,int side,float offset,int axis,int mask){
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
            if(!float.IsFinite(offset)||axis<0||axis>2||mask<1||mask>3||!SkeletonProbe.TryWriteTarget(player,side,out var target)||target==null){
                SetStatus("Blocked: outfit/race/pose/chain check failed");return false;
            }
            if(hook==null){
                if(!scanner.TryScanText(Signature,out var ptr)||ptr==0){SetStatus("SyncModelSpace signature not found; no hook installed");return false;}
                hook=interop.HookFromAddress<Native>(ptr,Detour);
            }
            Interlocked.Exchange(ref calls,0);Interlocked.Exchange(ref writes,0);Interlocked.Exchange(ref skipped,0);
            Interlocked.Exchange(ref matches,0);Interlocked.Exchange(ref misses,0);Interlocked.Exchange(ref restored,0);Interlocked.Exchange(ref replaced,0);
            Interlocked.Exchange(ref unsynced,0);Interlocked.Exchange(ref ready,0);Interlocked.Exchange(ref matched,0);Interlocked.Exchange(ref transitions,0);Interlocked.Exchange(ref throttled,0);Volatile.Write(ref lastGate,"Not sampled");
            Volatile.Write(ref latestA,null);Volatile.Write(ref latestB,null);Interlocked.Exchange(ref aWrites,0);Interlocked.Exchange(ref bWrites,0);
            Volatile.Write(ref session,new Session(target,Math.Clamp(offset,-.05f,.05f),axis,mask,Stopwatch.GetTimestamp()));
            Volatile.Write(ref active,1);hook.Enable();SetStatus("Running: natural model sync single-side offset");return true;
        }catch(Exception ex){SetStatus("Hook unavailable: "+ex.GetType().Name+" "+ex.Message);Stop();return false;}
    }
    bool Apply(Session s,int bone,BoneState state,string name){
        if(Volatile.Read(ref active)==0||!ReferenceEquals(s,Volatile.Read(ref session)))return false;
        if(!SkeletonProbe.TryAccessAxis(s.Target,bone,s.Axis,out var addr,out var x))return false;
        if(!state.HasBaseline){state.Baseline=x;state.HasBaseline=true;}
        float goal=state.Baseline+s.Offset*(s.Axis==0&&s.Target.Side==1?-1:1);
        if(MathF.Abs(goal-x)>.075f)return false;
        if(!state.HasWritten||MathF.Abs(x-state.Written)>.0001f)state.Original=x;
        state.Written=goal;state.HasWritten=true;
        if(!SkeletonProbe.TryWriteAxis(s.Target,addr,s.Axis,goal,out var after,out var model,out var local)){
            Interlocked.Increment(ref misses);return false;
        }
        Interlocked.Increment(ref writes);
        if(MathF.Abs(after-goal)<=.0001f)Interlocked.Increment(ref matches);else Interlocked.Increment(ref misses);
        var reading=new Reading(name,x,goal,after,model,local,Environment.CurrentManagedThreadId);
        if(bone==s.Target.A){Volatile.Write(ref latestA,reading);Interlocked.Increment(ref aWrites);}
        else{Volatile.Write(ref latestB,reading);Interlocked.Increment(ref bWrites);}
        return MathF.Abs(after-goal)<=.0001f;
    }
    bool Recover(Session s,int bone,BoneState state){
        if(!state.HasWritten)return true;
        if(Volatile.Read(ref active)==0||!SkeletonProbe.TryAccessAxis(s.Target,bone,s.Axis,out var addr,out var x))return false;
        if(MathF.Abs(x-state.Written)>.0001f){Interlocked.Increment(ref replaced);state.HasWritten=false;return true;}
        if(!SkeletonProbe.TryWriteAxis(s.Target,addr,s.Axis,state.Original,out var after,out _,out _)||
           MathF.Abs(after-state.Original)>.0001f)return false;
        Interlocked.Increment(ref restored);state.HasWritten=false;return true;
    }
    void Detour(nint pose){
        var original=hook!.Original;
        var s=Volatile.Read(ref session);
        if(Volatile.Read(ref active)==0||s==null||Volatile.Read(ref s.Done)!=0||Stopwatch.GetTimestamp()>=s.End){original(pose);return;}
        Interlocked.Increment(ref calls);
        if(pose!=s.Target.Pose){original(pose);return;}
        Interlocked.Increment(ref matched);
        bool beforeOk=false;byte beforeModel=0,beforeLocal=0;
        try{beforeOk=SkeletonProbe.TrySyncFlags(s.Target,out beforeModel,out beforeLocal);}catch{}
        original(pose);
        if(Volatile.Read(ref active)==0||!ReferenceEquals(s,Volatile.Read(ref session))||Volatile.Read(ref s.Done)!=0)return;
        if(!beforeOk||beforeModel!=0||beforeLocal==0)return;
        try{
            if(!SkeletonProbe.TrySyncFlags(s.Target,out var model,out var local)||model==0){Interlocked.Increment(ref unsynced);return;}
            Interlocked.Increment(ref transitions);
            if(Interlocked.CompareExchange(ref s.Busy,1,0)!=0){Interlocked.Increment(ref skipped);return;}
            try{
                if(Volatile.Read(ref active)==0||!ReferenceEquals(s,Volatile.Read(ref session))||Volatile.Read(ref s.Done)!=0)return;
                long now=Stopwatch.GetTimestamp();
                if(now>=s.End)return;
                if(now<s.NextWrite){Interlocked.Increment(ref throttled);return;}
                s.NextWrite=now+Math.Max(1,Stopwatch.Frequency/120);
                var gate=SkeletonProbe.InspectTarget(s.Target,out var reason);
                Volatile.Write(ref lastGate,reason);
                if(gate==SkeletonProbe.TargetState.Invalid){SetStatus("Stopped: "+reason+"; redraw if needed");Volatile.Write(ref s.Done,1);return;}
                if(gate!=SkeletonProbe.TargetState.Ready||!SkeletonProbe.TrySyncFlags(s.Target,out model,out local)||model==0){Interlocked.Increment(ref skipped);Interlocked.Increment(ref unsynced);return;}
                Interlocked.Increment(ref ready);
                bool ok=true;
                if(now<s.EndWrite){
                    string suffix=s.Target.Side==0?"_l":"_r";
                    ok=((s.Mask&1)==0||Apply(s,s.Target.A,s.A,"j_sk_f_a"+suffix))&&((s.Mask&2)==0||Apply(s,s.Target.B,s.B,"j_sk_f_b"+suffix));
                    if(ok)return;
                    Interlocked.Increment(ref skipped);
                }
                bool rb=Recover(s,s.Target.A,s.A),rc=Recover(s,s.Target.B,s.B);
                SetStatus(rb&&rc?(ok?"Finished: matching values restored or replaced":"Stopped after write check; recovery attempted"):"Stopped: recovery incomplete; redraw/relog");
                Volatile.Write(ref s.Done,1);
            }finally{Volatile.Write(ref s.Busy,0);}
        }catch(Exception ex){Interlocked.Increment(ref skipped);SetStatus("Sync probe stopped: "+ex.GetType().Name+"; redraw/relog");Volatile.Write(ref s.Done,1);}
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
