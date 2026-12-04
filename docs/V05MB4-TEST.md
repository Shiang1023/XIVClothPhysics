# V0.5M-B4 — isolated DX11 render lab
B3 runtime confirmed e6208 top shader material 0/1 character.shpk, 2 skin.shpk (Bibo+ redirected resource), three LODs, float3 position stride 20 in LOD0 and half4 stride 16 in lower LODs. B3 CI passed. These observations are not runtime vertex bindings.
B4 deliberately changes no Dalamud plugin binary/version (still 0.5.4.0). Standalone C++17 Windows SDK project: synthetic cloth and legs in a common VB, separate indexed draws, immutable shared original, actor-private default VB, 0.10 nominal coordinate lift of two hem vertices, protected byte checks, actual DX11 staging buffer readback, exact index and original checks, actual offscreen rasterization, skin pixel coverage checks, second-instance isolation, restoration byte/image equality. Both float3 stride20 and half4 stride16. No actual FF14 assets, injection, hooks, process access or game modifications. No skinning or XPBD yet. WARP is a software DX11 implementation; hardware test optional.
## Run
Windows 11 with Visual Studio 2022 C++ desktop workload/Windows SDK and CMake:
```powershell
cmake -S research/Dx11Lab -B build/dx11-lab -A x64
cmake --build build/dx11-lab --config Release
ctest --test-dir build/dx11-lab -C Release --output-on-failure -V
./build/dx11-lab/Release/dx11-lab.exe --out build/dx11-lab/hardware
```
CI executes WARP; downloadable artifact includes exe and PPM before/deformed/restored. PPM can be opened by GIMP, IrfanView, or converted locally with FFmpeg. No game needs to be running. Hardware path falls back to WARP if hardware device creation fails; read driver output.
## Gate after B4
Actual FF14 IA bindings/ownership/LOD/skin stage still unknown. Isolated proof does not establish game integration. Next research can compare actual capture data from an authorized test environment with B3 fingerprints; graphics capture tools may conflict with game rules or stability. Do not assume a resource is private from RefCount alone, or write to a live shared vertex buffer. Prefer actor-local private buffers and exact identity/lifecycle guards before any integration. No automatic GPU interception added.
