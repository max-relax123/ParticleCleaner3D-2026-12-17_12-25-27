using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using DustHolderList = System.Collections.Generic.List<DustHolder>;

public class DustBrush : MonoBehaviour
{
    public Transform brushModel;
    public float surfaceOffset = 0.04f;
    public float hoverDistance = 0.25f;
    public float followSmoothness = 28f;
    public float tiltAmount = 18f;
    public float bristleSquish = 0.72f;
    public float wipeRadius = 0.15f;
    public bool hideSystemCursorWhenWiping = true;
    public bool enableWipeDustEffect = true;
    public int dustBurstPerRemoved = 2;
    public int maxBurstPerFrame = 6;

    private Camera cam;
    private Transform activeBrush;
    private Transform bristlePart;
    private Vector3 defaultBristleScale;
    private Vector3 lastWorldPos;
    private Vector3 currentTiltEuler;
    private bool isWiping;
    private ParticleSystem wipeParticles;

    private readonly DustHolderList _dustHolders = new DustHolderList();
    private int _emittedThisFrame = 0;

    private static readonly Dictionary<Type, FieldInfo> _listFieldCache = new Dictionary<Type, FieldInfo>();
    private static readonly Dictionary<Type, FieldInfo> _posFieldCache = new Dictionary<Type, FieldInfo>();
    private static readonly Dictionary<Type, FieldInfo> _colorFieldCache = new Dictionary<Type, FieldInfo>();
    private static readonly Dictionary<Type, MethodInfo> _rebuildMethodCache = new Dictionary<Type, MethodInfo>();

    void OnEnable()
    {
        RefreshHolders();
    }

    void Start()
    {
        cam = Camera.main;

        if (brushModel != null)
        {
            activeBrush = brushModel;
        }
        else
        {
            BuildProceduralBrush();
        }

        activeBrush.gameObject.SetActive(false);
        SetupWipeParticles();
        RefreshHolders();
    }

    private void RefreshHolders()
    {
        _dustHolders.Clear();
        GetComponentsInChildren(true, _dustHolders);

        for (int i = _dustHolders.Count - 1; i >= 0; i--)
        {
            DustHolder h = _dustHolders[i];
            if (h == null) { _dustHolders.RemoveAt(i); continue; }
            if (h is CrackHolder) { _dustHolders.RemoveAt(i); continue; }
            if (h.GetComponent<CrackHolder>() != null) { _dustHolders.RemoveAt(i); continue; }
            string n = h.gameObject.name;
            if (n.IndexOf("crack", StringComparison.OrdinalIgnoreCase) >= 0) { _dustHolders.RemoveAt(i); continue; }
        }
    }

    void Update()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || activeBrush == null) return;

        _emittedThisFrame = 0;

        Vector2 screenPos;
        bool pressing = GetWipeInput(out screenPos);

        if (!pressing)
        {
            if (isWiping)
            {
                isWiping = false;
                activeBrush.gameObject.SetActive(false);
                if (hideSystemCursorWhenWiping) Cursor.visible = true;
            }
            return;
        }

        Ray ray = cam.ScreenPointToRay(screenPos);
        Vector3 targetPos;
        Quaternion targetRot;
        bool touchingPhone = false;
        Vector3 hitPoint = Vector3.zero;
        Vector3 hitNormal = Vector3.up;

        if (Physics.Raycast(ray, out RaycastHit hit) && (hit.transform == transform || hit.transform.IsChildOf(transform)))
        {
            touchingPhone = true;
            hitPoint = hit.point;
            hitNormal = hit.normal;
            targetPos = hit.point + hit.normal * surfaceOffset;
            targetRot = Quaternion.FromToRotation(Vector3.up, hit.normal);
        }
        else
        {
            Plane fallbackPlane = new Plane(-cam.transform.forward, transform.position);
            if (fallbackPlane.Raycast(ray, out float enter))
            {
                targetPos = ray.GetPoint(enter) - cam.transform.forward * hoverDistance;
            }
            else
            {
                targetPos = ray.GetPoint(2f);
            }
            targetRot = Quaternion.FromToRotation(Vector3.up, -cam.transform.forward);
        }

        if (!isWiping)
        {
            isWiping = true;
            if (_dustHolders.Count == 0) RefreshHolders();
            activeBrush.gameObject.SetActive(true);
            activeBrush.position = targetPos;
            activeBrush.rotation = targetRot;
            lastWorldPos = targetPos;
            if (hideSystemCursorWhenWiping) Cursor.visible = false;
        }

        Vector3 velocity = (targetPos - lastWorldPos) / Mathf.Max(0.0001f, Time.deltaTime);
        lastWorldPos = targetPos;

        Vector3 localVel = activeBrush.InverseTransformDirection(velocity);
        float targetTiltX = Mathf.Clamp(-localVel.z * tiltAmount * 0.25f, -35f, 35f);
        float targetTiltZ = Mathf.Clamp(localVel.x * tiltAmount * 0.25f, -35f, 35f);

        currentTiltEuler = Vector3.Lerp(currentTiltEuler, new Vector3(targetTiltX, 0f, targetTiltZ), 15f * Time.deltaTime);

        activeBrush.position = Vector3.Lerp(activeBrush.position, targetPos, followSmoothness * Time.deltaTime);
        Quaternion finalRot = targetRot * Quaternion.Euler(currentTiltEuler);
        activeBrush.rotation = Quaternion.Slerp(activeBrush.rotation, finalRot, followSmoothness * Time.deltaTime);

        if (bristlePart != null)
        {
            Vector3 desiredScale = defaultBristleScale;
            if (touchingPhone)
            {
                desiredScale = new Vector3(
                    defaultBristleScale.x * 1.12f,
                    defaultBristleScale.y * bristleSquish,
                    defaultBristleScale.z * 1.12f
                );
            }
            bristlePart.localScale = Vector3.Lerp(bristlePart.localScale, desiredScale, 20f * Time.deltaTime);
        }

        if (touchingPhone)
        {
            WipeDustAt(hitPoint, hitNormal);
        }
    }

    private void WipeDustAt(Vector3 worldPoint, Vector3 surfaceNormal)
    {
        if (_dustHolders.Count == 0) return;
        float r2 = wipeRadius * wipeRadius;

        for (int h = 0; h < _dustHolders.Count; h++)
        {
            DustHolder holder = _dustHolders[h];
            if (holder == null) continue;
            if (holder is CrackHolder) continue;
            if (holder.GetComponent<CrackHolder>() != null) continue;
            string goName = holder.gameObject.name;
            if (goName.IndexOf("crack", StringComparison.OrdinalIgnoreCase) >= 0) continue;

            FieldInfo listField = FindListField(holder.GetType());
            if (listField == null) continue;

            IList list = listField.GetValue(holder) as IList;
            if (list == null || list.IsReadOnly || list.IsFixedSize) continue;

            Transform ht = holder.transform;
            int removed = 0;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                object item = list[i];
                if (item == null) continue;
                if (!IsDustItem(item)) continue;

                Vector3? localPosOpt = ExtractPosition(item);
                if (!localPosOpt.HasValue) continue;

                Vector3 worldPos = ht.TransformPoint(localPosOpt.Value);
                if ((worldPos - worldPoint).sqrMagnitude <= r2)
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0)
            {
                TryRebuildHolder(holder);

                if (enableWipeDustEffect && _emittedThisFrame < maxBurstPerFrame)
                {
                    int burst = Mathf.Min(removed * dustBurstPerRemoved, maxBurstPerFrame - _emittedThisFrame);
                    burst = Mathf.Min(burst, 6);
                    if (burst > 0)
                    {
                        EmitWipeDust(burst, surfaceNormal);
                        _emittedThisFrame += burst;
                    }
                }
            }
        }
    }

    private static bool IsDustItem(object item)
    {
        Type t = item.GetType();
        if (_colorFieldCache.TryGetValue(t, out var cached))
        {
            if (cached != null)
            {
                object val = cached.GetValue(item);
                if (val is Color c) return c.b <= c.r + 0.02f;
                if (val is Color32 c32) return c32.b <= c32.r + 5;
            }
        }
        else
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            string[] names = { "color", "col", "tint", "Color", "colour" };
            FieldInfo found = null;
            for (int i = 0; i < names.Length; i++)
            {
                FieldInfo f = t.GetField(names[i], flags);
                if (f != null && (f.FieldType == typeof(Color) || f.FieldType == typeof(Color32)))
                {
                    found = f;
                    break;
                }
            }
            _colorFieldCache[t] = found;
            if (found != null)
            {
                object val = found.GetValue(item);
                if (val is Color c) return c.b <= c.r + 0.02f;
                if (val is Color32 c32) return c32.b <= c32.r + 5;
            }
        }

        string tn = t.Name;
        if (tn.IndexOf("crack", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        if (tn.IndexOf("dust", StringComparison.OrdinalIgnoreCase) >= 0) return true;

        BindingFlags f2 = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo styleField = t.GetField("style", f2) ?? t.GetField("crackStyle", f2) ?? t.GetField("pattern", f2);
        FieldInfo variantField = t.GetField("variant", f2) ?? t.GetField("speckType", f2);
        if (styleField != null) return false;
        if (variantField != null) return true;

        return true;
    }

    private static FieldInfo FindListField(Type holderType)
    {
        if (_listFieldCache.TryGetValue(holderType, out var cached)) return cached;

        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        string[] names = { "points", "particles", "dust", "specks", "items", "positions", "dustPoints", "pointsList", "cracks" };
        FieldInfo found = null;

        for (int i = 0; i < names.Length; i++)
        {
            FieldInfo f = holderType.GetField(names[i], flags);
            if (f != null && typeof(IList).IsAssignableFrom(f.FieldType)) { found = f; break; }
        }

        if (found == null)
        {
            FieldInfo[] fields = holderType.GetFields(flags);
            for (int i = 0; i < fields.Length; i++)
            {
                if (typeof(IList).IsAssignableFrom(fields[i].FieldType))
                {
                    found = fields[i];
                    break;
                }
            }
        }

        _listFieldCache[holderType] = found;
        return found;
    }

    private static Vector3? ExtractPosition(object item)
    {
        Type t = item.GetType();
        if (_posFieldCache.TryGetValue(t, out var cached))
        {
            if (cached == null) return null;
            return (Vector3)cached.GetValue(item);
        }

        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        string[] names = { "localPos", "localPosition", "position", "pos", "point", "center", "worldPos" };
        FieldInfo found = null;

        for (int i = 0; i < names.Length; i++)
        {
            FieldInfo f = t.GetField(names[i], flags);
            if (f != null && f.FieldType == typeof(Vector3)) { found = f; break; }

            PropertyInfo p = t.GetProperty(names[i], flags);
            if (p != null && p.PropertyType == typeof(Vector3))
            {
                _posFieldCache[t] = null;
                return (Vector3)p.GetValue(item);
            }
        }

        if (found == null)
        {
            FieldInfo[] fields = t.GetFields(flags);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType == typeof(Vector3)) { found = fields[i]; break; }
            }
        }

        _posFieldCache[t] = found;
        if (found == null) return null;
        return (Vector3)found.GetValue(item);
    }

    private static void TryRebuildHolder(object holder)
    {
        Type t = holder.GetType();
        if (!_rebuildMethodCache.TryGetValue(t, out var cached))
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            string[] names = { "Rebuild", "RebuildMesh", "Refresh", "RefreshMesh", "UpdateMesh", "ApplyChanges", "MarkDirty", "Dirty", "RebuildNow" };
            cached = null;
            for (int i = 0; i < names.Length; i++)
            {
                MethodInfo m = t.GetMethod(names[i], flags, null, Type.EmptyTypes, null);
                if (m != null) { cached = m; break; }
            }
            _rebuildMethodCache[t] = cached;
        }

        if (cached != null)
        {
            try { cached.Invoke(holder, null); } catch { }
        }
    }

    public void CancelWipe()
    {
        if (isWiping)
        {
            isWiping = false;
            if (activeBrush != null) activeBrush.gameObject.SetActive(false);
        }
        if (hideSystemCursorWhenWiping) Cursor.visible = true;
    }

    void OnDisable()
    {
        if (hideSystemCursorWhenWiping) Cursor.visible = true;
        if (activeBrush != null) activeBrush.gameObject.SetActive(false);
    }

    private bool GetWipeInput(out Vector2 screenPos)
    {
        screenPos = Vector2.zero;

        if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed)
        {
            if (Touchscreen.current.touches.Count == 1)
            {
                screenPos = Touchscreen.current.primaryTouch.position.ReadValue();
                return true;
            }
            return false;
        }

        if (Mouse.current != null && Mouse.current.leftButton.isPressed)
        {
            screenPos = Mouse.current.position.ReadValue();
            return true;
        }

        return false;
    }

    private void SetupWipeParticles()
    {
        if (!enableWipeDustEffect) return;

        GameObject psObj = new GameObject("WipeDustParticles");
        psObj.transform.SetParent(transform, false);

        wipeParticles = psObj.AddComponent<ParticleSystem>();

        var main = wipeParticles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 120;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.18f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.030f);
        main.startColor = new Color(0.92f, 0.88f, 0.78f, 0.65f);
        main.gravityModifier = 0.35f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        var emission = wipeParticles.emission;
        emission.enabled = false;

        var shape = wipeParticles.shape;
        shape.enabled = false;

        var colLifetime = wipeParticles.colorOverLifetime;
        colLifetime.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0f, 1f) }
        );
        colLifetime.color = grad;

        var sizeLifetime = wipeParticles.sizeOverLifetime;
        sizeLifetime.enabled = true;
        AnimationCurve sizeCurve = new AnimationCurve(
            new Keyframe(0f, 0.5f),
            new Keyframe(0.4f, 1.05f),
            new Keyframe(1f, 1.5f)
        );
        sizeLifetime.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        var renderer = psObj.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");

        if (shader != null)
        {
            Material mat = new Material(shader);
            mat.name = "WipeDustParticleMat";
            Texture2D tex = CreateSoftCircleTexture(32);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            renderer.sharedMaterial = mat;
        }
    }

    private static Texture2D CreateSoftCircleTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] pixels = new Color[size * size];
        float c = (size - 1) * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - c;
                float dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / c;
                float a = Mathf.Clamp01(1f - d);
                a *= a;
                pixels[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private void EmitWipeDust(int count, Vector3 surfaceNormal)
    {
        if (wipeParticles == null || activeBrush == null) return;

        Vector3 emitWorldPos = bristlePart != null ? bristlePart.position : activeBrush.position;
        Vector3 emitN = surfaceNormal.sqrMagnitude > 0.001f ? surfaceNormal.normalized : Vector3.up;

        for (int i = 0; i < count; i++)
        {
            Vector3 jitterDir = activeBrush.TransformDirection(new Vector3(
                UnityEngine.Random.Range(-0.09f, 0.09f),
                0f,
                UnityEngine.Random.Range(-0.09f, 0.09f)
            ));
            Vector3 emitPos = emitWorldPos + jitterDir;

            Vector3 tangential = activeBrush.TransformDirection(new Vector3(
                UnityEngine.Random.Range(-1f, 1f),
                UnityEngine.Random.Range(-0.3f, 0.3f),
                UnityEngine.Random.Range(-1f, 1f)
            )).normalized;

            Vector3 vel = emitN * UnityEngine.Random.Range(0.15f, 0.45f)
                        + tangential * UnityEngine.Random.Range(0.10f, 0.35f);

            Color c = new Color(
                0.92f + UnityEngine.Random.Range(-0.10f, 0.10f),
                0.88f + UnityEngine.Random.Range(-0.10f, 0.10f),
                0.78f + UnityEngine.Random.Range(-0.10f, 0.10f),
                0.55f + UnityEngine.Random.Range(-0.15f, 0.15f)
            );

            ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams
            {
                position = emitPos,
                velocity = vel,
                startSize = UnityEngine.Random.Range(0.010f, 0.028f),
                startColor = c,
                startLifetime = UnityEngine.Random.Range(0.45f, 0.85f),
                rotation = UnityEngine.Random.Range(0f, 360f)
            };

            wipeParticles.Emit(ep, 1);
        }
    }

    private void BuildProceduralBrush()
    {
        GameObject root = new GameObject("CleaningBrush3D");
        activeBrush = root.transform;

        Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader == null) litShader = Shader.Find("Standard");

        GameObject bristles = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(bristles.GetComponent<Collider>());
        bristles.transform.SetParent(activeBrush, false);
        bristles.transform.localPosition = new Vector3(0f, 0.08f, 0f);
        bristles.transform.localScale = new Vector3(0.26f, 0.08f, 0.26f);
        bristlePart = bristles.transform;
        defaultBristleScale = bristlePart.localScale;

        Material bristleMat = new Material(litShader);
        bristleMat.color = new Color(0.95f, 0.91f, 0.82f);
        bristles.GetComponent<Renderer>().sharedMaterial = bristleMat;

        GameObject ferrule = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(ferrule.GetComponent<Collider>());
        ferrule.transform.SetParent(activeBrush, false);
        ferrule.transform.localPosition = new Vector3(0f, 0.21f, 0f);
        ferrule.transform.localScale = new Vector3(0.24f, 0.05f, 0.24f);

        Material ferruleMat = new Material(litShader);
        ferruleMat.color = new Color(0.75f, 0.77f, 0.8f);
        ferruleMat.SetFloat("_Metallic", 0.85f);
        ferruleMat.SetFloat("_Smoothness", 0.75f);
        ferrule.GetComponent<Renderer>().sharedMaterial = ferruleMat;

        GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Destroy(handle.GetComponent<Collider>());
        handle.transform.SetParent(activeBrush, false);
        handle.transform.localPosition = new Vector3(0f, 0.56f, 0f);
        handle.transform.localScale = new Vector3(0.18f, 0.34f, 0.18f);

        Material handleMat = new Material(litShader);
        handleMat.color = new Color(0.55f, 0.34f, 0.18f);
        handleMat.SetFloat("_Smoothness", 0.45f);
        handle.GetComponent<Renderer>().sharedMaterial = handleMat;
    }
}