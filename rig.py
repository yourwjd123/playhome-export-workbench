import bpy,struct,collections
from mathutils import Vector

def bind(d):
    nodes={}
    slots=collections.defaultdict(dict)
    render={}
    for line in (d/'capture.txt').read_text(encoding='utf-8-sig').splitlines():
        a=line.split()
        if line.startswith('node '):
            nodes[a[1]]=(a[2],a[-1],Vector((float(a[6]),float(a[14]),float(a[10]))))
        if line.startswith('joint '):slots[int(a[1])][int(a[2])]=a[3]
        if line.startswith('renderer '):render[int(a[1])]=a[2]
        if line.startswith('rigError') or line.startswith('rig=2'):raise ValueError(line)
    def ancestors(i):
        while i in nodes:
            yield i
            i=nodes[i][0]
    def collapse(i):
        chain=list(ancestors(i))
        return next((k for k in chain if nodes[k][1]=='cf_J_Head'),i)
    vertices=[None]+[Vector(list(map(float,l.split()[1:]))) for l in (d/'character-1.obj').read_text(encoding='utf-8-sig').splitlines() if l.startswith('v ')]
    used=set()
    objects=list(bpy.context.scene.objects)
    weights={}
    for o in objects:
        offset=int(o.name.rsplit('_',1)[1])
        points=o.data.vertices
        assert all((v.co-vertices[offset+v.index]).length<1e-5 for v in points),o.name
        data=[]
        if offset in slots:
            buf=(d/'rig-1'/(str(offset)+'.weights')).read_bytes()
            for rec in struct.iter_unpack('<4i4f',buf):
                w=collections.defaultdict(float)
                for j,f in zip(rec,rec[4:]):
                    if f>0:w[collapse(slots[offset][j])]+=f
                assert abs(sum(w.values())-1)<.001
                data.append(w)
        else:data=[{collapse(render[offset]):1}]*len(points)
        assert len(data)==len(points)
        weights[o]=data
        for w in data:
            for k in w:
                assert k in nodes
                used.update(ancestors(k))
    arm=bpy.data.armatures.new('PlayHome')
    rig=bpy.data.objects.new('PlayHome',arm)
    bpy.context.collection.objects.link(rig)
    bpy.context.view_layer.objects.active=rig
    bpy.ops.object.mode_set(mode='EDIT')
    names={}
    for i,(parent,name,pos) in nodes.items():
        if i not in used:continue
        bone=arm.edit_bones.new(name)
        names[i]=bone.name
        bone.head=pos
        ends=[v for k,(p,n,v) in nodes.items() if p==i and k in used and (v-pos).length>.005]
        bone.tail=ends[0] if len(ends)==1 else pos+Vector((0,0,.025))
    for i,name in names.items():
        parent=nodes[i][0]
        if parent in names:arm.edit_bones[name].parent=arm.edit_bones[names[parent]]
    bpy.ops.object.mode_set(mode='OBJECT')
    for o,data in weights.items():
        o.data.transform(o.matrix_world)
        o.matrix_world.identity()
        o.parent=rig
        o.modifiers.new('Skin','ARMATURE').object=rig
        groups={}
        for idx,w in enumerate(data):
            for k,f in w.items():
                if k not in groups:groups[k]=o.vertex_groups.new(name=names[k])
                groups[k].add([idx],f/sum(w.values()),'REPLACE')
    bpy.context.view_layer.update()
    print('BOUND',len(names),len(objects))
