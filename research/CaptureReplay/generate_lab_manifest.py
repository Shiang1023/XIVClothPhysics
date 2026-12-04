"""Generate the manifest for our own DX11 lab, not an FF14 asset."""
import hashlib
import json
import pathlib
import struct

def create_manifest():
    groups = [(0, 0, (0,1,2,2,1,3), "synthetic_cloth"),
              (1, 6, (0,1,2,2,1,3,4,5,6,6,5,7), "synthetic_skin")]
    candidates=[]
    for lod, stride, kind in [(0,20,2),(1,16,14)]:
        for mesh, start, indices, name in groups:
            raw=struct.pack("<"+"H"*len(indices),*indices)
            candidates.append(dict(lod=lod,mesh=lod*2+mesh,submesh=-1,material=mesh,start=start,
                                   count=len(indices),index_sha256=hashlib.sha256(raw).hexdigest().upper(),
                                   stream=0,stride=stride,position_offset=0,position_type=kind,material_name=name))
    return dict(schema=1,source="synthetic_dx11_lab",model="dx11-lab",candidates=candidates,
                render_shaders=[dict(index=0,shader="synthetic_cloth"),dict(index=1,shader="skin.shpk")])

if __name__=="__main__":
    import sys
    path=pathlib.Path(sys.argv[1]) if len(sys.argv)>1 else pathlib.Path(__file__).with_name("lab-manifest.json")
    path.write_text(json.dumps(create_manifest(),indent=2),encoding="utf-8")
