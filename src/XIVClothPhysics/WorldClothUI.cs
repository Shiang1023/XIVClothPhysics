using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace XIVClothPhysics;

public sealed partial class Plugin {
    bool showWorldCloth;
    Vector2[] worldClothScreen=[];
    byte[] worldClothProjection=[];

    void DrawWorldCloth(LiftMesh mesh,GarmentXpbd solver){
        ImGui.Checkbox(T("在角色身上顯示即時裙擺線框","Draw live cloth wireframe on actor"),ref showWorldCloth);
        if(!showWorldCloth)return;
        var pose=garmentAppliedPose;
        if(!garmentRun||garmentMotion!=2||garmentPureSkin||!garmentSyncPose||!garmentSkinPins||
            !garmentHaveRoot||garmentPoseInterrupted||!ReferenceEquals(mesh,garmentSource)||
            pose?.Scene is not {} scene||pose.Render.Length!=mesh.Points.Length||pose.Nodes.Length!=solver.P.Length||
            mesh.SelectedFaceCount==0||garmentLastValidPose<0||
            clock.Elapsed.TotalSeconds-garmentLastValidPose>.25){
            ImGui.TextWrapped(T("等待完整布料的有效角色姿勢。請啟動推薦物理設定。","Waiting for a valid whole-cloth pose. Start with recommended physics."));
            return;
        }
        if(worldClothScreen.Length!=mesh.Points.Length){
            worldClothScreen=new Vector2[mesh.Points.Length];
            worldClothProjection=new byte[mesh.Points.Length];
        }else Array.Clear(worldClothProjection);
        var toWorld=Matrix4x4.CreateFromQuaternion(pose.Pelvis)*Matrix4x4.CreateTranslation(pose.PelvisTranslation)*scene.ModelToWorld;
        bool Project(int vertex){
            if(worldClothProjection[vertex]==0){
                int node=solver.VertexToNode[vertex];
                var local=pose.Render[vertex];
                if(!solver.IsPinned(vertex))local=mesh.AutoLegDriven.Length==mesh.Points.Length&&mesh.AutoLegDriven[vertex]?solver.LocalVertex(vertex):local+solver.LocalVertex(vertex)-pose.Nodes[node];
                var world=Vector3.Transform(local,toWorld);
                bool visible=float.IsFinite(world.LengthSquared())&&gameGui.WorldToScreen(world,out worldClothScreen[vertex]);
                worldClothProjection[vertex]=(byte)(visible?1:2);
            }
            return worldClothProjection[vertex]==1;
        }
        var drawList=ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        int faces=mesh.Indices.Length/3,step=Math.Max(1,(faces+999)/1000),drawn=0;
        for(int f=0;f<faces;f+=step){
            int i=3*f,a=mesh.Indices[i],b=mesh.Indices[i+1],c=mesh.Indices[i+2];
            if(!Project(a)||!Project(b)||!Project(c))continue;
            // Yellow: pinned waist band (follows the game's own skinning, not physics).
            bool pinned=solver.IsPinned(a)&&solver.IsPinned(b)&&solver.IsPinned(c);
            drawList.AddTriangle(worldClothScreen[a],worldClothScreen[b],worldClothScreen[c],pinned?0xC040D8F0u:0xC070ED58u,1);
            drawn++;
        }
        DrawBodySurfaceWorld(toWorld,pose);
        DrawGpuFollowerOverlay(scene.ModelToWorld);
        DrawGpuPushOverlay(toWorld,scene.ModelToWorld);
        if(showFitPreview&&skirtLayer!=null&&skirtFitPreview.Length==mesh.Points.Length){
            // Orange: what the skirt bones can actually reach (≈ the real skirt).
            var fitScreen=new Vector2[mesh.Points.Length];var fitState=new byte[mesh.Points.Length];
            bool Fit(int v){
                if(fitState[v]==0){var world=Vector3.Transform(skirtFitPreview[v],toWorld);fitState[v]=(byte)(float.IsFinite(world.LengthSquared())&&gameGui.WorldToScreen(world,out fitScreen[v])?1:2);}
                return fitState[v]==1;
            }
            for(int f=0;f<faces;f+=step){
                int i=3*f,a=mesh.Indices[i],b=mesh.Indices[i+1],c=mesh.Indices[i+2];
                if(!mesh.SelectedFaces[f]||!Fit(a)||!Fit(b)||!Fit(c))continue;
                drawList.AddTriangle(fitScreen[a],fitScreen[b],fitScreen[c],0xC03C8CFFu,1);
            }
        }
        ImGui.TextWrapped(T($"綠線為物理解算、黃線為固定的腰部區（跟隨遊戲原本蒙皮），每幀顯示 {drawn} 個三角面；線框可穿過前景顯示。",$"Solved cloth: {drawn} projected triangles. Wireframe draws through foreground geometry."));
    }
}
