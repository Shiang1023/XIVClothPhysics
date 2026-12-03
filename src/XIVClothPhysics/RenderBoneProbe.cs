using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using System.Text;

namespace XIVClothPhysics;

internal sealed unsafe partial class SkeletonProbe {
    // BoneList's element type is undocumented (void**). Compare addresses only.
    sealed record Buffer(int Pose,string Space,nint Start,int Count,string[] Names);
    internal static string InspectRenderModels(nint player){
        try{
            if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16")return "Unsupported Dalamud assembly";
            if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null)return "Draw unavailable";
            nint draw=(nint)obj.DrawObject;
            if(!Read<Human>(draw,out var human)||human.RaceSexId!=1401||human.Top.Id!=6162||human.SlotNeedsUpdateBitfield!=0)
                return "Equip c1401 / e6162 and wait for model loading";
            if(!Read<CharacterBase>(draw,out var ch)||ch.Skeleton==null||ch.SlotCount<1||ch.SlotCount>32||ch.Models==null)return "Models unavailable";
            nint skeleton=(nint)ch.Skeleton;
            if(!Read<Skeleton>(skeleton,out var sk)||sk.PartialSkeletonCount<1||sk.PartialSkeletonCount>32||sk.PartialSkeletons==null||
               !Read<PartialSkeleton>((nint)sk.PartialSkeletons,out var partial))return "Skeleton unavailable";
            var buffers=new List<Buffer>();
            var report=new StringBuilder($"Top: {human.Top.Id} | Race: {human.RaceSexId} | Slots: {ch.SlotCount}\n");
            for(int i=0;i<4;i++){
                nint addr=(nint)partial.GetHavokPose(i);
                if(!Read<hkaPose>(addr,out var pose)||pose.Skeleton==null||!Read<hkaSkeleton>((nint)pose.Skeleton,out var rig))continue;
                int count=rig.Bones.Length;
                if(count<1||count>1024||rig.Bones.Capacity<count||!ArrayRead<hkaBone>((nint)rig.Bones.Data,count,out var raw))continue;
                var names=new string[count];bool valid=true;
                for(int b=0;b<count;b++)if(!NameRead((nint)((nuint)raw[b].Name.StringAndFlag&~(nuint)1),out names[b])){valid=false;break;}
                if(!valid)continue;
                if(pose.ModelPose.Length==count&&pose.ModelPose.Capacity>=count&&pose.ModelPose.Data!=null)
                    buffers.Add(new(i,"Model",(nint)pose.ModelPose.Data,count,names));
                if(pose.LocalPose.Length==count&&pose.LocalPose.Capacity>=count&&pose.LocalPose.Data!=null)
                    buffers.Add(new(i,"Local",(nint)pose.LocalPose.Data,count,names));
                report.AppendLine($"Pose {i}: {count} bones | sync M/L={pose.ModelInSync}/{pose.LocalInSync}");
            }
            if(buffers.Count==0)return report+"No valid pose buffers";
            if(!ArrayRead<nint>((nint)ch.Models,ch.SlotCount,out var slots))return "Model slot array unreadable";
            // Human slot 1 = body in the known equipment layout. Enumerate all slots for cross-check.
            for(int i=0;i<slots.Length;i++){
                if(slots[i]==0)continue;
                if(!Read<Model>(slots[i],out var m)){report.AppendLine($"Slot {i}: model unreadable");continue;}
                report.AppendLine($"Slot {i} / Model.SlotIndex {m.SlotIndex}: bones={m.BoneCount}, skeleton match={(nint)m.Skeleton==skeleton}");
                if((nint)m.Skeleton!=skeleton||m.BoneCount<1||m.BoneCount>1024||m.BoneList==null||
                   !ArrayRead<nint>((nint)m.BoneList,m.BoneCount,out var entries)){report.AppendLine("  BoneList unavailable or different skeleton");continue;}
                int unmatched=0,zeros=0;var hits=new Dictionary<string,int>();var skirt=new List<string>();
                for(int n=0;n<entries.Length;n++){
                    nint ptr=entries[n];if(ptr==0){zeros++;continue;}
                    bool found=false;
                    foreach(var buf in buffers){
                        long delta=(long)ptr-(long)buf.Start;
                        if(delta<0||delta%sizeof(hkQsTransformf)!=0||delta/sizeof(hkQsTransformf)>=buf.Count)continue;
                        int index=(int)(delta/sizeof(hkQsTransformf));string key=$"P{buf.Pose} {buf.Space}";
                        hits[key]=hits.GetValueOrDefault(key)+1;found=true;
                        string name=buf.Names[index];
                        if(name.StartsWith("j_sk_f_",StringComparison.Ordinal))skirt.Add($"  entry {n}: {key} {name}");
                    }
                    if(!found)unmatched++;
                }
                report.AppendLine("  Exact: "+(hits.Count==0?"none":string.Join(", ",hits.Select(kv=>$"{kv.Key}={kv.Value}")))+$" | unknown={unmatched} null={zeros}");
                foreach(var line in skirt)report.AppendLine(line);
            }
            if(!Read<GameObject>(player,out var after)||(nint)after.DrawObject!=draw||
               !Read<CharacterBase>(draw,out var ch2)||(nint)ch2.Skeleton!=skeleton||ch2.Models!=ch.Models||
               !ArrayRead<nint>((nint)ch2.Models,ch.SlotCount,out var slots2)||!slots.SequenceEqual(slots2))
                return "Snapshot identity changed; retry while standing still";
            return report.ToString();
        }catch(Exception ex){return "Inspection skipped: "+ex.GetType().Name;}
    }
}
