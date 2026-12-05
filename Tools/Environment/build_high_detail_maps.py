"""Build original, metre-scaled environment kits with three geometric LODs.
Run with Blender 4.3+ in background mode. No external model downloads are used.
"""
import gzip
import hashlib
import argparse
import json
import math
import sys
from pathlib import Path
import bpy
from mathutils import Vector

ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'Assets/Art/HighDetailMaps'
WORK=Path('/tmp/saltline_hd_models')
MAPS=ROOT/'Assets/Resources/Maps'
COLORS={'concrete':(.38,.39,.36),'brick':(.33,.15,.085),'limestone':(.57,.51,.37),
        'plaster':(.68,.65,.53),'painted':(.16,.27,.27),'steel':(.28,.32,.34),
        'rust':(.27,.115,.045),'fabric':(.035,.044,.045),'hazard':(.7,.44,.06),'deck':(.19,.22,.23)}
STYLE={'marine':'painted','utility':'painted','graphite':'concrete','barrier':'concrete',
       'turbine':'steel','drum':'steel'}
MATERIALS={}


def blender_point(point):
    return (point[0],-point[2],point[1])


class Builder:
    def __init__(self):
        self.vertices=[];self.normals=[];self.uv=[];self.faces=[];self.materials=[];self.slots=[]

    def vertex(self,point,normal,uv):
        self.vertices.append(blender_point(point));self.normals.append(blender_point(normal));self.uv.append(uv)
        return len(self.vertices)-1

    def face(self,indices,material):
        if material not in self.slots:self.slots.append(material)
        slot=self.slots.index(material)
        if len(indices)>4:
            for i in range(1,len(indices)-1):
                self.faces.append([indices[0],indices[i],indices[i+1]]);self.materials.append(slot)
        else:self.faces.append(indices);self.materials.append(slot)

    def box(self,center,size,material='steel',bevel=.018,segments=1):
        if min(size)<=0:return
        center=Vector(center);half=Vector(size)*.5
        bevel=min(bevel,min(size)*.28)
        def coordinates(h):
            if not segments or bevel<=.0001:return [-h,h]
            return [-h+bevel*i/segments for i in range(segments+1)]+[h-bevel+bevel*i/segments for i in range(segments+1)]
        core=Vector([h-bevel for h in half])
        for axis in range(3):
            u=(axis+1)%3;v=(axis+2)%3
            xs=coordinates(half[u]);ys=coordinates(half[v])
            for sign in [-1,1]:
                grid=[]
                outward=Vector((0,0,0));outward[axis]=sign
                for y in ys:
                    row=[]
                    for x in xs:
                        raw=Vector((0,0,0));raw[axis]=sign*half[axis];raw[u]=x;raw[v]=y
                        if segments and bevel>.0001:
                            closest=Vector([max(-core[i],min(core[i],raw[i])) for i in range(3)])
                            normal=(raw-closest).normalized();point=closest+normal*bevel
                        else:point=raw;normal=outward
                        position=point+center
                        row.append(self.vertex(position,normal,(position[u]/2.0,position[v]/2.0)))
                    grid.append(row)
                for j in range(len(ys)-1):
                    for i in range(len(xs)-1):
                        ids=[grid[j][i],grid[j][i+1],grid[j+1][i+1],grid[j+1][i]]
                        if sign<0:ids.reverse()
                        self.face(ids,material)

    def cylinder(self,center,radius,length,material='steel',axis=(0,1,0),segments=32):
        center=Vector(center);axis=Vector(axis).normalized()
        seed=Vector((1,0,0)) if abs(axis.x)<.8 else Vector((0,0,1))
        u=axis.cross(seed).normalized();v=axis.cross(u).normalized()
        rings=[]
        for side in [-1,1]:
            row=[]
            for i in range(segments+1):
                angle=i/segments*math.tau;normal=u*math.cos(angle)+v*math.sin(angle)
                row.append(self.vertex(center+axis*(side*length*.5)+normal*radius,normal,(angle*radius/2,(side+1)*length/4)))
            rings.append(row)
        for i in range(segments):self.face([rings[0][i],rings[0][i+1],rings[1][i+1],rings[1][i]],material)
        for side in [-1,1]:
            normal=axis*side;cap=[]
            for i in range(segments):
                angle=i/segments*math.tau;radial=u*math.cos(angle)+v*math.sin(angle)
                cap.append(self.vertex(center+axis*(side*length*.5)+radial*radius,normal,(radial.dot(u)*radius/2,radial.dot(v)*radius/2)))
            if side<0:cap.reverse()
            self.face(cap,material)

    def torus(self,center,radius,tube,material='steel',axis=(0,1,0),segments=32):
        center=Vector(center);axis=Vector(axis).normalized();seed=Vector((1,0,0)) if abs(axis.x)<.8 else Vector((0,0,1))
        u=axis.cross(seed).normalized();v=axis.cross(u).normalized();grid=[]
        for i in range(segments+1):
            angle=math.tau*i/segments;radial=u*math.cos(angle)+v*math.sin(angle);row=[]
            for j in range(9):
                theta=math.tau*j/8;normal=radial*math.cos(theta)+axis*math.sin(theta)
                row.append(self.vertex(center+radial*radius+normal*tube,normal,(angle*radius/2,theta*tube/2)))
            grid.append(row)
        for i in range(segments):
            for j in range(8):self.face([grid[i][j],grid[i+1][j],grid[i+1][j+1],grid[i][j+1]],material)

    def object(self,name,parent):
        mesh=bpy.data.meshes.new(name);mesh.from_pydata(self.vertices,[],self.faces);mesh.update()
        for style in self.slots:mesh.materials.append(MATERIALS[style])
        mesh.polygons.foreach_set('material_index',self.materials)
        mesh.polygons.foreach_set('use_smooth',[True]*len(mesh.polygons))
        mesh.normals_split_custom_set_from_vertices(self.normals)
        uv=mesh.uv_layers.new(name='UVMap')
        values=[]
        for loop in mesh.loops:values.extend(self.uv[loop.vertex_index])
        uv.data.foreach_set('uv',values)
        obj=bpy.data.objects.new(name,mesh);bpy.context.collection.objects.link(obj);obj.parent=parent
        return obj


def bolts(builder,center,width,height,face_depth,lod):
    if lod:return
    for x in [-width*.5+.12,width*.5-.12]:
        for y in [.14,height-.14]:
            builder.cylinder((center[0]+x,y,face_depth),.022,.025,'steel',(0,0,1),6)


def container(builder,w,h,d,style,lod):
    # All details fit inside the collision envelope, including corner castings.
    builder.box((0,h/2,0),(w-.06,h-.06,d-.06),style,.045,2 if lod==0 else 1 if lod==1 else 0)
    if lod==2:return
    for x in [-w/2+.055,w/2-.055]:
        for z in [-d/2+.055,d/2-.055]:
            builder.box((x,h/2,z),(.10,h,.10),'steel',.018,2 if lod==0 else 1)
    for z in [-d/2+.045,d/2-.045]:
        for y in [.065,h-.065]:builder.box((0,y,z),(w,.13,.09),'steel',.014,1)
        pitch=.26 if lod==0 else .55
        count=max(2,int((w-.3)/pitch))
        for i in range(count):
            x=(i+.5)/count*(w-.3)-(w-.3)/2
            builder.box((x,h/2,z),(.052,h-.28,.075),style,.014,2 if lod==0 else 1)
        bolts(builder,(0,0,0),w,h,z,lod)
    for x in [-w/2+.045,w/2-.045]:
        for y in [.065,h-.065]:builder.box((x,y,0),(.09,.13,d),'steel',.014,1)
        for side in [-1,1]:
            z=side*d*.245
            builder.box((x,h/2,z),(.065,h-.28,d*.47),style,.018,2 if lod==0 else 1)
            if lod==0:
                builder.cylinder((x,h/2,z),.018,h*.78,'steel',(0,1,0),12)
                for y in [h*.19,h*.5,h*.81]:
                    builder.box((x,y,z),(.09,.07,.10),'steel',.01,1)
                    builder.cylinder((x,y,side*(d/2-.1)),.034,.12,'steel',(0,0,1),16)
                builder.torus((x,h*.43,z),.065,.009,'steel',(1,0,0),20)
    if lod==0:
        for i in range(max(2,int(w/.6))):
            x=(i+.5)*w/max(2,int(w/.6))-w/2
            builder.box((x,h-.018,0),(.045,.03,d-.22),style,.008,1)


def masonry(builder,w,h,d,style,lod,boundary):
    builder.box((0,h/2,0),(w,h,d),style,.035,3 if lod==0 else 1 if lod==1 else 0)
    if lod==2:return
    if boundary or style=='concrete':
        along_x=w>=d;length=max(w,d);count=max(1,int(length/3))
        for i in range(1,count):
            offset=-length/2+i*length/count
            for sign in [-1,1]:
                center=(offset,h/2,sign*(d/2-.012)) if along_x else (sign*(w/2-.012),h/2,offset)
                size=(.02,h-.12,.015) if along_x else (.015,h-.12,.02)
                builder.box(center,size,'steel',0,0)
        if lod==0:
            for sign in [-1,1]:
                for end in [-1,1]:
                    builder.box((sign*(w/2-.045),h-.05,end*(d/2-.045)),(.085,.085,.085),'steel',.012,2)
        return
    rows=min(10,max(2,int(h/.55)));step=h/rows
    for side_axis in [0,2]:
        length=w if side_axis==0 else d;depth=d if side_axis==0 else w
        columns=min(14,max(2,int(length/(.8 if lod==0 else 1.6))))
        for row in range(rows if lod==0 else max(1,rows//2)):
            row_count=rows if lod==0 else max(1,rows//2)
            y=(row+.5)*h/row_count
            for col in range(columns):
                offset=(col+.5)*length/columns-length/2
                for sign in [-1,1]:
                    center=(offset,y,sign*(depth/2-.008)) if side_axis==0 else (sign*(depth/2-.008),y,offset)
                    size=(length/columns-.025,h/row_count-.018,.022) if side_axis==0 else (.022,h/row_count-.018,length/columns-.025)
                    builder.box(center,size,style,.008,1 if lod==0 else 0)


def equipment(builder,w,h,d,lod):
    if lod==2:
        builder.box((0,h/2,0),(w,h,d),'painted',0,0);return
    builder.box((0,.06,0),(w,.12,d),'concrete',.025,1)
    builder.box((0,(h-.16)/2,0),(w-.04,h-.16,d*.68),'painted',.055,3 if lod==0 else 1 if lod==1 else 0)
    if lod==2:return
    radius=min(w*.20,h*.23,d*.38);segments=48 if lod==0 else 24
    for side in [-1,1]:
        center=(side*w*.25,h*.56,0)
        builder.cylinder(center,radius,d*.96,'steel',(0,0,1),segments)
        for z in [-d*.46,d*.46]:
            builder.cylinder((center[0],center[1],z),radius*1.12,.08,'steel',(0,0,1),segments)
            builder.cylinder((center[0],center[1],z),radius*.83,.10,'painted',(0,0,1),segments)
            if lod==0:
                for bolt in range(12):
                    angle=bolt*math.tau/12
                    builder.cylinder((center[0]+radius*math.cos(angle),center[1]+radius*math.sin(angle),z),.025,.10,'steel',(0,0,1),6)
        for y in [.12,h-.12]:builder.box((center[0],y,0),(.15,.15,d*.93),'steel',.02,1)
    for i in range(12 if lod==0 else 6):
        x=-w*.42+i*w*.84/(11 if lod==0 else 5)
        builder.box((x,h-.1,0),(.055,.12,d*.72),'steel',.015,1)


def drum(builder,w,h,d,lod):
    radius=min(w,d)*.49;segments=[64,32,12][lod]
    builder.cylinder((0,h/2,0),radius,h,'painted',segments=segments)
    if lod==2:return
    for y in [.08,h*.31,h*.69,h-.08]:builder.torus((0,y,0),radius-.025,.025,'steel',segments=segments)
    builder.cylinder((radius*.4,h-.012,0),.065,.03,'steel',segments=24 if lod==0 else 12)


def make_materials():
    for style,color in COLORS.items():
        material=bpy.data.materials.new('SL_'+style);material.use_nodes=True;material.use_backface_culling=True
        shader=material.node_tree.nodes.get('Principled BSDF');shader.inputs['Base Color'].default_value=(*color,1)
        shader.inputs['Metallic'].default_value=.8 if style in ['steel','deck'] else .12 if style=='painted' else 0
        shader.inputs['Roughness'].default_value=.38 if style=='steel' else .62
        MATERIALS[style]=material


def build(map_id):
    bpy.ops.wm.read_factory_settings(use_empty=True);MATERIALS.clear();make_materials()
    data=json.loads((MAPS/(map_id+'.json')).read_text());report=[]
    for index,block in enumerate(data['solids']):
        # Keep the existing authored upper window openings of the pump hall.
        if map_id=='tidal' and block['d']>data['depth'] and block['w']<1:continue
        parent=bpy.data.objects.new(f'Block_{index:03d}',None);bpy.context.collection.objects.link(parent)
        parent.location=blender_point((block['x'],block.get('bottom',0),block['z']))
        w,h,d=block['w'],block['h'],block['d'];style=STYLE.get(block['style'],block['style'])
        boundary=w>data['width']*.8 or d>data['depth']*.8
        counts=[]
        for lod in range(3):
            mesh=Builder()
            if block['style']=='drum':drum(mesh,w,h,d,lod)
            elif block['style']=='turbine':equipment(mesh,w,h,d,lod)
            elif style in ['steel','painted','rust'] and min(w,d)>=1.0 and not boundary:
                container(mesh,w,h,d,style,lod)
            else:masonry(mesh,w,h,d,style,lod,boundary)
            obj=mesh.object(f'LOD{lod}',parent)
            counts.append(sum(len(face)-2 for face in mesh.faces))
        report.append({'block':index,'style':style,'lodTriangles':counts,'dimensions':[w,h,d]})
    OUT.mkdir(parents=True,exist_ok=True)
    WORK.mkdir(parents=True,exist_ok=True)
    path=WORK/(map_id+'-hd.glb')
    bpy.ops.export_scene.gltf(filepath=str(path),export_format='GLB',export_yup=True,export_normals=True,
        export_tangents=True,export_materials='EXPORT',export_animations=False,export_cameras=False,
        export_lights=False,export_extras=False,export_apply=True)
    payload=path.read_bytes();packed=gzip.compress(payload,compresslevel=9,mtime=0)
    source=OUT/(map_id+'-hd.glb.gz');source.write_bytes(packed)
    return {'map':map_id,'source':str(source.relative_to(ROOT)),'resource':'Models/Environment/'+map_id+'-hd',
        'sha256':hashlib.sha256(payload).hexdigest(),'bytes':len(payload),'compressedBytes':len(packed),
        'totals':[sum(item['lodTriangles'][i] for item in report) for i in range(3)],'blocks':report}


def preview(path,closeup=False):
    # The preview is a Blender render of actual exported geometry, with project PBR textures.
    for obj in bpy.data.objects:
        if obj.type=='MESH' and obj.name.startswith('LOD'):obj.hide_render=obj.name.split('.')[0]!='LOD0'
    for style,material in MATERIALS.items():
        source=ROOT/'Assets/Resources/Textures'/(style+'-base.png')
        if not source.exists():continue
        nodes=material.node_tree.nodes;shader=nodes.get('Principled BSDF')
        image=nodes.new('ShaderNodeTexImage');image.image=bpy.data.images.load(str(source),check_existing=True)
        material.node_tree.links.new(image.outputs['Color'],shader.inputs['Base Color'])
        normal_path=ROOT/'Assets/Resources/Textures'/(style+'-normal.png')
        if normal_path.exists():
            normal=nodes.new('ShaderNodeTexImage');normal.image=bpy.data.images.load(str(normal_path),check_existing=True);normal.image.colorspace_settings.name='Non-Color'
            convert=nodes.new('ShaderNodeNormalMap');convert.inputs['Strength'].default_value=.5
            material.node_tree.links.new(normal.outputs['Color'],convert.inputs['Color']);material.node_tree.links.new(convert.outputs['Normal'],shader.inputs['Normal'])
    for obj in list(bpy.data.objects):
        if obj.type in ['LIGHT','CAMERA'] or obj.name=='PreviewGround':bpy.data.objects.remove(obj,do_unlink=True)
    bpy.ops.mesh.primitive_plane_add(size=90,location=(0,0,-.04));ground=bpy.context.object;ground.name='PreviewGround';ground.data.materials.append(MATERIALS['concrete'])
    bpy.ops.object.light_add(type='SUN',location=(0,0,30));sun=bpy.context.object;sun.data.energy=3;sun.rotation_euler=(.5,-.4,-.7);sun.data.angle=.08
    bpy.ops.object.camera_add(location=(36,43,32));camera=bpy.context.object
    camera.rotation_euler=(Vector((-3,0,1))-camera.location).to_track_quat('-Z','Y').to_euler();camera.data.type='ORTHO';camera.data.ortho_scale=92
    if closeup:
        target=bpy.data.objects.get('Block_010')
        if target is None:target=next(obj for obj in bpy.data.objects if obj.name.startswith('Block_'))
        for obj in bpy.data.objects:
            if obj.type=='MESH' and obj.name.startswith('LOD') and obj.parent!=target:obj.hide_render=True
        focus=target.location+Vector((0,0,1.5))
        camera.location=focus+Vector((8,9,6));camera.rotation_euler=(focus-camera.location).to_track_quat('-Z','Y').to_euler();camera.data.ortho_scale=11
    scene=bpy.context.scene;scene.camera=camera;scene.render.engine='CYCLES';scene.cycles.samples=32;scene.cycles.use_denoising=False
    scene.render.resolution_x=1400;scene.render.resolution_y=1000;scene.render.resolution_percentage=100
    scene.world=bpy.data.worlds.new('Sky');scene.world.use_nodes=True;scene.world.node_tree.nodes['Background'].inputs[0].default_value=(.35,.45,.6,1);scene.world.node_tree.nodes['Background'].inputs[1].default_value=.5
    scene.render.image_settings.file_format='PNG';scene.render.filepath=str(path);bpy.ops.render.render(write_still=True)


if __name__=='__main__':
    args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
    parser=argparse.ArgumentParser();parser.add_argument('--map',default='all');parser.add_argument('--preview',type=Path);parser.add_argument('--preview-only',action='store_true')
    options=parser.parse_args(args)
    ids=['junction','tidal','dry-channel','relay-yard'] if options.map=='all' else [options.map]
    if options.preview_only:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.gltf(filepath=str(WORK/(ids[-1]+'-hd.glb')))
        MATERIALS.update({style:bpy.data.materials['SL_'+style] for style in COLORS if 'SL_'+style in bpy.data.materials})
        preview(options.preview)
        preview(options.preview.with_name(options.preview.stem+'_Detail.png'),True)
        sys.exit(0)
    reports=[build(map_id) for map_id in ids]
    manifest_path=OUT/'manifest.json'
    if manifest_path.exists() and options.map!='all':
        prior=json.loads(manifest_path.read_text())['maps'];reports=[m for m in prior if m['map'] not in ids]+reports
    manifest={'version':1,'maps':reports}
    manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
    report_path=ROOT/'Docs/Quality/HighDetailModels.json';report_path.write_text(json.dumps(manifest,indent=2)+'\n')
    print('HIGH_DETAIL_REPORT',json.dumps([{k:v for k,v in report.items() if k!='blocks'} for report in reports]),flush=True)
    if options.preview:
        preview(options.preview)
        preview(options.preview.with_name(options.preview.stem+'_Detail.png'),True)
