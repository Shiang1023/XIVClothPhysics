# C4 — capture-local binding audit (offline tooling only)
C3 verified source and exported a 299-vertex, 1269-index cloth target (LOD 0 mesh 0). No game GPU capture is available to this project yet. Do not infer native pointers or ownership from hashes or RefCount.
Existing replay scans indexed draws with candidate counts, compares index bytes, position layout and referenced position bytes. C4 optionally performs a second pass over ALL draw events (including non-indexed draws), capped at 10,000, and records IA vertex/index binding reuse for resources belonging to unambiguous exact target events. Includes other draws without a matching geometry fingerprint, slot, offset, stride and counts; bound vertex buffers are not necessarily consumed. An index buffer is counted only on indexed draws. Reports errors, truncated scans and truncated example lists, and retains ownership/post-skin equivalence as unverified. Capture IDs are capture-local, not native addresses. No new capture, live hook, memory write, or injection. Cannot identify which actor is drawn, infer exclusive ownership, or prove post-VS coordinates match the solver. No plugin rebuild or new settings.
## Use with an existing authorized D3D11 capture only
Open the capture in RenderDoc, then Window > Python Shell. Run:
```python
import runpy
runpy.run_path(r"C:\Users\shiang\XIVClothPhysics\research\CaptureReplay\run_c4_replay.py", init_globals={"pyrenderdoc": pyrenderdoc, "C3_MANIFEST": r"C:\path\C3-....json"})
```
The output is next to the manifest, named C3-...-c4-report.json. An existing report is not overwritten. If no authorized game capture or supported game rendering integration is available, C4 cannot establish game GPU bindings. Do not attempt unapproved capture or bypass restrictions. Synthetic lab tests can calibrate the tooling but cannot establish FF14 integration.
Pure offline tests cover reuse on unmatched draws and non-indexed draws, cross-role reuse, ambiguity, caps and errors. Actual capture replay pending.
