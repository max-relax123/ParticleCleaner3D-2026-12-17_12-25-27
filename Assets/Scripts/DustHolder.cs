using System;
using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class DustHolder : MonoBehaviour
{
    [Serializable]
    public struct DustPoint
    {
        public Vector3 localPosition;
        public Vector3 localNormal;
        public float size;
        public Color color;
        public float rotation;
        public int variant;
    }

    public Material dustMaterial;
    [Range(0.2f, 5f)]
    public float sparkleIntensity = 1.5f;
    [Range(0.2f, 3f)]
    public float speckSizeMultiplier = 1f;
    public List<DustPoint> points = new List<DustPoint>();

    private List<Mesh> variantMeshes;
    private MaterialPropertyBlock propBlock;
    private readonly List<Matrix4x4> matrices = new List<Matrix4x4>(1023);
    private readonly List<Vector4> colors = new List<Vector4>(1023);
    private Light cachedSun;

    public Mesh GetVariantMesh(int variant)
    {
        EnsureResources();
        int clamped = Mathf.Clamp(variant, 0, 3);
        return variantMeshes[clamped];
    }

    public void AddPoint(Vector3 localPos, float size, Color color, float rotation = 0f, int variant = 0)
    {
        AddPointWithNormal(localPos, Vector3.back, size, color, rotation, variant);
    }

    public void AddPointWithNormal(Vector3 localPos, Vector3 localNorm, float size, Color color, float rotation = 0f, int variant = 0)
    {
        points.Add(new DustPoint
        {
            localPosition = localPos,
            localNormal = localNorm.sqrMagnitude > 0.001f ? localNorm.normalized : Vector3.back,
            size = size,
            color = color,
            rotation = rotation,
            variant = variant
        });
    }

    public void ClearAll()
    {
        points.Clear();
    }

    public void RebuildParticles()
    {
    }

    void OnEnable()
    {
        EnsureResources();
    }

    void LateUpdate()
    {
        if (points == null || points.Count == 0 || dustMaterial == null) return;

        EnsureResources();

        if (cachedSun == null)
        {
            cachedSun = FindFirstObjectByType<Light>();
        }

        Camera cam = Camera.current != null ? Camera.current : Camera.main;
        Vector3 lightDir = cachedSun != null ? -cachedSun.transform.forward : new Vector3(0.4f, 0.8f, -0.4f).normalized;
        Color sunColor = cachedSun != null ? cachedSun.color * Mathf.Max(1f, cachedSun.intensity) : Color.white;

        for (int v = 3; v >= 0; v--)
        {
            matrices.Clear();
            colors.Clear();

            for (int i = points.Count - 1; i >= 0; i--)
            {
                DustPoint p = points[i];
                if ((p.variant & 3) != v) continue;

                Vector3 worldPos = transform.TransformPoint(p.localPosition);
                Vector3 worldNormal = transform.TransformDirection(p.localNormal).normalized;

                Vector3 refUp = Mathf.Abs(Vector3.Dot(worldNormal, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
                Quaternion surfaceAlign = Quaternion.LookRotation(-worldNormal, refUp);
                Quaternion speckRot = surfaceAlign * Quaternion.Euler(0f, 0f, p.rotation);

                float glint = 1.25f;
                if (cam != null)
                {
                    Vector3 viewDir = (cam.transform.position - worldPos).normalized;
                    Vector3 halfVec = (lightDir + viewDir).normalized;
                    float ndotl = Mathf.Clamp01(Vector3.Dot(worldNormal, lightDir) * 0.65f + 0.35f);
                    float spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(worldNormal, halfVec)), 8f);
                    float fresnel = Mathf.Pow(1f - Mathf.Abs(Vector3.Dot(worldNormal, viewDir)), 1.6f);
                    glint = (1.15f + (ndotl * 0.6f) + (spec * 2.2f) + (fresnel * 1.4f)) * sparkleIntensity;
                }

                Vector3 worldScale = Vector3.one * (p.size * 0.42f * speckSizeMultiplier);
                matrices.Add(Matrix4x4.TRS(worldPos, speckRot, worldScale));

                float r = Mathf.Min(3.5f, p.color.r * sunColor.r * glint);
                float g = Mathf.Min(3.5f, p.color.g * sunColor.g * glint);
                float b = Mathf.Min(3.5f, p.color.b * sunColor.b * glint);
                float a = Mathf.Clamp01(p.color.a * 1.25f);

                colors.Add(new Vector4(r, g, b, a));

                if (matrices.Count == 1023)
                {
                    FlushBatch(variantMeshes[v]);
                }
            }

            if (matrices.Count > 0)
            {
                FlushBatch(variantMeshes[v]);
            }
        }
    }

    private void FlushBatch(Mesh mesh)
    {
        propBlock.Clear();
        propBlock.SetVectorArray("_BaseColor", colors);
        propBlock.SetVectorArray("_Color", colors);

        Graphics.DrawMeshInstanced(
            mesh,
            0,
            dustMaterial,
            matrices,
            propBlock,
            UnityEngine.Rendering.ShadowCastingMode.Off,
            false,
            gameObject.layer
        );

        matrices.Clear();
        colors.Clear();
    }

    private void EnsureResources()
    {
        if (variantMeshes == null || variantMeshes.Count != 4 || variantMeshes[0] == null)
        {
            variantMeshes = new List<Mesh>(4);
            for (int v = 0; v != 4; v++)
            {
                float uMin = (v % 2) * 0.5f;
                float vMin = (v / 2) * 0.5f;
                float uMax = uMin + 0.5f;
                float vMax = vMin + 0.5f;

                Mesh m = new Mesh();
                m.SetVertices(new List<Vector3>
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3( 0.5f, -0.5f, 0f),
                    new Vector3(-0.5f,  0.5f, 0f),
                    new Vector3( 0.5f,  0.5f, 0f)
                });
                m.SetUVs(0, new List<Vector2>
                {
                    new Vector2(uMin, vMin),
                    new Vector2(uMax, vMin),
                    new Vector2(uMin, vMax),
                    new Vector2(uMax, vMax)
                });
                m.SetTriangles(new List<int> { 0, 2, 1, 2, 3, 1 }, 0);
                m.RecalculateBounds();
                variantMeshes.Add(m);
            }
        }

        if (propBlock == null)
        {
            propBlock = new MaterialPropertyBlock();
        }

        if (dustMaterial != null && !dustMaterial.enableInstancing)
        {
            dustMaterial.enableInstancing = true;
        }
    }
}
