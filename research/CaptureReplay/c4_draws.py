"""Join exact C3 mesh matches to IA byte ranges and optional same-capture pixel history."""

def pixel_counts(modifications):
    counts = {}
    for mod in modifications:
        row = counts.setdefault(int(mod.eventId), {"passed": 0, "failed": 0, "direct_writes": 0})
        if mod.directShaderWrite:
            row["direct_writes"] += 1
        else:
            row["passed" if mod.Passed() else "failed"] += 1
    return counts


def target_draws(report, manifest, summary, pixel=None):
    exact = set(summary["target_exact_events"]) - set(summary["ambiguous_mesh_events"])
    target = manifest["c3"]
    result = []
    for row in report["events"]:
        if row["event"] not in exact:
            continue
        ib = row["index_buffer"]
        begin = ib["offset"] + row["start"] * ib["stride"]
        streams = []
        for match in row["matches"]:
            candidate = match["candidate"]
            evidence = match.get("position_evidence", {})
            if ((candidate["lod"], candidate["mesh"]) != (target["target_lod"], target["target_mesh"])
                    or evidence.get("status") != "exact position bytes" or not match["position_layout_match"]):
                continue
            vb = row["vertex_buffers"][candidate["stream"]]
            span = evidence["read_offset"]
            item = {"resource": vb["resource"], "slot": candidate["stream"], "stride": vb["stride"],
                    "position_byte_envelope": [span, span + evidence["read_length"]],
                    "distinct_vertices": evidence["referenced_vertices"]}
            if item not in streams:
                streams.append(item)
        draw = {"event": row["event"], "instances": row["instances"], "base_vertex": row["base_vertex"],
                "index_resource": ib["resource"], "index_byte_range": [begin, begin + row["count"] * ib["stride"]],
                "position_streams": streams}
        if pixel is not None:
            draw["pixel_history"] = pixel.get(row["event"], {"passed": 0, "failed": 0, "direct_writes": 0})
        result.append(draw)
    return result
