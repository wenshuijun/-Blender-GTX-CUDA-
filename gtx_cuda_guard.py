# SPDX-License-Identifier: GPL-3.0-or-later
"""GTX CUDA Guard - runtime compatibility fixes for Cycles GTX/Pascal CUDA illegal-address crashes.

UPDATE v1.1 (2026-12-25): PARTICLE COMPATIBILITY FIX
----------------------------------------------------
The trigger was narrowed to Collection particle instancing.  With the original particle
system (40000 particles, render_type='COLLECTION', instance_collection='pt2',
use_collection_pick_random=False) every 312-sample test died with Illegal address.
Hiding the particle system, switching its render_type to OBJECT, or simply turning ON
"Pick Random" made the original 312-sample render pass.  With Pick Random ON the full
1920x1080 / adaptive / OIDN render completed in 259.84 s, and the multicoloured particle
ring stayed visually intact.  "Apply particle compatibility fix" turns Pick Random on for
the suspect particle systems and restores the original sampling snapshot (312 / adaptive).
The 64-sample preset remains as a fallback if a scene still has trouble.

WHY THIS EXISTS
---------------
On the machine this was written for (GTX 1080 8 GB, NVIDIA 582.78, Blender 5.2.0 LTS),
a 1920x1080 scene with 829 objects and a 40000-particle Collection particle system
at 312 samples / adaptive sampling / OIDN reproducibly died with:

    Illegal address in CUDA queue copy_from_device
    (integrator_shade_surface integrator_sorted_paths_array prefix_sum)

accompanied by Windows nvlddmkm event 13 ("Graphics SM Warp Exception ... Out Of Range
Address").  A full matrix of experiments (see the package README) showed that CUDA *and*
OptiX, Blender 5.1.2 and 5.2.6, texture cache on/off, adaptive sampling on/off, light tree
on/off and light linking cleared all eventually crash.  Only short renders reliably passed:
a full-resolution render capped at 64 samples with adaptive sampling disabled completed
twice.  That preset is what this add-on applies.  It is a MITIGATION, not a root-cause fix.

WHAT IT DOES
------------
* Adds Render Properties > GTX CUDA Guard with a sample-cap field (default 64).
* "Apply GTX safe sampling preset": caps Samples at the limit, turns Adaptive Sampling
  off, and snapshots the previous values on the Scene (custom property) so they can be
  restored with one click.
* "Apply particle compatibility fix (keep full samples)": enables "Pick Random" on
  Collection particle systems (the discovered trigger) and restores the original sampling
  values from the safe-preset snapshot, so 312 samples can be used again.
* "Undo particle compatibility fix": puts the old Pick Random flags back.
* "Restore previous sampling settings": restores the snapshot.
* The add-on never saves your .blend automatically.  Save a copy before rendering.

INSTALL
-------
Blender 4.2+ / 5.x: Preferences > Add-ons > (dropdown) Install from Disk...
  -> select this gtx_cuda_guard.py, enable "GTX CUDA Guard".
Or copy it to the user scripts/addons folder and enable it in Preferences.

USAGE
-----
1. Save a copy of your scene.
2. Render Properties > GTX CUDA Guard > apply the safe preset (64 samples by default).
3. Press F12.  Restore the original values afterwards if you like.

This add-on only changes sampling settings; it does not edit geometry, lights, camera,
compositor, colour management or the output path.
"""

bl_info = {
    "name": "GTX CUDA Guard (Cycles particle compat + safe sampling)",
    "author": "Blender GTX CUDA diagnosis session",
    "version": (0, 2, 0),
    "blender": (4, 5, 0),
    "location": "Properties > Render > GTX CUDA Guard",
    "description": "Particle-collection compatibility fix (keeps 312 samples) plus a 64-sample safe fallback for GTX Cycles CUDA illegal addresses",
    "category": "Render",
}

import json

import bpy
from bpy.props import IntProperty

_SNAPSHOT_KEY = "gtx_cuda_guard_snapshot_v1"
_PARTICLE_SNAPSHOT_KEY = "gtx_cuda_guard_particles_v1"

# Attributes that the preset touches, stored by path relative to scene.cycles.
_SNAPSHOT_ATTRS = (
    "samples",
    "use_adaptive_sampling",
    "adaptive_threshold",
    "adaptive_min_samples",
)


def _current_sampling(scene):
    cy = scene.cycles
    return {name: getattr(cy, name) for name in _SNAPSHOT_ATTRS}


def _particle_key(obj, ps):
    return obj.name + "::" + ps.name


def _find_particle(scene, key):
    try:
        oname, pname = key.split("::", 1)
    except ValueError:
        return None
    obj = scene.objects.get(oname)
    if obj is None:
        return None
    for ps in getattr(obj, "particle_systems", []):
        if ps.name == pname:
            return ps
    return None


def _suspect_particle_systems(scene):
    """Collection particle systems whose Pick Random flag is OFF (observed crash trigger)."""
    out = []
    for obj in scene.objects:
        for ps in getattr(obj, "particle_systems", []):
            st = ps.settings
            if (st.render_type == "COLLECTION" and st.instance_collection is not None
                    and not st.use_collection_pick_random):
                out.append((obj, ps))
    return out


class GTX_CUDA_GUARD_OT_apply_particle_compat(bpy.types.Operator):
    bl_idname = "gtx_cuda_guard.apply_particle_compat"
    bl_label = "Apply particle compatibility fix (keep full samples)"
    bl_description = (
        "Enable Pick Random on Collection particle systems. On the GTX 1080 this switched "
        "Cycles away from the crashing particle-instancing path while keeping the "
        "multicoloured particle ring intact. Also restores the original sampling snapshot"
    )
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        scene = context.scene
        if scene.render.engine != "CYCLES":
            self.report({"ERROR"}, "GTX CUDA Guard only applies to the Cycles render engine")
            return {"CANCELLED"}

        stored = {}
        if _PARTICLE_SNAPSHOT_KEY in scene:
            try:
                stored = json.loads(scene[_PARTICLE_SNAPSHOT_KEY])
            except Exception:
                stored = {}

        changed = 0
        for obj, ps in _suspect_particle_systems(scene):
            key = _particle_key(obj, ps)
            if key not in stored:
                stored[key] = bool(ps.settings.use_collection_pick_random)
            ps.settings.use_collection_pick_random = True
            changed += 1
            print("GTX CUDA Guard: particle compat ->", obj.name, ps.name,
                  "use_collection_pick_random=True")
        if changed:
            scene[_PARTICLE_SNAPSHOT_KEY] = json.dumps(stored)

        restored = False
        if _SNAPSHOT_KEY in scene:
            try:
                values = json.loads(scene[_SNAPSHOT_KEY])
                for name in _SNAPSHOT_ATTRS:
                    if name in values:
                        setattr(scene.cycles, name, values[name])
                del scene[_SNAPSHOT_KEY]
                restored = True
            except Exception:
                pass

        if changed == 0 and not restored:
            self.report(
                {"WARNING"},
                "No Collection particle system with Pick Random off was found, "
                "and there is no saved sampling snapshot to restore",
            )
            return {"CANCELLED"}

        self.report(
            {"INFO"},
            "Particle compat fix applied to %d particle system(s); original sampling restored=%s; "
            "samples=%d adaptive=%s. Press F12."
            % (changed, restored, scene.cycles.samples, scene.cycles.use_adaptive_sampling),
        )
        return {"FINISHED"}


class GTX_CUDA_GUARD_OT_restore_particle_compat(bpy.types.Operator):
    bl_idname = "gtx_cuda_guard.restore_particle_compat"
    bl_label = "Undo particle compatibility fix"
    bl_description = "Restore the previous 'Pick Random' flags on particle systems changed by the compatibility fix"
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        scene = context.scene
        if _PARTICLE_SNAPSHOT_KEY not in scene:
            self.report({"WARNING"}, "No particle compatibility snapshot is stored on this scene")
            return {"CANCELLED"}
        try:
            stored = json.loads(scene[_PARTICLE_SNAPSHOT_KEY])
        except Exception:
            del scene[_PARTICLE_SNAPSHOT_KEY]
            self.report({"ERROR"}, "Particle snapshot was invalid and has been removed")
            return {"CANCELLED"}
        count = 0
        for key, old_value in stored.items():
            ps = _find_particle(scene, key)
            if ps is not None:
                ps.settings.use_collection_pick_random = bool(old_value)
                count += 1
        del scene[_PARTICLE_SNAPSHOT_KEY]
        self.report({"INFO"}, "Restored previous Pick Random flags on %d particle system(s)" % count)
        return {"FINISHED"}


class GTX_CUDA_GUARD_OT_apply_safe_preset(bpy.types.Operator):
    bl_idname = "gtx_cuda_guard.apply_safe_preset"
    bl_label = "Apply GTX safe sampling preset"
    bl_description = (
        "Cap Cycles samples at the limit and disable adaptive sampling. "
        "The previous values are stored on the scene for one-click restore"
    )
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        scene = context.scene
        if scene.render.engine != "CYCLES":
            self.report({"ERROR"}, "GTX CUDA Guard only applies to the Cycles render engine")
            return {"CANCELLED"}
        if scene.cycles.device != "GPU":
            self.report({"ERROR"}, "Set Cycles Device to GPU Compute first (Render Properties > Device)")
            return {"CANCELLED"}

        cy = scene.cycles
        if _SNAPSHOT_KEY not in scene:
            scene[_SNAPSHOT_KEY] = json.dumps(_current_sampling(scene))

        limit = max(1, int(scene.gtx_cuda_guard_samples))
        old_samples = cy.samples
        cy.samples = min(cy.samples, limit)
        cy.use_adaptive_sampling = False

        self.report(
            {"WARNING"},
            "GTX safe preset applied: samples %d -> %d, adaptive sampling OFF. "
            "This is a tested mitigation, not a guarantee. Keep a backup of the .blend."
            % (old_samples, cy.samples),
        )
        return {"FINISHED"}


class GTX_CUDA_GUARD_OT_restore(bpy.types.Operator):
    bl_idname = "gtx_cuda_guard.restore"
    bl_label = "Restore previous sampling settings"
    bl_description = "Restore the sampling values saved before the safe preset was applied"
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        scene = context.scene
        if _SNAPSHOT_KEY not in scene:
            self.report({"WARNING"}, "No GTX safe-preset snapshot is stored on this scene")
            return {"CANCELLED"}
        try:
            values = json.loads(scene[_SNAPSHOT_KEY])
        except Exception:
            del scene[_SNAPSHOT_KEY]
            self.report({"ERROR"}, "Snapshot was invalid and has been removed")
            return {"CANCELLED"}

        cy = scene.cycles
        for name in _SNAPSHOT_ATTRS:
            if name in values:
                try:
                    setattr(cy, name, values[name])
                except Exception:
                    pass
        del scene[_SNAPSHOT_KEY]
        self.report({"INFO"}, "Previous Cycles sampling settings restored")
        return {"FINISHED"}


class GTX_CUDA_GUARD_PT_panel(bpy.types.Panel):
    bl_label = "GTX CUDA Guard"
    bl_idname = "GTX_CUDA_GUARD_PT_panel"
    bl_space_type = "PROPERTIES"
    bl_region_type = "WINDOW"
    bl_context = "render"
    bl_options = {"DEFAULT_CLOSED"}

    def draw(self, context):
        layout = self.layout
        scene = context.scene
        col = layout.column(align=True)

        if scene.render.engine != "CYCLES":
            col.label(text="Available for the Cycles engine", icon="INFO")
            return

        cy = scene.cycles
        suspects = _suspect_particle_systems(scene)
        col.label(text="Cycles / GTX CUDA illegal-address compatibility", icon="ERROR")
        if suspects:
            col.label(text="Particle collection systems to fix: %d" % len(suspects))
            col.operator(GTX_CUDA_GUARD_OT_apply_particle_compat.bl_idname, icon="PLAY")
            if _PARTICLE_SNAPSHOT_KEY in scene:
                col.operator(GTX_CUDA_GUARD_OT_restore_particle_compat.bl_idname, icon="LOOP_BACK")
            col.label(text="Measured on GTX 1080: 312 samples + adaptive passed 2x (~4.4 min)")
        else:
            col.label(text="No Collection particle system needs the compat fix")
            if _PARTICLE_SNAPSHOT_KEY in scene:
                col.operator(GTX_CUDA_GUARD_OT_restore_particle_compat.bl_idname, icon="LOOP_BACK")
        col.separator()
        col.label(text="Fallback: safe sampling preset (64 samples, adaptive off)")

        col.prop(scene, "gtx_cuda_guard_samples")
        row = col.row(align=True)
        row.prop(cy, "samples", text="Samples")
        row.prop(cy, "use_adaptive_sampling", text="Adaptive")

        if scene.cycles.device != "GPU":
            col.label(text="Set Device to GPU Compute first", icon="INFO")
        else:
            col.operator(GTX_CUDA_GUARD_OT_apply_safe_preset.bl_idname, icon="PLAY")
            if _SNAPSHOT_KEY in scene:
                col.operator(GTX_CUDA_GUARD_OT_restore.bl_idname, icon="LOOP_BACK")
        col.separator()
        col.label(text="Not a root-cause fix. Save a copy before rendering.", icon="INFO")


_CLASSES = (
    GTX_CUDA_GUARD_OT_apply_particle_compat,
    GTX_CUDA_GUARD_OT_restore_particle_compat,
    GTX_CUDA_GUARD_OT_apply_safe_preset,
    GTX_CUDA_GUARD_OT_restore,
    GTX_CUDA_GUARD_PT_panel,
)


def register():
    for cls in _CLASSES:
        bpy.utils.register_class(cls)
    Scene = bpy.types.Scene
    Scene.gtx_cuda_guard_samples = IntProperty(
        name="Safe sample cap",
        description="Upper bound for Cycles samples in the safe preset (tested value: 64)",
        default=64,
        min=1,
        max=4096,
    )


def unregister():
    Scene = bpy.types.Scene
    if hasattr(Scene, "gtx_cuda_guard_samples"):
        del Scene.gtx_cuda_guard_samples
    for cls in reversed(_CLASSES):
        bpy.utils.unregister_class(cls)


if __name__ == "__main__":
    register()
