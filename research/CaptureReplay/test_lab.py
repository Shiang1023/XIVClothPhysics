import unittest
import struct
from generate_lab_manifest import create_manifest
from match import matches, skin_hint
from validate_lab import validate

class LabTests(unittest.TestCase):
    def test_layout_and_pair(self):
        manifest=create_manifest()
        self.assertEqual(len(manifest["candidates"]),4)
        for stride,components,width in [(20,3,4),(16,4,2)]:
            rows=[]
            for count,start,base,indices in [(6,0,0,[0,1,2,2,1,3]),(12,6,4,[0,1,2,2,1,3,4,5,6,6,5,7])]:
                raw=struct.pack("<"+"H"*count,*indices)
                ms=matches(manifest["candidates"],count,raw,[dict(stride=stride,offset=0,slot=0,format="Float",components=components,component_bytes=width)])
                self.assertEqual(len(ms),2)
                self.assertEqual(sum(m["position_layout_match"] for m in ms),1)
                for m in ms:m["protected_skin_hint"]=skin_hint(m["candidate"],{1:"skin.shpk"})
                rows.append(dict(count=count,start=start,base_vertex=base,matches=ms,vertex_buffers=[dict(resource="VB",stride=stride)],index_buffer=dict(resource="IB")))
            report=dict(model="dx11-lab",events=rows)
            self.assertTrue(validate(report).startswith("PASS"))
            rows[1]["vertex_buffers"]=[dict(resource="OTHER",stride=stride)]
            self.assertTrue(validate(report).startswith("FAIL"))
if __name__=="__main__":unittest.main()
