"""Open an existing authorized capture, then run this from its Python Shell.
Pass explicit C3 manifest path as C3_MANIFEST. No capture/injection is initiated.
"""
import pathlib
import runpy
import json
folder=pathlib.Path(__file__).resolve().parent
if "C3_MANIFEST" not in globals():
    raise ValueError("Set C3_MANIFEST to the exact exported JSON file")
manifest=pathlib.Path(C3_MANIFEST)
data=json.loads(manifest.read_text(encoding="utf-8-sig"))
if data.get("c3",{}).get("source_snapshot_verified") is not True:
    raise ValueError("Verified C3 manifest required")
pixel=globals().get("C4_PIXEL")
output=manifest.with_name(manifest.stem+("-c4-pixel-report.json" if pixel is not None else "-c4-report.json"))
if output.exists():
    raise FileExistsError("Move the existing report before rerunning: "+str(output))
runpy.run_path(str(folder/"replay_capture.py"),run_name="__main__",init_globals={
    "pyrenderdoc":pyrenderdoc,"MANIFEST":manifest,"OUTPUT":output,"SCRIPT_DIR":folder,"C4_AUDIT":True,"C4_PIXEL":pixel})
