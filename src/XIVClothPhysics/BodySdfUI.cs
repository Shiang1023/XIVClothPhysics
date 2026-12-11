using System.Numerics;
namespace XIVClothPhysics;

public sealed partial class Plugin {
    // 0.5.62: solid skin (signed distance grids per bone segment), built in
    // the background from the same (racially deformed) bind pose as the skin.
    BodySdf? bodySdf;Task<BodySdf>? bodySdfTask;object? bodySdfKey,bodySdfTaskKey;GarmentXpbd? bodySdfToleranceFor;
    float[]? bodySdfTolerance;bool bodySdfEnabled=true,bodySdfLive,bodySdfFrictionOn=true,bodySdfKeepSides=true,bodySdfFaces=true;int bodySdfRescuesPeak;double bodySdfRescueTime;float bodySdfFriction=.6f;string bodySdfStatus="";double bodySdfStarted;
    void EnsureBodySdf(){
        if(!bodySdfEnabled||bodyActiveSource is not {} source||bodySurface==null){bodySdf=null;bodySdfKey=null;bodySdfLive=false;return;}
        var key=(source,bodyDeform,bodyInvertNormals);
        if(!Equals(bodySdfKey,key)){
            bodySdfKey=key;bodySdf=null;bodySdfTolerance=null;bodySdfToleranceFor=null;
            var deform=bodyDeform;
            var rest=deform!=null?RacialDeformer.KeepCoincident(source.Points,GarmentSkinning.DeformBind(source.Points,source.Weights,source.Palette,deform)):source.Points;
            var idx=source.Indices;var dom=source.DominantBones();bool inv=bodyInvertNormals;
            var mask=source.AuxiliaryFaces.Length==idx.Length/3?source.AuxiliaryFaces.Select(x=>!x).ToArray():null;
            bodySdfTaskKey=key;bodySdfStarted=clock.Elapsed.TotalSeconds;
            bodySdfStatus=T("實心皮膚：建立中…","Solid skin: building…");
            bodySdfTask=Task.Run(()=>BodySdf.Build(rest,idx,dom,mask,inv));
        }
        if(bodySdfTask is {IsCompleted:true} task){
            bodySdfTask=null;
            if(!Equals(bodySdfTaskKey,bodySdfKey)){}
            else if(task.IsCompletedSuccessfully){
                bodySdf=task.Result;
                var names=bodySdf.Segments.Select(s=>s.Bone>=0&&s.Bone<source.Palette.Length?source.Palette[s.Bone]:"?");
                bodySdfStatus=T($"實心皮膚：{bodySdf.Segments.Length} 段（{string.Join("、",names)}），{bodySdf.Cells/1000} 千格，建立 {(clock.Elapsed.TotalSeconds-bodySdfStarted)*1000:F0} ms",
                    $"Solid skin: {bodySdf.Segments.Length} segments ({string.Join(", ",names)}), {bodySdf.Cells/1000}k cells, built in {(clock.Elapsed.TotalSeconds-bodySdfStarted)*1000:F0} ms");
            }else bodySdfStatus=T("實心皮膚建立失敗：","Solid skin failed: ")+task.Exception?.GetBaseException().Message;
        }
        // Authored overlap: how deep each solver node sits in the skin in the bind pose.
        if(bodySdf!=null&&garment is {} g&&garmentSource is {} mesh&&!ReferenceEquals(bodySdfToleranceFor,g)&&g.VertexToNode.Length==mesh.Points.Length){
            bodySdfToleranceFor=g;
            var bind=garmentDeform!=null&&mesh.SkinWeights.Length==mesh.Points.Length?RacialDeformer.KeepCoincident(mesh.Points,GarmentSkinning.DeformBind(mesh.Points,mesh.SkinWeights,mesh.SkinPalette,garmentDeform)):mesh.Points;
            var tol=new float[g.P.Length];Array.Fill(tol,float.PositiveInfinity);
            for(int i=0;i<bind.Length;i++){
                float d=bodySdf.QueryRest(bind[i]);int node=g.VertexToNode[i];
                if(d<0&&node>=0&&node<tol.Length)tol[node]=Math.Min(tol[node],Math.Max(d,-bodyBand));
            }
            bodySdfTolerance=tol;
        }
    }
    string BodySdfLiveStatus(){
        if(bodySdf==null)return bodySdfStatus;
        double now=clock.Elapsed.TotalSeconds;
        if(bodySdf.SideRescues>=bodySdfRescuesPeak||now-bodySdfRescueTime>2){bodySdfRescuesPeak=bodySdf.SideRescues;bodySdfRescueTime=now;}
        float worst=bodySdf.Segments.Where(s=>s.Valid).Select(s=>s.FitError).DefaultIfEmpty(0).Max();
        return bodySdfStatus+T($"｜跟隨誤差最大 {worst*1000:F0} mm｜接觸 {garment?.SdfContacts}｜摩擦 {(bodySdfFrictionOn?bodySdfFriction:0):F2}（{bodySdf.Stuck}）｜從原側推出（近 2 秒最多）{bodySdfRescuesPeak}｜三角面接觸 {bodySdf.FaceContacts}（原側 {bodySdf.FaceRescues}）{(bodySdfLive?"":"｜未更新")}",$" | fit error max {worst*1000:F0} mm | contacts {garment?.SdfContacts} | friction {(bodySdfFrictionOn?bodySdfFriction:0):F2} ({bodySdf.Stuck}) | own-side pushes (2 s peak) {bodySdfRescuesPeak} | face contacts {bodySdf.FaceContacts} (own side {bodySdf.FaceRescues}){(bodySdfLive?"":" | not updated")}");
    }
}
