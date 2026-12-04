"""Validate our synthetic lab capture only. Never infer live-game ownership."""
def validate(report):
    if report.get("model")!="dx11-lab":
        raise ValueError("not a synthetic lab report")
    rows=report.get("events",[])
    def selected(count,start,base,skin):
        return [(r,m) for r in rows if r.get("count")==count and r.get("start")==start and r.get("base_vertex")==base
                for m in r.get("matches",[]) if m.get("position_layout_match") and m.get("protected_skin_hint")==skin]
    for a,ma in selected(6,0,0,False):
        for b,mb in selected(12,6,4,True):
            if ma["candidate"]["lod"]!=mb["candidate"]["lod"]:continue
            slot=ma["candidate"]["stream"]
            try:
                av=a["vertex_buffers"][slot];bv=b["vertex_buffers"][slot]
                if av==bv and a["index_buffer"]==b["index_buffer"] and av["resource"] and a["index_buffer"]["resource"]:
                    return "PASS exact index bytes, position format, draw ranges, base vertex and shared VB/IB (synthetic frame)"
            except (KeyError,IndexError,TypeError):continue
    return "FAIL: expected cloth/body draw pair not verified; inspect report"
