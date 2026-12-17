using UnityEngine;
using UnityEditor;
using System.IO;
using System.Reflection;

[CustomEditor(typeof(Transform))]
public class DustMaker : Editor
{
    private static bool paintMode = false;
    private static float dustSize = 0.018f;
    private static int particlesPerStamp = 5;
    private static float brushSpacing = 0.06f;
    private static Vector3 lastPaintPos = Vector3.positiveInfinity;
    private static MethodInfo intersectRayMeshMethod;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        GUILayout.Space(10);
        paintMode = GUILayout.Toggle(paintMode, "Enable Dust Painter (Shift + Drag)", "Button", GUILayout.Height(30));

        if (paintMode)
        {
            dustSize = EditorGUILayout.Slider("Dust Size", dustSize, 0.003f, 0.08f);
            particlesPerStamp = EditorGUILayout.IntSlider("Specks Per Stamp", particlesPerStamp, 1, 15);
            brushSpacing = EditorGUILayout.Slider("Drag Spacing", brushSpacing, 0.02f, 0.3f);

            if (GUILayout.Button("Clear All Dust", GUILayout.Height(24)))
            {
                ClearDust((Transform)target);
                SceneView.RepaintAll();
            }
        }
    }

    void OnSceneGUI()
    {
        if (!paintMode) return;

        Transform targetTransform = (Transform)target;
        Event e = Event.current;

        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        if (e.type == EventType.MouseUp && e.button == 0)
        {
            lastPaintPos = Vector3.positiveInfinity;
        }

        if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 && e.shift)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);

            if (RaycastTargetMeshes(ray, targetTransform, out RaycastHit hit))
            {
                if (e.type == EventType.MouseDown || Vector3.Distance(hit.point, lastPaintPos) >= brushSpacing)
                {
                    StampDust(hit.point, hit.normal, targetTransform);
                    lastPaintPos = hit.point;
                    SceneView.RepaintAll();
                }
                e.Use();
            }
        }
    }

    private bool RaycastTargetMeshes(Ray ray, Transform root, out RaycastHit bestHit)
    {
        bestHit = default;
        float closestDist = float.MaxValue;
        bool found = false;

        if (intersectRayMeshMethod == null)
        {
            intersectRayMeshMethod = typeof(HandleUtility).GetMethod(
                "IntersectRayMesh",
                BindingFlags.Static | BindingFlags.NonPublic
            );
        }

        MeshFilter[] meshFilters = root.GetComponentsInChildren<MeshFilter>();
        foreach (MeshFilter mf in meshFilters)
        {
            if (mf.sharedMesh == null || !mf.gameObject.activeInHierarchy) continue;

            object[] parameters = new object[] { ray, mf.sharedMesh, mf.transform.localToWorldMatrix, null };
            bool hit = (bool)intersectRayMeshMethod.Invoke(null, parameters);

            if (hit)
            {
                RaycastHit currentHit = (RaycastHit)parameters[3];
                if (currentHit.distance < closestDist)
                {
                    closestDist = currentHit.distance;
                    bestHit = currentHit;
                    found = true;
                }
            }
        }

        return found;
    }

    private void StampDust(Vector3 worldPos, Vector3 worldNormal, Transform parent)
    {
        DustHolder holder = GetOrCreateDustHolder(parent);
        Undo.RecordObject(holder, "Paint Dust");

        Transform holderTransform = holder.transform;
        Vector3 localBasePos = holderTransform.InverseTransformPoint(worldPos + worldNormal * 0.002f);
        Vector3 localNormal = holderTransform.InverseTransformDirection(worldNormal).normalized;

        Vector3 tangent = Vector3.Cross(localNormal, Vector3.up);
        if (tangent.sqrMagnitude < 0.001f) tangent = Vector3.Cross(localNormal, Vector3.right);
        tangent.Normalize();
        Vector3 bitangent = Vector3.Cross(localNormal, tangent);

        float spread = dustSize / Mathf.Max(0.001f, holderTransform.lossyScale.x) * 2.2f;

        for (int i = 0; i < particlesPerStamp; i++)
        {
            Vector2 randomCircle = Random.insideUnitCircle * spread;
            Vector3 offset = (tangent * randomCircle.x) + (bitangent * randomCircle.y) + (localNormal * Random.Range(0.0001f, 0.0004f));

            float sizeRoll = Random.value;
            float finalSize = sizeRoll > 0.85f ? dustSize * Random.Range(1.2f, 1.8f) : dustSize * Random.Range(0.35f, 0.95f);

            Color warmDust = new Color(0.95f, 0.89f, 0.76f, Random.Range(0.65f, 0.95f));
            Color brightMote = new Color(1.15f, 1.1f, 0.98f, Random.Range(0.75f, 1f));
            Color col = Color.Lerp(warmDust, brightMote, Random.value);

            holder.AddPoint(localBasePos + offset, finalSize, col);
        }

        EditorUtility.SetDirty(holder);
    }

    private DustHolder GetOrCreateDustHolder(Transform parent)
    {
        DustHolder existingHolder = parent.GetComponentInChildren<DustHolder>();
        if (existingHolder != null)
        {
            if (existingHolder.dustMaterial == null)
            {
                existingHolder.dustMaterial = GetOrCreateSunlitDustMaterial();
            }
            return existingHolder;
        }

        GameObject dustObj = new GameObject("SurfaceDust");
        Undo.RegisterCreatedObjectUndo(dustObj, "Create Surface Dust");
        dustObj.transform.SetParent(parent, false);
        dustObj.transform.localPosition = Vector3.zero;
        dustObj.transform.localRotation = Quaternion.identity;

        DustHolder holder = dustObj.AddComponent<DustHolder>();
        holder.dustMaterial = GetOrCreateSunlitDustMaterial();
        return holder;
    }

    private void ClearDust(Transform parent)
    {
        DustHolder[] holders = parent.GetComponentsInChildren<DustHolder>(true);
        foreach (DustHolder holder in holders)
        {
            Undo.RecordObject(holder, "Clear Dust");
            holder.ClearAll();
            Undo.DestroyObjectImmediate(holder.gameObject);
        }

        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform child = parent.GetChild(i);
            if (child.name == "SurfaceDust" || child.name == "DustSpot")
            {
                Undo.DestroyObjectImmediate(child.gameObject);
            }
        }
    }

    private Material GetOrCreateSunlitDustMaterial()
    {
        string folderPath = "Assets/Materials";
        if (!AssetDatabase.IsValidFolder(folderPath))
        {
            AssetDatabase.CreateFolder("Assets", "Materials");
        }

        string matPath = folderPath + "/SunlitDustMat.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat != null) return mat;

        int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float center = (size - 1) * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - center) / center;
                float ny = (y - center) / center;
                float angle = Mathf.Atan2(ny, nx);
                float wobble = 0.82f + 0.18f * Mathf.Sin(angle * 3f + 0.7f) * Mathf.Cos(angle * 2f - 0.4f);
                float dist = Mathf.Sqrt(nx * nx + ny * ny) / wobble;

                float core = Mathf.Clamp01(1f - dist * 1.5f);
                float softEdge = Mathf.Clamp01(1f - dist);
                float alpha = Mathf.Clamp01(core * 0.85f + softEdge * softEdge * 0.45f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        tex.Apply();

        string texPath = folderPath + "/SunlitDustTex.png";
        File.WriteAllBytes(texPath, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(texPath);

        TextureImporter importer = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (importer != null)
        {
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
        }

        Texture2D savedTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Transparent");

        mat = new Material(shader);
        mat.enableInstancing = true;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", savedTex);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", savedTex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(1.25f, 1.18f, 1.02f, 1f));
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 1f);
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 3000;

        AssetDatabase.CreateAsset(mat, matPath);
        AssetDatabase.SaveAssets();

        return mat;
    }
}
