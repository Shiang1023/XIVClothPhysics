using Dalamud.Configuration;
using Dalamud.Game;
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
    string renderReport="尚未取樣 / Not sampled";
    readonly PostPhysicsProbe postPhysics;
    bool postProbeEnabled,postConsent;
    int postSide,postAxis=1,postMask=3;
    float postOffset=.03f;
    bool skirtOnly;
    bool probeEnabled,sideView,english;
    bool followSkeleton,bodyReady,collisionViewSide,showColliders=true;
    float torsoRadius=.105f,waistRadius=.085f,armRadius=.045f,frontOffset=.025f;
    Vector3 rootMotion;
    readonly List<BodyCapsule> capsules=new();
    string bodyStatus="Waiting for skeleton";
    float tilt;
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
    public Plugin(IDalamudPluginInterface pi,ICommandManager commands,IClientState client,IObjectTable objects,IFramework framework,ISigScanner scanner,IGameInteropProvider interop) {
        this.pi=pi;this.commands=commands;this.client=client;this.objects=objects;this.framework=framework;
        postPhysics=new(scanner,interop);
        config=pi.GetPluginConfig() as Configuration??new();config.Physics??=new();config.Physics.Sanitize();
        commands.AddHandler("/xivcloth",new CommandInfo((_,_)=>open=!open){HelpMessage="Open read-only cloth physics preview."});
        pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenConfigUi+=Show;pi.UiBuilder.OpenMainUi+=Show;framework.Update+=Update;
    }
    void Show()=>open=true;
    void Reset(){origin=Vector3.Zero;rootMotion=Vector3.Zero;rotation=Quaternion.Identity;accumulator=0;t=0;haveSample=false;relativeYaw=0;bodyReady=false;capsules.Clear();cloth.Reset(origin,rotation);}
    void Update(IFramework f){
        double now=clock.Elapsed.TotalSeconds,raw=now-lastTime,elapsed=Math.Clamp(raw,0,.05);lastTime=now;
        if(raw>0&&raw<1)frameMs=frameMs==0?raw*1000:frameMs*.9+raw*100;
        if(!open){postPhysics.Stop();postProbeEnabled=false;haveSample=false;accumulator=0;bones.Clear();bodyReady=false;capsules.Clear();solverMs=0;substeps=0;return;}
        try {
            var player=objects.LocalPlayer;
            if(!postProbeEnabled||!client.IsLoggedIn||player==null){postPhysics.Stop();postProbeEnabled=false;}
            else if(!postPhysics.UpdateTarget(player.Address,now,postSide,postOffset,postAxis,postMask))postProbeEnabled=false;
            if(!probeEnabled||!client.IsLoggedIn||player==null)bones.Clear();
            else if(now>=nextProbe){nextProbe=now+.1; bones.Sample(player.Address);}
            hasPlayer=client.IsLoggedIn&&player!=null;
            if(hasPlayer&&player!=null){
                Vector3 p=player.Position;float r=player.Rotation;uint z=client.TerritoryType;
                if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||!float.IsFinite(r)){postPhysics.Stop();postProbeEnabled=false;haveSample=false;hasPlayer=false;status="Invalid root sample";return;}
                bool rebase=!haveSample||z!=zone||Vector3.Distance(p,last)>1.5f;
                if(rebase){postPhysics.Stop();postProbeEnabled=false;Reset();haveSample=true;zone=z;speed=Vector3.Zero;bones.Clear();nextProbe=0;}
                else {Vector3 delta=p-last;speed=delta/(float)Math.Max(elapsed,.001);if(followSkeleton&&run){rootMotion+=delta;}else if(live&&run){origin+=delta;relativeYaw+=MathF.IEEERemainder(r-lastYaw,2*MathF.PI);cloth.Carry(delta*(1-config.Physics.Inertia));}}
                last=p;lastYaw=yaw=r;status="Root position and yaw available";
            }else{if(haveSample)Reset();hasPlayer=haveSample=false;speed=Vector3.Zero;status="No local player";}
            if(!run||((live||followSkeleton)&&!hasPlayer)){accumulator=0;solverMs=0;substeps=0;bodyReady=false;capsules.Clear();return;}
            if(followSkeleton&&!UpdateBody()){accumulator=0;solverMs=0;substeps=0;return;}
            if(live&&!followSkeleton){rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,relativeYaw);if(origin.LengthSquared()>25){cloth.Carry(-origin);origin=Vector3.Zero;}}
            accumulator+=elapsed;int steps=0;var solveStart=Stopwatch.GetTimestamp();
            while(accumulator>=Dt&&steps<4){
                steps++;
                t+=Dt;
                if(!live&&!followSkeleton){float a=0,b=0;Vector3 o=Vector3.Zero;switch(pose){
                    case 1:o=new(.025f*MathF.Sin((float)t*9),.026f*MathF.Sin((float)t*18),.055f*MathF.Sin((float)t*9));b=.1f*MathF.Sin((float)t*9);break;
                    case 2:float q=(float)(t%2.4);o.Y=q<.75f?4*.28f*(q/.75f)*(1-q/.75f):0;break;
                    case 3:a=MathF.PI/2;break;case 4:b=MathF.PI/2;break;}
                    cloth.Carry((o-origin)*(1-config.Physics.Inertia));origin=o;rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,b)*Quaternion.CreateFromAxisAngle(Vector3.UnitX,a);
                }
                cloth.Step(Dt,config.Physics,origin,rotation,followSkeleton?capsules:null);accumulator-=Dt;
            }
            substeps=steps;solverMs=Stopwatch.GetElapsedTime(solveStart).TotalMilliseconds;
            if(accumulator>Dt*4)accumulator=0;
            if(!cloth.IsFinite()){Reset();run=false;status="Solver reset: non-finite result";}
        }catch(Exception ex){postPhysics.Stop();postProbeEnabled=false;run=false;haveSample=false;probeEnabled=false;bones.Clear();status="Paused: "+ex.GetType().Name+": "+ex.Message;}
    }
    void Draw(){if(!open)return;ImGui.SetNextWindowSize(new Vector2(650,780),ImGuiCond.FirstUseEver);bool draw=ImGui.Begin("XIV Cloth Physics v0.4.9 - Preview",ref open);try{if(!draw)return;
        ImGui.Checkbox("English UI",ref english);
        ImGui.TextUnformatted(T("布料預覽 + 選擇性 A/B 節偏移實驗","Cloth preview + opt-in A/B offset experiment"));
        ImGui.TextUnformatted(T($"更新頻率: {(frameMs>0?1000/frameMs:0):F1} Hz | 解算: {solverMs:F3} ms | 子步: {substeps}",$"Update rate: {(frameMs>0?1000/frameMs:0):F1} Hz | Solver: {solverMs:F3} ms | Substeps: {substeps}"));
        ImGui.TextUnformatted(status=="Root position and yaw available"?T("角色位置與轉向可讀取",status):status);ImGui.TextUnformatted(T($"本機角色: {hasPlayer} | 地圖: {zone} | 轉向: {yaw:F2}",$"Local player: {hasPlayer} | Zone: {zone} | yaw: {yaw:F2}"));
        ImGui.TextUnformatted(T($"速度: {speed.Length():F2} m/s | 垂直: {speed.Y:F2}",$"Speed: {speed.Length():F2} m/s | vertical: {speed.Y:F2}"));
        ImGui.TextUnformatted(T($"節點: {cloth.P.Length} | 碰撞: {cloth.Contacts} / {cloth.SelfContacts}",$"Nodes: {cloth.P.Length} | Contacts: {cloth.Contacts} / {cloth.SelfContacts}"));
        if(ImGui.Checkbox(T("跟隨角色根節點（非骨骼姿勢）","Live root motion (not skeleton pose)"),ref live)){followSkeleton=false;Reset();}
        if(ImGui.Checkbox(T("跟隨實際骨骼 + 動態碰撞","Follow skeleton + dynamic colliders"),ref followSkeleton)){if(followSkeleton){probeEnabled=true;live=false;nextProbe=0;}Reset();}
        if(followSkeleton){
            ImGui.TextUnformatted(T($"碰撞體: {capsules.Count} | 軀幹傾角: {tilt:F1}°",$"Colliders: {capsules.Count} | Torso tilt: {tilt:F1} deg"));
            ImGui.TextUnformatted(bodyStatus);
            ImGui.SliderFloat(T("胸廓半徑 (m)","Chest radius (m)"),ref torsoRadius,.05f,.18f);
            ImGui.SliderFloat(T("腰部半徑 (m)","Waist radius (m)"),ref waistRadius,.04f,.15f);
            ImGui.SliderFloat(T("手臂半徑 (m)","Arm radius (m)"),ref armRadius,.02f,.09f);
            ImGui.SliderFloat(T("布料前方偏移 (m)","Cloth forward offset (m)"),ref frontOffset,-.07f,.10f);
            ImGui.Checkbox(T("顯示碰撞體","Show colliders"),ref showColliders);
            ImGui.SameLine();ImGui.Checkbox(T("預覽側面","Preview side"),ref collisionViewSide);
        }
        if(!live&&!followSkeleton){string[] poses={T("站立","Stand"),T("跑步","Run"),T("跳躍","Jump"),T("仰躺","Lie"),T("側躺","Side")};for(int i=0;i<poses.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(poses[i],pose==i)){pose=i;Reset();}}}
        if(ImGui.Checkbox(T("執行模擬","Run simulation"),ref run))Reset();ImGui.SameLine();if(ImGui.Button(T("重置布料","Reset cloth")))Reset();
        var s=config.Physics;ImGui.SliderFloat(T("重力 (m/s^2)","Gravity (m/s^2)"),ref s.Gravity,0,20);ImGui.SliderFloat(T("拉伸硬度","Stretch stiffness"),ref s.Stretch,0,1);ImGui.SliderFloat(T("彎曲阻力","Bending stiffness"),ref s.Bend,0,1);ImGui.SliderFloat(T("阻尼 (1/s)","Damping (1/s)"),ref s.Damping,0,12);ImGui.SliderFloat(T("慣性","Inertia"),ref s.Inertia,0,1);
        float mm=s.Gap*1000;if(ImGui.SliderFloat(T("碰撞間距 (mm)","Collision gap (mm)"),ref mm,1,8))s.Gap=mm/1000;ImGui.SliderInt(T("解算迭代次數","Solver iterations"),ref s.Iterations,3,15);ImGui.Checkbox(T("身體碰撞","Body collision"),ref s.Body);ImGui.SameLine();ImGui.Checkbox(T("粒子自我碰撞","Particle self collision"),ref s.Self);
        if(ImGui.Button(T("儲存設定","Save settings")))pi.SavePluginConfig(config);ImGui.SameLine();if(ImGui.Button(T("恢復預設","Defaults"))){config.Physics=new();Reset();}
        ImGui.TextUnformatted(T("測試布料線框（非實際衣物）","Procedural two-panel wireframe preview"));
        Preview();ImGui.TextWrapped(T("骨骼模式使用實際姿勢及近似膠囊碰撞；尚未控制衣物或讀取完整渲染世界矩陣。其他模式維持合成姿勢。","Skeleton mode uses sampled pose and approximate capsules; no clothing writes or full render-world matrix. Other modes retain synthetic poses."));
        DrawOffsetTest();
        DrawPostPhysics();
        DrawBones();
    }finally{ImGui.End();}}
    bool UpdateBody(){
        bool Find(string name,out Vector3 p){int i=Array.FindIndex(bones.Items,b=>b.Name==name);p=i>=0?bones.Items[i].Position:default;return i>=0;}
        if(!probeEnabled||!Find("j_kosi",out var pelvis)||!Find("j_kubi",out var neck)||
           !Find("j_ude_a_l",out var left)||!Find("j_ude_a_r",out var right)||
           !BodyPose.TryFrame(pelvis,neck,left,right,out var center,out var modelFrame)){
            bodyReady=false;capsules.Clear();bodyStatus=T("等待有效骨架；暫停解算","Waiting for valid skeleton; solver paused");return false;
        }
        // Approximate game-to-preview mapping: model pose plus local-player yaw, not full scene transform.
        var rootQ=Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw);
        if(rootMotion.LengthSquared()>25){cloth.Carry(-rootMotion);origin-=rootMotion;rootMotion=Vector3.Zero;}
        Vector3 World(Vector3 p)=>rootMotion+Vector3.Transform(p,rootQ);
        var q=Quaternion.Normalize(rootQ*modelFrame);
        var o=World(center)+Vector3.Transform(Vector3.UnitZ*frontOffset,q);
        tilt=MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY,q),Vector3.UnitY),-1,1))*180/MathF.PI;
        capsules.Clear();
        void Add(Vector3 a,Vector3 b,float r){capsules.Add(new(World(a),World(b),r));}
        var mid=Find("j_sebo_b",out var spine)?spine:Vector3.Lerp(pelvis,neck,.45f);
        var upper=Find("j_sebo_c",out var chest)?chest:Vector3.Lerp(pelvis,neck,.75f);
        Add(pelvis,mid,waistRadius);Add(mid,upper,torsoRadius);Add(upper,neck,torsoRadius*.8f);
        foreach(string suffix in new[]{"_l","_r"}){
            if(Find("j_ude_a"+suffix,out var shoulder)&&Find("j_ude_b"+suffix,out var elbow)){
                Add(shoulder,elbow,armRadius);
                if(Find("j_te"+suffix,out var wrist))Add(elbow,wrist,armRadius*.8f);
            }
        }
        if(!bodyReady||Vector3.Distance(o,origin)>.6f){cloth.Reset(o,q);bodyReady=true;}
        else cloth.Carry((o-origin)*(1-config.Physics.Inertia));
        origin=o;rotation=q;
        bodyStatus=T("實際骨骼驅動；近似世界方向","Bone-driven; approximate world orientation");
        return true;
    }
    void Preview(){var size=new Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),200);var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();dl.AddRectFilled(top,top+size,0xFF202027);float scale=Math.Min(size.X/.65f,size.Y/.48f);
        Vector3 View(Vector3 p)=>followSkeleton?p-origin:Cloth.Local(p,origin,rotation);
        if(followSkeleton)scale=Math.Min(size.X/1.1f,size.Y/.85f);
        Vector2 Project(Vector3 v)=>top+new Vector2(size.X*.5f+scale*(followSkeleton&&collisionViewSide?v.Z:v.X),size.Y*.5f-scale*v.Y);
        if(followSkeleton&&showColliders)foreach(var c in capsules){
            var a=Project(View(c.A));var b=Project(View(c.B));float radius=scale*c.Radius;
            uint color=config.Physics.Body?0x5546B8E0u:0x33777777u;
            dl.AddLine(a,b,color,2*radius);dl.AddCircleFilled(a,radius,color);dl.AddCircleFilled(b,radius,color);
            dl.AddLine(a,b,0xFF79A6C0,1);
        }
        foreach(var edge in cloth.Edges){var a=Project(View(cloth.P[edge.A]));var b=Project(View(cloth.P[edge.B]));dl.AddLine(a,b,0xFFB9C385,1);}
        for(int i=0;i<cloth.P.Length;i++)if(cloth.W[i]==0){var p=Project(View(cloth.P[i]));dl.AddCircleFilled(p,1.6f,0xFF66A9F0);}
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
        ImGui.SameLine();ImGui.Checkbox(T("只顯示裙擺骨骼","Skirt bones only"),ref skirtOnly);
        var size=new Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),260);
        var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();
        dl.AddRectFilled(top,top+size,0xFF202027);
        var items=bones.Items;
        Vector2 Axis(Vector3 p)=>new(sideView?p.Z:p.X,-p.Y);
        var lo=Axis(items[0].Position);var hi=lo;
        foreach(var b in items){var p=Axis(b.Position);lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
        var extent=Vector2.Max(hi-lo,new Vector2(.1f));float scale=Math.Min((size.X-20)/extent.X,(size.Y-20)/extent.Y);
        Vector2 Project(Vector3 p)=>top+size*.5f+(Axis(p)-(lo+hi)*.5f)*scale;
        for(int i=0;i<items.Length;i++){var b=items[i];if(skirtOnly&&!b.Name.StartsWith("j_sk_",StringComparison.Ordinal))continue;var p=Project(b.Position);if(b.Parent>=0&&b.Parent<items.Length)dl.AddLine(p,Project(items[b.Parent].Position),0xFFB9C385,1);dl.AddCircleFilled(p,1.8f,0xFF66A9F0);}
        ImGui.Dummy(size);
        foreach(var name in skirtOnly?items.Where(b=>b.Name.StartsWith("j_sk_",StringComparison.Ordinal)).Select(b=>b.Name).ToArray():new[]{"n_root","j_kosi","j_sebo_a","j_sebo_b","j_sebo_c","j_kubi","j_kao","j_ude_a_l","j_ude_a_r","j_mune_l","j_mune_r","j_sk_f_a_l","j_sk_f_a_r"}){
            var index=Array.FindIndex(items,b=>b.Name==name);
            if(index<0)continue;var b=items[index];var p=b.Position;var q=b.Rotation;
            ImGui.TextUnformatted($"{name}: ({p.X:F3}, {p.Y:F3}, {p.Z:F3}) q({q.X:F2}, {q.Y:F2}, {q.Z:F2}, {q.W:F2})");
        }
        ImGui.TextWrapped(T("此骨架為模型空間；骨骼模式可驅動預覽碰撞體，不修改角色衣物。","Model-space snapshot; skeleton mode drives preview colliders, not equipment."));
    }
    void DrawPostPhysics(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("V0.4F：實際上衣模型骨骼對照（唯讀）","V0.4F: equipment model bone pointer comparison (read-only)"));
        ImGui.TextWrapped(T("比對實際渲染模型 BoneList 與所有基礎 Pose 的 Local/Model transform 位址。只有精確位址相符才計數；不假設未辨識指標的格式或渲染用途。","Compare model BoneList entries to exact transform addresses in each base pose. Unknown pointers are not interpreted; matches do not establish actual GPU consumption."));
        if(ImGui.Button(T("讀取目前上衣與裝備模型","Inspect current equipment models")))
            renderReport=client.IsLoggedIn&&objects.LocalPlayer is { } player?SkeletonProbe.InspectRenderModels(player.Address):"No local player";
        ImGui.TextWrapped(renderReport);
        ImGui.TextWrapped(T("此對照功能本身僅唯讀；上方偏移測試則為獨立實驗。","This comparison itself is read-only; the offset test above is separate."));
    }
    void DrawOffsetTest(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("V0.4G：A/B 節三軸固定偏移","V0.4G: A/B three-axis fixed offset"));
        ImGui.TextWrapped(T("僅台服 13.0.0.16、c1401、e6162。穿 V5C 與長褲，站立不動，離開 GPose 並停用其他姿勢插件。共享骨骼、Hook 及動畫競爭仍有風險。","Only Taiwan 13.0.0.16, c1401, e6162. Equip V5C and trousers, stand still outside GPose, unload other posing plugins. Shared bones and hook races remain risks."));
        if(ImGui.Checkbox(T("確認測試衣物與風險","Confirm outfit and risk"),ref postConsent)&&!postConsent){postProbeEnabled=false;postPhysics.Stop();}
        if(!postProbeEnabled){
            if(ImGui.RadioButton(T("左側","Left"),postSide==0))postSide=0;ImGui.SameLine();if(ImGui.RadioButton(T("右側","Right"),postSide==1))postSide=1;
            if(ImGui.RadioButton("A",postMask==1))postMask=1;ImGui.SameLine();if(ImGui.RadioButton("B",postMask==2))postMask=2;ImGui.SameLine();if(ImGui.RadioButton("A+B",postMask==3))postMask=3;
            if(ImGui.RadioButton(T("X 左右","X lateral"),postAxis==0))postAxis=0;ImGui.SameLine();if(ImGui.RadioButton(T("Y 上下","Y vertical"),postAxis==1))postAxis=1;ImGui.SameLine();if(ImGui.RadioButton(T("Z 深度","Z depth"),postAxis==2))postAxis=2;
            ImGui.SliderFloat(T("固定偏移 (m)","Fixed offset (m)"),ref postOffset,-.05f,.05f);
            if(postConsent&&MathF.Abs(postOffset)>=.005f&&ImGui.Button(T("開始 3 秒寫回 + 1 秒恢復","Start 3s write + 1s recovery")))postProbeEnabled=true;
        }
        if(ImGui.Button(T("緊急停止","Emergency stop"))){postProbeEnabled=false;postConsent=false;postPhysics.Stop();}
        ImGui.TextWrapped(postPhysics.Status);
        ImGui.TextUnformatted($"Calls: {postPhysics.Calls} | Transitions: {postPhysics.Transitions} | Ready: {postPhysics.Ready}");
        ImGui.TextUnformatted($"Writes: {postPhysics.Writes} | A: {postPhysics.AWrites} | B: {postPhysics.BWrites} | Skipped: {postPhysics.Skipped}");
        ImGui.TextUnformatted($"Readback matches: {postPhysics.Matches} | misses: {postPhysics.Misses}");
        ImGui.TextUnformatted($"Restored: {postPhysics.Restored} | Replaced: {postPhysics.Replaced}");
        ImGui.TextWrapped("Last gate: "+postPhysics.LastGate);
        void ShowReading(PostPhysicsProbe.Reading? s){if(s==null)return;ImGui.TextUnformatted($"{s.Name}: {s.Before:F5} -> {s.Target:F5} -> {s.After:F5}");}
        ShowReading(postPhysics.LatestA);ShowReading(postPhysics.LatestB);
        ImGui.TextWrapped(T("正 Y 為模型空間向上，X 正值按側別鏡像，Z 為模型深度。僅平移 A/B，不含子骨骼傳遞、旋轉或 XPBD。寫回成功不代表渲染採用；異常請停止並 redraw／重新登入。","Positive Y is model up, positive X mirrored by side, Z model depth. A/B translation only; no child propagation, rotation or XPBD. Readback is not render confirmation; stop and redraw/relog if abnormal."));
    }
    public void Dispose(){postPhysics.Dispose();framework.Update-=Update;pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenConfigUi-=Show;pi.UiBuilder.OpenMainUi-=Show;commands.RemoveHandler("/xivcloth");}
}
