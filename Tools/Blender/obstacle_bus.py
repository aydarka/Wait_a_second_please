"""Vintage bus obstacle from the user's project Against (topic "Препятствия на дороге", Docs/obstacles.md).

Takes the lowest LOD (LOD2, ~1.7k triangles) of Against/Assets/VintageBus/Meshes/JWA_C_Bus_upd.fbx,
scales it by 0.8 like the street car from the same project, turns it so the front is at Unity +Z
(Blender -Y), puts the pivot on the ground under its middle and writes
Assets/Models/Obstacles/VintageBus.fbx over the old file (its .meta and the prefab's link stay).

Run inside Blender 4.3 through the Unity MCP bridge (blender_bridge run_python):
exec(open(r"<repo>/Tools/Blender/obstacle_bus.py", encoding="utf-8").read())
then reimport Assets/Models/Obstacles/VintageBus.fbx in Unity. Keep the mesh name "VintageBus".
"""
import math

import bmesh
import bpy
from mathutils import Matrix, Vector

SOURCE = r"C:\UnityProjects\Against\Assets\VintageBus\Meshes\JWA_C_Bus_upd.fbx"
LOD = "JWA_C_Props_Bus_LOD2"
SCALE = 0.8
TARGET = r"C:\UnityProjects\Wait_a_second_please\Assets\Models\Obstacles\VintageBus.fbx"


def _collection(name):
    coll = bpy.data.collections.get(name)
    if coll is None:
        coll = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(coll)
    return coll


def build():
    for ob in list(bpy.data.objects):
        if ob.name.startswith("VintageBus") or ob.name.startswith("JWA_C_Props_Bus"):
            bpy.data.objects.remove(ob, do_unlink=True)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=SOURCE)
    imported = [ob for ob in bpy.data.objects if ob not in before]
    lod = next(ob for ob in imported if ob.name == LOD)

    # Bake the importer's axis turn into the mesh, then scale, then turn the front from +Y to -Y.
    dg = bpy.context.evaluated_depsgraph_get()
    mesh = bpy.data.meshes.new_from_object(lod.evaluated_get(dg))
    mesh.transform(lod.matrix_world)
    mesh.transform(Matrix.Rotation(math.radians(180), 4, 'Z') @ Matrix.Scale(SCALE, 4))
    xs = [v.co.x for v in mesh.vertices]
    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    mesh.transform(Matrix.Translation(Vector((-(min(xs) + max(xs)) / 2, -(min(ys) + max(ys)) / 2, -min(zs)))))
    # Unity drops concave or twisted n-gons; triangulate here, keep the source's normals.
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    bm.to_mesh(mesh)
    bm.free()
    mesh.name = "VintageBus"

    for ob in imported:
        bpy.data.objects.remove(ob, do_unlink=True)
    bus = bpy.data.objects.new("VintageBus", mesh)
    _collection("Obstacles").objects.link(bus)
    bus.location = (0.0, 12.0, 0.0)   # beside the van in the viewport; the export ignores it below
    return bus


def export_fbx(bus, path=TARGET):
    keep = bus.location.copy()
    bus.location = (0.0, 0.0, 0.0)
    for ob in bpy.context.view_layer.objects:
        ob.select_set(False)
    bus.select_set(True)
    bpy.context.view_layer.objects.active = bus
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_unit_scale=True,
                             bake_space_transform=True, use_mesh_modifiers=True,
                             path_mode='COPY', embed_textures=False)
    bus.select_set(False)
    bus.location = keep


def profile(bus, step=0.5):
    """Top of the bus along its length (front at -Y): for the colliders."""
    top = {}
    for v in bus.data.vertices:
        key = round(v.co.y / step) * step
        top[key] = max(top.get(key, 0.0), v.co.z)
    return sorted(top.items())


if __name__ == "__main__" or True:
    bus = build()
    bus.data.calc_loop_triangles()
    size = [max(v.co[i] for v in bus.data.vertices) - min(v.co[i] for v in bus.data.vertices) for i in range(3)]
    print("VintageBus tris", len(bus.data.loop_triangles), "size", tuple(round(v, 2) for v in size))
    print("top along length (y, z):", [(round(y, 1), round(z, 2)) for y, z in profile(bus)])
