"""Van obstacle for the road (topic "Препятствия на дороге", Docs/obstacles.md).

A 1940s panel van in the language of the street car (Assets/Models/Car, a 40s sedan):
low-poly, smooth-shaded large forms, no windows or seams, pontoon front fenders with
the headlights in them, thick arch lips, faceted wheels, running boards, chunky bumpers
with overriders, a U-shaped grille with horizontal bars.

Run inside Blender 4.3 (Unity MCP: blender_bridge run_python with
exec(open(r"<repo>/Tools/Blender/obstacle_van.py", encoding="utf-8").read())).
Builds the editable source ("VanSrc" + parts; wheel-arch cutters in the hidden
"VanCutters" collection) and one joined mesh "PanelVan" for export.

Update the model in Unity: after running this file, call
export_fbx(r"<repo>/Assets/Models/Obstacles/PanelVan.fbx") in Blender and reimport that
asset in Unity. Writing over the file keeps its .meta, so the prefab
Assets/Prefabs/Obstacles/PanelVan.prefab keeps pointing at it. (blender_bridge
import_model would write PanelVan_1.fbx next to it instead.)
Unity import settings: no materials, cameras, lights or animation; NoirCar on the prefab.

Axes: Blender front is -Y, up +Z; in Unity the front ends up at +Z, like the street car.
Size 2.43 x 2.38 x 5.55 m with mirrors and bumpers (body 2.0 m wide), wheels on the
ground at z = 0; about 1.9k triangles (triangulated before export).
"""
import math

import bmesh
import bpy
from mathutils import Matrix, Vector

SMOOTH_ANGLE = math.radians(40)   # edges sharper than this stay hard (like the car)
WHEEL_Y = (-1.75, 1.75)
WHEEL_R = 0.37
WHEEL_X = 0.82
ARCH_R = 0.47


# ---------------------------------------------------------------- helpers

def _collection(name, hidden=False):
    coll = bpy.data.collections.get(name)
    if coll is None:
        coll = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(coll)
    if hidden:
        def find(lc):
            if lc.collection == coll:
                return lc
            for child in lc.children:
                hit = find(child)
                if hit:
                    return hit
        lc = find(bpy.context.view_layer.layer_collection)
        if lc:
            lc.hide_viewport = True   # eye icon: hidden, still evaluated by booleans
    return coll


def _clear():
    for ob in list(bpy.data.objects):
        if ob.name.startswith("Van") or ob.name.startswith("PanelVan"):
            bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        if me.users == 0:
            bpy.data.meshes.remove(me)


def _object(name, bm, coll, smooth=True):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    if smooth:
        me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
        me.set_sharp_from_angle(angle=SMOOTH_ANGLE)
    ob = bpy.data.objects.new(name, me)
    coll.objects.link(ob)
    return ob


def _loft(name, rings, coll, cap=True):
    """Rings: lists of 3D points with the same count; bridged in order, ends capped."""
    bm = bmesh.new()
    vrings = [[bm.verts.new(p) for p in ring] for ring in rings]
    m = len(rings[0])
    for a, b in zip(vrings, vrings[1:]):
        for j in range(m):
            k = (j + 1) % m
            bm.faces.new((a[j], a[k], b[k], b[j]))
    if cap:
        bm.faces.new(vrings[0])
        bm.faces.new(list(reversed(vrings[-1])))
    return _object(name, bm, coll)


def _sweep(name, path, ref, half_side, half_up, coll):
    """Rectangular bar along a 3D path; `ref` picks which way the section is turned."""
    pts = [Vector(p) for p in path]
    rings = []
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        side = t.cross(Vector(ref)).normalized()
        up = side.cross(t).normalized()
        rings.append([p - side * half_side - up * half_up, p + side * half_side - up * half_up,
                      p + side * half_side + up * half_up, p - side * half_side + up * half_up])
    return _loft(name, rings, coll)


def _cylinder(name, r, depth, loc, axis, segments, coll, smooth=True):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segments,
                          radius1=r, radius2=r, depth=depth)
    if axis == 'X':
        bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=Matrix.Rotation(math.radians(90), 3, 'Y'))
    elif axis == 'Y':
        bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=Matrix.Rotation(math.radians(90), 3, 'X'))
    bmesh.ops.translate(bm, vec=loc, verts=bm.verts)
    return _object(name, bm, coll, smooth)


def _rod(name, a, b, r, segments, coll):
    a, b = Vector(a), Vector(b)
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segments,
                          radius1=r, radius2=r, depth=(b - a).length)
    rot = Vector((0, 0, 1)).rotation_difference((b - a).normalized()).to_matrix()
    bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=rot)
    bmesh.ops.translate(bm, vec=(a + b) / 2, verts=bm.verts)
    return _object(name, bm, coll)


def _box(name, xmin, xmax, ymin, ymax, zmin, zmax, coll):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=(xmax - xmin, ymax - ymin, zmax - zmin), verts=bm.verts)
    bmesh.ops.translate(bm, vec=((xmin + xmax) / 2, (ymin + ymax) / 2, (zmin + zmax) / 2), verts=bm.verts)
    return _object(name, bm, coll)


# ---------------------------------------------------------------- shapes

def _shell_ring(y, z0, zbelt, ztop, wb, wbelt, wtop, r, crown):
    """Cross-section of the body or the hood: straight bottom, slight bulge, belt ledge,
    tumblehome, rounded roof corners, crowned roof."""
    left = [(-wb, z0), (-(wb + wbelt) / 2 - 0.01, (z0 + zbelt) / 2), (-wbelt, zbelt),
            (-wbelt + 0.035, zbelt + 0.03)]
    cx, cz = -wtop + r, ztop - r
    for ang in (180, 150, 120, 90):
        left.append((cx + r * math.cos(math.radians(ang)), cz + r * math.sin(math.radians(ang))))
    ring = left + [(0.0, ztop + crown)] + [(-x, z) for x, z in reversed(left)]
    return [(x, y, z) for x, z in ring]


def _fender_ring(y, xi, xo, zb, zt, side):
    h = zt - zb
    pts = [(xi, zb), (xo, zb), (xo + 0.015, zb + 0.35 * h), (xo - 0.04, zb + 0.75 * h),
           (xo - 0.16, zb + 0.97 * h), ((xi + xo) / 2 - 0.05, zt), (xi, zb + 0.85 * h)]
    if side < 0:
        pts = [(-x, z) for x, z in reversed(pts)]
    return [(x, y, z) for x, z in pts]


# Lower body tucked under by this angle below the belt line. In NoirCity a face is paper
# only when it looks almost straight at the key light (_LightDirection 0.35, 0.45, -1;
# threshold 0.8), so with the van broadside to the runner the tucked lower side turns
# ink while the upper side (tumblehome, tilted up) stays paper: a two-tone side, and
# the fenders, wheels and running boards read white on black. 15 deg keeps a margin
# (ink from about 9 deg).
TUCK = math.radians(15)

BODY = [  # y, z0, zbelt, ztop, wbelt, wtop, r, crown  (bottom width from TUCK)
    (-1.00, 0.46, 1.18, 1.42, 0.99, 0.88, 0.14, 0.02),   # cowl
    (-0.80, 0.46, 1.36, 1.92, 1.00, 0.84, 0.24, 0.04),   # slanted windshield
    (-0.60, 0.46, 1.36, 2.20, 1.00, 0.82, 0.30, 0.06),   # rounded roof front
    (-0.40, 0.46, 1.36, 2.31, 1.00, 0.82, 0.32, 0.07),
    (0.60, 0.46, 1.36, 2.33, 1.00, 0.82, 0.32, 0.07),
    (2.25, 0.46, 1.36, 2.32, 1.00, 0.82, 0.32, 0.07),
    (2.40, 0.47, 1.35, 2.27, 0.97, 0.79, 0.31, 0.06),    # rounded rear corners
    (2.50, 0.50, 1.33, 2.17, 0.86, 0.70, 0.28, 0.05),
    (2.54, 0.56, 1.30, 2.04, 0.70, 0.56, 0.24, 0.04),
]


def _body_ring(y, z0, zbelt, ztop, wbelt, wtop, r, crown):
    wb = wbelt - (zbelt - z0) * math.tan(TUCK)
    return _shell_ring(y, z0, zbelt, ztop, wb, wbelt, wtop, r, crown)


# Recessed glass ("немного вдави стекла"): slabs cut into the body, GLASS_DEPTH deep.
GLASS_DEPTH = 0.04
# windshield plane through two points of the slanted front on the centre line (y, z)
WINDSHIELD_LOW = (-0.969, 1.52)
WINDSHIELD_HIGH = (-0.715, 2.07)
# cab door window on the upper side (tumblehome), corners (y, z): slanted front edge
SIDE_WINDOW = [(-0.56, 1.50), (-0.02, 1.50), (-0.02, 1.94), (-0.37, 1.94)]
# two windows in the rear doors, on the flat rear cap (x0, x1, z0, z1)
REAR_WINDOWS = [(0.07, 0.40, 1.42, 1.86)]


def _slab(name, quad, normal, coll):
    """Cutter around a window quad lying on the body: GLASS_DEPTH in, generously out."""
    n = Vector(normal).normalized()
    bm = bmesh.new()
    verts = [bm.verts.new(Vector(p) + n * off) for off in (-GLASS_DEPTH, GLASS_DEPTH * 3) for p in quad]
    bmesh.ops.convex_hull(bm, input=verts)
    ob = _object(name, bm, coll, smooth=False)
    ob.display_type = 'WIRE'
    ob.hide_render = True
    return ob


def _window_cutters(coll):
    cut = []
    (y0, z0), (y1, z1) = WINDSHIELD_LOW, WINDSHIELD_HIGH
    d = Vector((0, y1 - y0, z1 - z0)).normalized()
    n = Vector((0, -d.z, d.y))                       # forward and up
    for s in (-1, 1):
        x_in, x_out_low, x_out_high = s * 0.05, s * 0.60, s * 0.55   # split windshield, centre bar
        cut.append(_slab("VanCut_Windshield",
                         [(x_in, y0, z0), (x_out_low, y0, z0), (x_out_high, y1, z1), (x_in, y1, z1)], n, coll))
        # side surface above the belt: x falls 0.2417 m per metre of height (tumblehome)
        slope = 0.2417
        quad = [(s * (0.965 - (z - 1.39) * slope), y, z) for y, z in SIDE_WINDOW]
        cut.append(_slab("VanCut_SideWindow", quad, (s * 1.0, 0, slope), coll))
        for x0, x1, zl, zh in REAR_WINDOWS:
            y = BODY[-1][0]
            quad = [(s * x0, y, zl), (s * x1, y, zl), (s * x1, y, zh), (s * x0, y, zh)]
            cut.append(_slab("VanCut_RearWindow", quad, (0, 1, 0), coll))
    return cut
HOOD = [  # y, z0, zbelt, ztop, wb, wbelt, wtop, r, crown
    (-0.98, 0.74, 1.05, 1.37, 0.60, 0.61, 0.58, 0.24, 0.04),
    (-1.80, 0.74, 1.03, 1.33, 0.56, 0.57, 0.54, 0.24, 0.04),
    (-2.36, 0.74, 0.98, 1.25, 0.50, 0.51, 0.48, 0.22, 0.03),
    (-2.48, 0.78, 0.96, 1.17, 0.45, 0.46, 0.43, 0.19, 0.02),
]
FRONT_FENDER = [  # y, x inner, x outer, z bottom, z top
    (-2.64, 0.62, 0.95, 0.46, 0.62),
    (-2.54, 0.58, 1.02, 0.42, 0.88),
    (-2.30, 0.56, 1.07, 0.42, 1.06),
    (-2.00, 0.56, 1.09, 0.42, 1.14),
    (-1.75, 0.56, 1.09, 0.42, 1.16),
    (-1.45, 0.60, 1.09, 0.42, 1.08),
    (-1.15, 0.70, 1.09, 0.42, 0.88),
    (-0.90, 0.70, 1.09, 0.42, 0.62),   # inner edge under the tucked body
    (-0.72, 0.70, 1.09, 0.42, 0.48),
]
REAR_FENDER = [  # inner edge 0.72: inside the tucked lower body (0.76 at its bottom)
    (1.00, 0.72, 1.07, 0.42, 0.47),
    (1.20, 0.72, 1.10, 0.42, 0.78),
    (1.50, 0.72, 1.12, 0.42, 0.96),
    (1.75, 0.72, 1.12, 0.42, 1.01),
    (2.05, 0.72, 1.12, 0.42, 0.96),
    (2.30, 0.72, 1.10, 0.42, 0.80),
    (2.46, 0.72, 1.03, 0.46, 0.58),
]


def build_source():
    _clear()
    coll = _collection("Obstacles")
    cut_coll = _collection("VanCutters", hidden=True)
    mat = bpy.data.materials.get("NoirVan") or bpy.data.materials.new("NoirVan")

    body = _loft("VanSrc", [_body_ring(*s) for s in BODY], coll)
    for i, c in enumerate(_window_cutters(cut_coll)):
        mod = body.modifiers.new("Glass%02d" % i, 'BOOLEAN')
        mod.operation = 'DIFFERENCE'
        mod.solver = 'EXACT'
        mod.object = c
    parts = [_loft("VanSrc_Hood", [_shell_ring(*s) for s in HOOD], coll)]

    arches = [_cylinder("VanCut_Arch", ARCH_R, 3.0, (0, y, WHEEL_R + 0.01), 'X', 14, cut_coll, smooth=False)
              for y in WHEEL_Y]
    for c in arches:
        c.display_type = 'WIRE'
        c.hide_render = True

    for s in (-1, 1):
        for name, table, arch in (("FenderF", FRONT_FENDER, arches[0]), ("FenderR", REAR_FENDER, arches[1])):
            f = _loft("VanSrc_%s%s" % (name, "L" if s < 0 else "R"),
                      [_fender_ring(y, xi, xo, zb, zt, s) for y, xi, xo, zb, zt in table], coll)
            mod = f.modifiers.new("Arch", 'BOOLEAN')
            mod.operation = 'DIFFERENCE'
            mod.solver = 'EXACT'
            mod.object = arch
            parts.append(f)
        # running board between the fenders
        parts.append(_box("VanSrc_Board", min(s * 0.72, s * 1.11), max(s * 0.72, s * 1.11), -0.85, 1.12, 0.38, 0.47, coll))
        # wheels: faceted discs like the car's, tucked under the fenders
        for y in WHEEL_Y:
            parts.append(_cylinder("VanSrc_Wheel", WHEEL_R, 0.26, (s * WHEEL_X, y, WHEEL_R), 'X', 10, coll))
        # headlights on the fender noses, like the car's: housing, thick front ring, recessed lens
        parts.append(_cylinder("VanSrc_Lamp", 0.13, 0.16, (s * 0.80, -2.46, 0.93), 'Y', 10, coll))
        parts.append(_cylinder("VanSrc_LampRing", 0.15, 0.05, (s * 0.80, -2.555, 0.93), 'Y', 10, coll))
        parts.append(_cylinder("VanSrc_Lens", 0.105, 0.03, (s * 0.80, -2.57, 0.93), 'Y', 10, coll))
        # round mirror on a stalk from the cowl
        parts.append(_rod("VanSrc_MirrorStalk", (s * 0.95, -0.80, 1.38), (s * 1.12, -0.86, 1.62), 0.018, 6, coll))
        parts.append(_cylinder("VanSrc_Mirror", 0.085, 0.03, (s * 1.13, -0.86, 1.66), 'Y', 8, coll))

    # U-shaped grille frame with horizontal bars on the hood nose
    parts.append(_sweep("VanSrc_GrilleFrame",
                        [(-0.33, -2.50, 1.10), (-0.37, -2.52, 0.88), (-0.29, -2.53, 0.74),
                         (0.29, -2.53, 0.74), (0.37, -2.52, 0.88), (0.33, -2.50, 1.10)],
                        (0, 1, 0), 0.035, 0.04, coll))
    for z in (0.83, 0.93, 1.03):
        parts.append(_box("VanSrc_GrilleBar", -0.31, 0.31, -2.53, -2.49, z - 0.022, z + 0.022, coll))

    # chunky bumpers with bent ends and hexagonal overriders
    parts.append(_sweep("VanSrc_BumperF", [(-1.04, -2.50, 0.46), (-0.93, -2.68, 0.46),
                                           (0.93, -2.68, 0.46), (1.04, -2.50, 0.46)],
                        (0, 0, 1), 0.06, 0.1, coll))
    parts.append(_sweep("VanSrc_BumperR", [(-1.02, 2.48, 0.45), (-0.92, 2.62, 0.45),
                                           (0.92, 2.62, 0.45), (1.02, 2.48, 0.45)],
                        (0, 0, 1), 0.055, 0.09, coll))
    for s in (-1, 1):
        parts.append(_cylinder("VanSrc_OverriderF", 0.085, 0.34, (s * 0.32, -2.73, 0.5), 'Z', 6, coll))
        parts.append(_cylinder("VanSrc_OverriderR", 0.075, 0.28, (s * 0.55, 2.66, 0.46), 'Z', 6, coll))

    body.data.materials.append(mat)
    for p in parts:
        p.parent = body
        p.data.materials.append(mat)
    return body


def build_export(source):
    """Join the evaluated source (booleans applied) into one mesh "PanelVan": one draw call in Unity."""
    coll = _collection("Obstacles")
    dg = bpy.context.evaluated_depsgraph_get()
    bm = bmesh.new()
    for ob in [source] + list(source.children):
        ev = ob.evaluated_get(dg)
        me = ev.to_mesh()
        me.transform(ob.matrix_world)
        bm.from_mesh(me)
        ev.to_mesh_clear()
    # triangulate here: Unity drops concave or twisted n-gons (caps, boolean leftovers)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    out = bpy.data.meshes.new("PanelVan")
    bm.to_mesh(out)
    bm.free()
    out.polygons.foreach_set("use_smooth", [True] * len(out.polygons))
    out.set_sharp_from_angle(angle=SMOOTH_ANGLE)
    van = bpy.data.objects.new("PanelVan", out)
    coll.objects.link(van)
    van.data.materials.append(bpy.data.materials["NoirVan"])
    van.hide_render = True            # previews render the source; export picks this one by name
    return van


def export_fbx(path):
    """Write PanelVan over an existing FBX in place (the .meta and the prefab's GUID stay).
    Same settings as blender_bridge import_model uses. Refresh Unity afterwards."""
    van = bpy.data.objects["PanelVan"]
    for ob in bpy.context.view_layer.objects:
        ob.select_set(False)
    van.select_set(True)
    bpy.context.view_layer.objects.active = van
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_unit_scale=True,
                             bake_space_transform=True, use_mesh_modifiers=True,
                             path_mode='COPY', embed_textures=True)
    van.select_set(False)


if __name__ == "__main__" or True:
    src = build_source()
    van = build_export(src)
    van.data.calc_loop_triangles()
    size = [max(v.co[i] for v in van.data.vertices) - min(v.co[i] for v in van.data.vertices) for i in range(3)]
    print("Van tris", len(van.data.loop_triangles), "size", tuple(round(v, 2) for v in size))
