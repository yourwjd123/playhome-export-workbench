"""Prepare portable OBJ textures and material inputs for the GLB converter."""
import json
from pathlib import Path
import sys


from PIL import Image, ImageChops, ImageOps


def unit(x):
    return max(0.,min(1.,x))


def decode_normal(im):
    # GPU readback can encode Unity AG normals with sRGB green and linear alpha.
    r,g,b,a=im.split()
    sample=im.resize((32,32),Image.Resampling.NEAREST)
    means=[sum(c.getdata())/1024 for c in sample.split()]
    if a.getextrema()[0]<245 and 75<means[3]<180 and (means[0]>240 or means[2]>240 or
             (abs(means[0]-means[2])<5 and abs(means[1]-188)<18)):
        x,y=a,g
        if abs(means[1]-188)<18:
            y=g.point(lambda v:round(255*((v/255+.055)/1.055)**2.4) if v>10 else round(v/12.92))
    else:
        x,y=r,g
    return normal_xyz(x,y)


def normal_xyz(x,y):
    sq=[round(255*(v/127.5-1)**2) for v in range(256)]
    z=ImageChops.add(x.point(sq),y.point(sq)).point(lambda v:round(127.5*(1+(1-v/255)**.5)))
    return Image.merge("RGB",(x,y,z))


def prepare(directory):
    manifest=directory/"manifest.json"
    info=json.loads(manifest.read_text(encoding="utf-8-sig"))
    entries={}
    for row in info["materials"]:
        if not row["assigned"]:
            continue
        name=row["id"]
        entries[name]=row
        props=row["parameters"]
        colors=row["colorParameters"]
        maps=row["textures"]

        def img(*keys):
            for key in keys:
                file=maps.get(key,{}).get("file")
                if file and (directory/file).is_file():
                    return Image.open(directory/file).convert("RGBA")
            return None

        def save(im,label):
            path=f"textures/wb02_{name}_{label}.png"
            im.save(directory/path)
            return path

        def tint(im,mult,floor=0):
            channels=im.split()
            rgb=[channel.point(lambda v, gain=max(floor,float(factor)): min(255,round(v*gain)))
                 for channel,factor in zip(channels[:3],mult[:3])]
            return Image.merge("RGBA",(*rgb,channels[3]))

        file=row.get("previewBaseMap")
        shader=row["shader"].casefold()
        skin=shader.startswith("alloy/human/skin")
        group=(row["object"]+" "+row.get("renderer","")).casefold()
        hair="hair" in group or "hair/" in shader
        clothing="wears/" in group or "acceparent/" in group
        textile=clothing and any(k in group for k in ("denim","socks","panst","ovtop","overtop","cloth"))
        surface=skin and any(k in row["object"].lower() for k in ("_head","_body"))
        row["portableUnlit"]=hair and shader.startswith("unlit/")
        layer_mask=None
        if file and (directory/file).is_file():
            source=Image.open(directory/file).convert("RGBA")
            updated=False
            if "2layer" in shader and "_OverlapColor" in colors:
                if row["alphaMode"]=="OPAQUE":
                    source.putalpha(255)
                source=tint(source,colors.get("_MainColor",row["color"]))
                upper=img("_OverlapTex")
                if upper:
                    upper=tint(upper,colors["_OverlapColor"]).resize(source.size,Image.Resampling.BILINEAR)
                    gain=colors["_OverlapColor"][3]
                    upper.putalpha(upper.getchannel("A").point(lambda v:round(v*gain)))
                    layer_mask=upper.getchannel("A")
                    source=Image.alpha_composite(source,upper)
                updated=True
            elif row["portableUnlit"] and not row.get("previewTintBaked") and max(row["color"][:3])<.002:
                # Preserve strand contrast when an unlit shader has a zero placeholder tint.
                lut=[round(92*(v/255)**1.42) for v in range(256)]
                source=source.point(lut*3+list(range(256)))
                updated=True
            elif not row.get("previewTintBaked") and any(abs(x-1)>.002 for x in colors.get("_MainColor",row["color"])[:3]):
                floor=.18 if "hair" in group or "hair/" in shader else .09 if "socks" in group or "panst" in group else 0
                source=tint(source,colors.get("_MainColor",row["color"]),floor)
                updated=True
            if updated:
                row["previewBaseMap"]=save(source.convert("RGB") if row["alphaMode"]=="OPAQUE" else source,"base")
                row["previewTintBaked"]=True
        normal=None if skin and not surface else img("_BumpMap","_NormalMap")
        if normal:
            if surface:
                normal.thumbnail((2048,2048),Image.Resampling.NEAREST)
            nx,ny,_=decode_normal(normal).split()
            gain=max(-2,min(2,props.get("_BumpScale",1)))*(.42 if surface else 1)
            lut=[round(255*unit((128+(v-128)*gain)/255)) for v in range(256)]
            nx,ny=nx.point(lut),ny.point(lut)
            detail=img("_DetailNormalMap")
            if detail:
                dx,dy,_=decode_normal(detail).split()
                strength=min(.65,max(0,props.get("_DetailNormalMapScale",1)*.38*props.get("_DetailWeight",1)))
                sx,sy=maps["_DetailNormalMap"].get("scale",[1,1])
                def tile(channel):
                    w,h=nx.size
                    tw,th=max(1,round(w/max(1,min(64,sx)))),max(1,round(h/max(1,min(64,sy))))
                    part=channel.resize((tw,th),Image.Resampling.BILINEAR).point(lambda v:round(128+(v-128)*strength))
                    output=Image.new("L",nx.size)
                    for i in range(0,w,tw):
                        for j in range(0,h,th):
                            output.paste(part,(i,j))
                    return output
                nx=ImageChops.add(nx,tile(dx),offset=-128)
                ny=ImageChops.add(ny,tile(dy),offset=-128)
            row["portableNormal"]=save(normal_xyz(nx,ny),"normal")
        ao=None if skin else img("_OcclusionMap")
        spec_key=next((k for k in ("_SpecTex","_SpecGlossMap","_SpecularGlossTex","_MetallicGlossMap")
                       if maps.get(k,{}).get("file")),None)
        spec=img(spec_key) if spec_key and (not skin or surface) else None
        if not ao and spec_key=="_SpecTex" and spec and not skin:
            ao=spec.getchannel("G")
        if ao:
            weight=unit(props.get("_OcclusionStrength",props.get("_Occlusion",1)))
            channel=ao if ao.mode=="L" else ao.getchannel("G")
            row["portableOcclusion"]=save(channel.point(lambda v:round(255-(255-v)*weight)),"ao")
        row["portableGloss"]=max(.3,min(.79,props.get("_Roughness",.48))) if skin else props.get("_Roughness",1-props.get("_Gloss",props.get("_Glossiness",.35)))
        floor=.48 if textile else .29 if clothing else 0
        row["portableGloss"]=max(floor,unit(row["portableGloss"]))
        strength=props.get("_Specular",props.get("_Specularity",.45))
        tint_color=colors.get("_SpecularColor",colors.get("_SpecColor",[1,1,1]))
        if skin:
            strength=.32
        elif clothing:
            strength=min(.28 if textile else .4,strength,max(tint_color[:3]))
        if hair:
            strength=0 if row["portableUnlit"] else min(.19,strength)
            row["portableGloss"]=max(.49,row["portableGloss"])
        if surface:
            # Approximate sheen using the captured gloss distribution. Wetness itself is unknown.
            dry=row["portableGloss"]
            wet=max(.16,min(dry,props.get("_WetRoughness",dry)))
            strength=.42*unit(props.get("_Specularity",1))
            row["portableGloss"]=max(.24,dry*.76+wet*.24)
            if spec:
                a=spec.getchannel("A")
                b=spec.getchannel("B")
                patches=ImageChops.add(a.point(lambda v:round(.46*(255-v))),b.point(lambda v:round(.54*v)))
                rough=ImageChops.subtract(a.point(lambda v:round(255*dry*(.70+.30*v/255))),
                                          patches.point(lambda v:round((dry-wet)*(.10*255+.55*v))))
                row["portableRoughness"]=save(rough.point(lambda v:max(56,v)),"roughness")
        elif layer_mask is not None:
            base=unit(1-props.get("_Gloss",.5))
            over=unit(1-props.get("_OverlapGloss",1-base))
            row["portableRoughness"]=save(layer_mask.point(lambda v:round(max(floor*255,base*(255-v)+over*v))),"roughness")
            strength=(strength+props.get("_OverlapSpecular",strength))/2
        elif spec:
            rough=spec.getchannel("A")
            if spec_key!="_SpecTex":
                scale=unit(props.get("_GlossMapScale",props.get("_Gloss",1)))
                rough=rough.point(lambda v:round(255-v*scale))
            row["portableRoughness"]=save(rough.point(lambda v:max(round(floor*255),v)),"roughness")
            if spec_key in ("_SpecTex","_MetallicGlossMap"):
                metal=unit(props.get("_Metal",props.get("_Metallic",1)))
                row["portableMetallic"]=save(spec.getchannel("R").point(lambda v:round(v*metal)),"metallic")
            else:
                row["portableSpecular"]=save(spec.convert("RGB"),"specular")
        row["portableSpecStrength"]=unit(strength)
    manifest.write_text(json.dumps(info,ensure_ascii=False),encoding="utf8")
    mtl=directory/"materials.mtl"
    if mtl.is_file():
        output=[]
        material=None
        def supplements(row):
            if not row:
                return []
            if row.get("portableUnlit"):
                return ["illum 1","Ks 0 0 0"]
            ks=.08*row["portableSpecStrength"]
            ns=max(1,min(1000,2/max(.1,row["portableGloss"])**4-2))
            extra=["illum 2",f"Ks {ks:.5f} {ks:.5f} {ks:.5f}",f"Ns {ns:.2f}"]
            if row.get("portableNormal"):
                return extra+["map_Bump "+row["portableNormal"]]
            return extra
        for line in mtl.read_text(encoding="utf-8-sig").splitlines():
            if line.startswith("newmtl "):
                output.extend(supplements(material))
                material=entries.get(line[7:].strip())
            elif material and line.startswith("map_Kd ") and material.get("previewBaseMap"):
                main=material["textures"].get("_MainTex",{})
                scale=main.get("scale",[1,1])
                offset=main.get("offset",[0,0])
                options=f"-s {scale[0]} {scale[1]} 1 -o {offset[0]} {offset[1]} 0 " if scale!=[1,1] or offset!=[0,0] else ""
                line="map_Kd "+options+material["previewBaseMap"]
            elif material and line.startswith("Kd ") and material.get("previewTintBaked"):
                line="Kd 1 1 1"
            elif material and (material.get("portableNormal") or material["shader"].casefold().startswith("alloy/human/skin")) and line.lower().startswith(("map_bump ","bump ")):
                continue
            output.append(line)
        output.extend(supplements(material))
        mtl.write_text("\n".join(output)+"\n",encoding="utf8")
