using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;

namespace XIVClothPhysics;

public sealed partial class Plugin {
    sealed record SolverSnapshot(GarmentActorKey Actor,LiftMesh Mesh,Vector3[] Offset);
    SolverSnapshot? pendingSnapshot;
    string snapshotStatus="";

    void DrawSnapshot(LiftMesh mesh,GarmentXpbd solver,bool ready){
        if(!ImGui.CollapsingHeader(T("物理快照 MOD","Physics snapshot mod")))return;
        ImGui.TextWrapped(T("角色保持同一姿勢，將目前的裙擺變形存成單幀 Penumbra 測試包。","Hold the pose to export this cloth deformation as a single-frame Penumbra mod."));
        if(ImGui.Button(T("匯出目前裙擺為 PMP","Export current cloth as PMP"))){
            try{
                if(!ready||garmentAppliedPose is not {} pose||garmentRootActor is not {} actor||
                   mesh.Role!=MeshRole.EquipmentCandidate||garmentSkinRender.Length!=mesh.Points.Length)
                    throw new InvalidOperationException("Start the whole cloth with recommended physics and wait for a valid solver step");
                // Applied pose may be interpolated. Use the latest rig only for a stationary sample.
                if(MathF.Abs(Quaternion.Dot(pose.Pelvis,garmentAlignment.Frame.Rotation))<.99999f)
                    throw new InvalidOperationException("Hold pose still for sampling");
                var delta=new Vector3[mesh.Points.Length];
                for(int i=0;i<delta.Length;i++){
                    if(Vector3.Distance(garmentSkinRender[i],pose.Render[i])>.001f)
                        throw new InvalidOperationException("Pose changed across samples; hold still and retry");
                    if(!solver.IsPinned(i)){
                        int node=solver.VertexToNode[i];
                        delta[i]=Vector3.Transform(solver.LocalVertex(i)-pose.Nodes[node],pose.Pelvis);
                    }
                }
                var offsets=GarmentSkinning.BindOffsets(delta,mesh.SkinWeights,mesh.SkinPalette,
                    garmentBoneProbe.SkinReference,garmentBoneProbe.SkinCurrent,garmentDeform);
                pendingSnapshot=new(actor,mesh,offsets);
                c2Requested=true;snapshotStatus="Checking current garment source";
            }catch(Exception ex){snapshotStatus=ex.Message;}
        }
        ImGui.TextWrapped(snapshotStatus);
    }

    void SaveSolverSnapshot(SolverSnapshot snap,MdlFile file,SkeletonProbe.MeshResourceSample live){
        var mesh=snap.Mesh;
        var shader=live.MaterialSamples.FirstOrDefault(x=>x.Index==mesh.MaterialIndex)?.Shader;
        if(live.ShapeMask!=0||string.IsNullOrEmpty(shader)||shader=="unknown"||shader.EndsWith("skin.shpk",StringComparison.OrdinalIgnoreCase)||
           mesh.SelectedFaceCount!=mesh.Indices.Length/3||DrawCorrelation.IndexFingerprint(file.Data)!=liftFileHash)
            throw new InvalidOperationException("Unsupported shape, material or changed cloth selection");
        var h=file.FileHeader;
        long start=(long)h.VertexOffset[mesh.Lod]+mesh.VertexOffset;
        var target=new FileStreamRange(start,(long)mesh.Stride*mesh.Points.Length);
        var regions=new List<FileStreamRange>();
        for(int l=0;l<h.LodCount;l++){
            if(h.VertexBufferSize[l]>0)regions.Add(new(h.VertexOffset[l],h.VertexBufferSize[l]));
            if(h.IndexBufferSize[l]>0)regions.Add(new(h.IndexOffset[l],h.IndexBufferSize[l]));
        }
        if(!StaticMeshLift.ValidDisjoint(regions,file.Data.Length)||target.End>(long)h.VertexOffset[mesh.Lod]+h.VertexBufferSize[mesh.Lod])
            throw new InvalidOperationException("Invalid LOD buffer range");
        // Include meshes outside the normal equipment group (e.g. extra meshes).
        int first=file.Lods[mesh.Lod].MeshIndex;
        int end=mesh.Lod+1<h.LodCount && file.Lods[mesh.Lod+1].MeshCount>0?file.Lods[mesh.Lod+1].MeshIndex:file.Meshes.Length;
        if(first>mesh.MeshId||end<=mesh.MeshId)throw new InvalidOperationException("Unknown LOD mesh order");
        for(int id=first;id<end;id++){
            var other=file.Meshes[id];
            for(int stream=0;stream<other.VertexStreamCount;stream++){
                if(id==mesh.MeshId&&stream==mesh.Stream)continue;
                long offset=(long)h.VertexOffset[mesh.Lod]+other.VertexBufferOffset[stream];
                if(offset<target.End && offset+(long)other.VertexBufferStride[stream]*other.VertexCount>start)
                    throw new InvalidOperationException("Position stream overlaps another mesh or attribute stream");
            }
        }
        var bytes=(byte[])file.Data.Clone();
        int width=mesh.Type==14?2:4,changed=0;
        for(int i=0;i<snap.Offset.Length;i++){
            if(snap.Offset[i]==Vector3.Zero)continue;
            var value=mesh.Points[i]+snap.Offset[i];
            int off=checked((int)(start+(long)i*mesh.Stride+mesh.PositionOffset));
            var dst=bytes.AsSpan(off,3*width);
            for(int axis=0;axis<3;axis++){
                if(width==2)BinaryPrimitives.WriteUInt16LittleEndian(dst[(axis*width)..],BitConverter.HalfToUInt16Bits((Half)value[axis]));
                else BinaryPrimitives.WriteSingleLittleEndian(dst[(axis*width)..],value[axis]);
            }
            if(!dst.SequenceEqual(file.Data.AsSpan(off,dst.Length)))changed++;
        }
        if(changed==0)throw new InvalidOperationException("No vertex moved at MDL precision");
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
        Directory.CreateDirectory(dir);
        string tag="XPBD-"+Guid.NewGuid().ToString("N"),path=Path.Combine(dir,tag+".pmp");
        try{
            using(var zip=ZipFile.Open(path+".tmp",ZipArchiveMode.Create)){
                void Write(string name,byte[] payload){using var output=zip.CreateEntry(name,CompressionLevel.Fastest).Open();output.Write(payload);}
                string relative="files/"+Path.GetFileName(loadedPath);
                Write("meta.json",JsonSerializer.SerializeToUtf8Bytes(new {FileVersion=3,Name=tag,Author="Local",Version="1.0",Description="Static XPBD cloth snapshot",ModTags=Array.Empty<string>()}));
                Write("default_mod.json",JsonSerializer.SerializeToUtf8Bytes(new {Name="Default",Description="",Files=new Dictionary<string,string>{{loadedPath,relative}},FileSwaps=new Dictionary<string,string>(),Manipulations=Array.Empty<object>()}));
                Write(relative,bytes);
            }
            File.Move(path+".tmp",path);
        }finally{if(File.Exists(path+".tmp"))File.Delete(path+".tmp");}
        snapshotStatus=$"LOD {mesh.Lod} Mesh {mesh.MeshId} | {changed} vertices | {path}";
    }
}
