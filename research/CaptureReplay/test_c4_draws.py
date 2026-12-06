import unittest
from types import SimpleNamespace
from c4_draws import pixel_counts, target_draws


class DrawTests(unittest.TestCase):
    def test_pixel_and_geometry_join(self):
        def fragment(passed, direct=False):
            return SimpleNamespace(eventId=17, directShaderWrite=direct, Passed=lambda: passed)
        pixel = pixel_counts([fragment(True), fragment(False), fragment(True, True)])
        match = dict(candidate=dict(lod=0, mesh=2, stream=1), position_layout_match=True,
                     position_evidence=dict(status="exact position bytes", read_offset=80,
                                            read_length=56, referenced_vertices=2))
        row = dict(event=17, instances=2, base_vertex=-1, start=3, count=6,
                   index_buffer=dict(resource="I", offset=8, stride=2),
                   vertex_buffers=[{}, dict(resource="V", stride=20)], matches=[match, match])
        summary = dict(target_exact_events=[17, 23], ambiguous_mesh_events=[23])
        draws = target_draws(dict(events=[row, dict(event=23)]), dict(c3=dict(target_lod=0, target_mesh=2)), summary, pixel)
        self.assertEqual(len(draws), 1)
        self.assertEqual(draws[0]["index_byte_range"], [14, 26])
        self.assertEqual(len(draws[0]["position_streams"]), 1)
        self.assertEqual(draws[0]["position_streams"][0]["position_byte_envelope"], [80, 136])
        self.assertEqual(draws[0]["pixel_history"], dict(passed=1, failed=1, direct_writes=1))
