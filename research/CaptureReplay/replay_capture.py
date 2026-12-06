"""Run inside RenderDoc's Python Shell with an existing, authorized D3D11 capture.
Set MANIFEST / OUTPUT below before running. No live injection, replacement or game writes.
"""
import json
import pathlib
import sys
import traceback
import renderdoc as rd

# Edit these two paths, plus optional event IDs. Keep the script next to match.py.
MANIFEST = pathlib.Path(globals().get("MANIFEST", pathlib.Path.home() / "Documents" / "XIVClothPhysics" / "Research" / "b5-c0201e6119_dwn.json"))
OUTPUT = pathlib.Path(globals().get("OUTPUT", MANIFEST.with_name("b5-replay-report.json")))
# If the script folder is not on sys.path, set this to your repository directory.
SCRIPT_DIR = pathlib.Path(globals().get("SCRIPT_DIR", pathlib.Path.home() / "XIVClothPhysics" / "research" / "CaptureReplay"))
EVENT_IDS = []  # optional explicit draw event IDs; empty = filter by index count
MAX_EVENTS = 200
sys.path.insert(0, str(SCRIPT_DIR))
from match import matches, skin_hint
from position_evidence import evaluate

def walk(actions):
    for a in actions:
        yield a
        yield from walk(a.children)

def binding(b):
    return {"resource": str(b.resourceId), "offset": int(b.byteOffset), "stride": int(b.byteStride), "size": int(b.byteSize)}

def inspect(ctrl, manifest):
    if ctrl.GetAPIProperties().pipelineType != rd.GraphicsAPI.D3D11:
        raise ValueError("D3D11 capture required")
    candidates = manifest["candidates"]
    if manifest.get("schema") != 1 or not 0 < len(candidates) <= 5000:
        raise ValueError("Unsupported manifest")
    shaders = {m["index"]:m["shader"] for m in (manifest.get("render_shaders") or [])}
    counts = {c["count"] for c in candidates}
    lengths = {str(b.resourceId):int(b.length) for b in ctrl.GetBuffers()}
    events = [a for a in walk(ctrl.GetRootActions()) if
              a.flags & rd.ActionFlags.Drawcall and a.flags & rd.ActionFlags.Indexed
              and a.numIndices in counts and (not EVENT_IDS or a.eventId in EVENT_IDS)]
    report = {"schema":1,"model":manifest["model"],"candidate_events":len(events),
              "processed":0,"truncated":len(events)>MAX_EVENTS,"events":[],
              "warning":"Capture-local IDs only; index/layout matches do not establish actor identity, exclusivity or live addresses."}
    pixel = None
    if globals().get("C4_PIXEL") is not None:
        from c4_draws import pixel_counts
        resource, x, y = C4_PIXEL
        try:
            texture = next((t for t in ctrl.GetTextures() if str(t.resourceId) == resource), None)
            if texture is None or type(x) is not int or type(y) is not int or not (0 <= x < texture.width and 0 <= y < texture.height):
                raise ValueError("Unknown texture or coordinates outside mip 0")
            last = max(a.eventId for a in walk(ctrl.GetRootActions()))
            ctrl.SetFrameEvent(last, True)
            history = ctrl.PixelHistory(texture.resourceId, x, y, rd.Subresource(0, 0, 0), rd.CompType.Typeless)
            pixel = pixel_counts(history)
            events.sort(key=lambda action: action.eventId not in pixel)
            report["c4_pixel"] = {"texture": resource, "x": x, "y": y, "history_events": len(pixel)}
        except Exception as exc:
            report["c4_pixel"] = {"error": str(exc)}
    for a in events[:MAX_EVENTS]:
        row = {"event":int(a.eventId),"count":int(a.numIndices),"start":int(a.indexOffset),
               "base_vertex":int(a.baseVertex),"instances":int(a.numInstances)}
        try:
            ctrl.SetFrameEvent(a.eventId, True)
            pipe=ctrl.GetPipelineState()
            ib=pipe.GetIBuffer()
            row["index_buffer"]=binding(ib)
            row["index_buffer"]["resource_length"]=lengths.get(str(ib.resourceId))
            vbs=pipe.GetVBuffers()
            row["vertex_buffers"]=[dict(binding(b),resource_length=lengths.get(str(b.resourceId))) for b in vbs]
            inputs=[]
            for attr in pipe.GetVertexInputs():
                slot=int(attr.vertexBuffer)
                if not str(attr.name).upper().startswith("POSITION") or attr.perInstance or not 0<=slot<len(vbs):
                    continue
                inputs.append({"name":str(attr.name),"slot":slot,"stride":int(vbs[slot].byteStride),
                               "offset":int(attr.byteOffset),"format":"Float" if attr.format.compType==rd.CompType.Float else str(attr.format.compType),
                               "components":int(attr.format.compCount),"component_bytes":int(attr.format.compByteWidth)})
            row["position_inputs"]=inputs
            if ib.resourceId==rd.ResourceId.Null() or ib.byteStride!=2 or not 0<a.numIndices<=900000:
                row["status"]="unsupported index binding"
            else:
                begin=int(ib.byteOffset)+int(a.indexOffset)*2
                size=int(a.numIndices)*2
                limit=lengths.get(str(ib.resourceId))
                if limit is None or begin<0 or begin+size>limit:raise ValueError("index read exceeds known resource length")
                raw=bytes(ctrl.GetBufferData(ib.resourceId,begin,size))
                if len(raw)!=size:raise ValueError("short index buffer read")
                row["matches"]=matches(candidates,int(a.numIndices),raw,inputs)
                for m in row["matches"]:
                    c=m["candidate"]
                    m["protected_skin_hint"]=skin_hint(c,shaders)
                    slot=c["stream"]
                    if not 0<=slot<len(vbs) or vbs[slot].resourceId==rd.ResourceId.Null():
                        m["position_evidence"]={"status":"position slot unbound"}
                        continue
                    vb=vbs[slot]
                    length=lengths.get(str(vb.resourceId))
                    if length is None:
                        m["position_evidence"]={"status":"unknown vertex resource length"}
                        continue
                    m["position_evidence"]=evaluate(c,m["position_layout_match"],raw,int(a.baseVertex),binding(vb),length,
                                                     lambda offset,size:bytes(ctrl.GetBufferData(vb.resourceId,offset,size)))
                row["status"]="index matches" if row["matches"] else "no exact index match"
                if row["matches"]:
                    try:
                        vs=ctrl.GetPostVSData(0,0,rd.MeshDataStage.VSOut)
                        row["post_vs"]={"vertex_resource":str(vs.vertexResourceId),"stride":int(vs.vertexByteStride),
                                        "offset":int(vs.vertexByteOffset),"num_indices":int(vs.numIndices)}
                    except Exception as exc:
                        row["post_vs_error"]=str(exc)
        except Exception as exc:
            row["status"]="inspection error";row["error"]=str(exc)
        report["events"].append(row);report["processed"]+=1
    if manifest.get("c3") and globals().get("C4_AUDIT",False):
        from c3_summary import summarize
        from c4_audit import audit_bindings
        summary=summarize(report,manifest)
        from c4_draws import target_draws
        report["c4_target_draws"] = target_draws(report, manifest, summary, pixel)
        draws={int(a.eventId):a for a in walk(ctrl.GetRootActions()) if a.flags & rd.ActionFlags.Drawcall}
        def inspect_binding(event):
            a=draws[event]
            ctrl.SetFrameEvent(event,True)
            pipe=ctrl.GetPipelineState()
            return [binding(v) for v in pipe.GetVBuffers()],binding(pipe.GetIBuffer()) if a.flags & rd.ActionFlags.Indexed else None
        report["c4_binding_audit"]=audit_bindings(report,summary,draws,inspect_binding)
    return report

def main():
    manifest=json.loads(MANIFEST.read_text(encoding="utf-8-sig"))
    result={}
    def replay(ctrl):
        try:result["report"]=inspect(ctrl,manifest)
        except Exception:result["error"]=traceback.format_exc()
    pyrenderdoc.Replay().BlockInvoke(replay)
    if "error" in result:raise RuntimeError(result["error"])
    if manifest.get("c3"):
        from c3_summary import summarize
        result["report"]["c3_summary"]=summarize(result["report"],manifest)
    OUTPUT.write_text(json.dumps(result["report"],indent=2),encoding="utf-8")
    rows=result["report"]["events"]
    print("B5 processed",len(rows),"events; exact index matches",sum(bool(x.get("matches")) for x in rows))
    print("Report:",OUTPUT)
    if manifest.get("source")=="synthetic_dx11_lab":
        from validate_lab import validate
        print("Lab validation:",validate(result["report"]))
    print("B6 exact position draws:",sum(any(m.get("position_evidence",{}).get("status")=="exact position bytes" for m in row.get("matches",[])) for row in rows))
    if "c4_binding_audit" in result["report"]:
        if "c4_pixel" in result["report"]:
            print("Pixel history:", result["report"]["c4_pixel"])
        for draw in result["report"]["c4_target_draws"]:
            print("C4 exact draw:", draw)
        audit=result["report"]["c4_binding_audit"]
        print("C4:",audit["status"],"| draws inspected",audit["inspected_draw_events"],"/",audit["total_draw_events"],"| errors",audit["inspection_errors"])
        for resource in audit["resources"]:
            print(resource["resource"],"| target roles",resource["target_roles"],"| other bound draws",resource["other_bound_draws"])
    print("No actor ownership or live binding inferred.")
main()
