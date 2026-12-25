# Technical notes — what was tested and why

Tested environment: Windows, NVIDIA GeForce GTX 1080 8 GB (Pascal, compute capability 6.1),
driver 582.78, Blender 5.2.0 LTS (CUDA backend), 1920×1080, 312 samples, adaptive sampling
on, OIDN denoise, Cycles Texture Cache on.

## Failure signature

Cycles:

```
Illegal address in CUDA queue copy_from_device
(integrator_shade_surface integrator_sorted_paths_array prefix_sum)
```

also seen at:

```
... (integrator_shade_light_nee integrator_queued_shadow_paths_array)
... (integrator_shade_surface integrator_sorted_paths_array integrator_compact_shadow_states prefix_sum)
```

Windows System log (provider nvlddmkm):

```
id=13 Graphics SM Warp Exception on (GPC 0, TPC 3): Out Of Range Address
id=13 Graphics Exception: ESR ...
id=153 Error occurred on GPUID: 100
```

After a crash, rendering again in the same Blender process fails within a fraction of a
second:

```
Illegal address in cuStreamCreate(cuda_stream_, CU_STREAM_NON_BLOCKING)
(...\intern\cycles\device\cuda\queue.cpp:21)
```

That is CUDA's sticky error: the context is poisoned and must be discarded. Restart Blender.

## Things that did NOT prevent the crash (all with the original particle settings)

- CUDA vs OptiX
- Blender 5.1.2, 5.2.0 LTS, 5.2.6 LTS
- Texture Cache on/off
- Adaptive sampling on/off (fixed 128 samples still crashed)
- Light Tree on/off
- Clearing Light Linking receiver collection
- tile size 512 (312 samples crashed after 1:07)
- 96 samples fixed, adaptive off: passed once (2:30), crashed once (1:03)
- 128 samples: crashed (1:32)
- VRAM was not exhausted: during a monitored crashed run total GPU usage stayed around 5.3 GB
  of 8 GB. The `System is out of GPU and shared host memory` lines only appeared after the
  illegal address and CUDA context corruption.

## The isolation that found the trigger

Scene facts: 829 objects; one particle system on object `环体`: 40,000 particles,
`type=EMITTER`, `render_type='COLLECTION'`, `instance_collection='pt2'`,
`use_whole_collection=False`, `use_collection_pick_random=False`. The collection `pt2`
contains three 80-polygon emissive icospheres (red, yellow, blue emission, strength 30).

| Experiment | Outcome | Time |
|---|---|---|
| original 312 + adaptive | crash (many runs) | 0:24–2:58 |
| hide particle system with `hide_render=True`, other settings unchanged, 312 + adaptive | PASS | 179.85 s |
| change `render_type` to `OBJECT`, `instance_object=棱角球`, still 40,000 particles, 312 + adaptive | PASS but particle ring became monochrome red | 255.28 s |
| only `use_collection_pick_random=True` (still COLLECTION / 40,000 particles / same 3 materials), 312 + adaptive | **PASS 2/2, multicolour ring preserved** | **259.84 s / 264.72 s** |

Interpretation: the crash sits in the Cycles GPU particle-instancing data path used when a
Collection particle system picks objects **without** `Pick Random`. Switching the flag
changes which path handles the particle instances; the illegal address disappears. This
points to an out-of-bounds instance/primitive access on that path, but the exact C++ line
has not been proved with compute-sanitizer.

## CPU speed baseline

Measured: 25% resolution, 8 samples on CPU took 4.78 s; the same on GPU took 2.99 s.

Linear estimate of CPU at 1920×1080, 312 samples:
4.78 s × 16 (pixels) × 39 (samples) ≈ 2,983 s ≈ 50 minutes.

GPU with the compatibility fix measured 259.84 s / 264.72 s ≈ 4.4 minutes → ~11× faster
than the CPU estimate. This is an extrapolation from the small CPU benchmark, not a full
CPU render measurement.

## What the add-on changes

`gtx_cuda_guard.py` v1.1 operators (Render Properties > GTX CUDA Guard):

- **Apply particle compatibility fix (keep full samples)** — sets
  `use_collection_pick_random=True` on all `render_type='COLLECTION'` particle systems
  that have it off; snapshots the old values; restores the sampling snapshot
  (`gtx_cuda_guard_snapshot_v1`) saved by the earlier safe preset (312 / adaptive).
- **Undo particle compatibility fix** — restores the previous `Pick Random` values.
- **Apply GTX safe sampling preset** — fallback: cap samples at 64 and turn adaptive sampling
  off; saves the previous sampling values for Restore.
- **Restore previous sampling settings** — restores the safe-preset snapshot.

The add-on never saves your `.blend` automatically.

## Upstream references investigated

These were checked but did not match the single-GPU GTX 1080 failure:

- Blender #164190 / PR #164294 (fixed in 5.2.3): "CUDA Error with distributed memory and
  texture cache" — specific to multi-GPU distributed memory; not applicable here.
- #150884: CUDA 13 `nvcc fatal: Unsupported gpu architecture 'sm_61'` — a build-time error on
  Linux; not this runtime illegal address.
- #108315, #115862 and the Cycles Light Tree illegal-address fixes — historical bugs fixed
  before 5.1.2; disabling Light Tree / clearing light linking did not help here.
- Recent `shade_light_nee` illegal-address reports on Blackwell / Blender 5.3 — different
  hardware/version and not the trigger found here.

This project is an independent scene-level workaround, not an upstream patch and not
affiliated with the Blender Foundation or NVIDIA.
