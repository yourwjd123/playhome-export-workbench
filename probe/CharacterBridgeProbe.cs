using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using IllusionPlugin;
using UnityEngine;

public sealed class CharacterBridgeProbe : IPlugin
{
    public string Name { get { return "Character Bridge Probe"; } }
    private static string ExportRoot {
        get {
            string plugins = Path.GetDirectoryName(typeof(CharacterBridgeProbe).Assembly.Location);
            string config = Path.Combine(plugins, "CharacterBridgeProbe.output.txt");
            string path = File.Exists(config) ? File.ReadAllText(config).Trim().TrimStart('\uFEFF') : "";
            return Path.IsPathRooted(path) ? path : Path.Combine(Path.Combine(Application.dataPath, ".."), "CharacterBridgeOutput");
        }
    }

    public string Version { get { return "0.10.0"; } }

    public void OnApplicationStart() { }
    public void OnApplicationQuit() { }
    public void OnLevelWasLoaded(int level) { }
    public void OnFixedUpdate() { }

    public void OnLevelWasInitialized(int level)
    {
        Write("probe=" + Version + " level=" + level + " unity=" + Application.unityVersion +
            " graphics=" + SystemInfo.graphicsDeviceVersion);
    }

    public void OnUpdate()
    {
        if (Input.GetKeyDown(KeyCode.F8))
            EyeGeometryProbe.StartCapture(ExportRoot, Write);

        bool rig = Input.GetKeyDown(KeyCode.F7);
        bool export = rig || Input.GetKeyDown(KeyCode.F9);
        if (export || Input.GetKeyDown(KeyCode.F10))
        {
            var probe = new GameObject("CharacterBridgeProbe").AddComponent<Snapshot>();
            probe.StartCoroutine(probe.Capture(export,rig));
        }
    }

    private static void Write(string message)
    {
        var file = Path.Combine(Path.GetTempPath(), "PlayHome-CharacterBridge-Probe.log");
        File.AppendAllText(file, DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
    }

    public sealed class Snapshot : MonoBehaviour
    {
        public IEnumerator Capture(bool export,bool rig)
        {
            yield return new WaitForEndOfFrame();
            try
            {
                var report = new StringBuilder();
                var characters = UnityEngine.Object.FindObjectsOfType<Human>();
                report.AppendLine("capture humans=" + characters.Length);
                string directory = export && characters.Length > 0
                    ? Directory.CreateDirectory(Path.Combine(ExportRoot,
                        (rig ? "PlayHome-Rig-" : "PlayHome-OBJ-") + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"))).FullName : null;
                int characterIndex = 0;
                var materials = directory == null ? null : new MaterialExport(directory, report);
                foreach (var character in characters)
                {
                    characterIndex++;
                    var root = character.transform;
                    RigCapture data = rig ? new RigCapture(root,directory,characterIndex,report) : null;
                    foreach (var node in character.GetComponentsInChildren<Transform>(false))
                    {
                        if (node.name.EndsWith("_N_height", StringComparison.OrdinalIgnoreCase))
                            report.AppendLine("heightNode=" + node.name + " localPosition=" +
                                VectorText(node.localPosition) + " localScale=" + VectorText(node.localScale));
                    }
                    string file = directory == null ? null : Path.Combine(directory, "character-" + characterIndex + ".obj");
                    using (var writer = file == null ? null : new StreamWriter(file, false, new UTF8Encoding(false)))
                    {
                        if (writer != null)
                            writer.WriteLine("mtllib materials.mtl");
                        int offset = 1;
                        foreach (var renderer in character.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                        {
                            if (!renderer.enabled || renderer.sharedMesh == null)
                                continue;
                            if(data!=null) data.Record(renderer,offset);
                            try { Describe(report, root, renderer, writer, materials, ref offset); }
                            catch (Exception ex) { report.AppendLine(renderer.name + " error=" + ex.Message); }
                        }
                        if (writer != null)
                        {
                            foreach (var renderer in character.GetComponentsInChildren<MeshRenderer>(false))
                            {
                                var filter = renderer.GetComponent<MeshFilter>();
                                if (!renderer.enabled || filter == null || filter.sharedMesh == null)
                                    continue;
                                if(data!=null) data.Record(renderer,offset);
                                try { WriteObj(writer, filter.sharedMesh, root.worldToLocalMatrix * renderer.localToWorldMatrix,
                                    renderer, root, materials, ref offset); }
                                catch (Exception ex) { report.AppendLine(renderer.name + " error=" + ex.Message); }
                            }
                        }
                    }
                    if (file != null)
                    {
                        report.AppendLine("obj=" + file);
                        try
                        {
                            string appearance = Path.ChangeExtension(file, ".appearance.json");
                            File.WriteAllText(appearance, CharacterAppearance.Encode(character.customParam));
                            report.AppendLine("appearance=" + appearance);
                        }
                        catch (Exception ex) { report.AppendLine("appearance error=" + ex.Message); }
                    }
                }
                if (directory != null)
                {
                    materials.Save(characterIndex);
                    File.WriteAllText(Path.Combine(directory, "capture.txt"), report.ToString());
                }
                Write(report.ToString());
            }
            catch (Exception ex) { Write("capture error=" + ex); }
            finally { Destroy(gameObject); }
        }

        private static void Describe(StringBuilder report, Transform root, SkinnedMeshRenderer renderer,
            StreamWriter writer, MaterialExport materials, ref int offset)
        {
            var mesh = renderer.sharedMesh;
            var baked = new Mesh();
            try
            {
                renderer.BakeMesh(baked);
                int weights = 17;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                    weights = Mix(weights, renderer.GetBlendShapeWeight(i));
                int bones = 17;
                foreach (var bone in renderer.bones)
                {
                    if (bone == null)
                        continue;
                    bones = Mix(Mix(bones, bone.localPosition), bone.localScale);
                    var q = bone.localRotation;
                    bones = Mix(Mix(Mix(Mix(bones, q.x), q.y), q.z), q.w);
                }
                string path = renderer.name;
                for (var parent = renderer.transform.parent; parent != null && parent != root; parent = parent.parent)
                    path = parent.name + "/" + path;
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0} verts={1} bakedVerts={2} submeshes={3} bones={4} shapes={5} source={6:X8} baked={7:X8} pose={8:X8} shapeWeights={9:X8}",
                    path, mesh.vertexCount, baked.vertexCount, mesh.subMeshCount, renderer.bones.Length,
                    mesh.blendShapeCount, Hash(mesh.vertices), Hash(baked.vertices), bones, weights));
                var toRoot = root.worldToLocalMatrix * renderer.localToWorldMatrix;
                if (renderer.name == "cf_O_head" || renderer.name == "cf_O_body_00" || renderer.name == "O_body_a")
                {
                    report.AppendLine("transform=" + renderer.name + " origin=" + VectorText(toRoot.MultiplyPoint3x4(Vector3.zero)) +
                        " axisX=" + VectorText(toRoot.MultiplyVector(Vector3.right)) +
                        " axisY=" + VectorText(toRoot.MultiplyVector(Vector3.up)) +
                        " axisZ=" + VectorText(toRoot.MultiplyVector(Vector3.forward)));
                }
                if (writer != null)
                    WriteObj(writer, baked, BakedMeshToRoot(root, renderer), renderer, root, materials, ref offset);
            }
            finally { Destroy(baked); }
        }

        internal static Matrix4x4 BakedMeshToRoot(Transform root, SkinnedMeshRenderer renderer)
        {
            // Unity 5.5 BakeMesh has already applied the renderer's world scale.
            var bakedToWorld = renderer.localToWorldMatrix;
            for (int column = 0; column < 3; column++)
            {
                var axis = new Vector3(bakedToWorld[0, column], bakedToWorld[1, column], bakedToWorld[2, column]);
                float length = axis.magnitude;
                if (length <= Mathf.Epsilon)
                    throw new InvalidOperationException("Cannot export a baked mesh with a collapsed transform axis.");
                for (int row = 0; row < 3; row++)
                    bakedToWorld[row, column] /= length;
            }
            return root.worldToLocalMatrix * bakedToWorld;
        }

        private static string VectorText(Vector3 v)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:R} {1:R} {2:R}", v.x, v.y, v.z);
        }

        private static void WriteObj(StreamWriter writer, Mesh mesh, Matrix4x4 toRoot, Renderer renderer,
            Transform root, MaterialExport materials, ref int offset)
        {
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            var triangles = new int[mesh.subMeshCount][];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = mesh.GetTriangles(i);
            var normalMatrix = toRoot.inverse.transpose;
            bool reverse = Vector3.Dot(Vector3.Cross(toRoot.MultiplyVector(Vector3.right),
                toRoot.MultiplyVector(Vector3.up)), toRoot.MultiplyVector(Vector3.forward)) >= 0;
            string objectName = renderer.name.Replace(' ', '_').Replace('\r', '_').Replace('\n', '_') + "_" + offset;
            var slots = renderer.sharedMaterials;
            string firstShader = slots.Length == 0 || slots[0] == null || slots[0].shader == null
                ? "" : slots[0].shader.name;
            float surfaceOffset = MaterialExport.ObjSurfaceOffset(renderer.name, firstShader);
            writer.WriteLine("o " + objectName);
            if (surfaceOffset != 0f)
                writer.WriteLine("# PlayHome decal surface offset " + MaterialExport.Number(surfaceOffset));
            for (int i = 0; i < vertices.Length; i++)
            {
                var normal = i < normals.Length ? normalMatrix.MultiplyVector(normals[i]).normalized : Vector3.zero;
                var point = toRoot.MultiplyPoint3x4(vertices[i]) + normal * surfaceOffset;
                point.z = -point.z;
                writer.WriteLine("v " + VectorText(point));
                normal.z = -normal.z;
                writer.WriteLine("vn " + VectorText(normal));
                var texcoord = i < uv.Length ? uv[i] : Vector2.zero;
                writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "vt {0:R} {1:R}", texcoord.x, texcoord.y));
            }
            for (int submesh = 0; submesh < triangles.Length; submesh++)
            {
                writer.WriteLine("g " + objectName + "_" + submesh);
                string materialId = materials.AddSlot(renderer, root, objectName, submesh, slots, true);
                writer.WriteLine("usemtl " + materialId);
                int[] indices = triangles[submesh];
                for (int i = 0; i < indices.Length; i += 3)
                    writer.WriteLine("f " + FaceIndex(offset + indices[i]) + " " +
                        FaceIndex(offset + indices[i + (reverse ? 2 : 1)]) + " " +
                        FaceIndex(offset + indices[i + (reverse ? 1 : 2)]));
            }
            offset += vertices.Length;
            materials.AddExtraSlots(renderer, root, objectName, slots, triangles.Length);
        }

        private static string FaceIndex(int index)
        {
            string value = index.ToString(CultureInfo.InvariantCulture);
            return value + "/" + value + "/" + value;
        }

        private static int Mix(int hash, float value)
        {
            return unchecked(hash * 31 + value.GetHashCode());
        }

        private static int Mix(int hash, Vector3 value)
        {
            return Mix(Mix(Mix(hash, value.x), value.y), value.z);
        }

        private static int Hash(Vector3[] vertices)
        {
            int hash = 17;
            foreach (var vertex in vertices)
                hash = Mix(hash, vertex);
            return hash;
        }
    }
}
