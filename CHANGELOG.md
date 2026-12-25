# Changelog

## v1.1.0 — 2026-12-25

- Found the trigger: Collection particle instancing with `use_collection_pick_random=False`
  causes the Cycles CUDA illegal address in the test scene on GTX 1080.
- New add-on operator **Apply particle compatibility fix (keep full samples)**:
  sets `use_collection_pick_random=True` on Collection particle systems and restores the
  original sampling snapshot (312 samples / adaptive on).
- New **Undo particle compatibility fix** operator.
- With the fix: 312 samples, 1920×1080, adaptive sampling, OIDN passed 2/2
  (259.84 s / 264.72 s); multicolour particle ring preserved.
- `gtx_safe_render.py`: add `--particle-compat 1`; `--samples` now sets the target sample
  count directly.
- Installer v1.1 (47 KB): updated success message to point to the particle compatibility
  fix; original `userpref.blend` is still backed up automatically.
- Kept the v1.0 64-sample + adaptive-off safe preset as a fallback.

## v1.0.0 — 2026-12-25

- Initial GTX CUDA Guard add-on: 64-sample safe preset (adaptive sampling off) for the
  Cycles CUDA illegal-address crash.
- One-click Windows installer (installs/enables the add-on through Blender itself, backs up
  preferences) and `gtx_safe_render.py` headless helper.
- 64-sample preset passed 2/2 (104.98 s / 106.44 s).

## Unreleased / limits

- Verified on one scene only (single frame), Blender 5.2.0 LTS, GTX 1080 8 GB, driver 582.78.
- No source-level patch for Cycles; the workaround changes the particle instancing mode.
