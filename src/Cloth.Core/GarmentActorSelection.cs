namespace XIVClothPhysics;

// Identity is scoped to the current GPose session; never persist actor addresses.
public readonly record struct GarmentActorKey(int Index,ulong Id,nint Address){
    public bool Valid=>Index>=0&&Address!=0;
}
public static class GarmentActorSelection {
    // Brio ActorTableHelpers GPose range; slot 200 is special and excluded.
    public const int FirstGpose=201,LastGpose=439;
    public static bool IsGposeCandidate(int index)=>index>=FirstGpose&&index<=LastGpose;
    public static bool Matches(GarmentActorKey selected,GarmentActorKey current)=>
        selected.Valid&&current.Valid&&selected==current;
    public static GarmentActorKey? Resolve(bool gpose,GarmentActorKey? local,GarmentActorKey? selected,GarmentActorKey? current){
        if(!gpose)return local is GarmentActorKey l&&l.Valid?l:null;
        if(selected is GarmentActorKey s&&current is GarmentActorKey c&&IsGposeCandidate(s.Index)&&Matches(s,c))return c;
        return null;
    }
}
