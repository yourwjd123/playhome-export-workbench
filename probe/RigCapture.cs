using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using UnityEngine;

internal sealed class RigCapture
{
    readonly Transform root;
    readonly string folder;
    readonly StringBuilder report;
    readonly HashSet<int> seen = new HashSet<int>();
    static int Id(Transform t) { return t == null ? 0 : t.GetInstanceID(); }
    static string Matrix(Matrix4x4 m) {
        StringBuilder s=new StringBuilder();
        for(int i=0;i<16;i++) s.Append(" ").Append(m[i/4,i%4].ToString("R",CultureInfo.InvariantCulture));
        return s.ToString();
    }
    public RigCapture(Transform t,string dir,int n,StringBuilder log) {
        root=t; report=log;
        folder=Directory.CreateDirectory(Path.Combine(dir,"rig-"+n)).FullName;
        report.AppendLine("rig="+n+" root="+Id(root));
    }
    void Node(Transform t) {
        if(t==null || !seen.Add(Id(t))) return;
        Transform parent=t==root ? null : t.parent;
        Node(parent);
        report.AppendLine("node "+Id(t)+" "+Id(parent)+Matrix(root.worldToLocalMatrix*t.localToWorldMatrix)+" "+t.name.Replace('\n',' ').Replace('\r',' '));
    }
    public void Record(Renderer renderer,int offset) {
        try {
            Node(renderer.transform);
            report.AppendLine("renderer "+offset+" "+Id(renderer.transform)+" "+renderer.name);
            SkinnedMeshRenderer skin=renderer as SkinnedMeshRenderer;
            if(skin==null) return;
            Mesh mesh=skin.sharedMesh;
            Transform[] bones=skin.bones;
            Matrix4x4[] bind=mesh.bindposes;
            BoneWeight[] weights=mesh.boneWeights;
            Node(skin.rootBone);
            report.AppendLine("skin "+offset+" root="+Id(skin.rootBone)+" vertices="+mesh.vertexCount+" weights="+weights.Length+" bones="+bones.Length+" bind="+bind.Length);
            for(int i=0;i<bones.Length;i++){
                Node(bones[i]);
                report.AppendLine("joint "+offset+" "+i+" "+Id(bones[i])+(i<bind.Length ? Matrix(bind[i]) : " missing"));
            }
            int invalid=0;
            // Little-endian records in source vertex order: four int32 slots, four float32 weights.
            using(BinaryWriter w=new BinaryWriter(File.Create(Path.Combine(folder,offset+".weights")))){
                foreach(BoneWeight b in weights){
                    w.Write(b.boneIndex0);w.Write(b.boneIndex1);w.Write(b.boneIndex2);w.Write(b.boneIndex3);
                    w.Write(b.weight0);w.Write(b.weight1);w.Write(b.weight2);w.Write(b.weight3);
                    float sum=b.weight0+b.weight1+b.weight2+b.weight3;
                    if(!(Math.Abs(sum-1)<.001f) || Bad(bones,b.boneIndex0,b.weight0) || Bad(bones,b.boneIndex1,b.weight1)
                       || Bad(bones,b.boneIndex2,b.weight2) || Bad(bones,b.boneIndex3,b.weight3)) invalid++;
                }
            }
            report.AppendLine("weightCheck "+offset+" invalid="+invalid);
        } catch(Exception e){report.AppendLine("rigError "+offset+" "+e.Message);}
    }
    static bool Bad(Transform[] bones,int i,float w){
        return w<0 || (w>0 && (i<0 || i>=bones.Length || bones[i]==null));
    }
}
