"""Capture-local binding audit; never a live ownership or write-access test."""
MAX_DRAWS = 10000
MAX_RECORDED_USES = 1000

def valid_resource(value):
    return isinstance(value,str) and value not in ("","0","ResourceId::0","ResourceId::Null")

def target_resources(report, summary):
    exact=set(summary["target_exact_events"])-set(summary["ambiguous_mesh_events"])
    result={}
    for row in report["events"]:
        if row["event"] not in exact:
            continue
        for group in summary["target_buffers"]:
            if row["event"] not in group["target_events"]:
                continue
            vb=group["capture_vertex_resource"]
            ib=row.get("index_buffer",{}).get("resource")
            for role,resource in (("vertex",vb),("index",ib)):
                if valid_resource(resource):
                    result.setdefault(resource,{"roles":set(),"target_events":set()})
                    result[resource]["roles"].add(role)
                    result[resource]["target_events"].add(row["event"])
    return result

def audit_bindings(report, summary, draw_ids, inspect_binding):
    """inspect_binding(event) returns (vertex binding list, index binding or None).
    Count all observed draw bindings, even when geometry identity is unknown.
    An index buffer bound on a non-indexed draw is not counted as used.
    """
    targets=target_resources(report,summary)
    ids=list(dict.fromkeys(draw_ids))
    out={"status":"no unambiguous exact target draws" if not targets else "binding audit performed",
         "total_draw_events":len(ids),"inspected_draw_events":0,"inspection_errors":0,
         "error_event_examples":[],"truncated":False,"resources":[],
         "ownership":"unverified","post_skin_equivalence":"unverified",
         "scope":"Capture-local IA bindings only; no proof of actor identity, exclusivity, GPU writes or use outside this frame."}
    if not targets:
        return out
    by_id={}
    for resource,t in sorted(targets.items()):
        item={"resource":resource,"target_roles":sorted(t["roles"]),
              "exact_target_events":sorted(t["target_events"]),"observed_bound_draws":0,
              "other_bound_draws":0,"uses":[],"uses_truncated":False}
        out["resources"].append(item);by_id[resource]=item
    out["truncated"]=len(ids)>MAX_DRAWS
    for event in ids[:MAX_DRAWS]:
        try:
            vbs,ib=inspect_binding(event)
            bound={}
            for slot,vb in enumerate(vbs):
                resource=vb.get("resource")
                if resource in targets:
                    bound.setdefault(resource,[]).append({"role":"vertex","slot":slot,
                        "offset":vb["offset"],"stride":vb["stride"]})
            if ib and ib.get("resource") in targets:
                bound.setdefault(ib["resource"],[]).append({"role":"index",
                    "offset":ib["offset"],"stride":ib["stride"]})
            out["inspected_draw_events"]+=1
            for resource,bindings in bound.items():
                item=by_id[resource]
                target=event in targets[resource]["target_events"]
                item["observed_bound_draws"]+=1
                item["other_bound_draws"]+=int(not target)
                if len(item["uses"])<MAX_RECORDED_USES:
                    item["uses"].append({"event":event,"exact_target_event":target,"bindings":bindings})
                else:
                    item["uses_truncated"]=True
        except Exception:
            out["inspection_errors"]+=1
            if len(out["error_event_examples"])<20:
                out["error_event_examples"].append(event)
    out["complete_within_capture_scope"]=not out["truncated"] and out["inspection_errors"]==0
    for item in out["resources"]:
        item["target_events_reobserved"]=sorted(set(item["exact_target_events"]) & {u["event"] for u in item["uses"]})
    return out
