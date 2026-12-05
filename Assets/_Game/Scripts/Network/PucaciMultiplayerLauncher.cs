using System;
using System.Net;
using System.Net.Sockets;
using Mirror;
using Pucaci.Core;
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
        [SerializeField] private ushort defaultPort = 7777;

        public bool IsAvailable => true;
        public string LastStatus { get; private set; } = "";
        public string CurrentPartyCode { get; private set; } = "";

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
            EnsureNetworkManager();

            if (NetworkManager.singleton == null)
            {
                SetStatus("Gagal: NetworkManager tidak ditemukan.");
                return;
            }

            SetStatus("Membuat Party (Host)...");
            Debug.Log($"<color=#00FFAA>[PucaciMultiplayerLauncher] Memulai Host di port {defaultPort}</color>");

            try
            {
                if (Transport.active is kcp2k.KcpTransport kcp)
                {
                    kcp.Port = defaultPort;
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
            EnsureNetworkManager();

            if (NetworkManager.singleton == null)
            {
                SetStatus("Gagal: NetworkManager tidak ditemukan.");
                return;
            }

            string targetAddress = string.IsNullOrWhiteSpace(roomCodeOrIp) ? "localhost" : roomCodeOrIp.Trim();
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
                NetworkManager.singleton.networkAddress = targetAddress;
                if (Transport.active is kcp2k.KcpTransport kcp)
                {
                    kcp.Port = port;
                }

                NetworkManager.singleton.StartClient();
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal terhubung: {ex.Message}");
                Debug.LogError($"[PucaciMultiplayerLauncher] Gagal StartClient: {ex}");
            }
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
