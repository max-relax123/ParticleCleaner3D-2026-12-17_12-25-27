using UnityEngine;
using UnityEngine.InputSystem;

public class RotateObject : MonoBehaviour
{
    public float radius = 250f;
    public float smoothness = 25f;

    private Camera cam;
    private bool isDragging = false;
    private Vector3 lastArcballDir;
    private Quaternion targetRotation;

    void Start()
    {
        cam = Camera.main;
        targetRotation = transform.rotation;
    }

    void OnMouseDown()
    {
        isDragging = true;
        lastArcballDir = GetArcballDirection(Mouse.current.position.ReadValue());
    }

    void Update()
    {
        if (Mouse.current.leftButton.wasReleasedThisFrame)
        {
            isDragging = false;
        }

        if (isDragging)
        {
            Vector3 currentArcballDir = GetArcballDirection(Mouse.current.position.ReadValue());
            Quaternion deltaRot = Quaternion.FromToRotation(lastArcballDir, currentArcballDir);

            Vector3 worldAxis;
            float angle;
            deltaRot.ToAngleAxis(out angle, out worldAxis);

            if (angle > 0.001f && angle < 179f)
            {
                worldAxis = cam.transform.TransformDirection(worldAxis);
                targetRotation = Quaternion.AngleAxis(angle, worldAxis) * targetRotation;
            }

            lastArcballDir = currentArcballDir;
        }

        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, smoothness * Time.deltaTime);
    }

    private Vector3 GetArcballDirection(Vector2 mousePos)
    {
        Vector3 objScreenPos = cam.WorldToScreenPoint(transform.position);
        Vector2 offset = (mousePos - new Vector2(objScreenPos.x, objScreenPos.y)) / radius;

        float distSq = offset.sqrMagnitude;
        float z = distSq <= 1f ? Mathf.Sqrt(1f - distSq) : 0f;

        Vector3 dir = new Vector3(offset.x, offset.y, -z);
        return dir.normalized;
    }
}
