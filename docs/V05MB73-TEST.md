# B7.3 (0.5.9.0) local model preview
New source mode: explicitly selected local PMP or raw MDL. Root default_mod.json and group_*.json Files mappings to equipment MDL are listed; no automatic option resolution, file swaps or manipulations. No-replacement choices use vanilla preview. ZIP reads are bounded, never extracted by member path. The selected MDL is preflight-checked, copied into a unique temporary file for the installed Lumina GameData.GetFileFromDisk loader, and deleted afterwards. No third-party model bytes committed or uploaded.
Whole-mesh button only selects the current equipment-material candidate; skin and unknown materials are not auto-selected. Existing manual selection works. Review mesh material and topology. Per-vertex UBYTE4N weights and UBYTE4 bone indices are decoded and summarized against the Lumina mesh palette when supported; other formats report unavailable.
Local source is read-only preview: static PMP export is deliberately disabled for local imports, since the actual active Penumbra option/geometry is not verified. Vanilla export unchanged. GPU capture manifests use source local_mdl and omit runtime shader attribution for imported sources. No live GPU write or simulation.
## Local test
1. Disable earlier generated B7/B7.2 test mods. Build using Taiwan API13 SDK and load dev DLL, /xivcloth.
2. Paste full local PMP path in B7.3 local PMP / MDL import -> Scan PMP options. Select Bottom Options / Original Skirt (No Underwear) -> Load this model. Only the explicit model replacement is loaded; no option or game change. Original Skirt with no file replacement isn't listed.
3. Expected from user's archive read-only analysis: LOD0, Mesh0 299 vertices / 423 tris, equipment material; two other meshes body materials. Select Mesh0 in B7.3 panel, Select entire current mesh. Verify 423 selected faces; actual referenced vertex count may be lower than 299. Keep body meshes unselected. Screenshot UI and weight evidence (show submesh/bone palette). No need to export or enable test PMP.
4. Raw MDL supported by entering local path and target game path. Select no assets from untrusted archives.
The standalone CI tests archive discovery and weights with synthetic bytes; actual Lumina import requires local API13 SDK and runtime test. Full actor/GPU binding and XPBD integration remain open.

## B7.3a (0.5.9.1)
Accept optional UTF-8 BOM in default and group JSON files. Regression test covers BOM and plain JSON in one synthetic archive. No change to model export restrictions.

## B7.3b (0.5.9.2)
User's v6 skirt has a 72-byte variable palette section; legacy Lumina assumes 396 bytes. Reproduced the exact negative count from the old offset. New preview-only MdlFile subclass uses original bytes and Lumina header/geometry metadata readers, with bounded v5/v6 palette parsing. Relative offsets use four-byte units. Tail shape/neck/bounds data is not parsed; local export remains disabled. Synthetic CI fixtures only; user's archive inspected independently, not committed. Local API13 compile and UI import must still be tested. Format reference: https://github.com/TexTools/xivModdingFramework/blob/master/xivModdingFramework/Models/FileTypes/Mdl.cs
