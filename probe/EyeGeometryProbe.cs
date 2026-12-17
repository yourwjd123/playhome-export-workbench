using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

public sealed class EyeGeometryProbe : MonoBehaviour
{
    private const int FrameCount = 8;
    private const float Interval = 0.3f;
    private static bool running;

    public static void StartCapture(string exportRoot, Action<string> log)
    {
        if (running)
            return;
        var probe = new GameObject("PlayHomeEyeGeometryProbe").AddComponent<EyeGeometryProbe>();
        running = true;
        probe.StartCoroutine(probe.Capture(exportRoot, log));
    }

    private IEnumerator Capture(string exportRoot, Action<string> log)
    {
        string directory = Path.Combine(exportRoot, "PlayHome-EyeProbe-" +
            DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(directory);
            for (int i = 0; i < FrameCount; i++)
            {
                if (i > 0)
                {
                    float next = Time.realtimeSinceStartup + Interval;
                    while (Time.realtimeSinceStartup < next)
                        yield return null;
                }
                yield return new WaitForEndOfFrame();
                try { CaptureFrame(directory, i + 1); }
                catch (Exception ex)
                {
                    log("eyeProbe frame=" + (i + 1) + " error=" + ex);
                    File.AppendAllText(Path.Combine(directory, "errors.txt"), ex + Environment.NewLine);
                }
            }
            File.WriteAllText(Path.Combine(directory, "finished.txt"),
                "Attempted frames: " + FrameCount + Environment.NewLine +
                "Check errors.txt and frame TSV error rows for partial captures.");
            log("eyeProbe finished=" + directory);
        }
        finally
        {
            running = false;
            Destroy(gameObject);
        }
    }

    private static void CaptureFrame(string directory, int index)
    {
        string prefix = Path.Combine(directory, "frame-" + index.ToString("00", CultureInfo.InvariantCulture));
        string screenshotError = null;
        try { SaveScreenshot(prefix + ".png"); }
        catch (Exception ex) { screenshotError = ex.Message; }
        using (var writer = new StreamWriter(prefix + ".tsv"))
        {
            Row(writer, "frame", Time.frameCount, Time.realtimeSinceStartup, Application.unityVersion);
            if (screenshotError != null)
                Row(writer, "error", "screenshot", screenshotError);
            var humans = UnityEngine.Object.FindObjectsOfType<Human>();
            Row(writer, "humans", humans.Length);
            foreach (var human in humans)
            {
                var root = human.transform;
                Row(writer, "human", human.GetInstanceID(), root.name);
                Row(writer, "rootLocalToWorld", Matrix(root.localToWorldMatrix));
                foreach (var renderer in human.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (!renderer.enabled || renderer.sharedMesh == null || !Relevant(renderer.name))
                        continue;
                    string path = NodePath(root, renderer.transform);
                    try { Describe(writer, root, renderer, path); }
                    catch (Exception ex) { Row(writer, "error", path, ex.Message); }
                }
            }
        }
    }

    private static bool Relevant(string name)
    {
        name = name.ToLowerInvariant();
        return name.Contains("head") || name.Contains("eye") || name.Contains("matuge") ||
            name.Contains("mayuge") || name.Contains("body");
    }

    private static void SaveScreenshot(string path)
    {
        var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        try
        {
            image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            image.Apply();
            byte[] png = image.EncodeToPNG();
            if (png == null || png.Length == 0)
                throw new IOException("Screenshot PNG is empty.");
            File.WriteAllBytes(path, png);
        }
        finally { Destroy(image); }
    }

    private static void Describe(StreamWriter writer, Transform root, SkinnedMeshRenderer renderer, string path)
    {
        var source = renderer.sharedMesh;
        var baked = new Mesh();
        try
        {
            renderer.BakeMesh(baked);
            var directToRoot = root.worldToLocalMatrix * renderer.localToWorldMatrix;
            var bones = renderer.bones;
            var bind = source.bindposes;
            var sourceVertices = source.vertices;
            var bakedVertices = baked.vertices;
            var weights = source.boneWeights;
            Row(writer, "mesh", path, sourceVertices.Length, bakedVertices.Length, bones.Length, source.blendShapeCount);
            Row(writer, "rendererToRoot", Matrix(directToRoot));
            var exportToRoot = CharacterBridgeProbe.Snapshot.BakedMeshToRoot(root, renderer);
            Row(writer, "exportToRoot", Matrix(exportToRoot));
            Row(writer, "transformToRoot", Matrix(root.worldToLocalMatrix * renderer.transform.localToWorldMatrix));
            Row(writer, "rendererLocalScale", Vector(renderer.transform.localScale));
            for (int i = 0; i < source.blendShapeCount; i++)
                Row(writer, "shape", i, source.GetBlendShapeName(i), renderer.GetBlendShapeWeight(i));

            var skinToRoot = new Matrix4x4[bones.Length];
            bool compareSkin = source.blendShapeCount == 0 && weights.Length == sourceVertices.Length &&
                bind.Length == bones.Length && bakedVertices.Length == sourceVertices.Length;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null || i >= bind.Length)
                {
                    compareSkin = false;
                    Row(writer, "missingBoneOrBindPose", i);
                    continue;
                }
                var boneToRoot = root.worldToLocalMatrix * bones[i].localToWorldMatrix;
                skinToRoot[i] = boneToRoot * bind[i];
                Row(writer, "bone", i, NodePath(root, bones[i]), Vector(bones[i].localPosition),
                    Vector(bones[i].localScale), Matrix(boneToRoot), Matrix(bind[i]));
            }

            bool readablePair = sourceVertices.Length == bakedVertices.Length;
            for (int i = 0; i < bakedVertices.Length; i++)
            {
                Vector3 position = directToRoot.MultiplyPoint3x4(bakedVertices[i]);
                if (compareSkin)
                {
                    Vector3 predicted = Skin(sourceVertices[i], weights[i], skinToRoot);
                    Row(writer, "vertex", i, Vector(sourceVertices[i]), Vector(bakedVertices[i]),
                        Vector(position), Vector(predicted), (position - predicted).magnitude,
                        Vector(exportToRoot.MultiplyPoint3x4(bakedVertices[i])),
                        (exportToRoot.MultiplyPoint3x4(bakedVertices[i]) - predicted).magnitude);
                }
                else
                {
                    Row(writer, "vertex", i, readablePair ? Vector(sourceVertices[i]) : "",
                        Vector(bakedVertices[i]), Vector(position), "", "",
                        Vector(exportToRoot.MultiplyPoint3x4(bakedVertices[i])));
                }
            }
            Row(writer, "endMesh", path);
        }
        finally { Destroy(baked); }
    }

    private static Vector3 Skin(Vector3 v, BoneWeight weight, Matrix4x4[] matrices)
    {
        return Influence(v, matrices, weight.boneIndex0, weight.weight0) +
            Influence(v, matrices, weight.boneIndex1, weight.weight1) +
            Influence(v, matrices, weight.boneIndex2, weight.weight2) +
            Influence(v, matrices, weight.boneIndex3, weight.weight3);
    }

    private static Vector3 Influence(Vector3 v, Matrix4x4[] matrices, int index, float weight)
    {
        if (weight == 0)
            return Vector3.zero;
        return matrices[index].MultiplyPoint3x4(v) * weight;
    }

    private static string NodePath(Transform root, Transform node)
    {
        string path = node.name;
        for (var parent = node.parent; parent != null && parent != root; parent = parent.parent)
            path = parent.name + "/" + path;
        return path;
    }

    private static string Matrix(Matrix4x4 value)
    {
        var fields = new string[16];
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 4; col++)
                fields[row * 4 + col] = value[row, col].ToString("R", CultureInfo.InvariantCulture);
        return string.Join(" ", fields);
    }

    private static string Vector(Vector3 value)
    {
        return string.Format(CultureInfo.InvariantCulture, "{0:R} {1:R} {2:R}", value.x, value.y, value.z);
    }

    private static void Row(StreamWriter writer, params object[] fields)
    {
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0)
                writer.Write('\t');
            writer.Write(Convert.ToString(fields[i], CultureInfo.InvariantCulture)
                .Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
        }
        writer.WriteLine();
    }
}
