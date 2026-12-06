import unittest
from c3_summary import summarize

class C3Tests(unittest.TestCase):
    def test_alias_and_reuse(self):
        def c(mesh,sub=-1):
            return dict(lod=0,mesh=mesh,submesh=sub,count=6,index_sha256="A"*64,
                        position_sha256="B"*64,stream=0,stride=20,position_offset=0,position_type=2)
        a,b,skin=c(0),c(0,2),c(1)
        manifest=dict(model="skirt",candidates=[a,b,skin],c3=dict(version=1,source_snapshot_verified=True,
                      target_lod=0,target_mesh=0,mdl_sha256="C"*64))
        def match(candidate,protected=False):
            return dict(candidate=candidate,position_layout_match=True,protected_skin_hint=protected,
                        position_evidence=dict(status="exact position bytes",sha256="B"*64))
        def row(event,ms,vb="VB"):
            return dict(event=event,matches=ms,vertex_buffers=[dict(resource=vb)])
        report=dict(model="skirt",events=[row(1,[match(a),match(b)]),row(2,[match(skin,True)])])
        result=summarize(report,manifest)
        self.assertEqual(result["target_exact_events"],[1])
        self.assertEqual(result["ambiguous_mesh_events"],[])
        self.assertTrue(result["target_buffers"][0]["observed_other_mesh_reuse"])
        self.assertEqual(result["target_buffers"][0]["protected_skin_hint_meshes"],[(0,1)])
        self.assertEqual(result["ownership"],"unverified")
        report["events"][1]["vertex_buffers"][0]["resource"]="OTHER"
        self.assertFalse(summarize(report,manifest)["target_buffers"][0]["observed_other_mesh_reuse"])
        report["events"][0]["matches"].append(match(skin,True))
        self.assertEqual(summarize(report,manifest)["ambiguous_mesh_events"],[1])
        report["events"][0]["matches"][0]["position_evidence"]["sha256"]="D"*64
        with self.assertRaises(ValueError):summarize(report,manifest)

if __name__=="__main__":unittest.main()
