using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class DustHolder : MonoBehaviour
{
    [System.Serializable]
    public struct DustPoint
    {
        public Vector3 localPosition;
        public float size;
        public Color color;
    }

    public Material dustMaterial;
    public List<DustPoint> points = new List<DustPoint>();

    private Mesh quadMesh;
    private MaterialPropertyBlock propBlock;
    private readonly List<Matrix4x4> matrices = new List<Matrix4x4>(1023);
    private readonly List<Vector4> colors = new List<Vector4>(1023);

    public Mesh QuadMesh
    {
        get
        {
            EnsureResources();
            return quadMesh;
        }
    }

    public void AddPoint(Vector3 localPos, float size, Color color)
    {
        points.Add(new DustPoint
        {
            localPosition = localPos,
            size = size,
            color = color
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

        Camera cam = Camera.current != null ? Camera.current : Camera.main;
        Quaternion billboardRot = cam != null ? cam.transform.rotation : Quaternion.identity;

        int total = points.Count;
        int index = 0;

        while (index < total)
        {
            int batchCount = Mathf.Min(1023, total - index);
            matrices.Clear();
            colors.Clear();

            for (int i = 0; i < batchCount; i++)
            {
                int globalIdx = index + i;
                DustPoint p = points[globalIdx];
                Vector3 worldPos = transform.TransformPoint(p.localPosition);

                float shimmer = Application.isPlaying
                    ? 0.85f + 0.25f * Mathf.Sin(Time.time * 2.5f + globalIdx * 1.37f)
                    : 1f;

                Vector3 worldScale = Vector3.one * p.size;
                matrices.Add(Matrix4x4.TRS(worldPos, billboardRot, worldScale));
                colors.Add(new Vector4(p.color.r * shimmer, p.color.g * shimmer, p.color.b * shimmer, p.color.a));
            }

            propBlock.Clear();
            propBlock.SetVectorArray("_BaseColor", colors);
            propBlock.SetVectorArray("_Color", colors);

            Graphics.DrawMeshInstanced(
                quadMesh,
                0,
                dustMaterial,
                matrices,
                propBlock,
                UnityEngine.Rendering.ShadowCastingMode.Off,
                false,
                gameObject.layer
            );

            index += batchCount;
        }
    }

    private void EnsureResources()
    {
        if (quadMesh == null)
        {
            quadMesh = new Mesh();
            quadMesh.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f)
            };
            quadMesh.uv = new Vector2[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            quadMesh.triangles = new int[] { 0, 2, 1, 2, 3, 1 };
            quadMesh.RecalculateBounds();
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
