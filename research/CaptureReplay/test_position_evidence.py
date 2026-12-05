import unittest
import struct
import hashlib
from position_evidence import position_digest, evaluate, position_span

class PositionTests(unittest.TestCase):
    def test_base_and_binding_offset(self):
        for width,stride in [(12,20),(8,16)]:
            vb=bytes(range(120))
            raw=struct.pack("<3H",2,0,2)
            expected=hashlib.sha256(b"".join(vb[3+(i+1)*stride+2:3+(i+1)*stride+2+width] for i in (2,0,2))).hexdigest().upper()
            r=position_digest(raw,1,3,stride,2,width,len(vb),lambda off,n:vb[off:off+n])
            self.assertEqual(r["sha256"],expected)
            self.assertEqual(r["referenced_vertices"],2)
            c=dict(position_sha256=expected,position_offset=2,position_bytes=width)
            b=dict(offset=3,stride=stride)
            self.assertEqual(evaluate(c,True,raw,1,b,len(vb),lambda o,n:vb[o:o+n])["status"],"exact position bytes")
            self.assertEqual(evaluate(c,True,raw,1,b,len(vb),lambda o,n:bytes(n))["status"],"position bytes differ")
            self.assertEqual(evaluate(c,False,raw,1,b,len(vb),lambda o,n:vb[o:o+n])["status"],"layout mismatch")
    def test_reject_ranges(self):
        raw=struct.pack("<H",2)
        with self.assertRaises(ValueError):position_span(raw,-3,0,20,0,12,120)
        with self.assertRaises(ValueError):position_span(raw,0,0,20,0,12,51)
        with self.assertRaises(ValueError):position_digest(raw,0,0,20,0,12,120,lambda o,n:b"")
        with self.assertRaises(ValueError):position_span(struct.pack("<2H",0,65535),0,0,2048,0,12,1<<30)
if __name__=="__main__":unittest.main()
