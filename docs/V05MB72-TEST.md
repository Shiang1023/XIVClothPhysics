# B7.2 (0.5.8.0) manual triangle selection
B7.1 demonstrated that connected components are not garment semantics: skirt, shorts and accessories can be one connected island. B7.2 replaces island selection with manual triangle-face painting, across supported meshes and LODs of the selected vanilla equipment MDL.
## Workflow
1. Select equipment slot; inspect actual render resource; preview its named vanilla MDL.
2. Select LOD and Mesh. Material classification is a hint. Body and rigid material suggestions are locked; equipment candidates can be painted; unknown materials require explicit acknowledgement.
3. Click visible triangles to add faces. Switch to erase to remove. Grow one ring adds only edge-adjacent faces whose normals meet the angle threshold. Review after every ring.
4. Shared vertices used by any unselected face are held fixed. This protects shorts/socks/skin boundaries, but can reduce movable vertices. If all selected vertices are shared, export is refused.
5. Repeat separately for every LOD. LODs with no supported meshes remain unchanged.
6. Confirm only target cloth is selected; export PMP. Import only in local Penumbra collection, then disable/redraw to restore.
## Limitations
- Screen-space picking is approximate; rotate the view and inspect front/back before selecting. Backfaces may overlap in a 2D projection.
- Large meshes may be sampled for drawing, but hit-testing checks the full triangle list.
- One PMP changes one equipment MDL path. If socks are a separate slot/model they remain untouched; test/export that slot separately only if desired.
- Boundary vertices are locked, not duplicated. If garment surfaces share vertices across a broad area, the selection may have too few interior vertices and export will be refused. Next step would require topology splitting or a more precise authored vertex mask.
- This remains a static file test. No live GPU write, cloth simulation, collision, animation, or normals/tangents recomputation. Verify in the game and disable the mod to restore.
- Plugin build and client behavior must be validated on the exact Taiwan API13 installation. Third-party mods/plugins may violate game rules; use only where permitted.
