using System.Collections.Generic;
using Pucaci.Core;
using Pucaci.Player;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Pucaci.UI
{
    public class MainMenuController : MonoBehaviour
    {
        public static MainMenuController Instance { get; private set; }

        [Header("Scene Configuration")]
        [Tooltip("Nama scene game yang dimuat saat tombol Latihan Sendiri atau Mulai ditekan")]
        [SerializeField] private string gameSceneName = "Gameplay";

        [Header("Multiplayer Launcher")]
        [SerializeField] private MonoBehaviour multiplayerLauncherComponent;
        private IMultiplayerLauncher multiplayerLauncher;

        [Header("Panels")]
        [SerializeField] private MenuPanel mainPanel;
        [SerializeField] private MenuPanel characterSelectPanel;
        [SerializeField] private MenuPanel mabarPanel;
        [SerializeField] private MenuPanel caraBermainPanel;
        [SerializeField] private MenuPanel settingsPanel;
        [SerializeField] private MenuPanel creditsPanel;
        [SerializeField] private MenuPanel quitConfirmDialog;

        [Header("Main Menu Buttons")]
        [SerializeField] private Button playButton;
        [SerializeField] private Button mabarButton;
        [SerializeField] private Button caraBermainButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button creditsButton;
        [SerializeField] private Button quitButton;

        [Header("Character Selection Panel Elements")]
        [SerializeField] private Button selectLarasCardButton;
        [SerializeField] private Button selectMamatCardButton;
        [SerializeField] private Button selectKuntiCardButton;
        [SerializeField] private Button selectVincentCardButton;
        [SerializeField] private Button selectRockyCardButton;
        [SerializeField] private Image larasCardBorder;
        [SerializeField] private Image mamatCardBorder;
        [SerializeField] private Image kuntiCardBorder;
        [SerializeField] private Image vincentCardBorder;
        [SerializeField] private Image rockyCardBorder;
        [SerializeField] private TMP_Text larasStatusBadge;
        [SerializeField] private TMP_Text mamatStatusBadge;
        [SerializeField] private TMP_Text kuntiStatusBadge;
        [SerializeField] private TMP_Text vincentStatusBadge;
        [SerializeField] private TMP_Text rockyStatusBadge;
        [SerializeField] private Button startPlayWithCharacterButton;
        [SerializeField] private Button characterSelectBackButton;

        [Header("Mabar Panel Elements")]
        [SerializeField] private Button hostButton;
        [SerializeField] private Button joinButton;
        [SerializeField] private TMP_InputField roomCodeInput;
        [SerializeField] private Button soloPracticeButton;
        [SerializeField] private Button mabarBackButton;
        [SerializeField] private TMP_Text mabarStatusText;
        [SerializeField] private TMP_Text mabarCharacterText;
        [SerializeField] private Button mabarChangeCharacterButton;

        [Header("Cara Bermain Panel")]
        [SerializeField] private Button caraBermainBackButton;

        [Header("Credits Panel")]
        [SerializeField] private Button creditsBackButton;
        [SerializeField] private TMP_Text creditsText;

        [Header("Quit Confirm Dialog")]
        [SerializeField] private Button confirmQuitButton;
        [SerializeField] private Button cancelQuitButton;

        [Header("Version Display")]
        [SerializeField] private TMP_Text versionText;

        private readonly Stack<MenuPanel> panelHistory = new Stack<MenuPanel>();
        private MenuPanel currentPanel;
        private GameObject playOnlineNotifObj;
        private TMP_Text playOnlineNotifText;
        private Coroutine playOnlineNotifCoroutine;

        private void Awake()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (Instance == null)
            {
                Instance = this;
            }

            if (multiplayerLauncherComponent != null)
            {
                multiplayerLauncher = multiplayerLauncherComponent as IMultiplayerLauncher;
            }

            if (multiplayerLauncher == null)
            {
                multiplayerLauncher = GetComponent<IMultiplayerLauncher>()
                    ?? GetComponent<Pucaci.Network.PucaciMultiplayerLauncher>()
                    ?? gameObject.AddComponent<Pucaci.Network.PucaciMultiplayerLauncher>();
            }
        }

        private void Start()
        {
            // Tampilkan versi aplikasi
            if (versionText != null)
            {
                versionText.text = $"v{Application.version}";
            }

            // Bind Main Menu Buttons (Full Dedicated Server: hanya PLAY ONLINE, tanpa MULTIPLAYER Host-Client)
            if (playButton != null)
            {
                var btnTxt = playButton.GetComponentInChildren<TMP_Text>();
                if (btnTxt != null) btnTxt.text = "PLAY ONLINE";
                playButton.onClick.AddListener(OnPlayOnlineClicked);
            }
            if (mabarButton != null) mabarButton.gameObject.SetActive(false);
            if (caraBermainButton != null) caraBermainButton.onClick.AddListener(() => OpenPanel(caraBermainPanel));
            if (settingsButton != null) settingsButton.onClick.AddListener(() => OpenPanel(settingsPanel));
            if (creditsButton != null) creditsButton.onClick.AddListener(() => OpenPanel(creditsPanel));
            if (quitButton != null) quitButton.onClick.AddListener(() => OpenPanel(quitConfirmDialog));

            // Bind Character Select Panel
            if (selectLarasCardButton != null) selectLarasCardButton.onClick.AddListener(() => OnCharacterSelected(CharacterType.Laras));
            if (selectMamatCardButton != null) selectMamatCardButton.onClick.AddListener(() => OnCharacterSelected(CharacterType.PakMamat));
            if (selectKuntiCardButton != null) selectKuntiCardButton.onClick.AddListener(() => OnCharacterSelected(CharacterType.Kuntilanak));
            if (selectVincentCardButton != null) selectVincentCardButton.onClick.AddListener(() => OnCharacterSelected(CharacterType.PakVincent));
            if (selectRockyCardButton != null) selectRockyCardButton.onClick.AddListener(() => OnCharacterSelected(CharacterType.Rocky));
            if (startPlayWithCharacterButton != null) startPlayWithCharacterButton.onClick.AddListener(() => OpenPanel(mabarPanel));
            if (characterSelectBackButton != null) characterSelectBackButton.onClick.AddListener(ReturnToPreviousPanel);

            // Bind Play Online Room Panel (Full Dedicated Server: Public Party & Private Party)
            if (hostButton != null)
            {
                SetupPlayOnlinePartyLayout();
                var hTmp = hostButton.GetComponentInChildren<TMP_Text>(true);
                if (hTmp != null) hTmp.text = "BUAT PRIVATE PARTY";
                var hLeg = hostButton.GetComponentInChildren<Text>(true);
                if (hLeg != null) hLeg.text = "BUAT PRIVATE PARTY";
                hostButton.onClick.AddListener(OnHostClicked);
            }
            if (joinButton != null)
            {
                var jTmp = joinButton.GetComponentInChildren<TMP_Text>(true);
                if (jTmp != null) jTmp.text = "GABUNG";
                var jLeg = joinButton.GetComponentInChildren<Text>(true);
                if (jLeg != null) jLeg.text = "GABUNG";
                joinButton.onClick.AddListener(OnJoinClicked);
            }
            if (roomCodeInput != null && roomCodeInput.placeholder is TMP_Text ph)
            {
                ph.text = "Masukkan Kode Private Party...";
            }
            if (soloPracticeButton != null) soloPracticeButton.gameObject.SetActive(false);
            if (mabarBackButton != null) mabarBackButton.onClick.AddListener(ReturnToPreviousPanel);
            if (mabarChangeCharacterButton != null) mabarChangeCharacterButton.gameObject.SetActive(false);

            PartyLobbyUI.EnsureInstance();

            // Jika baru selesai match dan kembali ke MainMenu dalam kondisi masih terhubung ke Party, langsung buka Party Lobby
            if (Mirror.NetworkClient.isConnected || Mirror.NetworkServer.active)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                string code = (multiplayerLauncher is Pucaci.Network.PucaciMultiplayerLauncher pl && Mirror.NetworkServer.active)
                    ? pl.CurrentPartyCode
                    : "";
                PartyLobbyUI.EnsureInstance().ShowLobby(code);
            }

            // Bind Other Back Buttons
            if (caraBermainBackButton != null) caraBermainBackButton.onClick.AddListener(ReturnToPreviousPanel);
            if (creditsBackButton != null) creditsBackButton.onClick.AddListener(ReturnToPreviousPanel);

            // Bind Quit Dialog
            if (confirmQuitButton != null) confirmQuitButton.onClick.AddListener(ExecuteQuit);
            if (cancelQuitButton != null) cancelQuitButton.onClick.AddListener(ReturnToPreviousPanel);

            UpdateCharacterSelectUI();

            // Setup Play Online Status Display
            if (mabarStatusText != null)
            {
                if (multiplayerLauncher is Pucaci.Network.PucaciMultiplayerLauncher pucaciLauncher)
                {
                    pucaciLauncher.OnStatusChanged += (msg) =>
                    {
                        if (mabarStatusText != null) mabarStatusText.text = msg;
                    };
                }
                if (Pucaci.Network.PucaciNetworkManager.singleton != null)
                {
                    Pucaci.Network.PucaciNetworkManager.singleton.OnStatusMessageChanged += (msg) =>
                    {
                        if (mabarStatusText != null) mabarStatusText.text = msg;
                    };
                }
                mabarStatusText.text = "<color=#FFB347><b>PILIH MODE PARTY</b></color>\n<size=13><color=#8899AA>Public Party terbuka untuk semua pemain • Private Party memakai Kode Party (4 pemain lengkap).</color></size>";
            }

            // Perbarui teks Cara Bermain (Help & Guide) agar sesuai mekanik terbaru
            RefreshCaraBermainText();

            // Sembunyikan semua panel sekunder dan tampilkan panel utama
            HideAllSecondaryPanels();
            OpenPanel(mainPanel, clearHistory: true);
        }

        private void Update()
        {
            HandleCancelInput();
        }

        private void HandleCancelInput()
        {
            bool cancelPressed = false;

            // Keyboard Escape
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                cancelPressed = true;
            }

            // Gamepad East/B Button
            if (Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame)
            {
                cancelPressed = true;
            }

            if (cancelPressed)
            {
                if (currentPanel == mainPanel)
                {
                    OpenPanel(quitConfirmDialog);
                }
                else
                {
                    ReturnToPreviousPanel();
                }
            }
        }

        public void OpenPanel(MenuPanel panelToOpen, bool clearHistory = false)
        {
            if (panelToOpen == null) return;

            if (clearHistory)
            {
                panelHistory.Clear();
            }
            else if (currentPanel != null && currentPanel != panelToOpen)
            {
                panelHistory.Push(currentPanel);
            }

            if (currentPanel != null && currentPanel != panelToOpen)
            {
                currentPanel.Hide();
            }

            currentPanel = panelToOpen;
            currentPanel.Show();
        }

        public void ReturnToPreviousPanel()
        {
            if (panelHistory.Count > 0)
            {
                MenuPanel previous = panelHistory.Pop();
                if (currentPanel != null)
                {
                    currentPanel.Hide();
                }
                currentPanel = previous;
                currentPanel.Show();
            }
            else
            {
                // Jika riwayat kosong, kembali ke menu utama
                if (currentPanel != mainPanel)
                {
                    if (currentPanel != null) currentPanel.Hide();
                    currentPanel = mainPanel;
                    currentPanel.Show();
                }
            }
        }

        private void HideAllSecondaryPanels()
        {
            if (characterSelectPanel != null) characterSelectPanel.Hide();
            if (mabarPanel != null) mabarPanel.Hide();
            if (caraBermainPanel != null) caraBermainPanel.Hide();
            if (settingsPanel != null) settingsPanel.Hide();
            if (creditsPanel != null) creditsPanel.Hide();
            if (quitConfirmDialog != null) quitConfirmDialog.Hide();
        }

        #region Character Selection Actions
        public void OpenCharacterSelectPanel()
        {
            UpdateCharacterSelectUI();
            OpenPanel(characterSelectPanel);
        }

        public void OnCharacterSelected(CharacterType type)
        {
            CharacterSelectionData.CurrentCharacter = type;
            UpdateCharacterSelectUI();
        }

        public void UpdateCharacterSelectUI()
        {
            CharacterType current = CharacterSelectionData.CurrentCharacter;
            bool isLaras = (current == CharacterType.Laras);
            bool isMamat = (current == CharacterType.PakMamat);
            bool isKunti = (current == CharacterType.Kuntilanak);
            bool isVincent = (current == CharacterType.PakVincent);
            bool isRocky = (current == CharacterType.Rocky);

            Color accentColor = new Color(255f / 255f, 179f / 255f, 71f / 255f, 1f); // #FFB347
            Color normalBorderColor = new Color(0.18f, 0.22f, 0.32f, 1f);
            Color normalTextColor = new Color(242f / 255f, 232f / 255f, 213f / 255f, 1f);

            if (larasCardBorder != null)
            {
                larasCardBorder.color = isLaras ? accentColor : normalBorderColor;
            }
            if (larasStatusBadge != null)
            {
                larasStatusBadge.text = isLaras ? "[V] TERPILIH" : "PILIH LARAS";
                larasStatusBadge.color = isLaras ? accentColor : normalTextColor;
            }

            if (mamatCardBorder != null)
            {
                mamatCardBorder.color = isMamat ? accentColor : normalBorderColor;
            }
            if (mamatStatusBadge != null)
            {
                mamatStatusBadge.text = isMamat ? "[V] TERPILIH" : "PILIH PAK MAMAT";
                mamatStatusBadge.color = isMamat ? accentColor : normalTextColor;
            }

            if (kuntiCardBorder != null)
            {
                kuntiCardBorder.color = isKunti ? accentColor : normalBorderColor;
            }
            if (kuntiStatusBadge != null)
            {
                kuntiStatusBadge.text = isKunti ? "[V] TERPILIH" : "PILIH KUNTILANAK";
                kuntiStatusBadge.color = isKunti ? accentColor : normalTextColor;
            }

            if (vincentCardBorder != null)
            {
                vincentCardBorder.color = isVincent ? accentColor : normalBorderColor;
            }
            if (vincentStatusBadge != null)
            {
                vincentStatusBadge.text = isVincent ? "[V] TERPILIH" : "PILIH PAK VINCENT";
                vincentStatusBadge.color = isVincent ? accentColor : normalTextColor;
            }

            if (rockyCardBorder != null)
            {
                rockyCardBorder.color = isRocky ? accentColor : normalBorderColor;
            }
            if (rockyStatusBadge != null)
            {
                rockyStatusBadge.text = isRocky ? "[V] TERPILIH" : "PILIH MAS ROCKY";
                rockyStatusBadge.color = isRocky ? accentColor : normalTextColor;
            }

            if (mabarCharacterText != null)
            {
                mabarCharacterText.text = "Karakter: <color=#00FFAA><b>Acak Otomatis</b></color> (Laras / Pak Mamat / Pak Vincent / Mas Rocky)\n<size=12><color=#FF8899>1 dari 4 pemain terpilih acak sebagai Hantu (Impostor)</color></size>";
            }
        }
        #endregion

        private void RefreshCaraBermainText()
        {
            if (caraBermainPanel == null) return;
            var texts = caraBermainPanel.GetComponentsInChildren<TMP_Text>(true);
            TMP_Text descTmp = null;
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].name == "DescText")
                {
                    descTmp = texts[i];
                    break;
                }
            }
            if (descTmp == null) return;

            descTmp.text =
                "<color=#FFB347><b>SURVIVOR (WARGA)</b></color>\n" +
                "• Hancurkan seluruh <b>sesajen</b> sebelum waktu habis.\n" +
                "• Tahan <b>[E]</b> di dekat sesajen & tekan <b>[Space]</b> di zona Skill Check.\n" +
                "• Ambil <b>Keris Pusaka [E]</b> (serang <b>[Klik Kiri]</b>), Senter <b>[F]</b>, & Item <b>[1-4]</b>.\n\n" +
                "<color=#FF6B5B><b>KUNTILANAK (IMPOSTOR)</b></color>\n" +
                "• Eliminasi semua Survivor sebelum sesajen habis.\n" +
                "• <b>[T / 5]</b> berubah wujud, <b>[F]</b> wujud gaib (tidak tembus rumah & jembatan).\n" +
                "• <b>[Klik Kiri / E]</b> cekik korban, <b>[Q]</b> sabotase lampu, <b>[E]</b> perbaiki sesajen.\n\n" +
                "<color=#8FB3FF><b>MODE MAIN & KONTROL</b></color>\n" +
                "• <b>PLAY ONLINE</b>: Full Dedicated Server — Public Room atau Private Room via Kode Party (menunggu 4 pemain lengkap).\n" +
                "• Tekan <b>[Enter]</b> untuk Text Chat • Tekan <b>[ESC]</b> untuk Pengaturan.";
        }

        private void OnPlayOnlineClicked()
        {
            if (mabarPanel != null)
            {
                OpenPanel(mabarPanel);
            }
            else if (multiplayerLauncher is Pucaci.Network.PucaciMultiplayerLauncher pl)
            {
                ShowPlayOnlineUnavailableNotice("Menghubungkan ke Dedicated Server...");
                pl.CreateDedicatedPrivateRoom();
            }
        }

        private void ShowPlayOnlineUnavailableNotice(string customMessage = "Play Online belum tersedia!")
        {
            if (playOnlineNotifObj == null)
            {
                Canvas parentCanvas = GetComponentInParent<Canvas>() ?? FindObjectOfType<Canvas>();
                if (parentCanvas == null) return;

                playOnlineNotifObj = new GameObject("PlayOnlineUnavailableNotif", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                playOnlineNotifObj.transform.SetParent(parentCanvas.transform, false);
                var rt = playOnlineNotifObj.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 0.82f);
                rt.anchorMax = new Vector2(0.5f, 0.82f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(440f, 56f);

                var bg = playOnlineNotifObj.GetComponent<Image>();
                bg.color = new Color(0.10f, 0.12f, 0.18f, 0.94f);

                var txtObj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TMP_Text));
                txtObj.transform.SetParent(playOnlineNotifObj.transform, false);
                var trt = txtObj.GetComponent<RectTransform>();
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.sizeDelta = Vector2.zero;

                playOnlineNotifText = txtObj.GetComponent<TMP_Text>();
                playOnlineNotifText.text = customMessage;
                playOnlineNotifText.fontSize = 22f;
                playOnlineNotifText.fontStyle = FontStyles.Bold;
                playOnlineNotifText.alignment = TextAlignmentOptions.Center;
                playOnlineNotifText.color = new Color(1f, 0.72f, 0.28f, 1f);
            }
            else if (playOnlineNotifText != null)
            {
                playOnlineNotifText.text = customMessage;
            }

            playOnlineNotifObj.SetActive(true);
            if (playOnlineNotifCoroutine != null) StopCoroutine(playOnlineNotifCoroutine);
            playOnlineNotifCoroutine = StartCoroutine(HidePlayOnlineNotifAfterDelay());
        }

        private System.Collections.IEnumerator HidePlayOnlineNotifAfterDelay()
        {
            yield return new WaitForSeconds(2.5f);
            if (playOnlineNotifObj != null) playOnlineNotifObj.SetActive(false);
            playOnlineNotifCoroutine = null;
        }

        #region Mabar Actions
        private void SetupPlayOnlinePartyLayout()
        {
            if (hostButton == null || hostButton.transform.parent == null) return;
            Transform container = hostButton.transform.parent;

            // Ubah header MABAR (MULTIPLAYER) menjadi PLAY ONLINE
            var headerTf = container.Find("Header");
            if (headerTf != null)
            {
                var headerTmp = headerTf.GetComponent<TMP_Text>();
                if (headerTmp != null) headerTmp.text = "PLAY ONLINE";
            }

            // Tambahkan pemisah label PUBLIC PARTY dan tombol Public Party
            if (container.Find("PublicPartyHeader") == null)
            {
                CreatePartySectionLabel(container, "PublicPartyHeader", "— PUBLIC PARTY (TERBUKA) —", new Color(0.29f, 0.87f, 0.50f, 1f), hostButton.transform.GetSiblingIndex());
            }

            if (container.Find("PublicRoomButton") == null)
            {
                GameObject btnObj = Instantiate(hostButton.gameObject, container);
                btnObj.name = "PublicRoomButton";
                btnObj.transform.SetSiblingIndex(hostButton.transform.GetSiblingIndex());

                var img = btnObj.GetComponent<Image>();
                if (img != null) img.color = new Color(0.12f, 0.45f, 0.36f, 1f);

                var tmp = btnObj.GetComponentInChildren<TMP_Text>(true);
                if (tmp != null) tmp.text = "GABUNG PUBLIC PARTY";

                var legacyTxt = btnObj.GetComponentInChildren<Text>(true);
                if (legacyTxt != null) legacyTxt.text = "GABUNG PUBLIC PARTY";

                var btn = btnObj.GetComponent<Button>();
                if (btn != null)
                {
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(OnPublicRoomClicked);
                }
            }

            // Tambahkan pemisah label PRIVATE PARTY tepat di atas tombol Buat Private Party
            if (container.Find("PrivatePartyHeader") == null)
            {
                CreatePartySectionLabel(container, "PrivatePartyHeader", "— PRIVATE PARTY (PAKAI KODE) —", new Color(0.98f, 0.80f, 0.08f, 1f), hostButton.transform.GetSiblingIndex());
            }
        }

        private void CreatePartySectionLabel(Transform parent, string objName, string text, Color color, int siblingIndex)
        {
            var labelObj = new GameObject(objName, typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObj.transform.SetParent(parent, false);
            labelObj.transform.SetSiblingIndex(siblingIndex);
            var rt = labelObj.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(460f, 22f);
            var tmp = labelObj.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = 13f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
        }

        private void OnPublicRoomClicked()
        {
            if (mabarStatusText != null) mabarStatusText.text = "Menghubungkan ke Public Party...";
            if (multiplayerLauncher is Pucaci.Network.PucaciMultiplayerLauncher pl)
            {
                pl.JoinDedicatedPublicRoom();
            }
            else if (mabarStatusText != null)
            {
                mabarStatusText.text = "Fitur online belum tersedia.";
            }
        }

        private void OnHostClicked()
        {
            if (mabarStatusText != null) mabarStatusText.text = "Membuat Private Room di Dedicated Server...";
            if (multiplayerLauncher is Pucaci.Network.PucaciMultiplayerLauncher pl)
            {
                pl.CreateDedicatedPrivateRoom();
            }
            else if (mabarStatusText != null)
            {
                mabarStatusText.text = "Fitur online belum tersedia.";
            }
        }

        private void OnJoinClicked()
        {
            string code = roomCodeInput != null ? roomCodeInput.text.Trim() : "";
            if (string.IsNullOrEmpty(code))
            {
                if (mabarStatusText != null) mabarStatusText.text = "<color=#FF6666>Masukkan Kode Party teman terlebih dahulu!</color>";
                return;
            }
            if (mabarStatusText != null) mabarStatusText.text = $"Menghubungkan ke Private Room {code.ToUpperInvariant()}...";
            if (multiplayerLauncher is Pucaci.Network.PucaciMultiplayerLauncher pl)
            {
                pl.JoinDedicatedPrivateRoom(code);
            }
            else if (mabarStatusText != null)
            {
                mabarStatusText.text = "Fitur online belum tersedia.";
            }
        }
        #endregion

        #region Quit Actions
        private void ExecuteQuit()
        {
            Debug.Log("[Pucaci.UI] Keluar dari permainan.");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        #endregion
    }
}
