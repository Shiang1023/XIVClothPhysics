using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// 0.5.34 (P2): per-garment profile, remembered across sessions.
[Serializable]
public sealed class GarmentProfile {
    public int Lod {get;set;}
    public int MeshId {get;set;}
    public string Faces {get;set;}="";
    public float Bend {get;set;}=.8f;
    public float Gravity {get;set;}=9.8f;
    public float Damping {get;set;}=5;
    public float Follow {get;set;}=.35f;
    public bool BodyMesh {get;set;}=true;
    public GarmentFeel Feel {get;set;}=new();
    public bool WritebackCompensate {get;set;}=true;
    public bool HoldPose {get;set;}=true;
    public bool SoftLimits {get;set;}=true;
    public bool DepenetrationCap {get;set;}=true;
    public float DepenetrationSpeed {get;set;}=.3f;
    public bool WeightPins {get;set;}=true;
    public bool SkinFirst {get;set;}=true;
    public bool Untrap {get;set;}=true;
    public bool FastSelf {get;set;}=true;
    public static string Pack(bool[] faces){
        var bytes=new byte[(faces.Length+7)/8];
        for(int i=0;i<faces.Length;i++)if(faces[i])bytes[i>>3]|=(byte)(1<<(i&7));
        return Convert.ToBase64String(bytes);
    }
    public static bool[]? Unpack(string packed,int count){
        try{
            var bytes=Convert.FromBase64String(packed);if(bytes.Length!=(count+7)/8)return null;
            var faces=new bool[count];for(int i=0;i<count;i++)faces[i]=(bytes[i>>3]&(1<<(i&7)))!=0;return faces;
        }catch(FormatException){return null;}
    }
}

public sealed partial class Plugin {
    GarmentProfile? pendingProfile;
    string profileStatus="";
    double profileSaveAt=-1;
    float splitThreshold=.2f,splitLegThreshold=.05f;bool autoHangingParts=true;

    // After a model loads: split every non-skin mesh by skirt-bone weights,
    // preselect the cloth, pick the mesh with the most cloth, then restore a
    // saved profile for this exact model if there is one.
    void AutoSegmentLoaded(){
        pendingProfile=null;profileStatus="";
        LiftMesh? best=null;
        foreach(var lod in liftLods)foreach(var m in lod.Meshes){
            if(AutoSegment(m,false)>0&&lod.Index==0&&(best==null||m.SelectedFaceCount>best.SelectedFaceCount))best=m;
        }
        if(best!=null){liftLod=best.Lod;liftMesh=best.MeshId;}
        if(liftFileHash.Length>0&&config.Profiles.TryGetValue(liftFileHash,out var profile)){
            var mesh=liftLods.ElementAtOrDefault(profile.Lod)?.Meshes.FirstOrDefault(m=>m.MeshId==profile.MeshId);
            var faces=mesh==null?null:GarmentProfile.Unpack(profile.Faces,mesh.Indices.Length/3);
            if(mesh!=null&&faces!=null&&faces.Any(x=>x)){
                // 0.5.73: hanging hem parts found by the newer split join a selection saved before it.
                if(mesh.AutoHanging.Length==mesh.Points.Length&&mesh.SelectedFaces.Length==faces.Length)
                    for(int f=0;f<faces.Length;f++){
                        int a=mesh.Indices[3*f],b=mesh.Indices[3*f+1],c=mesh.Indices[3*f+2];
                        if(mesh.SelectedFaces[f]&&(mesh.AutoHanging[a]||mesh.AutoHanging[b]||mesh.AutoHanging[c]))faces[f]=true;
                    }
                mesh.SelectedFaces=faces;if(mesh.Role==MeshRole.Unknown)mesh.Role=MeshRole.Cloth;
                liftLod=profile.Lod;liftMesh=profile.MeshId;pendingProfile=profile;
                profileStatus=T("已找到這件衣物的已存設定，啟動物理時會自動套用。","Saved settings found for this garment; they apply when physics starts.");
            }
        }
    }
    int AutoSegment(LiftMesh m,bool manual){
        if(m.Role==MeshRole.Body||m.Role==MeshRole.Rigid||m.SkinWeights.Length!=m.Points.Length||m.SkinPalette.Length==0){
            m.AutoStatus=m.Role==MeshRole.Body?T("皮膚 Mesh（當作碰撞體）","Skin mesh (used as collider)"):T("讀不到蒙皮權重，無法自動辨識：","Skin weights unreadable; cannot auto-detect: ")+m.SkinStatus;
            return 0;
        }
        try{
            var r=GarmentSegmentation.Classify(m.Points,m.Indices,m.SkinWeights,m.SkinPalette,splitThreshold,splitLegThreshold,autoHangingParts);
            m.AutoStatus=r.Summary;
            if(!r.HasSkirtBones){
                var top=m.SkinWeights.SelectMany(w=>w).GroupBy(x=>x.Bone).Select(g=>(Name:m.SkinPalette[g.Key],Sum:g.Sum(x=>x.Weight))).OrderByDescending(x=>x.Sum).Take(4).ToArray();
                float total=Math.Max(1e-6f,top.Sum(x=>x.Sum));
                m.AutoStatus+=T("｜主要權重骨骼：","| main weighted bones: ")+string.Join(", ",top.Select(x=>$"{x.Name} {x.Sum/m.SkinWeights.Length*100:F0}%"));
            }
            if(!r.HasSkirtBones||r.ClothFaces==0)return 0;
            m.SelectedFaces=r.Cloth;m.AutoBody=r.Body;m.AutoHanging=r.Hanging??[];m.AutoLegDriven=r.LegDriven??[];
            if(m.Role==MeshRole.Unknown)m.Role=MeshRole.Cloth;   // custom mod material names
            return r.ClothFaces;
        }catch(Exception ex){m.AutoStatus="Auto split failed: "+ex.Message;return 0;}
    }
    // Called by the start buttons right after the recommended preset, so the
    // saved tuning of this exact model wins over the preset.
    void ApplySavedProfile(){
        if(liftFileHash.Length==0||!config.Profiles.TryGetValue(liftFileHash,out var p))return;
        pendingProfile=null;
        garmentSettings.Bend=p.Bend;garmentSettings.Gravity=p.Gravity;garmentSettings.Damping=p.Damping;garmentGuide.Follow=p.Follow;
        bodyMeshCollision=p.BodyMesh;
        garmentFeel.GravityAwareGuide=p.Feel.GravityAwareGuide;garmentFeel.InvertedHemFollow=p.Feel.InvertedHemFollow;
        garmentFeel.RestLengthStretch=p.Feel.RestLengthStretch;garmentFeel.CompressionSoft=p.Feel.CompressionSoft;
        garmentFeel.CompressionCompliance=p.Feel.CompressionCompliance;garmentFeel.RemapBend=p.Feel.RemapBend;
        garmentFeel.Tether=p.Feel.Tether;garmentFeel.TetherSlack=p.Feel.TetherSlack;garmentFeel.Sanitize();
        garmentWritebackCompensate=p.WritebackCompensate;garmentHoldPose=p.HoldPose;garmentSoftLimits=p.SoftLimits;
        garmentDepenetrationCap=p.DepenetrationCap;garmentDepenetrationSpeed=Math.Clamp(p.DepenetrationSpeed,0,2);
        garmentSkinFirst=p.SkinFirst;bodyUntrap=p.Untrap;garmentFastSelf=p.FastSelf;
        garmentWeightPins=p.WeightPins;
        profileStatus=T("已套用這件衣物的已存設定。","Applied the saved settings for this garment.");
    }
    void SaveProfile(LiftMesh m){
        if(liftFileHash.Length==0||m.SelectedFaceCount==0)return;
        config.Profiles[liftFileHash]=new GarmentProfile{
            Lod=m.Lod,MeshId=m.MeshId,Faces=GarmentProfile.Pack(m.SelectedFaces),
            Bend=garmentSettings.Bend,Gravity=garmentSettings.Gravity,Damping=garmentSettings.Damping,Follow=garmentGuide.Follow,BodyMesh=bodyMeshCollision,
            Feel=new GarmentFeel{GravityAwareGuide=garmentFeel.GravityAwareGuide,InvertedHemFollow=garmentFeel.InvertedHemFollow,
                RestLengthStretch=garmentFeel.RestLengthStretch,CompressionSoft=garmentFeel.CompressionSoft,CompressionCompliance=garmentFeel.CompressionCompliance,
                RemapBend=garmentFeel.RemapBend,Tether=garmentFeel.Tether,TetherSlack=garmentFeel.TetherSlack},
            WritebackCompensate=garmentWritebackCompensate,HoldPose=garmentHoldPose,SoftLimits=garmentSoftLimits,
            DepenetrationCap=garmentDepenetrationCap,DepenetrationSpeed=garmentDepenetrationSpeed,
            WeightPins=garmentWeightPins,SkinFirst=garmentSkinFirst,Untrap=bodyUntrap,FastSelf=garmentFastSelf};
        try{pi.SavePluginConfig(config);}catch(Exception ex){profileStatus="Save failed: "+ex.Message;}
    }
    // Slider drags save at most once every 1.5 s.
    void MarkProfileDirty()=>profileSaveAt=clock.Elapsed.TotalSeconds+1.5;
    void FlushProfile(){
        if(profileSaveAt<0||clock.Elapsed.TotalSeconds<profileSaveAt)return;
        profileSaveAt=-1;if(garmentSource!=null&&garment!=null)SaveProfile(garmentSource);
    }
    void DrawProfileControls(){
        if(profileStatus.Length>0)ImGui.TextWrapped(profileStatus);
        if(liftFileHash.Length>0&&config.Profiles.ContainsKey(liftFileHash)){
            if(ImGui.Button(T("忘記這件衣物的已存設定","Forget saved settings for this garment"))){
                config.Profiles.Remove(liftFileHash);pendingProfile=null;pi.SavePluginConfig(config);
                profileStatus=T("已刪除；下次載入會重新自動辨識並使用推薦設定。","Removed; next load auto-detects again with recommended settings.");
            }
        }
    }
}
