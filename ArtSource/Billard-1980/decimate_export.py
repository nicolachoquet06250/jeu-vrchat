import bpy, os
from mathutils import Vector

OUT_DIR = os.path.expanduser("~/workspace/jeu-vrchat-complete/new-billard/decimated")
os.makedirs(OUT_DIR, exist_ok=True)

# Remove studio / non-mesh
for obj in list(bpy.data.objects):
    if obj.type != 'MESH' or obj.name.startswith('Sol du studio'):
        bpy.data.objects.remove(obj, do_unlink=True)

RATIOS = [
    ('Pied', 0.08),
    ('Réceptacle', 0.25),
    ('Garniture', 0.37),
    ('Ardoise', 0.23),
    ('Repère', 0.34),
    ('Patin', 0.25),
]
def ratio_for(name):
    for prefix, r in RATIOS:
        if name.startswith(prefix):
            return r
    return 1.0

def tris(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)

total_before = sum(tris(o) for o in bpy.data.objects)
print("DECIMATE before", total_before, "objects", len(bpy.data.objects))

for obj in list(bpy.data.objects):
    r = ratio_for(obj.name)
    if r < 1.0:
        if obj.data.users > 1:
            obj.data = obj.data.copy()
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        mod = obj.modifiers.new(name="JVDecimate", type='DECIMATE')
        mod.decimate_type = 'COLLAPSE'
        mod.ratio = r
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)
    print("DECIMATE obj", obj.name, "ratio", r, "tris", tris(obj))

# Rename materials ASCII
RENAMES = {
    'Chêne miel   •   vernis satiné': 'Billard1980_CheneVernis',
    'Chêne miel   •   bois tourné ciré': 'Billard1980_CheneTourne',
    'Drap   •   vert billard': 'Billard1980_Drap',
    'Cuir noir   •   entrées de poche': 'Billard1980_CuirNoir',
    'Cuir   •   intérieur des poches': 'Billard1980_CuirPoche',
    'Patins   •   caoutchouc brun': 'Billard1980_Patins',
    'Repères   •   nacre crème': 'Billard1980_Nacre',
    'Repères   •   sertissage': 'Billard1980_Sertissage',
}
for mat in bpy.data.materials:
    if mat.name in RENAMES:
        mat.name = RENAMES[mat.name]

# Apply transforms (location/rotation/scale) so origin at world 0
bpy.ops.object.select_all(action='SELECT')
bpy.context.view_layer.objects.active = bpy.data.objects[0]
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

# Join by material
from collections import defaultdict
groups = defaultdict(list)
for obj in list(bpy.data.objects):
    mat_name = obj.data.materials[0].name if obj.data.materials else 'NoMat'
    groups[mat_name].append(obj)

for mat_name, objs in groups.items():
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    joined = bpy.context.view_layer.objects.active
    joined.name = mat_name
    # smooth by angle to keep flat faces crisp, curves smooth
    bpy.ops.object.select_all(action='DESELECT')
    joined.select_set(True)
    bpy.context.view_layer.objects.active = joined
    try:
        bpy.ops.object.shade_smooth_by_angle(angle=0.610865)  # 35 deg
    except Exception as e:
        print("DECIMATE shade_smooth_by_angle failed", mat_name, e)
        bpy.ops.object.shade_smooth()
    print("DECIMATE joined", mat_name, "from", len(objs), "tris", tris(joined))

total_after = sum(tris(o) for o in bpy.data.objects)
print("DECIMATE after", total_after, "objects", len(bpy.data.objects))

mins = Vector((1e9,)*3); maxs = Vector((-1e9,)*3)
for obj in bpy.data.objects:
    for corner in obj.bound_box:
        w = obj.matrix_world @ Vector(corner)
        for i in range(3):
            mins[i] = min(mins[i], w[i]); maxs[i] = max(maxs[i], w[i])
print("DECIMATE bbox min", tuple(round(float(v),4) for v in mins), "max", tuple(round(float(v),4) for v in maxs),
      "size", tuple(round(float(maxs[i]-mins[i]),4) for i in range(3)))

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT_DIR, "Billard-1980-decimated.blend"))

bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT_DIR, "Billard-1980.fbx"),
    use_selection=True,
    apply_unit_scale=True,
    apply_scale_options='FBX_SCALE_ALL',
    axis_forward='-Z',
    axis_up='Y',
    use_mesh_modifiers=True,
    mesh_smooth_type='FACE',
    use_tspace=True,
    add_leaf_bones=False,
    bake_anim=False,
    path_mode='COPY',
    embed_textures=False,
)
print("DECIMATE exported", os.path.join(OUT_DIR, "Billard-1980.fbx"))
