using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using System.Diagnostics;
using System.Numerics;
namespace XIVClothPhysics;

[Serializable]
public sealed class Configuration : IPluginConfiguration {
    public int Version {get;set;}=1;
    public ClothSettings Physics {get;set;}=new();
}
public sealed class Plugin : IDalamudPlugin {
    readonly IDalamudPluginInterface pi;
    readonly ICommandManager commands;
    readonly IClientState client;
    readonly IObjectTable objects;
    readonly IFramework framework;
    readonly Configuration config;
    readonly Cloth cloth=new();
    readonly SkeletonProbe bones=new();
    bool probeEnabled,sideView,english;
    double nextProbe,frameMs,solverMs;
    int substeps;
    string T(string zh,string en)=>english?en:zh;
    bool open,run=true,live,hasPlayer,haveSample;
    int pose;
    Vector3 last,origin,speed;
    float yaw,lastYaw,relativeYaw;
    uint zone;
    Quaternion rotation=Quaternion.Identity;
    double accumulator,lastTime,t;
    string status="Not sampled";
    readonly Stopwatch clock=Stopwatch.StartNew();
    const float Dt=1f/120;
    public Plugin(IDalamudPluginInterface pi,ICommandManager commands,IClientState client,IObjectTable objects,IFramework framework) {
        this.pi=pi;this.commands=commands;this.client=client;this.objects=objects;this.framework=framework;
        config=pi.GetPluginConfig() as Configuration??new();config.Physics??=new();config.Physics.Sanitize();
        commands.AddHandler("/xivcloth",new CommandInfo((_,_)=>open=!open){HelpMessage="Open read-only cloth physics preview."});
        pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenConfigUi+=Show;pi.UiBuilder.OpenMainUi+=Show;framework.Update+=Update;
    }
    void Show()=>open=true;
    void Reset(){origin=Vector3.Zero;rotation=Quaternion.Identity;accumulator=0;t=0;haveSample=false;relativeYaw=0;cloth.Reset(origin,rotation);}
    void Update(IFramework f){
        double now=clock.Elapsed.TotalSeconds,raw=now-lastTime,elapsed=Math.Clamp(raw,0,.05);lastTime=now;
        if(raw>0&&raw<1)frameMs=frameMs==0?raw*1000:frameMs*.9+raw*100;
        if(!open){haveSample=false;accumulator=0;bones.Clear();solverMs=0;substeps=0;return;}
        try {
            var player=objects.LocalPlayer;
            if(!probeEnabled||!client.IsLoggedIn||player==null)bones.Clear();
            else if(now>=nextProbe){nextProbe=now+.1; bones.Sample(player.Address);}
            hasPlayer=client.IsLoggedIn&&player!=null;
            if(hasPlayer&&player!=null){
                Vector3 p=player.Position;float r=player.Rotation;uint z=client.TerritoryType;
                if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||!float.IsFinite(r)){haveSample=false;hasPlayer=false;status="Invalid root sample";return;}
                bool rebase=!haveSample||z!=zone||Vector3.Distance(p,last)>1.5f;
                if(rebase){Reset();haveSample=true;zone=z;speed=Vector3.Zero;bones.Clear();nextProbe=0;}
                else {Vector3 delta=p-last;speed=delta/(float)Math.Max(elapsed,.001);if(live&&run){origin+=delta;relativeYaw+=MathF.IEEERemainder(r-lastYaw,2*MathF.PI);cloth.Carry(delta*(1-config.Physics.Inertia));}}
                last=p;lastYaw=yaw=r;status="Root position and yaw available";
            }else{if(haveSample)Reset();hasPlayer=haveSample=false;speed=Vector3.Zero;status="No local player";}
            if(!run||(live&&!hasPlayer)){accumulator=0;solverMs=0;substeps=0;return;}
            if(live){rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,relativeYaw);if(origin.LengthSquared()>25){cloth.Carry(-origin);origin=Vector3.Zero;}}
            accumulator+=elapsed;int steps=0;var solveStart=Stopwatch.GetTimestamp();
            while(accumulator>=Dt&&steps<4){
                steps++;
                t+=Dt;
                if(!live){float a=0,b=0;Vector3 o=Vector3.Zero;switch(pose){
                    case 1:o=new(.025f*MathF.Sin((float)t*9),.026f*MathF.Sin((float)t*18),.055f*MathF.Sin((float)t*9));b=.1f*MathF.Sin((float)t*9);break;
                    case 2:float q=(float)(t%2.4);o.Y=q<.75f?4*.28f*(q/.75f)*(1-q/.75f):0;break;
                    case 3:a=MathF.PI/2;break;case 4:b=MathF.PI/2;break;}
                    cloth.Carry((o-origin)*(1-config.Physics.Inertia));origin=o;rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,b)*Quaternion.CreateFromAxisAngle(Vector3.UnitX,a);
                }
                cloth.Step(Dt,config.Physics,origin,rotation);accumulator-=Dt;
            }
            substeps=steps;solverMs=Stopwatch.GetElapsedTime(solveStart).TotalMilliseconds;
            if(accumulator>Dt*4)accumulator=0;
            if(!cloth.IsFinite()){Reset();run=false;status="Solver reset: non-finite result";}
        }catch(Exception ex){run=false;haveSample=false;probeEnabled=false;bones.Clear();status="Paused: "+ex.GetType().Name+": "+ex.Message;}
    }
    void Draw(){if(!open)return;ImGui.SetNextWindowSize(new Vector2(650,780),ImGuiCond.FirstUseEver);bool draw=ImGui.Begin("XIV Cloth Physics v0.3.0 - Preview",ref open);try{if(!draw)return;
        ImGui.Checkbox("English UI",ref english);
        ImGui.TextUnformatted(T("唯讀預覽：不修改角色網格或骨骼","READ ONLY - no character mesh or bone writes"));
        ImGui.TextUnformatted(T($"更新頻率: {(frameMs>0?1000/frameMs:0):F1} Hz | 解算: {solverMs:F3} ms | 子步: {substeps}",$"Update rate: {(frameMs>0?1000/frameMs:0):F1} Hz | Solver: {solverMs:F3} ms | Substeps: {substeps}"));
        ImGui.TextUnformatted(status=="Root position and yaw available"?T("角色位置與轉向可讀取",status):status);ImGui.TextUnformatted(T($"本機角色: {hasPlayer} | 地圖: {zone} | 轉向: {yaw:F2}",$"Local player: {hasPlayer} | Zone: {zone} | yaw: {yaw:F2}"));
        ImGui.TextUnformatted(T($"速度: {speed.Length():F2} m/s | 垂直: {speed.Y:F2}",$"Speed: {speed.Length():F2} m/s | vertical: {speed.Y:F2}"));
        ImGui.TextUnformatted(T($"節點: {cloth.P.Length} | 碰撞: {cloth.Contacts} / {cloth.SelfContacts}",$"Nodes: {cloth.P.Length} | Contacts: {cloth.Contacts} / {cloth.SelfContacts}"));
        if(ImGui.Checkbox(T("跟隨角色根節點（非骨骼姿勢）","Live root motion (not skeleton pose)"),ref live))Reset();
        if(!live){string[] poses={T("站立","Stand"),T("跑步","Run"),T("跳躍","Jump"),T("仰躺","Lie"),T("側躺","Side")};for(int i=0;i<poses.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(poses[i],pose==i)){pose=i;Reset();}}}
        if(ImGui.Checkbox(T("執行模擬","Run simulation"),ref run))Reset();ImGui.SameLine();if(ImGui.Button(T("重置布料","Reset cloth")))Reset();
        var s=config.Physics;ImGui.SliderFloat(T("重力 (m/s^2)","Gravity (m/s^2)"),ref s.Gravity,0,20);ImGui.SliderFloat(T("拉伸硬度","Stretch stiffness"),ref s.Stretch,0,1);ImGui.SliderFloat(T("彎曲阻力","Bending stiffness"),ref s.Bend,0,1);ImGui.SliderFloat(T("阻尼 (1/s)","Damping (1/s)"),ref s.Damping,0,12);ImGui.SliderFloat(T("慣性","Inertia"),ref s.Inertia,0,1);
        float mm=s.Gap*1000;if(ImGui.SliderFloat(T("碰撞間距 (mm)","Collision gap (mm)"),ref mm,1,8))s.Gap=mm/1000;ImGui.SliderInt(T("解算迭代次數","Solver iterations"),ref s.Iterations,3,15);ImGui.Checkbox(T("身體碰撞","Body collision"),ref s.Body);ImGui.SameLine();ImGui.Checkbox(T("粒子自我碰撞","Particle self collision"),ref s.Self);
        if(ImGui.Button(T("儲存設定","Save settings")))pi.SavePluginConfig(config);ImGui.SameLine();if(ImGui.Button(T("恢復預設","Defaults"))){config.Physics=new();Reset();}
        ImGui.TextUnformatted(T("測試布料線框（非實際衣物）","Procedural two-panel wireframe preview"));
        Preview();ImGui.TextWrapped(T("尚未控制衣物。仰躺與側躺為合成姿勢；目前碰撞僅為簡化軀幹。","No actual equipment motion yet. Lie/Side are synthetic poses. Live mode follows root position and yaw only. No arms, floor or exact triangle collisions."));
        DrawBones();
    }finally{ImGui.End();}}
    void Preview(){var size=new Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),200);var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();dl.AddRectFilled(top,top+size,0xFF202027);float scale=Math.Min(size.X/.65f,size.Y/.48f);
        Vector2 Project(Vector3 v)=>top+new Vector2(size.X*.5f+scale*v.X,size.Y*.5f-scale*v.Y);
        foreach(var edge in cloth.Edges){var a=Project(Cloth.Local(cloth.P[edge.A],origin,rotation));var b=Project(Cloth.Local(cloth.P[edge.B],origin,rotation));dl.AddLine(a,b,0xFFB9C385,1);}
        for(int i=0;i<cloth.P.Length;i++)if(cloth.W[i]==0){var p=Project(Cloth.Local(cloth.P[i],origin,rotation));dl.AddCircleFilled(p,1.6f,0xFF66A9F0);}
        ImGui.Dummy(size);
    }
    void DrawBones(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("實驗性骨骼診斷（唯讀，10 Hz）","Experimental skeleton diagnostic (read-only, 10 Hz)"));
        if(ImGui.Checkbox(T("啟用骨骼讀取","Enable skeleton probe"),ref probeEnabled)){bones.Clear();nextProbe=0;}
        ImGui.TextWrapped(T("僅限已核對的 13.0.0.16；讀取未同步時略過。可能與客戶端更新不相容。","Only verified assembly version 13.0.0.16; skips unsynced samples. Client updates may be incompatible."));
        if(!probeEnabled)return;
        ImGui.TextUnformatted(bones.Status);
        ImGui.TextUnformatted(T($"骨骼: {bones.Items.Length} | Pose: {bones.PoseIndex} | 讀取: {bones.ElapsedMs:F2} ms",$"Bones: {bones.Items.Length} | Pose: {bones.PoseIndex} | Read: {bones.ElapsedMs:F2} ms"));
        if(bones.Items.Length==0)return;
        ImGui.Checkbox(T("側面投影","Side projection"),ref sideView);
        var size=new Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),260);
        var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();
        dl.AddRectFilled(top,top+size,0xFF202027);
        var items=bones.Items;
        Vector2 Axis(Vector3 p)=>new(sideView?p.Z:p.X,-p.Y);
        var lo=Axis(items[0].Position);var hi=lo;
        foreach(var b in items){var p=Axis(b.Position);lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
        var extent=Vector2.Max(hi-lo,new Vector2(.1f));float scale=Math.Min((size.X-20)/extent.X,(size.Y-20)/extent.Y);
        Vector2 Project(Vector3 p)=>top+size*.5f+(Axis(p)-(lo+hi)*.5f)*scale;
        for(int i=0;i<items.Length;i++){var b=items[i];var p=Project(b.Position);if(b.Parent>=0&&b.Parent<items.Length)dl.AddLine(p,Project(items[b.Parent].Position),0xFFB9C385,1);dl.AddCircleFilled(p,1.8f,0xFF66A9F0);}
        ImGui.Dummy(size);
        foreach(var name in new[]{"n_root","j_kosi","j_sebo_a","j_sebo_b","j_sebo_c","j_kubi","j_kao","j_ude_a_l","j_ude_a_r","j_mune_l","j_mune_r","j_sk_f_a_l","j_sk_f_a_r"}){
            var index=Array.FindIndex(items,b=>b.Name==name);
            if(index<0)continue;var b=items[index];var p=b.Position;var q=b.Rotation;
            ImGui.TextUnformatted($"{name}: ({p.X:F3}, {p.Y:F3}, {p.Z:F3}) q({q.X:F2}, {q.Y:F2}, {q.Z:F2}, {q.W:F2})");
        }
        ImGui.TextWrapped(T("模型空間座標，尚未轉成世界空間；不推定實際躺姿，不驅動碰撞或衣物。","Model-space coordinates; not world-space. No real pose classification, collider driving or cloth writes yet."));
    }
    public void Dispose(){framework.Update-=Update;pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenConfigUi-=Show;pi.UiBuilder.OpenMainUi-=Show;commands.RemoveHandler("/xivcloth");}
}
