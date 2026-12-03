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
        double now=clock.Elapsed.TotalSeconds,elapsed=Math.Clamp(now-lastTime,0,.05);lastTime=now;
        if(!open){haveSample=false;accumulator=0;return;}
        try {
            var player=objects.LocalPlayer;
            hasPlayer=client.IsLoggedIn&&player!=null;
            if(hasPlayer&&player!=null){
                Vector3 p=player.Position;float r=player.Rotation;uint z=client.TerritoryType;
                if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||!float.IsFinite(r)){haveSample=false;hasPlayer=false;status="Invalid root sample";return;}
                bool rebase=!haveSample||z!=zone||Vector3.Distance(p,last)>1.5f;
                if(rebase){Reset();haveSample=true;zone=z;speed=Vector3.Zero;}
                else {Vector3 delta=p-last;speed=delta/(float)Math.Max(elapsed,.001);if(live&&run){origin+=delta;relativeYaw+=MathF.IEEERemainder(r-lastYaw,2*MathF.PI);cloth.Carry(delta*(1-config.Physics.Inertia));}}
                last=p;lastYaw=yaw=r;status="Root position and yaw available";
            }else{if(haveSample)Reset();hasPlayer=haveSample=false;speed=Vector3.Zero;status="No local player";}
            if(!run||(live&&!hasPlayer)){accumulator=0;return;}
            if(live){rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,relativeYaw);if(origin.LengthSquared()>25){cloth.Carry(-origin);origin=Vector3.Zero;}}
            accumulator+=elapsed;int steps=0;
            while(accumulator>=Dt&&steps++<4){
                t+=Dt;
                if(!live){float a=0,b=0;Vector3 o=Vector3.Zero;switch(pose){
                    case 1:o=new(.025f*MathF.Sin((float)t*9),.026f*MathF.Sin((float)t*18),.055f*MathF.Sin((float)t*9));b=.1f*MathF.Sin((float)t*9);break;
                    case 2:float q=(float)(t%2.4);o.Y=q<.75f?4*.28f*(q/.75f)*(1-q/.75f):0;break;
                    case 3:a=MathF.PI/2;break;case 4:b=MathF.PI/2;break;}
                    cloth.Carry((o-origin)*(1-config.Physics.Inertia));origin=o;rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,b)*Quaternion.CreateFromAxisAngle(Vector3.UnitX,a);
                }
                cloth.Step(Dt,config.Physics,origin,rotation);accumulator-=Dt;
            }
            if(accumulator>Dt*4)accumulator=0;
            if(!cloth.IsFinite()){Reset();run=false;status="Solver reset: non-finite result";}
        }catch(Exception ex){run=false;haveSample=false;status="Paused: "+ex.GetType().Name+": "+ex.Message;}
    }
    void Draw(){if(!open)return;ImGui.SetNextWindowSize(new Vector2(540,660),ImGuiCond.FirstUseEver);bool draw=ImGui.Begin("XIV Cloth Physics v0.2.2 - Preview",ref open);try{if(!draw)return;
        ImGui.TextUnformatted("READ ONLY - no character mesh or bone writes");
        ImGui.TextUnformatted(status);ImGui.TextUnformatted($"Local player: {hasPlayer} | Zone: {zone} | yaw: {yaw:F2}");
        ImGui.TextUnformatted($"Speed: {speed.Length():F2} m/s | vertical: {speed.Y:F2}");
        ImGui.TextUnformatted($"Nodes: {cloth.P.Length} | Contacts: {cloth.Contacts} / {cloth.SelfContacts}");
        if(ImGui.Checkbox("Live root motion (not skeleton pose)",ref live))Reset();
        if(!live){string[] poses={"Stand","Run","Jump","Lie","Side"};for(int i=0;i<poses.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(poses[i],pose==i)){pose=i;Reset();}}}
        if(ImGui.Checkbox("Run simulation",ref run))Reset();ImGui.SameLine();if(ImGui.Button("Reset cloth"))Reset();
        var s=config.Physics;ImGui.SliderFloat("Gravity (m/s^2)",ref s.Gravity,0,20);ImGui.SliderFloat("Stretch stiffness",ref s.Stretch,0,1);ImGui.SliderFloat("Bending stiffness",ref s.Bend,0,1);ImGui.SliderFloat("Damping (1/s)",ref s.Damping,0,12);ImGui.SliderFloat("Inertia",ref s.Inertia,0,1);
        float mm=s.Gap*1000;if(ImGui.SliderFloat("Collision gap (mm)",ref mm,1,8))s.Gap=mm/1000;ImGui.SliderInt("Solver iterations",ref s.Iterations,3,15);ImGui.Checkbox("Body collision",ref s.Body);ImGui.SameLine();ImGui.Checkbox("Particle self collision",ref s.Self);
        if(ImGui.Button("Save settings"))pi.SavePluginConfig(config);ImGui.SameLine();if(ImGui.Button("Defaults")){config.Physics=new();Reset();}
        ImGui.TextUnformatted("Procedural two-panel wireframe preview");
        Preview();ImGui.TextWrapped("No actual equipment motion yet. Lie/Side are synthetic poses. Live mode follows root position and yaw only. No arms, floor or exact triangle collisions.");
    }finally{ImGui.End();}}
    void Preview(){var size=new Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),200);var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();dl.AddRectFilled(top,top+size,0xFF202027);float scale=Math.Min(size.X/.65f,size.Y/.48f);
        Vector2 Project(Vector3 v)=>top+new Vector2(size.X*.5f+scale*v.X,size.Y*.5f-scale*v.Y);
        foreach(var edge in cloth.Edges){var a=Project(Cloth.Local(cloth.P[edge.A],origin,rotation));var b=Project(Cloth.Local(cloth.P[edge.B],origin,rotation));dl.AddLine(a,b,0xFFB9C385,1);}
        for(int i=0;i<cloth.P.Length;i++)if(cloth.W[i]==0){var p=Project(Cloth.Local(cloth.P[i],origin,rotation));dl.AddCircleFilled(p,1.6f,0xFF66A9F0);}
        ImGui.Dummy(size);
    }
    public void Dispose(){framework.Update-=Update;pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenConfigUi-=Show;pi.UiBuilder.OpenMainUi-=Show;commands.RemoveHandler("/xivcloth");}
}
