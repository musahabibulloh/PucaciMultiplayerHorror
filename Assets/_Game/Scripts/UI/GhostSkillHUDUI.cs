using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Pucaci.Gameplay;
using Pucaci.Player;

namespace Pucaci.UI
{
    /// <summary>
    /// HUD Action Bar Terpadu khusus Skill Hantu Kuntilanak (Impostor):
    /// 1. [Q] Sabotase Lampu Desa (Padam Total 15s, Cooldown 40s)
    /// 2. [F] Wujud Gaib Casper (Melayang & Tembus Objek 6s, Cooldown 8s)
    /// 3. [Klik Kiri / E] Cekik Mangsa (Jangkauan 2.4m, Durasi 5s, Cooldown 10s)
    /// 4. [1-3] / [T] Penyamaran Mimic (Berubah wujud manusia Laras/Mamat/Vincent)
    /// 
    /// Menampilkan card status yang rapi, indikator cooldown yang sangat jelas dengan hitung mundur angka besar,
    /// efek visual saat skill aktif, serta deteksi target mangsa saat berada di jangkauan serangan.
    /// </summary>
    public class GhostSkillHUDUI : MonoBehaviour
    {
        public static GhostSkillHUDUI Instance { get; private set; }

        [System.Serializable]
        public class SkillCardUI
        {
            public GameObject rootObject;
            public Image backgroundImage;
            public Image borderImage;
            public Image cooldownOverlay;
            public TextMeshProUGUI keyBadgeText;
            public TextMeshProUGUI titleText;
            public TextMeshProUGUI statusText;
            public TextMeshProUGUI timerText;
            public Image iconImage;
            public RectTransform cardRect;
        }

        [Header("Main Containers")]
        [SerializeField] private CanvasGroup mainCanvasGroup;
        [SerializeField] private TextMeshProUGUI hudHeaderTitle;
        [SerializeField] private TextMeshProUGUI disguiseSubInfo;

        [Header("Skill Cards")]
        [SerializeField] private SkillCardUI sabotageCard;
        [SerializeField] private SkillCardUI vanishCard;
        [SerializeField] private SkillCardUI chokeCard;
        [SerializeField] private SkillCardUI disguiseCard;

        [Header("Color Themes")]
        [SerializeField] private Color sabotageTheme = new Color(0.95f, 0.22f, 0.22f, 1.0f); // Crimson
        [SerializeField] private Color sabotageActiveColor = new Color(0.60f, 0.25f, 0.95f, 1.0f); // Electric Purple
        [SerializeField] private Color vanishTheme = new Color(0.25f, 0.85f, 1.0f, 1.0f); // Cyan Ethereal
        [SerializeField] private Color chokeTheme = new Color(1.0f, 0.40f, 0.15f, 1.0f); // Blood Orange
        [SerializeField] private Color chokeTargetInRangeColor = new Color(1.0f, 0.10f, 0.10f, 1.0f); // Lethal Red
        [SerializeField] private Color disguiseTheme = new Color(0.70f, 0.50f, 1.0f, 1.0f); // Phantom Purple

        [SerializeField] private Color cardBgNormal = new Color(0.06f, 0.08f, 0.12f, 0.88f);
        [SerializeField] private Color cardBgCooldown = new Color(0.04f, 0.05f, 0.07f, 0.92f);
        [SerializeField] private Color borderDim = new Color(0.35f, 0.40f, 0.48f, 0.40f);
        [SerializeField] private Color cooldownTextColor = new Color(1.0f, 0.85f, 0.35f, 1.0f);

        [Header("Animation")]
        [SerializeField] private float fadeSpeed = 7.0f;

        // Target referensi lokal
        private PlayerRoleManager roleManager;
        private KuntilanakGhostVanish ghostVanish;
        private KuntilanakChokeMechanic chokeMechanic;
        private KuntilanakLightSabotage lightSabotage;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            if (mainCanvasGroup == null) mainCanvasGroup = GetComponent<CanvasGroup>();
            if (mainCanvasGroup != null) mainCanvasGroup.alpha = 0f;

            ApplyBottomLeftIconLayout();
        }

        private void ApplyBottomLeftIconLayout()
        {
            var rt = GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0f, 0f);
                rt.pivot = new Vector2(0f, 0f);
                rt.anchoredPosition = new Vector2(272f, 44f);
                rt.sizeDelta = new Vector2(360f, 96f);
            }

            var bgImg = GetComponent<Image>();
            if (bgImg != null) bgImg.enabled = false;

            // Sembunyikan header teks besar agar tampilan bersih seperti referensi
            if (hudHeaderTitle != null) hudHeaderTitle.gameObject.SetActive(false);
            if (disguiseSubInfo != null) disguiseSubInfo.gameObject.SetActive(false);

            ConfigureCardVisual(vanishCard, "UI/Icons/Icon_WujudGaib", "F");
            ConfigureCardVisual(chokeCard, "UI/Icons/Icon_Cekik", "M1/E");
            ConfigureCardVisual(disguiseCard, "UI/Icons/Icon_WujudKuntilanak", "T/5");
            ConfigureCardVisual(sabotageCard, "UI/Icons/Icon_Sabotase", "Q");
        }

        private void ConfigureCardVisual(SkillCardUI card, string resourcePath, string keyLabel)
        {
            if (card == null || card.rootObject == null) return;

            if (card.cardRect != null)
            {
                card.cardRect.anchorMin = new Vector2(0f, 0.5f);
                card.cardRect.anchorMax = new Vector2(0f, 0.5f);
                card.cardRect.pivot = new Vector2(0f, 0.5f);
                card.cardRect.sizeDelta = new Vector2(76f, 76f);
            }

            if (card.titleText != null) card.titleText.gameObject.SetActive(false);
            if (card.statusText != null) card.statusText.gameObject.SetActive(false);

            if (card.keyBadgeText != null)
            {
                card.keyBadgeText.text = keyLabel;
                card.keyBadgeText.fontSize = 13f;
                card.keyBadgeText.alignment = TextAlignmentOptions.Center;

                var badgeParent = card.keyBadgeText.transform.parent as RectTransform;
                if (badgeParent != null && badgeParent.gameObject != card.rootObject)
                {
                    badgeParent.anchorMin = new Vector2(0.5f, 0f);
                    badgeParent.anchorMax = new Vector2(0.5f, 0f);
                    badgeParent.pivot = new Vector2(0.5f, 1f);
                    badgeParent.anchoredPosition = new Vector2(0f, -6f);
                    badgeParent.sizeDelta = new Vector2(64f, 20f);
                    var badgeImg = badgeParent.GetComponent<Image>();
                    if (badgeImg != null) badgeImg.color = new Color(0.10f, 0.11f, 0.14f, 0.90f);
                }
                else
                {
                    var krt = card.keyBadgeText.rectTransform;
                    krt.anchorMin = new Vector2(0.5f, 0f);
                    krt.anchorMax = new Vector2(0.5f, 0f);
                    krt.pivot = new Vector2(0.5f, 1f);
                    krt.anchoredPosition = new Vector2(0f, -6f);
                    krt.sizeDelta = new Vector2(72f, 20f);
                }
            }

            if (card.timerText != null)
            {
                card.timerText.alignment = TextAlignmentOptions.Center;
                card.timerText.fontSize = 18f;
                var trt = card.timerText.rectTransform;
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.sizeDelta = Vector2.zero;
                trt.anchoredPosition = Vector2.zero;
            }

            Sprite sp = Resources.Load<Sprite>(resourcePath);
            if (sp != null)
            {
                if (card.iconImage == null)
                {
                    var iconObj = new GameObject("SkillIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    iconObj.transform.SetParent(card.rootObject.transform, false);
                    iconObj.transform.SetSiblingIndex(1);
                    var irt = iconObj.GetComponent<RectTransform>();
                    irt.anchorMin = Vector2.zero;
                    irt.anchorMax = Vector2.one;
                    irt.offsetMin = new Vector2(4f, 4f);
                    irt.offsetMax = new Vector2(-4f, -4f);
                    card.iconImage = iconObj.GetComponent<Image>();
                }
                card.iconImage.sprite = sp;
                card.iconImage.preserveAspect = true;
                card.iconImage.color = Color.white;
                card.iconImage.enabled = true;
            }
        }

        private void Start()
        {
            TryResolveLocalPlayer();
            SetupCardClickInteractions();
        }

        private void SetupCardClickInteractions()
        {
            if (disguiseCard.rootObject != null)
            {
                var btn = disguiseCard.rootObject.GetComponent<Button>() ?? disguiseCard.rootObject.AddComponent<Button>();
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() =>
                {
                    if (roleManager != null && roleManager.IsImpostor)
                    {
                        if (roleManager.EnableMultiDisguiseSwitching)
                        {
                            var ui = DisguiseSelectionUI.EnsureInstance();
                            ui.ToggleMenu(roleManager);
                        }
                        else if (roleManager.CanTransform)
                        {
                            roleManager.ToggleKuntilanakForm();
                        }
                    }
                });
            }
        }

        private void TryResolveLocalPlayer()
        {
            var players = FindObjectsOfType<PlayerCharacterController>();
            foreach (var p in players)
            {
                var netSetup = p.GetComponent<Pucaci.Network.PlayerNetworkSetup>();
                bool isLocal = (netSetup == null) || (p.TryGetComponent<Mirror.NetworkIdentity>(out var id) && id.isLocalPlayer);
                if (isLocal)
                {
                    roleManager = p.GetComponent<PlayerRoleManager>();
                    ghostVanish = p.GetComponent<KuntilanakGhostVanish>();
                    chokeMechanic = p.GetComponent<KuntilanakChokeMechanic>();
                    lightSabotage = p.GetComponent<KuntilanakLightSabotage>();
                    break;
                }
            }
        }

        private void Update()
        {
            if (roleManager == null)
            {
                TryResolveLocalPlayer();
                if (roleManager == null)
                {
                    FadeOut();
                    return;
                }
            }

            // HUD hanya tampil untuk pemain Impostor (Hantu Kuntilanak)
            if (!roleManager.IsImpostor)
            {
                FadeOut();
                return;
            }

            FadeIn();
            UpdateHeaderInfo();
            UpdateSabotageCard();
            UpdateVanishCard();
            UpdateChokeCard();
            UpdateDisguiseCard();
        }

        private void UpdateHeaderInfo()
        {
            if (hudHeaderTitle == null) return;

            if (roleManager.IsKuntilanakForm)
            {
                hudHeaderTitle.text = "<b><color=#FF4444>KEMAMPUAN HANTU KUNTILANAK</color></b>";
                if (disguiseSubInfo != null)
                {
                    string origName = roleManager.InitialHumanCharacter.ToString().ToUpper();
                    disguiseSubInfo.text = roleManager.EnableMultiDisguiseSwitching
                        ? $"Tekan <b>[T / 5]</b> Wujud Asli (<b>{origName}</b>) | <b>[X]</b> Menu Penyamaran"
                        : $"Tekan <b>[T / 5]</b> Wujud Asli (<b>{origName}</b>)";
                }
            }
            else
            {
                string disguiseName = roleManager.HumanDisguise.ToString().ToUpper();
                hudHeaderTitle.text = $"<b><color=#99BBFF>PENYAMARAN: {disguiseName}</color></b>";
                if (disguiseSubInfo != null)
                {
                    bool sabotageEnabled = lightSabotage != null && lightSabotage.EnableSabotageFeature;
                    string sabotagePrompt = sabotageEnabled ? " | <b>[Q]</b> Sabotase Lampu" : "";
                    disguiseSubInfo.text = roleManager.EnableMultiDisguiseSwitching
                        ? $"Tekan <b>[X]</b> Pilih Penyamaran | <b>[T / 5]</b> Wujud Kunti{sabotagePrompt}"
                        : $"Tekan <b>[T / 5]</b> Wujud Kunti{sabotagePrompt}";
                }
            }
        }

        // =========================================================================
        // 1. CARD [Q] SABOTASE LAMPU DESA
        // =========================================================================
        private void UpdateSabotageCard()
        {
            if (sabotageCard.rootObject == null) return;

            bool sabotageEnabled = lightSabotage != null && lightSabotage.EnableSabotageFeature;
            if (sabotageCard.rootObject.activeSelf != sabotageEnabled)
            {
                sabotageCard.rootObject.SetActive(sabotageEnabled);
            }

            var hudRt = GetComponent<RectTransform>();
            float x = 0f;
            float step = 88f;
            if (vanishCard.cardRect != null) { vanishCard.cardRect.anchoredPosition = new Vector2(x, 0f); x += step; }
            if (chokeCard.cardRect != null) { chokeCard.cardRect.anchoredPosition = new Vector2(x, 0f); x += step; }
            if (disguiseCard.cardRect != null) { disguiseCard.cardRect.anchoredPosition = new Vector2(x, 0f); x += step; }
            if (sabotageEnabled && sabotageCard.cardRect != null) { sabotageCard.cardRect.anchoredPosition = new Vector2(x, 0f); x += step; }
            if (hudRt != null) hudRt.sizeDelta = new Vector2(Mathf.Max(260f, x), hudRt.sizeDelta.y);
            if (!sabotageEnabled) return;

            var vlm = VillageLightManager.Instance;
            if (vlm == null) return;

            // Kuntilanak bisa mensabotase lampu baik saat berwujud Kuntilanak maupun saat masih dalam wujud manusia
            bool canUse = roleManager.IsImpostor;
            bool isSabotaged = vlm.IsSabotaged;
            bool isOnCd = vlm.IsOnCooldown;

            if (isSabotaged)
            {
                // Status: Lampu Padam Aktif
                float rem = vlm.RemainingBlackout;
                float fill = vlm.BlackoutNormalized;
                SetCardState(sabotageCard, canUse, true, sabotageActiveColor, cardBgNormal,
                    fill, "SABOTASE", $"{rem:0.0}s", "<color=#DDAAFF>PADAM TOTAL</color>");

                // Animasi denyut
                ApplyPulse(sabotageCard.cardRect, 1.03f, 8f);
            }
            else if (isOnCd)
            {
                // Status: Cooldown jeda padam
                float rem = vlm.RemainingCooldown;
                float fill = vlm.CooldownNormalized;
                SetCardState(sabotageCard, canUse, false, borderDim, cardBgCooldown,
                    fill, "COOLDOWN", $"{rem:0.0}s", "<color=#FFAA33>JEDA LISTRIK</color>");
                ResetScale(sabotageCard.cardRect);
            }
            else
            {
                // Status: Siap digunakan (bisa diaktifkan baik dalam wujud Kunti maupun manusia)
                Color readyColor = canUse ? sabotageTheme : borderDim;
                string readyStatus = canUse ? "<color=#55FF55>SIAP DIGUNAKAN</color>" : "<color=#888888>NON-AKTIF</color>";
                SetCardState(sabotageCard, canUse, false, readyColor, cardBgNormal,
                    0f, "SABOTASE", "READY", readyStatus);
                ResetScale(sabotageCard.cardRect);
            }
        }

        // =========================================================================
        // 2. CARD [F] WUJUD GAIB (CASPER GHOST MODE)
        // =========================================================================
        private void UpdateVanishCard()
        {
            if (vanishCard.rootObject == null) return;
            if (ghostVanish == null) return;

            bool isKunti = roleManager.IsKuntilanakForm;
            bool isGhostActive = isKunti && ghostVanish.IsGhostForm && (ghostVanish.RemainingGhostDuration > 0.01f);
            bool isOnCd = isKunti && !ghostVanish.IsGhostForm && ghostVanish.IsOnCooldown;

            if (isGhostActive)
            {
                // Status: Melayang / Casper Mode aktif
                float rem = ghostVanish.RemainingGhostDuration;
                float fill = ghostVanish.GhostDurationNormalized;
                bool critical = rem <= 2.0f;
                Color activeCol = critical ? Color.Lerp(Color.red, vanishTheme, Mathf.PingPong(Time.time * 6f, 1f)) : vanishTheme;
                string statusLabel = critical ? "<color=#FF5555>SEGERA HABIS!</color>" : "<color=#88FFFF>MELAYANG</color>";

                SetCardState(vanishCard, isKunti, true, activeCol, cardBgNormal,
                    fill, "WUJUD GAIB", $"{rem:0.0}s", statusLabel);
                ApplyPulse(vanishCard.cardRect, critical ? 1.06f : 1.03f, critical ? 14f : 6f);
            }
            else if (isOnCd)
            {
                // Status: Cooldown wujud gaib
                float rem = ghostVanish.RemainingCooldown;
                float fill = ghostVanish.CooldownNormalized;
                SetCardState(vanishCard, isKunti, false, borderDim, cardBgCooldown,
                    fill, "COOLDOWN", $"{rem:0.0}s", "<color=#FFAA33>PULIHKAN ENERGI</color>");
                ResetScale(vanishCard.cardRect);
            }
            else
            {
                // Status: Siap digunakan
                Color readyColor = isKunti ? vanishTheme : borderDim;
                string readyStatus = isKunti ? "<color=#55FF55>SIAP DIGUNAKAN</color>" : "<color=#888888>WUJUD KUNTI</color>";
                SetCardState(vanishCard, isKunti, false, readyColor, cardBgNormal,
                    0f, "WUJUD GAIB", "READY", readyStatus);
                ResetScale(vanishCard.cardRect);
            }
        }

        // =========================================================================
        // 3. CARD [Klik Kiri / E] CEKIK MANGSA (LETHAL ATTACK)
        // =========================================================================
        private void UpdateChokeCard()
        {
            if (chokeCard.rootObject == null) return;
            if (chokeMechanic == null) return;

            bool isKunti = roleManager.IsKuntilanakForm;
            bool isChoking = chokeMechanic.IsChoking;
            bool isOnCd = chokeMechanic.IsOnCooldown;
            bool hasTarget = isKunti && !isChoking && !isOnCd && (chokeMechanic.CurrentAimTarget != null);

            if (isChoking)
            {
                // Status: Sedang mencekik mangsa
                float timer = chokeMechanic.ChokeTimer;
                float maxD = chokeMechanic.MaxChokeDuration;
                float fill = chokeMechanic.ChokeProgress;
                SetCardState(chokeCard, isKunti, true, chokeTargetInRangeColor, cardBgNormal,
                    fill, "MENYEKIK", $"{timer:0.0}s/{maxD:0}s", "<color=#FF3333>LETHAL ATTACK</color>");
                ApplyPulse(chokeCard.cardRect, 1.05f, 10f);
            }
            else if (isOnCd)
            {
                // Status: Cooldown setelah membunuh/menyekik
                float rem = chokeMechanic.RemainingCooldown;
                float fill = chokeMechanic.CooldownNormalized;
                SetCardState(chokeCard, isKunti, false, borderDim, cardBgCooldown,
                    fill, "COOLDOWN", $"{rem:0.0}s", "<color=#FFAA33>RECOVERY</color>");
                ResetScale(chokeCard.cardRect);
            }
            else if (hasTarget)
            {
                // Status: Mangsa dalam jangkauan 2.4m!
                SetCardState(chokeCard, isKunti, false, chokeTargetInRangeColor, cardBgNormal,
                    0f, "CEKIK MANGSA", "SERANG!", "<color=#FF2222>MANGSA TERKUNCI!</color>");
                ApplyPulse(chokeCard.cardRect, 1.06f, 12f);
            }
            else
            {
                // Status: Siap mencari mangsa
                Color readyColor = isKunti ? chokeTheme : borderDim;
                string readyStatus = isKunti ? "<color=#55FF55>JANGKAUAN 2.4M</color>" : "<color=#888888>WUJUD KUNTI</color>";
                SetCardState(chokeCard, isKunti, false, readyColor, cardBgNormal,
                    0f, "CEKIK MANGSA", "READY", readyStatus);
                ResetScale(chokeCard.cardRect);
            }
        }

        // =========================================================================
        // 4. CARD [1-3] / [T] MENYAMAR (MIMIC TRANSFORM)
        // =========================================================================
        private void UpdateDisguiseCard()
        {
            if (disguiseCard.rootObject == null) return;
            if (roleManager == null) return;

            float lockRem = roleManager.GhostFormUnlockRemaining;
            float cdRem = roleManager.TransformCooldownRemaining;
            bool isLocked = lockRem > 0.05f;
            bool onCd = cdRem > 0.05f;
            bool isKunti = roleManager.IsKuntilanakForm;

            if (isLocked)
            {
                float maxLock = Pucaci.Gameplay.SesajenManager.Instance != null
                    ? Mathf.Max(1f, Pucaci.Gameplay.SesajenManager.Instance.GhostUnlockDelaySeconds)
                    : 40f;
                float fill = Mathf.Clamp01(lockRem / maxLock);
                SetCardState(disguiseCard, true, false, borderDim, cardBgCooldown,
                    fill, "TERKUNCI", $"{Mathf.CeilToInt(lockRem)}s", "<color=#FF5555>BELUM TERBUKA</color>");
                ResetScale(disguiseCard.cardRect);
            }
            else if (onCd)
            {
                float fill = Mathf.Clamp01(cdRem / 2.0f);
                SetCardState(disguiseCard, true, false, borderDim, cardBgCooldown,
                    fill, "TRANSFORM", $"{cdRem:0.0}s", "<color=#FFAA33>COOLDOWN</color>");
                ResetScale(disguiseCard.cardRect);
            }
            else if (isKunti)
            {
                // Kuntilanak siap kembali menjadi wujud aslinya di awal [T / 5] (atau menu penyamaran [X] jika fitur multi-disguise aktif)
                string origName = roleManager.InitialHumanCharacter.ToString().ToUpper();
                string statusText = roleManager.EnableMultiDisguiseSwitching
                    ? $"<color=#DDAAFF>{origName}</color> | [X]"
                    : $"<color=#DDAAFF>{origName}</color>";
                SetCardState(disguiseCard, true, false, disguiseTheme, cardBgNormal,
                    0f, "KEMBALI MANUSIA", "[T / 5]", statusText);
                ResetScale(disguiseCard.cardRect);
            }
            else
            {
                // Sedang dalam wujud manusia: siap pilih penyamaran [X] atau berubah ke wujud Kuntilanak [T / 5]
                if (disguiseCard.keyBadgeText != null)
                {
                    disguiseCard.keyBadgeText.text = roleManager.EnableMultiDisguiseSwitching ? "[1-3] / [T]" : "[T / 5]";
                }
                if (roleManager.EnableMultiDisguiseSwitching)
                {
                    SetCardState(disguiseCard, true, true, disguiseTheme, cardBgNormal,
                        0f, "PILIH PENYAMARAN", "[X]", "<color=#DDAAFF>GANTI WUJUD</color>");
                }
                else
                {
                    SetCardState(disguiseCard, true, true, disguiseTheme, cardBgNormal,
                        0f, "WUJUD KUNTILANAK", "[T / 5]", "<color=#DDAAFF>BERUBAH HANTU</color>");
                }
                ApplyPulse(disguiseCard.cardRect, 1.03f, 4f);
            }
        }

        // =========================================================================
        // HELPER TAMPILAN CARD
        // =========================================================================
        private void SetCardState(
            SkillCardUI card,
            bool isUsable,
            bool isActiveNow,
            Color borderColor,
            Color bgColor,
            float cooldownFill,
            string title,
            string timer,
            string statusDesc)
        {
            if (card.borderImage != null) card.borderImage.color = borderColor;
            if (card.backgroundImage != null) card.backgroundImage.color = bgColor;

            if (card.cooldownOverlay != null)
            {
                bool showOverlay = cooldownFill > 0.01f;
                card.cooldownOverlay.enabled = showOverlay;
                if (showOverlay)
                {
                    card.cooldownOverlay.fillAmount = cooldownFill;
                }
            }

            if (card.titleText != null) card.titleText.text = title;

            if (card.timerText != null)
            {
                bool showTimer = cooldownFill > 0.01f ||
                    (isActiveNow && timer.EndsWith("s"));
                card.timerText.text = showTimer ? timer : string.Empty;
                if (cooldownFill > 0.01f)
                {
                    card.timerText.color = cooldownTextColor;
                }
                else if (isActiveNow)
                {
                    card.timerText.color = Color.white;
                }
                else
                {
                    card.timerText.color = isUsable ? Color.white : new Color(0.6f, 0.6f, 0.6f, 0.8f);
                }
            }

            if (card.statusText != null)
            {
                card.statusText.text = statusDesc;
            }
        }

        private void ApplyPulse(RectTransform rect, float maxScale, float speed)
        {
            if (rect == null) return;
            float s = 1.0f + (maxScale - 1.0f) * Mathf.PingPong(Time.time * speed, 1.0f);
            rect.localScale = new Vector3(s, s, 1.0f);
        }

        private void ResetScale(RectTransform rect)
        {
            if (rect == null) return;
            if (rect.localScale != Vector3.one)
            {
                rect.localScale = Vector3.one;
            }
        }

        private void FadeIn()
        {
            if (mainCanvasGroup == null) return;
            mainCanvasGroup.alpha = Mathf.MoveTowards(mainCanvasGroup.alpha, 1.0f, Time.deltaTime * fadeSpeed);
        }

        private void FadeOut()
        {
            if (mainCanvasGroup == null) return;
            mainCanvasGroup.alpha = Mathf.MoveTowards(mainCanvasGroup.alpha, 0.0f, Time.deltaTime * fadeSpeed);
        }
    }
}
