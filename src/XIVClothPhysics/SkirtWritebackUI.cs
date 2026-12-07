using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace XIVClothPhysics;
public sealed partial class Plugin {
    BrioSkirtLayer? skirtLayer;
    string skirtWriteStatus="";
    double nextSkirtWrite;
    void StopSkirtWrite(){skirtLayer?.Dispose();skirtLayer=null;}
    void DrawSkirtWrite(LiftMesh mesh,GarmentXpbd solver,bool fresh){
        bool enabled=skirtLayer!=null;
        if(ImGui.Checkbox(T("將 XPBD 寫回 Brio 角色裙骨","Apply XPBD to Brio actor skirt bones"),ref enabled)){
            if(!enabled){StopSkirtWrite();skirtWriteStatus="";}
            else try{
                if(!client.IsGPosing||ResolveGarmentActor() is not {} actor||objects[actor.Key.Index] is not {} target||
                   !ReferenceEquals(garmentSource,mesh)||mesh.SelectedFaceCount!=mesh.Indices.Length/3)
                    throw new InvalidOperationException("請在 GPose 選好 Brio 角色及完整布料 Mesh");
                if(!mesh.SkinWeights.SelectMany(w=>w).Any(w=>mesh.SkinPalette[w.Bone].StartsWith("j_sk_",StringComparison.Ordinal)))
                    throw new InvalidOperationException("此 Mesh 沒有加權的 j_sk_ 裙骨");
                var key=actor.Key;
                int writeSlot=meshSlot;string writePath=loadedPath;
                skirtLayer=new(target,key,()=>open&&client.IsGPosing&&garmentRun&&!garmentPoseInterrupted&&
                    garmentSkinPins&&garmentSyncPose&&!garmentPureSkin&&garmentMotion==2&&
                    garmentGposeSelected==key&&garmentRootActor==key&&ReferenceEquals(garmentSource,mesh)&&
                    meshSlot==writeSlot&&loadedPath==writePath);
                nextSkirtWrite=0;skirtWriteStatus="";
            }catch(Exception ex){skirtWriteStatus=ex.GetBaseException().Message;}
        }
        PublishSkirtWrite(mesh,solver,fresh);
        if(skirtWriteStatus.Length>0)ImGui.TextWrapped(skirtWriteStatus);
    }
    // Non-UI part; also called from the frame update when the window is not drawn.
    void PublishSkirtWrite(LiftMesh mesh,GarmentXpbd solver,bool fresh){
        if(skirtLayer is {} layer){
            if(layer.Error is {} error){StopSkirtWrite();skirtWriteStatus=error;}
            else if(fresh&&clock.Elapsed.TotalSeconds>=nextSkirtWrite&&garmentAppliedPose is {} pose){
                nextSkirtWrite=clock.Elapsed.TotalSeconds+.033;
                var delta=new Vector3[mesh.Points.Length];
                for(int i=0;i<delta.Length;i++)if(!solver.IsPinned(i))
                    delta[i]=Vector3.Transform(solver.LocalVertex(i)-pose.Nodes[solver.VertexToNode[i]],pose.Pelvis);
                var shifts=SkirtFit.Fit(mesh.SkinPalette,mesh.SkinWeights,delta);
                layer.Publish(shifts);
                skirtWriteStatus=$"{shifts.Count} 裙骨 | Brio 姿勢幀 {layer.Frames}";
            }
        }
    }
}
