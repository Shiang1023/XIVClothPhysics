import unittest
from unittest.mock import patch
from c4_audit import audit_bindings

def vb(resource,offset=0,stride=20):
    return dict(resource=resource,offset=offset,stride=stride)

class AuditTests(unittest.TestCase):
    def setUp(self):
        self.report={"events":[{"event":1,"index_buffer":vb("I",0,2)}]}
        self.summary={"target_exact_events":[1],"ambiguous_mesh_events":[],
                      "target_buffers":[{"capture_vertex_resource":"V","target_events":[1]}]}
    def test_other_draws_and_index_roles(self):
        draws={1:([vb("V")],vb("I",0,2)),2:([vb("Other"),vb("V",80)],None),
               3:([vb("I")],None),4:([vb("Other")],vb("I",18,2)),5:([],None)}
        a=audit_bindings(self.report,self.summary,draws,draws.__getitem__)
        self.assertTrue(a["complete_within_capture_scope"])
        r={x["resource"]:x for x in a["resources"]}
        self.assertEqual(r["V"]["other_bound_draws"],1)
        self.assertEqual(r["V"]["uses"][1]["bindings"][0],dict(role="vertex",slot=1,offset=80,stride=20))
        self.assertEqual(r["I"]["other_bound_draws"],2)
        self.assertEqual(r["I"]["target_events_reobserved"],[1])
        self.assertEqual(a["ownership"],"unverified")
    def test_no_target_or_ambiguous(self):
        self.summary["ambiguous_mesh_events"]=[1]
        a=audit_bindings(self.report,self.summary,[1],lambda _:self.fail("should skip"))
        self.assertEqual(a["resources"],[])
    def test_truncation_and_errors(self):
        with patch("c4_audit.MAX_DRAWS",2):
            a=audit_bindings(self.report,self.summary,[1,2,3],lambda i:([vb("V")],None) if i==1 else (_ for _ in ()).throw(ValueError()))
        self.assertTrue(a["truncated"])
        self.assertEqual(a["inspection_errors"],1)
        self.assertFalse(a["complete_within_capture_scope"])
    def test_use_limit(self):
        with patch("c4_audit.MAX_RECORDED_USES",1):
            a=audit_bindings(self.report,self.summary,[1,2],lambda _:([vb("V")],None))
        v=next(x for x in a["resources"] if x["resource"]=="V")
        self.assertTrue(v["uses_truncated"])
        self.assertEqual(v["observed_bound_draws"],2)
        self.assertEqual(v["other_bound_draws"],1)

if __name__=="__main__":unittest.main()
