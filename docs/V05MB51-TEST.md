# V0.5M-B5.1 — standalone capture/replay calibration
B5 user exported e6119 JSON successfully; the manifest has 18 candidates across 3 LODs. No actual FF14 capture yet. Do not add game assets to repository. B5.1 keeps plugin version 0.5.5.0 unchanged and extends only the standalone DX11 lab. Existing WARP/hardware deformation tests remain. Capture window draws the same synthetic cloth and skin using a shared VB/IB, separate DrawIndexed(6,0,0) and DrawIndexed(12,6,4), then copies offscreen color target to a swapchain and presents. Float3 and Half4 modes. No game process access.
## User test
1. Download new dx11-lab-output CI artifact, extract; locate Release/dx11-lab.exe and replay/ folder.
2. Optionally run executable with --capture-lab float3 to check window. Esc closes it. To capture, use RenderDoc official Windows x64 build, Launch Application, executable path to OUR dx11-lab.exe, command line --capture-lab float3; launch, F12 in the window, open captured frame. Only target our lab, not FF14. Capture GUI functionality is not tested by headless CI.
3. In RenderDoc Window > Python Shell, execute (replace path to extracted replay directory):
```python
import runpy
runpy.run_path(r"C:\path\replay\run_lab_replay.py", init_globals={"pyrenderdoc": pyrenderdoc})
```
4. Output replay/lab-replay-report.json; expected PASS exact index bytes, position format, draw ranges, base vertex and shared VB/IB. Synthetic manifest generated from known indices, two layouts have identical index hashes; layout resolves ambiguity. The manifest shader names are synthetic labels only. Repeat --capture-lab half4 if desired. Send report, not actual game capture. No need to rebuild plugin or install CMake.
5. If replay fails, send Python Shell output. Do not infer live addresses or game compatibility. No actual RenderDoc replay executed in CI; Python unit tests use simulated capture rows. Subsequent game research requires permitted test environment and independent actual draw evidence.
References: RenderDoc official quick start https://github.com/baldurk/renderdoc/blob/v1.x/docs/getting_started/quick_start.rst.
