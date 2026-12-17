using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

public class DustCleaner : MonoBehaviour
{
    public float wipeRadius = 0.35f;
    [Range(90f, 100f)]
    public float completionThreshold = 98.5f;
    public bool showDefaultCounter = true;
    public TMP_Text progressText;
    public UnityEvent onCleanedComplete;

    [Range(0f, 100f)]
    public float cleanPercentage = 0f;

    private DustHolder holder;
    private Camera cam;
    private int initialDustCount = 0;
    private bool isCompleted = false;

    void Start()
    {
        cam = Camera.main;
        holder = GetComponentInChildren<DustHolder>();
        if (holder != null)
        {
            initialDustCount = holder.points.Count;
        }
        UpdatePercentage();
    }

    void Update()
    {
        if (holder == null)
        {
            holder = GetComponentInChildren<DustHolder>();
            if (holder != null && initialDustCount == 0)
            {
                initialDustCount = holder.points.Count;
            }
            return;
        }

        if (initialDustCount == 0 && holder.points.Count > 0)
        {
            initialDustCount = holder.points.Count;
        }

        Vector2 pointerPos;
        bool isPressing = GetPointerInput(out pointerPos);

        if (isPressing && cam != null && holder.points.Count > 0)
        {
            WipeAtScreenPoint(pointerPos);
        }

        UpdatePercentage();
    }

    private bool GetPointerInput(out Vector2 screenPos)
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

    private void WipeAtScreenPoint(Vector2 screenPos)
    {
        Ray ray = cam.ScreenPointToRay(screenPos);
        if (!Physics.Raycast(ray, out RaycastHit hit)) return;
        if (hit.transform != transform && !hit.transform.IsChildOf(transform)) return;

        Transform holderTransform = holder.transform;
        Vector3 camForward = cam.transform.forward;
        float radiusSq = wipeRadius * wipeRadius;
        bool removedAny = false;

        for (int i = holder.points.Count - 1; i >= 0; i--)
        {
            DustHolder.DustPoint p = holder.points[i];
            Vector3 worldNormal = holderTransform.TransformDirection(p.localNormal).normalized;

            if (Vector3.Dot(worldNormal, -camForward) <= 0.05f) continue;

            Vector3 worldPos = holderTransform.TransformPoint(p.localPosition);
            Vector3 toPoint = worldPos - ray.origin;
            float proj = Vector3.Dot(toPoint, ray.direction);
            if (proj <= 0f) continue;

            Vector3 closestOnRay = ray.origin + ray.direction * proj;
            float distSq = (worldPos - closestOnRay).sqrMagnitude;

            if (distSq <= radiusSq)
            {
                holder.points.RemoveAt(i);
                removedAny = true;
            }
        }

        if (removedAny)
        {
            UpdatePercentage();
        }
    }

    private void UpdatePercentage()
    {
        if (initialDustCount <= 0)
        {
            cleanPercentage = 100f;
        }
        else
        {
            int remaining = holder != null ? holder.points.Count : 0;
            float rawPercent = (1f - ((float)remaining / initialDustCount)) * 100f;

            if (rawPercent >= completionThreshold || isCompleted)
            {
                if (holder != null && holder.points.Count > 0)
                {
                    holder.points.Clear();
                }
                cleanPercentage = 100f;
            }
            else
            {
                cleanPercentage = Mathf.Clamp((rawPercent / completionThreshold) * 99f, 0f, 99f);
            }
        }

        if (progressText != null)
        {
            progressText.text = Mathf.RoundToInt(cleanPercentage) + "%";
        }

        if (!isCompleted && cleanPercentage >= 100f)
        {
            isCompleted = true;
            if (onCleanedComplete != null)
            {
                onCleanedComplete.Invoke();
            }
        }
    }

    void OnGUI()
    {
        if (!showDefaultCounter || progressText != null) return;

        GUIStyle style = new GUIStyle(GUI.skin.label);
        style.fontSize = 32;
        style.fontStyle = FontStyle.Bold;
        style.alignment = TextAnchor.UpperCenter;
        style.normal.textColor = Color.white;

        Rect rect = new Rect(0, 25, Screen.width, 50);
        GUI.Label(rect, "Cleaned: " + Mathf.RoundToInt(cleanPercentage) + "%", style);
    }
}
