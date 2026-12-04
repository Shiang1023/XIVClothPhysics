using System.Text.RegularExpressions;
namespace XIVClothPhysics;

// Candidate enumeration only; not the client's EQDP/actual resource resolver.
public static class EquipmentMeshCandidates {
    public static string[] Enumerate(string path){
        var m=Regex.Match(path,@"^chara/equipment/e([0-9]{4})/model/c([0-9]{4})e([0-9]{4})_(met|top|glv|dwn|sho)\.mdl$");
        if(!m.Success||m.Groups[1].Value!=m.Groups[3].Value)throw new ArgumentException("Invalid equipment path or mismatched equipment IDs");
        int race=int.Parse(m.Groups[2].Value);
        // Exact first, then common same-sex base models, other playable models, opposite sex.
        // This is presentation order, not a claim of the game's fallback order.
        bool female=(race/100)%2==0;
        var codes=new[]{race,female?201:101,female?401:301}
            .Concat(Enumerable.Range(1,18).Select(i=>i*100+1).Where(c=>((c/100)%2==0)==female))
            .Concat(new[]{female?101:201})
            .Concat(Enumerable.Range(1,18).Select(i=>i*100+1)).Distinct();
        string id=m.Groups[1].Value,suffix=m.Groups[4].Value;
        return codes.Select(c=>$"chara/equipment/e{id}/model/c{c:D4}e{id}_{suffix}.mdl").ToArray();
    }
}
