using System.Collections.Generic;
using Mirror;
using Pucaci.Network;
using Pucaci.Player;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Pucaci.UI
{
    /// <summary>
    /// Party Lobby 3D ala Secret Neighbor di MainMenu sebelum masuk ke Gameplay:
    /// - Menampilkan Kode Party (Party Code) + tombol Salin Kode untuk mengundang teman.
    /// - Menampilkan 4 slot karakter 3D di depan kamera (siluet kosong jika belum bergabung, model 3D jika sudah masuk).
    /// - Setiap pemain bisa memilih karakter & menekan tombol READY.
    /// - Saat 4 pemain terkumpul dan semuanya READY, game otomatis dimulai ke scene Gameplay.
    /// </summary>
    public class PartyLobbyUI : MonoBehaviour
    {
        public static PartyLobbyUI Instance { get; private set; }

        private Canvas lobbyCanvas;
        private CanvasGroup canvasGroup;

        private TMP_Text titleCountText;
        private TMP_Text partyCodeText;
        private TMP_Text copyFeedbackText;
        private TMP_Text statusFooterText;
        private TMP_Text readyButtonText;
        private Image readyButtonImage;
        private Button copyCodeButton;
        private Button chooseCharButton;
        private Button readyButton;
        private Button leavePartyButton;

        private GameObject charPickerPopup;
        private readonly Button[] pickerButtons = new Button[4];
        private readonly Image[] pickerBgImages = new Image[4];
        private readonly TMP_Text[] pickerLabels = new TMP_Text[4];
        private readonly CharacterType[] pickerCharTypes = { CharacterType.Laras, CharacterType.PakMamat, CharacterType.PakVincent, CharacterType.Rocky };
        private readonly TMP_Text[] slotNameLabels = new TMP_Text[4];
        private readonly TMP_Text[] slotReadyLabels = new TMP_Text[4];

        // 3D Stage
        private GameObject stageRoot;
        private readonly GameObject[] stageSlotModels = new GameObject[4];
        private readonly int[] lastSlotCharIndex = { -1, -1, -1, -1 };
        private readonly bool[] lastSlotOccupied = { false, false, false, false };

        private bool isLocalReady = false;
        private string currentPartyCode = "";
        private float countdownRemaining = -1f;
        private PucaciNetworkManager netMgr;

        public bool IsLobbyVisible { get; private set; }

        public static PartyLobbyUI EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindObjectOfType<PartyLobbyUI>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            var go = new GameObject("PartyLobbyUI");
            return go.AddComponent<PartyLobbyUI>();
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
            SetLobbyVisible(false);
        }

        private void OnEnable()
        {
            HookNetworkEvents();
        }

        private void OnDisable()
        {
            UnhookNetworkEvents();
            DestroyStage();
        }

        private void HookNetworkEvents()
        {
            netMgr = PucaciNetworkManager.singleton ?? FindObjectOfType<PucaciNetworkManager>();
            if (netMgr != null)
            {
                netMgr.OnLobbyStateChanged -= HandleLobbyStateChanged;
                netMgr.OnLobbyStateChanged += HandleLobbyStateChanged;
                netMgr.OnCountdownTick -= HandleCountdownTick;
                netMgr.OnCountdownTick += HandleCountdownTick;
            }
            if (PucaciMultiplayerLauncher.Instance != null)
            {
                PucaciMultiplayerLauncher.Instance.OnStatusChanged -= HandleLauncherStatusChanged;
                PucaciMultiplayerLauncher.Instance.OnStatusChanged += HandleLauncherStatusChanged;
            }
        }

        private void HandleLauncherStatusChanged(string _)
        {
            if (IsLobbyVisible) RefreshLobbyDisplay();
        }

        private void UnhookNetworkEvents()
        {
            if (netMgr != null)
            {
                netMgr.OnLobbyStateChanged -= HandleLobbyStateChanged;
                netMgr.OnCountdownTick -= HandleCountdownTick;
            }
            if (PucaciMultiplayerLauncher.Instance != null)
            {
                PucaciMultiplayerLauncher.Instance.OnStatusChanged -= HandleLauncherStatusChanged;
            }
        }

        private void Update()
        {
            if (netMgr == null)
            {
                HookNetworkEvents();
            }

            bool hasLobbySlots = netMgr != null && netMgr.LobbySlots != null && netMgr.LobbySlots.Count > 0;
            bool networkActive = NetworkServer.active || NetworkClient.active;
            if (networkActive && hasLobbySlots && !IsLobbyVisible)
            {
                ShowLobby(netMgr.ActiveRoomCode);
            }
            else if (!networkActive && IsLobbyVisible)
            {
                HideLobby();
            }

            if (IsLobbyVisible)
            {
                UpdateSlotFloatingLabels();
            }
        }

        public void ShowLobby(string partyCode = "")
        {
            if (!string.IsNullOrEmpty(partyCode))
            {
                currentPartyCode = partyCode;
            }
            else if (PucaciMultiplayerLauncher.Instance != null && !string.IsNullOrEmpty(PucaciMultiplayerLauncher.Instance.CurrentPartyCode))
            {
                currentPartyCode = PucaciMultiplayerLauncher.Instance.CurrentPartyCode;
            }

            isLocalReady = false;
            countdownRemaining = -1f;
            SetLobbyVisible(true);
            EnsureStage();
            RefreshLobbyDisplay();
        }

        public void HideLobby()
        {
            isLocalReady = false;
            countdownRemaining = -1f;
            SetLobbyVisible(false);
            DestroyStage();
        }

        private void SetLobbyVisible(bool visible)
        {
            IsLobbyVisible = visible;
            if (lobbyCanvas != null) lobbyCanvas.enabled = visible;
            if (canvasGroup != null)
            {
                canvasGroup.alpha = visible ? 1f : 0f;
                canvasGroup.blocksRaycasts = visible;
                canvasGroup.interactable = visible;
            }
            if (charPickerPopup != null && !visible)
            {
                charPickerPopup.SetActive(false);
            }

            if (MainMenuController.Instance != null)
            {
                var menuCanvas = MainMenuController.Instance.GetComponentInParent<Canvas>();
                if (menuCanvas != null) menuCanvas.enabled = !visible;
            }

            var heroVincent = GameObject.Find("/Environment_Background/Hero_Vincent");
            if (heroVincent != null)
            {
                heroVincent.SetActive(!visible);
            }
        }

        private void HandleLobbyStateChanged(LobbySlotInfo[] slots)
        {
            countdownRemaining = -1f;
            RefreshLobbyDisplay();
        }

        private void HandleCountdownTick(float remaining)
        {
            countdownRemaining = remaining;
            if (statusFooterText != null)
            {
                statusFooterText.text = $"<color=#00FFAA><b>SEMUA SIAP! MEMULAI DALAM {Mathf.CeilToInt(remaining)}...</b></color>";
            }
        }

        private void RefreshLobbyDisplay()
        {
            if (netMgr == null) netMgr = PucaciNetworkManager.singleton;
            var slots = netMgr != null ? netMgr.LobbySlots : null;
            int count = slots != null ? slots.Count : 0;
            int target = netMgr != null ? netMgr.TargetPlayerCount : 4;

            if (titleCountText != null)
            {
                titleCountText.text = $"PARTY LOBBY  <color=#FFB347>({count} / {target})</color>";
            }

            if (netMgr != null && !string.IsNullOrEmpty(netMgr.ActiveRoomCode))
            {
                currentPartyCode = netMgr.ActiveRoomCode;
            }
            else if (string.IsNullOrEmpty(currentPartyCode) &&
                PucaciMultiplayerLauncher.Instance != null &&
                !string.IsNullOrEmpty(PucaciMultiplayerLauncher.Instance.CurrentPartyCode))
            {
                currentPartyCode = PucaciMultiplayerLauncher.Instance.CurrentPartyCode;
            }

            bool isPublicParty = string.Equals(currentPartyCode, "PUBLIC", System.StringComparison.OrdinalIgnoreCase);

            if (partyCodeText != null)
            {
                if (isPublicParty)
                {
                    partyCodeText.text = "<color=#4ADE80><b>PUBLIC PARTY</b></color>  <size=14><color=#CBD5E1>(Terbuka untuk semua)</color></size>";
                }
                else if (!string.IsNullOrEmpty(currentPartyCode))
                {
                    partyCodeText.text = $"<color=#FACC15><b>PRIVATE PARTY</b></color> • KODE: <color=#FFB347><b>{currentPartyCode}</b></color>";
                }
                else if (Mirror.NetworkClient.isConnected || Mirror.NetworkServer.active)
                {
                    partyCodeText.text = "TERHUBUNG KE PARTY";
                }
                else if (PucaciMultiplayerLauncher.Instance != null && !string.IsNullOrEmpty(PucaciMultiplayerLauncher.Instance.LastStatus))
                {
                    partyCodeText.text = $"<color=#AACCFF>{PucaciMultiplayerLauncher.Instance.LastStatus}</color>";
                }
                else
                {
                    partyCodeText.text = "MENGHUBUNGKAN...";
                }
            }
            if (copyCodeButton != null)
            {
                copyCodeButton.gameObject.SetActive(!isPublicParty && !string.IsNullOrEmpty(currentPartyCode));
            }

            int readyCount = 0;
            int localConnId = netMgr != null ? netMgr.LocalLobbyConnectionId : -1;

            for (int i = 0; i < 4; i++)
            {
                bool occupied = slots != null && i < slots.Count;
                if (occupied)
                {
                    var info = slots[i];
                    if (info.isReady) readyCount++;
                    if (info.connectionId == localConnId)
                    {
                        isLocalReady = info.isReady;
                        CharacterSelectionData.CurrentCharacter = (CharacterType)info.characterIndex;
                    }

                    if (slotNameLabels[i] != null)
                    {
                        slotNameLabels[i].text = info.playerName;
                    }
                    if (slotReadyLabels[i] != null)
                    {
                        slotReadyLabels[i].text = info.isReady
                            ? "<color=#55FF77><b>READY</b></color>"
                            : "<color=#FFCC66>BELUM READY</color>";
                    }
                    UpdateStageSlotModel(i, true, info.characterIndex);
                }
                else
                {
                    if (slotNameLabels[i] != null) slotNameLabels[i].text = "<color=#99AABB>Slot Kosong</color>";
                    if (slotReadyLabels[i] != null) slotReadyLabels[i].text = "<color=#667788>Menunggu Teman...</color>";
                    UpdateStageSlotModel(i, false, -1);
                }
            }

            if (readyButtonText != null)
            {
                readyButtonText.text = isLocalReady ? "BATAL READY" : "READY";
            }
            if (readyButtonImage != null)
            {
                readyButtonImage.color = isLocalReady
                    ? new Color(0.20f, 0.65f, 0.30f, 1f)
                    : new Color(0.92f, 0.36f, 0.08f, 1f);
            }

            int minPlayers = netMgr != null ? netMgr.MinPlayersToStart : 2;
            if (statusFooterText != null && countdownRemaining < 0f)
            {
                if (count < minPlayers)
                {
                    statusFooterText.text = $"Undang teman via Kode Party! ({count}/{target} Pemain, min {minPlayers} untuk mulai)";
                }
                else
                {
                    statusFooterText.text = $"Siap bermain! ({readyCount}/{count} Ready — semua pemain tekan READY untuk mulai)";
                }
            }

            RefreshCharacterPickerAvailability(slots, localConnId);
        }

        private void RefreshCharacterPickerAvailability(System.Collections.Generic.IReadOnlyList<LobbySlotInfo> slots, int localConnId)
        {
            for (int i = 0; i < pickerCharTypes.Length; i++)
            {
                if (pickerButtons[i] == null) continue;

                int charIdx = (int)pickerCharTypes[i];
                bool takenByOther = false;
                bool chosenByMe = false;

                if (slots != null)
                {
                    for (int s = 0; s < slots.Count; s++)
                    {
                        if (slots[s].characterIndex == charIdx)
                        {
                            if (slots[s].connectionId == localConnId) chosenByMe = true;
                            else takenByOther = true;
                        }
                    }
                }

                pickerButtons[i].interactable = !takenByOther;
                if (pickerBgImages[i] != null)
                {
                    pickerBgImages[i].color = takenByOther
                        ? new Color(0.10f, 0.10f, 0.12f, 0.55f)
                        : (chosenByMe ? new Color(0.18f, 0.42f, 0.28f, 1f) : new Color(0.16f, 0.22f, 0.28f, 1f));
                }
                if (pickerLabels[i] != null)
                {
                    string baseName = CharacterSelectionData.GetCharacterName(pickerCharTypes[i]);
                    pickerLabels[i].text = takenByOther ? $"<color=#FF6666>{baseName}\n(DIPAKAI)</color>" : baseName;
                }
            }
        }

        private void EnsureStage()
        {
            if (stageRoot != null) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            stageRoot = new GameObject("PartyLobby3DStage");
            Vector3 forwardFlat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (forwardFlat.sqrMagnitude < 0.01f) forwardFlat = Vector3.forward;

            Vector3 stagePos = cam.transform.position + forwardFlat * 4.5f;
            if (Physics.Raycast(stagePos + Vector3.up * 3f, Vector3.down, out RaycastHit groundHit, 12f, ~0, QueryTriggerInteraction.Ignore))
            {
                stagePos.y = groundHit.point.y;
            }
            else
            {
                stagePos.y = cam.transform.position.y - 1.25f;
            }
            stageRoot.transform.position = stagePos;
            stageRoot.transform.rotation = Quaternion.LookRotation(-forwardFlat, Vector3.up);

            // Warm lantern light in front of the 4 characters
            var lightObj = new GameObject("LobbyWarmLight");
            lightObj.transform.SetParent(stageRoot.transform, false);
            lightObj.transform.localPosition = new Vector3(0f, 1.8f, 1.6f);
            var pl = lightObj.AddComponent<Light>();
            pl.type = LightType.Point;
            pl.range = 10f;
            pl.intensity = 3.2f;
            pl.color = new Color(1f, 0.85f, 0.62f);

            for (int i = 0; i < 4; i++)
            {
                lastSlotOccupied[i] = false;
                lastSlotCharIndex[i] = -1;
                UpdateStageSlotModel(i, false, -1);
            }
        }

        private void DestroyStage()
        {
            if (stageRoot != null)
            {
                Destroy(stageRoot);
                stageRoot = null;
            }
            for (int i = 0; i < 4; i++)
            {
                stageSlotModels[i] = null;
                lastSlotOccupied[i] = false;
                lastSlotCharIndex[i] = -1;
            }
        }

        private void UpdateStageSlotModel(int slotIdx, bool occupied, int charIndex)
        {
            if (stageRoot == null) return;
            if (lastSlotOccupied[slotIdx] == occupied && lastSlotCharIndex[slotIdx] == charIndex && stageSlotModels[slotIdx] != null)
            {
                return;
            }

            lastSlotOccupied[slotIdx] = occupied;
            lastSlotCharIndex[slotIdx] = charIndex;

            if (stageSlotModels[slotIdx] != null)
            {
                Destroy(stageSlotModels[slotIdx]);
                stageSlotModels[slotIdx] = null;
            }

            float[] xOffsets = { 1.65f, 0.55f, -0.55f, -1.65f };
            Vector3 localPos = new Vector3(xOffsets[slotIdx], 0f, Mathf.Abs(xOffsets[slotIdx]) * 0.12f);

            if (!occupied)
            {
                // Slot kosong tidak perlu menampilkan siluet kapsul/oval
                return;
            }

            GameObject modelObj = InstantiatePreviewCharacter((CharacterType)charIndex);
            if (modelObj == null)
            {
                modelObj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Destroy(modelObj.GetComponent<Collider>());
            }

            modelObj.name = $"LobbyChar_{slotIdx}_{(CharacterType)charIndex}";
            modelObj.transform.SetParent(stageRoot.transform, false);
            modelObj.transform.localPosition = localPos;
            modelObj.transform.localRotation = Quaternion.identity;
            stageSlotModels[slotIdx] = modelObj;
        }

        private GameObject InstantiatePreviewCharacter(CharacterType type)
        {
            GameObject playerPrefab = netMgr != null ? netMgr.playerPrefab : null;
#if UNITY_EDITOR
            if (playerPrefab == null)
            {
                playerPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/PlayerCharacter.prefab");
            }
#endif
            GameObject visualSource = null;
            if (playerPrefab != null)
            {
                string childName = type switch
                {
                    CharacterType.Laras => "Model_Laras",
                    CharacterType.PakMamat => "Model_PakMamat",
                    CharacterType.Rocky => "Model_Rocky",
                    CharacterType.PakVincent => "Model_PakVincent",
                    CharacterType.Kuntilanak => "Model_Kuntilanak",
                    _ => "Model_Laras"
                };
                Transform childTr = playerPrefab.transform.Find(childName);
                if (childTr != null) visualSource = childTr.gameObject;
            }

#if UNITY_EDITOR
            if (visualSource == null && type == CharacterType.PakVincent)
            {
                visualSource = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Models/Character/Pak Vincent/Idle.fbx");
            }
#endif
            if (visualSource == null && type == CharacterType.PakVincent)
            {
                var heroVincent = GameObject.Find("/Environment_Background/Hero_Vincent");
                if (heroVincent != null) visualSource = heroVincent;
            }

            if (visualSource == null && playerPrefab != null)
            {
                Transform fallbackTr = playerPrefab.transform.Find("Model_Laras");
                if (fallbackTr != null) visualSource = fallbackTr.gameObject;
            }

            if (visualSource == null) return null;

            GameObject preview = Instantiate(visualSource);
            preview.SetActive(true);
            preview.transform.localPosition = Vector3.zero;
            preview.transform.localRotation = Quaternion.identity;

            foreach (var cv in preview.GetComponentsInChildren<Canvas>(true)) DestroyImmediate(cv.gameObject);
            foreach (var tmp in preview.GetComponentsInChildren<TMP_Text>(true)) DestroyImmediate(tmp.gameObject);
            foreach (var rb in preview.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
            foreach (var col in preview.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
            foreach (var lgt in preview.GetComponentsInChildren<Light>(true)) DestroyImmediate(lgt.gameObject);
            foreach (var tr in preview.GetComponentsInChildren<Transform>(true))
            {
                if (tr == null) continue;
                string n = tr.name;
                if (n.IndexOf("Flashlight", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Senter", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    DestroyImmediate(tr.gameObject);
                }
            }

            var anim = preview.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                anim.applyRootMotion = false;
                anim.enabled = true;
            }
            foreach (var r in preview.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.enabled = true;
            }

            return preview;
        }

        private void UpdateSlotFloatingLabels()
        {
            if (stageRoot == null || Camera.main == null) return;
            float[] xOffsets = { 1.65f, 0.55f, -0.55f, -1.65f };
            for (int i = 0; i < 4; i++)
            {
                Vector3 worldPos = stageRoot.transform.TransformPoint(new Vector3(xOffsets[i], 2.15f, Mathf.Abs(xOffsets[i]) * 0.12f));
                Vector3 screenPos = Camera.main.WorldToScreenPoint(worldPos);
                bool inFront = screenPos.z > 0.1f;

                if (slotNameLabels[i] != null)
                {
                    slotNameLabels[i].gameObject.SetActive(inFront);
                    if (inFront) slotNameLabels[i].rectTransform.position = screenPos;
                }
                if (slotReadyLabels[i] != null)
                {
                    slotReadyLabels[i].gameObject.SetActive(inFront);
                    if (inFront) slotReadyLabels[i].rectTransform.position = screenPos + new Vector3(0f, -24f, 0f);
                }
            }
        }

        private void BuildUI()
        {
            lobbyCanvas = gameObject.AddComponent<Canvas>();
            lobbyCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            lobbyCanvas.sortingOrder = 60;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            gameObject.AddComponent<GraphicRaycaster>();
            canvasGroup = gameObject.AddComponent<CanvasGroup>();

            // Floating labels for 4 slots
            for (int i = 0; i < 4; i++)
            {
                slotNameLabels[i] = CreateFloatingText($"SlotName_{i}", 20, Color.white);
                slotReadyLabels[i] = CreateFloatingText($"SlotReady_{i}", 15, new Color(1f, 0.85f, 0.45f));
            }

            // Top bar: Party Lobby count + Party Code + Salin Kode
            var topBar = CreatePanel("TopBar", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -24f), new Vector2(820f, 74f), new Color(0.06f, 0.08f, 0.12f, 0.88f));

            titleCountText = CreateTMP(topBar.transform, "TitleCount", "PARTY LOBBY (0 / 4)", 24, FontStyles.Bold,
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24f, 0f), new Vector2(300f, 44f), TextAlignmentOptions.Left);

            partyCodeText = CreateTMP(topBar.transform, "PartyCodeText", "KODE PARTY: ...", 20, FontStyles.Bold,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(40f, 0f), new Vector2(300f, 44f), TextAlignmentOptions.Center);

            copyCodeButton = CreateButton(topBar.transform, "CopyCodeBtn", "SALIN KODE", new Color(0.20f, 0.45f, 0.72f, 1f),
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0f), new Vector2(140f, 44f));
            copyCodeButton.onClick.AddListener(OnCopyCodeClicked);

            copyFeedbackText = CreateTMP(transform, "CopyFeedback", "", 16, FontStyles.Bold,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -104f), new Vector2(300f, 28f), TextAlignmentOptions.Center);
            copyFeedbackText.color = new Color(0.4f, 1f, 0.6f);

            // Tombol Pilih Karakter di lobby dinonaktifkan sesuai permintaan (karakter otomatis/acak dari server)
            chooseCharButton = null;
            charPickerPopup = null;

            // Bottom-Right: READY button + Leave Party + Status
            readyButton = CreateButton(transform, "ReadyBtn", "READY", new Color(0.92f, 0.36f, 0.08f, 1f),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-38f, 54f), new Vector2(260f, 74f));
            readyButtonImage = readyButton.GetComponent<Image>();
            readyButtonText = readyButton.GetComponentInChildren<TMP_Text>();
            readyButtonText.fontSize = 26;
            readyButton.onClick.AddListener(OnReadyClicked);

            leavePartyButton = CreateButton(transform, "LeavePartyBtn", "KELUAR PARTY", new Color(0.35f, 0.14f, 0.16f, 0.92f),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-316f, 54f), new Vector2(170f, 52f));
            leavePartyButton.onClick.AddListener(OnLeavePartyClicked);

            statusFooterText = CreateTMP(transform, "StatusFooter", "Menunggu 4 pemain...", 16, FontStyles.Normal,
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-38f, 18f), new Vector2(560f, 28f), TextAlignmentOptions.Right);
        }

        private void BuildCharacterPickerPopup()
        {
            charPickerPopup = CreatePanel("CharPickerPopup", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(38f, 114f), new Vector2(460f, 154f), new Color(0.08f, 0.10f, 0.14f, 0.96f));
            charPickerPopup.SetActive(false);

            for (int i = 0; i < pickerCharTypes.Length; i++)
            {
                CharacterType ct = pickerCharTypes[i];
                float x = 14f + i * 110f;
                var btn = CreateButton(charPickerPopup.transform, $"Pick_{ct}", CharacterSelectionData.GetCharacterName(ct),
                    new Color(0.16f, 0.22f, 0.28f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(x, 0f), new Vector2(100f, 126f));
                pickerButtons[i] = btn;
                pickerBgImages[i] = btn.GetComponent<Image>();

                Sprite portrait = Resources.Load<Sprite>($"UI/Portraits/Portrait_{ct}");
                if (portrait != null)
                {
                    var imgObj = new GameObject("Portrait", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    imgObj.transform.SetParent(btn.transform, false);
                    var irt = imgObj.GetComponent<RectTransform>();
                    irt.anchorMin = new Vector2(0.5f, 1f);
                    irt.anchorMax = new Vector2(0.5f, 1f);
                    irt.pivot = new Vector2(0.5f, 1f);
                    irt.anchoredPosition = new Vector2(0f, -6f);
                    irt.sizeDelta = new Vector2(86f, 86f);
                    var im = imgObj.GetComponent<Image>();
                    im.sprite = portrait;
                    im.preserveAspect = true;

                    var txt = btn.GetComponentInChildren<TMP_Text>();
                    pickerLabels[i] = txt;
                    if (txt != null)
                    {
                        txt.rectTransform.anchorMin = new Vector2(0f, 0f);
                        txt.rectTransform.anchorMax = new Vector2(1f, 0f);
                        txt.rectTransform.pivot = new Vector2(0.5f, 0f);
                        txt.rectTransform.anchoredPosition = new Vector2(0f, 4f);
                        txt.rectTransform.sizeDelta = new Vector2(0f, 26f);
                        txt.fontSize = 13;
                    }
                }

                btn.onClick.AddListener(() =>
                {
                    CharacterSelectionData.CurrentCharacter = ct;
                    if (netMgr != null) netMgr.SendClientCharacter((int)ct);
                    charPickerPopup.SetActive(false);
                });
            }
        }

        private void OnCopyCodeClicked()
        {
            if (!string.IsNullOrEmpty(currentPartyCode))
            {
                GUIUtility.systemCopyBuffer = currentPartyCode;
                if (copyFeedbackText != null) copyFeedbackText.text = "Kode Party disalin!";
            }
        }

        private void OnReadyClicked()
        {
            isLocalReady = !isLocalReady;
            if (netMgr != null)
            {
                netMgr.SendClientReady(isLocalReady);
            }
            RefreshLobbyDisplay();
        }

        private void OnLeavePartyClicked()
        {
            if (NetworkServer.active && NetworkClient.isConnected)
            {
                NetworkManager.singleton.StopHost();
            }
            else if (NetworkClient.isConnected)
            {
                NetworkManager.singleton.StopClient();
            }
            HideLobby();
        }

        private TMP_Text CreateFloatingText(string objName, float fontSize, Color color)
        {
            var obj = new GameObject(objName, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            obj.transform.SetParent(transform, false);
            var rt = obj.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(240f, 34f);
            var t = obj.GetComponent<TextMeshProUGUI>();
            t.fontSize = fontSize;
            t.fontStyle = FontStyles.Bold;
            t.alignment = TextAlignmentOptions.Center;
            t.color = color;
            return t;
        }

        private GameObject CreatePanel(string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color col)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            obj.transform.SetParent(transform, false);
            var rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            obj.GetComponent<Image>().color = col;
            return obj;
        }

        private TMP_Text CreateTMP(Transform parent, string name, string text, float size, FontStyles style,
            Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 sizeDelta, TextAlignmentOptions align)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            obj.transform.SetParent(parent, false);
            var rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
            var t = obj.GetComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = Color.white;
            return t;
        }

        private Button CreateButton(Transform parent, string name, string label, Color bgCol,
            Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 sizeDelta)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            obj.transform.SetParent(parent, false);
            var rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
            obj.GetComponent<Image>().color = bgCol;

            var txt = CreateTMP(obj.transform, "Label", label, 18, FontStyles.Bold,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
            return obj.GetComponent<Button>();
        }
    }
}
