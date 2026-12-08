using System;
using System.Collections;
using System.Collections.Generic;
using Mirror;
using Pucaci.Gameplay;
using Pucaci.Player;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Pucaci.Network
{
    [Serializable]
    public struct LobbySlotInfo
    {
        public int connectionId;
        public string playerName;
        public int characterIndex;
        public bool isReady;
        public bool isHost;
    }

    public struct LobbyStateMessage : NetworkMessage
    {
        public LobbySlotInfo[] slots;
        public int localConnectionId;
        public int targetPlayers;
        public string roomCode;
    }

    public struct RoomActionMessage : NetworkMessage
    {
        public bool isPublic;
        public bool isCreate;
        public string roomCode;
    }

    public struct RoomActionResultMessage : NetworkMessage
    {
        public bool success;
        public string roomCode;
        public string errorMessage;
    }

    public struct ClientLobbyActionMessage : NetworkMessage
    {
        public bool hasReady;
        public bool isReady;
        public bool hasCharacter;
        public int characterIndex;
    }

    public struct MatchCountdownMessage : NetworkMessage
    {
        public float remaining;
    }

    public struct MatchStartedMessage : NetworkMessage
    {
        public double matchStartNetworkTime;
    }

    public struct MatchEndedMessage : NetworkMessage
    {
        public bool survivorWon;
    }

    [Serializable]
    public struct KerisPickupEntry
    {
        public int id;
        public Vector3 position;
    }

    public struct KerisPickupsStateMessage : NetworkMessage
    {
        public KerisPickupEntry[] entries;
    }

    [Serializable]
    public struct JamuPickupEntry
    {
        public int id;
        public Vector3 position;
    }

    public struct JamuPickupsStateMessage : NetworkMessage
    {
        public JamuPickupEntry[] entries;
    }

    public struct JamuHealedMessage : NetworkMessage
    {
        public float amount;
    }

    public struct RoleSyncMessage : NetworkMessage
    {
        public uint playerNetId;
        public int roleInt;
        public int disguiseIndex;
    }

    public struct ChatNetworkMessage : NetworkMessage
    {
        public string senderName;
        public string text;
    }

    public struct GameplayLoadSyncMessage : NetworkMessage
    {
        public int readyCount;
        public int totalCount;
        public bool started;
    }

    /// <summary>
    /// Custom NetworkManager untuk Pucaci Horror Multiplayer:
    /// - Arsitektur Host-Client 100% gratis (Mirror + KCP UDP / LAN / VPN / Playit)
    /// - Menangani perpindahan scene MainMenu <-> Gameplay
    /// - Menangani spawn 4 player di titik awal (SpawnPoints side-by-side)
    /// - Mengacak peran: 1 Hantu Kuntilanak (Impostor) + 3 Survivor (Warga)
    /// - Menyamarkan Impostor sebagai salah satu dari 4 warga (Laras, Pak Mamat, Pak Vincent, Rocky)
    /// </summary>
    public class PucaciNetworkManager : NetworkManager
    {
        public static new PucaciNetworkManager singleton => NetworkManager.singleton as PucaciNetworkManager;

        [Header("Pucaci Match Configuration")]
        [Tooltip("Jumlah pemain target maksimal untuk mode multiplayer (Default: 4 pemain)")]
        [SerializeField] private int targetPlayerCount = 4;

        [Tooltip("Jumlah pemain minimal agar game bisa dimulai saat semua Ready (Harus lengkap 4 pemain)")]
        [SerializeField] private int minPlayersToStart = 4;

        [Tooltip("Durasi hitung mundur sebelum peran dibagikan setelah pemain lengkap (detik)")]
        [SerializeField] private float countdownDuration = 5.0f;

        [Header("Runtime State")]
        [SerializeField] private bool matchStarted = false;
        private Coroutine startCountdownCoroutine;
        private Coroutine lobbyCountdownCoroutine;

        public int TargetPlayerCount => targetPlayerCount;
        public int MinPlayersToStart => minPlayersToStart;
        public bool IsMatchStarted => matchStarted;
        public bool IsDedicatedServerMode => NetworkServer.active && !NetworkClient.active;
        public int LocalLobbyConnectionId { get; private set; } = -1;
        public string ActiveRoomCode { get; private set; } = string.Empty;
        public bool IsCurrentRoomPublic { get; private set; } = false;

        public event Action<int, int> OnPlayerCountChanged; // (current, target)
        public event Action<float> OnCountdownTick;         // remaining seconds
        public event Action OnMatchStartedEvent;
        public event Action<bool> OnMatchEndedEvent;        // true = survivorWon, false = impostorWon
        public event Action<string> OnStatusMessageChanged;
        public event Action<LobbySlotInfo[]> OnLobbyStateChanged;
        public event Action<string, string> OnChatMessageReceived;
        public event Action<int, int, bool> OnGameplayLoadSync;

        private readonly List<PlayerRoleManager> connectedPlayers = new List<PlayerRoleManager>();
        public IReadOnlyList<PlayerRoleManager> ConnectedPlayers => connectedPlayers;

        private readonly List<LobbySlotInfo> lobbySlots = new List<LobbySlotInfo>();
        public IReadOnlyList<LobbySlotInfo> LobbySlots => lobbySlots;

        public override void Awake()
        {
            sendRate = 30;
            snapshotSettings.bufferTimeMultiplier = 2.5;
            snapshotSettings.dynamicAdjustment = true;
            snapshotSettings.dynamicAdjustmentTolerance = 1.0f;
            base.Awake();
            dontDestroyOnLoad = true;
            runInBackground = true;
            maxConnections = 4;
            playerSpawnMethod = PlayerSpawnMethod.RoundRobin;
            autoCreatePlayer = false;
            offlineScene = "MainMenu";
            onlineScene = string.Empty;
        }

        public override void Start()
        {
            base.Start();

#if !UNITY_EDITOR
            bool hasDedicatedArg = HasCommandLineArg("-dedicated");
            string envPort = Environment.GetEnvironmentVariable("PORT");
            if (hasDedicatedArg || !string.IsNullOrEmpty(envPort) || Application.isBatchMode)
            {
                StartDedicatedServerFromEnvironment(envPort);
            }
#endif
        }

        private static bool HasCommandLineArg(string arg)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void StartDedicatedServerFromEnvironment(string envPort)
        {
            ushort listenPort = 7777;
            if (!string.IsNullOrEmpty(envPort) && ushort.TryParse(envPort, out ushort parsedPort))
            {
                listenPort = parsedPort;
            }

            if (HasCommandLineArg("-kcp"))
            {
                var kcp = GetComponent<kcp2k.KcpTransport>() ?? gameObject.AddComponent<kcp2k.KcpTransport>();
                kcp.Port = listenPort;
                transport = kcp;
                Transport.active = kcp;
            }
            else
            {
                var swt = GetComponent<Mirror.SimpleWeb.SimpleWebTransport>() ?? gameObject.AddComponent<Mirror.SimpleWeb.SimpleWebTransport>();
                swt.port = listenPort;
                swt.sslEnabled = false;
                swt.clientUseWss = false;
                swt.noDelay = true;
                swt.receiveTimeout = 45000;
                swt.sendTimeout = 10000;
                transport = swt;
                Transport.active = swt;
            }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 10; // Hemat CPU saat server idle (0 pemain)

            Debug.Log($"[PucaciNetworkManager] Memulai Dedicated Server di port {listenPort} via {transport.GetType().Name}...");
            StartServer();
        }

        public override void Update()
        {
            base.Update();
            ServerUpdateJamuPickups();

            if (NetworkClient.active && NetworkClient.isConnected && !NetworkClient.ready &&
                SceneManager.GetActiveScene().name == "Gameplay" && loadingSceneAsync == null)
            {
                NetworkClient.Ready();
            }

            // Host Debug/Testing Shortcut: Tekan F5 untuk paksa mulai pertandingan sekarang (bisa tes dengan 1 atau 2 player)
            if (NetworkServer.active && !matchStarted)
            {
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.f5Key.wasPressedThisFrame)
                {
                    Debug.Log("<color=#FFCC00>[HOST F5] Memulai permainan & mengacak peran secara manual!</color>");
                    ForceStartMatch();
                }
#else
                if (Input.GetKeyDown(KeyCode.F5))
                {
                    Debug.Log("<color=#FFCC00>[HOST F5] Memulai permainan & mengacak peran secara manual!</color>");
                    ForceStartMatch();
                }
#endif
            }
        }

        #region Server Callbacks
        public override void OnStartServer()
        {
            base.OnStartServer();
            lobbySlots.Clear();
            ActiveRoomCode = string.Empty;
            IsCurrentRoomPublic = false;
            NetworkServer.RegisterHandler<ClientLobbyActionMessage>(OnServerReceiveLobbyAction);
            NetworkServer.RegisterHandler<ChatNetworkMessage>(OnServerReceiveChatMessage);
            NetworkServer.RegisterHandler<RoomActionMessage>(OnServerReceiveRoomAction);
        }

        private static string GenerateRoomCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            System.Random rng = new System.Random(Guid.NewGuid().GetHashCode());
            char[] buf = new char[5];
            for (int i = 0; i < buf.Length; i++)
            {
                buf[i] = chars[rng.Next(chars.Length)];
            }
            return new string(buf);
        }

        private void AddConnectionToLobbySlots(NetworkConnectionToClient conn)
        {
            for (int i = 0; i < lobbySlots.Count; i++)
            {
                if (lobbySlots[i].connectionId == conn.connectionId) return;
            }

            bool hasLocalHostPlayer = NetworkClient.active;
            int[] initialVillagers = { 0, 1, 3, 4 };
            int preferredChar = (hasLocalHostPlayer && conn.connectionId == 0)
                ? (int)CharacterSelectionData.CurrentCharacter
                : initialVillagers[lobbySlots.Count % initialVillagers.Length];
            if (preferredChar == (int)CharacterType.Kuntilanak) preferredChar = 0;

            int defaultChar = FindFirstAvailableCharacter(preferredChar, conn.connectionId);

            lobbySlots.Add(new LobbySlotInfo
            {
                connectionId = conn.connectionId,
                playerName = (hasLocalHostPlayer && conn.connectionId == 0) ? "Pemain 1 (Host)" : $"Pemain {lobbySlots.Count + 1}",
                characterIndex = defaultChar,
                isReady = false,
                isHost = hasLocalHostPlayer && conn.connectionId == 0
            });
        }

        private void OnServerReceiveRoomAction(NetworkConnectionToClient conn, RoomActionMessage msg)
        {
            if (conn == null) return;

            if (msg.isPublic)
            {
                if (matchStarted || SceneManager.GetActiveScene().name != "MainMenu")
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = "Pertandingan di server sedang berlangsung! Coba lagi sebentar." });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }
                if (lobbySlots.Count > 0 && !IsCurrentRoomPublic)
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = "Server sedang menjalankan Private Room! Gabung lewat Kode Party atau tunggu selesai." });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }
                if (lobbySlots.Count >= targetPlayerCount)
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = $"Public Room penuh ({targetPlayerCount}/{targetPlayerCount})!" });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }

                IsCurrentRoomPublic = true;
                ActiveRoomCode = "PUBLIC";
                AddConnectionToLobbySlots(conn);
                conn.Send(new RoomActionResultMessage { success = true, roomCode = ActiveRoomCode, errorMessage = string.Empty });
                BroadcastLobbyState();
                Debug.Log($"<color=#00FFAA>[PucaciNetworkManager] Pemain gabung PUBLIC ROOM (connId={conn.connectionId}, total={lobbySlots.Count}/{targetPlayerCount})</color>");
                return;
            }

            if (msg.isCreate)
            {
                if (matchStarted || SceneManager.GetActiveScene().name != "MainMenu" || (!string.IsNullOrEmpty(ActiveRoomCode) && lobbySlots.Count > 0))
                {
                    conn.Send(new RoomActionResultMessage
                    {
                        success = false,
                        roomCode = string.Empty,
                        errorMessage = "Server sedang menjalankan room lain! Gabung ke Public/Private Room atau tunggu selesai."
                    });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }

                IsCurrentRoomPublic = false;
                ActiveRoomCode = GenerateRoomCode();
                AddConnectionToLobbySlots(conn);
                conn.Send(new RoomActionResultMessage { success = true, roomCode = ActiveRoomCode, errorMessage = string.Empty });
                BroadcastLobbyState();
                Debug.Log($"<color=#00FFAA>[PucaciNetworkManager] Private Room dibuat: {ActiveRoomCode} (connId={conn.connectionId})</color>");
            }
            else
            {
                string cleanCode = string.IsNullOrWhiteSpace(msg.roomCode) ? string.Empty : msg.roomCode.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(ActiveRoomCode) || lobbySlots.Count == 0 || IsCurrentRoomPublic)
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = "Belum ada Private Room aktif dengan kode tersebut." });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }
                if (cleanCode != ActiveRoomCode)
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = $"Kode Party '{cleanCode}' salah atau room tidak ditemukan!" });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }
                if (matchStarted || SceneManager.GetActiveScene().name != "MainMenu")
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = "Pertandingan di room ini sudah dimulai!" });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }
                if (lobbySlots.Count >= targetPlayerCount)
                {
                    conn.Send(new RoomActionResultMessage { success = false, roomCode = string.Empty, errorMessage = $"Private Room penuh ({targetPlayerCount}/{targetPlayerCount})!" });
                    StartCoroutine(DelayedDisconnectConnection(conn, 0.15f));
                    return;
                }

                AddConnectionToLobbySlots(conn);
                conn.Send(new RoomActionResultMessage { success = true, roomCode = ActiveRoomCode, errorMessage = string.Empty });
                BroadcastLobbyState();
                Debug.Log($"<color=#00DDFF>[PucaciNetworkManager] Pemain gabung Private Room {ActiveRoomCode} (connId={conn.connectionId}, total={lobbySlots.Count}/{targetPlayerCount})</color>");
            }
        }

        private IEnumerator DelayedDisconnectConnection(NetworkConnectionToClient conn, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            if (conn != null && conn.isReady)
            {
                conn.Disconnect();
            }
            else if (conn != null)
            {
                conn.Disconnect();
            }
        }

        private void OnServerReceiveChatMessage(NetworkConnectionToClient conn, ChatNetworkMessage msg)
        {
            if (string.IsNullOrWhiteSpace(msg.text)) return;
            string cleanText = msg.text.Trim();
            if (cleanText.Length > 140) cleanText = cleanText.Substring(0, 140);

            string sender = "Pemain";
            if (conn != null && conn.identity != null && conn.identity.TryGetComponent<PlayerRoleManager>(out var rm))
            {
                sender = CharacterSelectionData.GetCharacterName(rm.InitialHumanCharacter);
            }
            else if (conn != null)
            {
                for (int i = 0; i < lobbySlots.Count; i++)
                {
                    if (lobbySlots[i].connectionId == conn.connectionId && !string.IsNullOrWhiteSpace(lobbySlots[i].playerName))
                    {
                        sender = lobbySlots[i].playerName;
                        break;
                    }
                }
            }

            NetworkServer.SendToAll(new ChatNetworkMessage
            {
                senderName = sender,
                text = cleanText
            });
        }

        public void SendChatMessage(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            string cleanText = text.Trim();
            if (cleanText.Length > 140) cleanText = cleanText.Substring(0, 140);

            if (NetworkClient.active)
            {
                NetworkClient.Send(new ChatNetworkMessage { senderName = string.Empty, text = cleanText });
            }
            else
            {
                string localName = CharacterSelectionData.GetCharacterName(CharacterSelectionData.CurrentCharacter);
                OnChatMessageReceived?.Invoke(localName, cleanText);
            }
        }

        public override void OnServerConnect(NetworkConnectionToClient conn)
        {
            base.OnServerConnect(conn);

            if (IsDedicatedServerMode)
            {
                Application.targetFrameRate = 30;
                // Pada Dedicated Server, pemain dimasukkan ke lobbySlots setelah RoomActionMessage (Buat/Gabung Private Room)
                return;
            }

            if (SceneManager.GetActiveScene().name == "MainMenu")
            {
                if (lobbySlots.Count >= targetPlayerCount)
                {
                    conn.Disconnect();
                    return;
                }

                AddConnectionToLobbySlots(conn);
                BroadcastLobbyState();
            }
        }

        public override void OnServerReady(NetworkConnectionToClient conn)
        {
            base.OnServerReady(conn);
            string activeScene = SceneManager.GetActiveScene().name;
            if (activeScene == "MainMenu")
            {
                BroadcastLobbyState();
            }
            else if (activeScene == "Gameplay")
            {
                if (conn.identity == null)
                {
                    SpawnGameplayPlayerForConnection(conn);
                }

                if (matchStarted)
                {
                    BroadcastAllPlayerRolesToClient(conn);
                    if (activeKerisPickups.Count > 0)
                    {
                        conn.Send(new KerisPickupsStateMessage { entries = activeKerisPickups.ToArray() });
                    }
                    if (activeJamuPickups.Count > 0)
                    {
                        conn.Send(new JamuPickupsStateMessage { entries = activeJamuPickups.ToArray() });
                    }
                    double startNetTime = Pucaci.Gameplay.SesajenManager.Instance != null && Pucaci.Gameplay.SesajenManager.Instance.MatchStartClockTime >= 0d
                        ? Pucaci.Gameplay.SesajenManager.Instance.MatchStartClockTime
                        : NetworkTime.time;
                    conn.Send(new MatchStartedMessage { matchStartNetworkTime = startNetTime });
                }
            }
        }

        public override void OnServerAddPlayer(NetworkConnectionToClient conn)
        {
            if (SceneManager.GetActiveScene().name != "Gameplay")
            {
                return;
            }
            SpawnGameplayPlayerForConnection(conn);
        }

        private void SpawnGameplayPlayerForConnection(NetworkConnectionToClient conn)
        {
            if (conn == null || conn.identity != null) return;

            Transform startPos = GetStartPosition();
            GameObject player = startPos != null
                ? Instantiate(playerPrefab, startPos.position, startPos.rotation)
                : Instantiate(playerPrefab, Vector3.zero, Quaternion.identity);

            player.name = $"{playerPrefab.name} [ConnId={conn.connectionId}]";
            NetworkServer.AddPlayerForConnection(conn, player);

            int chosenChar = 0;
            for (int i = 0; i < lobbySlots.Count; i++)
            {
                if (lobbySlots[i].connectionId == conn.connectionId)
                {
                    chosenChar = lobbySlots[i].characterIndex;
                    break;
                }
            }

            if (player.TryGetComponent<PlayerRoleManager>(out var roleManager))
            {
                PlayerRole assignedRole = PlayerRole.Survivor;
                if (matchStarted)
                {
                    bool hasImpostor = false;
                    var existing = FindObjectsOfType<PlayerRoleManager>();
                    for (int i = 0; i < existing.Length; i++)
                    {
                        if (existing[i] != null && existing[i] != roleManager && existing[i].IsImpostor)
                        {
                            hasImpostor = true;
                            break;
                        }
                    }
                    if (!hasImpostor) assignedRole = PlayerRole.Impostor;
                }

                roleManager.SetRole(assignedRole, chosenChar);
                RegisterPlayerRole(roleManager);
            }
        }

        public override void OnServerDisconnect(NetworkConnectionToClient conn)
        {
            if (conn.identity != null && conn.identity.TryGetComponent<PlayerRoleManager>(out var roleManager))
            {
                UnregisterPlayerRole(roleManager);
            }

            for (int i = lobbySlots.Count - 1; i >= 0; i--)
            {
                if (lobbySlots[i].connectionId == conn.connectionId)
                {
                    lobbySlots.RemoveAt(i);
                }
            }

            if (lobbyCountdownCoroutine != null && !IsLobbyAllReady())
            {
                StopCoroutine(lobbyCountdownCoroutine);
                lobbyCountdownCoroutine = null;
            }

            base.OnServerDisconnect(conn);
            BroadcastLobbyState();

            Debug.Log($"<color=#FFAA00>[PucaciNetworkManager] Player terputus: connId={conn.connectionId}. Sisa pemain: {lobbySlots.Count}</color>");
            OnStatusMessageChanged?.Invoke($"Seorang pemain terputus ({lobbySlots.Count}/{targetPlayerCount})");

            if (IsDedicatedServerMode && NetworkServer.connections.Count == 0)
            {
                Application.targetFrameRate = 10;
                matchStarted = false;
                ActiveRoomCode = string.Empty;
                IsCurrentRoomPublic = false;
                ClearAllKerisPickups();
                ClearAllJamuPickups();
                if (SceneManager.GetActiveScene().name != "MainMenu")
                {
                    ServerChangeScene("MainMenu");
                }
            }
        }

        public override void OnServerSceneChanged(string sceneName)
        {
            base.OnServerSceneChanged(sceneName);

            if (sceneName == "Gameplay")
            {
                matchStarted = false;
                connectedPlayers.Clear();
                foreach (var conn in NetworkServer.connections.Values)
                {
                    if (conn != null && conn.isReady)
                    {
                        SpawnGameplayPlayerForConnection(conn);
                    }
                }
                StartCoroutine(StartMatchFromLobbyRoutine());
            }
            else if (sceneName == "MainMenu")
            {
                if (IsDedicatedServerMode)
                {
                    Resources.UnloadUnusedAssets();
                    GC.Collect();
                }
                matchStarted = false;
                connectedPlayers.Clear();
                ClearAllKerisPickups();
                ClearAllJamuPickups();
                if (returnToLobbyCoroutine != null)
                {
                    StopCoroutine(returnToLobbyCoroutine);
                    returnToLobbyCoroutine = null;
                }
                if (lobbyCountdownCoroutine != null)
                {
                    StopCoroutine(lobbyCountdownCoroutine);
                    lobbyCountdownCoroutine = null;
                }

                if (NetworkServer.connections.Count == 0)
                {
                    lobbySlots.Clear();
                }
                else
                {
                    for (int i = 0; i < lobbySlots.Count; i++)
                    {
                        var slot = lobbySlots[i];
                        slot.isReady = false;
                        lobbySlots[i] = slot;
                    }
                    BroadcastLobbyState();
                }
            }
        }

        private Coroutine returnToLobbyCoroutine;

        public void NotifyMatchEnded(bool survivorWon)
        {
            if (NetworkServer.active)
            {
                NetworkServer.SendToAll(new MatchEndedMessage { survivorWon = survivorWon });
                if (returnToLobbyCoroutine == null)
                {
                    returnToLobbyCoroutine = StartCoroutine(ReturnToLobbyAfterMatchRoutine(5.0f));
                }
            }
            else
            {
                OnMatchEndedEvent?.Invoke(survivorWon);
            }
        }

        private IEnumerator ReturnToLobbyAfterMatchRoutine(float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            returnToLobbyCoroutine = null;

            for (int i = 0; i < lobbySlots.Count; i++)
            {
                var slot = lobbySlots[i];
                slot.isReady = false;
                lobbySlots[i] = slot;
            }

            if (NetworkServer.active)
            {
                ServerChangeScene("MainMenu");
            }
        }

        private IEnumerator StartMatchFromLobbyRoutine()
        {
            int expectedPlayers = GetExpectedGameplayPlayerCount();
            float waited = 0f;
            float nextBroadcastTime = 0f;
            bool allEntered = false;

            while (waited < 60.0f)
            {
                int readyCount = 0;
                int totalConns = NetworkServer.connections.Count;
                bool allConnectionsReady = totalConns >= expectedPlayers;

                foreach (var conn in NetworkServer.connections.Values)
                {
                    if (conn == null || !conn.isReady)
                    {
                        allConnectionsReady = false;
                        continue;
                    }
                    if (conn.identity == null)
                    {
                        SpawnGameplayPlayerForConnection(conn);
                    }
                    if (conn.identity != null)
                    {
                        readyCount++;
                    }
                    else
                    {
                        allConnectionsReady = false;
                    }
                }

                var spawned = FindObjectsOfType<PlayerRoleManager>();
                if (allConnectionsReady && spawned != null && spawned.Length >= expectedPlayers && readyCount >= totalConns)
                {
                    allEntered = true;
                    break;
                }

                if (waited >= nextBroadcastTime)
                {
                    nextBroadcastTime = waited + 0.4f;
                    NetworkServer.SendToAll(new GameplayLoadSyncMessage
                    {
                        readyCount = readyCount,
                        totalCount = Mathf.Max(expectedPlayers, totalConns),
                        started = false
                    });
                }

                yield return new WaitForSeconds(0.1f);
                waited += 0.1f;
            }

            if (!allEntered)
            {
                Debug.LogWarning("[PucaciNetworkManager] Timeout menunggu semua pemain masuk Gameplay. Membatalkan match dan kembali ke Lobby.");
                NetworkServer.SendToAll(new GameplayLoadSyncMessage { readyCount = 0, totalCount = expectedPlayers, started = true });
                matchStarted = false;
                ServerChangeScene("MainMenu");
                yield break;
            }

            NetworkServer.SendToAll(new GameplayLoadSyncMessage
            {
                readyCount = expectedPlayers,
                totalCount = expectedPlayers,
                started = true
            });

            yield return new WaitForSeconds(0.3f);
            StartMatchWithRoles();
        }
        #endregion

        #region Lobby Sync Helpers
        private bool IsCharacterTakenByOther(int characterIndex, int excludeConnectionId)
        {
            for (int i = 0; i < lobbySlots.Count; i++)
            {
                if (lobbySlots[i].connectionId != excludeConnectionId && lobbySlots[i].characterIndex == characterIndex)
                {
                    return true;
                }
            }
            return false;
        }

        private int FindFirstAvailableCharacter(int preferredIndex, int excludeConnectionId)
        {
            int[] villagers = { 0, 1, 3, 4 };
            if (preferredIndex != (int)CharacterType.Kuntilanak && !IsCharacterTakenByOther(preferredIndex, excludeConnectionId))
            {
                return preferredIndex;
            }
            for (int i = 0; i < villagers.Length; i++)
            {
                if (!IsCharacterTakenByOther(villagers[i], excludeConnectionId))
                {
                    return villagers[i];
                }
            }
            return preferredIndex;
        }

        private void OnServerReceiveLobbyAction(NetworkConnectionToClient conn, ClientLobbyActionMessage msg)
        {
            for (int i = 0; i < lobbySlots.Count; i++)
            {
                if (lobbySlots[i].connectionId == conn.connectionId)
                {
                    var slot = lobbySlots[i];
                    if (msg.hasReady) slot.isReady = msg.isReady;
                    if (msg.hasCharacter)
                    {
                        int requested = msg.characterIndex;
                        if (requested != (int)CharacterType.Kuntilanak && !IsCharacterTakenByOther(requested, conn.connectionId))
                        {
                            slot.characterIndex = requested;
                        }
                    }
                    lobbySlots[i] = slot;
                    break;
                }
            }

            BroadcastLobbyState();
            EvaluateLobbyStart();
        }

        private void BroadcastLobbyState()
        {
            if (!NetworkServer.active) return;

            var snapshot = lobbySlots.ToArray();
            OnLobbyStateChanged?.Invoke(snapshot);

            foreach (var conn in NetworkServer.connections.Values)
            {
                if (conn != null && conn.isReady)
                {
                    conn.Send(new LobbyStateMessage
                    {
                        slots = snapshot,
                        localConnectionId = conn.connectionId,
                        targetPlayers = targetPlayerCount,
                        roomCode = ActiveRoomCode
                    });
                }
            }
        }

        private bool IsLobbyAllReady()
        {
            if (lobbySlots.Count < minPlayersToStart) return false;
            for (int i = 0; i < lobbySlots.Count; i++)
            {
                if (!lobbySlots[i].isReady) return false;
            }
            return true;
        }

        private int GetExpectedGameplayPlayerCount()
        {
            return lobbySlots.Count > 0
                ? Mathf.Max(minPlayersToStart, lobbySlots.Count)
                : minPlayersToStart;
        }

        private void EvaluateLobbyStart()
        {
            if (!NetworkServer.active || SceneManager.GetActiveScene().name != "MainMenu") return;

            if (IsLobbyAllReady())
            {
                if (lobbyCountdownCoroutine == null)
                {
                    lobbyCountdownCoroutine = StartCoroutine(LobbyCountdownToGameplayRoutine());
                }
            }
            else if (lobbyCountdownCoroutine != null)
            {
                StopCoroutine(lobbyCountdownCoroutine);
                lobbyCountdownCoroutine = null;
            }
        }

        private IEnumerator LobbyCountdownToGameplayRoutine()
        {
            float timer = 3.0f;
            while (timer > 0f)
            {
                if (!IsLobbyAllReady())
                {
                    lobbyCountdownCoroutine = null;
                    yield break;
                }

                OnCountdownTick?.Invoke(timer);
                NetworkServer.SendToAll(new MatchCountdownMessage { remaining = timer });
                yield return new WaitForSeconds(1.0f);
                timer -= 1.0f;
            }

            lobbyCountdownCoroutine = null;
            if (IsLobbyAllReady())
            {
                ServerChangeScene("Gameplay");
            }
        }

        public void SendClientReady(bool ready)
        {
            if (NetworkClient.active)
            {
                NetworkClient.Send(new ClientLobbyActionMessage { hasReady = true, isReady = ready });
            }
        }

        public void SendClientCharacter(int charIndex)
        {
            if (NetworkClient.active)
            {
                NetworkClient.Send(new ClientLobbyActionMessage { hasCharacter = true, characterIndex = charIndex });
            }
        }
        #endregion

        #region Client Callbacks
        public override void OnStartClient()
        {
            base.OnStartClient();
            NetworkClient.RegisterHandler<LobbyStateMessage>(msg =>
            {
                LocalLobbyConnectionId = msg.localConnectionId;
                if (!string.IsNullOrEmpty(msg.roomCode)) ActiveRoomCode = msg.roomCode;
                lobbySlots.Clear();
                if (msg.slots != null) lobbySlots.AddRange(msg.slots);
                OnLobbyStateChanged?.Invoke(msg.slots);
            });
            NetworkClient.RegisterHandler<RoomActionResultMessage>(msg =>
            {
                if (msg.success)
                {
                    ActiveRoomCode = msg.roomCode;
                    if (PucaciMultiplayerLauncher.Instance != null)
                    {
                        PucaciMultiplayerLauncher.Instance.SetActivePartyCode(msg.roomCode);
                    }
                    Pucaci.UI.PartyLobbyUI.EnsureInstance().ShowLobby(msg.roomCode);
                }
                else
                {
                    OnStatusMessageChanged?.Invoke($"<color=#FF6666>{msg.errorMessage}</color>");
                    StopClient();
                }
            });
            NetworkClient.RegisterHandler<MatchCountdownMessage>(msg => OnCountdownTick?.Invoke(msg.remaining));
            NetworkClient.RegisterHandler<GameplayLoadSyncMessage>(msg => OnGameplayLoadSync?.Invoke(msg.readyCount, msg.totalCount, msg.started));
            NetworkClient.RegisterHandler<ChatNetworkMessage>(msg => OnChatMessageReceived?.Invoke(msg.senderName, msg.text));
            NetworkClient.RegisterHandler<MatchStartedMessage>(msg =>
            {
                matchStarted = true;
                OnGameplayLoadSync?.Invoke(targetPlayerCount, targetPlayerCount, true);
                if (Pucaci.Gameplay.SesajenManager.Instance != null)
                {
                    Pucaci.Gameplay.SesajenManager.Instance.SyncMatchStartFromNetwork(msg.matchStartNetworkTime);
                }
                OnMatchStartedEvent?.Invoke();
                var allSetups = FindObjectsOfType<PlayerNetworkSetup>();
                foreach (var setup in allSetups)
                {
                    if (setup != null) setup.HideNameTag();
                }
            });
            NetworkClient.RegisterHandler<MatchEndedMessage>(msg =>
            {
                OnMatchEndedEvent?.Invoke(msg.survivorWon);
            });
            NetworkClient.RegisterHandler<KerisPickupsStateMessage>(msg =>
            {
                SyncLocalKerisVisuals(msg.entries);
            });
            NetworkClient.RegisterHandler<JamuPickupsStateMessage>(msg =>
            {
                SyncLocalJamuVisuals(msg.entries);
            });
            NetworkClient.RegisterHandler<JamuHealedMessage>(msg =>
            {
                OnLocalPlayerJamuHealed(msg.amount);
            });
            NetworkClient.RegisterHandler<RoleSyncMessage>(msg =>
            {
                if (NetworkServer.active) return;
                if (NetworkClient.spawned.TryGetValue(msg.playerNetId, out var ni) && ni != null &&
                    ni.TryGetComponent<PlayerRoleManager>(out var rm))
                {
                    rm.ApplyRoleFromNetwork((PlayerRole)msg.roleInt, msg.disguiseIndex);
                }
            });
        }

        public override void OnClientSceneChanged()
        {
            base.OnClientSceneChanged();
            if (NetworkClient.isConnected && !NetworkClient.ready)
            {
                NetworkClient.Ready();
            }
        }

        public override void OnClientConnect()
        {
            base.OnClientConnect();
            if (!NetworkClient.ready)
            {
                NetworkClient.Ready();
            }
            int savedChar = (int)CharacterSelectionData.CurrentCharacter;
            if (savedChar == (int)CharacterType.Kuntilanak) savedChar = 0;

            if (PucaciMultiplayerLauncher.Instance != null &&
                PucaciMultiplayerLauncher.Instance.TryConsumePendingRoomAction(out bool isPublicRoom, out bool isCreateRoom, out string pendingRoomCode))
            {
                NetworkClient.Send(new RoomActionMessage
                {
                    isPublic = isPublicRoom,
                    isCreate = isCreateRoom,
                    roomCode = pendingRoomCode
                });
            }

            SendClientCharacter(savedChar);

            Debug.Log("<color=#00FF99>[PucaciNetworkManager] Terhubung ke server!</color>");
            OnStatusMessageChanged?.Invoke("Terhubung ke Party Lobby!");
        }

        public override void OnClientDisconnect()
        {
            base.OnClientDisconnect();
            Debug.LogWarning("[PucaciNetworkManager] Terputus dari server.");
            OnStatusMessageChanged?.Invoke("Koneksi ke server terputus.");
            matchStarted = false;
            connectedPlayers.Clear();
            if (SceneManager.GetActiveScene().name == "Gameplay")
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                SceneManager.LoadScene("MainMenu");
            }
        }

        public override void OnClientError(TransportError error, string reason)
        {
            base.OnClientError(error, reason);
            Debug.LogError($"[PucaciNetworkManager] Client Transport Error: {error} - {reason}");
            OnStatusMessageChanged?.Invoke($"Error koneksi ({error}): {reason}");
        }
        #endregion

        #region Player & Match Management
        public void RegisterPlayerRole(PlayerRoleManager roleManager)
        {
            if (roleManager == null) return;
            if (!connectedPlayers.Contains(roleManager))
            {
                connectedPlayers.Add(roleManager);
            }

            int expectedPlayers = GetExpectedGameplayPlayerCount();
            OnPlayerCountChanged?.Invoke(connectedPlayers.Count, expectedPlayers);

            // Cek jika jumlah pemain yang hadir sudah memenuhi minimal/expected
            if (NetworkServer.active && !matchStarted)
            {
                if (connectedPlayers.Count >= expectedPlayers)
                {
                    if (startCountdownCoroutine != null) StopCoroutine(startCountdownCoroutine);
                    startCountdownCoroutine = StartCoroutine(CountdownAndStartMatch());
                }
                else
                {
                    OnStatusMessageChanged?.Invoke($"Menunggu pemain bergabung ({connectedPlayers.Count}/{expectedPlayers})...");
                }
            }
        }

        public void UnregisterPlayerRole(PlayerRoleManager roleManager)
        {
            if (connectedPlayers.Contains(roleManager))
            {
                connectedPlayers.Remove(roleManager);
            }

            int expectedPlayers = GetExpectedGameplayPlayerCount();
            OnPlayerCountChanged?.Invoke(connectedPlayers.Count, expectedPlayers);

            if (NetworkServer.active && !matchStarted && connectedPlayers.Count < expectedPlayers)
            {
                if (startCountdownCoroutine != null)
                {
                    StopCoroutine(startCountdownCoroutine);
                    startCountdownCoroutine = null;
                    OnStatusMessageChanged?.Invoke($"Menunggu pemain bergabung ({connectedPlayers.Count}/{expectedPlayers})...");
                }
            }
        }

        private IEnumerator DelayedPlayerDiscovery()
        {
            yield return new WaitForSeconds(0.6f);
            var found = FindObjectsOfType<PlayerRoleManager>();
            foreach (var p in found)
            {
                if (!connectedPlayers.Contains(p))
                {
                    connectedPlayers.Add(p);
                }
            }
            int expectedPlayers = GetExpectedGameplayPlayerCount();
            OnPlayerCountChanged?.Invoke(connectedPlayers.Count, expectedPlayers);

            if (NetworkServer.active && !matchStarted && connectedPlayers.Count >= expectedPlayers)
            {
                if (startCountdownCoroutine != null) StopCoroutine(startCountdownCoroutine);
                startCountdownCoroutine = StartCoroutine(CountdownAndStartMatch());
            }
        }

        private IEnumerator CountdownAndStartMatch()
        {
            float timer = countdownDuration;
            while (timer > 0f)
            {
                OnCountdownTick?.Invoke(timer);
                if (NetworkServer.active)
                {
                    NetworkServer.SendToAll(new MatchCountdownMessage { remaining = timer });
                }
                yield return new WaitForSeconds(1.0f);
                timer -= 1.0f;
            }

            StartMatchWithRoles();
        }

        public void ForceStartMatch()
        {
            if (!NetworkServer.active || matchStarted) return;
            if (startCountdownCoroutine != null) return;
            startCountdownCoroutine = StartCoroutine(CountdownAndStartMatch());
        }

        private void StartMatchWithRoles()
        {
            if (matchStarted) return;
            matchStarted = true;

            // Refresh list pemain aktif
            connectedPlayers.Clear();
            var players = FindObjectsOfType<PlayerRoleManager>();
            foreach (var p in players)
            {
                connectedPlayers.Add(p);
            }

            if (connectedPlayers.Count == 0)
            {
                Debug.LogWarning("[PucaciNetworkManager] Tidak ada pemain yang ditemukan untuk pembagian peran!");
                matchStarted = false;
                return;
            }

            Debug.Log($"<color=#00FFAA><b>[PucaciNetworkManager] MEMULAI PERMAINAN! Jumlah Pemain: {connectedPlayers.Count}</b></color>");

            // Pool 4 model manusia: 0 = Laras, 1 = Pak Mamat, 3 = Pak Vincent, 4 = Rocky
            List<int> disguisePool = new List<int> { 0, 1, 3, 4 };

            // Acak urutan model manusia
            for (int i = 0; i < disguisePool.Count; i++)
            {
                int r = UnityEngine.Random.Range(i, disguisePool.Count);
                int tmp = disguisePool[i];
                disguisePool[i] = disguisePool[r];
                disguisePool[r] = tmp;
            }

            // Pilih 1 pemain secara acak sebagai Hantu (Impostor)
            int impostorIndex = UnityEngine.Random.Range(0, connectedPlayers.Count);
            HashSet<int> usedCharacters = new HashSet<int>();

            for (int i = 0; i < connectedPlayers.Count; i++)
            {
                var p = connectedPlayers[i];
                if (p == null) continue;

                // Pakai karakter pilihan player yang sedang bermain (dari Lobby / CharacterSelectionData), pastikan unik antar pemain
                int chosenChar = (int)p.HumanDisguise;
                if (chosenChar == (int)CharacterType.Kuntilanak || usedCharacters.Contains(chosenChar))
                {
                    chosenChar = -1;
                    for (int k = 0; k < disguisePool.Count; k++)
                    {
                        if (!usedCharacters.Contains(disguisePool[k]))
                        {
                            chosenChar = disguisePool[k];
                            break;
                        }
                    }
                    if (chosenChar < 0) chosenChar = disguisePool[i % disguisePool.Count];
                }
                usedCharacters.Add(chosenChar);

                if (i == impostorIndex)
                {
                    // HANTU / KUNTILANAK (IMPOSTOR)
                    p.SetRole(PlayerRole.Impostor, chosenChar);
                    Debug.Log($"<color=#FF0044><b>[ROLE] {p.name} (netId {p.netId}) TERPILIH SEBAGAI HANTU KUNTILANAK! Menyamar sebagai: {(CharacterType)chosenChar}</b></color>");
                }
                else
                {
                    // SURVIVOR (WARGA)
                    p.SetRole(PlayerRole.Survivor, chosenChar);
                    Debug.Log($"<color=#00DDFF>[ROLE] {p.name} (netId {p.netId}) adalah SURVIVOR (Wujud: {(CharacterType)chosenChar})</color>");
                }
            }

            if (SesajenManager.Instance != null)
            {
                SesajenManager.Instance.NotifyRolesAssigned();
            }

            // Sembunyikan name tag semua pemain saat game sudah dimulai
            var allPlayersSetup = FindObjectsOfType<PlayerNetworkSetup>();
            foreach (var setup in allPlayersSetup)
            {
                if (setup != null) setup.HideNameTag();
            }

            OnMatchStartedEvent?.Invoke();
            if (NetworkServer.active)
            {
                double startNetTime = SesajenManager.Instance != null && SesajenManager.Instance.MatchStartClockTime >= 0d
                    ? SesajenManager.Instance.MatchStartClockTime
                    : NetworkTime.time;
                NetworkServer.SendToAll(new MatchStartedMessage { matchStartNetworkTime = startNetTime });
                BroadcastAllPlayerRoles();
                StartCoroutine(DelayedRoleResyncRoutine());
                SpawnInitialKerisPickupsOnMap();
                SpawnInitialJamuPickupsOnMap();
            }
        }

        private void BroadcastAllPlayerRoles()
        {
            if (!NetworkServer.active) return;
            foreach (var p in connectedPlayers)
            {
                if (p == null || p.netIdentity == null) continue;
                NetworkServer.SendToAll(new RoleSyncMessage
                {
                    playerNetId = p.netId,
                    roleInt = (int)p.CurrentRole,
                    disguiseIndex = p.InitialDisguiseIndex
                });
            }
        }

        private void BroadcastAllPlayerRolesToClient(NetworkConnectionToClient conn)
        {
            if (!NetworkServer.active || conn == null || !conn.isReady) return;
            foreach (var p in connectedPlayers)
            {
                if (p == null || p.netIdentity == null) continue;
                conn.Send(new RoleSyncMessage
                {
                    playerNetId = p.netId,
                    roleInt = (int)p.CurrentRole,
                    disguiseIndex = p.InitialDisguiseIndex
                });
            }
        }

        private IEnumerator DelayedRoleResyncRoutine()
        {
            yield return new WaitForSeconds(1.0f);
            if (NetworkServer.active && matchStarted)
            {
                BroadcastAllPlayerRoles();
            }
            yield return new WaitForSeconds(2.0f);
            if (NetworkServer.active && matchStarted)
            {
                BroadcastAllPlayerRoles();
            }
        }
        #endregion

        #region World Jamu Pickup Sync (Max 2 Unlimited Respawning Jamu)
        public const int MaxJamuInGame = 2;
        public const float JamuHealAmount = 35f;
        private readonly List<JamuPickupEntry> activeJamuPickups = new List<JamuPickupEntry>();
        private readonly Dictionary<int, Pucaci.Gameplay.WorldJamuPickup> spawnedJamuVisuals = new Dictionary<int, Pucaci.Gameplay.WorldJamuPickup>();
        private float jamuCheckTimer = 0f;

        private void ClearAllJamuPickups()
        {
            activeJamuPickups.Clear();
            foreach (var kvp in spawnedJamuVisuals)
            {
                if (kvp.Value != null) Destroy(kvp.Value.gameObject);
            }
            spawnedJamuVisuals.Clear();
        }

        public void SpawnInitialJamuPickupsOnMap()
        {
            if (!NetworkServer.active) return;

            ClearAllJamuPickups();
            for (int i = 1; i <= MaxJamuInGame; i++)
            {
                Vector3 pos = PickRandomJamuPosition(Vector3.zero, hasOldPos: false);
                activeJamuPickups.Add(new JamuPickupEntry { id = i, position = pos });
            }
            BroadcastJamuPickups();
        }

        private bool IsValidPlayablePickupPosition(Vector3 pos)
        {
            // Pastikan berada di dalam batas Desa_Perimeter_InvisibleWalls dengan margin aman
            if (pos.x < -31.0f || pos.x > 36.5f || pos.z < -81.5f || pos.z > 33.5f)
            {
                return false;
            }

            // Pastikan tidak berada di dasar sungai (SnapDropToGround +1.15f di daratan >= 0.75f)
            if (pos.y < 0.75f)
            {
                return false;
            }

            // Pastikan tidak menumpuk di dalam rumah, invisible wall sungai, atau penghalang padat
            var hits = Physics.OverlapSphere(pos, 0.85f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var c = hits[i];
                if (c == null) continue;
                string n = c.gameObject.name;
                if (n == "ground" || n.StartsWith("GroundTile_") || n == "Plane.001") continue;
                return false;
            }

            return true;
        }

        private Vector3 PickRandomJamuPosition(Vector3 oldPos, bool hasOldPos)
        {
            System.Random rng = new System.Random(Guid.NewGuid().GetHashCode());
            List<Vector3> candidates = new List<Vector3>();

            var sesajens = FindObjectsOfType<Pucaci.Gameplay.SesajenItem>(true);
            foreach (var s in sesajens)
            {
                if (s == null) continue;
                for (int k = 0; k < 8; k++)
                {
                    double angle = rng.NextDouble() * Math.PI * 2.0;
                    float dist = 4.0f + (float)(rng.NextDouble() * 10.0);
                    Vector3 offset = new Vector3((float)Math.Cos(angle) * dist, 0f, (float)Math.Sin(angle) * dist);
                    Vector3 snapped = SnapDropToGround(s.transform.position + offset, 1.15f);
                    if (IsValidPlayablePickupPosition(snapped))
                    {
                        candidates.Add(snapped);
                    }
                }
            }

            if (candidates.Count == 0)
            {
                Vector3 basePos = connectedPlayers.Count > 0 && connectedPlayers[0] != null
                    ? connectedPlayers[0].transform.position
                    : Vector3.zero;
                for (int k = 0; k < 12; k++)
                {
                    double angle = rng.NextDouble() * Math.PI * 2.0;
                    float dist = 6f + (float)(rng.NextDouble() * 14.0);
                    Vector3 snapped = SnapDropToGround(basePos + new Vector3((float)Math.Cos(angle) * dist, 0f, (float)Math.Sin(angle) * dist), 1.15f);
                    if (IsValidPlayablePickupPosition(snapped))
                    {
                        candidates.Add(snapped);
                    }
                }
            }

            if (candidates.Count == 0)
            {
                candidates.Add(SnapDropToGround(new Vector3(0f, 0f, 10f), 1.15f));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                int r = rng.Next(i, candidates.Count);
                Vector3 tmp = candidates[i];
                candidates[i] = candidates[r];
                candidates[r] = tmp;
            }

            Vector3 best = candidates[0];
            float bestScore = -1f;
            for (int i = 0; i < candidates.Count; i++)
            {
                Vector3 c = candidates[i];
                float distFromOld = hasOldPos ? Vector3.Distance(c, oldPos) : 25f;
                float minDistOther = 999f;
                for (int j = 0; j < activeJamuPickups.Count; j++)
                {
                    float d = Vector3.Distance(c, activeJamuPickups[j].position);
                    if (d < minDistOther) minDistOther = d;
                }

                // Utamakan lokasi yang jauh dari posisi awal (>= 18m) dan tidak berdempetan dengan jamu lain (>= 8m)
                if ((!hasOldPos || distFromOld >= 18f) && minDistOther >= 8f)
                {
                    return c;
                }

                float score = distFromOld + Mathf.Min(minDistOther, 16f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }

            return best;
        }

        private void ServerUpdateJamuPickups()
        {
            if (!NetworkServer.active || !matchStarted) return;
            if (SceneManager.GetActiveScene().name != "Gameplay") return;
            if (Pucaci.Gameplay.SesajenManager.Instance != null && Pucaci.Gameplay.SesajenManager.Instance.IsGameOver) return;

            jamuCheckTimer += Time.deltaTime;
            if (jamuCheckTimer < 0.1f) return;
            jamuCheckTimer = 0f;

            if (activeJamuPickups.Count == 0) return;

            bool changed = false;
            for (int i = 0; i < activeJamuPickups.Count; i++)
            {
                var entry = activeJamuPickups[i];
                for (int p = 0; p < connectedPlayers.Count; p++)
                {
                    var rm = connectedPlayers[p];
                    if (rm == null) continue;
                    var hp = rm.GetComponent<PlayerHealth>();
                    if (hp == null || hp.IsDead || hp.CurrentHealth >= hp.MaxHealth) continue;

                    Vector3 diff = rm.transform.position - entry.position;
                    float distXZ = new Vector2(diff.x, diff.z).magnitude;
                    if (distXZ <= 1.35f && Mathf.Abs(diff.y) <= 2.2f)
                    {
                        hp.Heal(JamuHealAmount);
                        if (rm.connectionToClient != null)
                        {
                            rm.connectionToClient.Send(new JamuHealedMessage { amount = JamuHealAmount });
                        }
                        else if (rm.isLocalPlayer)
                        {
                            OnLocalPlayerJamuHealed(JamuHealAmount);
                        }

                        entry.position = PickRandomJamuPosition(entry.position, hasOldPos: true);
                        activeJamuPickups[i] = entry;
                        changed = true;
                        break;
                    }
                }
            }

            if (changed)
            {
                BroadcastJamuPickups();
            }
        }

        private void BroadcastJamuPickups()
        {
            var entries = activeJamuPickups.ToArray();
            SyncLocalJamuVisuals(entries);
            if (NetworkServer.active)
            {
                NetworkServer.SendToAll(new JamuPickupsStateMessage { entries = entries });
            }
        }

        private void SyncLocalJamuVisuals(JamuPickupEntry[] entries)
        {
            HashSet<int> validIds = new HashSet<int>();
            if (entries != null)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    var e = entries[i];
                    validIds.Add(e.id);
                    if (!spawnedJamuVisuals.TryGetValue(e.id, out var existing) || existing == null)
                    {
                        var go = new GameObject($"WorldJamu_{e.id}");
                        var pickup = go.AddComponent<Pucaci.Gameplay.WorldJamuPickup>();
                        pickup.Initialize(e.id, e.position);
                        spawnedJamuVisuals[e.id] = pickup;
                    }
                    else
                    {
                        existing.SetTargetPosition(e.position);
                    }
                }
            }

            List<int> toRemove = new List<int>();
            foreach (var kvp in spawnedJamuVisuals)
            {
                if (!validIds.Contains(kvp.Key))
                {
                    if (kvp.Value != null) Destroy(kvp.Value.gameObject);
                    toRemove.Add(kvp.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                spawnedJamuVisuals.Remove(toRemove[i]);
            }
        }

        private void OnLocalPlayerJamuHealed(float amount)
        {
            if (NetworkClient.localPlayer != null &&
                NetworkClient.localPlayer.TryGetComponent<Pucaci.Player.PlayerCharacterController>(out var localPcc))
            {
                localPcc.ActivateJamuSpeedBoost(6.0f, 1.55f);
            }
            else
            {
                foreach (var p in FindObjectsOfType<Pucaci.Player.PlayerCharacterController>())
                {
                    if (p != null && p.enabled)
                    {
                        p.ActivateJamuSpeedBoost(6.0f, 1.55f);
                        break;
                    }
                }
            }

            Pucaci.UI.PlayerInventoryUI.Instance?.ShowToastFeedback($"<color=#55FF88>Meminum Jamu! +{Mathf.RoundToInt(amount)} HP & Speed Boost (6d)</color>");

            var sfxObj = new GameObject("JamuHealSFX");
            var src = sfxObj.AddComponent<AudioSource>();
            src.spatialBlend = 0f;
            src.volume = 0.55f;
            int sr = 22050;
            int len = (int)(sr * 0.25f);
            float[] samples = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Sin(Mathf.PI * (t / 0.25f));
                float freq = Mathf.Lerp(520f, 880f, t / 0.25f);
                samples[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.35f;
            }
            var clip = AudioClip.Create("JamuChime", len, 1, sr, false);
            clip.SetData(samples, 0);
            src.clip = clip;
            src.Play();
            Destroy(sfxObj, 0.4f);
        }
        #endregion

        #region World Keris Pickup Sync (Max 2 Keris on Map)
        public const int MaxKerisInGame = 2;
        private readonly List<KerisPickupEntry> activeKerisPickups = new List<KerisPickupEntry>();
        private readonly Dictionary<int, Pucaci.Inventory.WorldItemPickup> spawnedKerisVisuals = new Dictionary<int, Pucaci.Inventory.WorldItemPickup>();
        private int nextKerisPickupId = 1;

        private void ClearAllKerisPickups()
        {
            activeKerisPickups.Clear();
            foreach (var kvp in spawnedKerisVisuals)
            {
                if (kvp.Value != null) Destroy(kvp.Value.gameObject);
            }
            spawnedKerisVisuals.Clear();
        }

        private Vector3 SnapDropToGround(Vector3 pos, float floatHeight = 1.15f)
        {
            Vector3 rayStart = new Vector3(pos.x, pos.y + 4.0f, pos.z);
            if (Physics.Raycast(rayStart, Vector3.down, out RaycastHit hit, 16f, ~0, QueryTriggerInteraction.Ignore))
            {
                return hit.point + Vector3.up * floatHeight;
            }
            return new Vector3(pos.x, pos.y + floatHeight, pos.z);
        }

        public void SpawnInitialKerisPickupsOnMap()
        {
            if (!NetworkServer.active) return;

            ClearAllKerisPickups();

            // Hapus keris statis lama di scene jika ada supaya jumlah keris selalu tepat 2
            var existingPickups = FindObjectsOfType<Pucaci.Inventory.WorldItemPickup>();
            foreach (var p in existingPickups)
            {
                if (p != null && p.ItemType == Pucaci.Inventory.ItemType.Keris)
                {
                    Destroy(p.gameObject);
                }
            }

            System.Random rng = new System.Random(Guid.NewGuid().GetHashCode());
            List<Vector3> candidatePositions = new List<Vector3>();
            var sesajens = FindObjectsOfType<Pucaci.Gameplay.SesajenItem>(true);
            foreach (var s in sesajens)
            {
                if (s != null)
                {
                    double angle = rng.NextDouble() * Math.PI * 2.0;
                    float dist = 3.0f + (float)(rng.NextDouble() * 5.5);
                    Vector3 offset = new Vector3((float)Math.Cos(angle), 0f, (float)Math.Sin(angle)) * dist;
                    candidatePositions.Add(SnapDropToGround(s.transform.position + offset, 1.15f));
                }
            }

            // Acak kandidat lokasi setiap ronde baru dengan seed acak berbasis GUID
            for (int i = 0; i < candidatePositions.Count; i++)
            {
                int r = rng.Next(i, candidatePositions.Count);
                Vector3 tmp = candidatePositions[i];
                candidatePositions[i] = candidatePositions[r];
                candidatePositions[r] = tmp;
            }

            // Pilih 2 titik yang saling berjauhan (minimal 8m jika tersedia)
            List<Vector3> chosen = new List<Vector3>();
            for (int i = 0; i < candidatePositions.Count && chosen.Count < MaxKerisInGame; i++)
            {
                Vector3 cand = candidatePositions[i];
                bool farEnough = true;
                for (int c = 0; c < chosen.Count; c++)
                {
                    if (Vector3.Distance(cand, chosen[c]) < 8f)
                    {
                        farEnough = false;
                        break;
                    }
                }
                if (farEnough) chosen.Add(cand);
            }
            for (int i = 0; i < candidatePositions.Count && chosen.Count < MaxKerisInGame; i++)
            {
                if (!chosen.Contains(candidatePositions[i])) chosen.Add(candidatePositions[i]);
            }

            // Fallback jika sesajen kurang dari 2
            if (chosen.Count < MaxKerisInGame)
            {
                Vector3 basePos = connectedPlayers.Count > 0 && connectedPlayers[0] != null
                    ? connectedPlayers[0].transform.position
                    : Vector3.zero;
                while (chosen.Count < MaxKerisInGame)
                {
                    double angle = rng.NextDouble() * Math.PI * 2.0;
                    float dist = 6f + (float)(rng.NextDouble() * 8.0);
                    Vector3 pos = basePos + new Vector3((float)Math.Cos(angle) * dist, 0f, (float)Math.Sin(angle) * dist);
                    chosen.Add(SnapDropToGround(pos, 1.15f));
                }
            }

            for (int i = 0; i < MaxKerisInGame; i++)
            {
                activeKerisPickups.Add(new KerisPickupEntry
                {
                    id = nextKerisPickupId++,
                    position = chosen[i]
                });
            }

            BroadcastKerisPickups();
        }

        public bool TryServerClaimKeris(int kerisId, Vector3 playerPosition)
        {
            if (!NetworkServer.active) return false;

            for (int i = 0; i < activeKerisPickups.Count; i++)
            {
                if (activeKerisPickups[i].id == kerisId)
                {
                    if (Vector3.Distance(playerPosition, activeKerisPickups[i].position) > 8.0f)
                    {
                        Debug.LogWarning($"[Keris] Claim ditolak untuk id={kerisId}, jarak={Vector3.Distance(playerPosition, activeKerisPickups[i].position):F2}m");
                        return false;
                    }
                    activeKerisPickups.RemoveAt(i);
                    BroadcastKerisPickups();
                    return true;
                }
            }
            return false;
        }

        public void ServerDropKerisAt(Vector3 worldPos)
        {
            if (!NetworkServer.active) return;

            // Hitung total keris di inventori pemain + di tanah agar tidak pernah melebihi MaxKerisInGame (2)
            int heldCount = 0;
            var allInvs = FindObjectsOfType<Pucaci.Inventory.PlayerInventory>();
            foreach (var inv in allInvs)
            {
                if (inv != null && inv.HasItem(Pucaci.Inventory.ItemType.Keris)) heldCount++;
            }

            if (heldCount + activeKerisPickups.Count >= MaxKerisInGame) return;

            activeKerisPickups.Add(new KerisPickupEntry
            {
                id = nextKerisPickupId++,
                position = SnapDropToGround(worldPos)
            });

            BroadcastKerisPickups();
        }

        private void BroadcastKerisPickups()
        {
            var entries = activeKerisPickups.ToArray();
            SyncLocalKerisVisuals(entries);
            if (NetworkServer.active)
            {
                NetworkServer.SendToAll(new KerisPickupsStateMessage { entries = entries });
            }
        }

        private void SyncLocalKerisVisuals(KerisPickupEntry[] entries)
        {
            HashSet<int> validIds = new HashSet<int>();
            if (entries != null)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    var e = entries[i];
                    validIds.Add(e.id);
                    if (!spawnedKerisVisuals.TryGetValue(e.id, out var existing) || existing == null)
                    {
                        var go = new GameObject($"WorldKeris_{e.id}");
                        go.transform.position = e.position;
                        var pickup = go.AddComponent<Pucaci.Inventory.WorldItemPickup>();
                        pickup.ConfigureRuntimeItem(Pucaci.Inventory.ItemType.Keris, e.id);
                        spawnedKerisVisuals[e.id] = pickup;
                    }
                    else
                    {
                        existing.transform.position = e.position;
                    }
                }
            }

            List<int> toRemove = new List<int>();
            foreach (var kvp in spawnedKerisVisuals)
            {
                if (!validIds.Contains(kvp.Key))
                {
                    if (kvp.Value != null) Destroy(kvp.Value.gameObject);
                    toRemove.Add(kvp.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                spawnedKerisVisuals.Remove(toRemove[i]);
            }

            // Hapus keris statis/liar di scene yang tidak terdaftar di spawnedKerisVisuals
            var allScenePickups = FindObjectsOfType<Pucaci.Inventory.WorldItemPickup>();
            for (int i = 0; i < allScenePickups.Length; i++)
            {
                var p = allScenePickups[i];
                if (p == null || p.ItemType != Pucaci.Inventory.ItemType.Keris) continue;
                if (p.ManagedKerisId < 0 || !validIds.Contains(p.ManagedKerisId) ||
                    !spawnedKerisVisuals.TryGetValue(p.ManagedKerisId, out var tracked) || tracked != p)
                {
                    Destroy(p.gameObject);
                }
            }
        }

        public void ClientRemoveManagedKerisVisual(int kerisId)
        {
            if (spawnedKerisVisuals.TryGetValue(kerisId, out var existing))
            {
                if (existing != null) Destroy(existing.gameObject);
                spawnedKerisVisuals.Remove(kerisId);
            }
        }
        #endregion
    }
}
