using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using FloatBuffer = System.Collections.Generic.List<float>;
using Vec2List = System.Collections.Generic.List<UnityEngine.Vector2>;
using RayGrid = System.Collections.Generic.List<System.Collections.Generic.List<UnityEngine.Vector2>>;
using MeshFilterList = System.Collections.Generic.List<UnityEngine.MeshFilter>;
using DustHolderList = System.Collections.Generic.List<DustHolder>;
using CrackHolderList = System.Collections.Generic.List<CrackHolder>;

[CustomEditor(typeof(Transform))]
public class SurfacePainterEditor : Editor
{
    private static bool dustMode = false;
    private static float dustSize = 0.022f;
    private static int particlesPerStamp = 6;
    private static float brushSpacing = 0.045f;
    private static Vector3 lastPaintPos = Vector3.positiveInfinity;
    private static bool dustFalls = true;

    private static bool crackMode = false;
    private static float crackSize = 0.25f;
    private static int crackStyle = 0;

    private static MethodInfo intersectRayMeshMethod;

    private const float GRAVITY = 9.81f;
    private const float FALL_SPAWN_HEIGHT = 0.12f;
    private const int MAX_FALLING_PARTICLES = 200;

    private struct FallingParticle
    {
        public Vector3 position;
        public Vector3 velocity;
        public Vector3 spawnPos;
        public Vector3 spawnNormal;
        public float size;
        public Color color;
        public float rotation;
        public int variant;
        public Transform root;
        public DustHolder holder;
        public float aliveTime;
        public float maxAliveTime;
    }

    private static System.Collections.Generic.List<FallingParticle> fallingParticles
        = new System.Collections.Generic.List<FallingParticle>();
    private static double lastFallUpdateTime = 0;
    private static bool fallUpdateRegistered = false;
    private static bool undoCallbackRegistered = false;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        Transform t = (Transform)target;

        GUILayout.Space(8);
        bool newDust = GUILayout.Toggle(dustMode, "Enable 2K Dust Painter (Shift + Drag)", "Button", GUILayout.Height(28));
        if (newDust && !dustMode) crackMode = false;
        dustMode = newDust;

        if (dustMode)
        {
            dustSize = EditorGUILayout.Slider("Dust Size", dustSize, 0.004f, 0.09f);
            particlesPerStamp = EditorGUILayout.IntSlider("Specks Per Stamp", particlesPerStamp, 1, 18);
            brushSpacing = EditorGUILayout.Slider("Drag Spacing", brushSpacing, 0.015f, 0.25f);
            dustFalls = EditorGUILayout.Toggle("Dust Falls (Animated)", dustFalls);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Clear Dust", GUILayout.Height(22))) { ClearDust(t); SceneView.RepaintAll(); }
            if (GUILayout.Button("Regen 2K Dust", GUILayout.Height(22))) { RegenDust(t); SceneView.RepaintAll(); }
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(4);
        bool newCrack = GUILayout.Toggle(crackMode, "Enable 2K Crack Editor (Ctrl + Click)", "Button", GUILayout.Height(28));
        if (newCrack && !crackMode) dustMode = false;
        crackMode = newCrack;

        if (crackMode)
        {
            crackSize = EditorGUILayout.Slider("Crack Size", crackSize, 0.05f, 1.2f);
            crackStyle = EditorGUILayout.IntSlider("Crack Pattern (0-3)", crackStyle, 0, 3);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Undo Crack", GUILayout.Height(22))) { UndoCrack(t); SceneView.RepaintAll(); }
            if (GUILayout.Button("Clear Cracks", GUILayout.Height(22))) { ClearCracks(t); SceneView.RepaintAll(); }
            if (GUILayout.Button("Regen 2K Cracks", GUILayout.Height(22))) { RegenCracks(t); SceneView.RepaintAll(); }
            GUILayout.EndHorizontal();
        }
    }

    void OnSceneGUI()
    {
        if (!dustMode && !crackMode)
        {
            DrawFallingParticlesIfAny();
            return;
        }

        Transform t = (Transform)target;
        Event e = Event.current;
        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        if (e.type == EventType.MouseUp && e.button == 0) lastPaintPos = Vector3.positiveInfinity;

        if (dustMode && (e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 && e.shift)
        {
            if (RaycastMeshes(HandleUtility.GUIPointToWorldRay(e.mousePosition), t, out RaycastHit hit))
            {
                if (e.type == EventType.MouseDown || Vector3.Distance(hit.point, lastPaintPos) >= brushSpacing)
                {
                    StampDust(hit.point, hit.normal, t);
                    lastPaintPos = hit.point;
                    SceneView.RepaintAll();
                }
                e.Use();
            }
        }
        else if (crackMode && e.type == EventType.MouseDown && e.button == 0 && e.control)
        {
            if (RaycastMeshes(HandleUtility.GUIPointToWorldRay(e.mousePosition), t, out RaycastHit hit))
            {
                StampCrack(hit.point, hit.normal, t);
                SceneView.RepaintAll();
                e.Use();
            }
        }

        DrawFallingParticlesIfAny();
    }

    private static void DrawFallingParticlesIfAny()
    {
        if (fallingParticles.Count == 0) return;
        Camera cam = Camera.current;
        if (cam == null) return;

        Vector3 camFwd = cam.transform.forward;
        for (int i = 0; i < fallingParticles.Count; i++)
        {
            FallingParticle p = fallingParticles[i];
            float alpha = Mathf.Clamp01(1f - (p.aliveTime / p.maxAliveTime) * 0.6f);
            Color c = p.color;
            c.a *= alpha;
            Handles.color = c;
            Handles.DrawSolidDisc(p.position, camFwd, p.size * 0.65f);
        }
    }

    private static void EnsureUndoCallback()
    {
        if (!undoCallbackRegistered)
        {
            Undo.undoRedoPerformed += OnUndoRedo;
            undoCallbackRegistered = true;
        }
    }

    private static void OnUndoRedo()
    {
        fallingParticles.Clear();
        SceneView.RepaintAll();
    }

    private static void EnsureFallUpdate()
    {
        EnsureUndoCallback();
        if (!fallUpdateRegistered)
        {
            EditorApplication.update += FallUpdate;
            fallUpdateRegistered = true;
            lastFallUpdateTime = 0;
        }
    }

    private static void FallUpdate()
    {
        if (fallingParticles.Count == 0)
        {
            if (fallUpdateRegistered)
            {
                EditorApplication.update -= FallUpdate;
                fallUpdateRegistered = false;
                lastFallUpdateTime = 0;
            }
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        float dt = lastFallUpdateTime == 0 ? 0.016f : (float)(now - lastFallUpdateTime);
        lastFallUpdateTime = now;
        dt = Mathf.Min(dt, 0.05f);

        System.Collections.Generic.Dictionary<DustHolder, System.Collections.Generic.List<FallingParticle>> deposits
            = new System.Collections.Generic.Dictionary<DustHolder, System.Collections.Generic.List<FallingParticle>>();

        for (int i = fallingParticles.Count - 1; i >= 0; i--)
        {
            FallingParticle p = fallingParticles[i];
            p.aliveTime += dt;

            Vector3 gravDir = p.spawnNormal.y > 0.3f ? Vector3.down : -p.spawnNormal;
            p.velocity += gravDir * GRAVITY * dt;
            p.velocity *= (1f - 2.5f * dt);
            p.position += p.velocity * dt;

            float distToPlane = Vector3.Dot(p.position - p.spawnPos, p.spawnNormal);
            bool shouldLand = distToPlane < -0.002f || p.aliveTime > p.maxAliveTime;

            if (shouldLand)
            {
                DustHolder holder = p.holder;
                if (holder != null)
                {
                    if (!deposits.TryGetValue(holder, out var list))
                    {
                        list = new System.Collections.Generic.List<FallingParticle>();
                        deposits[holder] = list;
                    }
                    list.Add(p);
                }
                fallingParticles.RemoveAt(i);
            }
            else
            {
                fallingParticles[i] = p;
            }
        }

        foreach (var kvp in deposits)
        {
            DustHolder holder = kvp.Key;
            System.Collections.Generic.List<FallingParticle> particles = kvp.Value;

            Undo.RecordObject(holder, "Paint Dust");
            Transform ht = holder.transform;

            foreach (FallingParticle p in particles)
            {
                Vector3 landingPos = p.position;
                Vector3 landingNormal = p.spawnNormal;

                if (p.root != null)
                {
                    Ray landRay = new Ray(p.position + p.spawnNormal * 0.05f, -p.spawnNormal);
                    if (RaycastMeshes(landRay, p.root, 0.3f, out RaycastHit hit))
                    {
                        landingPos = hit.point;
                        landingNormal = hit.normal;
                    }
                    else
                    {
                        float d = Vector3.Dot(p.position - p.spawnPos, p.spawnNormal);
                        landingPos = p.position - p.spawnNormal * d;
                    }
                }

                Vector3 lPos = ht.InverseTransformPoint(landingPos + landingNormal * 0.00025f);
                Vector3 lNorm = ht.InverseTransformDirection(landingNormal).normalized;
                holder.AddPointWithNormal(lPos, lNorm, p.size, p.color, p.rotation, p.variant);
            }

            EditorUtility.SetDirty(holder);
        }

        SceneView.RepaintAll();
    }

    private static bool RaycastMeshes(Ray ray, Transform root, out RaycastHit bestHit)
    {
        return RaycastMeshes(ray, root, float.MaxValue, out bestHit);
    }

    private static bool RaycastMeshes(Ray ray, Transform root, float maxDistance, out RaycastHit bestHit)
    {
        bestHit = default;
        float closest = maxDistance;
        bool found = false;

        if (intersectRayMeshMethod == null)
            intersectRayMeshMethod = typeof(HandleUtility).GetMethod("IntersectRayMesh", BindingFlags.Static | BindingFlags.NonPublic);

        MeshFilterList filters = new MeshFilterList();
        root.GetComponentsInChildren(true, filters);

        for (int i = filters.Count - 1; i >= 0; i--)
        {
            MeshFilter mf = filters[i];
            if (mf.sharedMesh == null || !mf.gameObject.activeInHierarchy) continue;

            Array p = Array.CreateInstance(typeof(object), 4);
            p.SetValue(ray, 0); p.SetValue(mf.sharedMesh, 1); p.SetValue(mf.transform.localToWorldMatrix, 2); p.SetValue(null, 3);

            if ((bool)intersectRayMeshMethod.Invoke(null, (object[])p))
            {
                RaycastHit h = (RaycastHit)p.GetValue(3);
                if (h.distance < closest) { closest = h.distance; bestHit = h; found = true; }
            }
        }
        return found;
    }

    private static Color MakeDustColor()
    {
        Color[] palette =
        {
            new Color(1.12f, 1.05f, 0.92f),
            new Color(0.96f, 0.94f, 0.89f),
            new Color(0.60f, 0.56f, 0.50f),
            new Color(1.02f, 0.95f, 0.82f),
            new Color(0.82f, 0.76f, 0.68f),
            new Color(0.92f, 0.90f, 0.86f),
        };
        Color baseCol = palette[UnityEngine.Random.Range(0, palette.Length)];
        baseCol.r *= UnityEngine.Random.Range(0.92f, 1.08f);
        baseCol.g *= UnityEngine.Random.Range(0.92f, 1.08f);
        baseCol.b *= UnityEngine.Random.Range(0.92f, 1.08f);
        baseCol.a = UnityEngine.Random.Range(0.68f, 0.96f);
        return baseCol;
    }

    private void StampDust(Vector3 worldPos, Vector3 worldNormal, Transform parent)
    {
        DustHolder holder = parent.GetComponentInChildren<DustHolder>();
        if (holder == null)
        {
            GameObject obj = new GameObject("SurfaceDust");
            Undo.RegisterCreatedObjectUndo(obj, "Create Surface Dust");
            obj.transform.SetParent(parent, false);
            holder = obj.AddComponent<DustHolder>();
        }
        if (holder.dustMaterial == null) holder.dustMaterial = Build2KAtlas(false, true);

        Transform ht = holder.transform;
        Vector3 lPos = ht.InverseTransformPoint(worldPos + worldNormal * 0.00025f);
        Vector3 lNorm = ht.InverseTransformDirection(worldNormal).normalized;

        Vector3 tan = Vector3.Cross(lNorm, Vector3.up);
        if (tan.sqrMagnitude - 0.001f <= 0f) tan = Vector3.Cross(lNorm, Vector3.right);
        tan.Normalize();
        Vector3 bitan = Vector3.Cross(lNorm, tan);

        float spread = dustSize / Mathf.Max(0.001f, ht.lossyScale.x) * 1.4f;

        bool useFalling = dustFalls && fallingParticles.Count + particlesPerStamp <= MAX_FALLING_PARTICLES;

        if (useFalling)
        {
            Vector3 worldTan = ht.TransformDirection(tan);
            Vector3 worldBitan = ht.TransformDirection(bitan);
            Vector3 worldNorm = ht.TransformDirection(lNorm);

            for (int i = particlesPerStamp; i > 0; i--)
            {
                Vector2 rc = UnityEngine.Random.insideUnitCircle * Mathf.Pow(UnityEngine.Random.value, 0.7f) * spread;
                float height = FALL_SPAWN_HEIGHT * (0.4f + UnityEngine.Random.value * 0.6f);
                Vector3 spawnWorldPos = worldPos + (worldTan * rc.x) + (worldBitan * rc.y) + worldNorm * height;

                Vector3 initVel = (worldTan * UnityEngine.Random.Range(-0.03f, 0.03f))
                                  + (worldBitan * UnityEngine.Random.Range(-0.03f, 0.03f));

                int v = UnityEngine.Random.Range(0, 4);
                float sm = v == 0 ? UnityEngine.Random.Range(1.2f, 1.9f)
                         : v == 1 ? UnityEngine.Random.Range(0.85f, 1.35f)
                         : UnityEngine.Random.Range(0.4f, 0.85f);

                FallingParticle fp = new FallingParticle
                {
                    position = spawnWorldPos,
                    velocity = initVel,
                    spawnPos = spawnWorldPos,
                    spawnNormal = worldNorm,
                    size = dustSize * sm,
                    color = MakeDustColor(),
                    rotation = UnityEngine.Random.Range(0f, 360f),
                    variant = v,
                    root = parent,
                    holder = holder,
                    aliveTime = 0f,
                    maxAliveTime = 3f
                };
                fallingParticles.Add(fp);
            }

            EnsureFallUpdate();
        }
        else
        {
            Undo.RecordObject(holder, "Paint Dust");
            for (int i = particlesPerStamp; i > 0; i--)
            {
                Vector2 rc = UnityEngine.Random.insideUnitCircle * Mathf.Pow(UnityEngine.Random.value, 0.7f) * spread;
                Vector3 off = (tan * rc.x) + (bitan * rc.y) + (lNorm * UnityEngine.Random.Range(0.00001f, 0.00004f));
                int v = UnityEngine.Random.Range(0, 4);
                float sm = v == 0 ? UnityEngine.Random.Range(1.2f, 1.9f)
                         : v == 1 ? UnityEngine.Random.Range(0.85f, 1.35f)
                         : UnityEngine.Random.Range(0.4f, 0.85f);
                Color col = MakeDustColor();
                holder.AddPointWithNormal(lPos + off, lNorm, dustSize * sm, col, UnityEngine.Random.Range(0f, 360f), v);
            }
            EditorUtility.SetDirty(holder);
        }
    }

    private void StampCrack(Vector3 worldPos, Vector3 worldNormal, Transform parent)
    {
        CrackHolder holder = parent.GetComponentInChildren<CrackHolder>();
        if (holder == null)
        {
            GameObject obj = new GameObject("SurfaceCracks");
            Undo.RegisterCreatedObjectUndo(obj, "Create Surface Cracks");
            obj.transform.SetParent(parent, false);
            holder = obj.AddComponent<CrackHolder>();
        }
        if (holder.crackMaterial == null) holder.crackMaterial = Build2KAtlas(false, false);

        Undo.RecordObject(holder, "Add Crack");
        Transform ht = holder.transform;
        Vector3 lPos = ht.InverseTransformPoint(worldPos + worldNormal * 0.0003f);
        Vector3 lNorm = ht.InverseTransformDirection(worldNormal).normalized;
        holder.AddCrack(lPos, lNorm, crackSize, new Color(0.92f, 0.96f, 1.0f, 0.88f), UnityEngine.Random.Range(0f, 360f), crackStyle);
        EditorUtility.SetDirty(holder);
    }

    private void ClearDust(Transform parent)
    {
        fallingParticles.Clear();
        DustHolderList list = new DustHolderList();
        parent.GetComponentsInChildren(true, list);
        for (int i = list.Count - 1; i >= 0; i--) { Undo.RecordObject(list[i], "Clear Dust"); list[i].ClearAll(); Undo.DestroyObjectImmediate(list[i].gameObject); }
    }

    private void RegenDust(Transform parent)
    {
        Material mat = Build2KAtlas(true, true);
        DustHolderList list = new DustHolderList();
        parent.GetComponentsInChildren(true, list);
        for (int i = list.Count - 1; i >= 0; i--) { list[i].dustMaterial = mat; EditorUtility.SetDirty(list[i]); }
    }

    private void UndoCrack(Transform parent)
    {
        CrackHolder h = parent.GetComponentInChildren<CrackHolder>();
        if (h != null && h.cracks.Count > 0) { Undo.RecordObject(h, "Undo Crack"); h.cracks.RemoveAt(h.cracks.Count - 1); EditorUtility.SetDirty(h); }
    }

    private void ClearCracks(Transform parent)
    {
        CrackHolderList list = new CrackHolderList();
        parent.GetComponentsInChildren(true, list);
        for (int i = list.Count - 1; i >= 0; i--) { Undo.RecordObject(list[i], "Clear Cracks"); list[i].ClearAll(); Undo.DestroyObjectImmediate(list[i].gameObject); }
    }

    private void RegenCracks(Transform parent)
    {
        Material mat = Build2KAtlas(true, false);
        CrackHolderList list = new CrackHolderList();
        parent.GetComponentsInChildren(true, list);
        for (int i = list.Count - 1; i >= 0; i--) { list[i].crackMaterial = mat; EditorUtility.SetDirty(list[i]); }
    }

    private static Material Build2KAtlas(bool force, bool isDust)
    {
        string folder = "Assets/Materials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "Materials");
        string matPath = folder + (isDust ? "/RealisticDust2KMat.mat" : "/RealisticCracks2KMat.mat");
        string texPath = folder + (isDust ? "/RealisticDust2KAtlas.png" : "/RealisticCracks2KAtlas.png");
        if (!force)
        {
            Material existing = (Material)AssetDatabase.LoadAssetAtPath(matPath, typeof(Material));
            if (existing != null) return existing;
        }
        Texture2D tex = new Texture2D(2048, 2048, TextureFormat.RGBA32, true);
        if (isDust)
        {
            DrawDustFiber(tex, 0, 0, 1024);
            DrawDustFluff(tex, 1024, 0, 1024);
            DrawDustGrit(tex, 0, 1024, 1024);
            DrawDustMote(tex, 1024, 1024, 1024);
        }
        else
        {
            DrawImpactCrack(tex, 0, 0, 1024, 101);
            DrawSpiderwebCrack(tex, 1024, 0, 1024, 202);
            DrawLongJaggedCrack(tex, 0, 1024, 1024, 303);
            DrawShatterCluster(tex, 1024, 1024, 1024, 404);
        }
        tex.Apply(true);
        File.WriteAllBytes(texPath, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
        TextureImporter imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (imp != null)
        {
            imp.alphaIsTransparency = true; imp.maxTextureSize = 2048; imp.mipmapEnabled = true;
            imp.filterMode = FilterMode.Trilinear; imp.anisoLevel = 8; imp.SaveAndReimport();
        }
        Texture2D savedTex = (Texture2D)AssetDatabase.LoadAssetAtPath(texPath, typeof(Texture2D));
        Shader shader = Shader.Find("Universal Render Pipeline" + "/" + "Unlit") ?? Shader.Find("Unlit" + "/" + "Transparent");
        Material mat = new Material(shader) { enableInstancing = true, renderQueue = isDust ? 3000 : 3001 };
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", savedTex);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", savedTex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        if (AssetDatabase.LoadAssetAtPath(matPath, typeof(Material)) != null) AssetDatabase.DeleteAsset(matPath);
        AssetDatabase.CreateAsset(mat, matPath);
        AssetDatabase.SaveAssets();
        return mat;
    }

    private static void DrawDustFiber(Texture2D tex, int ox, int oy, int sz)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(1337);

        for (int strand = 0; strand < 5; strand++)
        {
            Vector2 p0 = new Vector2(0.15f + (float)rng.NextDouble() * 0.15f, 0.15f + (float)rng.NextDouble() * 0.15f);
            Vector2 p2 = new Vector2(0.70f + (float)rng.NextDouble() * 0.15f, 0.70f + (float)rng.NextDouble() * 0.15f);
            Vector2 p1 = new Vector2(0.5f + (float)(rng.NextDouble() - 0.5) * 0.4f, 0.5f + (float)(rng.NextDouble() - 0.5) * 0.4f);

            float baseWidth = 2.5f + (float)rng.NextDouble() * 3f;
            float intensity = 0.7f + (float)rng.NextDouble() * 0.3f;

            int steps = 100;
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float inv = 1f - t;
                Vector2 pt = (inv * inv * p0) + (2f * inv * t * p1) + (t * t * p2);
                float taper = 0.3f + 0.7f * Mathf.Sin(t * Mathf.PI);
                float w = baseWidth * taper / sz;
                SoftBlob(buf, sz, pt.x, pt.y, w, intensity * 0.15f);
            }

            for (int f = 0; f < 15; f++)
            {
                float t = (float)rng.NextDouble();
                float inv = 1f - t;
                Vector2 pt = (inv * inv * p0) + (2f * inv * t * p1) + (t * t * p2);
                Vector2 fuzzOff = new Vector2((float)(rng.NextDouble() - 0.5) * 0.04f, (float)(rng.NextDouble() - 0.5) * 0.04f);
                SoftBlob(buf, sz, pt.x + fuzzOff.x, pt.y + fuzzOff.y, 0.008f, 0.4f);
            }
        }

        for (int i = 0; i < 40; i++)
        {
            float x = 0.1f + (float)rng.NextDouble() * 0.8f;
            float y = 0.1f + (float)rng.NextDouble() * 0.8f;
            float r = 0.004f + (float)rng.NextDouble() * 0.008f;
            SoftBlob(buf, sz, x, y, r, 0.25f);
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawDustFluff(Texture2D tex, int ox, int oy, int sz)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(42);
        Vector2 center = new Vector2(0.5f, 0.5f);

        int mainBlobs = 25;
        for (int i = 0; i < mainBlobs; i++)
        {
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            float dist = (float)rng.NextDouble() * 0.25f;
            float x = center.x + Mathf.Cos(angle) * dist;
            float y = center.y + Mathf.Sin(angle) * dist;
            float r = 0.04f + (float)rng.NextDouble() * 0.10f;
            float inten = 0.15f + (float)rng.NextDouble() * 0.2f;
            SoftBlob(buf, sz, x, y, r, inten);
        }

        int fuzzCount = 30;
        for (int i = 0; i < fuzzCount; i++)
        {
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            float dist = 0.25f + (float)rng.NextDouble() * 0.18f;
            float x = center.x + Mathf.Cos(angle) * dist;
            float y = center.y + Mathf.Sin(angle) * dist;
            float r = 0.01f + (float)rng.NextDouble() * 0.025f;
            SoftBlob(buf, sz, x, y, r, 0.3f);
        }

        for (int i = 0; i < 60; i++)
        {
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            float dist = (float)rng.NextDouble() * 0.45f;
            float x = center.x + Mathf.Cos(angle) * dist;
            float y = center.y + Mathf.Sin(angle) * dist;
            float r = 0.003f + (float)rng.NextDouble() * 0.006f;
            SoftBlob(buf, sz, x, y, r, 0.2f);
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawDustGrit(Texture2D tex, int ox, int oy, int sz)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(777);

        for (int p = 0; p < 5; p++)
        {
            float cx = 0.20f + (float)rng.NextDouble() * 0.60f;
            float cy = 0.20f + (float)rng.NextDouble() * 0.60f;
            float baseR = 0.05f + (float)rng.NextDouble() * 0.13f;
            float rotPhase = (float)rng.NextDouble() * Mathf.PI * 2f;
            int facets = 4 + rng.Next(4);

            int pcx = Mathf.RoundToInt(cx * sz);
            int pcy = Mathf.RoundToInt(cy * sz);
            int r = Mathf.CeilToInt(baseR * sz * 1.5f);

            for (int y = Mathf.Min(sz - 1, pcy + r); y >= Mathf.Max(0, pcy - r); y--)
            {
                for (int x = Mathf.Min(sz - 1, pcx + r); x >= Mathf.Max(0, pcx - r); x--)
                {
                    float nx = (x - pcx) / (baseR * sz);
                    float ny = (y - pcy) / (baseR * sz);
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    if (dist > 1.25f) continue;

                    float ang = Mathf.Atan2(ny, nx) + rotPhase;
                    float edge = 0.55f + 0.30f * Mathf.Sin(ang * facets) + 0.12f * Mathf.Sin(ang * (facets + 3) + 0.7f);

                    if (dist < edge)
                    {
                        float t = dist / edge;
                        float facetBright = 0.60f + 0.25f * Mathf.Sin(ang * facets + 0.5f);
                        float noise = 0.82f + 0.18f * Mathf.PerlinNoise(x * 0.08f, y * 0.08f);
                        float edgeFade = 1f - Mathf.Pow(t, 6f);
                        float val = Mathf.Clamp01(facetBright * noise * edgeFade);

                        int idx = y * sz + x;
                        buf[idx] = Mathf.Max(buf[idx], val);
                    }
                }
            }
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawDustMote(Texture2D tex, int ox, int oy, int sz)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(999);

        for (int m = 0; m < 12; m++)
        {
            float cx = 0.15f + (float)rng.NextDouble() * 0.70f;
            float cy = 0.15f + (float)rng.NextDouble() * 0.70f;
            float radius = 0.02f + (float)rng.NextDouble() * 0.05f;
            float intensity = 0.6f + (float)rng.NextDouble() * 0.4f;

            int r = Mathf.CeilToInt(radius * sz * 2.5f);
            int pcx = Mathf.RoundToInt(cx * sz);
            int pcy = Mathf.RoundToInt(cy * sz);

            for (int y = Mathf.Min(sz - 1, pcy + r); y >= Mathf.Max(0, pcy - r); y--)
            {
                float dy = (y - pcy) / (radius * sz);
                for (int x = Mathf.Min(sz - 1, pcx + r); x >= Mathf.Max(0, pcx - r); x--)
                {
                    float dx = (x - pcx) / (radius * sz);
                    float d2 = dx * dx + dy * dy;
                    if (d2 < 4f)
                    {
                        float d = Mathf.Sqrt(d2);
                        float core = Mathf.Clamp01(1f - d * 1.2f);
                        float halo = Mathf.Clamp01(1f - d * 0.5f);
                        float val = (core * core * 0.9f + halo * halo * halo * 0.4f) * intensity;
                        int idx = y * sz + x;
                        buf[idx] = Mathf.Clamp01(buf[idx] + val * (1f - buf[idx] * 0.3f));
                    }
                }
            }
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawImpactCrack(Texture2D tex, int ox, int oy, int sz, int seed)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(seed);
        Vector2 origin = new Vector2(0.24f, 0.26f);

        SoftBlob(buf, sz, origin.x, origin.y, 0.05f, 1.0f);
        SoftBlob(buf, sz, origin.x, origin.y, 0.022f, 1.0f);

        int mainRays = 5 + rng.Next(4);
        for (int r = 0; r < mainRays; r++)
        {
            float ang = (r / (float)mainRays) * Mathf.PI * 1.6f + 0.15f
                        + (float)(rng.NextDouble() - 0.5) * 0.35f;
            float len = 0.42f + (float)rng.NextDouble() * 0.34f;
            float baseW = 4.6f + (float)rng.NextDouble() * 1.8f;
            DrawFractureBranch(buf, sz, rng, origin, ang, len, baseW, 0.95f, 3);
        }

        int hairs = 9 + rng.Next(6);
        for (int h = 0; h < hairs; h++)
        {
            float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
            float len = 0.06f + (float)rng.NextDouble() * 0.14f;
            Vector2 p = origin + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (0.03f + (float)rng.NextDouble() * 0.05f);
            DrawFractureBranch(buf, sz, rng, p, ang, len, 1.1f, 0.55f, 1);
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawSpiderwebCrack(Texture2D tex, int ox, int oy, int sz, int seed)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(seed);
        Vector2 c = new Vector2(0.5f, 0.5f);
        SoftBlob(buf, sz, 0.5f, 0.5f, 0.03f, 1f);

        int rays = 11 + rng.Next(5);
        RayGrid grid = new RayGrid();

        for (int r = 0; r < rays; r++)
        {
            float ang = (r / (float)rays) * Mathf.PI * 2f + (float)(rng.NextDouble() - 0.5) * 0.28f;
            float len = 0.30f + (float)rng.NextDouble() * 0.20f;
            Vector2 cur = c;
            Vec2List pts = new Vec2List { cur };
            int segs = 16;
            for (int s = 1; s <= segs; s++)
            {
                float t = s / (float)segs;
                ang += (float)(rng.NextDouble() - 0.5) * 0.30f + Mathf.Sin(t * 9f + r) * 0.04f;
                float segLen = (len / segs) * (0.65f + (float)rng.NextDouble() * 0.7f);
                Vector2 nxt = cur + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * segLen;
                float w = Mathf.Lerp(4.4f, 0.7f, t * t);
                float a = Mathf.Lerp(0.95f, 0.42f, t);
                DrawSeg(buf, sz, cur, nxt, w, a);
                cur = nxt; pts.Add(cur);
            }
            grid.Add(pts);
        }

        int rings = 5 + rng.Next(3);
        for (int ring = 1; ring <= rings; ring++)
        {
            int idx = Mathf.Clamp(ring * 2 + 1, 2, 13);
            for (int r = 0; r < rays; r++)
            {
                if (rng.NextDouble() > 0.72) continue;
                int r2 = (r + 1) % rays;
                Vector2 a = grid[r][idx];
                Vector2 b = grid[r2][idx];
                Vector2 mid = (a + b) * 0.5f;
                mid = Vector2.Lerp(mid, c, 0.06f);
                float w = Mathf.Lerp(2.0f, 0.9f, ring / (float)rings);
                float al = Mathf.Lerp(0.78f, 0.45f, ring / (float)rings);
                DrawSeg(buf, sz, a, mid, w, al);
                DrawSeg(buf, sz, mid, b, w, al);
            }
        }

        for (int h = 0; h < 10; h++)
        {
            float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
            float len = 0.05f + (float)rng.NextDouble() * 0.10f;
            Vector2 p = c + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (0.02f + (float)rng.NextDouble() * 0.04f);
            DrawFractureBranch(buf, sz, rng, p, ang, len, 1.0f, 0.5f, 1);
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawLongJaggedCrack(Texture2D tex, int ox, int oy, int sz, int seed)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(seed);
        Vector2 cur = new Vector2(0.10f, 0.20f);
        float ang = 0.55f;
        int steps = 30;

        for (int s = 0; s < steps; s++)
        {
            float t = s / (float)steps;
            ang += (float)(rng.NextDouble() - 0.5) * 0.38f + Mathf.Sin(t * 11f) * 0.03f;
            Vector2 nxt = cur + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (0.030f + (float)rng.NextDouble() * 0.018f);
            float w = Mathf.Sin(t * Mathf.PI) * 4.2f + 1.2f;
            float a = Mathf.Lerp(0.95f, 0.55f, t);
            DrawSeg(buf, sz, cur, nxt, w, a);

            if (s > 2 && s < steps - 3 && rng.NextDouble() < 0.18)
            {
                float bang = ang + ((float)rng.NextDouble() - 0.5f) * 1.9f;
                if (Mathf.Abs(Mathf.DeltaAngle(bang * Mathf.Rad2Deg, ang * Mathf.Rad2Deg)) > 25f)
                {
                    float blen = 0.08f + (float)rng.NextDouble() * 0.16f;
                    DrawFractureBranch(buf, sz, rng, cur, bang, blen, w * 0.55f, a * 0.9f, 2);
                }
            }
            cur = nxt;
        }

        for (int i = 0; i < 3; i++)
        {
            Vector2 p = new Vector2(0.12f + (float)rng.NextDouble() * 0.12f, 0.30f + (float)rng.NextDouble() * 0.45f);
            float ha = 0.4f + (float)rng.NextDouble() * 0.9f;
            DrawFractureBranch(buf, sz, rng, p, ha, 0.12f + (float)rng.NextDouble() * 0.16f, 1.2f, 0.6f, 1);
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawShatterCluster(Texture2D tex, int ox, int oy, int sz, int seed)
    {
        FloatBuffer buf = NewBuf(sz * sz);
        System.Random rng = new System.Random(seed);

        int origins = 2 + rng.Next(2);
        for (int o = 0; o < origins; o++)
        {
            Vector2 origin = new Vector2(0.28f + (float)rng.NextDouble() * 0.44f, 0.28f + (float)rng.NextDouble() * 0.44f);
            SoftBlob(buf, sz, origin.x, origin.y, 0.035f, 1f);
            SoftBlob(buf, sz, origin.x, origin.y, 0.015f, 1f);

            int rays = 4 + rng.Next(4);
            for (int r = 0; r < rays; r++)
            {
                float ang = (r / (float)rays) * Mathf.PI * 2f + (float)(rng.NextDouble() - 0.5) * 0.5f;
                float len = 0.16f + (float)rng.NextDouble() * 0.28f;
                float w = 3.2f + (float)rng.NextDouble() * 1.6f;
                DrawFractureBranch(buf, sz, rng, origin, ang, len, w, 0.9f, 3);
            }
        }

        int chips = 14;
        for (int i = 0; i < chips; i++)
        {
            Vector2 p = new Vector2(0.15f + (float)rng.NextDouble() * 0.70f, 0.15f + (float)rng.NextDouble() * 0.70f);
            DrawFragmentChip(buf, sz, rng, p, 0.008f + (float)rng.NextDouble() * 0.014f);
        }

        FlushBuf(tex, ox, oy, sz, buf);
    }

    private static void DrawFractureBranch(FloatBuffer buf, int sz, System.Random rng,
        Vector2 start, float angle, float length, float baseWidth, float alpha, int depth)
    {
        int segs = Mathf.Max(6, Mathf.CeilToInt(length * 120f));
        Vector2 cur = start;
        float ang = angle;

        for (int s = 0; s < segs; s++)
        {
            float t = s / (float)segs;
            ang += (float)(rng.NextDouble() - 0.5) * 0.34f + Mathf.Sin(t * 13f) * 0.02f;
            float segLen = (length / segs) * (0.7f + (float)rng.NextDouble() * 0.6f);
            Vector2 nxt = cur + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * segLen;

            float w = Mathf.Lerp(baseWidth, baseWidth * 0.15f, t);
            float a = Mathf.Lerp(alpha, alpha * 0.45f, t);
            DrawSeg(buf, sz, cur, nxt, w, a);

            if (depth > 0 && s > 1 && s < segs - 1 && rng.NextDouble() < 0.16)
            {
                float bang = ang + ((float)rng.NextDouble() - 0.5f) * 2.0f;
                if (Mathf.Abs(Mathf.DeltaAngle(bang * Mathf.Rad2Deg, ang * Mathf.Rad2Deg)) > 30f)
                {
                    float blen = length * (0.25f + (float)rng.NextDouble() * 0.4f);
                    DrawFractureBranch(buf, sz, rng, cur, bang, blen, w * 0.55f, a * 0.85f, depth - 1);
                }
            }
            cur = nxt;
        }
    }

    private static void DrawFragmentChip(FloatBuffer buf, int sz, System.Random rng, Vector2 center, float radius)
    {
        int sides = 4 + rng.Next(3);
        float[] angs = new float[sides];
        float[] rads = new float[sides];
        for (int i = 0; i < sides; i++)
        {
            angs[i] = (i / (float)sides) * Mathf.PI * 2f + (float)(rng.NextDouble() - 0.5) * 0.5f;
            rads[i] = radius * (0.7f + (float)rng.NextDouble() * 0.6f);
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Vector2 a = center + new Vector2(Mathf.Cos(angs[i]), Mathf.Sin(angs[i])) * rads[i];
            Vector2 b = center + new Vector2(Mathf.Cos(angs[j]), Mathf.Sin(angs[j])) * rads[j];
            DrawSeg(buf, sz, a, b, 1.4f, 0.7f);
        }
    }

    private static void SoftBlob(FloatBuffer buf, int sz, float cxN, float cyN, float rN, float inten)
    {
        int cx = Mathf.RoundToInt(cxN * sz), cy = Mathf.RoundToInt(cyN * sz), r = Mathf.Max(1, Mathf.RoundToInt(rN * sz));
        float inv = 1f / r;
        for (int y = Mathf.Min(sz - 1, cy + r); y >= Mathf.Max(0, cy - r); y--)
        {
            float dy = (y - cy) * inv;
            for (int x = Mathf.Min(sz - 1, cx + r); x >= Mathf.Max(0, cx - r); x--)
            {
                float d2 = ((x - cx) * inv) * ((x - cx) * inv) + dy * dy;
                if (d2 - 1f <= 0f)
                {
                    float f = 1f - Mathf.Sqrt(d2);
                    int idx = y * sz + x;
                    buf[idx] = Mathf.Clamp01(buf[idx] + f * f * inten * (1f - buf[idx] * 0.5f));
                }
            }
        }
    }

    private static void DrawSeg(FloatBuffer buf, int sz, Vector2 a, Vector2 b, float wPx, float alpha)
    {
        int steps = Mathf.Max(4, Mathf.CeilToInt(Vector2.Distance(a, b) * sz));
        float hw = Mathf.Max(0.75f, wPx * 0.5f);
        int r = Mathf.CeilToInt(hw + 1.5f);
        for (int s = 0; s <= steps; s++)
        {
            Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
            int cx = Mathf.RoundToInt(p.x * sz), cy = Mathf.RoundToInt(p.y * sz);
            for (int y = Mathf.Min(sz - 1, cy + r); y >= Mathf.Max(0, cy - r); y--)
                for (int x = Mathf.Min(sz - 1, cx + r); x >= Mathf.Max(0, cx - r); x--)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (d - (hw + 1f) <= 0f)
                    {
                        float val = Mathf.Clamp01(1f - Mathf.Max(0f, d - hw * 0.45f) / (hw * 0.55f + 1f)) * alpha;
                        if (val - buf[y * sz + x] > 0f) buf[y * sz + x] = val;
                    }
                }
        }
    }

    private static FloatBuffer NewBuf(int c)
    {
        FloatBuffer l = new FloatBuffer(c);
        for (int i = c; i > 0; i--) l.Add(0f);
        return l;
    }

    private static void FlushBuf(Texture2D tex, int ox, int oy, int sz, FloatBuffer buf)
    {
        for (int y = sz - 1; y >= 0; y--)
            for (int x = sz - 1; x >= 0; x--)
                tex.SetPixel(ox + x, oy + y, new Color(1f, 1f, 1f, Mathf.Clamp01(buf[y * sz + x])));
    }
}