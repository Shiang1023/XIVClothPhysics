"""Bounded read-only replay evidence; no native or live process addresses."""
import hashlib
import struct

MAX_SPAN=16*1024*1024
MAX_INDICES=900000

def draw_indices(raw, base_vertex):
    if not raw or len(raw)%2 or len(raw)//2>MAX_INDICES:
        raise ValueError("invalid 16-bit index bytes")
    if not -(1<<31)<=base_vertex<(1<<31):
        raise ValueError("base vertex out of range")
    indices=[i[0]+base_vertex for i in struct.iter_unpack("<H",raw)]
    if min(indices)<0:
        raise ValueError("negative effective vertex index")
    return indices

def position_span(raw,base_vertex,binding_offset,stride,attribute_offset,width,resource_length):
    ids=draw_indices(raw,base_vertex)
    if not 0<width<=16 or not width<=stride<=2048 or not 0<=attribute_offset<=stride-width or binding_offset<0:
        raise ValueError("invalid vertex layout")
    lo,hi=min(ids),max(ids)
    begin=binding_offset+lo*stride+attribute_offset
    end=binding_offset+hi*stride+attribute_offset+width
    if end>resource_length or end-begin>MAX_SPAN:
        raise ValueError("vertex read exceeds buffer or cap")
    return ids,lo,begin,end-begin

def position_digest(raw,base_vertex,binding_offset,stride,attribute_offset,width,resource_length,reader):
    ids,lo,begin,length=position_span(raw,base_vertex,binding_offset,stride,attribute_offset,width,resource_length)
    data=reader(begin,length)
    if len(data)!=length:raise ValueError("short vertex buffer read")
    digest=hashlib.sha256()
    for index in ids:
        pos=(index-lo)*stride
        digest.update(data[pos:pos+width])
    return dict(sha256=digest.hexdigest().upper(),min_vertex=lo,max_vertex=max(ids),
                referenced_vertices=len(set(ids)),read_offset=begin,read_length=length)

def evaluate(candidate,layout_match,raw,base_vertex,binding,resource_length,reader):
    expected=candidate.get("position_sha256","")
    if not expected:return {"status":"no file-side position fingerprint"}
    if not layout_match:return {"status":"layout mismatch"}
    if not isinstance(expected,str) or len(expected)!=64 or any(c not in "0123456789abcdefABCDEF" for c in expected):
        return {"status":"invalid expected fingerprint"}
    try:
        result=position_digest(raw,base_vertex,binding["offset"],binding["stride"],
                               candidate["position_offset"],candidate["position_bytes"],resource_length,reader)
        result["status"]="exact position bytes" if result["sha256"]==expected.upper() else "position bytes differ"
        result["expected_sha256"]=expected.upper()
        return result
    except (ValueError,KeyError,TypeError,OverflowError) as exc:
        return {"status":"position evidence unavailable","reason":str(exc)}
