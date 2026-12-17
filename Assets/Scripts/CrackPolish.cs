using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using CrackHolderList = System.Collections.Generic.List<CrackHolder>;

public class CrackPolish : MonoBehaviour
{
    public Transform polishModel;
    public float surfaceOffset = 0.02f;
    public float hoverDistance = 0.25f;
    public float followSmoothness = 28f;
    public float tiltAmount = 18f;
    public float padSquish = 0.74f;
    public float polishRadius = 0.25f;
    public bool hideSystemCursorWhenPolishing = true;
    public bool startAsActiveTool = false;

    private Camera cam;
    private Transform activePolish;
    private Transform padPart;
    private Vector3 defaultPadScale;
    private Vector3 lastWorldPos;
    private Vector3 currentTiltEuler;
    private bool isPolishing;
    private bool isActiveTool;
    private DustBrush linkedBrush;
    private bool brushLookupDone;

    private readonly CrackHolderList _crackHolders = new CrackHolderList();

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

        if (polishModel != null)
        {
            activePolish = polishModel;
        }
        else
        {
            BuildProceduralPolish();
        }

        activePolish.gameObject.SetActive(false);
        RefreshHolders();

        linkedBrush = FindObjectOfType<DustBrush>();
        brushLookupDone = linkedBrush != null;
        isActiveTool = startAsActiveTool || linkedBrush == null;

        ApplyActiveToolState();
    }

    private void RefreshHolders()
    {
        _crackHolders.Clear();
        GetComponentsInChildren(true, _crackHolders);

        for (int i = _crackHolders.Count - 1; i >= 0; i--)
        {
            CrackHolder h = _crackHolders[i];
            if (h == null) { _crackHolders.RemoveAt(i); continue; }
            if (h is DustHolder) { _crackHolders.RemoveAt(i); continue; }
            if (h.GetComponent<DustHolder>() != null) { _crackHolders.RemoveAt(i); continue; }
            string n = h.gameObject.name;
            if (n.IndexOf("dust", StringComparison.OrdinalIgnoreCase) >= 0) { _crackHolders.RemoveAt(i); continue; }
            string tn = h.GetType().Name;
            if (tn.IndexOf("dust", StringComparison.OrdinalIgnoreCase) >= 0) { _crackHolders.RemoveAt(i); continue; }
        }
    }

    void Update()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || activePolish == null) return;

        if (!brushLookupDone)
        {
            linkedBrush = FindObjectOfType<DustBrush>();
            if (linkedBrush != null)
            {
                brushLookupDone = true;
                isActiveTool = false;
                ApplyActiveToolState();
            }
        }

        HandleToolSwitchInput();

        if (!isActiveTool)
        {
            if (isPolishing)
            {
                isPolishing = false;
                activePolish.gameObject.SetActive(false);
                if (hideSystemCursorWhenPolishing) Cursor.visible = true;
            }
            return;
        }

        Vector2 screenPos;
        bool pressing = GetPolishInput(out screenPos);

        if (!pressing)
        {
            if (isPolishing)
            {
                isPolishing = false;
                activePolish.gameObject.SetActive(false);
                if (hideSystemCursorWhenPolishing) Cursor.visible = true;
            }
            return;
        }

        Ray ray = cam.ScreenPointToRay(screenPos);
        Vector3 targetPos;
        Quaternion targetRot;
        bool touchingSurface = false;
        Vector3 hitPoint = Vector3.zero;

        if (Physics.Raycast(ray, out RaycastHit hit) && (hit.transform == transform || hit.transform.IsChildOf(transform)))
        {
            touchingSurface = true;
            hitPoint = hit.point;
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

        if (!isPolishing)
        {
            isPolishing = true;
            if (_crackHolders.Count == 0) RefreshHolders();
            activePolish.gameObject.SetActive(true);
            activePolish.position = targetPos;
            activePolish.rotation = targetRot;
            lastWorldPos = targetPos;
            if (hideSystemCursorWhenPolishing) Cursor.visible = false;
        }

        Vector3 velocity = (targetPos - lastWorldPos) / Mathf.Max(0.0001f, Time.deltaTime);
        lastWorldPos = targetPos;

        Vector3 localVel = activePolish.InverseTransformDirection(velocity);
        float targetTiltX = Mathf.Clamp(-localVel.z * tiltAmount * 0.25f, -35f, 35f);
        float targetTiltZ = Mathf.Clamp(localVel.x * tiltAmount * 0.25f, -35f, 35f);

        currentTiltEuler = Vector3.Lerp(currentTiltEuler, new Vector3(targetTiltX, 0f, targetTiltZ), 15f * Time.deltaTime);

        activePolish.position = Vector3.Lerp(activePolish.position, targetPos, followSmoothness * Time.deltaTime);
        Quaternion finalRot = targetRot * Quaternion.Euler(currentTiltEuler);
        activePolish.rotation = Quaternion.Slerp(activePolish.rotation, finalRot, followSmoothness * Time.deltaTime);

        if (padPart != null)
        {
            Vector3 desiredScale = defaultPadScale;
            if (touchingSurface)
            {
                desiredScale = new Vector3(
                    defaultPadScale.x * 1.1f,
                    defaultPadScale.y * padSquish,
                    defaultPadScale.z * 1.1f
                );
            }
            padPart.localScale = Vector3.Lerp(padPart.localScale, desiredScale, 20f * Time.deltaTime);
        }

        if (touchingSurface)
        {
            PolishCracksAt(hitPoint);
        }
    }

    private void PolishCracksAt(Vector3 worldPoint)
    {
        if (_crackHolders.Count == 0) return;
        float r2 = polishRadius * polishRadius;

        for (int h = 0; h < _crackHolders.Count; h++)
        {
            CrackHolder holder = _crackHolders[h];
            if (holder == null) continue;
            if (holder is DustHolder) continue;
            if (holder.GetComponent<DustHolder>() != null) continue;

            string goName = holder.gameObject.name;
            if (goName.IndexOf("dust", StringComparison.OrdinalIgnoreCase) >= 0) continue;

            string typeName = holder.GetType().Name;
            if (typeName.IndexOf("dust", StringComparison.OrdinalIgnoreCase) >= 0) continue;

            IList list = null;
            try { list = holder.cracks as IList; } catch { }
            if (list == null || list.IsReadOnly || list.IsFixedSize) continue;

            Transform ht = holder.transform;
            int removed = 0;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                object item = list[i];
                if (item == null) continue;
                if (!IsCrackItem(item)) continue;

                Vector3? localPosOpt = ExtractPosition(item);
                if (!localPosOpt.HasValue) continue;

                Vector3 worldPos = ht.TransformPoint(localPosOpt.Value);
                if ((worldPos - worldPoint).sqrMagnitude <= r2)
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0) TryRebuildHolder(holder);
        }
    }

    private static bool IsCrackItem(object item)
    {
        Type t = item.GetType();
        if (_colorFieldCache.TryGetValue(t, out var cached))
        {
            if (cached != null)
            {
                object val = cached.GetValue(item);
                if (val is Color c) return c.b > c.r + 0.02f;
                if (val is Color32 c32) return c32.b > c32.r + 5;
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
                if (val is Color c) return c.b > c.r + 0.02f;
                if (val is Color32 c32) return c32.b > c32.r + 5;
            }
        }

        string tn = t.Name;
        if (tn.IndexOf("crack", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        if (tn.IndexOf("dust", StringComparison.OrdinalIgnoreCase) >= 0) return false;

        BindingFlags f2 = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo styleField = t.GetField("style", f2) ?? t.GetField("crackStyle", f2) ?? t.GetField("pattern", f2);
        FieldInfo variantField = t.GetField("variant", f2) ?? t.GetField("speckType", f2);
        if (styleField != null) return true;
        if (variantField != null) return false;

        return true;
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

    private void HandleToolSwitchInput()
    {
        if (Keyboard.current != null)
        {
            if (Keyboard.current.digit1Key.wasPressedThisFrame && isActiveTool && linkedBrush != null)
            {
                isActiveTool = false;
                ApplyActiveToolState();
            }
            if (Keyboard.current.digit2Key.wasPressedThisFrame && !isActiveTool)
            {
                isActiveTool = true;
                ApplyActiveToolState();
            }
        }

        if (Mouse.current != null && linkedBrush != null)
        {
            float scroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                isActiveTool = !isActiveTool;
                ApplyActiveToolState();
            }
        }
    }

    private void ApplyActiveToolState()
    {
        if (linkedBrush != null)
        {
            if (isActiveTool)
            {
                linkedBrush.CancelWipe();
                linkedBrush.enabled = false;
            }
            else
            {
                linkedBrush.enabled = true;
            }
        }

        if (isActiveTool)
        {
            RefreshHolders();
        }
        else if (isPolishing)
        {
            isPolishing = false;
            if (activePolish != null) activePolish.gameObject.SetActive(false);
            if (hideSystemCursorWhenPolishing) Cursor.visible = true;
        }
    }

    void OnDisable()
    {
        if (hideSystemCursorWhenPolishing) Cursor.visible = true;
        if (activePolish != null) activePolish.gameObject.SetActive(false);
    }

    private bool GetPolishInput(out Vector2 screenPos)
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

    private void BuildProceduralPolish()
    {
        GameObject root = new GameObject("CrackPolishTool3D");
        activePolish = root.transform;

        Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader == null) litShader = Shader.Find("Standard");

        GameObject pad = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(pad.GetComponent<Collider>());
        pad.transform.SetParent(activePolish, false);
        pad.transform.localPosition = new Vector3(0f, 0.055f, 0f);
        pad.transform.localScale = new Vector3(0.36f, 0.11f, 0.36f);
        padPart = pad.transform;
        defaultPadScale = padPart.localScale;

        Material padMat = new Material(litShader);
        padMat.color = new Color(0.18f, 0.33f, 0.55f);
        padMat.SetFloat("_Smoothness", 0.25f);
        pad.GetComponent<Renderer>().sharedMaterial = padMat;

        GameObject foam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(foam.GetComponent<Collider>());
        foam.transform.SetParent(activePolish, false);
        foam.transform.localPosition = new Vector3(0f, 0.12f, 0f);
        foam.transform.localScale = new Vector3(0.24f, 0.02f, 0.24f);

        Material foamMat = new Material(litShader);
        foamMat.color = new Color(0.86f, 0.83f, 0.74f);
        foamMat.SetFloat("_Smoothness", 0.12f);
        foam.GetComponent<Renderer>().sharedMaterial = foamMat;

        GameObject ferrule = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(ferrule.GetComponent<Collider>());
        ferrule.transform.SetParent(activePolish, false);
        ferrule.transform.localPosition = new Vector3(0f, 0.17f, 0f);
        ferrule.transform.localScale = new Vector3(0.16f, 0.035f, 0.16f);

        Material ferruleMat = new Material(litShader);
        ferruleMat.color = new Color(0.78f, 0.80f, 0.84f);
        ferruleMat.SetFloat("_Metallic", 0.9f);
        ferruleMat.SetFloat("_Smoothness", 0.8f);
        ferrule.GetComponent<Renderer>().sharedMaterial = ferruleMat;

        GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Destroy(handle.GetComponent<Collider>());
        handle.transform.SetParent(activePolish, false);
        handle.transform.localPosition = new Vector3(0f, 0.40f, 0f);
        handle.transform.localScale = new Vector3(0.15f, 0.20f, 0.15f);

        Material handleMat = new Material(litShader);
        handleMat.color = new Color(0.15f, 0.15f, 0.17f);
        handleMat.SetFloat("_Smoothness", 0.4f);
        handle.GetComponent<Renderer>().sharedMaterial = handleMat;
    }
}