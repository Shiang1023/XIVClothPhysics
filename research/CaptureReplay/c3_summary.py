"""Summarize capture-local buffer reuse for a verified source manifest.
Only exact index/layout/position matches count as geometry evidence.
Never asserts actor identity, exclusivity, or equivalence of post-VS coordinates.
"""
import json
import pathlib
import sys

def summarize(report, manifest):
    target = manifest["c3"]
    if target.get("version") != 1 or target.get("source_snapshot_verified") is not True:
        raise ValueError("C3 source snapshot required")
    if report.get("model") != manifest.get("model"):
        raise ValueError("model mismatch")
    candidates = manifest["candidates"]
    # Ensure report matches refer to the exact exported candidate, not another file.
    def key(c):
        return tuple(c.get(k) for k in ("lod","mesh","submesh","count","index_sha256",
            "position_sha256","stream","stride","position_offset","position_type"))
    allowed = {key(c) for c in candidates}
    groups = {}
    target_events = set()
    ambiguous = set()
    for row in report.get("events", []):
        if row.get("status") == "inspection error":
            continue
        hits = []
        for m in row.get("matches", []):
            c = m["candidate"]
            if key(c) not in allowed:
                raise ValueError("report candidate does not belong to manifest")
            if not m.get("position_layout_match") or m.get("position_evidence",{}).get("status") != "exact position bytes":
                continue
            if m["position_evidence"].get("sha256","").upper() != c["position_sha256"].upper():
                raise ValueError("position digest mismatch")
            slot = c["stream"]
            vbs = row.get("vertex_buffers",[])
            if not 0 <= slot < len(vbs):
                continue
            vb = vbs[slot].get("resource")
            if not vb or vb in ("ResourceId::0","0"):
                continue
            mesh = (c["lod"],c["mesh"])
            hits.append((vb,mesh,bool(m.get("protected_skin_hint"))))
        # Whole mesh and identical submesh aliases collapse to one mesh.
        meshes = {h[1] for h in hits}
        is_target = (target["target_lod"],target["target_mesh"]) in meshes
        if is_target:
            target_events.add(row["event"])
            if len(meshes)>1:
                ambiguous.add(row["event"])
        for vb,mesh,skin in hits:
            g=groups.setdefault(vb,{"events":set(),"meshes":set(),"skin":set(),"target":set()})
            g["events"].add(row["event"])
            g["meshes"].add(mesh)
            if skin:g["skin"].add(mesh)
            if mesh==(target["target_lod"],target["target_mesh"]):g["target"].add(row["event"])
    out=[]
    for vb,g in groups.items():
        if not g["target"]:continue
        other=sorted(g["meshes"]-{(target["target_lod"],target["target_mesh"])})
        out.append({"capture_vertex_resource":vb,"target_events":sorted(g["target"]),
                    "matched_events":sorted(g["events"]),"other_matched_meshes":other,
                    "protected_skin_hint_meshes":sorted(g["skin"]),
                    "observed_other_mesh_reuse":bool(other)})
    return {"schema":1,"model":manifest["model"],"mdl_sha256":target["mdl_sha256"],
            "target_exact_events":sorted(target_events),"ambiguous_mesh_events":sorted(ambiguous),
            "target_buffers":out,"capture_truncated":bool(report.get("truncated")),
            "ownership":"unverified","post_skin_equivalence":"unverified",
            "scope":"Only processed index-count candidates in this capture; absence of reuse is not exclusivity."}

if __name__=="__main__":
    if len(sys.argv)!=4:
        raise SystemExit("usage: c3_summary.py MANIFEST REPLAY_REPORT OUTPUT")
    manifest=json.loads(pathlib.Path(sys.argv[1]).read_text(encoding="utf-8-sig"))
    report=json.loads(pathlib.Path(sys.argv[2]).read_text(encoding="utf-8-sig"))
    result=summarize(report,manifest)
    pathlib.Path(sys.argv[3]).write_text(json.dumps(result,indent=2),encoding="utf-8")
    print("C3 exact target events:",len(result["target_exact_events"]))
    print("C3 candidate buffers:",len(result["target_buffers"]))
    print("Ownership and post-skin equivalence: unverified")
