using System;
using System.Collections.Generic;
using Mirror;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using UnityEngine;
using UtpConnection = Unity.Networking.Transport.NetworkConnection;

namespace Pucaci.Network
{
    /// <summary>
    /// Mirror Transport adapter di atas Unity Transport (UTP 2.x) + Unity Relay.
    /// Memungkinkan Host & Client terhubung lewat internet menggunakan Join Code tanpa server sendiri atau VPN.
    /// </summary>
    public class RelayUtpTransport : Transport
    {
        private const int MaxReliableSize = 16384;
        private const int MaxUnreliableSize = 1200;

        private RelayServerData relayServerData;
        private bool hasRelayData;

        // Server state
        private NetworkDriver serverDriver;
        private NetworkPipeline serverReliablePipeline;
        private NetworkPipeline serverUnreliablePipeline;
        private bool serverActive;
        private bool serverPendingFlush;
        private int nextConnectionId = 1;
        private readonly Dictionary<int, UtpConnection> idToConn = new Dictionary<int, UtpConnection>();
        private readonly Dictionary<UtpConnection, int> connToId = new Dictionary<UtpConnection, int>();
        private readonly List<int> connIdScratch = new List<int>();

        // Client state
        private NetworkDriver clientDriver;
        private NetworkPipeline clientReliablePipeline;
        private NetworkPipeline clientUnreliablePipeline;
        private UtpConnection clientConnection;
        private bool clientCreated;
        private bool clientConnected;
        private bool clientPendingFlush;

        private readonly byte[] receiveScratch = new byte[MaxReliableSize + 64];

        public void SetRelayServerData(RelayServerData data)
        {
            relayServerData = data;
            hasRelayData = true;
        }

        public override bool Available() => true;

        public override int GetMaxPacketSize(int channelId = Channels.Reliable)
        {
            return channelId == Channels.Unreliable ? MaxUnreliableSize : MaxReliableSize;
        }

        public override Uri ServerUri()
        {
            return new Uri("relay://unity-relay");
        }

        // ==================== SERVER ====================

        public override bool ServerActive() => serverActive;

        public override void ServerStart()
        {
            if (serverActive) return;
            if (!hasRelayData)
            {
                Debug.LogError("[RelayUtpTransport] ServerStart dipanggil sebelum RelayServerData disetel!");
                return;
            }

            var settings = new NetworkSettings();
            settings.WithNetworkConfigParameters(receiveQueueCapacity: 256, sendQueueCapacity: 256);
            settings.WithRelayParameters(ref relayServerData);

            serverDriver = NetworkDriver.Create(settings);
            serverReliablePipeline = serverDriver.CreatePipeline(
                typeof(FragmentationPipelineStage),
                typeof(ReliableSequencedPipelineStage));
            serverUnreliablePipeline = NetworkPipeline.Null;

            if (serverDriver.Bind(NetworkEndpoint.AnyIpv4) != 0)
            {
                Debug.LogError("[RelayUtpTransport] Gagal bind serverDriver ke Relay.");
                serverDriver.Dispose();
                return;
            }

            if (serverDriver.Listen() != 0)
            {
                Debug.LogError("[RelayUtpTransport] Gagal listen serverDriver ke Relay.");
                serverDriver.Dispose();
                return;
            }

            idToConn.Clear();
            connToId.Clear();
            nextConnectionId = 1;
            serverActive = true;
            Debug.Log("<color=#00FFAA>[RelayUtpTransport] Server Relay aktif & mendengarkan koneksi.</color>");
        }

        public override void ServerEarlyUpdate()
        {
            if (!serverActive || !serverDriver.IsCreated) return;

            serverDriver.ScheduleUpdate().Complete();

            // 1. Bersihkan koneksi yang sudah tidak valid
            connIdScratch.Clear();
            foreach (var kv in idToConn)
            {
                if (!kv.Value.IsCreated) connIdScratch.Add(kv.Key);
            }
            for (int i = 0; i < connIdScratch.Count; i++)
            {
                int id = connIdScratch[i];
                if (idToConn.TryGetValue(id, out var dead))
                {
                    connToId.Remove(dead);
                    idToConn.Remove(id);
                }
            }

            // 2. Terima koneksi baru
            UtpConnection incoming;
            while ((incoming = serverDriver.Accept()) != default)
            {
                int connId = nextConnectionId++;
                idToConn[connId] = incoming;
                connToId[incoming] = connId;
                OnServerConnectedWithAddress?.Invoke(connId, "unity-relay");
            }

            // 3. Proses event data/disconnect tiap koneksi
            connIdScratch.Clear();
            foreach (var kv in idToConn) connIdScratch.Add(kv.Key);

            for (int i = 0; i < connIdScratch.Count; i++)
            {
                int connId = connIdScratch[i];
                if (!idToConn.TryGetValue(connId, out var conn)) continue;

                NetworkEvent.Type evt;
                while ((evt = serverDriver.PopEventForConnection(conn, out DataStreamReader stream, out NetworkPipeline pipeline)) != NetworkEvent.Type.Empty)
                {
                    if (evt == NetworkEvent.Type.Data)
                    {
                        int len = stream.Length;
                        if (len > 0 && len <= receiveScratch.Length)
                        {
                            using (var tmp = new NativeArray<byte>(len, Allocator.Temp))
                            {
                                stream.ReadBytes(tmp);
                                NativeArray<byte>.Copy(tmp, 0, receiveScratch, 0, len);
                            }
                            int ch = (pipeline == serverUnreliablePipeline) ? Channels.Unreliable : Channels.Reliable;
                            OnServerDataReceived?.Invoke(connId, new ArraySegment<byte>(receiveScratch, 0, len), ch);
                        }
                    }
                    else if (evt == NetworkEvent.Type.Disconnect)
                    {
                        connToId.Remove(conn);
                        idToConn.Remove(connId);
                        OnServerDisconnected?.Invoke(connId);
                        break;
                    }
                }
            }
        }

        public override void ServerLateUpdate()
        {
            if (serverPendingFlush && serverActive && serverDriver.IsCreated)
            {
                serverPendingFlush = false;
                serverDriver.ScheduleFlushSend(default).Complete();
            }
        }

        public override void ServerSend(int connectionId, ArraySegment<byte> segment, int channelId = Channels.Reliable)
        {
            if (!serverActive || !serverDriver.IsCreated) return;
            if (!idToConn.TryGetValue(connectionId, out var conn) || !conn.IsCreated) return;

            var pipeline = (channelId == Channels.Unreliable) ? serverUnreliablePipeline : serverReliablePipeline;
            int status = serverDriver.BeginSend(pipeline, conn, out DataStreamWriter writer);
            if (status == 0)
            {
                using (var tmp = new NativeArray<byte>(segment.Count, Allocator.Temp))
                {
                    NativeArray<byte>.Copy(segment.Array, segment.Offset, tmp, 0, segment.Count);
                    writer.WriteBytes(tmp);
                }
                serverDriver.EndSend(writer);
                serverPendingFlush = true;
                OnServerDataSent?.Invoke(connectionId, segment, channelId);
            }
            else
            {
                Debug.LogWarning($"[RelayUtpTransport] ServerSend BeginSend gagal status={status} ch={channelId} len={segment.Count}");
            }
        }

        public override void ServerDisconnect(int connectionId)
        {
            if (!serverActive || !serverDriver.IsCreated) return;
            if (idToConn.TryGetValue(connectionId, out var conn))
            {
                if (conn.IsCreated) serverDriver.Disconnect(conn);
                connToId.Remove(conn);
                idToConn.Remove(connectionId);
            }
        }

        public override string ServerGetClientAddress(int connectionId)
        {
            return "unity-relay";
        }

        public override void ServerStop()
        {
            if (!serverActive) return;
            serverActive = false;
            idToConn.Clear();
            connToId.Clear();
            if (serverDriver.IsCreated)
            {
                serverDriver.Dispose();
            }
        }

        // ==================== CLIENT ====================

        public override bool ClientConnected() => clientConnected;

        public override void ClientConnect(string address)
        {
            ClientDisconnect();

            if (!hasRelayData)
            {
                Debug.LogError("[RelayUtpTransport] ClientConnect dipanggil sebelum RelayServerData disetel!");
                OnClientError?.Invoke(TransportError.Unexpected, "RelayServerData belum disetel");
                OnClientDisconnected?.Invoke();
                return;
            }

            var settings = new NetworkSettings();
            settings.WithNetworkConfigParameters(receiveQueueCapacity: 256, sendQueueCapacity: 256);
            settings.WithRelayParameters(ref relayServerData);

            clientDriver = NetworkDriver.Create(settings);
            clientReliablePipeline = clientDriver.CreatePipeline(
                typeof(FragmentationPipelineStage),
                typeof(ReliableSequencedPipelineStage));
            clientUnreliablePipeline = NetworkPipeline.Null;

            clientConnection = clientDriver.Connect();
            clientCreated = true;
            clientConnected = false;
            Debug.Log("<color=#00DDFF>[RelayUtpTransport] Menghubungkan Client ke Unity Relay...</color>");
        }

        public override void ClientEarlyUpdate()
        {
            if (!clientCreated || !clientDriver.IsCreated) return;

            clientDriver.ScheduleUpdate().Complete();

            if (!clientConnection.IsCreated)
            {
                clientCreated = false;
                clientConnected = false;
                OnClientDisconnected?.Invoke();
                return;
            }

            NetworkEvent.Type evt;
            while ((evt = clientConnection.PopEvent(clientDriver, out DataStreamReader stream, out NetworkPipeline pipeline)) != NetworkEvent.Type.Empty)
            {
                if (evt == NetworkEvent.Type.Connect)
                {
                    clientConnected = true;
                    OnClientConnected?.Invoke();
                }
                else if (evt == NetworkEvent.Type.Data)
                {
                    int len = stream.Length;
                    if (len > 0 && len <= receiveScratch.Length)
                    {
                        using (var tmp = new NativeArray<byte>(len, Allocator.Temp))
                        {
                            stream.ReadBytes(tmp);
                            NativeArray<byte>.Copy(tmp, 0, receiveScratch, 0, len);
                        }
                        int ch = (pipeline == clientUnreliablePipeline) ? Channels.Unreliable : Channels.Reliable;
                        OnClientDataReceived?.Invoke(new ArraySegment<byte>(receiveScratch, 0, len), ch);
                    }
                }
                else if (evt == NetworkEvent.Type.Disconnect)
                {
                    clientCreated = false;
                    clientConnected = false;
                    OnClientDisconnected?.Invoke();
                    break;
                }
            }
        }

        public override void ClientLateUpdate()
        {
            if (clientPendingFlush && clientCreated && clientDriver.IsCreated)
            {
                clientPendingFlush = false;
                clientDriver.ScheduleFlushSend(default).Complete();
            }
        }

        public override void ClientSend(ArraySegment<byte> segment, int channelId = Channels.Reliable)
        {
            if (!clientCreated || !clientConnected || !clientDriver.IsCreated || !clientConnection.IsCreated) return;

            var pipeline = (channelId == Channels.Unreliable) ? clientUnreliablePipeline : clientReliablePipeline;
            int status = clientDriver.BeginSend(pipeline, clientConnection, out DataStreamWriter writer);
            if (status == 0)
            {
                using (var tmp = new NativeArray<byte>(segment.Count, Allocator.Temp))
                {
                    NativeArray<byte>.Copy(segment.Array, segment.Offset, tmp, 0, segment.Count);
                    writer.WriteBytes(tmp);
                }
                clientDriver.EndSend(writer);
                clientPendingFlush = true;
                OnClientDataSent?.Invoke(segment, channelId);
            }
            else
            {
                Debug.LogWarning($"[RelayUtpTransport] ClientSend BeginSend gagal status={status} ch={channelId} len={segment.Count}");
            }
        }

        public override void ClientDisconnect()
        {
            if (clientCreated && clientDriver.IsCreated)
            {
                if (clientConnection.IsCreated)
                {
                    clientDriver.Disconnect(clientConnection);
                    clientDriver.ScheduleUpdate().Complete();
                }
                clientDriver.Dispose();
            }
            clientCreated = false;
            clientConnected = false;
            clientConnection = default;
        }

        public override void Shutdown()
        {
            ClientDisconnect();
            ServerStop();
        }
    }
}
