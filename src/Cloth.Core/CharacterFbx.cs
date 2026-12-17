using System.Numerics;
namespace XIVClothPhysics;

// 0.6.0: a skinned character scene as FBX for Unity. Units are metres
// (UnitScaleFactor 100 = 1 unit is 100 cm), Y up, right-handed like the game.
public sealed record FbxBone(string Name,int Parent,Matrix4x4 BindGlobal,Vector3 Translation,Quaternion Rotation,Vector3 Scale);
public sealed record FbxMaterial(string Name,string? Diffuse,string? Normal,Vector3 Color);
public sealed record FbxMesh(string Name,Vector3[] Points,Vector3[]? Normals,Vector2[]? Uvs,int[] Indices,GarmentSkinning.Influence[][]? Weights,string[] Palette,int Material);

public static class CharacterFbx {
    public sealed record Result(byte[] Bytes,int Meshes,int Bones,int Materials,int MissingWeights);

    public static Result Build(IReadOnlyList<FbxMesh> meshes,IReadOnlyList<FbxBone> bones,IReadOnlyList<FbxMaterial> materials,string creator="XIV Cloth Physics"){
        long next=1_000_000;long Id()=>next++;
        var objects=new FbxNode("Objects");var connections=new FbxNode("Connections");
        void OO(long child,long parent)=>connections.Add("C","OO",child,parent);
        void OP(long child,long parent,string prop)=>connections.Add("C","OP",child,parent,prop);
        int models=0,geometries=0,deformers=0,attributes=0,textures=0;

        // Skeleton.
        var boneIds=new long[bones.Count];var byName=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<bones.Count;i++){
            var b=bones[i];
            if(b.Parent>=i)throw new ArgumentException("Bones must follow their parent");
            byName.TryAdd(b.Name,i);
            long id=boneIds[i]=Id();long attr=Id();
            var na=objects.Add("NodeAttribute",attr,b.Name+"\0\u0001NodeAttribute","LimbNode");
            na.Add("Properties70").P("Size","double","Number","",1.0);
            na.Add("TypeFlags","Skeleton");
            var m=objects.Add("Model",id,b.Name+"\0\u0001Model","LimbNode");
            m.Add("Version",232);
            var p=m.Add("Properties70");
            var e=EulerXyzDegrees(b.Rotation);
            p.P("Lcl Translation","Lcl Translation","","A",(double)b.Translation.X,(double)b.Translation.Y,(double)b.Translation.Z);
            p.P("Lcl Rotation","Lcl Rotation","","A",(double)e.X,(double)e.Y,(double)e.Z);
            p.P("Lcl Scaling","Lcl Scaling","","A",(double)b.Scale.X,(double)b.Scale.Y,(double)b.Scale.Z);
            m.Add("Shading",true);m.Add("Culling","CullingOff");
            OO(attr,id);OO(id,b.Parent>=0?boneIds[b.Parent]:0);
            models++;attributes++;
        }

        // Materials and textures.
        var materialIds=new long[materials.Count];var videos=0;
        var textureIds=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        long Texture(string file){
            if(textureIds.TryGetValue(file,out long id))return id;
            string name=Path.GetFileNameWithoutExtension(file);
            id=Id();long video=Id();
            var v=objects.Add("Video",video,name+"\0\u0001Video","Clip");
            v.Add("Type","Clip");
            v.Add("Properties70").P("Path","KString","XRefUrl","",file);
            v.Add("UseMipMap",0);v.Add("Filename",file);v.Add("RelativeFilename",file);
            var t=objects.Add("Texture",id,name+"\0\u0001Texture","");
            t.Add("Type","TextureVideoClip");t.Add("Version",202);t.Add("TextureName",name+"\0\u0001Texture");
            var tp=t.Add("Properties70");tp.P("UseMaterial","bool","","",1);tp.P("UseMipMap","bool","","",0);
            t.Add("Media",name+"\0\u0001Video");t.Add("FileName",file);t.Add("RelativeFilename",file);
            t.Add("ModelUVTranslation",0.0,0.0);t.Add("ModelUVScaling",1.0,1.0);t.Add("Texture_Alpha_Source","None");t.Add("Cropping",0,0,0,0);
            OO(video,id);textureIds[file]=id;textures++;videos++;
            return id;
        }
        for(int i=0;i<materials.Count;i++){
            var mat=materials[i];long id=materialIds[i]=Id();
            var m=objects.Add("Material",id,mat.Name+"\0\u0001Material","");
            m.Add("Version",102);m.Add("ShadingModel","phong");m.Add("MultiLayer",0);
            var p=m.Add("Properties70");
            p.P("DiffuseColor","Color","","A",(double)mat.Color.X,(double)mat.Color.Y,(double)mat.Color.Z);
            p.P("DiffuseFactor","Number","","A",1.0);
            if(mat.Diffuse!=null)OP(Texture(mat.Diffuse),id,"DiffuseColor");
            if(mat.Normal!=null)OP(Texture(mat.Normal),id,"NormalMap");
        }

        // Meshes, skins and the bind pose.
        var poseNodes=new List<(long Id,Matrix4x4 M)>();
        for(int i=0;i<bones.Count;i++)poseNodes.Add((boneIds[i],bones[i].BindGlobal));
        int missing=0;
        foreach(var mesh in meshes){
            if(mesh.Indices.Length%3!=0||mesh.Indices.Any(x=>x<0||x>=mesh.Points.Length))throw new ArgumentException("Invalid mesh indices: "+mesh.Name);
            long geo=Id(),model=Id();
            var g=objects.Add("Geometry",geo,mesh.Name+"\0\u0001Geometry","Mesh");
            g.Add("Properties70");g.Add("GeometryVersion",124);
            g.Add("Vertices",mesh.Points.SelectMany(v=>new double[]{v.X,v.Y,v.Z}).ToArray());
            var poly=new int[mesh.Indices.Length];
            for(int k=0;k<poly.Length;k++)poly[k]=k%3==2?-mesh.Indices[k]-1:mesh.Indices[k];
            g.Add("PolygonVertexIndex",poly);
            var layer=new FbxNode("Layer",0);layer.Add("Version",100);
            if(mesh.Normals is {} normals&&normals.Length==mesh.Points.Length){
                var n=g.Add("LayerElementNormal",0);n.Add("Version",101);n.Add("Name","");
                n.Add("MappingInformationType","ByVertice");n.Add("ReferenceInformationType","Direct");
                n.Add("Normals",normals.SelectMany(v=>new double[]{v.X,v.Y,v.Z}).ToArray());
                var le=layer.Add("LayerElement");le.Add("Type","LayerElementNormal");le.Add("TypedIndex",0);
            }
            if(mesh.Uvs is {} uvs&&uvs.Length==mesh.Points.Length){
                var u=g.Add("LayerElementUV",0);u.Add("Version",101);u.Add("Name","UVMap");
                u.Add("MappingInformationType","ByPolygonVertex");u.Add("ReferenceInformationType","IndexToDirect");
                u.Add("UV",uvs.SelectMany(v=>new double[]{v.X,v.Y}).ToArray());
                u.Add("UVIndex",mesh.Indices.ToArray());
                var le=layer.Add("LayerElement");le.Add("Type","LayerElementUV");le.Add("TypedIndex",0);
            }
            {
                var mm=g.Add("LayerElementMaterial",0);mm.Add("Version",101);mm.Add("Name","");
                mm.Add("MappingInformationType","AllSame");mm.Add("ReferenceInformationType","IndexToDirect");mm.Add("Materials",new int[]{0});
                var le=layer.Add("LayerElement");le.Add("Type","LayerElementMaterial");le.Add("TypedIndex",0);
            }
            g.Add(layer);
            var m=objects.Add("Model",model,mesh.Name+"\0\u0001Model","Mesh");
            m.Add("Version",232);m.Add("Properties70");m.Add("Shading",true);m.Add("Culling","CullingOff");
            OO(geo,model);OO(model,0);
            if(mesh.Material>=0&&mesh.Material<materialIds.Length)OO(materialIds[mesh.Material],model);
            poseNodes.Add((model,Matrix4x4.Identity));
            models++;geometries++;

            if(mesh.Weights is not {} weights||weights.Length!=mesh.Points.Length||bones.Count==0)continue;
            var perBone=new Dictionary<int,(List<int> I,List<double> W)>();
            for(int v=0;v<weights.Length;v++)foreach(var inf in weights[v]){
                if(inf.Weight<=0)continue;
                if(inf.Bone<0||inf.Bone>=mesh.Palette.Length||!byName.TryGetValue(mesh.Palette[inf.Bone],out int bone)){missing++;continue;}
                if(!perBone.TryGetValue(bone,out var list))perBone[bone]=list=([],[]);
                list.I.Add(v);list.W.Add(inf.Weight);
            }
            if(perBone.Count==0)continue;
            long skin=Id();
            var s=objects.Add("Deformer",skin,mesh.Name+"\0\u0001Deformer","Skin");
            s.Add("Version",101);s.Add("Link_DeformAcuracy",50.0);
            OO(skin,geo);deformers++;
            foreach(var (bone,list) in perBone.OrderBy(x=>x.Key)){
                long cluster=Id();
                var c=objects.Add("Deformer",cluster,bones[bone].Name+"\0\u0001SubDeformer","Cluster");
                c.Add("Version",100);c.Add("UserData","","");
                c.Add("Indexes",list.I.ToArray());c.Add("Weights",list.W.ToArray());
                Matrix4x4.Invert(bones[bone].BindGlobal,out var inverse);
                c.Add("Transform",Flat(inverse));c.Add("TransformLink",Flat(bones[bone].BindGlobal));
                OO(cluster,skin);OO(boneIds[bone],cluster);deformers++;
            }
        }
        long pose=Id();
        var bp=objects.Add("Pose",pose,"BindPose\0\u0001Pose","BindPose");
        bp.Add("Type","BindPose");bp.Add("Version",100);bp.Add("NbPoseNodes",poseNodes.Count);
        foreach(var (id,matrix) in poseNodes){var pn=bp.Add("PoseNode");pn.Add("Node",id);pn.Add("Matrix",Flat(matrix));}

        var top=new List<FbxNode>();
        var header=new FbxNode("FBXHeaderExtension");
        header.Add("FBXHeaderVersion",1003);header.Add("FBXVersion",7400);
        var ts=header.Add("CreationTimeStamp");ts.Add("Version",1000);
        foreach(var (k,v) in new[]{("Year",1970),("Month",1),("Day",1),("Hour",10),("Minute",0),("Second",0),("Millisecond",0)})ts.Add(k,v);
        header.Add("Creator",creator);
        top.Add(header);
        top.Add(new FbxNode("FileId",FbxBinary.FileId.ToArray()));
        top.Add(new FbxNode("CreationTime",FbxBinary.CreationTime));
        top.Add(new FbxNode("Creator",creator));
        var gs=new FbxNode("GlobalSettings");gs.Add("Version",1000);
        var gp=gs.Add("Properties70");
        gp.P("UpAxis","int","Integer","",1);gp.P("UpAxisSign","int","Integer","",1);
        gp.P("FrontAxis","int","Integer","",2);gp.P("FrontAxisSign","int","Integer","",1);
        gp.P("CoordAxis","int","Integer","",0);gp.P("CoordAxisSign","int","Integer","",1);
        gp.P("OriginalUpAxis","int","Integer","",1);gp.P("OriginalUpAxisSign","int","Integer","",1);
        gp.P("UnitScaleFactor","double","Number","",100.0);gp.P("OriginalUnitScaleFactor","double","Number","",100.0);
        top.Add(gs);
        var docs=new FbxNode("Documents");docs.Add("Count",1);
        var doc=docs.Add("Document",Id(),"Scene","Scene");doc.Add("Properties70");doc.Add("RootNode",0L);
        top.Add(docs);
        top.Add(new FbxNode("References"));
        var defs=new FbxNode("Definitions");defs.Add("Version",100);
        var counts=new[]{("GlobalSettings",1),("Model",models),("NodeAttribute",attributes),("Geometry",geometries),("Material",materials.Count),
            ("Texture",textures),("Video",videos),("Deformer",deformers),("Pose",1)}.Where(x=>x.Item2>0).ToArray();
        defs.Add("Count",counts.Sum(x=>x.Item2));
        foreach(var (type,count) in counts){var ot=defs.Add("ObjectType",type);ot.Add("Count",count);}
        top.Add(defs);
        top.Add(objects);top.Add(connections);
        var takes=new FbxNode("Takes");takes.Add("Current","");top.Add(takes);
        return new(FbxBinary.Write(top),meshes.Count,bones.Count,materials.Count,missing);
    }

    public static double[] Flat(Matrix4x4 m)=>[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];

    // FBX default rotation order eEulerXYZ: X first, then Y, then Z (R = Rz*Ry*Rx
    // for column vectors). System.Numerics matrices are the transpose.
    public static Vector3 EulerXyzDegrees(Quaternion q){
        q=Quaternion.Normalize(q);var m=Matrix4x4.CreateFromQuaternion(q);
        double r20=m.M13,r21=m.M23,r22=m.M33,r10=m.M12,r00=m.M11,r12=m.M32,r11=m.M22;
        double x,y,z;
        if(Math.Abs(r20)<.99999){y=Math.Asin(-Math.Clamp(r20,-1,1));x=Math.Atan2(r21,r22);z=Math.Atan2(r10,r00);}
        else{y=r20<0?Math.PI/2:-Math.PI/2;z=0;x=Math.Atan2(-r12,r11);}
        const double d=180/Math.PI;
        return new((float)(x*d),(float)(y*d),(float)(z*d));
    }
    public static Quaternion FromEulerXyzDegrees(Vector3 e){
        const float r=MathF.PI/180;
        var qx=Quaternion.CreateFromAxisAngle(Vector3.UnitX,e.X*r);var qy=Quaternion.CreateFromAxisAngle(Vector3.UnitY,e.Y*r);var qz=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,e.Z*r);
        return Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(qx,qy),qz));
    }
    // Model-space globals from parent-local transforms (bones ordered parent first).
    public static Matrix4x4 Compose(Vector3 t,Quaternion r,Vector3 s)=>Matrix4x4.CreateScale(s)*Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(r))*Matrix4x4.CreateTranslation(t);
    public static (Vector3 T,Quaternion R,Vector3 S) Local(Matrix4x4 global,Matrix4x4? parentGlobal){
        var local=global;
        if(parentGlobal is {} p){if(!Matrix4x4.Invert(p,out var inv))throw new ArgumentException("Singular bone");local=global*inv;}
        if(!Matrix4x4.Decompose(local,out var s,out var r,out var t))throw new ArgumentException("Bone transform cannot be decomposed");
        return (t,r,s);
    }
}
