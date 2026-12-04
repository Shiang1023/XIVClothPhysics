# V0.5M-A (0.5.0.0) — vanilla mesh preview
Independent branch from v0.4G. No hook, native writeback, render buffer modification, or assets committed. Existing procedural cloth preview remains; writer files excluded. User-selected vanilla equipment slot yields candidate race/model path from a bounded snapshot on Taiwan 13.0.0.16 only; manually enter exact vanilla MDL path if unavailable. No automatic race fallback or Penumbra resource resolution. Lumina IDataManager reads the original packaged MDL, LOD0 main mesh positions and 16-bit triangle indices. Explicit stream stride/offset, float3/float4/half4 position support; unknown formats and invalid ranges rejected. Preview all or single meshes, rotate, rest overlay, wave/lift/expand up to 0.3m, visual triangle sampling at large sizes. No skinning, material/IMC/shape visibility, normals or cloth simulation on real mesh yet. May include body/skin geometry. Geometry remains local and is never written back.
## Acceptance
1. Build with scripts/Build.ps1 using actual Taiwan API13 SDK, load dev plugin only; /xivcloth.
2. Disable clothing replacement for test; equip original skirt/coat. Choose Top or Legs; Read equipment path then Load vanilla mesh. If path absent, enter exact original equipment MDL from TexTools; no silent fallback.
3. Report path, mesh/vertex/triangle counts and screenshot; compare front/side with TexTools rest pose, not animated game.
4. All meshes / single mesh, wave and lift, rest overlay, clear. Game character itself must remain unchanged. Existing bone preview still optional read-only.
5. Next milestone: confirm geometry decoding on actual client, then design bounded render-facing proof; do not assume static file data is runtime vertex buffer.
CI covers pure managed core, not Taiwan plugin compilation or live game. Public repo.json remains unchanged.

## V0.5M-A2 (0.5.1.0)
User runtime confirmed A loads and reads e6119 / c1401 legs, but exact MDL lookup returned null. Candidate scan checks existence of same equipment/slot across playable race codes when the requested path is absent. Exact path remains preferred. Existing alternatives must be explicitly selected; neither ordering nor existence proves EQDP resolution. Requested and loaded path shown separately. No native resource or game writes. Local A2 build/runtime pending.
