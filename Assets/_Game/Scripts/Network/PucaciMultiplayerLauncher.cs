using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Mirror;
using Pucaci.Core;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace Pucaci.Network
{
    /// <summary>
    /// Launcher Multiplayer Host-Client untuk Pucaci:
    /// - Mengontrol Mirror NetworkManager untuk memulai Host atau Client
    /// - Mendukung input IP dan Room Code (LAN / Radmin VPN / ZeroTier / Playit.gg)
    /// - Menampilkan IP lokal untuk dibagikan ke teman
    /// </summary>
    public class PucaciMultiplayerLauncher : MonoBehaviour, IMultiplayerLauncher
    {
        public static PucaciMultiplayerLauncher Instance { get; private set; }

        [Header("Configuration")]
        public const string OfficialDedicatedServerUrl = "wss://pucaci-server-production.up.railway.app";
        public const string OfficialPublicServerUrl = "wss://pucaci-server-production.up.railway.app";
        public const string OfficialPrivateServerUrl = "wss://pucaci-private-server-production.up.railway.app";
        [SerializeField] private ushort defaultPort = 7777;
        [SerializeField] private bool useUnityRelay = true;

        public bool IsAvailable => true;
        public string LastStatus { get; private set; } = "";
        public string CurrentPartyCode { get; private set; } = "";

        private bool hasPendingRoomAction = false;
        private bool pendingRoomPublic = false;
        private bool pendingRoomCreate = false;
        private string pendingRoomCode = string.Empty;

        public event Action<string> OnStatusChanged;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }
        }

        public void Host()
        {
            _ = HostAsync();
        }

        private async Task HostAsync()
        {
            EnsureNetworkManager();

            if (NetworkManager.singleton == null)
            {
                SetStatus("Gagal: NetworkManager tidak ditemukan.");
                return;
            }

            CurrentPartyCode = "";

            if (useUnityRelay)
            {
                try
                {
                    SetStatus("Menghubungkan ke Unity Relay...");
                    await EnsureUnityServicesSignedInAsync();

                    Allocation allocation = await RelayService.Instance.CreateAllocationAsync(3);
                    string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

                    var relayTransport = GetOrAddRelayTransport();
                    relayTransport.SetRelayServerData(new RelayServerData(allocation, "dtls"));
                    SetActiveTransport(relayTransport);

                    CurrentPartyCode = joinCode;
                    NetworkManager.singleton.StartHost();
                    SetStatus($"Party Relay dibuat! Kode: {CurrentPartyCode}");
                    Debug.Log($"<color=#00FFAA>[PucaciMultiplayerLauncher] Unity Relay Host aktif! JoinCode={CurrentPartyCode}</color>");
                    return;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[PucaciMultiplayerLauncher] Unity Relay Host gagal, fallback ke LAN KCP: {ex.Message}");
                }
            }

            SetStatus("Membuat Party (LAN)...");
            Debug.Log($"<color=#00FFAA>[PucaciMultiplayerLauncher] Memulai Host LAN di port {defaultPort}</color>");

            try
            {
                var kcp = GetOrAddKcpTransport();
                if (kcp != null)
                {
                    kcp.Port = defaultPort;
                    SetActiveTransport(kcp);
                }

                string localIp = GetLocalIPAddress();
                CurrentPartyCode = EncodePartyCode(localIp, defaultPort);

                NetworkManager.singleton.StartHost();
                SetStatus($"Party dibuat! Kode Party: {CurrentPartyCode}");
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal membuat host: {ex.Message}");
                Debug.LogError($"[PucaciMultiplayerLauncher] Gagal StartHost: {ex}");
            }
        }

        public void Join(string roomCodeOrIp)
        {
            _ = JoinAsync(roomCodeOrIp);
        }

        public void SetActivePartyCode(string code)
        {
            CurrentPartyCode = code ?? string.Empty;
        }

        public bool TryConsumePendingRoomAction(out bool isPublic, out bool isCreate, out string roomCode)
        {
            if (!hasPendingRoomAction)
            {
                isPublic = false;
                isCreate = false;
                roomCode = string.Empty;
                return false;
            }
            hasPendingRoomAction = false;
            isPublic = pendingRoomPublic;
            isCreate = pendingRoomCreate;
            roomCode = pendingRoomCode;
            return true;
        }

        public void JoinDedicatedPublicRoom()
        {
            hasPendingRoomAction = true;
            pendingRoomPublic = true;
            pendingRoomCreate = false;
            pendingRoomCode = string.Empty;
            JoinDedicatedServer(OfficialPublicServerUrl);
        }

        public void CreateDedicatedPrivateRoom()
        {
            hasPendingRoomAction = true;
            pendingRoomPublic = false;
            pendingRoomCreate = true;
            pendingRoomCode = string.Empty;
            JoinDedicatedServer(OfficialPrivateServerUrl);
        }

        public void JoinDedicatedPrivateRoom(string roomCode)
        {
            hasPendingRoomAction = true;
            pendingRoomPublic = false;
            pendingRoomCreate = false;
            pendingRoomCode = string.IsNullOrWhiteSpace(roomCode) ? string.Empty : roomCode.Trim().ToUpperInvariant();
            JoinDedicatedServer(OfficialPrivateServerUrl);
        }

        public void JoinDedicatedServer(string overrideAddress = null)
        {
            EnsureNetworkManager();
            if (NetworkManager.singleton == null)
            {
                SetStatus("Gagal: NetworkManager tidak ditemukan.");
                return;
            }

            string target = string.IsNullOrWhiteSpace(overrideAddress)
                ? OfficialDedicatedServerUrl
                : overrideAddress.Trim();
            CurrentPartyCode = "DEDICATED SERVER";
            JoinWebSocketServer(target);
        }

        private async Task JoinAsync(string roomCodeOrIp)
        {
            EnsureNetworkManager();

            if (NetworkManager.singleton == null)
            {
                SetStatus("Gagal: NetworkManager tidak ditemukan.");
                return;
            }

            string raw = string.IsNullOrWhiteSpace(roomCodeOrIp) ? "localhost" : roomCodeOrIp.Trim();

            bool isWebSocketAddress =
                raw.StartsWith("wss://", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
                (!IPAddress.TryParse(raw.Split(':')[0], out _) && raw.Contains("."));

            if (isWebSocketAddress)
            {
                JoinWebSocketServer(raw);
                return;
            }

            bool isDirectLanOrIp =
                raw.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains(":") ||
                TryDecodePartyCode(raw, out _, out _) ||
                IPAddress.TryParse(raw, out _);

            if (useUnityRelay && !isDirectLanOrIp)
            {
                try
                {
                    string joinCode = raw.ToUpperInvariant();
                    SetStatus($"Menghubungkan ke Relay ({joinCode})...");
                    await EnsureUnityServicesSignedInAsync();

                    JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(joinCode);
                    var relayTransport = GetOrAddRelayTransport();
                    relayTransport.SetRelayServerData(new RelayServerData(joinAllocation, "dtls"));
                    SetActiveTransport(relayTransport);

                    CurrentPartyCode = joinCode;
                    NetworkManager.singleton.networkAddress = "unity-relay";
                    NetworkManager.singleton.StartClient();
                    Debug.Log($"<color=#00DDFF>[PucaciMultiplayerLauncher] Menghubungkan via Unity Relay JoinCode={joinCode}</color>");
                    return;
                }
                catch (Exception ex)
                {
                    SetStatus($"Gagal gabung Relay: {ex.Message}");
                    Debug.LogError($"[PucaciMultiplayerLauncher] Gagal Join Relay: {ex}");
                    return;
                }
            }

            string targetAddress = raw;
            ushort port = defaultPort;

            if (TryDecodePartyCode(targetAddress, out string decodedIp, out ushort decodedPort))
            {
                targetAddress = decodedIp;
                port = decodedPort;
            }
            else if (targetAddress.Contains(":"))
            {
                var parts = targetAddress.Split(':');
                targetAddress = parts[0];
                if (ushort.TryParse(parts[1], out ushort parsedPort))
                {
                    port = parsedPort;
                }
            }

            SetStatus($"Menghubungkan ke {targetAddress}:{port}...");
            Debug.Log($"<color=#00DDFF>[PucaciMultiplayerLauncher] Menghubungkan ke {targetAddress}:{port}</color>");

            try
            {
                var kcp = GetOrAddKcpTransport();
                if (kcp != null)
                {
                    kcp.Port = port;
                    SetActiveTransport(kcp);
                }

                NetworkManager.singleton.networkAddress = targetAddress;
                NetworkManager.singleton.StartClient();
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal terhubung: {ex.Message}");
                Debug.LogError($"[PucaciMultiplayerLauncher] Gagal StartClient: {ex}");
            }
        }

        private async Task EnsureUnityServicesSignedInAsync()
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                await UnityServices.InitializeAsync();
            }
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
        }

        private void JoinWebSocketServer(string rawAddress)
        {
            bool useWss = !rawAddress.StartsWith("ws://", StringComparison.OrdinalIgnoreCase);
            string stripped = rawAddress;
            if (stripped.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                stripped = stripped.Substring(6);
                useWss = true;
            }
            else if (stripped.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
            {
                stripped = stripped.Substring(5);
                useWss = false;
            }

            int slashIdx = stripped.IndexOf('/');
            if (slashIdx >= 0) stripped = stripped.Substring(0, slashIdx);

            string host = stripped;
            ushort port = useWss ? (ushort)443 : (ushort)80;
            if (stripped.Contains(":"))
            {
                var parts = stripped.Split(':');
                host = parts[0];
                if (ushort.TryParse(parts[1], out ushort parsedPort))
                {
                    port = parsedPort;
                }
            }

            SetStatus("Menghubungkan ke Server Pucaci...");
            Debug.Log("[PucaciMultiplayerLauncher] Menghubungkan ke Dedicated Server...");

            try
            {
                var swt = GetOrAddSimpleWebTransport();
                if (swt != null)
                {
                    swt.port = port;
                    swt.sslEnabled = false;
                    swt.clientUseWss = useWss;
                    swt.noDelay = true;
                    swt.receiveTimeout = 45000;
                    swt.sendTimeout = 10000;
                    swt.clientWebsocketSettings.ClientPortOption = Mirror.SimpleWeb.WebsocketPortOption.SpecifyPort;
                    swt.clientWebsocketSettings.CustomClientPort = port;
                    SetActiveTransport(swt);
                }

                NetworkManager.singleton.networkAddress = host;
                NetworkManager.singleton.StartClient();
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal terhubung ke server: {ex.Message}");
                Debug.LogError($"[PucaciMultiplayerLauncher] Gagal Join WebSocket: {ex}");
            }
        }

        private Mirror.SimpleWeb.SimpleWebTransport GetOrAddSimpleWebTransport()
        {
            var mgr = NetworkManager.singleton;
            var swt = mgr.GetComponent<Mirror.SimpleWeb.SimpleWebTransport>();
            if (swt == null) swt = mgr.gameObject.AddComponent<Mirror.SimpleWeb.SimpleWebTransport>();
            return swt;
        }

        private RelayUtpTransport GetOrAddRelayTransport()
        {
            var mgr = NetworkManager.singleton;
            var relay = mgr.GetComponent<RelayUtpTransport>();
            if (relay == null) relay = mgr.gameObject.AddComponent<RelayUtpTransport>();
            return relay;
        }

        private kcp2k.KcpTransport GetOrAddKcpTransport()
        {
            var mgr = NetworkManager.singleton;
            var kcp = mgr.GetComponent<kcp2k.KcpTransport>();
            if (kcp == null) kcp = mgr.gameObject.AddComponent<kcp2k.KcpTransport>();
            return kcp;
        }

        private void SetActiveTransport(Transport transport)
        {
            if (transport == null || NetworkManager.singleton == null) return;
            NetworkManager.singleton.transport = transport;
            Transport.active = transport;
        }

        public static string EncodePartyCode(string ipv4, ushort port = 7777)
        {
            if (IPAddress.TryParse(ipv4, out var addr) && addr.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = addr.GetAddressBytes();
                string hex = $"{b[0]:X2}{b[1]:X2}-{b[2]:X2}{b[3]:X2}";
                return port == 7777 ? $"PUC-{hex}" : $"PUC-{hex}-{port}";
            }
            return ipv4;
        }

        public static bool TryDecodePartyCode(string code, out string ipv4, out ushort port)
        {
            ipv4 = null;
            port = 7777;
            if (string.IsNullOrWhiteSpace(code)) return false;

            string clean = code.Trim().ToUpperInvariant();
            if (!clean.StartsWith("PUC-")) return false;

            string[] parts = clean.Substring(4).Split('-');
            if (parts.Length < 2 || parts[0].Length != 4 || parts[1].Length != 4) return false;

            if (!byte.TryParse(parts[0].Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b0)) return false;
            if (!byte.TryParse(parts[0].Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b1)) return false;
            if (!byte.TryParse(parts[1].Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b2)) return false;
            if (!byte.TryParse(parts[1].Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b3)) return false;

            if (parts.Length >= 3 && ushort.TryParse(parts[2], out ushort parsedPort))
            {
                port = parsedPort;
            }

            ipv4 = $"{b0}.{b1}.{b2}.{b3}";
            return true;
        }

        public string GetLocalIPAddress()
        {
            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    {
                        return ip.ToString();
                    }
                }
            }
            catch
            {
                // Abaikan error jaringan
            }

            return "127.0.0.1";
        }

        private void SetStatus(string msg)
        {
            LastStatus = msg;
            OnStatusChanged?.Invoke(msg);
        }

        private void EnsureNetworkManager()
        {
            if (NetworkManager.singleton != null) return;

            var existing = FindObjectOfType<PucaciNetworkManager>();
            if (existing != null) return;

            // Inisialisasi PucaciNetworkManager di scene jika belum ada
            GameObject netObj = new GameObject("NetworkManager");
            var kcp = netObj.AddComponent<kcp2k.KcpTransport>();
            kcp.Port = defaultPort;

            var mgr = netObj.AddComponent<PucaciNetworkManager>();
            mgr.transport = kcp;

            // Cari player prefab dari Resources atau Assets jika memungkinkan
            var playerPrefab = Resources.Load<GameObject>("Player/PlayerCharacter");
            if (playerPrefab != null)
            {
                mgr.playerPrefab = playerPrefab;
            }
        }
    }
}
