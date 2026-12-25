# SPDX-License-Identifier: GPL-3.0-or-later
"""gtx_safe_render.py - headless Cycles GPU render using the tested GTX safe preset.

Run with the same Blender that opened the scene, for example:

    "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b "scene.blend" ^
        -P "gtx_safe_render.py" -- ^
        --out "out.png" --samples 312 --adaptive 1 --particle-compat 1

What it changes IN MEMORY ONLY (the .blend is never saved):
  * Cycles device = GPU, CUDA device enabled (or --backend OPTIX)
  * samples capped at --samples (default 64; the value tested on the GTX 1080)
  * adaptive sampling disabled (--adaptive 1 to keep it)
  * optional --texcache 0 / --lighttree 0 / --pct 50 for further experiments

Exit status is non-zero if Cycles fails with an illegal-address error (Blender raises
after the CUDA context is poisoned).  If that happens with the default 64-sample preset,
try a lower --samples, --pct 50, or render on CPU.
"""

import argparse
import os
import sys
import time

import bpy


def _parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser(description="Cycles GTX safe render (in-memory settings only)")
    p.add_argument("--out", required=True, help="output image path (PNG/EXR chosen by Blender from extension)")
    p.add_argument("--samples", type=int, default=64,
                   help="samples to render: 64 = fallback preset; 312 --adaptive 1 --particle-compat 1 = v1.1 fix")
    p.add_argument("--adaptive", type=int, default=0, help="1 to keep adaptive sampling; default 0")
    p.add_argument("--pct", type=int, default=100, help="resolution percentage; default 100")
    p.add_argument("--tile-size", type=int, default=0, help="0 = leave the scene value; e.g. 512")
    p.add_argument("--texcache", type=int, default=1, help="1 leave as-is, 0 disable render texture cache")
    p.add_argument("--lighttree", type=int, default=1, help="1 leave as-is, 0 disable Cycles light tree")
    p.add_argument("--particle-compat", type=int, default=0,
                   help="1 = set use_collection_pick_random=True on Collection particle systems (v1.1 fix; 312 samples passed 2/2)")
    p.add_argument("--backend", choices=["CUDA", "OPTIX"], default="CUDA")
    return p.parse_args(argv)


def main():
    args = _parse_args()

    prefs = bpy.context.preferences.addons["cycles"].preferences
    prefs.compute_device_type = args.backend
    prefs.get_devices()
    for dev in prefs.devices:
        dev.use = dev.type == args.backend

    scene = bpy.context.scene
    cy = scene.cycles

    print("GTX_SAFE_RENDER file =", bpy.data.filepath)
    print("GTX_SAFE_RENDER blender =", bpy.app.version_string, "| backend =", args.backend)
    print("GTX_SAFE_RENDER devices =", [(d.name, d.type, d.use) for d in prefs.devices])
    print("GTX_SAFE_RENDER before: samples =", cy.samples,
          "adaptive =", cy.use_adaptive_sampling,
          "use_texture_cache =", getattr(scene.render, "use_texture_cache", "n/a"),
          "pct =", scene.render.resolution_percentage)

    if scene.render.engine != "CYCLES":
        scene.render.engine = "CYCLES"
    cy.device = "GPU"
    cy.samples = max(1, int(args.samples))
    if getattr(cy, "use_adaptive_sampling", None) is not None:
        cy.use_adaptive_sampling = bool(args.adaptive)
    if getattr(scene.render, "use_texture_cache", None) is not None:
        scene.render.use_texture_cache = bool(args.texcache)
    if hasattr(cy, "use_light_tree"):
        cy.use_light_tree = bool(args.lighttree)
    if args.tile_size:
        cy.tile_size = args.tile_size
    scene.render.resolution_percentage = args.pct
    scene.render.filepath = args.out
    scene.render.use_file_extension = True

    particle_fixed = 0
    if args.particle_compat:
        for obj in scene.objects:
            for ps in getattr(obj, "particle_systems", []):
                st = ps.settings
                if (st.render_type == "COLLECTION" and st.instance_collection is not None
                        and not st.use_collection_pick_random):
                    st.use_collection_pick_random = True
                    particle_fixed += 1
                    print("GTX_SAFE_RENDER particle_compat:", obj.name, ps.name,
                          st.instance_collection.name, "-> use_collection_pick_random=True")
        print("GTX_SAFE_RENDER particle_compat total =", particle_fixed)

    print("GTX_SAFE_RENDER after: samples =", cy.samples,
          "adaptive =", cy.use_adaptive_sampling,
          "particle_compat =", particle_fixed,
          "use_texture_cache =", getattr(scene.render, "use_texture_cache", "n/a"),
          "pct =", scene.render.resolution_percentage,
          "out =", scene.render.filepath)

    if not os.path.isdir(os.path.dirname(os.path.abspath(args.out))):
        os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)

    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    print("GTX_SAFE_RENDER_DONE seconds =", round(time.time() - t0, 2), "out =", args.out)


if __name__ == "__main__":
    main()
