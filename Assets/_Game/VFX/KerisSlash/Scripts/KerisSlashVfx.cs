using UnityEngine;

namespace Pucaci.VFX
{
    /// <summary>
    /// Pengontrol efek visual tebasan keris (Trail, Percikan, Point Light singkat, dan Arc Mesh prosedural).
    /// Kosmetik murni, tanpa NetworkIdentity, dan menggunakan satu instance berulang tanpa alokasi per tebasan.
    /// </summary>
    public class KerisSlashVfx : MonoBehaviour
    {
        [Header("Ukuran & Skala")]
        [Tooltip("Panjang bilah keris dalam meter (diukur dari model keris terpasang)")]
        [SerializeField] private float bladeLength = 0.40f;
        [SerializeField] private float sizeMultiplier = 1.85f;
        [Range(0.2f, 2.5f)]
        [SerializeField] private float intensity = 1.5f;

        [Header("Palet Warna (Merah Tradisional)")]
        [SerializeField] private Color colorCore = new Color(1.0f, 0.42f, 0.35f, 1.0f);   // #FF6B5A
        [SerializeField] private Color colorMain = new Color(0.847f, 0.118f, 0.118f, 1.0f); // #D81E1E
        [SerializeField] private Color colorEdge = new Color(0.353f, 0.039f, 0.039f, 1.0f); // #5A0A0A

        [Header("Waktu Tebasan (< 0.4 detik)")]
        [SerializeField] private float appearDuration = 0.06f;
        [SerializeField] private float fadeDuration = 0.24f;
        [SerializeField] private float trailEmitDuration = 0.22f;
        [SerializeField] private float sweepAngle = 140f;

        [Header("Pencahayaan Singkat")]
        [SerializeField] private bool useLight = true;
        [SerializeField] private float lightDuration = 0.12f;
        [SerializeField] private float lightRange = 2.5f;
        [SerializeField] private float lightMaxIntensity = 1.6f;

        [Header("Referensi Komponen Prefab")]
        [SerializeField] private TrailRenderer bladeTrail;
        [SerializeField] private ParticleSystem sparkParticles;
        [SerializeField] private Light slashPointLight;
        [SerializeField] private Transform arcPivot;
        [SerializeField] private MeshFilter arcMeshFilter;
        [SerializeField] private MeshRenderer arcMeshRenderer;

        private Mesh arcMesh;
        private MaterialPropertyBlock propBlock;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

        private bool isPlaying = false;
        private float elapsed = 0f;
        private int currentComboIndex = 0;

        // Buffer pre-alokasi untuk update mesh jika parameter diubah di Inspector
        private Vector3[] vertBuf;
        private Vector2[] uvBuf;
        private Color[] colBuf;
        private int[] triBuf;
        private float lastBuiltRadius = -1f;
        private float lastBuiltWidth = -1f;

        private void Awake()
        {
            propBlock = new MaterialPropertyBlock();
            EnsureArcMesh();
            ApplyStaticSettings();
            ResetVisualsImmediate();
        }

        private void EnsureArcMesh()
        {
            if (arcMeshFilter == null) return;

            int seg = ArcMeshBuilder.DefaultSegments;
            int vertCount = (seg + 1) * 2;
            vertBuf = new Vector3[vertCount];
            uvBuf = new Vector2[vertCount];
            colBuf = new Color[vertCount];
            triBuf = new int[seg * 6];

            float radius = GetArcRadius();
            float width = GetArcMaxWidth();
            arcMesh = ArcMeshBuilder.CreateArcMesh(radius, width, sweepAngle, seg);
            arcMeshFilter.sharedMesh = arcMesh;
            lastBuiltRadius = radius;
            lastBuiltWidth = width;
        }

        private float GetArcRadius() => Mathf.Max(0.45f, bladeLength * 1.35f * sizeMultiplier);
        private float GetArcMaxWidth() => Mathf.Max(0.14f, bladeLength * 0.34f * sizeMultiplier);

        private void ApplyStaticSettings()
        {
            if (bladeTrail != null)
            {
                bladeTrail.time = Mathf.Clamp(trailEmitDuration, 0.12f, 0.25f);
                bladeTrail.startWidth = Mathf.Max(0.015f, bladeLength * 0.14f * sizeMultiplier);
                bladeTrail.endWidth = 0f;

                var grad = new Gradient();
                grad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(colorCore, 0f),
                        new GradientColorKey(colorMain, 0.45f),
                        new GradientColorKey(colorEdge, 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0.95f * Mathf.Clamp01(intensity), 0f),
                        new GradientAlphaKey(0.55f * Mathf.Clamp01(intensity), 0.5f),
                        new GradientAlphaKey(0f, 1f)
                    }
                );
                bladeTrail.colorGradient = grad;
            }

            if (slashPointLight != null)
            {
                slashPointLight.type = LightType.Point;
                slashPointLight.color = colorMain;
                slashPointLight.range = Mathf.Clamp(lightRange, 2.0f, 3.0f);
                slashPointLight.shadows = LightShadows.None;
            }
        }

        public void Play(int comboIndex = 0)
        {
            currentComboIndex = comboIndex;
            isPlaying = true;
            elapsed = 0f;

            // Update mesh hanya jika ukuran berubah di Inspector
            float targetRadius = GetArcRadius();
            float targetWidth = GetArcMaxWidth();
            if (arcMesh != null && (!Mathf.Approximately(targetRadius, lastBuiltRadius) || !Mathf.Approximately(targetWidth, lastBuiltWidth)))
            {
                ArcMeshBuilder.UpdateArcMesh(arcMesh, vertBuf, uvBuf, colBuf, triBuf,
                    targetRadius, targetWidth, sweepAngle, ArcMeshBuilder.DefaultSegments);
                lastBuiltRadius = targetRadius;
                lastBuiltWidth = targetWidth;
            }

            ApplyStaticSettings();
            ApplyComboOrientation(comboIndex);

            if (bladeTrail != null)
            {
                bladeTrail.Clear();
                bladeTrail.emitting = true;
            }

            if (sparkParticles != null)
            {
                int burstCount = Mathf.Clamp(Mathf.RoundToInt(10f * intensity), 6, 14);
                sparkParticles.Emit(burstCount);
            }

            if (slashPointLight != null)
            {
                slashPointLight.enabled = useLight;
                slashPointLight.intensity = useLight ? lightMaxIntensity * intensity : 0f;
            }

            if (arcMeshRenderer != null)
            {
                arcMeshRenderer.enabled = true;
                UpdateArcMaterialAlpha(0.15f, 0f);
            }
        }

        public void Stop()
        {
            isPlaying = false;
            ResetVisualsImmediate();
        }

        private void ResetVisualsImmediate()
        {
            if (bladeTrail != null)
            {
                bladeTrail.emitting = false;
                bladeTrail.Clear();
            }

            if (slashPointLight != null)
            {
                slashPointLight.enabled = false;
                slashPointLight.intensity = 0f;
            }

            if (arcMeshRenderer != null)
            {
                arcMeshRenderer.enabled = false;
            }
        }

        private void ApplyComboOrientation(int comboIndex)
        {
            if (arcPivot == null) return;

            bool flip = (comboIndex % 2) != 0;
            float tiltZ = flip ? -28f : 28f;
            if (comboIndex % 3 == 2)
            {
                tiltZ = 8f; // Tusukan/finisher lebih mendatar
            }

            Transform rootTr = transform.root != null ? transform.root : transform;
            arcPivot.position = rootTr.position + Vector3.up * 1.12f + rootTr.forward * 0.12f;
            arcPivot.rotation = rootTr.rotation * Quaternion.Euler(0f, 0f, tiltZ);
            arcPivot.localScale = new Vector3(flip ? -1f : 1f, 1f, 1f);

            if (sparkParticles != null)
            {
                sparkParticles.transform.position = rootTr.position + Vector3.up * 1.12f + rootTr.forward * 0.72f;
                sparkParticles.transform.rotation = rootTr.rotation;
            }
        }

        private void Update()
        {
            if (!isPlaying) return;

            elapsed += Time.deltaTime;
            float totalDuration = Mathf.Min(0.38f, appearDuration + fadeDuration);

            // 1. Trail aktif hanya selama ayunan
            if (bladeTrail != null && elapsed >= trailEmitDuration)
            {
                bladeTrail.emitting = false;
            }

            // 2. Point light merah singkat (0.10 - 0.15s)
            if (slashPointLight != null && slashPointLight.enabled)
            {
                if (!useLight || elapsed >= lightDuration)
                {
                    slashPointLight.enabled = false;
                    slashPointLight.intensity = 0f;
                }
                else
                {
                    float lightT = 1f - (elapsed / Mathf.Max(0.01f, lightDuration));
                    slashPointLight.intensity = lightMaxIntensity * intensity * lightT;
                }
            }

            // 3. Lengkung tebasan (muncul cepat 0.08s lalu memudar)
            if (arcMeshRenderer != null && arcMeshRenderer.enabled)
            {
                float alpha;
                if (elapsed < appearDuration)
                {
                    alpha = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, appearDuration));
                }
                else
                {
                    float fadeT = (elapsed - appearDuration) / Mathf.Max(0.01f, fadeDuration);
                    alpha = 1f - Mathf.Clamp01(fadeT);
                }

                float uvScroll = (elapsed / Mathf.Max(0.01f, totalDuration)) * 0.35f;
                UpdateArcMaterialAlpha(alpha, uvScroll);

                if (arcPivot != null)
                {
                    float sweepProgress = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, totalDuration));
                    float rotDir = (currentComboIndex % 2) != 0 ? -1f : 1f;
                    float yaw = Mathf.Lerp(-28f * rotDir, 32f * rotDir, sweepProgress);
                    float tiltZ = (currentComboIndex % 2) != 0 ? -28f : 28f;
                    if (currentComboIndex % 3 == 2) tiltZ = 8f;
                    Transform rootTr = transform.root != null ? transform.root : transform;
                    arcPivot.position = rootTr.position + Vector3.up * 1.12f + rootTr.forward * 0.12f;
                    arcPivot.rotation = rootTr.rotation * Quaternion.Euler(0f, yaw, tiltZ);
                }
            }

            if (elapsed >= totalDuration)
            {
                isPlaying = false;
                if (arcMeshRenderer != null) arcMeshRenderer.enabled = false;
                if (slashPointLight != null) slashPointLight.enabled = false;
                if (bladeTrail != null) bladeTrail.emitting = false;
            }
        }

        private void UpdateArcMaterialAlpha(float alphaFactor, float uvOffsetX)
        {
            if (arcMeshRenderer == null || propBlock == null) return;

            arcMeshRenderer.GetPropertyBlock(propBlock);
            Color c = Color.Lerp(colorMain, colorCore, alphaFactor * 0.65f);
            c.a = Mathf.Clamp01(alphaFactor * 0.9f * intensity);
            propBlock.SetColor(BaseColorId, c);
            propBlock.SetColor(ColorId, c);
            propBlock.SetVector(BaseMapStId, new Vector4(1f, 1f, -uvOffsetX, 0f));
            arcMeshRenderer.SetPropertyBlock(propBlock);
        }
    }
}
