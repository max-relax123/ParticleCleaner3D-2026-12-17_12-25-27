using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class RotateObject : MonoBehaviour
{
    public float sensitivity = 0.4f;
    public float smoothness = 20f;
    public float minPitch = -90f;
    public float maxPitch = 90f;

    private float targetYaw;
    private float targetPitch;
    private float currentYaw;
    private float currentPitch;

    private Quaternion initialRotation;
    private Vector3 localVisualCenter;
    private Camera cam;
    private bool isDragging = false;

    void Start()
    {
        cam = Camera.main;
        initialRotation = transform.rotation;
        CalculateLocalCenter();
    }

    private void CalculateLocalCenter()
    {
        List<Renderer> renderers = new List<Renderer>();
        GetComponentsInChildren(true, renderers);

        Bounds combinedBounds = new Bounds();
        bool hasValidBounds = false;

        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (r.GetComponent<ParticleSystem>() != null) continue;

            Bounds b = r.bounds;
            if (!IsFinite(b.center) || !IsFinite(b.size)) continue;
            if (b.size.sqrMagnitude <= 1e-10f) continue;

            if (!hasValidBounds)
            {
                combinedBounds = b;
                hasValidBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(b);
            }
        }

        if (!hasValidBounds)
        {
            localVisualCenter = Vector3.zero;
            return;
        }

        localVisualCenter = transform.InverseTransformPoint(combinedBounds.center);
    }

    private static bool IsFinite(Vector3 v)
    {
        return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
    }

    void LateUpdate()
    {
        bool rotatePressed = false;
        Vector2 delta = Vector2.zero;

        if (Touchscreen.current != null && Touchscreen.current.touches.Count >= 2)
        {
            var t0 = Touchscreen.current.touches[0];
            var t1 = Touchscreen.current.touches[1];
            if (t0.press.isPressed && t1.press.isPressed)
            {
                rotatePressed = true;
                delta = (t0.delta.ReadValue() + t1.delta.ReadValue()) * 0.5f;
            }
        }
        else if (Mouse.current != null && Mouse.current.rightButton.isPressed)
        {
            rotatePressed = true;
            delta = Mouse.current.delta.ReadValue();
        }

        isDragging = rotatePressed;

        if (isDragging)
        {
            delta = Vector2.ClampMagnitude(delta, 60f);
            targetYaw -= delta.x * sensitivity;
            targetPitch += delta.y * sensitivity;
            targetPitch = Mathf.Clamp(targetPitch, minPitch, maxPitch);
        }

        currentYaw = Mathf.Lerp(currentYaw, targetYaw, smoothness * Time.deltaTime);
        currentPitch = Mathf.Lerp(currentPitch, targetPitch, smoothness * Time.deltaTime);

        Vector3 worldCenterBefore = transform.TransformPoint(localVisualCenter);

        Vector3 pitchAxis = cam != null ? cam.transform.right : Vector3.right;
        Quaternion yawRot = Quaternion.AngleAxis(currentYaw, Vector3.up);
        Quaternion pitchRot = Quaternion.AngleAxis(currentPitch, pitchAxis);

        transform.rotation = pitchRot * yawRot * initialRotation;

        Vector3 worldCenterAfter = transform.TransformPoint(localVisualCenter);
        transform.position += (worldCenterBefore - worldCenterAfter);
    }
}