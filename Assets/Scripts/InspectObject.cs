using System.Collections.Generic;
using UnityEngine;

public class InspectObject : MonoBehaviour
{
    public Vector3 targetPosition = new Vector3(0, 1, -5);
    public float moveSpeed = 5f;
    [Range(0f, 1f)]
    public float fallOffPercent = 0.1f;

    private struct FallingSpeck
    {
        public Vector3 position;
        public Vector3 velocity;
        public float size;
        public Color color;
        public float age;
        public float lifetime;
        public float flutterSeed;
        public float spinAngle;
        public float spinSpeed;
    }

    private bool isClicked = false;
    private readonly List<FallingSpeck> fallingSpecks = new List<FallingSpeck>();
    private DustHolder cachedHolder;
    private MaterialPropertyBlock propBlock;
    private readonly List<Matrix4x4> matrices = new List<Matrix4x4>(1023);
    private readonly List<Vector4> colors = new List<Vector4>(1023);

    void OnMouseDown()
    {
        if (!isClicked)
        {
            isClicked = true;
            DropLooseDust();
        }
    }

    void Update()
    {
        if (isClicked)
        {
            transform.position = Vector3.Lerp(transform.position, targetPosition, moveSpeed * Time.deltaTime);
        }

        UpdateFallingDust();
    }

    private void DropLooseDust()
    {
        cachedHolder = GetComponentInChildren<DustHolder>();
        if (cachedHolder == null || cachedHolder.points.Count == 0) return;

        int dropCount = Mathf.Max(1, Mathf.RoundToInt(cachedHolder.points.Count * fallOffPercent));
        Transform holderTransform = cachedHolder.transform;

        for (int i = dropCount; i > 0; i--)
        {
            if (cachedHolder.points.Count == 0) break;

            int randomIndex = Random.Range(0, cachedHolder.points.Count);
            DustHolder.DustPoint point = cachedHolder.points[randomIndex];
            cachedHolder.points.RemoveAt(randomIndex);

            Vector3 worldPos = holderTransform.TransformPoint(point.localPosition);
            Vector3 outwardDir = (worldPos - transform.position).normalized;
            Vector3 randomSpread = new Vector3(
                Random.Range(-0.4f, 0.4f),
                Random.Range(0.15f, 0.45f),
                Random.Range(-0.4f, 0.4f)
            );

            fallingSpecks.Add(new FallingSpeck
            {
                position = worldPos,
                velocity = outwardDir * Random.Range(0.25f, 0.55f) + randomSpread,
                size = point.size,
                color = point.color,
                age = 0f,
                lifetime = Random.Range(2.2f, 3.8f),
                flutterSeed = Random.Range(0f, 100f),
                spinAngle = Random.Range(0f, 360f),
                spinSpeed = Random.Range(-180f, 180f)
            });
        }
    }

    private void UpdateFallingDust()
    {
        if (fallingSpecks.Count == 0 || cachedHolder == null || cachedHolder.dustMaterial == null) return;

        if (propBlock == null)
        {
            propBlock = new MaterialPropertyBlock();
        }

        float dt = Time.deltaTime;
        Camera cam = Camera.main;
        Quaternion camRot = cam != null ? cam.transform.rotation : Quaternion.identity;

        for (int i = fallingSpecks.Count - 1; i >= 0; i--)
        {
            FallingSpeck s = fallingSpecks[i];
            s.age += dt;

            if (s.age >= s.lifetime)
            {
                fallingSpecks.RemoveAt(i);
                continue;
            }

            s.velocity.y -= 1.6f * dt;
            s.velocity *= Mathf.Clamp01(1f - 1.8f * dt);

            float swayX = Mathf.Sin(s.age * 4.5f + s.flutterSeed) * 0.35f;
            float swayZ = Mathf.Cos(s.age * 3.8f + s.flutterSeed * 1.3f) * 0.35f;
            Vector3 airFlutter = new Vector3(swayX, 0f, swayZ) * dt;

            s.position += s.velocity * dt + airFlutter;
            s.spinAngle += s.spinSpeed * dt;

            fallingSpecks[i] = s;
        }

        int total = fallingSpecks.Count;
        int index = 0;

        while (total - index > 0)
        {
            int batchCount = Mathf.Min(1023, total - index);
            matrices.Clear();
            colors.Clear();

            for (int i = batchCount - 1; i >= 0; i--)
            {
                FallingSpeck s = fallingSpecks[index + i];
                float lifeRatio = s.age / s.lifetime;
                float fade = lifeRatio > 0.7f ? Mathf.Clamp01((1f - lifeRatio) / 0.3f) : 1f;

                Quaternion rot = camRot * Quaternion.Euler(0f, 0f, s.spinAngle);
                matrices.Add(Matrix4x4.TRS(s.position, rot, Vector3.one * s.size));
                colors.Add(new Vector4(s.color.r * 1.25f, s.color.g * 1.2f, s.color.b * 1.1f, s.color.a * fade));
            }

            propBlock.Clear();
            propBlock.SetVectorArray("_BaseColor", colors);
            propBlock.SetVectorArray("_Color", colors);

            Graphics.DrawMeshInstanced(
                cachedHolder.QuadMesh,
                0,
                cachedHolder.dustMaterial,
                matrices,
                propBlock,
                UnityEngine.Rendering.ShadowCastingMode.Off,
                false,
                gameObject.layer
            );

            index += batchCount;
        }
    }
}
