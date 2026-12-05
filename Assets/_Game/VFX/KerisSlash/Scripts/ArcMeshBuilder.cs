using UnityEngine;

namespace Pucaci.VFX
{
    /// <summary>
    /// Membangun mesh lengkung bulan sabit tipis prosedural untuk efek tebasan keris.
    /// Menggunakan buffer pre-alokasi agar tidak memicu alokasi memori berulang.
    /// </summary>
    public static class ArcMeshBuilder
    {
        public const int DefaultSegments = 24;

        public static Mesh CreateArcMesh(float radius, float maxWidth, float sweepAngleDeg, int segments = DefaultSegments)
        {
            var mesh = new Mesh
            {
                name = "KerisSlashArcMesh"
            };
            mesh.MarkDynamic();

            int seg = Mathf.Max(4, segments);
            int vertCount = (seg + 1) * 2;
            var vertices = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var colors = new Color[vertCount];
            var triangles = new int[seg * 6];

            FillArcBuffers(vertices, uvs, colors, triangles, radius, maxWidth, sweepAngleDeg, seg);

            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static void UpdateArcMesh(Mesh mesh, Vector3[] vertices, Vector2[] uvs, Color[] colors, int[] triangles,
            float radius, float maxWidth, float sweepAngleDeg, int segments)
        {
            if (mesh == null) return;
            FillArcBuffers(vertices, uvs, colors, triangles, radius, maxWidth, sweepAngleDeg, segments);
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
        }

        private static void FillArcBuffers(Vector3[] vertices, Vector2[] uvs, Color[] colors, int[] triangles,
            float radius, float maxWidth, float sweepAngleDeg, int segments)
        {
            float halfAngleRad = sweepAngleDeg * 0.5f * Mathf.Deg2Rad;
            float startAngle = -halfAngleRad;
            float endAngle = halfAngleRad;

            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments; // 0 = ekor, 1 = kepala
                float angle = Mathf.Lerp(startAngle, endAngle, t);

                // Meruncing ke nol di kedua ujung (t=0 dan t=1), maksimum di tengah
                float taper = Mathf.Sin(t * Mathf.PI);
                float width = maxWidth * taper;

                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                // Lengkung berada di bidang XZ lokal (mengarah ke +Z di depan tangan)
                Vector3 dir = new Vector3(sin, 0f, cos);
                float rInner = Mathf.Max(0.01f, radius - width * 0.5f);
                float rOuter = radius + width * 0.5f;

                int vIdx = i * 2;
                vertices[vIdx] = dir * rInner;
                vertices[vIdx + 1] = dir * rOuter;

                uvs[vIdx] = new Vector2(t, 0f);
                uvs[vIdx + 1] = new Vector2(t, 1f);

                // Alpha memudar dari kepala (1) ke ekor (0)
                float headFade = Mathf.Pow(t, 1.4f);
                colors[vIdx] = new Color(1f, 1f, 1f, headFade);
                colors[vIdx + 1] = new Color(1f, 1f, 1f, headFade);

                if (i < segments)
                {
                    int tIdx = i * 6;
                    triangles[tIdx] = vIdx;
                    triangles[tIdx + 1] = vIdx + 1;
                    triangles[tIdx + 2] = vIdx + 2;

                    triangles[tIdx + 3] = vIdx + 1;
                    triangles[tIdx + 4] = vIdx + 3;
                    triangles[tIdx + 5] = vIdx + 2;
                }
            }
        }
    }
}
