using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Pucaci.Player;

namespace Pucaci.UI
{
    /// <summary>
    /// UI Indikator untuk mekanik Menyekik (Choke) Kuntilanak.
    /// Menampilkan:
    /// 1. Bar durasi dan progres cekikan (0.0s hingga 5.0s / 100%).
    /// 2. Cincin radial progres melingkar tepat di sekeliling crosshair (Crosshair Radial Ring).
    /// 3. Prompt aksi saat dekat mangsa ("[E] / [Klik Kiri] Cekik Korban").
    /// 4. Peringatan panik dan hitung mundur kritis bagi korban yang sedang dicekik.
    /// </summary>
    public class ChokeHUDUI : MonoBehaviour
    {
        public static ChokeHUDUI Instance { get; private set; }

        [Header("Target")]
        [SerializeField] private KuntilanakChokeMechanic localChokeMechanic;
        [SerializeField] private CharacterModelManager modelManager;

        [Header("UI Components")]
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private Image fillImage;
        [SerializeField] private Image backgroundImage;
        [SerializeField] private Image borderImage;
        [SerializeField] private TextMeshProUGUI statusText;
        [SerializeField] private TextMeshProUGUI timerText;
        [SerializeField] private Image crosshairRadialRing;
        [SerializeField] private Image crosshairRadialRingBG;

        [Header("Colors")]
        [SerializeField] private Color chokerColor = new Color(1.0f, 0.55f, 0.15f, 1.0f); // Oranye pemburu
        [SerializeField] private Color lethalColor = new Color(1.0f, 0.15f, 0.15f, 1.0f); // Merah letal
        [SerializeField] private Color victimPanicColor = new Color(1.0f, 0.12f, 0.12f, 1.0f); // Merah bahaya korban
        [SerializeField] private Color cooldownColor = new Color(0.35f, 0.65f, 0.95f, 0.95f); // Cyan/biru cooldown

        [Header("Settings")]
        [SerializeField] private float fadeSpeed = 8f;

        private RectTransform panelRect;
        private Vector3 initialScale = Vector3.one;
        private Image blackVignetteImage;
        private Image blackoutImage;
        private Image redHitImage;
        private Image topEyelidImage;
        private Image bottomEyelidImage;
        private PlayerHealth localHealth;
        private SpectatorController localSpectator;
        private float currentBlackAlpha = 0f;
        private float currentVignetteAlpha = 0f;
        private float currentRedHitAlpha = 0f;
        private float currentEyelidClose = 0f;

        // Posisi saat aktif mengangkat/mencekik (tengah layar di bawah crosshair)
        private readonly Vector2 centerAnchor = new Vector2(0.5f, 0.5f);
        private readonly Vector2 centerPos = new Vector2(0f, -85f);
        private readonly Vector2 centerSize = new Vector2(380f, 34f);

        private void Awake()
        {
            if (Instance == null) Instance = this;
            if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
            panelRect = transform as RectTransform;
            initialScale = panelRect != null ? panelRect.localScale : Vector3.one;

            if (canvasGroup != null)
            {
                canvasGroup.alpha = 0f;
            }

            EnsureCrosshairRadialRing();
            EnsureScreenOverlays();
        }

        private void Start()
        {
            if (localChokeMechanic == null)
            {
                TryFindLocalPlayer();
            }
            EnsureCrosshairRadialRing();
            EnsureScreenOverlays();
        }

        public void TriggerRedHitFlash(float intensity = 0.85f)
        {
            EnsureScreenOverlays();
            currentRedHitAlpha = Mathf.Max(currentRedHitAlpha, Mathf.Clamp01(intensity));
        }

        private void EnsureScreenOverlays()
        {
            if (blackVignetteImage != null && blackoutImage != null && redHitImage != null && topEyelidImage != null && bottomEyelidImage != null) return;

            GameObject overlayCanvasObj = GameObject.Find("ChokeScreenEffectsCanvas");
            Canvas overlayCanvas;
            if (overlayCanvasObj == null)
            {
                overlayCanvasObj = new GameObject("ChokeScreenEffectsCanvas", typeof(Canvas), typeof(CanvasScaler));
                overlayCanvas = overlayCanvasObj.GetComponent<Canvas>();
                overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                overlayCanvas.sortingOrder = 50;
                var scaler = overlayCanvasObj.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
            }
            else
            {
                overlayCanvas = overlayCanvasObj.GetComponent<Canvas>();
            }

            Transform targetRoot = overlayCanvas.transform;
            Sprite vignetteSprite = CreateProceduralVignetteSprite(256);

            if (blackVignetteImage == null)
            {
                blackVignetteImage = CreateFullScreenOverlay(targetRoot, "ChokeBlackVignette", vignetteSprite, new Color(0f, 0f, 0f, 0f), 0);
            }
            if (blackoutImage == null)
            {
                blackoutImage = CreateFullScreenOverlay(targetRoot, "DeathBlackoutOverlay", null, new Color(0f, 0f, 0f, 0f), 1);
            }
            if (redHitImage == null)
            {
                redHitImage = CreateFullScreenOverlay(targetRoot, "KerisRedHitOverlay", vignetteSprite, new Color(0.85f, 0.04f, 0.06f, 0f), 2);
            }
            if (topEyelidImage == null)
            {
                topEyelidImage = CreateFullScreenOverlay(targetRoot, "ChokeTopEyelid", CreateEyelidGradientSprite(128, true), Color.black, 3);
                topEyelidImage.rectTransform.anchorMin = new Vector2(0f, 1f);
                topEyelidImage.rectTransform.anchorMax = new Vector2(1f, 1f);
            }
            if (bottomEyelidImage == null)
            {
                bottomEyelidImage = CreateFullScreenOverlay(targetRoot, "ChokeBottomEyelid", CreateEyelidGradientSprite(128, false), Color.black, 4);
                bottomEyelidImage.rectTransform.anchorMin = new Vector2(0f, 0f);
                bottomEyelidImage.rectTransform.anchorMax = new Vector2(1f, 0f);
            }
        }

        private static Sprite CreateEyelidGradientSprite(int height, bool isTop)
        {
            var tex = new Texture2D(4, height, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color[] colors = new Color[4 * height];
            for (int y = 0; y < height; y++)
            {
                float t = (y + 0.5f) / height; // 0 = bottom, 1 = top
                float edge = isTop ? t : (1f - t);
                // Bagian luar solid hitam pekat, bagian dalam kelopak mata melandai halus
                float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edge * 3.2f));
                for (int x = 0; x < 4; x++)
                {
                    colors[y * 4 + x] = new Color(0f, 0f, 0f, alpha);
                }
            }
            tex.SetPixels(colors);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 4, height), new Vector2(0.5f, 0.5f));
        }

        private static Image CreateFullScreenOverlay(Transform canvasRoot, string objName, Sprite sprite, Color initialColor, int siblingIndex)
        {
            var existing = canvasRoot.Find(objName);
            GameObject go;
            if (existing != null)
            {
                go = existing.gameObject;
            }
            else
            {
                go = new GameObject(objName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                go.transform.SetParent(canvasRoot, false);
                go.transform.SetSiblingIndex(siblingIndex);
            }

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = go.GetComponent<Image>();
            if (sprite != null) img.sprite = sprite;
            img.color = initialColor;
            img.raycastTarget = false;
            img.enabled = true;
            return img;
        }

        private static Sprite CreateProceduralVignetteSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color[] colors = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float alpha = Mathf.SmoothStep(0.30f, 1.15f, dist);
                    colors[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels(colors);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private void EnsureCrosshairRadialRing()
        {
            if (crosshairRadialRing != null && crosshairRadialRingBG != null) return;

            var crosshair = GameObject.Find("CrosshairDot");
            if (crosshair == null) return;

            Sprite ringSprite = CreateProceduralRingSprite(64, 4f);

            // 1. Cincin latar belakang redup (Background Ring)
            var existingBg = crosshair.transform.Find("ChokeRadialRing_BG");
            if (existingBg != null)
            {
                crosshairRadialRingBG = existingBg.GetComponent<Image>();
            }
            else
            {
                var bgObj = new GameObject("ChokeRadialRing_BG", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                bgObj.transform.SetParent(crosshair.transform, false);
                bgObj.transform.SetAsFirstSibling();

                var rtBg = bgObj.GetComponent<RectTransform>();
                rtBg.anchorMin = new Vector2(0.5f, 0.5f);
                rtBg.anchorMax = new Vector2(0.5f, 0.5f);
                rtBg.anchoredPosition = Vector2.zero;
                rtBg.sizeDelta = new Vector2(46f, 46f);

                crosshairRadialRingBG = bgObj.GetComponent<Image>();
                crosshairRadialRingBG.sprite = ringSprite;
                crosshairRadialRingBG.color = new Color(0.1f, 0.1f, 0.1f, 0.35f);
                crosshairRadialRingBG.raycastTarget = false;
                crosshairRadialRingBG.enabled = false;
            }

            // 2. Cincin pengisi progress radial (Foreground Fill Ring)
            var existing = crosshair.transform.Find("ChokeRadialRing");
            if (existing != null)
            {
                crosshairRadialRing = existing.GetComponent<Image>();
            }
            else
            {
                var ringObj = new GameObject("ChokeRadialRing", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                ringObj.transform.SetParent(crosshair.transform, false);

                var rt = ringObj.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(46f, 46f);

                crosshairRadialRing = ringObj.GetComponent<Image>();
                crosshairRadialRing.sprite = ringSprite;
                crosshairRadialRing.type = Image.Type.Filled;
                crosshairRadialRing.fillMethod = Image.FillMethod.Radial360;
                crosshairRadialRing.fillOrigin = (int)Image.Origin360.Top;
                crosshairRadialRing.fillClockwise = true;
                crosshairRadialRing.color = chokerColor;
                crosshairRadialRing.raycastTarget = false;
                crosshairRadialRing.enabled = false;
            }
        }

        private static Sprite CreateProceduralRingSprite(int size, float ringWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
            float rOuter = size * 0.46f;
            float rInner = rOuter - ringWidth;

            Color[] colors = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    float alpha = 0f;
                    if (d <= rOuter && d >= rInner)
                    {
                        float edge1 = Mathf.Clamp01((rOuter - d) * 2.0f);
                        float edge2 = Mathf.Clamp01((d - rInner) * 2.0f);
                        alpha = Mathf.Min(edge1, edge2);
                    }
                    colors[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels(colors);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private void TryFindLocalPlayer()
        {
            var players = FindObjectsOfType<PlayerCharacterController>();
            foreach (var p in players)
            {
                var netSetup = p.GetComponent<Pucaci.Network.PlayerNetworkSetup>();
                bool isLocal = (netSetup == null) || (p.TryGetComponent<Mirror.NetworkIdentity>(out var id) && id.isLocalPlayer);
                if (isLocal)
                {
                    localChokeMechanic = p.GetComponent<KuntilanakChokeMechanic>();
                    modelManager = p.GetComponent<CharacterModelManager>();
                    localHealth = p.GetComponent<PlayerHealth>();
                    localSpectator = p.GetComponent<SpectatorController>();
                    break;
                }
            }
        }

        private void Update()
        {
            if (crosshairRadialRing == null || crosshairRadialRingBG == null)
            {
                EnsureCrosshairRadialRing();
            }

            // Panel informasi teks/box disembunyikan total sesuai permintaan ("informasi nya gausah")
            if (canvasGroup != null && canvasGroup.alpha > 0f)
            {
                canvasGroup.alpha = 0f;
            }

            if (localChokeMechanic == null)
            {
                TryFindLocalPlayer();
                if (localChokeMechanic == null)
                {
                    if (crosshairRadialRing != null) crosshairRadialRing.enabled = false;
                    if (crosshairRadialRingBG != null) crosshairRadialRingBG.enabled = false;
                    return;
                }
            }

            bool isChoking = localChokeMechanic.IsChoking;
            bool isBeingChoked = localChokeMechanic.IsBeingChoked;

            // HANYA UI BULAT (Radial Ring pada Crosshair) yang aktif saat sedang diangkat & dicekik
            if (isChoking || isBeingChoked)
            {
                float progress = localChokeMechanic.ChokeProgress;

                if (crosshairRadialRingBG != null)
                {
                    crosshairRadialRingBG.enabled = true;
                }

                if (crosshairRadialRing != null)
                {
                    crosshairRadialRing.enabled = true;
                    crosshairRadialRing.fillAmount = progress;
                    crosshairRadialRing.color = isBeingChoked
                        ? Color.Lerp(victimPanicColor, Color.white, Mathf.PingPong(Time.time * 8f, 1f) * 0.4f)
                        : Color.Lerp(chokerColor, lethalColor, progress);
                }
            }
            else
            {
                // Setelah selesai: langsung hilang total agar layar bersih dan tidak mengganggu
                if (crosshairRadialRing != null) crosshairRadialRing.enabled = false;
                if (crosshairRadialRingBG != null) crosshairRadialRingBG.enabled = false;
            }

            UpdateScreenOverlays(isBeingChoked);
        }

        private void UpdateScreenOverlays(bool isBeingChoked)
        {
            EnsureScreenOverlays();

            bool isDead = localHealth != null && localHealth.IsDead;
            bool isSpectating = localSpectator != null && localSpectator.IsSpectating;
            float hpNorm = localHealth != null ? localHealth.HealthNormalized : 1f;

            float targetVignette = 0f;
            float targetBlack = 0f;
            float targetEyelid = 0f;

            bool isGhostWaitingRespawn = isDead && localHealth != null &&
                (localHealth.GhostRespawnRemainingSeconds > 0f ||
                 (localSpectator != null && localSpectator.IsSelfCorpseSpectate));

            bool isGameOver = Pucaci.Gameplay.SesajenManager.Instance != null && Pucaci.Gameplay.SesajenManager.Instance.IsGameOver;
            if (isGameOver || isGhostWaitingRespawn)
            {
                targetVignette = 0f;
                targetBlack = 0f;
                targetEyelid = 0f;
            }
            else if (isDead && !isSpectating)
            {
                targetVignette = 1f;
                targetBlack = 1f;
                targetEyelid = 1f;
            }
            else if (isBeingChoked)
            {
                float progress = localChokeMechanic != null ? localChokeMechanic.ChokeProgress : 0f;
                // Dari terang (0) ke gelap menutup seperti kelopak mata tertutup (1)
                targetEyelid = Mathf.SmoothStep(0f, 1f, progress);
                targetVignette = Mathf.SmoothStep(0f, 1f, progress);
                targetBlack = Mathf.Pow(Mathf.Clamp01(progress), 1.25f);
            }
            else if (!isDead && hpNorm <= 0.40f)
            {
                float lowT = 1f - (hpNorm / 0.40f);
                float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 5f);
                targetVignette = Mathf.Clamp01(lowT * 0.95f * pulse);
                targetBlack = Mathf.Clamp01(Mathf.Max(0f, lowT - 0.55f) * 1.4f);
            }

            float overlayFadeSpeed = isBeingChoked ? 10.0f : (isDead ? 3.5f : 5.5f);
            currentVignetteAlpha = Mathf.MoveTowards(currentVignetteAlpha, targetVignette, Time.deltaTime * overlayFadeSpeed);
            currentBlackAlpha = Mathf.MoveTowards(currentBlackAlpha, targetBlack, Time.deltaTime * overlayFadeSpeed);
            currentEyelidClose = Mathf.MoveTowards(currentEyelidClose, targetEyelid, Time.deltaTime * overlayFadeSpeed);

            if (currentRedHitAlpha > 0f)
            {
                currentRedHitAlpha = Mathf.Max(0f, currentRedHitAlpha - Time.deltaTime * 1.7f);
            }

            if (blackVignetteImage != null)
            {
                blackVignetteImage.color = new Color(0f, 0f, 0f, currentVignetteAlpha);
            }
            if (blackoutImage != null)
            {
                blackoutImage.color = new Color(0f, 0f, 0f, currentBlackAlpha);
            }
            if (topEyelidImage != null)
            {
                float cover = 0.62f * currentEyelidClose;
                topEyelidImage.rectTransform.anchorMin = new Vector2(0f, 1f - cover);
                topEyelidImage.rectTransform.anchorMax = new Vector2(1f, 1f);
                topEyelidImage.enabled = currentEyelidClose > 0.005f;
            }
            if (bottomEyelidImage != null)
            {
                float cover = 0.62f * currentEyelidClose;
                bottomEyelidImage.rectTransform.anchorMin = new Vector2(0f, 0f);
                bottomEyelidImage.rectTransform.anchorMax = new Vector2(1f, cover);
                bottomEyelidImage.enabled = currentEyelidClose > 0.005f;
            }
            if (redHitImage != null)
            {
                redHitImage.color = new Color(0.85f, 0.04f, 0.06f, currentRedHitAlpha);
            }
        }

        private void EnsureCenterLayout()
        {
            if (panelRect == null)
            {
                panelRect = transform as RectTransform;
            }
            if (panelRect == null) return;

            if (panelRect.anchorMin != centerAnchor)
            {
                panelRect.anchorMin = centerAnchor;
                panelRect.anchorMax = centerAnchor;
            }

            if (panelRect.anchoredPosition != centerPos)
            {
                panelRect.anchoredPosition = centerPos;
            }

            if (panelRect.sizeDelta != centerSize)
            {
                panelRect.sizeDelta = centerSize;
            }

            if (statusText != null && !Mathf.Approximately(statusText.fontSize, 14f))
            {
                statusText.fontSize = 14f;
            }

            if (timerText != null && !Mathf.Approximately(timerText.fontSize, 14f))
            {
                timerText.fontSize = 14f;
            }
        }
    }
}
