"""Blender background entry point for the F9 snapshot format."""
import json
from pathlib import Path
import sys
import struct


def finish_materials(target, records):
    # Blender exports a lit graph. Explicitly preserve Unity unlit hair and opacity.
    path=Path(target)
    with path.open("rb") as stream:
        header=stream.read(20)
        size=struct.unpack_from("<I",header,12)[0]
        doc=json.loads(stream.read(size))
        tail=stream.read()
    for mat in doc.get("materials",[]):
        r=records.get(mat.get("name","").split(".")[0])
        if not r:
            continue
        pbr=mat.setdefault("pbrMetallicRoughness",{})
        if r.get("portableUnlit"):
            ext=mat.setdefault("extensions",{})
            ext.pop("KHR_materials_specular",None)
            ext["KHR_materials_unlit"]={}
            used=doc.setdefault("extensionsUsed",[])
            if "KHR_materials_unlit" not in used:
                used.append("KHR_materials_unlit")
            pbr.update(metallicFactor=0,roughnessFactor=1)
        if r.get("alphaMode")=="OPAQUE":
            mat["alphaMode"]="OPAQUE"
            mat.pop("alphaCutoff",None)
            mat["doubleSided"]=True
            if "baseColorFactor" in pbr:
                pbr["baseColorFactor"][3]=1
    data=json.dumps(doc,separators=(",",":")).encode()
    data+=b" "*(-len(data)%4)
    with path.open("wb") as stream:
        stream.write(struct.pack("<4sIII4s",b"glTF",2,20+len(data)+len(tail),len(data),b"JSON"))
        stream.write(data)
        stream.write(tail)

import bpy


def main():
    directory, target, white = sys.argv[sys.argv.index("--")+1:]
    directory=Path(directory)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    info=json.loads((directory/"manifest.json").read_text(encoding="utf-8-sig"))
    for filename in info["models"]:
        bpy.ops.wm.obj_import(filepath=str(directory/filename),forward_axis="NEGATIVE_Z",up_axis="Y")
    if white=="1":
        material=bpy.data.materials.new("White model")
        material.diffuse_color=(.72,.72,.72,1)
        for obj in bpy.context.scene.objects:
            if obj.type=="MESH":
                obj.data.materials.clear()
                obj.data.materials.append(material)
                for face in obj.data.polygons:
                    face.material_index=0
    else:
        by_name={m["id"]:m for m in info["materials"]}
        for material in bpy.data.materials:
            record=by_name.get(material.name.split(".")[0])
            if not record or not material.use_nodes:
                continue
            nodes=material.node_tree.nodes
            links=material.node_tree.links
            shader=next((n for n in nodes if n.type=="BSDF_PRINCIPLED"),None)
            if not shader:
                continue
            skin=record["shader"].casefold().startswith("alloy/human/skin")
            if "portableSpecStrength" in record or skin:
                for name in ("Metallic","Normal","Roughness","Specular Tint","Specular IOR Level"):
                    for link in list(shader.inputs[name].links):
                        links.remove(link)
                shader.inputs["Metallic"].default_value=0
                shader.inputs["Specular Tint"].default_value=(1,1,1,1)
            color=shader.inputs["Base Color"]
            alpha=shader.inputs["Alpha"]

            def texture(path, socket, data=False, mapping=None):
                if not path:
                    return None
                resolved=(directory/path).resolve()
                if not resolved.is_relative_to(directory.resolve()) or not resolved.is_file():
                    return None
                node=nodes.new("ShaderNodeTexImage")
                node.image=bpy.data.images.load(str(resolved),check_existing=True)
                if data:
                    node.image.colorspace_settings.name="Non-Color"
                if mapping:
                    uv=nodes.new("ShaderNodeTexCoord")
                    transform=nodes.new("ShaderNodeMapping")
                    transform.inputs["Scale"].default_value=(*mapping.get("scale",[1,1]),1)
                    transform.inputs["Location"].default_value=(*mapping.get("offset",[0,0]),0)
                    links.new(uv.outputs["UV"],transform.inputs["Vector"])
                    links.new(transform.outputs["Vector"],node.inputs["Vector"])
                if socket is not None:
                    links.new(node.outputs["Color"],socket)
                return node

            name=record.get("previewBaseMap")
            if name:
                main=record["textures"].get("_MainTex",{})
                mapping=main if main.get("scale",[1,1])!=[1,1] or main.get("offset",[0,0])!=[0,0] else None
                image=texture(name,color,mapping=mapping)
                if image:
                    if record.get("previewTintBaked"):
                        color.default_value=(1,1,1,1)
                    for link in list(alpha.links):
                        links.remove(link)
                    if record.get("alphaMode") in ("BLEND","MASK"):
                        links.new(image.outputs["Alpha"],alpha)
            if not alpha.is_linked:
                alpha.default_value=record.get("displayOpacity",1) if record.get("alphaMode")!="OPAQUE" else 1
            normal=texture(record.get("portableNormal"),None,data=True)
            if normal:
                node=nodes.new("ShaderNodeNormalMap")
                node.inputs["Strength"].default_value=1.0
                links.new(normal.outputs["Color"],node.inputs["Color"])
                links.new(node.outputs["Normal"],shader.inputs["Normal"])
            shader.inputs["Roughness"].default_value=min(1,max(0,record.get("portableGloss",.55)))
            texture(record.get("portableRoughness"),shader.inputs["Roughness"],data=True)
            texture(record.get("portableMetallic"),shader.inputs["Metallic"],data=True)
            spec=.32 if skin else record["parameters"].get("_Specular",record["parameters"].get("_Specularity",.45))
            shader.inputs["Specular IOR Level"].default_value=min(1,max(0,record.get("portableSpecStrength",spec)))
            texture(record.get("portableSpecular"),shader.inputs["Specular Tint"])
            ao=record.get("portableOcclusion")
            if ao:
                group=bpy.data.node_groups.get("glTF Material Output")
                if not group:
                    group=bpy.data.node_groups.new("glTF Material Output","ShaderNodeTree")
                    group.interface.new_socket(name="Occlusion",in_out="INPUT",socket_type="NodeSocketFloat")
                output=nodes.new("ShaderNodeGroup")
                output.node_tree=group
                texture(ao,output.inputs["Occlusion"],data=True)
            emission=record["textures"].get("_EmissionMap",{}).get("file")
            emission_color=record["colorParameters"].get("_EmissionColor")
            if emission and emission_color and max(emission_color[:3])>0:
                texture(emission,shader.inputs["Emission Color"])
                shader.inputs["Emission Strength"].default_value=max(emission_color[:3])
            material.use_backface_culling=False
    sys.path.insert(0,str(Path(__file__).parent))
    if (directory/"rig-1").is_dir():
        from rig import bind
        bind(directory)
    bpy.ops.export_scene.gltf(filepath=target,export_format="GLB",export_yup=True)
    if white!="1":
        finish_materials(target,by_name)


if __name__=="__main__":
    main()
