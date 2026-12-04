"""Run via RenderDoc Python Shell: runpy.run_path(..., init_globals={"pyrenderdoc": pyrenderdoc})."""
import pathlib
import runpy
folder=pathlib.Path(__file__).resolve().parent
runpy.run_path(str(folder/"replay_capture.py"),run_name="__main__",init_globals={
    "pyrenderdoc":pyrenderdoc,"MANIFEST":folder/"lab-manifest.json",
    "OUTPUT":folder/"lab-replay-report.json","SCRIPT_DIR":folder})
