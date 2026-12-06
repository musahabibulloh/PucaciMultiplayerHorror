using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using Mirror;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using Pucaci.Network;
using Pucaci.Player;

namespace Pucaci.UI
{
    /// <summary>
    /// HUD Jaringan Multiplayer:
    /// 1. Indikator Ping/Latency (ms) di pojok kanan atas dengan warna status (Hijau/Kuning/Merah).
    /// 2. Fitur Text Chat di pojok kanan bawah (menggantikan badge Voice) — tekan [Enter] untuk mengetik & mengirim pesan.
    /// </summary>
    public class MultiplayerNetworkHUD : MonoBehaviour
    {
        public static MultiplayerNetworkHUD Instance { get; private set; }
        public static bool IsChatTyping => Instance != null && Instance.isChatOpen;

        private const int MaxVisibleMessages = 6;
        private const float MessageFadeDelay = 9.0f;

        private Canvas hudCanvas;

        // Ping Indicator (Top-Right)
        private Image pingDotImage;
        private TextMeshProUGUI pingLabelText;
        private float nextPingUpdateTime = 0f;

        // Chat UI (Bottom-Right)
        private CanvasGroup messagesCanvasGroup;
        private TextMeshProUGUI messagesText;
        private GameObject hintPillObj;
        private GameObject inputContainerObj;
        private TMP_InputField chatInputField;

        private bool isChatOpen = false;
        private float lastMessageActivityTime = -20f;
        private readonly List<string> messageHistory = new List<string>();
        private PucaciNetworkManager subscribedNetManager;

        // Waiting for Players Overlay
        private GameObject waitingBannerObj;
        private TextMeshProUGUI waitingBannerText;

        public static MultiplayerNetworkHUD EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindObjectOfType<MultiplayerNetworkHUD>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            var go = new GameObject("MultiplayerNetworkHUD");
            Instance = go.AddComponent<MultiplayerNetworkHUD>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            BuildUI();
        }

        private void OnDestroy()
        {
            if (subscribedNetManager != null)
            {
                subscribedNetManager.OnChatMessageReceived -= HandleChatMessageReceived;
                subscribedNetManager.OnGameplayLoadSync -= HandleGameplayLoadSync;
                subscribedNetManager = null;
            }
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            EnsureNetworkSubscription();
            UpdatePingIndicator();
            HandleChatInput();
            UpdateChatVisibility();
        }

        private void EnsureNetworkSubscription()
        {
            var mgr = PucaciNetworkManager.singleton;
            if (mgr != subscribedNetManager)
            {
                if (subscribedNetManager != null)
                {
                    subscribedNetManager.OnChatMessageReceived -= HandleChatMessageReceived;
                    subscribedNetManager.OnGameplayLoadSync -= HandleGameplayLoadSync;
                }
                subscribedNetManager = mgr;
                if (subscribedNetManager != null)
                {
                    subscribedNetManager.OnChatMessageReceived += HandleChatMessageReceived;
                    subscribedNetManager.OnGameplayLoadSync += HandleGameplayLoadSync;
                }
            }
        }

        private void UpdatePingIndicator()
        {
            if (pingLabelText == null || pingDotImage == null) return;
            if (Time.unscaledTime < nextPingUpdateTime) return;
            nextPingUpdateTime = Time.unscaledTime + 0.4f;

            if (!NetworkClient.active && !NetworkServer.active)
            {
                pingLabelText.text = "OFFLINE";
                pingLabelText.color = new Color(0.7f, 0.72f, 0.78f, 1f);
                pingDotImage.color = new Color(0.55f, 0.58f, 0.65f, 1f);
                return;
            }

            if (NetworkServer.active && NetworkClient.active)
            {
                pingLabelText.text = "HOST • 0 ms";
                Color hostCol = new Color(0.29f, 0.87f, 0.50f, 1f);
                pingLabelText.color = hostCol;
                pingDotImage.color = hostCol;
                return;
            }

            int rttMs = Mathf.Clamp(Mathf.RoundToInt((float)(NetworkTime.rtt * 1000.0)), 0, 9999);
            Color statusColor;
            if (rttMs < 80)
            {
                statusColor = new Color(0.29f, 0.87f, 0.50f, 1f); // Hijau
            }
            else if (rttMs <= 160)
            {
                statusColor = new Color(0.98f, 0.80f, 0.08f, 1f); // Kuning
            }
            else
            {
                statusColor = new Color(0.97f, 0.44f, 0.44f, 1f); // Merah
            }

            pingLabelText.text = $"PING: {rttMs} ms";
            pingLabelText.color = statusColor;
            pingDotImage.color = statusColor;
        }

        private void HandleChatInput()
        {
            if (InGameSettingsUI.Instance != null && InGameSettingsUI.Instance.IsOpen)
            {
                if (isChatOpen) CloseChat(false);
                return;
            }

            bool enterPressed = false;
            bool escapePressed = false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                enterPressed = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
                escapePressed = kb.escapeKey.wasPressedThisFrame;
            }
#else
            enterPressed = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            escapePressed = Input.GetKeyDown(KeyCode.Escape);
#endif

            if (!isChatOpen)
            {
                if (enterPressed)
                {
                    OpenChat();
                }
            }
            else
            {
                if (escapePressed)
                {
                    CloseChat(false);
                }
                else if (enterPressed)
                {
                    CloseChat(true);
                }
            }
        }

        private void OpenChat()
        {
            isChatOpen = true;
            lastMessageActivityTime = Time.unscaledTime;

            if (hintPillObj != null) hintPillObj.SetActive(false);
            if (inputContainerObj != null) inputContainerObj.SetActive(true);

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (chatInputField != null)
            {
                chatInputField.text = string.Empty;
                chatInputField.ActivateInputField();
                chatInputField.Select();
            }
        }

        private void CloseChat(bool sendMessage)
        {
            if (sendMessage && chatInputField != null)
            {
                string msg = chatInputField.text != null ? chatInputField.text.Trim() : string.Empty;
                if (!string.IsNullOrEmpty(msg))
                {
                    if (PucaciNetworkManager.singleton != null)
                    {
                        PucaciNetworkManager.singleton.SendChatMessage(msg);
                    }
                    else
                    {
                        HandleChatMessageReceived("Pemain", msg);
                    }
                }
            }

            isChatOpen = false;
            if (chatInputField != null)
            {
                chatInputField.text = string.Empty;
                chatInputField.DeactivateInputField();
            }
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == chatInputField?.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            if (inputContainerObj != null) inputContainerObj.SetActive(false);
            if (hintPillObj != null) hintPillObj.SetActive(true);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void HandleGameplayLoadSync(int readyCount, int totalCount, bool started)
        {
            if (waitingBannerObj == null) return;
            if (started)
            {
                waitingBannerObj.SetActive(false);
            }
            else
            {
                waitingBannerObj.SetActive(true);
                if (waitingBannerText != null)
                {
                    waitingBannerText.text = $"MENUNGGU PEMAIN LAIN MASUK KE GAME ({readyCount}/{totalCount})...";
                }
            }
        }

        private void HandleChatMessageReceived(string senderName, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            string safeSender = string.IsNullOrWhiteSpace(senderName) ? "Pemain" : senderName.Replace("<", "&lt;").Replace(">", "&gt;");
            string safeText = text.Replace("<", "&lt;").Replace(">", "&gt;");

            messageHistory.Add($"<b><color=#FACC15>{safeSender}:</color></b> {safeText}");
            while (messageHistory.Count > MaxVisibleMessages)
            {
                messageHistory.RemoveAt(0);
            }

            if (messagesText != null)
            {
                messagesText.text = string.Join("\n", messageHistory);
            }
            lastMessageActivityTime = Time.unscaledTime;
        }

        private void UpdateChatVisibility()
        {
            if (messagesCanvasGroup == null) return;
            if (messageHistory.Count == 0)
            {
                messagesCanvasGroup.alpha = 0f;
                return;
            }

            if (isChatOpen)
            {
                messagesCanvasGroup.alpha = 1f;
                return;
            }

            float elapsed = Time.unscaledTime - lastMessageActivityTime;
            if (elapsed <= MessageFadeDelay)
            {
                messagesCanvasGroup.alpha = 1f;
            }
            else
            {
                float fade = Mathf.Clamp01(1f - (elapsed - MessageFadeDelay) / 1.5f);
                messagesCanvasGroup.alpha = fade;
            }
        }

        private void BuildUI()
        {
            hudCanvas = gameObject.GetComponent<Canvas>();
            if (hudCanvas == null) hudCanvas = gameObject.AddComponent<Canvas>();
            hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            hudCanvas.sortingOrder = 65;

            var scaler = gameObject.GetComponent<CanvasScaler>() ?? gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (gameObject.GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            // Indikator ping disembunyikan sesuai permintaan
            BuildChatPanel();
            BuildWaitingBanner();
        }

        private void BuildWaitingBanner()
        {
            waitingBannerObj = new GameObject("WaitingPlayersBanner", typeof(RectTransform), typeof(Image));
            waitingBannerObj.transform.SetParent(transform, false);
            var rt = waitingBannerObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.78f);
            rt.anchorMax = new Vector2(0.5f, 0.78f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(560f, 48f);

            var bg = waitingBannerObj.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.14f, 0.88f);
            bg.raycastTarget = false;

            var txtObj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(waitingBannerObj.transform, false);
            var trt = txtObj.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.sizeDelta = Vector2.zero;

            waitingBannerText = txtObj.GetComponent<TextMeshProUGUI>();
            waitingBannerText.fontSize = 18f;
            waitingBannerText.fontStyle = FontStyles.Bold;
            waitingBannerText.color = new Color(0.98f, 0.80f, 0.08f, 1f);
            waitingBannerText.alignment = TextAlignmentOptions.Center;
            waitingBannerText.raycastTarget = false;

            waitingBannerObj.SetActive(false);
        }

        private void BuildPingIndicator()
        {
            var pingObj = new GameObject("PingIndicator", typeof(RectTransform), typeof(Image));
            pingObj.transform.SetParent(transform, false);
            var rect = pingObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-20f, -16f);
            rect.sizeDelta = new Vector2(156f, 32f);

            var bg = pingObj.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.07f, 0.10f, 0.80f);
            bg.raycastTarget = false;

            var dotObj = new GameObject("StatusDot", typeof(RectTransform), typeof(Image));
            dotObj.transform.SetParent(pingObj.transform, false);
            var dotRect = dotObj.GetComponent<RectTransform>();
            dotRect.anchorMin = new Vector2(0f, 0.5f);
            dotRect.anchorMax = new Vector2(0f, 0.5f);
            dotRect.pivot = new Vector2(0f, 0.5f);
            dotRect.anchoredPosition = new Vector2(12f, 0f);
            dotRect.sizeDelta = new Vector2(10f, 10f);
            pingDotImage = dotObj.GetComponent<Image>();
            pingDotImage.color = new Color(0.29f, 0.87f, 0.50f, 1f);
            pingDotImage.raycastTarget = false;

            var txtObj = new GameObject("PingText", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(pingObj.transform, false);
            var txtRect = txtObj.GetComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(28f, 0f);
            txtRect.offsetMax = new Vector2(-10f, 0f);
            pingLabelText = txtObj.GetComponent<TextMeshProUGUI>();
            pingLabelText.fontSize = 15f;
            pingLabelText.fontStyle = FontStyles.Bold;
            pingLabelText.alignment = TextAlignmentOptions.MidlineLeft;
            pingLabelText.text = "PING: -- ms";
            pingLabelText.raycastTarget = false;
        }

        private void BuildChatPanel()
        {
            var chatRoot = new GameObject("ChatPanel", typeof(RectTransform));
            chatRoot.transform.SetParent(transform, false);
            var rootRect = chatRoot.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(1f, 0f);
            rootRect.anchorMax = new Vector2(1f, 0f);
            rootRect.pivot = new Vector2(1f, 0f);
            rootRect.anchoredPosition = new Vector2(-20f, 18f);
            rootRect.sizeDelta = new Vector2(360f, 210f);

            // Message log container (above input)
            var logObj = new GameObject("MessageLog", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            logObj.transform.SetParent(chatRoot.transform, false);
            var logRect = logObj.GetComponent<RectTransform>();
            logRect.anchorMin = new Vector2(0f, 0f);
            logRect.anchorMax = new Vector2(1f, 1f);
            logRect.offsetMin = new Vector2(0f, 44f);
            logRect.offsetMax = Vector2.zero;
            var logBg = logObj.GetComponent<Image>();
            logBg.color = new Color(0.05f, 0.06f, 0.09f, 0.62f);
            logBg.raycastTarget = false;

            messagesCanvasGroup = logObj.GetComponent<CanvasGroup>();
            messagesCanvasGroup.alpha = 0f;
            messagesCanvasGroup.blocksRaycasts = false;

            var msgTextObj = new GameObject("MessagesText", typeof(RectTransform), typeof(TextMeshProUGUI));
            msgTextObj.transform.SetParent(logObj.transform, false);
            var msgRect = msgTextObj.GetComponent<RectTransform>();
            msgRect.anchorMin = Vector2.zero;
            msgRect.anchorMax = Vector2.one;
            msgRect.offsetMin = new Vector2(10f, 8f);
            msgRect.offsetMax = new Vector2(-10f, -8f);
            messagesText = msgTextObj.GetComponent<TextMeshProUGUI>();
            messagesText.fontSize = 15f;
            messagesText.color = Color.white;
            messagesText.alignment = TextAlignmentOptions.BottomLeft;
            messagesText.enableWordWrapping = true;
            messagesText.richText = true;
            messagesText.raycastTarget = false;

            // Closed Hint Pill
            hintPillObj = new GameObject("ChatHintPill", typeof(RectTransform), typeof(Image));
            hintPillObj.transform.SetParent(chatRoot.transform, false);
            var hintRect = hintPillObj.GetComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(1f, 0f);
            hintRect.anchorMax = new Vector2(1f, 0f);
            hintRect.pivot = new Vector2(1f, 0f);
            hintRect.anchoredPosition = Vector2.zero;
            hintRect.sizeDelta = new Vector2(138f, 34f);
            var hintBg = hintPillObj.GetComponent<Image>();
            hintBg.color = new Color(0.06f, 0.07f, 0.10f, 0.78f);
            hintBg.raycastTarget = false;

            var hintTxtObj = new GameObject("HintText", typeof(RectTransform), typeof(TextMeshProUGUI));
            hintTxtObj.transform.SetParent(hintPillObj.transform, false);
            var hintTxtRect = hintTxtObj.GetComponent<RectTransform>();
            hintTxtRect.anchorMin = Vector2.zero;
            hintTxtRect.anchorMax = Vector2.one;
            hintTxtRect.sizeDelta = Vector2.zero;
            var hintTmp = hintTxtObj.GetComponent<TextMeshProUGUI>();
            hintTmp.fontSize = 14f;
            hintTmp.fontStyle = FontStyles.Bold;
            hintTmp.color = new Color(0.85f, 0.88f, 0.94f, 0.95f);
            hintTmp.alignment = TextAlignmentOptions.Center;
            hintTmp.text = "[Enter] Chat";
            hintTmp.raycastTarget = false;

            // Open Input Field
            inputContainerObj = new GameObject("ChatInputContainer", typeof(RectTransform), typeof(Image));
            inputContainerObj.transform.SetParent(chatRoot.transform, false);
            var inputRect = inputContainerObj.GetComponent<RectTransform>();
            inputRect.anchorMin = new Vector2(0f, 0f);
            inputRect.anchorMax = new Vector2(1f, 0f);
            inputRect.pivot = new Vector2(0.5f, 0f);
            inputRect.anchoredPosition = Vector2.zero;
            inputRect.sizeDelta = new Vector2(0f, 38f);
            var inputBg = inputContainerObj.GetComponent<Image>();
            inputBg.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);

            var textAreaObj = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
            textAreaObj.transform.SetParent(inputContainerObj.transform, false);
            var areaRect = textAreaObj.GetComponent<RectTransform>();
            areaRect.anchorMin = Vector2.zero;
            areaRect.anchorMax = Vector2.one;
            areaRect.offsetMin = new Vector2(10f, 4f);
            areaRect.offsetMax = new Vector2(-10f, -4f);

            var placeholderObj = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            placeholderObj.transform.SetParent(textAreaObj.transform, false);
            var phRect = placeholderObj.GetComponent<RectTransform>();
            phRect.anchorMin = Vector2.zero;
            phRect.anchorMax = Vector2.one;
            phRect.sizeDelta = Vector2.zero;
            var phTmp = placeholderObj.GetComponent<TextMeshProUGUI>();
            phTmp.fontSize = 15f;
            phTmp.fontStyle = FontStyles.Italic;
            phTmp.color = new Color(0.6f, 0.65f, 0.72f, 0.7f);
            phTmp.alignment = TextAlignmentOptions.MidlineLeft;
            phTmp.text = "Ketik pesan... (Enter kirim, Esc batal)";

            var inputTxtObj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            inputTxtObj.transform.SetParent(textAreaObj.transform, false);
            var inTxtRect = inputTxtObj.GetComponent<RectTransform>();
            inTxtRect.anchorMin = Vector2.zero;
            inTxtRect.anchorMax = Vector2.one;
            inTxtRect.sizeDelta = Vector2.zero;
            var inTmp = inputTxtObj.GetComponent<TextMeshProUGUI>();
            inTmp.fontSize = 15f;
            inTmp.color = Color.white;
            inTmp.alignment = TextAlignmentOptions.MidlineLeft;

            chatInputField = inputContainerObj.AddComponent<TMP_InputField>();
            chatInputField.textViewport = areaRect;
            chatInputField.textComponent = inTmp;
            chatInputField.placeholder = phTmp;
            chatInputField.characterLimit = 140;
            chatInputField.lineType = TMP_InputField.LineType.SingleLine;

            inputContainerObj.SetActive(false);
        }
    }
}
