using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Pucaci.Gameplay;
using Pucaci.Player;
using UnityEngine.SceneManagement;

namespace Pucaci.UI
{
    /// <summary>
    /// Menampilkan HUD objektif misi sesajen, UI bulat radial ring pada crosshair saat menghancurkan/memperbaiki sesajen,
    /// indikator transformasi Impostor [T], banner peran di awal, dan layar kemenangan (Survivor / Impostor).
    /// </summary>
    public class SesajenObjectiveUI : MonoBehaviour
    {
        public static SesajenObjectiveUI Instance { get; private set; }

        [Header("Objective HUD (Top Left)")]
        [SerializeField] private GameObject objectivePanel;
        [SerializeField] private TextMeshProUGUI objectiveText;

        [Header("Circular Crosshair Ring HUD")]
        [SerializeField] private Image crosshairRadialRing;
        [SerializeField] private Image crosshairRadialRingBG;
        [SerializeField] private TextMeshProUGUI crosshairPromptText;

        [Header("Impostor Transform HUD (Bottom Center)")]
        [SerializeField] private GameObject transformHUDPanel;
        [SerializeField] private TextMeshProUGUI transformHUDText;

        [Header("Role Announcement Splash Banner")]
        [SerializeField] private GameObject roleSplashPanel;
        [SerializeField] private TextMeshProUGUI roleSplashTitle;
        [SerializeField] private TextMeshProUGUI roleSplashDesc;

        [Header("Victory Screen Modal")]
        [SerializeField] private GameObject victoryModalPanel;
        [SerializeField] private TextMeshProUGUI victoryTitleText;
        [SerializeField] private TextMeshProUGUI victorySubtitleText;
        [SerializeField] private Button victoryMenuButton;

        [Header("Ring Colors")]
        [SerializeField] private Color ringBgColor = new Color(0.1f, 0.1f, 0.1f, 0.45f);
        [SerializeField] private Color ringFillColor = new Color(1.0f, 0.55f, 0.15f, 1.0f); // Oranye bara api (hancurkan)
        [SerializeField] private Color ringCompleteColor = new Color(0.2f, 1.0f, 0.4f, 1.0f); // Hijau saat selesai
        [SerializeField] private Color repairRingColor = new Color(0.65f, 0.25f, 1.0f, 1.0f); // Ungu mistis (perbaiki)
        [SerializeField] private Color repairCompleteColor = new Color(0.1f, 0.95f, 1.0f, 1.0f); // Cyan gaib saat selesai perbaikan

        private PlayerSesajenInteractor localInteractor;
        private PlayerRoleManager localRoleManager;
        private CharacterModelManager localModelManager;
        private float splashTimer = 6.0f;

        // Skill Check UI elements
        private GameObject skillCheckRoot;
        private Image skillCheckBgImage;
        private RectTransform skillCheckZoneRect;
        private Image skillCheckZoneImage;
        private RectTransform skillCheckNeedleRect;
        private TextMeshProUGUI skillCheckLabel;
        private TextMeshProUGUI matchTimerText;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            BuildUIHierarchyIfNeeded();
            EnsureCrosshairRadialRing();

            if (objectivePanel != null && objectivePanel.TryGetComponent<RectTransform>(out var panelRt))
            {
                panelRt.sizeDelta = new Vector2(480f, 48f);
            }
        }

        private void Start()
        {
            if (SesajenManager.Instance != null)
            {
                SesajenManager.Instance.OnObjectiveProgressChanged += UpdateObjectiveDisplay;
                SesajenManager.Instance.OnSurvivorVictory += ShowSurvivorVictoryScreen;
                SesajenManager.Instance.OnImpostorVictory += ShowImpostorVictoryScreen;
                UpdateObjectiveDisplay(SesajenManager.Instance.DestroyedCount, SesajenManager.Instance.TotalSesajen);

                if (SesajenManager.Instance.IsSurvivorWon) ShowSurvivorVictoryScreen();
                else if (SesajenManager.Instance.IsImpostorWon) ShowImpostorVictoryScreen();
            }

            if (Pucaci.Network.PucaciNetworkManager.singleton != null)
            {
                Pucaci.Network.PucaciNetworkManager.singleton.OnMatchEndedEvent += HandleNetworkMatchEnded;
            }

            if (victoryMenuButton != null)
            {
                victoryMenuButton.onClick.AddListener(OnMenuButtonClicked);
            }

            EnsureCrosshairRadialRing();
            EnsureMatchTimerUI();
        }

        private void EnsureMatchTimerUI()
        {
            if (matchTimerText != null) return;
            var canvas = GetComponentInParent<Canvas>() ?? FindObjectOfType<Canvas>();
            if (canvas == null) return;

            var existing = canvas.transform.Find("MatchTimerText");
            GameObject tObj = existing != null
                ? existing.gameObject
                : new GameObject("MatchTimerText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            if (existing == null) tObj.transform.SetParent(canvas.transform, false);

            var rt = tObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -18f);
            rt.sizeDelta = new Vector2(260f, 44f);

            matchTimerText = tObj.GetComponent<TextMeshProUGUI>();
            matchTimerText.fontSize = 30f;
            matchTimerText.fontStyle = FontStyles.Bold;
            matchTimerText.alignment = TextAlignmentOptions.Center;
            matchTimerText.color = Color.white;
            matchTimerText.outlineWidth = 0.24f;
            matchTimerText.outlineColor = new Color32(0, 0, 0, 235);
            matchTimerText.raycastTarget = false;
            matchTimerText.text = "";
        }

        private void UpdateMatchTimerUI()
        {
            if (matchTimerText == null) EnsureMatchTimerUI();
            if (matchTimerText == null) return;

            var mgr = SesajenManager.Instance;
            if (mgr == null)
            {
                matchTimerText.text = "";
                return;
            }
            if (!mgr.IsMatchTimerRunning)
            {
                if (Pucaci.Network.PucaciNetworkManager.singleton != null &&
                    Pucaci.Network.PucaciNetworkManager.singleton.IsMatchStarted)
                {
                    mgr.SyncMatchStartFromNetwork(Mirror.NetworkTime.time);
                }
                else
                {
                    matchTimerText.text = "";
                    return;
                }
            }

            float rem = mgr.RemainingMatchSeconds;
            int totalSec = Mathf.CeilToInt(rem);
            int mins = totalSec / 60;
            int secs = totalSec % 60;

            string timeStr = $"{mins:00}:{secs:00}";
            if (totalSec <= 30)
            {
                matchTimerText.text = $"<color=#FF3B4E>{timeStr}</color>";
            }
            else if (totalSec <= 60)
            {
                matchTimerText.text = $"<color=#FFB347>{timeStr}</color>";
            }
            else
            {
                matchTimerText.text = timeStr;
            }
        }

        private void OnDestroy()
        {
            if (SesajenManager.Instance != null)
            {
                SesajenManager.Instance.OnObjectiveProgressChanged -= UpdateObjectiveDisplay;
                SesajenManager.Instance.OnSurvivorVictory -= ShowSurvivorVictoryScreen;
                SesajenManager.Instance.OnImpostorVictory -= ShowImpostorVictoryScreen;
            }
            if (Pucaci.Network.PucaciNetworkManager.singleton != null)
            {
                Pucaci.Network.PucaciNetworkManager.singleton.OnMatchEndedEvent -= HandleNetworkMatchEnded;
            }
        }

        private void HandleNetworkMatchEnded(bool survivorWon)
        {
            if (survivorWon) ShowSurvivorVictoryScreen();
            else ShowImpostorVictoryScreen();
        }

        private bool lastDisplayedImpostorState = false;
        private int lastDisplayedDestroyed = -1;
        private int lastDisplayedTotal = -1;
        private SesajenManager subscribedManager;

        private void EnsureManagerSubscription()
        {
            var mgr = SesajenManager.Instance;
            if (mgr == null || subscribedManager == mgr) return;

            if (subscribedManager != null)
            {
                subscribedManager.OnObjectiveProgressChanged -= UpdateObjectiveDisplay;
                subscribedManager.OnSurvivorVictory -= ShowSurvivorVictoryScreen;
                subscribedManager.OnImpostorVictory -= ShowImpostorVictoryScreen;
            }

            subscribedManager = mgr;
            mgr.OnObjectiveProgressChanged += UpdateObjectiveDisplay;
            mgr.OnSurvivorVictory += ShowSurvivorVictoryScreen;
            mgr.OnImpostorVictory += ShowImpostorVictoryScreen;
            UpdateObjectiveDisplay(mgr.DestroyedCount, mgr.TotalSesajen);
        }

        private void Update()
        {
            EnsureManagerSubscription();
            UpdateMatchTimerUI();
            var mgr = SesajenManager.Instance;
            bool roleChanged = (localRoleManager != null && localRoleManager.IsImpostor != lastDisplayedImpostorState);
            bool progressChanged = (mgr != null && (mgr.DestroyedCount != lastDisplayedDestroyed || mgr.TotalSesajen != lastDisplayedTotal));
            if (roleChanged || progressChanged)
            {
                if (localRoleManager != null) lastDisplayedImpostorState = localRoleManager.IsImpostor;
                if (mgr != null)
                {
                    lastDisplayedDestroyed = mgr.DestroyedCount;
                    lastDisplayedTotal = mgr.TotalSesajen;
                    UpdateObjectiveDisplay(mgr.DestroyedCount, mgr.TotalSesajen);
                }
            }
            if (crosshairRadialRing == null || crosshairRadialRingBG == null)
            {
                EnsureCrosshairRadialRing();
            }

            if (skillCheckRoot == null)
            {
                EnsureSkillCheckUI(ResolveSkillCheckParent());
            }

            if (localInteractor == null)
            {
                FindLocalPlayer();
            }

            UpdateInteractionHUD();
            UpdateTransformHUD();
            UpdateRoleSplash();
        }

        private void FindLocalPlayer()
        {
            var interactors = FindObjectsOfType<PlayerSesajenInteractor>();
            foreach (var p in interactors)
            {
                var netId = p.GetComponent<Mirror.NetworkIdentity>();
                if (netId == null || netId.isLocalPlayer)
                {
                    localInteractor = p;
                    localRoleManager = p.GetComponent<PlayerRoleManager>();
                    localModelManager = p.GetComponent<CharacterModelManager>();
                    if (localRoleManager != null)
                    {
                        localRoleManager.OnRoleAssignedEvent -= OnRoleAssigned;
                        localRoleManager.OnRoleAssignedEvent += OnRoleAssigned;
                        ShowRoleAnnouncement(localRoleManager.CurrentRole);
                    }
                    if (SesajenManager.Instance != null)
                    {
                        UpdateObjectiveDisplay(SesajenManager.Instance.DestroyedCount, SesajenManager.Instance.TotalSesajen);
                    }
                    else
                    {
                        UpdateObjectiveDisplay(0, 10);
                    }
                    break;
                }
            }
        }

        private void OnRoleAssigned(PlayerRole role)
        {
            ShowRoleAnnouncement(role);
            if (SesajenManager.Instance != null)
            {
                UpdateObjectiveDisplay(SesajenManager.Instance.DestroyedCount, SesajenManager.Instance.TotalSesajen);
            }
            else
            {
                UpdateObjectiveDisplay(0, 10);
            }
        }

        private void ShowRoleAnnouncement(PlayerRole role)
        {
            splashTimer = 6.0f;
            if (roleSplashPanel != null)
            {
                roleSplashPanel.SetActive(true);
            }

            if (role == PlayerRole.Impostor)
            {
                string disguise = localRoleManager != null ? CharacterSelectionData.GetCharacterName(localRoleManager.HumanDisguise) : "Pak Mamat";
                if (roleSplashTitle != null)
                {
                    roleSplashTitle.text = "<color=#FF1133><b>PERAN: HANTU (PENIRU WUJUD)</b></color>";
                }
                if (roleSplashDesc != null)
                {
                    bool multiDisguise = (localRoleManager != null && localRoleManager.EnableMultiDisguiseSwitching);
                    string transformHint = multiDisguise
                        ? "<b>[X] Menu Penyamaran | [T] Wujud Kuntilanak</b>"
                        : "<b>[T] Berubah ke Wujud Kuntilanak</b>";
                    roleSplashDesc.text = $"Kamu menyamar sebagai <b>{disguise}</b>!\n{transformHint}\nBunuh semua karakter sebelum seluruh sesajen dihancurkan!";
                }
            }
            else
            {
                string myName = localRoleManager != null ? CharacterSelectionData.GetCharacterName(localRoleManager.HumanDisguise) : "Warga";
                if (roleSplashTitle != null)
                {
                    roleSplashTitle.text = $"<color=#33FF77><b>PERAN: SURVIVOR ({myName.ToUpper()})</b></color>";
                }
                if (roleSplashDesc != null)
                {
                    roleSplashDesc.text = "Salah satu warga desa adalah Hantu Peniru Wujud!\nCari & hancurkan <b>5 sesajen</b> di Desa Pucaci! Waspadai temanmu!";
                }
            }
        }

        private void UpdateRoleSplash()
        {
            if (splashTimer > 0f)
            {
                splashTimer -= Time.deltaTime;
                if (splashTimer <= 0f && roleSplashPanel != null)
                {
                    roleSplashPanel.SetActive(false);
                }
            }
        }

        private void UpdateTransformHUD()
        {
            if (transformHUDPanel == null) return;

            if (localRoleManager == null || !localRoleManager.IsImpostor || GhostSkillHUDUI.Instance != null)
            {
                transformHUDPanel.SetActive(false);
                return;
            }

            transformHUDPanel.SetActive(true);

            if (transformHUDText != null)
            {
                bool isKunti = localRoleManager.IsKuntilanakForm;
                float cd = localRoleManager.TransformCooldownRemaining;
                CharacterType disguise = localRoleManager.HumanDisguise;

                string formLabel;
                if (isKunti)
                {
                    formLabel = "<color=#FF2244><b>KUNTILANAK (Wujud Asli)</b></color>";
                }
                else
                {
                    string charName = CharacterSelectionData.GetCharacterName(disguise);
                    formLabel = $"<color=#00FFAA><b>{charName.ToUpper()} (Meniru)</b></color>";
                }

                string transformKeys = localRoleManager.EnableMultiDisguiseSwitching
                    ? "[1] Laras  [2] Mamat  [3] Vincent  [T] Kunti"
                    : "[T] Ganti Wujud";
                string cdLabel = cd > 0.05f
                    ? $"<color=#FF6666>Cooldown: {cd:F1}s</color>"
                    : $"<color=#FFFF00>{transformKeys}</color>";

                transformHUDText.text = $"Wujud: {formLabel} | {cdLabel}";
            }
        }

        private void EnsureCrosshairRadialRing()
        {
            if (crosshairRadialRing != null && crosshairRadialRingBG != null && crosshairPromptText != null) return;

            var crosshair = GameObject.Find("CrosshairDot");
            if (crosshair == null) return;

            Sprite ringSprite = CreateProceduralRingSprite(64, 4.5f);

            // 1. Cincin latar belakang redup (Background Ring)
            var existingBg = crosshair.transform.Find("SesajenRadialRing_BG");
            if (existingBg != null)
            {
                crosshairRadialRingBG = existingBg.GetComponent<Image>();
            }
            else
            {
                var bgObj = new GameObject("SesajenRadialRing_BG", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                bgObj.transform.SetParent(crosshair.transform, false);

                var rtBg = bgObj.GetComponent<RectTransform>();
                rtBg.anchorMin = new Vector2(0.5f, 0.5f);
                rtBg.anchorMax = new Vector2(0.5f, 0.5f);
                rtBg.anchoredPosition = Vector2.zero;
                rtBg.sizeDelta = new Vector2(48f, 48f);

                crosshairRadialRingBG = bgObj.GetComponent<Image>();
                crosshairRadialRingBG.sprite = ringSprite;
                crosshairRadialRingBG.color = ringBgColor;
                crosshairRadialRingBG.raycastTarget = false;
                crosshairRadialRingBG.enabled = false;
            }

            // 2. Cincin pengisi progress radial bulat (Foreground Fill Ring)
            var existingFill = crosshair.transform.Find("SesajenRadialRing");
            if (existingFill != null)
            {
                crosshairRadialRing = existingFill.GetComponent<Image>();
            }
            else
            {
                var ringObj = new GameObject("SesajenRadialRing", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                ringObj.transform.SetParent(crosshair.transform, false);

                var rt = ringObj.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(48f, 48f);

                crosshairRadialRing = ringObj.GetComponent<Image>();
                crosshairRadialRing.sprite = ringSprite;
                crosshairRadialRing.type = Image.Type.Filled;
                crosshairRadialRing.fillMethod = Image.FillMethod.Radial360;
                crosshairRadialRing.fillOrigin = (int)Image.Origin360.Top;
                crosshairRadialRing.fillClockwise = true;
                crosshairRadialRing.color = ringFillColor;
                crosshairRadialRing.raycastTarget = false;
                crosshairRadialRing.enabled = false;
            }

            // 3. Prompt tombol minimalis tepat di bawah cincin crosshair
            var existingPrompt = crosshair.transform.Find("SesajenPromptText");
            if (existingPrompt != null)
            {
                crosshairPromptText = existingPrompt.GetComponent<TextMeshProUGUI>();
            }
            else
            {
                var promptObj = new GameObject("SesajenPromptText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                promptObj.transform.SetParent(crosshair.transform, false);

                var rtPrompt = promptObj.GetComponent<RectTransform>();
                rtPrompt.anchorMin = new Vector2(0.5f, 0.5f);
                rtPrompt.anchorMax = new Vector2(0.5f, 0.5f);
                rtPrompt.anchoredPosition = new Vector2(0f, -32f);
                rtPrompt.sizeDelta = new Vector2(300f, 26f);

                crosshairPromptText = promptObj.GetComponent<TextMeshProUGUI>();
                crosshairPromptText.fontSize = 12f;
                crosshairPromptText.alignment = TextAlignmentOptions.Center;
                crosshairPromptText.color = new Color(1.0f, 0.95f, 0.85f, 0.9f);
                crosshairPromptText.raycastTarget = false;
                crosshairPromptText.text = "<b>[TAHAN E]</b>";
                crosshairPromptText.enabled = false;
            }

            EnsureSkillCheckUI(crosshair.transform);
        }

        private Transform ResolveSkillCheckParent()
        {
            var crosshair = GameObject.Find("CrosshairDot");
            if (crosshair != null) return crosshair.transform;
            if (crosshairPromptText != null && crosshairPromptText.transform.parent != null) return crosshairPromptText.transform.parent;
            if (crosshairRadialRing != null && crosshairRadialRing.transform.parent != null) return crosshairRadialRing.transform.parent;
            var canvas = GetComponentInParent<Canvas>() ?? FindObjectOfType<Canvas>();
            return canvas != null ? canvas.transform : null;
        }

        private void EnsureSkillCheckUI(Transform crosshairTransform)
        {
            if (skillCheckRoot != null || crosshairTransform == null) return;

            var existing = crosshairTransform.Find("SesajenSkillCheckBar");
            if (existing != null)
            {
                skillCheckRoot = existing.gameObject;
                skillCheckBgImage = skillCheckRoot.GetComponent<Image>();
                var z = existing.Find("TargetZone");
                if (z != null)
                {
                    skillCheckZoneRect = z.GetComponent<RectTransform>();
                    skillCheckZoneImage = z.GetComponent<Image>();
                }
                var n = existing.Find("Needle");
                if (n != null) skillCheckNeedleRect = n.GetComponent<RectTransform>();
                var l = existing.Find("Label");
                if (l != null) skillCheckLabel = l.GetComponent<TextMeshProUGUI>();
                return;
            }

            skillCheckRoot = new GameObject("SesajenSkillCheckBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            skillCheckRoot.transform.SetParent(crosshairTransform, false);
            var rootRt = skillCheckRoot.GetComponent<RectTransform>();
            rootRt.anchorMin = new Vector2(0.5f, 0.5f);
            rootRt.anchorMax = new Vector2(0.5f, 0.5f);
            rootRt.anchoredPosition = new Vector2(0f, -68f);
            rootRt.sizeDelta = new Vector2(260f, 18f);

            skillCheckBgImage = skillCheckRoot.GetComponent<Image>();
            skillCheckBgImage.color = new Color(0.08f, 0.08f, 0.1f, 0.85f);
            skillCheckBgImage.raycastTarget = false;

            // Target Zone
            var zoneObj = new GameObject("TargetZone", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            zoneObj.transform.SetParent(skillCheckRoot.transform, false);
            skillCheckZoneRect = zoneObj.GetComponent<RectTransform>();
            skillCheckZoneRect.anchorMin = new Vector2(0.5f, 0f);
            skillCheckZoneRect.anchorMax = new Vector2(0.72f, 1f);
            skillCheckZoneRect.offsetMin = new Vector2(0f, 2f);
            skillCheckZoneRect.offsetMax = new Vector2(0f, -2f);
            skillCheckZoneImage = zoneObj.GetComponent<Image>();
            skillCheckZoneImage.color = new Color(0.2f, 0.9f, 0.45f, 0.9f);
            skillCheckZoneImage.raycastTarget = false;

            // Moving Needle
            var needleObj = new GameObject("Needle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            needleObj.transform.SetParent(skillCheckRoot.transform, false);
            skillCheckNeedleRect = needleObj.GetComponent<RectTransform>();
            skillCheckNeedleRect.anchorMin = new Vector2(0f, 0f);
            skillCheckNeedleRect.anchorMax = new Vector2(0f, 1f);
            skillCheckNeedleRect.sizeDelta = new Vector2(5f, 6f);
            skillCheckNeedleRect.anchoredPosition = Vector2.zero;
            var needleImg = needleObj.GetComponent<Image>();
            needleImg.color = Color.white;
            needleImg.raycastTarget = false;

            // Prompt Label
            var labelObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            labelObj.transform.SetParent(skillCheckRoot.transform, false);
            var labelRt = labelObj.GetComponent<RectTransform>();
            labelRt.anchorMin = new Vector2(0.5f, 0f);
            labelRt.anchorMax = new Vector2(0.5f, 0f);
            labelRt.anchoredPosition = new Vector2(0f, -18f);
            labelRt.sizeDelta = new Vector2(340f, 22f);
            skillCheckLabel = labelObj.GetComponent<TextMeshProUGUI>();
            skillCheckLabel.fontSize = 12f;
            skillCheckLabel.alignment = TextAlignmentOptions.Center;
            skillCheckLabel.raycastTarget = false;

            skillCheckRoot.SetActive(false);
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

        public void UpdateObjectiveDisplay(int destroyed, int total)
        {
            if (objectiveText == null) return;

            bool isImpostor = (localRoleManager != null && localRoleManager.IsImpostor);

            if (isImpostor)
            {
                // Misi khusus Impostor
                objectiveText.text = "<b><color=#FF3344>MISI:</color></b> Bunuh semua karakter, berubah wujud pencet T";
            }
            else
            {
                // Misi Survivor / Player
                int targetTotal = total > 0 ? total : 5;
                if (destroyed >= targetTotal && targetTotal > 0)
                {
                    objectiveText.text = "<color=#00FF66><b>MISI SELESAI:</b> SEMUA SESAJEN HANCUR!</color>";
                }
                else
                {
                    objectiveText.text = $"<b>MISI:</b> Hancurkan Sesajen <b>({destroyed}/{targetTotal})</b>";
                }
            }
        }

        private void UpdateInteractionHUD()
        {
            if (localInteractor == null)
            {
                HideCircularHUD();
                return;
            }

            var mode = localInteractor.CurrentMode;

            if (mode == SesajenInteractionMode.None)
            {
                HideCircularHUD();
                return;
            }

            if (mode == SesajenInteractionMode.BlockedGameNotStarted)
            {
                // Game belum dimulai (masih di lobby/menunggu pemain)
                if (crosshairRadialRingBG != null) crosshairRadialRingBG.enabled = false;
                if (crosshairRadialRing != null) crosshairRadialRing.enabled = false;
                if (crosshairPromptText != null)
                {
                    crosshairPromptText.enabled = true;
                    crosshairPromptText.text = "<color=#FFFF77><b>Tunggu Permainan Dimulai Untuk Menghancurkan Sesajen</b></color>";
                }
                return;
            }

            if (mode == SesajenInteractionMode.BlockedMustBeHuman)
            {
                // Impostor dalam wujud Kuntilanak melihat sesajen hancur
                if (crosshairRadialRingBG != null) crosshairRadialRingBG.enabled = false;
                if (crosshairRadialRing != null) crosshairRadialRing.enabled = false;
                if (crosshairPromptText != null)
                {
                    crosshairPromptText.enabled = true;
                    bool multiDisguise = (localRoleManager != null && localRoleManager.EnableMultiDisguiseSwitching);
                    string keysPrompt = multiDisguise ? "[1 / 2 / 3 / T]" : "[T / 5]";
                    crosshairPromptText.text = $"<color=#FF6666><b>{keysPrompt} Berubah Ke Manusia Untuk Memperbaiki</b></color>";
                }
                return;
            }

            // Mode Hancurkan (Survivor) atau Mode Perbaiki (Impostor Human)
            if (crosshairRadialRingBG != null) crosshairRadialRingBG.enabled = true;
            if (crosshairRadialRing != null) crosshairRadialRing.enabled = true;
            if (crosshairPromptText != null) crosshairPromptText.enabled = true;

            bool isRepair = (mode == SesajenInteractionMode.Repair);
            Color baseColor = isRepair ? repairRingColor : ringFillColor;
            Color compColor = isRepair ? repairCompleteColor : ringCompleteColor;

            if (localInteractor.IsInteracting)
            {
                float prog = localInteractor.InteractionProgress;
                if (crosshairRadialRing != null)
                {
                    crosshairRadialRing.fillAmount = prog;
                    crosshairRadialRing.color = Color.Lerp(baseColor, compColor, prog * prog);
                }

                if (crosshairPromptText != null)
                {
                    int percent = Mathf.RoundToInt(prog * 100f);
                    bool isImpostor = (localRoleManager != null && localRoleManager.IsImpostor);
                    string actionLabel = isRepair ? "MEMPERBAIKI" : (isImpostor ? "PURA-PURA MENGHANCURKAN" : "MENGHANCURKAN");
                    crosshairPromptText.text = $"<b>{actionLabel} {percent}%</b>";
                    crosshairPromptText.color = isRepair ? new Color(0.3f, 0.9f, 1f, 1f) : new Color(1f, 0.75f, 0.2f, 1f);
                }

                UpdateSkillCheckUI();
            }
            else
            {
                if (skillCheckRoot != null && skillCheckRoot.activeSelf)
                {
                    skillCheckRoot.SetActive(false);
                }
                if (crosshairRadialRing != null)
                {
                    crosshairRadialRing.fillAmount = 0f;
                    crosshairRadialRing.color = baseColor;
                }

                if (crosshairPromptText != null)
                {
                    if (localInteractor.HasFailedInteraction)
                    {
                        string failAction = isRepair ? "PERBAIKAN" : "PENGHANCURAN";
                        crosshairPromptText.text = $"<color=#FF4444><b>{failAction} GAGAL! JANGAN BERGERAK (TAHAN E LAGI)</b></color>";
                    }
                    else
                    {
                        bool isImpostor = (localRoleManager != null && localRoleManager.IsImpostor);
                        crosshairPromptText.text = isRepair
                            ? "<b>[TAHAN E] PERBAIKI SESAJEN</b>"
                            : (isImpostor ? "<b>[TAHAN E] PURA-PURA HANCURKAN</b>" : "<b>[TAHAN E] HANCURKAN SESAJEN</b>");
                        crosshairPromptText.color = isRepair ? new Color(0.8f, 0.6f, 1.0f, 0.95f) : new Color(1.0f, 0.95f, 0.85f, 0.9f);
                    }
                }
            }
        }

        private void HideCircularHUD()
        {
            if (crosshairRadialRingBG != null) crosshairRadialRingBG.enabled = false;
            if (crosshairRadialRing != null)
            {
                crosshairRadialRing.enabled = false;
                crosshairRadialRing.fillAmount = 0f;
            }
            if (crosshairPromptText != null) crosshairPromptText.enabled = false;
            if (skillCheckRoot != null && skillCheckRoot.activeSelf) skillCheckRoot.SetActive(false);
        }

        private void UpdateSkillCheckUI()
        {
            if (skillCheckRoot == null)
            {
                EnsureSkillCheckUI(ResolveSkillCheckParent());
            }
            if (skillCheckRoot == null || localInteractor == null) return;

            bool active = localInteractor.IsSkillCheckActive;
            int feedback = localInteractor.SkillCheckFeedbackState;

            if (!active && feedback == 0)
            {
                if (skillCheckRoot.activeSelf) skillCheckRoot.SetActive(false);
                return;
            }

            if (!skillCheckRoot.activeSelf) skillCheckRoot.SetActive(true);

            if (active)
            {
                if (skillCheckBgImage != null) skillCheckBgImage.color = new Color(0.08f, 0.08f, 0.1f, 0.85f);
                if (skillCheckZoneImage != null) skillCheckZoneImage.color = new Color(0.2f, 0.9f, 0.45f, 0.9f);

                if (skillCheckZoneRect != null)
                {
                    skillCheckZoneRect.anchorMin = new Vector2(localInteractor.SkillCheckZoneStart, 0f);
                    skillCheckZoneRect.anchorMax = new Vector2(localInteractor.SkillCheckZoneEnd, 1f);
                }

                if (skillCheckNeedleRect != null)
                {
                    float n = Mathf.Clamp01(localInteractor.SkillCheckNeedle);
                    skillCheckNeedleRect.anchorMin = new Vector2(n, 0f);
                    skillCheckNeedleRect.anchorMax = new Vector2(n, 1f);
                }

                if (skillCheckLabel != null)
                {
                    skillCheckLabel.text = "<b>[SPACE / KLIK KIRI]</b> TEPAT DI ZONA HIJAU!";
                    skillCheckLabel.color = new Color(1f, 0.95f, 0.75f, 1f);
                }
            }
            else if (feedback > 0)
            {
                if (skillCheckBgImage != null) skillCheckBgImage.color = new Color(0.1f, 0.35f, 0.18f, 0.9f);
                if (skillCheckLabel != null)
                {
                    skillCheckLabel.text = "<b>BERHASIL! PROSES DIPERCEPAT!</b>";
                    skillCheckLabel.color = new Color(0.35f, 1f, 0.55f, 1f);
                }
            }
            else
            {
                if (skillCheckBgImage != null) skillCheckBgImage.color = new Color(0.42f, 0.08f, 0.08f, 0.92f);
                if (skillCheckLabel != null)
                {
                    skillCheckLabel.text = "<b>MELESET! SUARA KERAS MEMBOCORKAN POSISI!</b>";
                    skillCheckLabel.color = new Color(1f, 0.35f, 0.35f, 1f);
                }
            }
        }

        public void ShowSurvivorVictoryScreen()
        {
            HideCircularHUD();
            transform.SetAsLastSibling();

            if (victoryModalPanel != null)
            {
                victoryModalPanel.SetActive(true);
                victoryModalPanel.transform.SetAsLastSibling();
            }

            if (victoryTitleText != null)
            {
                victoryTitleText.text = "<color=#33FF77><b>SURVIVOR MENANG!</b></color>";
            }

            if (victorySubtitleText != null)
            {
                string returnNote = (Mirror.NetworkClient.active || Mirror.NetworkServer.active)
                    ? "\n\n<color=#FFB347>Otomatis kembali ke Party Lobby dalam 5 detik...</color>"
                    : "";
                victorySubtitleText.text = "Seluruh sesajen di Desa Pucaci telah dihancurkan!\nKuntilanak kehilangan kekuatannya dan berhasil diusir selamanya." + returnNote;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void ShowImpostorVictoryScreen()
        {
            HideCircularHUD();
            transform.SetAsLastSibling();

            if (victoryModalPanel != null)
            {
                victoryModalPanel.SetActive(true);
                victoryModalPanel.transform.SetAsLastSibling();
            }

            bool isTimeout = SesajenManager.Instance != null && SesajenManager.Instance.IsTimeoutVictory;

            if (victoryTitleText != null)
            {
                victoryTitleText.text = isTimeout
                    ? "<color=#FF1133><b>WAKTU HABIS! HANTU MENANG!</b></color>"
                    : "<color=#FF1133><b>KUNTILANAK (IMPOSTOR) MENANG!</b></color>";
            }

            if (victorySubtitleText != null)
            {
                string returnNote = (Mirror.NetworkClient.active || Mirror.NetworkServer.active)
                    ? "\n\n<color=#FFB347>Otomatis kembali ke Party Lobby dalam 5 detik...</color>"
                    : "";
                string baseDesc = isTimeout
                    ? "Survivor gagal menghancurkan seluruh sesajen sebelum waktu habis!\nDesa Pucaci kini sepenuhnya dikuasai Kuntilanak selamanya."
                    : "Seluruh survivor telah dihabisi tanpa ampun!\nDesa Pucaci kini sepenuhnya dikuasai Kuntilanak selamanya.";
                victorySubtitleText.text = baseDesc + returnNote;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void OnMenuButtonClicked()
        {
            if (Mirror.NetworkManager.singleton != null)
            {
                if (Mirror.NetworkServer.active && Mirror.NetworkClient.isConnected)
                {
                    Mirror.NetworkManager.singleton.StopHost();
                }
                else if (Mirror.NetworkClient.isConnected)
                {
                    Mirror.NetworkManager.singleton.StopClient();
                }
                else if (Mirror.NetworkServer.active)
                {
                    Mirror.NetworkManager.singleton.StopServer();
                }
            }
            SceneManager.LoadScene(0); // Load Main Menu
        }

        private void BuildUIHierarchyIfNeeded()
        {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas == null) canvas = FindObjectOfType<Canvas>();
            if (canvas == null) return;

            Transform root = transform;

            // 1. Objective HUD Panel (Pojok Kiri Atas)
            if (objectivePanel == null)
            {
                var existingObj = root.Find("SesajenObjectivePanel");
                if (existingObj != null)
                {
                    objectivePanel = existingObj.gameObject;
                    objectiveText = objectivePanel.GetComponentInChildren<TextMeshProUGUI>();
                }
                else
                {
                    var panelObj = new GameObject("SesajenObjectivePanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    panelObj.transform.SetParent(root, false);

                    var rt = panelObj.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(25f, -25f);
                    rt.sizeDelta = new Vector2(480f, 48f);

                    var img = panelObj.GetComponent<Image>();
                    img.color = new Color(0.08f, 0.08f, 0.10f, 0.80f);

                    var textObj = new GameObject("ObjectiveText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    textObj.transform.SetParent(panelObj.transform, false);

                    var textRt = textObj.GetComponent<RectTransform>();
                    textRt.anchorMin = Vector2.zero;
                    textRt.anchorMax = Vector2.one;
                    textRt.offsetMin = new Vector2(12f, 0f);
                    textRt.offsetMax = new Vector2(-12f, 0f);

                    objectiveText = textObj.GetComponent<TextMeshProUGUI>();
                    objectiveText.fontSize = 15f;
                    objectiveText.alignment = TextAlignmentOptions.MidlineLeft;
                    objectiveText.color = new Color(1.0f, 0.85f, 0.35f, 1.0f);
                    objectiveText.text = "<b>MISI:</b> Hancurkan Semua Sesajen";

                    objectivePanel = panelObj;
                }
            }

            // 2. Impostor Transform HUD Panel (Bawah Tengah)
            if (transformHUDPanel == null)
            {
                var existingT = root.Find("ImpostorTransformHUD");
                if (existingT != null)
                {
                    transformHUDPanel = existingT.gameObject;
                    transformHUDText = transformHUDPanel.GetComponentInChildren<TextMeshProUGUI>();
                }
                else
                {
                    var tObj = new GameObject("ImpostorTransformHUD", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    tObj.transform.SetParent(root, false);

                    var rt = tObj.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0.5f, 0.08f);
                    rt.anchorMax = new Vector2(0.5f, 0.08f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = Vector2.zero;
                    rt.sizeDelta = new Vector2(520f, 36f);

                    var img = tObj.GetComponent<Image>();
                    img.color = new Color(0.05f, 0.05f, 0.08f, 0.85f);

                    var textObj = new GameObject("TransformText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    textObj.transform.SetParent(tObj.transform, false);

                    var textRt = textObj.GetComponent<RectTransform>();
                    textRt.anchorMin = Vector2.zero;
                    textRt.anchorMax = Vector2.one;

                    transformHUDText = textObj.GetComponent<TextMeshProUGUI>();
                    transformHUDText.fontSize = 13f;
                    transformHUDText.alignment = TextAlignmentOptions.Center;
                    transformHUDText.color = Color.white;
                    transformHUDText.text = "Wujud: MANUSIA | [1] Laras  [2] Mamat  [3] Vincent  [T] Kunti";

                    transformHUDPanel = tObj;
                    transformHUDPanel.SetActive(false);
                }
            }

            // 3. Role Announcement Splash Panel (Tengah Layar Atas)
            if (roleSplashPanel == null)
            {
                var existingSplash = root.Find("RoleSplashBanner");
                if (existingSplash != null)
                {
                    roleSplashPanel = existingSplash.gameObject;
                    roleSplashTitle = roleSplashPanel.transform.Find("SplashTitle")?.GetComponent<TextMeshProUGUI>();
                    roleSplashDesc = roleSplashPanel.transform.Find("SplashDesc")?.GetComponent<TextMeshProUGUI>();
                }
                else
                {
                    var sObj = new GameObject("RoleSplashBanner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    sObj.transform.SetParent(root, false);

                    var rt = sObj.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0.5f, 0.80f);
                    rt.anchorMax = new Vector2(0.5f, 0.80f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = Vector2.zero;
                    rt.sizeDelta = new Vector2(520f, 75f);

                    var img = sObj.GetComponent<Image>();
                    img.color = new Color(0.04f, 0.04f, 0.06f, 0.92f);

                    // Title
                    var titleObj = new GameObject("SplashTitle", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    titleObj.transform.SetParent(sObj.transform, false);
                    var tRt = titleObj.GetComponent<RectTransform>();
                    tRt.anchorMin = new Vector2(0f, 0.5f);
                    tRt.anchorMax = new Vector2(1f, 1f);
                    tRt.offsetMin = new Vector2(10f, 0f);
                    tRt.offsetMax = new Vector2(-10f, 0f);

                    roleSplashTitle = titleObj.GetComponent<TextMeshProUGUI>();
                    roleSplashTitle.fontSize = 17f;
                    roleSplashTitle.alignment = TextAlignmentOptions.Center;
                    roleSplashTitle.color = Color.white;

                    // Desc
                    var descObj = new GameObject("SplashDesc", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    descObj.transform.SetParent(sObj.transform, false);
                    var dRt = descObj.GetComponent<RectTransform>();
                    dRt.anchorMin = new Vector2(0f, 0f);
                    dRt.anchorMax = new Vector2(1f, 0.55f);
                    dRt.offsetMin = new Vector2(10f, 0f);
                    dRt.offsetMax = new Vector2(-10f, 0f);

                    roleSplashDesc = descObj.GetComponent<TextMeshProUGUI>();
                    roleSplashDesc.fontSize = 12f;
                    roleSplashDesc.alignment = TextAlignmentOptions.Center;
                    roleSplashDesc.color = new Color(0.9f, 0.9f, 0.9f, 0.9f);

                    roleSplashPanel = sObj;
                    roleSplashPanel.SetActive(false);
                }
            }

            // 4. Victory Modal Screen
            if (victoryModalPanel == null)
            {
                var existingVic = root.Find("VictoryModalPanel");
                if (existingVic != null)
                {
                    victoryModalPanel = existingVic.gameObject;
                    if (victoryTitleText == null) victoryTitleText = existingVic.Find("VictoryTitle")?.GetComponent<TextMeshProUGUI>();
                    if (victorySubtitleText == null) victorySubtitleText = existingVic.Find("VictorySubtitle")?.GetComponent<TextMeshProUGUI>();
                    if (victoryMenuButton == null) victoryMenuButton = existingVic.Find("ReturnMenuButton")?.GetComponent<Button>();
                }
                else
                {
                    var vicObj = new GameObject("VictoryModalPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    vicObj.transform.SetParent(root, false);

                    var rt = vicObj.GetComponent<RectTransform>();
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;

                    var img = vicObj.GetComponent<Image>();
                    img.color = new Color(0.04f, 0.05f, 0.07f, 0.94f);

                    // Title
                    var titleObj = new GameObject("VictoryTitle", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    titleObj.transform.SetParent(vicObj.transform, false);
                    var titleRt = titleObj.GetComponent<RectTransform>();
                    titleRt.anchorMin = new Vector2(0.5f, 0.65f);
                    titleRt.anchorMax = new Vector2(0.5f, 0.65f);
                    titleRt.sizeDelta = new Vector2(700f, 90f);

                    victoryTitleText = titleObj.GetComponent<TextMeshProUGUI>();
                    victoryTitleText.fontSize = 46f;
                    victoryTitleText.alignment = TextAlignmentOptions.Center;
                    victoryTitleText.color = new Color(1.0f, 0.82f, 0.20f, 1.0f);
                    victoryTitleText.text = "<b>SURVIVOR MENANG!</b>";

                    // Subtitle
                    var subObj = new GameObject("VictorySubtitle", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    subObj.transform.SetParent(vicObj.transform, false);
                    var subRt = subObj.GetComponent<RectTransform>();
                    subRt.anchorMin = new Vector2(0.5f, 0.50f);
                    subRt.anchorMax = new Vector2(0.5f, 0.50f);
                    subRt.sizeDelta = new Vector2(650f, 80f);

                    victorySubtitleText = subObj.GetComponent<TextMeshProUGUI>();
                    victorySubtitleText.fontSize = 20f;
                    victorySubtitleText.alignment = TextAlignmentOptions.Center;
                    victorySubtitleText.color = new Color(0.9f, 0.92f, 0.95f, 0.9f);
                    victorySubtitleText.text = "Seluruh sesajen di Desa Pucaci telah dihancurkan!\nKuntilanak kehilangan kekuatannya dan berhasil diusir selamanya.";

                    // Button
                    var btnObj = new GameObject("ReturnMenuButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                    btnObj.transform.SetParent(vicObj.transform, false);
                    var btnRt = btnObj.GetComponent<RectTransform>();
                    btnRt.anchorMin = new Vector2(0.5f, 0.35f);
                    btnRt.anchorMax = new Vector2(0.5f, 0.35f);
                    btnRt.sizeDelta = new Vector2(240f, 48f);

                    var btnImg = btnObj.GetComponent<Image>();
                    btnImg.color = new Color(0.85f, 0.35f, 0.1f, 1.0f);
                    victoryMenuButton = btnObj.GetComponent<Button>();

                    var btnTextObj = new GameObject("BtnText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    btnTextObj.transform.SetParent(btnObj.transform, false);
                    var btnTextRt = btnTextObj.GetComponent<RectTransform>();
                    btnTextRt.anchorMin = Vector2.zero;
                    btnTextRt.anchorMax = Vector2.one;

                    var btnText = btnTextObj.GetComponent<TextMeshProUGUI>();
                    btnText.fontSize = 16f;
                    btnText.alignment = TextAlignmentOptions.Center;
                    btnText.color = Color.white;
                    btnText.text = "<b>KEMBALI KE MENU</b>";

                    victoryModalPanel = vicObj;
                    victoryModalPanel.SetActive(false);
                }
            }
        }
    }
}
