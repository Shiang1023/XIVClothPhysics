using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// 0.5.27: cloth-feel switches (advanced) and the short everyday panel.
public sealed partial class Plugin {
    readonly GarmentFeel garmentFeel=new();
    bool garmentSkinFirst=true,garmentAdvanced,bodyUntrap=true,garmentWeightPins=true;

    // Everyday controls. Everything else lives under "advanced settings".
    void DrawSimpleFeel(GarmentXpbd g){
        ImGui.Separator();ImGui.TextUnformatted(T("布料手感","Fabric feel"));
        bool dirty=ImGui.SliderFloat(T("挺度（左軟右硬）","Stiffness (soft - stiff)"),ref garmentSettings.Bend,0,1,"%.2f");
        dirty|=ImGui.SliderFloat(T("重量感","Weight"),ref garmentSettings.Gravity,0,20,"%.1f");
        dirty|=ImGui.SliderFloat(T("擺動阻尼","Swing damping"),ref garmentSettings.Damping,0,12,"%.1f");
        dirty|=ImGui.SliderFloat(T("跟隨動畫程度","Follow animation"),ref garmentGuide.Follow,0,1,"%.2f");
        if(ImGui.Checkbox(T("與實際身體（Bibo+）碰撞","Collide with actual body (Bibo+)"),ref bodyMeshCollision)){ResetPoseSync();dirty=true;}
        if(dirty)MarkProfileDirty();
        garmentSettings.Bend=Math.Clamp(garmentSettings.Bend,0,1);garmentSettings.Gravity=Math.Clamp(garmentSettings.Gravity,0,20);
        garmentSettings.Damping=Math.Clamp(garmentSettings.Damping,0,12);garmentGuide.Follow=Math.Clamp(garmentGuide.Follow,0,1);
        if(bodyMeshCollision)ImGui.TextWrapped(BodyMeshWanted?bodySkinStatus:bodySourceStatus);
        DrawProfileControls();
    }

    void DrawFeelControls(GarmentXpbd g){
        if(!ImGui.CollapsingHeader(T("布料手感修正（0.5.27，可逐項關閉比較）","Fabric feel fixes (0.5.27, toggle to compare)")))return;
        bool changed=false;
        changed|=ImGui.Checkbox(T("5. 倒立／躺下時放開裙擺讓它自然下垂","5. Release the hem to gravity when upside down or lying"),ref garmentFeel.GravityAwareGuide);
        if(garmentFeel.GravityAwareGuide)ImGui.SliderFloat(T("倒立時裙擺保留的動畫跟隨","Hem follow kept when inverted"),ref garmentFeel.InvertedHemFollow,0,1,"%.2f");
        changed|=ImGui.Checkbox(T("6. 遠離腰部的布料不跟著蒙皮縮短（被撐開時仍可伸長）","6. Fabric away from the waist does not shrink with the skin (may still lengthen)"),ref garmentFeel.RestLengthStretch);
        changed|=ImGui.Checkbox(T("7. 壓縮時變軟，讓布起皺","7. Soft under compression so the fabric wrinkles"),ref garmentFeel.CompressionSoft);
        changed|=ImGui.Checkbox(T("8. 挺度滑桿使用有效範圍","8. Stiffness slider uses a useful range"),ref garmentFeel.RemapBend);
        changed|=ImGui.Checkbox(T("9. 限制布料離腰部的最遠距離（防止被拉長）","9. Tether fabric to the waist (no over-stretch)"),ref garmentFeel.Tether);
        if(garmentFeel.Tether)ImGui.SliderFloat(T("容許拉長比例","Allowed stretch"),ref garmentFeel.TetherSlack,1,1.5f,"%.2f");
        changed|=ImGui.Checkbox(T("10. 有實際體表時以皮膚為主：關閉側邊、三角面、固定點推開、CCD，導引也避開皮膚","10. Skin first: disable side, triangle, pin relief and CCD layers; guide also respects the skin"),ref garmentSkinFirst);
        ImGui.Checkbox(T("11. 卡進身體（臀部、大腿）的布料自動拉回","11. Pull cloth trapped inside the body back out"),ref bodyUntrap);
        if(ImGui.Checkbox(T("12. 依裙骨權重決定固定區（取代腰部高度 20%）","12. Choose pinned waist from skirt-bone weights (instead of top 20% height)"),ref garmentWeightPins)&&garmentSource!=null)InitGarment(garmentSource);
        ImGui.TextWrapped(T($"固定區：{(g.PinsFromOverride?"依權重":"依高度")}，{g.PinnedCount}/{g.P.Length} 個節點（角色身上的黃線）",$"Pins: {(g.PinsFromOverride?"weights":"height")}, {g.PinnedCount}/{g.P.Length} nodes (yellow on the actor)"));
        garmentFeel.Sanitize();
        if(changed){RebaseGarmentExperiment();MarkProfileDirty();}
        ImGui.TextWrapped($"Inverted {g.Inverted:F2} | tether clamps {g.TetherClamps} | untrapped {bodySurface?.Untrapped??0} | skin-first {(garmentSkinFirst&&BodyMeshWanted?"on":"off")}");
    }
}
