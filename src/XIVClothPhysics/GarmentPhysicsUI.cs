using Dalamud.Bindings.ImGui;
using System.Numerics;
using System.Diagnostics;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    GarmentXpbd? garment;
    LiftMesh? garmentSource;
    bool[] garmentFaces=[];
    ClothSettings garmentSettings=new(){Body=false,Self=false};
    readonly GarmentStability garmentStability=new();
    bool garmentStabilize=true,garmentAnatomicalGpose=true;
    bool garmentAirEnabled,garmentActorVelocityValid,garmentAngularBend;
    float garmentAngularAnimation;
    bool garmentShapeEnabled,garmentAdaptiveEnabled;
    readonly GarmentAdaptiveSettings garmentAdaptive=new();
    readonly GarmentShapeSettings garmentShape=new();
    Vector3 garmentActorVelocity;
    readonly GarmentAirSettings garmentAir=new();
    bool garmentSkinOverlay=true,garmentSkinPins,garmentPureSkin,garmentGuideEnabled=true;
    readonly GarmentAnimationGuide garmentGuide=new();
    bool garmentBypassBody,garmentBypassSelf,garmentShowRegions,garmentShowSuppression,garmentSurfaceContact;
    float garmentSurfaceLimit=.02f;
    bool garmentPinRelief,garmentSideRecovery,garmentCcd;
    float garmentSideLimit=.02f;
    float garmentPinReliefLimit=.015f;
    GarmentXpbd.PoseEvidence? garmentPoseEvidence;
    void RebaseGarmentExperiment(){garmentPoseInterrupted=true;garmentAccum=0;}
    Vector3[] garmentSkinRender=[],garmentSkinNodes=[],garmentAppliedSkin=[];
    string garmentSkinStatus="Skin not sampled";
    string garmentOrientationStatus="Orientation not sampled";
    bool garmentRun,garmentWeld=true,garmentRest=true,garmentAnchors=true;
    float garmentAnchor=.20f,garmentYaw,garmentPitch,garmentZoom=1.4f;
    int garmentMotion;
    double garmentLast,garmentAccum,garmentTime,garmentMs;
    Vector3 garmentOrigin,garmentReference,garmentLastPlayer;
    Quaternion garmentRotation=Quaternion.Identity;
    float garmentReferenceYaw;
    uint garmentZone;
    bool garmentHaveRoot;
    string garmentStatus="Select a cloth mesh and initialize";
    readonly SkeletonProbe garmentBoneProbe=new();
    BodyCapsule[] garmentLocalCapsules=[];
    // 0.5.51: without hip skin (e.g. vanilla skirt with its own leg skin only)
    // the pelvis capsule stays full size and can be fatter than the skirt's own
    // waist, so the waist pins sit inside it and the skirt is inflated. Cap it
    // to the pinned (skinned) waist; shrink at once, grow back slowly.
    // 0.5.58: keep each particle on its own side of the legs.
    // 0.5.76: leg-driven drape targets follow the pelvis (see RebindToPelvis).
    bool garmentLegDrapeTargets=true;object? garmentRebindFor;GarmentSkinning.Influence[][] garmentRebindWeights=[];string[] garmentRebindPalette=[];
    float garmentRootY;bool garmentGround=true;
    // 0.5.75: real gravity / floor in solver space when the model is rotated
    // (Brio model transform): model->world is the skeleton transform, model->
    // solver is the actor yaw only, so down_solver = yaw * inverse(model rotation) * down.
    Vector3 garmentRootPos;Quaternion garmentYawRel=Quaternion.Identity;float garmentFloorWorldY;bool garmentSceneGravity=true;string garmentGravityStatus="";
    (Vector3 Down,float Ground) SolverGroundFrame(){
        var up=Vector3.UnitY;float offset=0;garmentGravityStatus="";
        if(garmentSceneGravity&&garmentMotion==2&&garmentBoneProbe.Scene is {} scene){
            var rs=Quaternion.Normalize(scene.Rotation);
            var upModel=Vector3.Transform(Vector3.UnitY,Quaternion.Conjugate(rs));
            var upSolver=Vector3.Transform(upModel,garmentYawRel);
            float scale=scene.Scale.Y>.01f&&float.IsFinite(scene.Scale.Y)?scene.Scale.Y:1;
            float d=(garmentFloorWorldY-scene.Position.Y)/scale;
            if(float.IsFinite(upSolver.LengthSquared())&&upSolver.LengthSquared()>.5f){
                up=Vector3.Normalize(upSolver);
                if(float.IsFinite(d)&&MathF.Abs(d)<3)offset=d;
                float tilt=MathF.Acos(Math.Clamp(upModel.Y/upModel.Length(),-1,1))*180/MathF.PI;
                garmentGravityStatus=$"model tilt {tilt:F0}°, floor {offset*100:F0} cm from the model root";
            }
        }
        return (-up,Vector3.Dot(garmentRootPos,up)+offset);
    }
    // 0.5.70: smooth transition when a pose is applied at once.
    bool garmentSmoothJumps=true;float garmentJumpSeconds=.6f,garmentLastJump;int garmentJumpCount;
    readonly GarmentLegSides garmentLegSides=new();bool garmentKeepSides=true,garmentThroughLeg=true;int garmentSideFlips;float garmentThroughLegCount;
    bool garmentPelvisFit=true,garmentDeepTargets=true,bodyAutoFit=true;object? bodyAutoFitFor;float garmentPelvisCap=float.NaN;string garmentPelvisFitStatus="";
    void CapPelvisToGarment(BodyCapsule[] capsules,Vector3[] local,GarmentXpbd solver){
        if(!garmentPelvisFit||capsules.Length==0){garmentPelvisFitStatus="";return;}
        var pinned=new List<Vector3>();
        for(int i=0;i<local.Length&&i<solver.VertexToNode.Length;i++)if(solver.IsPinned(i))pinned.Add(local[i]);
        float target=CapsuleFit.OutsideRadius(capsules[0],pinned,garmentSettings.Gap+.003f);
        if(!float.IsFinite(target)){garmentPelvisFitStatus=T("腰部膠囊：固定點太少，未調整","Pelvis capsule: too few pins, unchanged");return;}
        target=Math.Max(target,.03f);
        garmentPelvisCap=!float.IsFinite(garmentPelvisCap)||target<garmentPelvisCap?target:garmentPelvisCap+(target-garmentPelvisCap)*.05f;
        float before=capsules[0].Radius;
        if(garmentPelvisCap<before)capsules[0]=capsules[0] with{Radius=garmentPelvisCap};
        garmentPelvisFitStatus=T($"腰部膠囊：{before*1000:F0} mm → {capsules[0].Radius*1000:F0} mm（不超過裙子腰部）",$"Pelvis capsule: {before*1000:F0} mm -> {capsules[0].Radius*1000:F0} mm (kept inside the skirt waist)");
    }
    double garmentLastValidPose=-1;
    int garmentSampleHz=60;
    readonly GarmentSampleTiming garmentTiming=new();
    readonly GarmentPoseTimeline garmentTimeline=new();
    GarmentPoseTimeline.Pose? garmentAppliedPose;
    bool garmentFreshPose,garmentSyncPose=true,garmentAutoDelay=true;
    float garmentPoseDelayMs=35;
    double GarmentDelay()=>garmentAutoDelay?(garmentSampleHz==0?.035:Math.Max(.025,1.5/garmentSampleHz)):garmentPoseDelayMs*.001;
    void ClearPoseTimeline(){garmentTimeline.Clear();garmentAppliedPose=null;}
    void ResetPoseSync(){ClearPoseTimeline();garmentTiming.ForceNext();RebaseGarmentExperiment();}
    readonly GarmentPoseAlignment garmentAlignment=new();
    bool garmentPoseInterrupted,garmentPoseView=true;
    nint garmentPoseActor;
    string garmentAlignmentStatus="Standing calibration pending";
    bool garmentBoneCollision,garmentShowCapsules=true;
    float garmentThigh=.075f,garmentCalf=.052f,garmentPelvis=.085f,garmentColliderOffset,garmentFriction=.15f,garmentSelfGap=.004f;
    string garmentCollisionStatus="Collision disabled",garmentLegLengths="No leg sample";
    Vector3 garmentLo,garmentHi;
    bool BuildGarmentColliders(float phase,GarmentActorSample? selectedActor=null){
        garmentFreshPose=false;garmentLegLengths="No leg sample";garmentPoseEvidence=null;
        if(!garmentSettings.Body){garmentLocalCapsules=[];garmentCollisionStatus="Body collision disabled";return true;}
        if(!garmentBoneCollision){
            garmentLocalCapsules=GarmentLegProxy.Synthetic(garmentLo,garmentHi,phase,garmentThigh,garmentCalf,garmentPelvis,garmentColliderOffset);
            garmentCollisionStatus="Synthetic leg capsules (estimated dimensions)";return true;
        }
        double now=clock.Elapsed.TotalSeconds;
        if(!client.IsLoggedIn||selectedActor is not GarmentActorSample player||garmentMotion!=2){garmentLocalCapsules=[];garmentCollisionStatus="Select live root motion and a valid actor for bone capsules";return false;}
        if(garmentPoseActor!=player.Key.Address){
            garmentAlignment.Clear();garmentLocalCapsules=[];garmentLastValidPose=-1;garmentTiming.Reset();
            garmentPoseActor=player.Key.Address;garmentPoseInterrupted=true;
        }
        bool sampled=garmentTiming.Due(now,garmentSampleHz);
        bool needsSkin=garmentSkinOverlay||garmentSkinPins||garmentPureSkin;
        long sampleTick=sampled?Stopwatch.GetTimestamp():0;
        if(sampled){garmentBoneProbe.Sample(player.Key.Address,includeSkin:needsSkin||BodyMeshWanted);CaptureAppliedWriteback();}
        bool sampleValid=false,held=false;
        try{
            if(garmentBoneProbe.Space!="Model")throw new ArgumentException(garmentBoneProbe.Status);
            Vector3 Find(string name){
                int i=Array.FindIndex(garmentBoneProbe.Items,b=>b.Name==name);
                if(i<0)throw new ArgumentException("Missing leg bone: "+name);
                return garmentBoneProbe.Items[i].Position;
            }
            var al=Find("j_asi_a_l");var ar=Find("j_asi_a_r");
            var bl=Find("j_asi_b_l");var br=Find("j_asi_b_r");
            var cl=Find("j_asi_c_l");var cr=Find("j_asi_c_r");
            var dl=Find("j_asi_d_l");var dr=Find("j_asi_d_r");
            garmentLegLengths=$"Leg lengths (m): L a-b {Vector3.Distance(al,bl):F3}, b-c {Vector3.Distance(bl,cl):F3}, c-d {Vector3.Distance(cl,dl):F3} | R a-b {Vector3.Distance(ar,br):F3}, b-c {Vector3.Distance(br,cr):F3}, c-d {Vector3.Distance(cr,dr):F3}";
            var hip=(al+ar)*.5f;
            int pelvisIndex=Array.FindIndex(garmentBoneProbe.Items,b=>b.Name=="j_kosi");
            if(pelvisIndex<0)throw new ArgumentException("Missing pelvis rotation bone: j_kosi");
            var pelvisRotation=garmentBoneProbe.Items[pelvisIndex].Rotation;
            if(client.IsGPosing){
                var neck=Find("j_kubi");
                if(!garmentAlignment.ReferenceHip.HasValue&&!GarmentStability.IsStandingReference(hip,neck,dl,dr))
                    throw new ArgumentException("GPose reference is not upright; stop animation and recalibrate standing");
                if(garmentAnatomicalGpose){
                    if(!BodyPose.TryFrame(hip,neck,al,ar,out _,out var anatomical))throw new ArgumentException("Invalid anatomical hip/torso frame");
                    pelvisRotation=anatomical;
                }
                garmentOrientationStatus=garmentAnatomicalGpose?"GPose orientation: hip/torso anatomical frame":"GPose orientation: j_kosi rotation";
            }else garmentOrientationStatus="Normal orientation: j_kosi rotation";
            var frame=garmentAlignment.MeasureRigid(hip,pelvisRotation,garmentLo,garmentHi);
            // Unpose all sampled joints by the same rigid pelvis frame. The
            // solver applies that frame once, preserving the sampled positions.
            var candidate=GarmentLegProxy.FromDoubleKnees(frame.Unpose(al),frame.Unpose(ar),frame.Unpose(bl),frame.Unpose(br),
                frame.Unpose(cl),frame.Unpose(cr),frame.Unpose(dl),frame.Unpose(dr),
                garmentLo,garmentHi,garmentThigh*BodyCoreScale,garmentCalf*BodyCoreScale,garmentPelvis*PelvisCoreScale,garmentColliderOffset);
            garmentAlignment.AcceptRigid(hip,pelvisRotation,frame);
            var heldNodes=garmentSkinNodes;var heldRender=garmentSkinRender;
            garmentSkinRender=[];garmentSkinNodes=[];
            if(garmentSkinOverlay||garmentSkinPins||garmentPureSkin){
                try{
                    if(garmentSource is not LiftMesh mesh||garment==null||mesh.SkinWeights.Length!=mesh.Points.Length)throw new ArgumentException(garmentSource?.SkinStatus??"No mesh");
                    if(garmentBoneProbe.SkinReference.Length==0)throw new ArgumentException(garmentBoneProbe.SkinStatus);
                    RefreshRacialDeform();
                    var skinned=GarmentSkinning.Skin(mesh.Points,mesh.SkinWeights,mesh.SkinPalette,garmentBoneProbe.SkinReference,SkinCurrentForTargets(),garmentDeform);
                    var local=skinned.Select(frame.Unpose).ToArray();
                    var targetLocal=local;
                    if(garmentLegDrapeTargets&&mesh.AutoLegDriven.Length==mesh.Points.Length){
                        if(!ReferenceEquals(garmentRebindFor,mesh)){
                            garmentRebindFor=mesh;garmentRebindWeights=GarmentSegmentation.RebindToPelvis(mesh.SkinWeights,mesh.SkinPalette,mesh.AutoLegDriven,out garmentRebindPalette);
                        }
                        var rebound=GarmentSkinning.Skin(mesh.Points,garmentRebindWeights,garmentRebindPalette,garmentBoneProbe.SkinReference,SkinCurrentForTargets(),garmentDeform);
                        targetLocal=rebound.Select(frame.Unpose).ToArray();
                    }
                    var merged=GarmentSkinning.MergeParticles(targetLocal,garment.VertexToNode,garment.P.Length,out float seam);
                    float max=local.Select((v,i)=>Vector3.Distance(v,mesh.Points[i])).Max();
                    garmentSkinRender=local;
                    garmentSkinStatus=$"LBS candidate: {local.Length}/{mesh.Points.Length} vertices | max vs rigid {max*1000:F1} mm | welded seam spread {seam*1000:F1} mm";
                    if(garmentSkinPins){
                        if(mesh.SelectedFaceCount==0)throw new ArgumentException("Dynamic pins require a cloth selection");
                        if(seam>.02f||max>1f)throw new ArgumentException("Skin target exceeds seam/displacement guard");
                    }
                    garmentSkinNodes=merged;
                    CapPelvisToGarment(candidate,local,garment);
                    if(bodyAutoFit&&bodyActiveSource!=null&&!ReferenceEquals(bodyAutoFitFor,bodyActiveSource)&&bodyLocal.Length==bodyActiveSource.Points.Length&&garmentLocalCapsules.Length==5){
                        FitCapsulesToBody();bodyAutoFitFor=bodyActiveSource;
                    }
                    garmentPoseEvidence=garment.InspectPose(merged,candidate,garmentSettings.Gap);
                }catch(Exception ex){
                    garmentSkinStatus="Skin unavailable: "+ex.Message;garmentSkinNodes=[];
                    if(CanHoldPose(now)&&heldNodes.Length>0){garmentSkinNodes=heldNodes;garmentSkinRender=heldRender;held=true;garmentHeldSamples++;garmentSkinStatus="Holding last skin: "+ex.Message;}
                }
            }else garmentSkinStatus="Skin sampling disabled";
            SampleBodySkin(sampled,frame.Unpose);
            garmentLocalCapsules=candidate;if(!held&&(sampled||garmentLastValidPose<0))garmentLastValidPose=now;
            float angle=2*MathF.Acos(Math.Clamp(MathF.Abs(frame.Rotation.W),0,1))*180/MathF.PI;
            garmentAlignmentStatus=$"Hip/top raw distance {garmentAlignment.RawDistance:F3} m | hip delta {garmentAlignment.Delta.Length():F3} m (Y {garmentAlignment.Delta.Y:F3}) | pelvis rotation {angle:F1} deg | pose {garmentBoneProbe.PoseIndex}";
            sampleValid=!held&&(!needsSkin||garmentSkinNodes.Length>0);garmentFreshPose=sampled&&sampleValid;
            garmentCollisionStatus=$"Sampled model-space leg bones (limit {(garmentSampleHz==0?"per preview update":garmentSampleHz+" Hz")}), rigid pelvis alignment";return true;
        }catch(Exception ex){
            if(CanHoldPose(now)&&garmentLocalCapsules.Length>0){
                // Short glitch: keep simulating on the last timeline pose.
                garmentHeldSamples++;garmentCollisionStatus="Holding last pose: "+ex.Message;return true;
            }
            garmentPoseInterrupted=true;
            double age=garmentLastValidPose<0?double.PositiveInfinity:now-garmentLastValidPose;
            if(age>.25)garmentLocalCapsules=[];
            garmentAlignmentStatus=$"Hip/top raw distance {garmentAlignment.RawDistance:F3} m | attempted hip delta {garmentAlignment.AttemptedDelta:F3} m | calibration {(garmentAlignment.ReferenceHip.HasValue?"retained":"pending")} | pose {garmentBoneProbe.PoseIndex}";
            garmentCollisionStatus="Bone collision paused: "+ex.Message+(garmentLocalCapsules.Length>0?" | last valid capsules (display only)":"");
            return false;
        }finally{
            if(sampled)garmentTiming.Record(now,sampleValid,garmentBoneProbe.ElapsedMs,Stopwatch.GetElapsedTime(sampleTick).TotalMilliseconds);
        }
    }
    void ResetGarmentPreview(){
        StopSkirtWrite();
        CancelC1("Clip cancelled: mesh reset");
        garmentLegLengths="No leg sample";ClearGarmentPose();
        garment=null;garmentSource=null;garmentFaces=[];garmentRun=false;garmentHaveRoot=false;garmentAccum=0;garmentTime=0;garmentMs=0;
        garmentStatus="Select a cloth mesh and initialize";
    }
    void ClearGarmentPose(bool preserveCalibration=false){
        if(!preserveCalibration){garmentAlignment.Clear();garmentPoseActor=0;}
        ClearPoseTimeline();garmentFreshPose=false;
        garmentPoseEvidence=null;
        garmentSkinRender=[];garmentSkinNodes=[];garmentAppliedSkin=[];garmentSkinStatus="Skin not sampled";
        bodyLocal=[];bodyValid=[];
        garmentLocalCapsules=[];garmentBoneProbe.Clear();garmentTiming.ForceNext();garmentLastValidPose=-1;garmentPelvisCap=float.NaN;
        if(!preserveCalibration)garmentTiming.Reset();
        garmentPoseInterrupted=false;garmentAlignmentStatus=preserveCalibration?"Calibration retained; waiting for pose":"Standing calibration pending";
    }
    void RestartGarment(bool preserveCalibration=false,bool keepC1=false){
        if(!keepC1)CancelC1("Clip cancelled: solver reset");
        else if(c1Clip!=null)c1Rebases++;
        c1FreshStep=false;
        ClearGarmentPose(preserveCalibration);
        garmentOrigin=Vector3.Zero;garmentRotation=Quaternion.Identity;garment?.Reset(garmentOrigin,garmentRotation);garmentLegSides.Clear();garmentSideFlips=0;
        garmentLast=clock.Elapsed.TotalSeconds;garmentAccum=0;garmentTime=0;garmentHaveRoot=false;garmentMs=0;
    }
    void InitGarment(LiftMesh current){
        ResetGarmentPreview();
        try{
            if(current.Role!=MeshRole.EquipmentCandidate&&current.Role!=MeshRole.Cloth)throw new ArgumentException("Only confirmed equipment-cloth candidates are supported");
            var weightPins=garmentWeightPins&&current.SkinWeights.Length==current.Points.Length?SkirtFit.WeightPins(current.SkinPalette,current.SkinWeights,free:current.AutoHanging.Length==current.Points.Length?current.AutoHanging:null):null;
            garmentModelRace=MdlRace(ModelPathNow);ResetRacialDeform();
            garment=new GarmentXpbd(GarmentRestPoints(current),current.Indices,current.VertexMask(),garmentAnchor,garmentWeld,weightPins);
            garmentRestDeform=garmentDeform;
            garmentLo=current.Points[0];garmentHi=garmentLo;foreach(var v in current.Points){garmentLo=Vector3.Min(garmentLo,v);garmentHi=Vector3.Max(garmentHi,v);}
            garmentSource=current;garmentFaces=(bool[])current.SelectedFaces.Clone();
            PrepareBodySurface(current);
            RequestAutoLegs();
            RestartGarment();garmentRun=true;garmentStatus="Running indexed garment XPBD preview";RememberEquipment();
            SaveProfile(current);
        }catch(Exception ex){garmentStatus="Initialization failed: "+ex.Message;}
    }
    void StepGarment(){
        c1FreshStep=false;
        EnsureBodySdf();
        if(garment!=null&&garmentSource!=null&&!ReferenceEquals(garmentRestDeform,garmentDeform))RebuildGarmentRest(garmentSource);
        var g=garment;if(g==null)return;
        garmentActorVelocityValid=false;
        double now=clock.Elapsed.TotalSeconds,elapsed=now-garmentLast;garmentLast=now;
        CheckEquipmentChange(now);
        if(!garmentRun){garmentAccum=0;garmentHaveRoot=false;ClearPoseTimeline();return;}
        if(elapsed<0||elapsed>.25){garmentAccum=0;garmentHaveRoot=false;ClearPoseTimeline();garmentPoseInterrupted=true;return;}
        const float h=1f/120;
        Vector3 target=Vector3.Zero;Quaternion targetQ=Quaternion.Identity;
        GarmentActorSample? selectedActor=null;
        if(garmentMotion==2){
            selectedActor=ResolveGarmentActor();
            if(selectedActor is not GarmentActorSample player){
                garmentHaveRoot=false;garmentAccum=0;garmentMs=0;garmentLocalCapsules=[];ClearPoseTimeline();
                garmentStatus="Waiting for selected actor: "+garmentActorStatus;return;
            }
            if(garmentRootActor is not GarmentActorKey previous||!GarmentActorSelection.Matches(previous,player.Key)){
                RestartGarment();garmentRootActor=player.Key;garmentPoseInterrupted=true;
            }
            var p=player.Position;var r=player.Rotation;uint z=client.TerritoryType;
            if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||!float.IsFinite(r)){garmentHaveRoot=false;garmentAccum=0;return;}
            if(!garmentHaveRoot||z!=garmentZone||Vector3.Distance(p,garmentLastPlayer)>1f||Vector3.Distance(p,garmentReference)>5f){
                // A chair/bed or same-zone position rebase resets the solver,
                // not the standing calibration for the same sampled actor.
                bool preserve=z==garmentZone&&garmentPoseActor==player.Key.Address&&garmentAlignment.ReferenceHip.HasValue;
                RestartGarment(preserve,keepC1:preserve);garmentPoseInterrupted=true;
                garmentHaveRoot=true;garmentReference=garmentLastPlayer=p;garmentReferenceYaw=r;garmentZone=z;return;
            }
            if(elapsed>.0001&&elapsed<=.05){garmentActorVelocity=(p-garmentLastPlayer)/(float)elapsed;garmentActorVelocityValid=true;}
            garmentLastPlayer=p;
            target=Vector3.Transform(p-garmentReference,Quaternion.CreateFromAxisAngle(Vector3.UnitY,-garmentReferenceYaw));
            garmentRootY=target.Y;garmentRootPos=target;garmentFloorWorldY=p.Y;
            targetQ=Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.IEEERemainder(r-garmentReferenceYaw,2*MathF.PI));garmentYawRel=targetQ;
        }
        if(!BuildGarmentColliders(garmentMotion==1?.30f*MathF.Sin((float)garmentTime*5):0,selectedActor)){
            garmentAccum=0;garmentMs=0;garmentPoseInterrupted=true;ClearPoseTimeline();
            garmentStatus="Solver frozen (last-step counters): "+garmentCollisionStatus;return;
        }
        if(garmentMotion==2&&garmentSettings.Body&&garmentBoneCollision){
            var frame=garmentAlignment.Frame;
            target+=Vector3.Transform(frame.Translation,targetQ);
            targetQ=Quaternion.Normalize(targetQ*frame.Rotation);
        }
        if((garmentSkinPins||garmentPureSkin)&&(garmentMotion!=2||!garmentSettings.Body||!garmentBoneCollision||garmentSkinNodes.Length!=g.P.Length)){
            garmentAccum=0;garmentMs=0;garmentPoseInterrupted=true;ClearPoseTimeline();garmentStatus="Skin pins paused: "+garmentSkinStatus+" | require valid live bone mode";return;
        }
        bool sync=garmentSyncPose&&garmentMotion==2&&garmentSettings.Body&&garmentBoneCollision;
        if(sync){
            if(garmentPoseInterrupted)ClearPoseTimeline();
            if(garmentFreshPose&&garmentSmoothJumps&&garmentTimeline.Count>0){
                float jump=garmentTimeline.JumpTo(garmentSkinRender,BodyMeshWanted&&bodyLocal.Length>0?bodyLocal:null);
                if(jump>.12f){garmentTimeline.BeginTransition(garmentJumpSeconds);garmentJumpCount++;garmentLastJump=jump;}
            }
            if(garmentFreshPose||garmentTimeline.Count==0||garmentSkinPins&&garmentAppliedPose is { } prior&&prior.Nodes.Length!=g.P.Length)
                garmentTimeline.Add(new(now,target,targetQ,garmentAlignment.Frame.Rotation,garmentLocalCapsules,garmentSkinNodes,garmentSkinRender,
                    garmentAlignment.Frame.Translation,garmentBoneProbe.Scene,
                    BodyMeshWanted&&bodyLocal.Length>0?bodyLocal:null,BodyMeshWanted&&bodyValid.Length>0?bodyValid:null));
        }else ClearPoseTimeline();
        if(garmentPureSkin){
            if(sync){
                garmentAppliedPose=garmentTimeline.EvaluateSmooth(now-GarmentDelay());
                target=garmentAppliedPose.Origin;targetQ=garmentAppliedPose.Rotation;
            }
            var pureNodes=garmentAppliedPose?.Nodes??garmentSkinNodes;
            garmentOrigin=target;garmentRotation=targetQ;g.Reset(target,targetQ,pureNodes);
            garmentAppliedSkin=(Vector3[])pureNodes.Clone();garmentAccum=0;garmentMs=0;garmentPoseInterrupted=false;
            garmentStatus="Pure candidate LBS preview (XPBD and collision projections bypassed)";return;
        }
        if(garmentPoseInterrupted){
            // No catch-up impulse after a rejected/missing pose.
            if(sync)garmentAppliedPose=garmentTimeline.EvaluateSmooth(now-GarmentDelay());
            var resetNodes=garmentAppliedPose?.Nodes??garmentSkinNodes;
            garmentOrigin=garmentAppliedPose?.Origin??target;garmentRotation=garmentAppliedPose?.Rotation??targetQ;
            g.Reset(garmentOrigin,garmentRotation,garmentSkinPins?resetNodes:null);
            garmentAppliedSkin=garmentSkinPins?(Vector3[])resetNodes.Clone():[];
            garmentPoseInterrupted=false;garmentAccum=0;garmentMs=0;garmentStatus="Valid pose recovered; solver rebased";
            return;
        }
        // 0.5.69: under load, fewer catch-up substeps (the lost time is dropped)
        // so a heavy garment cannot spiral the frame rate down.
        garmentAccum+=Math.Min(elapsed,.05);int steps=Math.Min(garmentMs>12?2:6,(int)(garmentAccum/h));
        if(garmentMs>12&&garmentAccum>2*h)garmentAccum=Math.Min(garmentAccum,2*h);
        if(steps==0)return;
        var start=garmentOrigin;var startQ=garmentRotation;long tick=Stopwatch.GetTimestamp();
        try{
            var stepSettings=new ClothSettings{Gravity=garmentSettings.Gravity,Stretch=garmentSettings.Stretch,Bend=garmentSettings.Bend,Gap=garmentSettings.Gap,Damping=garmentSettings.Damping,Inertia=garmentSettings.Inertia,Iterations=garmentSettings.Iterations,Body=garmentSettings.Body&&!garmentBypassBody,Self=garmentSettings.Self&&!garmentBypassSelf};
            var startSkin=garmentAppliedSkin.Length==g.P.Length?garmentAppliedSkin:garmentSkinNodes;
            for(int i=0;i<steps;i++){
                garmentTime+=h;
                if(sync){
                    garmentAppliedPose=garmentTimeline.EvaluateSmooth(now-GarmentDelay()-garmentAccum+h);
                    garmentOrigin=garmentAppliedPose.Origin;garmentRotation=garmentAppliedPose.Rotation;
                }else if(garmentMotion==1){
                    float t=(float)garmentTime;
                    target=new(.065f*MathF.Sin(t*5),.018f*MathF.Sin(t*10),.035f*MathF.Sin(t*5));
                    targetQ=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.30f*MathF.Sin(t*4));
                    garmentOrigin=target;garmentRotation=targetQ;
                }else{
                    float u=(float)(i+1)/steps;garmentOrigin=Vector3.Lerp(start,target,u);garmentRotation=Quaternion.Slerp(startQ,targetQ,u);
                }
                if(garmentSettings.Body&&!garmentBoneCollision)BuildGarmentColliders(garmentMotion==1?.30f*MathF.Sin((float)garmentTime*5):0);
                var worldCapsules=(garmentAppliedPose?.Capsules??garmentLocalCapsules).Select(c=>new BodyCapsule(Cloth.World(c.A,garmentOrigin,garmentRotation),Cloth.World(c.B,garmentOrigin,garmentRotation),c.Radius)).ToArray();
                Vector3[]? subSkin=null;
                var stepBody=StepBodySurface();
                g.Feel=garmentFeel;bool skinFirst=garmentSkinFirst&&stepBody!=null;
                g.CachedSelfContacts=garmentFastSelf;g.SkinAwareGuide=skinFirst;g.DeepTargetRadius=garmentDeepTargets?.09f:.045f;
                float legCore=Math.Max(BodyCoreScale,.01f);
                var skinLegs=worldCapsules.Length==5?worldCapsules.Skip(1).Select(c=>c with{Radius=c.Radius/legCore}).ToArray():Array.Empty<BodyCapsule>();
                g.ThroughLegCapsules=garmentThroughLeg&&skinLegs.Length>0?skinLegs:null;
                g.Sdf=bodySdfEnabled&&bodySdfLive&&stepBody!=null?bodySdf:null;g.SdfTolerance=bodySdfTolerance;g.SdfFriction=bodySdfFrictionOn?bodySdfFriction:0;g.SdfKeepSides=bodySdfKeepSides;g.SdfFaces=bodySdfFaces;
                var (sceneDown,sceneGround)=SolverGroundFrame();g.Down=sceneDown;
                g.GroundY=garmentGround&&garmentMotion==2?sceneGround:null;
                g.SoftLimits=garmentSoftLimits;g.MaxDepenetrationSpeed=garmentDepenetrationCap?garmentDepenetrationSpeed:0;
                if(garmentSkinPins){if(sync)subSkin=garmentAppliedPose!.Nodes;else{float blend=(float)(i+1)/steps;subSkin=garmentSkinNodes.Select((v,k)=>Vector3.Lerp(startSkin[k],v,blend)).ToArray();}}
                g.Step(h,stepSettings,garmentOrigin,garmentRotation,worldCapsules,garmentFriction,garmentSelfGap,garmentStabilize?garmentStability:null,subSkin,garmentSkinPins&&garmentGuideEnabled?garmentGuide:null,garmentSurfaceContact&&!skinFirst,garmentSurfaceLimit,garmentPinRelief&&!skinFirst,garmentPinReliefLimit,garmentSideRecovery&&!skinFirst,garmentSideLimit,garmentAirEnabled?garmentAir:null,garmentAngularBend,garmentAngularAnimation,garmentShapeEnabled?garmentShape:null,garmentAdaptiveEnabled?garmentAdaptive:null,garmentCcd&&!skinFirst,bodySurface:stepBody,bodyBand:bodyBand,bodyLimit:bodyLimit);garmentAccum-=h;
                garmentThroughLegCount=Math.Max(garmentThroughLegCount*.98f,g.ThroughLegTargets);
                if(garmentKeepSides&&stepSettings.Body&&skinLegs.Length>0)
                    garmentSideFlips+=garmentLegSides.Apply(g.P,g.Prev,g.V,g.W,skinLegs,Vector3.Transform(Vector3.UnitZ,garmentRotation),garmentSettings.Gap);
                garmentTiming.RecordStep(g.SideContacts.Detected,g.SideContacts.Corrected,g.SideContacts.HistoryResets);
            }
            garmentAppliedSkin=garmentSkinPins?(Vector3[])(garmentAppliedPose?.Nodes??garmentSkinNodes).Clone():[];
            garmentAccum=Math.Clamp(garmentAccum,0,h);garmentMs=Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            garmentStatus="Running indexed garment XPBD preview";c1FreshStep=true;
        }catch(Exception ex){RestartGarment();garmentRun=false;garmentStatus="Paused: "+ex.Message;}
    }
    void ApplySimpleGarmentPreset(){
        garmentMotion=2;garmentSettings=new ClothSettings{Body=true,Self=true,Gravity=9.8f,Stretch=.95f,Bend=.8f,Damping=5,Inertia=.7f,Iterations=12,Gap=.003f};
        garmentBoneCollision=true;garmentSkinPins=true;garmentSkinOverlay=true;garmentPureSkin=false;garmentGuideEnabled=true;
        garmentGuide.Regional=true;garmentGuide.PosedLengths=true;garmentGuide.ContactAware=true;
        garmentGuide.Follow=.35f;garmentGuide.NearAnchor=1;garmentGuide.Hem=.1f;garmentGuide.TransitionPower=1;garmentGuide.HemMetric=1;garmentGuide.SeparateHemMetrics=false;garmentGuide.HemStretchMetric=1;garmentGuide.HemBendMetric=.35f;
        garmentGuide.SoftDistance=.20f;garmentGuide.StretchBlend=.25f;garmentGuide.BendBlend=.8f;garmentGuide.ContactFadeDepth=.015f;garmentGuide.ContactRecovery=.25f;
        garmentStabilize=true;garmentStability.Recovery=2;garmentStability.VerticalInertia=.7f;garmentStability.RotationInertia=.7f;garmentStability.MaxLagSpeed=1.5f;
        garmentBypassBody=garmentBypassSelf=false;garmentShowRegions=garmentShowSuppression=false;
        garmentRest=false;garmentAnchors=true;garmentShowCapsules=true;garmentPoseView=true;garmentAnatomicalGpose=true;
        garmentThigh=.075f;garmentCalf=.052f;garmentPelvis=.085f;garmentColliderOffset=0;garmentFriction=.15f;garmentSelfGap=.004f;
        garmentAnchor=.20f;garmentWeld=true;
        ApplyCollisionFixDefaults();
    }
    void DrawGarmentPhysics(LiftMesh current){
        ImGui.Separator();ImGui.PushID("B74Garment");
        try{
            ImGui.TextUnformatted(T("3. 衣物物理預覽","3. Garment physics preview"));
            if(developerMode)ImGui.TextWrapped(T("使用目前選取的實際網格。先確認只有布料，再建立解算器。僅 CPU 預覽；支援近似膠囊及粒子碰撞，無蒙皮或遊戲寫回。","Uses the selected actual mesh. Confirm cloth only before initialization. CPU preview with approximate capsule and particle contacts; no skinning or game writes."));
            if(garment!=null&&(!ReferenceEquals(garmentSource,current)||!garmentFaces.SequenceEqual(current.SelectedFaces)))ResetGarmentPreview();
            if(ImGui.CollapsingHeader(T("固定點與網格設定","Anchors and mesh settings"))){
            if(ImGui.SliderFloat(T("腰部固定高度比例","Top anchor fraction"),ref garmentAnchor,0,.80f)){ResetGarmentPreview();}
            if(ImGui.Checkbox(T("合併完全重合的接縫頂點","Weld exact coincident seams"),ref garmentWeld))ResetGarmentPreview();
            if(ImGui.Button(T("確認布料並依目前設定啟動","Confirm cloth and start with current settings")))InitGarment(current);
            ImGui.SameLine();if(ImGui.Button(T("重置 XPBD","Reset XPBD"))){RestartGarment();}
            }
            if(!developerMode){
                bool eligible=(current.Role==MeshRole.EquipmentCandidate||current.Role==MeshRole.Cloth)&&current.SelectedFaceCount>0&&current.SkinWeights.Length==current.Points.Length;
                if(garment==null){
                    ImGui.TextWrapped(T("已依裙骨權重自動選取布料（皮膚、安全褲會當成碰撞體）。請在上方預覽確認選取範圍；角色須先站立。","Cloth was auto-selected from skirt-bone weights (skin and shorts become colliders). Check the selection above; start with the actor standing."));
                    if(eligible){
                        if(ImGui.Button(T("確認選取的布料，啟動物理","Confirm the selected cloth and start physics"))){
                            ApplySimpleGarmentPreset();ApplySavedProfile();InitGarment(current);if(garment!=null)editClothSelection=false;
                        }
                    }else{
                        ImGui.TextWrapped(T("這個 Mesh 沒有可啟動的布料。","No cloth to start in this mesh.")+(current.AutoStatus.Length>0?" "+current.AutoStatus:""));
                        ImGui.TextWrapped(T("插件是透過裙骨（j_sk_）讓角色身上的衣服動；沒有裙骨權重的衣服目前只能在開發者模式預覽，無法寫回。","The plugin moves the worn garment through skirt bones (j_sk_); garments without them can only be previewed in developer mode, not written back."));
                    }
                }else if(eligible&&ImGui.Button(T("套用推薦物理設定","Apply recommended physics settings"))){
                    ApplySimpleGarmentPreset();InitGarment(current);
                }
            }
            DrawBodySourceCapture();
            if(garment==null){ImGui.TextWrapped(garmentStatus);return;}
            var g=garment;
            DrawGarmentActorSelection();
            if(ImGui.Checkbox(T("執行 XPBD","Run XPBD"),ref garmentRun)){garmentLast=clock.Elapsed.TotalSeconds;garmentAccum=0;garmentHaveRoot=false;}
            if(garmentBoneCollision&&garmentSettings.Body){ImGui.SameLine();if(ImGui.Button(T("站立時重新校準骨盆","Recalibrate pelvis while standing")))RestartGarment();}
            DrawSimpleFeel(g);
            if(!developerMode)DrawSimpleRealSkirt(current);
            ImGui.Separator();
            ImGui.Checkbox(T("顯示進階設定","Show advanced settings"),ref garmentAdvanced);
            Tip("所有研究用參數與 0.5.42 之後的修正開關（預設都已開啟，平常不需要動）。","All research parameters and the fix switches since 0.5.42 (all on by default; normally nothing to change).");
            if(garmentAdvanced){
            if(ImGui.CollapsingHeader(T("動作來源","Motion source"))){
            string[] motions=[T("靜止","Stand"),T("模擬擺動","Synthetic sway"),T("角色根節點","Live root motion")];
            for(int i=0;i<motions.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(motions[i],garmentMotion==i)&&garmentMotion!=i){garmentMotion=i;RestartGarment();}}
            }
            if(ImGui.CollapsingHeader(T("基本物理參數","Basic physics parameters"))){
            ImGui.SliderFloat(T("重力 (m/s²)","Gravity"),ref garmentSettings.Gravity,0,20);
            ImGui.SliderFloat(T("拉伸硬度","Stretch stiffness"),ref garmentSettings.Stretch,0,1);
            ImGui.SliderFloat(garmentAngularBend?T("二面角彎曲阻力","Dihedral bending stiffness"):T("彎曲阻力（近似）","Approximate bend"),ref garmentSettings.Bend,0,1);
            if(ImGui.Checkbox(T("二面角彎曲（實驗）","Dihedral bending (experimental)"),ref garmentAngularBend))RebaseGarmentExperiment();
            if(garmentAngularBend){
                ImGui.SliderFloat(T("二面角動畫參考比例","Animated dihedral reference"),ref garmentAngularAnimation,0,1);
                ImGui.TextWrapped(T("0 保留原始布面夾角；1 混合動畫夾角，仍受分區彎曲參考比例限制。與舊彎曲阻力數值不等效；不改拉伸及碰撞。","0 uses bind angles; 1 follows animated angles subject to regional bend retention. Stiffness is not equivalent to legacy distance bend. Stretch and contacts unchanged."));
            }
            ImGui.SliderFloat(T("阻尼","Damping"),ref garmentSettings.Damping,0,12);
            ImGui.SliderFloat(T("慣性","Inertia"),ref garmentSettings.Inertia,0,1);
            ImGui.SliderInt(T("解算迭代次數","Iterations"),ref garmentSettings.Iterations,3,15);
            }
            if(ImGui.CollapsingHeader(T("局部布料形狀與挺度","Local fabric shape and stiffness"))){
                if(ImGui.Checkbox(T("局部形狀維持（實驗）","Local shape preservation (experimental)"),ref garmentShapeEnabled))RebaseGarmentExperiment();
                if(garmentShapeEnabled){
                    ImGui.Checkbox(T("布面面積約束","Triangle area constraints"),ref garmentShape.AreaEnabled);
                    ImGui.SliderFloat(T("面積約束硬度","Area stiffness"),ref garmentShape.AreaStiffness,0,1,"%.3f");
                    ImGui.SliderFloat(T("原始面積下限比例","Minimum bind area ratio"),ref garmentShape.MinAreaRatio,.5f,1,"%.3f");
                    ImGui.SliderFloat(T("原始面積上限比例","Maximum bind area ratio"),ref garmentShape.MaxAreaRatio,1,4,"%.3f");
                    ImGui.SliderFloat(T("原始皺褶挺度加成","Rest crease stiffness boost"),ref garmentShape.CreaseBoost,0,5,"%.3f");
                    if(!garmentAngularBend)ImGui.TextWrapped(T("皺褶挺度需要二面角彎曲。","Crease reinforcement requires dihedral bending."));
                }
                if(ImGui.Button(T("套用百褶布料測試","Apply pleated fabric test"))){
                    garmentShapeEnabled=true;garmentShape.AreaEnabled=true;garmentShape.AreaStiffness=.75f;
                    garmentShape.MinAreaRatio=.85f;garmentShape.MaxAreaRatio=1.25f;garmentShape.CreaseBoost=2;
                    RebaseGarmentExperiment();
                }
                ImGui.TextWrapped(T("基於原始布面面積範圍與原始折角的局部約束，不直接向外推裙擺。碰撞仍最後處理；不保證無翻面或塌陷。測試按鈕只改本區設定。","Local bind-area band and rest-crease reinforcement, not outward expansion. Contacts remain last; no inversion or collapse guarantee. Preset changes this section only."));
            }
            if(ImGui.CollapsingHeader(T("慣性與形狀回復","Inertia and shape recovery"))){
            if(ImGui.Checkbox(T("限制慣性並加入形狀回復","Bound inertia and add rest recovery"),ref garmentStabilize))RestartGarment(true);
            ImGui.SliderFloat(T("垂直慣性倍率","Vertical inertia multiplier"),ref garmentStability.VerticalInertia,0,1);
            ImGui.SliderFloat(T("旋轉慣性倍率","Rotation inertia multiplier"),ref garmentStability.RotationInertia,0,1);
            ImGui.SliderFloat(T("形狀回復強度","Rest recovery"),ref garmentStability.Recovery,0,40);
            ImGui.SliderFloat(T("慣性相對速度上限","Relative inertia speed cap"),ref garmentStability.MaxLagSpeed,.1f,4);
            if(client.IsGPosing&&ImGui.Checkbox(T("GPose 使用髖部與軀幹方向","GPose anatomical hip/torso orientation"),ref garmentAnatomicalGpose))RestartGarment();
            ImGui.TextWrapped(garmentOrientationStatus);
            if(ImGui.Button(T("套用穩定測試參數","Apply stable test parameters"))){
                garmentSettings.Stretch=.95f;garmentSettings.Bend=.8f;garmentSettings.Damping=5;garmentSettings.Inertia=.3f;garmentSettings.Iterations=12;
                garmentStability.VerticalInertia=.35f;garmentStability.RotationInertia=.35f;garmentStability.Recovery=12;garmentStability.MaxLagSpeed=1.5f;
                garmentStabilize=true;RestartGarment(true);
            }
            }
            if(ImGui.CollapsingHeader(T("預覽顯示","Preview display"))){
            ImGui.SliderFloat(T("預覽縮放","Zoom"),ref garmentZoom,.6f,3);
            ImGui.SliderFloat(T("水平視角","Yaw"),ref garmentYaw,-MathF.PI,MathF.PI);
            ImGui.SliderFloat(T("垂直視角","Pitch"),ref garmentPitch,-1.45f,1.45f);
            ImGui.Checkbox(T("原形對照","Rest overlay"),ref garmentRest);ImGui.SameLine();ImGui.Checkbox(T("顯示固定點","Anchors"),ref garmentAnchors);
            ImGui.Checkbox(T("顯示碰撞體","Show capsules"),ref garmentShowCapsules);
            ImGui.Checkbox(T("預覽顯示骨盆姿勢旋轉","Preview pelvis orientation"),ref garmentPoseView);
            ImGui.Checkbox(T("顯示分區粒子","Show region particles"),ref garmentShowRegions);
            ImGui.Checkbox(T("顯示受抑制粒子（紅色）","Show suppressed particles (red)"),ref garmentShowSuppression);
            if(ImGui.Checkbox(T("顯示蒙皮參考網格（紫色）","Show skinned reference (purple)"),ref garmentSkinOverlay)){ResetPoseSync();if(!garmentSkinOverlay&&!garmentSkinPins)garmentSkinRender=[];}
            }
            if(ImGui.CollapsingHeader(T("身體與布料碰撞","Body and cloth collision"))){
            if(ImGui.Checkbox(T("身體膠囊碰撞","Body capsule collision"),ref garmentSettings.Body))RestartGarment();
            if(ImGui.Checkbox(T("布料粒子自碰撞","Particle self contact"),ref garmentSettings.Self))RestartGarment();
            if(ImGui.Checkbox(T("實際腿部骨骼（實驗性）","Sample live leg bones (experimental)"),ref garmentBoneCollision))RestartGarment();
            ImGui.SliderFloat(T("骨盆半徑 (m)","Pelvis radius (m)"),ref garmentPelvis,.035f,.16f);
            ImGui.SliderFloat(T("大腿半徑 (m)","Thigh radius (m)"),ref garmentThigh,.035f,.13f);
            ImGui.SliderFloat(T("小腿半徑 (m)","Calf radius (m)"),ref garmentCalf,.025f,.09f);
            ImGui.SliderFloat(T("碰撞體垂直偏移 (m)","Capsule vertical offset (m)"),ref garmentColliderOffset,-.15f,.15f);
            ImGui.SliderFloat(T("身體碰撞間距 (m)","Body gap (m)"),ref garmentSettings.Gap,.001f,.008f,"%.3f");
            ImGui.SliderFloat(T("自碰撞距離 (m)","Self contact distance (m)"),ref garmentSelfGap,.001f,.012f,"%.3f");
            ImGui.SliderFloat(T("接觸摩擦（近似）","Contact friction (approximate)"),ref garmentFriction,0,1);
            if(ImGui.Checkbox(T("粒子連續碰撞 CCD（實驗）","Particle continuous collision CCD (experimental)"),ref garmentCcd))RebaseGarmentExperiment();
            if(garmentCcd)ImGui.TextWrapped(T("掃掠粒子與前後兩個膠囊姿勢；只處理可動粒子，保留離散布面碰撞。姿勢跳變會略過；非完整布面 CCD。","Sweeps movable particles against consecutive capsule poses; keeps discrete surface contacts. Skips discontinuities; not full cloth surface CCD."));
            if(ImGui.Checkbox(T("布面膠囊碰撞（實驗）","Triangle capsule contacts (experimental)"),ref garmentSurfaceContact))RebaseGarmentExperiment();
            ImGui.SliderFloat(T("單次布面頂點修正上限 (m)","Surface correction per vertex/contact (m)"),ref garmentSurfaceLimit,.002f,.05f,"%.3f");
            if(garmentSurfaceContact)ImGui.TextWrapped(T($"離散布面碰撞：{g.SurfaceFaceCount} / 4000 面；需開啟身體碰撞。超過上限會暫停解算。布面投影不移動固定點，尚無連續碰撞。",$"Discrete surface contact: {g.SurfaceFaceCount} / 4000 faces; requires body projections. Over budget pauses solver. Surface projection leaves pins fixed; no CCD."));
            }
            DrawFeelControls(g);
            DrawFrameTickControls(g);
            DrawStabilityControls(g);
            DrawBodySurfaceControls(g);
            if(ImGui.CollapsingHeader(T("骨骼蒙皮與動畫導引","Skinning and animation guide"))){
            ImGui.TextWrapped(current.SkinStatus);
            if(ImGui.Checkbox(T("使用蒙皮動態固定點（實驗）","Use skinned dynamic pins (experimental)"),ref garmentSkinPins))RestartGarment(true);
            if(ImGui.Checkbox(T("純蒙皮對照（不執行物理）","Pure skin comparison (no physics)"),ref garmentPureSkin)){RestartGarment(true);garmentPoseInterrupted=true;}
            if(ImGui.Checkbox(T("動畫導引物理（實驗）","Animation-guided physics (experimental)"),ref garmentGuideEnabled)){RestartGarment(true);garmentPoseInterrupted=true;}
            if(ImGui.Checkbox(T("使用動畫實際邊長（實驗）","Use posed edge lengths (experimental)"),ref garmentGuide.PosedLengths))RebaseGarmentExperiment();
            if(ImGui.Checkbox(T("略過身體碰撞解算（保留骨骼）","Bypass body projections (keep bones)"),ref garmentBypassBody))RebaseGarmentExperiment();
            if(ImGui.Checkbox(T("略過自碰撞解算","Bypass self projections"),ref garmentBypassSelf))RebaseGarmentExperiment();
            ImGui.TextWrapped(T("診斷開關：略過碰撞不代表沒有穿模。實際動畫邊長模式會覆蓋下方拉伸與彎曲參考混合，保留數值上下限。","Diagnostic bypass is not collision-free. Posed lengths override stretch/bend reference blends with numeric bounds."));
            ImGui.SliderFloat(T("動畫跟隨強度","Animation follow strength"),ref garmentGuide.Follow,0,1);
            ImGui.SliderFloat(T("動畫拉伸參考混合","Animated stretch reference blend"),ref garmentGuide.StretchBlend,0,1);
            ImGui.SliderFloat(T("動畫彎曲參考混合","Animated bend reference blend"),ref garmentGuide.BendBlend,0,1);
            ImGui.SliderFloat(T("柔性偏移範圍 (m)","Soft deviation range (m)"),ref garmentGuide.SoftDistance,.02f,.25f);
            }
            if(ImGui.CollapsingHeader(T("分區自由布料","Regional free cloth"))){
            if(ImGui.Checkbox(T("分區自由布料（實驗）","Regional free cloth (experimental)"),ref garmentGuide.Regional))RebaseGarmentExperiment();
            ImGui.SliderFloat(T("近固定點動畫倍率","Near-anchor animation multiplier"),ref garmentGuide.NearAnchor,0,1);
            ImGui.SliderFloat(T("自由裙擺動畫倍率","Free hem animation multiplier"),ref garmentGuide.Hem,0,1);
            ImGui.SliderFloat(T("過渡曲線","Transition power"),ref garmentGuide.TransitionPower,.25f,4);
            if(ImGui.Checkbox(T("獨立拉伸與彎曲參考（實驗）","Separate stretch and bend references (experimental)"),ref garmentGuide.SeparateHemMetrics))RebaseGarmentExperiment();
            if(garmentGuide.SeparateHemMetrics){
                ImGui.SliderFloat(T("裙擺動畫拉伸參考比例","Hem animated stretch retention"),ref garmentGuide.HemStretchMetric,0,1);
                ImGui.SliderFloat(T("裙擺動畫彎曲參考比例","Hem animated bend retention"),ref garmentGuide.HemBendMetric,0,1);
                ImGui.TextWrapped(T("只調整自由區約束目標長度，不是動畫位移混合。固定區仍使用原本參考；彎曲為對頂點距離約束。","Changes free-region constraint target distances, not animation displacement blending. Anchor region retains its reference; bending uses opposite-vertex distances."));
            }else ImGui.SliderFloat(T("裙擺保留動畫邊長比例","Hem animated metric retention"),ref garmentGuide.HemMetric,0,1);
            if(ImGui.Button(T("套用日常自由彎曲測試","Apply everyday free-bend test"))){
                garmentGuide.Regional=true;garmentGuide.SeparateHemMetrics=true;
                garmentGuide.HemStretchMetric=1;garmentGuide.HemBendMetric=.35f;
                RebaseGarmentExperiment();
            }
            ImGui.TextWrapped(T("日常測試只啟用分區與獨立參考，保留其他物理、碰撞、動畫跟隨與取樣設定。須已啟用動畫導引與動態固定點。","Everyday test enables regions and split references only; preserves other physics, collision, follow and sampling settings. Requires animation guide and dynamic pins."));
            if(ImGui.Button(T("套用自由布料測試","Apply free cloth test"))){
                garmentGuide.Regional=true;garmentGuide.PosedLengths=true;garmentGuideEnabled=true;
                garmentGuide.Follow=.35f;garmentGuide.NearAnchor=1;garmentGuide.Hem=.1f;garmentGuide.TransitionPower=1;garmentGuide.HemMetric=1;garmentGuide.SeparateHemMetrics=false;
                garmentGuide.SoftDistance=.20f;garmentStability.Recovery=2;garmentSettings.Inertia=.7f;
                garmentStability.VerticalInertia=.7f;garmentStability.RotationInertia=.7f;garmentStabilize=true;
                garmentSkinPins=true;garmentPureSkin=false;garmentBypassBody=garmentBypassSelf=false;garmentShowRegions=true;
                RebaseGarmentExperiment();
            }
            ImGui.TextWrapped(T("分區依原始網格到固定點的最短路徑；不改固定點或碰撞優先順序。舊版共用比例保留供對照；獨立模式建議先維持拉伸 1，再降低彎曲。","Regions use bind-mesh distance to pins. Pins and contact priority unchanged. Legacy shared retention remains for comparison; keep stretch at 1 initially and reduce bend."));
            }
            if(ImGui.CollapsingHeader(T("穿模修正","Overlap correction"))){
            ImGui.Checkbox(T("穿模時降低動畫影響（實驗）","Reduce animation influence on overlap (experimental)"),ref garmentGuide.ContactAware);
            if(ImGui.Checkbox(T("固定區下緣有限避碰（實驗）","Limited lower-anchor relief (experimental)"),ref garmentPinRelief))RebaseGarmentExperiment();
            ImGui.SliderFloat(T("固定區修正上限 (m)","Anchor target relief limit (m)"),ref garmentPinReliefLimit,.002f,.04f,"%.3f");
            ImGui.TextWrapped(T("只修正固定區下半部的已選布料；最上方、遮罩邊界、未使用及孤立粒子保持原位。需蒙皮動態固定點與身體碰撞。","Only selected cloth in lower half of anchor band is eligible. Top, mask boundary, unused and orphan nodes stay fixed. Requires skin pins and body contacts."));
            if(ImGui.Checkbox(T("近表面錯側修復（實驗）","Near-surface side recovery (experimental)"),ref garmentSideRecovery))RebaseGarmentExperiment();
            ImGui.SliderFloat(T("單步錯側修正上限 (m)","Side correction per pair/substep (m)"),ref garmentSideLimit,.002f,.05f,"%.3f");
            ImGui.TextWrapped(T("使用上一個安全近表面位置，嘗試沿膠囊外側轉回；只修正可動粒子。大幅姿勢跳變清除歷史，不是 CCD 或完整翻面修復。","Use the previous clear near-surface side and try turning around the proxy. Movable particles only. Pose discontinuities clear history; not CCD or full inversion repair."));
            ImGui.SliderFloat(T("穿模抑制深度 (m)","Full suppression depth (m)"),ref garmentGuide.ContactFadeDepth,.002f,.06f);
            ImGui.SliderFloat(T("動畫權重恢復時間常數 (s)","Animation weight recovery time constant (s)"),ref garmentGuide.ContactRecovery,.05f,2);
            ImGui.TextWrapped(T("僅當蒙皮動態固定點、動畫導引及身體碰撞解算啟用時生效。固定點不變；不修改動畫邊長。","Requires dynamic pins, animation guide and body projections. Pins and animation edge lengths unchanged."));
            ImGui.TextWrapped(T("純蒙皮模式仍需執行 XPBD 開關及有效角色骨骼，但不進行碰撞或物理解算。動畫導引需啟用蒙皮動態固定點；碰撞最後解算，柔性距離非硬限制。","Pure skin needs Run XPBD enabled and valid live bones, but bypasses simulation. Guide requires dynamic pins; contacts solve last, deviation range is soft."));
            }
            if(ImGui.CollapsingHeader(T("骨骼取樣與效能","Bone sampling and performance"))){
                int[] rates=[10,30,60,120,0];string[] labels=["10 Hz","30 Hz","60 Hz","120 Hz",T("每次預覽更新","Every preview update")];
                for(int i=0;i<rates.Length;i++){
                    if(i>0&&i<4)ImGui.SameLine();
                    if(ImGui.RadioButton(labels[i],garmentSampleHz==rates[i])&&garmentSampleHz!=rates[i]){
                        garmentSampleHz=rates[i];garmentTiming.Reset();ResetPoseSync();
                    }
                }
                if(ImGui.Checkbox(T("同步姿勢時間插值（實驗）","Synchronized pose interpolation (experimental)"),ref garmentSyncPose))ResetPoseSync();
                if(ImGui.Checkbox(T("自動設定插值延遲","Automatic interpolation delay"),ref garmentAutoDelay))ResetPoseSync();
                if(!garmentAutoDelay&&ImGui.SliderFloat(T("插值延遲 (ms)","Interpolation delay (ms)"),ref garmentPoseDelayMs,10,180,"%.0f"))ResetPoseSync();
                ImGui.TextWrapped(T("同步根節點、骨盆旋轉、蒙皮位置及膠囊。使用有延遲的已知姿勢，不預測未來；未做逐骨骼重新蒙皮。","Synchronizes sampled root, pelvis, skinned positions and capsules. Buffered known poses only; no extrapolation or per-bone reskinning."));
                if(ImGui.Button(T("清除取樣與錯側累計","Reset sample and side totals")))garmentTiming.Reset();
                ImGui.TextWrapped(T("取樣上限受預覽更新與安全讀取限制；不等於遊戲動畫更新率。120 Hz 及每次更新為效能實驗。解算仍為固定 120 Hz 子步。","Sampling is limited by preview updates and validated reads, not animation FPS. 120 Hz and every-update modes are experiments. Solver substep remains 120 Hz."));
            }
            if(ImGui.CollapsingHeader(T("空氣動力學","Aerodynamics"))){
                if(ImGui.Checkbox(T("布面風壓與空氣阻力（實驗）","Face pressure and air drag (experimental)"),ref garmentAirEnabled))RebaseGarmentExperiment();
                ImGui.SliderFloat(T("布料面密度 (kg/m²)","Fabric areal density (kg/m²)"),ref garmentAir.Density,.03f,1,"%.3f");
                ImGui.SliderFloat(T("布面風壓係數","Normal pressure coefficient"),ref garmentAir.Pressure,0,2);
                ImGui.SliderFloat(T("切向空氣阻力係數","Tangential drag coefficient"),ref garmentAir.TangentialDrag,0,.5f);
                ImGui.SliderFloat(T("氣流加速度上限 (m/s²)","Air acceleration limit (m/s²)"),ref garmentAir.MaxAcceleration,1,60);
                ImGui.SliderFloat(T("相對氣流速度上限 (m/s)","Relative air speed limit (m/s)"),ref garmentAir.MaxAirSpeed,1,15);
                if(ImGui.Checkbox(T("平滑相對氣流輸入（實驗）","Filter relative airflow input (experimental)"),ref garmentAir.FilterInput))RebaseGarmentExperiment();
                if(garmentAir.FilterInput)ImGui.SliderFloat(T("氣流平滑時間常數 (s)","Airflow filter time constant (s)"),ref garmentAir.InputTimeConstant,.01f,.2f,"%.3f");
                ImGui.SliderFloat(T("環境風 X (m/s)","Ambient wind X (m/s)"),ref garmentAir.WindX,-5,5);
                ImGui.SliderFloat(T("環境風 Y (m/s)","Ambient wind Y (m/s)"),ref garmentAir.WindY,-5,5);
                ImGui.SliderFloat(T("環境風 Z (m/s)","Ambient wind Z (m/s)"),ref garmentAir.WindZ,-5,5);
                if(ImGui.Button(T("套用輕薄布料氣流測試","Apply light fabric airflow test"))){
                    garmentAirEnabled=true;garmentAir.Density=.12f;garmentAir.Pressure=1.2f;garmentAir.TangentialDrag=.08f;
                    garmentAir.FilterInput=true;garmentAir.InputTimeConstant=.045f;
                    garmentAir.MaxAcceleration=25;garmentAir.MaxAirSpeed=8;garmentAir.WindX=garmentAir.WindY=garmentAir.WindZ=0;
                    RebaseGarmentExperiment();
                }
                ImGui.TextWrapped(T("環境風以預覽世界軸為準；零風仍有移動造成的相對氣流。只改氣流，不改其他參數。近似雙面風壓，沒有流體、遮蔽或內部氣壓。","Wind uses preview world axes. Motion creates relative airflow even with zero wind. Preset only changes airflow. Approximate two-sided pressure, no fluid, shielding or internal pressure."));
            }
            if(ImGui.CollapsingHeader(T("自適應混合物理","Adaptive hybrid physics"))){
                if(ImGui.Checkbox(T("自適應物理（實驗）","Adaptive physics (experimental)"),ref garmentAdaptiveEnabled))RebaseGarmentExperiment();
                if(garmentAdaptiveEnabled){
                    if(ImGui.Checkbox(T("移動時降低自由區動畫導引","Motion-dependent free-region guide"),ref garmentAdaptive.MotionGuide))RebaseGarmentExperiment();
                    ImGui.SliderFloat(T("移動時裙擺導引最低倍率","Minimum moving hem guide multiplier"),ref garmentAdaptive.MinHemGuide,0,1,"%.3f");
                    ImGui.SliderFloat(T("完整反應速度 (m/s)","Full response speed (m/s)"),ref garmentAdaptive.MotionSpeed,.5f,6,"%.2f");
                    ImGui.SliderFloat(T("權重平滑時間 (s)","Weight response time (s)"),ref garmentAdaptive.Response,.03f,.5f,"%.3f");
                    if(ImGui.Checkbox(T("協調拉伸與布面面積","Coordinate stretch and area"),ref garmentAdaptive.CoordinateMetrics))RebaseGarmentExperiment();
                    ImGui.SliderFloat(T("約束協調強度","Metric coordination strength"),ref garmentAdaptive.MetricStrength,0,1,"%.3f");
                    if(!garmentShapeEnabled||!garmentShape.AreaEnabled||garmentShape.AreaStiffness<=0)
                        ImGui.TextWrapped(T("面積協調需要局部形狀及有效面積約束。","Metric coordination requires active local area constraints."));
                    if(!garmentSkinPins||!garmentGuideEnabled)ImGui.TextWrapped(T("自適應需要蒙皮動態固定點及動畫導引。","Adaptive policy requires dynamic skin pins and animation guide."));
                }
                if(ImGui.Button(T("套用自適應測試","Apply adaptive test"))){
                    garmentAdaptiveEnabled=true;garmentAdaptive.MotionGuide=garmentAdaptive.CoordinateMetrics=true;
                    garmentAdaptive.MinHemGuide=.35f;garmentAdaptive.MotionSpeed=2.5f;garmentAdaptive.Response=.12f;garmentAdaptive.MetricStrength=.75f;
                    RebaseGarmentExperiment();
                }
                ImGui.TextWrapped(T("使用解算座標速度近似動態程度，不辨識動作類型。只降低自由區導引；全可動三角面才參與邊長協調。固定點、碰撞、氣流與手動數值不變。","Uses solver-frame speed as a motion proxy, not gait recognition. Reduces free-region guide; coordinates only fully movable faces. Pins, contacts, air and manual values unchanged."));
            }
            }
            lastDrawFrame=frameIndex;StepGarment();
            DrawC1(current,g);
            if(!developerMode){
                ImGui.TextWrapped(garmentRun?garmentStatus:T("已暫停；勾選執行 XPBD 可繼續。","Paused; enable Run XPBD to continue.")+" | "+garmentStatus);
                ImGui.TextWrapped($"Capsules {garmentLocalCapsules.Length} | solver {garmentMs:F2} ms | max offset {g.MaxDisplacement*1000:F1} mm");
                if(garmentPoseEvidence is GarmentXpbd.PoseEvidence brief&&brief.PinnedOverlap>0)ImGui.TextWrapped(T($"注意：{brief.PinnedOverlap} 個固定粒子與碰撞體重疊。",$"Warning: {brief.PinnedOverlap} pinned particles overlap capsule proxies."));
                if(!garmentRun||garmentPoseInterrupted)ImGui.TextWrapped(garmentSkinStatus);
            }
            if(developerMode||garmentAdvanced)DrawCollisionFixes();
            if(garmentAdvanced&&ImGui.CollapsingHeader(T("詳細診斷","Detailed diagnostics"))){
            if(garmentAppliedPose!=null)ImGui.TextWrapped("LBS evidence below: latest sampled candidate, not delayed solver pose");
            ImGui.TextWrapped(garmentSkinStatus);
            if(garmentPoseEvidence is GarmentXpbd.PoseEvidence evidence){
                ImGui.TextWrapped($"LBS edge/bind min {evidence.MinEdgeRatio:F3} max {evidence.MaxEdgeRatio:F3} | short (<25%) {evidence.ShortEdges}/{evidence.Edges}");
                ImGui.TextWrapped($"LBS capsule overlap: movable {evidence.MovableOverlap}/{g.P.Length-g.PinnedCount} ({evidence.MovableDepth*1000:F1} mm), pinned {evidence.PinnedOverlap}/{g.PinnedCount} ({evidence.PinnedDepth*1000:F1} mm)");
            }
            ImGui.TextWrapped(garmentCollisionStatus);
            double sampleNow=clock.Elapsed.TotalSeconds;
            var measured=garmentTiming.Rates(sampleNow);
            string sampleAge=garmentTiming.LastValidTime<0?"N/A":$"{garmentTiming.AgeMs(sampleNow):F1} ms";
            ImGui.TextWrapped($"Sample attempts {measured.AttemptHz:F1} Hz | valid {measured.ValidHz:F1} Hz (recent 2s, warmup 0.5s) | last interval {garmentTiming.LastIntervalMs:F1} ms | last valid age {sampleAge}");
            ImGui.TextWrapped($"Sample totals {garmentTiming.Attempts} attempts / {garmentTiming.Valid} valid / {garmentTiming.Failed} rejected | consecutive rejected {garmentTiming.ConsecutiveFailures}");
            ImGui.TextWrapped($"Bone read last/mean/peak {garmentTiming.LastReadMs:F2}/{garmentTiming.MeanReadMs:F2}/{garmentTiming.PeakReadMs:F2} ms | sampled pose build {garmentTiming.LastBuildMs:F2} ms");
            if(garmentAppliedPose is GarmentPoseTimeline.Pose applied)ImGui.TextWrapped($"Pose sync ON | delay {GarmentDelay()*1000:F1} ms | applied age {(sampleNow-applied.Time)*1000:F1} ms | buffer {garmentTimeline.Count} | lerp {garmentTimeline.Interpolated} | hold oldest/newest {garmentTimeline.HeldOldest}/{garmentTimeline.HeldNewest}");
            else ImGui.TextWrapped("Pose sync: no active buffered pose");
            ImGui.TextWrapped($"Solver substeps {garmentTiming.SolverSteps} | side totals detected {garmentTiming.SideDetected} / corrected {garmentTiming.SideCorrected} / history resets {garmentTiming.SideResets}");
            if(garmentBoneCollision&&garmentSettings.Body){
                ImGui.TextWrapped(garmentLegLengths);
                ImGui.TextWrapped(garmentAlignmentStatus);

            }
            string residual=garmentPureSkin||garmentBypassBody||!garmentSettings.Body?"N/A (body projections off)":$"{g.MaxBodyPenetration*1000:F2} mm";
            ImGui.TextWrapped($"Capsules {garmentLocalCapsules.Length} | body projections {g.BodyContacts} | self projections {g.SelfContacts} | residual movable penetration {residual}");
            if(garmentSurfaceContact){
                if(!garmentPureSkin&&!garmentBypassBody&&garmentSettings.Body&&garmentRun&&!garmentPoseInterrupted&&g.SurfaceResidual is GarmentSurfaceContacts.Evidence surface)
                    ImGui.TextWrapped($"Surface projections {g.SurfaceProjections} | residual movable face/capsule pairs {surface.MovablePairs} ({surface.MovableDepth*1000:F2} mm) | blocked pairs {surface.BlockedPairs} ({surface.BlockedDepth*1000:F2} mm)");
                else ImGui.TextWrapped("Surface contacts: no active solver result");
            }
            if(!garmentPureSkin&&!garmentBypassBody&&garmentSettings.Body&&garmentRun&&!garmentPoseInterrupted){
                ImGui.TextWrapped($"Anchor relief {(garmentPinRelief&&garmentSkinPins?"ON":"OFF")} | eligible {g.ReliefEligibleCount} | shifted {g.RelievedPins} | max shift {g.MaxPinRelief*1000:F2} mm");
                ImGui.TextWrapped($"Residual pinned overlap {g.ResidualPinnedOverlap} | max {g.MaxPinnedPenetration*1000:F2} mm");
                if(garmentCcd){
                    var ccd=g.Ccd;
                    ImGui.TextWrapped($"CCD | hits {ccd.Hits} | corrected nodes {ccd.Corrected} | unresolved paths {ccd.Unresolved} | initially inside {ccd.InitiallyInside} | history resets {ccd.HistoryResets}");
                    ImGui.TextWrapped($"CCD | total hits/corrected/unresolved {ccd.TotalHits}/{ccd.TotalCorrected}/{ccd.TotalUnresolved} | max shift {ccd.MaxCorrection*1000:F2} mm | residual planes {ccd.Residual} ({ccd.MaxResidual*1000:F2} mm)");
                }
                if(garmentSideRecovery)ImGui.TextWrapped($"Side recovery | new {g.SideContacts.Detected} | corrected pairs {g.SideContacts.Corrected} | pending {g.SideContacts.Pending} | max pair shift {g.SideContacts.MaxPairShift*1000:F2} mm | capsule history resets {g.SideContacts.HistoryResets}");
            }
            ImGui.TextWrapped($"Mesh {current.MeshId} | render vertices {current.Points.Length} | particles {g.P.Length} | pinned {g.PinnedCount} | movable {g.P.Length-g.PinnedCount}");
            ImGui.TextWrapped($"Stretch {g.StretchCount} | Bend {g.BendCount} | protected unanchored islands {g.OrphanComponents}");
            if(garmentPureSkin)ImGui.TextWrapped("Pure LBS: solver displacement/edge ratio and contact residual not applicable");
            else ImGui.TextWrapped($"Max displacement {g.MaxDisplacement*1000:F1} mm | max edge ratio {g.MaxStretchRatio:F3} | solver {garmentMs:F2} ms/frame");
            ImGui.TextWrapped($"Projection mode: body {(garmentPureSkin||garmentBypassBody||!garmentSettings.Body?"OFF":"ON")} | self {(garmentPureSkin||garmentBypassSelf||!garmentSettings.Self?"OFF":"ON")} | posed lengths {(garmentGuide.PosedLengths&&garmentSkinPins&&garmentGuideEnabled?"ON":"OFF")}");
            if(garmentAirEnabled&&!garmentPureSkin&&garmentRun&&!garmentPoseInterrupted){
                var air=g.AirEvidence;
                ImGui.TextWrapped(garmentActorVelocityValid?$"Actor position delta Y {garmentActorVelocity.Y:F3} m/s | speed {garmentActorVelocity.Length():F3} m/s (preview time)":"Actor position velocity: N/A");
                if(garmentAir.FilterInput)ImGui.TextWrapped($"Air input | raw max {g.AirInput.RawMaxSpeed:F2} m/s | filtered max {g.AirInput.FilteredMaxSpeed:F2} m/s | rejected frame jump {g.AirInput.Rejected}");
                ImGui.TextWrapped($"Airflow | solver frame vertical speed {g.FrameVerticalSpeed:F3} m/s | max relative air {air.MaxRelativeAirSpeed:F3} m/s | active faces {air.ActiveFaces}");
                ImGui.TextWrapped($"Air acceleration max {air.MaxAcceleration:F2} m/s² | mean Y {air.MeanVerticalAcceleration:F2} m/s² | capped nodes {air.LimitedNodes} | hem mean Y offset {g.HemMeanVerticalOffset*1000:F1} mm");
            }
            if(garmentAngularBend&&!garmentPureSkin&&garmentRun&&!garmentPoseInterrupted)ImGui.TextWrapped($"Dihedral bend | hinges {g.HingeCount} | invalid final hinges {g.HingeSkipped} | angle error RMS/max {g.HingeRmsError*180/MathF.PI:F1}/{g.HingeMaxError*180/MathF.PI:F1} deg | animation {garmentAngularAnimation:F2}");
            if(garmentShapeEnabled&&!garmentPureSkin&&garmentRun&&!garmentPoseInterrupted){
                ImGui.TextWrapped($"Local shape | area {(garmentShape.AreaEnabled&&garmentShape.AreaStiffness>0?"ON":"OFF")} | faces {g.AreaCount} | below/above {g.AreaBelow}/{g.AreaAbove} | invalid/degenerate {g.AreaInvalid}");
                ImGui.TextWrapped($"Area/bind min/max {g.AreaMinRatio:F3}/{g.AreaMaxRatio:F3} | band {garmentShape.MinAreaRatio:F3}–{garmentShape.MaxAreaRatio:F3} | reinforced hinges {g.ReinforcedHinges}");
            }
            if(garmentAdaptiveEnabled&&!garmentPureSkin&&garmentRun&&!garmentPoseInterrupted){
                var metric=g.MetricEvidence;
                ImGui.TextWrapped($"Adaptive | motion {g.AdaptiveState.Motion:F3} | hem guide multiplier {g.AdaptiveState.HemMultiplier:F3} | rejected motion {g.AdaptiveState.Rejected}");
                ImGui.TextWrapped($"Metric coordination | eligible {metric.Eligible} | target area conflicts before/after {metric.ConflictsBefore}/{metric.ConflictsAfter} | adjusted edges {metric.ChangedEdges}");
            }
            if(!garmentPureSkin&&garmentRun&&!garmentPoseInterrupted)ImGui.TextWrapped($"Hem spread RMS (pelvis plane) | bind {g.HemRestRadius*1000:F1} mm | target {g.HemTargetRadius*1000:F1} mm | solved {g.HemSolvedRadius*1000:F1} mm");
            if(garmentSkinPins&&garmentGuideEnabled&&!garmentPureSkin)ImGui.TextWrapped($"Hem metric mode {(garmentGuide.Regional?(garmentGuide.SeparateHemMetrics?"split":"shared"):"regional off")} | stretch retention {garmentGuide.MetricRetention(1,false):F3} | bend retention {garmentGuide.MetricRetention(1,true):F3} (distance 1)");
            if(garmentSkinPins&&!garmentPureSkin)ImGui.TextWrapped($"Max vs skin target {g.MaxGuideError*1000:F1} mm | max edge vs animated {g.MaxAnimatedEdgeRatio:F3} | animation guide {(garmentGuideEnabled?"on":"off")}");
            if(garmentSkinPins&&!garmentPureSkin)ImGui.TextWrapped($"Free region (distance >=75%): {g.HemCount} particles | RMS offset {g.HemRmsOffset*1000:F1} mm | max {g.HemMaxOffset*1000:F1} mm | RMS world speed {g.HemRmsSpeed:F3} m/s");
            if(garmentGuide.ContactAware&&!garmentPureSkin)ImGui.TextWrapped($"Contact-aware guide: {g.SuppressedNodes} suppressed movable particles | min multiplier {g.MinimumContactWeight:F3}");
            ImGui.TextWrapped(garmentStatus);
            }
            var p=current.Points;var lo=p[0];var hi=lo;foreach(var v in p){lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);}
            var center=(lo+hi)*.5f;float radius=Math.Max(.05f,(hi-lo).Length()*.5f);
            var size=new Vector2(Math.Max(120,ImGui.GetContentRegionAvail().X),360);
            var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();dl.AddRectFilled(top,top+size,0xFF202027);
            var rot=Quaternion.CreateFromYawPitchRoll(garmentYaw,garmentPitch,0);
            float scale=Math.Min(size.X,size.Y)*.36f/radius*garmentZoom;
            var poseView=garmentPoseView&&garmentMotion==2&&garmentSettings.Body&&garmentBoneCollision?(garmentAppliedPose?.Pelvis??garmentAlignment.Frame.Rotation):Quaternion.Identity;
            Vector2 Project(Vector3 v){var q=Vector3.Transform(Vector3.Transform(v-center,poseView),rot);return top+size*.5f+new Vector2(q.X,-q.Y)*scale;}
            var displaySkin=garmentAppliedPose?.Render??garmentSkinRender;
            var skin=(garmentSkinOverlay||garmentPureSkin)&&garmentMotion==2&&garmentSettings.Body&&garmentBoneCollision&&displaySkin.Length==p.Length?displaySkin.Select(Project).ToArray():Array.Empty<Vector2>();
            var orig=p.Select(Project).ToArray();var sim=Enumerable.Range(0,p.Length).Select(i=>Project(g.LocalVertex(i))).ToArray();
            dl.PushClipRect(top,top+size,true);
            if(garmentShowCapsules)foreach(var c in (garmentAppliedPose?.Capsules??garmentLocalCapsules)){
                var a=Project(c.A);var b=Project(c.B);float r=c.Radius*scale;
                dl.AddLine(a,b,0x33EA9E5Fu,Math.Max(1,r*2));
                dl.AddCircle(a,r,0xFFE09C62u,32,1);dl.AddCircle(b,r,0xFFE09C62u,32,1);
                var axis=b-a;if(axis.LengthSquared()>1){var n=Vector2.Normalize(new Vector2(-axis.Y,axis.X))*r;dl.AddLine(a+n,b+n,0xFFE09C62u,1);dl.AddLine(a-n,b-n,0xFFE09C62u,1);}
            }
            DrawBodySurfacePreview(Project);
            int stride=Math.Max(1,(current.Indices.Length/3+5999)/6000);
            for(int f=0;f<current.Indices.Length/3;f+=stride){
                int i=f*3,a=current.Indices[i],b=current.Indices[i+1],c=current.Indices[i+2];
                void Tri(Vector2[] v,uint col){dl.AddLine(v[a],v[b],col,1);dl.AddLine(v[b],v[c],col,1);dl.AddLine(v[c],v[a],col,1);}
                if(garmentRest&&!garmentPureSkin)Tri(orig,0x777F858D);
                if(skin.Length==p.Length)Tri(skin,0xFFD98CDB);
                if(!garmentPureSkin)Tri(sim,current.SelectedFaces[f]?0xFF69D5A4u:0xFF888888u);
            }
            if(garmentShowRegions&&!garmentPureSkin)for(int i=0;i<p.Length;i++){
                float t=g.AnchorDistance[g.VertexToNode[i]];
                if(!g.IsPinned(i))dl.AddCircleFilled(sim[i],2.3f,t>=.75f?0xFF65D6A4u:t>=.35f?0xFFD98CDBu:0xFF70A5F0u);
            }
            if(garmentShowSuppression&&garmentGuide.ContactAware&&!garmentPureSkin)for(int i=0;i<p.Length;i++)
                if(!g.IsPinned(i)&&g.ContactWeightAt(i)<.99f)dl.AddCircleFilled(sim[i],3.4f,0xFF4545EFu);
            if(garmentAnchors&&!garmentPureSkin)for(int i=0;i<p.Length;i++)if(g.IsPinned(i))dl.AddCircleFilled(sim[i],2.3f,0xFF50D5FF);
            dl.PopClipRect();ImGui.Dummy(size);
            ImGui.TextWrapped(T("綠色=解算網格，灰色=原形／保護區，黃色=固定點。藍色=近似碰撞體。實際腿骨模式需角色根節點；紫色=候選蒙皮；尚未驗證遊戲渲染蒙皮一致性，無連續碰撞。關閉視窗停止預覽。","Green=solved mesh, gray=rest/protected, yellow=anchors. Blue=approximate capsules. Live bone mode requires live root motion; purple=candidate skin; render equivalence unverified, no continuous contacts. Closing the window stops preview."));
        }finally{ImGui.PopID();}
    }
}
