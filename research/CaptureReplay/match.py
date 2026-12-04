"""Pure offline matching. Exact index bytes are geometry evidence, not actor ownership."""
import hashlib
import re

def matches(candidates, count, raw, position_inputs):
    if not isinstance(count, int) or not 0 < count <= 900000 or len(raw) != count * 2:
        return []
    digest = hashlib.sha256(raw).hexdigest().upper()
    result = []
    for c in candidates:
        if c["count"] != count or c["index_sha256"].upper() != digest:
            continue
        # Only the formats actually decoded by our MDL reader.
        expected = {2: (3, 4), 3: (4, 4), 14: (4, 2)}.get(c["position_type"])
        layout = any(
            p["stride"] == c["stride"] and p["offset"] == c["position_offset"]
            and p["slot"] == c["stream"] and p["format"] == "Float"
            and (p["components"], p["component_bytes"]) == expected
            for p in position_inputs
        )
        result.append({"candidate": c, "position_layout_match": layout})
    return result

def skin_hint(candidate, shaders):
    material = candidate.get("material_name", "").replace("\\", "/").split("/")[-1].lower()
    shader = shaders.get(candidate.get("material"), "").lower()
    return shader == "skin.shpk" or bool(re.fullmatch(r"mt_c[0-9]{4}b[0-9]{4}(?:_[a-z0-9]+)*\.mtrl", material))
