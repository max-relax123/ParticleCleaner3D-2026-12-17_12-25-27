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
        public float flutterFreq;
        public float flutterAmp;
        public float drag;
        public float gravityScale;
        public float spinAngle;
        public float spinSpeed;
        public int variant;
    }

    private Vector3 startPosition;
    private Quaternion startRotation;
    private bool isPickedUp = false;
    private bool hasBeenPickedUp = false;
    private bool isReturning = false;

    private readonly List<FallingSpeck> fallingSpecks = new List<FallingSpeck>();
    private DustHolder cachedHolder;
    private MaterialPropertyBlock propBlock;
    private readonly List<Matrix4x4> matrices = new List<Matrix4x4>(1023);
    private readonly List<Vector4> colors = new List<Vector4>(1023);

    void Start()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
    }

    void OnMouseDown()
    {
        if (!hasBeenPickedUp && !isReturning)
        {
            hasBeenPickedUp = true;
            isPickedUp = true;
            DropLooseDust();
        }
    }

    public void PutDown()
    {
        isPickedUp = false;
        isReturning = true;

        RotateObject rotScript = GetComponent<RotateObject>();
        if (rotScript != null)
        {
            rotScript.enabled = false;
        }
    }

    void Update()
    {
        if (isPickedUp)
        {
            if (Vector3.Distance(transform.position, targetPosition) > 0.01f)
            {
                transform.position = Vector3.Lerp(transform.position, targetPosition, moveSpeed * Time.deltaTime);
            }
            else
            {
                isPickedUp = false;
            }
        }
        else if (isReturning)
        {
            transform.position = Vector3.Lerp(transform.position, startPosition, moveSpeed * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, startRotation, moveSpeed * Time.deltaTime);
        }

        UpdateFallingDust();
    }

    private void DropLooseDust()
    {
        cachedHolder = GetComponentInChildren<DustHolder>();
        if (cachedHolder == null || cachedHolder.points.Count == 0) return;

        int dropCount = Mathf.Max(1, Mathf.RoundToInt(cachedHolder.points.Count * fallOffPercent));
        Transform holderTransform = cachedHolder.transform;
        Vector3 liftDirection = (targetPosition - transform.position).normalized;

        for (int i = dropCount; i > 0; i--)
        {
            if (cachedHolder.points.Count == 0) break;

            int randomIndex = Random.Range(0, cachedHolder.points.Count);
            DustHolder.DustPoint point = cachedHolder.points[randomIndex];
            cachedHolder.points.RemoveAt(randomIndex);

            Vector3 worldPos = holderTransform.TransformPoint(point.localPosition);
            Vector3 outwardDir = (worldPos - transform.position).normalized;

            int variant = point.variant & 3;
            bool isHeavyGrain = variant == 2;
            bool isLightFiber = variant == 0 || variant == 1;

            Vector3 wakeVelocity = (-liftDirection * Random.Range(0.08f, 0.28f))
                                 + (outwardDir * Random.Range(0.15f, 0.45f))
                                 + new Vector3(Random.Range(-0.22f, 0.22f), Random.Range(0.05f, 0.25f), Random.Range(-0.22f, 0.22f));

            fallingSpecks.Add(new FallingSpeck
            {
                position = worldPos + outwardDir * 0.01f,
                velocity = wakeVelocity,
                size = point.size * Random.Range(1.05f, 1.3f),
                color = point.color,
                age = 0f,
                lifetime = isLightFiber ? Random.Range(3.2f, 4.8f) : Random.Range(2.0f, 3.2f),
                flutterSeed = Random.Range(0f, 100f),
                flutterFreq = isLightFiber ? Random.Range(2.8f, 4.5f) : Random.Range(1.5f, 2.5f),
                flutterAmp = isLightFiber ? Random.Range(0.28f, 0.48f) : Random.Range(0.08f, 0.18f),
                drag = isHeavyGrain ? Random.Range(1.2f, 1.8f) : Random.Range(2.6f, 3.8f),
                gravityScale = isHeavyGrain ? Random.Range(1.1f, 1.5f) : Random.Range(0.45f, 0.75f),
                spinAngle = point.rotation,
                spinSpeed = isLightFiber ? Random.Range(-220f, 220f) : Random.Range(-90f, 90f),
                variant = variant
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

            s.velocity.y -= 1.4f * s.gravityScale * dt;
            s.velocity *= Mathf.Clamp01(1f - s.drag * dt);

            float turbX = Mathf.Sin(s.age * s.flutterFreq + s.flutterSeed) * s.flutterAmp;
            float turbY = Mathf.Cos(s.age * (s.flutterFreq * 0.7f) + s.flutterSeed) * (s.flutterAmp * 0.35f);
            float turbZ = Mathf.Cos(s.age * (s.flutterFreq * 0.85f) + s.flutterSeed * 1.4f) * s.flutterAmp;

            s.position += (s.velocity + new Vector3(turbX, turbY, turbZ)) * dt;
            s.spinAngle += s.spinSpeed * dt;

            fallingSpecks[i] = s;
        }

        for (int v = 3; v >= 0; v--)
        {
            matrices.Clear();
            colors.Clear();

            for (int i = fallingSpecks.Count - 1; i >= 0; i--)
            {
                FallingSpeck s = fallingSpecks[i];
                if (s.variant != v) continue;

                float lifeRatio = s.age / s.lifetime;
                float fade = lifeRatio - 0.75f > 0f ? Mathf.Clamp01((1f - lifeRatio) / 0.25f) : 1f;
                float sunlitGlint = 1.05f + 0.35f * Mathf.Max(0f, Mathf.Sin(s.spinAngle * Mathf.Deg2Rad * 2f));

                Quaternion rot = camRot * Quaternion.Euler(0f, 0f, s.spinAngle);
                matrices.Add(Matrix4x4.TRS(s.position, rot, Vector3.one * s.size));
                colors.Add(new Vector4(
                    Mathf.Min(1.6f, s.color.r * sunlitGlint),
                    Mathf.Min(1.6f, s.color.g * sunlitGlint),
                    Mathf.Min(1.6f, s.color.b * sunlitGlint),
                    s.color.a * fade
                ));

                if (matrices.Count == 1023)
                {
                    FlushFallingBatch(cachedHolder.GetVariantMesh(v));
                }
            }

            if (matrices.Count > 0)
            {
                FlushFallingBatch(cachedHolder.GetVariantMesh(v));
            }
        }
    }

    private void FlushFallingBatch(Mesh mesh)
    {
        propBlock.Clear();
        propBlock.SetVectorArray("_BaseColor", colors);
        propBlock.SetVectorArray("_Color", colors);

        Graphics.DrawMeshInstanced(
            mesh,
            0,
            cachedHolder.dustMaterial,
            matrices,
            propBlock,
            UnityEngine.Rendering.ShadowCastingMode.Off,
            false,
            gameObject.layer
        );

        matrices.Clear();
        colors.Clear();
    }
}
