import unittest
import hashlib
from match import matches, skin_hint

class EvidenceTests(unittest.TestCase):
    def test_exact_and_layout(self):
        raw=b"\x00\x00\x01\x00\x02\x00"
        c=dict(count=3,index_sha256=hashlib.sha256(raw).hexdigest(),stride=20,stream=0,position_offset=0,position_type=2,material=1,material_name="mt_c0201b0001_a.mtrl")
        p=dict(stride=20,slot=0,offset=0,format="Float",components=3,component_bytes=4)
        self.assertEqual(len(matches([c,c],3,raw,[p])),2)
        self.assertTrue(matches([c],3,raw,[p])[0]["position_layout_match"])
        self.assertFalse(matches([c],3,raw,[dict(p,stride=16)])[0]["position_layout_match"])
        self.assertEqual(matches([c],3,raw[::-1],[p]),[])
        self.assertEqual(matches([c],3,raw[:4],[p]),[])
        self.assertTrue(skin_hint(c,{}))
        self.assertTrue(skin_hint(dict(c,material_name="unknown"),{1:"skin.shpk"}))
        self.assertFalse(skin_hint(dict(c,material_name="mt_e6119_dwn_a.mtrl"),{1:"character.shpk"}))
if __name__=="__main__":
    unittest.main()
