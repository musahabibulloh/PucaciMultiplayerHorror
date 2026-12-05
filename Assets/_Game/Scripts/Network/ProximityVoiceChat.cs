using System;
using System.Collections;
using Mirror;
using UnityEngine;
using UnityEngine.UI;

namespace Pucaci.Network
{
    /// <summary>
    /// Sistem Proximity Voice Chat (Obrolan Suara 3D Spasial dengan Attenuasi Jarak).
    /// - Pemain yang berdekatan (< 2m) terdengar jernih dan penuh.
    /// - Semakin jauh posisi antar pemain, suara memudar secara bertahap (linear rolloff).
    /// - Di luar jangkauan (25m), suara hilang sepenuhnya.
    /// - Kontrol [V] Cerdas: Bisa DITAHAN (Push-to-Talk) atau DITEKAN/TAP SEKALI (Toggle On/Off).
    /// - Menampilkan Logo Sound murni (Sprite icon suara 🔊) di HUD dan di atas kepala pemain.
    /// - Sinkronisasi status bicara dan logo sound secara real-time via Mirror SyncVar.
    /// - Transmisi audio via Channels.Reliable dengan downsampling 16kHz hemat bandwidth & bebas packet drop.
    /// - Dilengkapi loopback sidetone lokal agar pemain dapat memastikan suara terdengar saat tes mandiri.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkIdentity))]
    public class ProximityVoiceChat : NetworkBehaviour
    {
        public static ProximityVoiceChat LocalInstance { get; private set; }

        [Header("Jarak Suara (Proximity 3D Settings)")]
        [Tooltip("Jarak minimum di mana suara terdengar 100% penuh dan sangat jelas (meter)")]
        [SerializeField] private float minVoiceDistance = 1.2f;

        [Tooltip("Jarak maksimum di mana suara memudar hingga tidak terdengar sama sekali (meter)")]
        [SerializeField] private float maxVoiceDistance = 7.5f;

        [Tooltip("Mode redaman suara berdasarkan jarak")]
        [SerializeField] private AudioRolloffMode rolloffMode = AudioRolloffMode.Linear;

        [Header("Pengaturan Mikrofon & Transmisi")]
        [Tooltip("Frekuensi sampling VoIP untuk transmisi jaringan (16000 Hz standar broadcast)")]
        [SerializeField] private int voipSampleRate = 16000;

        [Tooltip("Interval pengiriman paket suara ke server (detik, 25ms = 800 bytes per paket, aman di bawah MTU)")]
        [SerializeField] private float packetInterval = 0.025f;

        [Tooltip("Tombol Mute / Unmute Open Mic (Default: V)")]
        [SerializeField] private KeyCode pushToTalkKey = KeyCode.V;

        [Tooltip("Aktifkan Open Mic secara otomatis saat game dimulai")]
        [SerializeField] private bool openMicByDefault = true;

        [Header("Audio Monitoring (Loopback / Sidetone)")]
        [Tooltip("Mendengar suara sendiri (HARUS false agar suara tidak memantul/echo)")]
        [SerializeField] private bool loopbackSelfAudio = false;

        [Header("Komponen Audio 3D")]
        [SerializeField] private AudioSource spatialAudioSource;

        // Status bicara yang disinkronkan ke seluruh pemain via Network SyncVar
        [SyncVar(hook = nameof(OnSyncSpeakingChanged))]
        private bool syncIsSpeaking = false;

        // Status bicara publik lokal
        public bool IsSpeaking { get; private set; }
        public float CurrentMicLevel { get; private set; }

        // Variabel Network Identity yang aman
        private NetworkIdentity cachedNetIdentity;

        public bool SafeIsLocalPlayer
        {
            get
            {
                if (cachedNetIdentity == null)
                {
                    cachedNetIdentity = GetComponent<NetworkIdentity>();
                }
                if (cachedNetIdentity != null)
                {
                    return cachedNetIdentity.isLocalPlayer || cachedNetIdentity.isOwned;
                }
                return false;
            }
        }

        // Variabel perekaman mikrofon lokal
        private AudioClip micClip;
        private string activeMicDevice;
        private int hardwareSampleRate = 48000;
        private int lastSamplePosition;
        private float nextPacketTime;
        private float[] sampleBuffer;
        private bool isLocalInitialized = false;

        // Kontrol input Open Mic / Toggle Mute
        private bool isToggleActive = true;
        private volatile bool isLocalPlayerCached = false;
        private float keyPressStartTime = 0f;
        private bool wasKeyPressedLastFrame = false;

        // Buffer pemutaran audio (Ring Buffer thread-safe)
        private const int RingBufferSize = 96000;
        private float[] ringBuffer = new float[RingBufferSize];
        private int writeIndex = 0;
        private float playbackPosition = 0f;
        private readonly object ringLock = new object();
        private int remoteSampleRate = 16000;
        private float lastVoiceReceivedTime = 0f;
        private int cachedOutputSampleRate = 48000;
        private volatile bool isVoiceStale = true;
        private volatile float currentRemoteVoiceGain = 0f;

        // Sprite Logo Suara & Overhead Indicator (Di atas kepala pemain)
        private static Sprite cachedSpeakerSprite;
        private GameObject overheadVoiceIndicator;
        private SpriteRenderer overheadVoiceRenderer;

        // UI Indikator Voice Kecil di Kanan Bawah (sejajar bar darah)
        private GameObject localVoiceHudRoot;
        private Image localVoiceHudBg;
        private Image localVoiceHudIcon;
        private Image localVoiceHudLevelFill;
        private TMPro.TMP_Text localVoiceHudLabel;

        public static Sprite GetSpeakerSprite()
        {
            if (cachedSpeakerSprite != null) return cachedSpeakerSprite;
            cachedSpeakerSprite = Resources.Load<Sprite>("UI/VoiceSpeakerIcon");
            if (cachedSpeakerSprite == null)
            {
                cachedSpeakerSprite = CreateProceduralSpeakerSprite();
            }
            return cachedSpeakerSprite;
        }

        private static Sprite CreateProceduralSpeakerSprite()
        {
            int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] cols = new Color[size * size];
            for (int i = 0; i < cols.Length; i++) cols[i] = Color.clear;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float alpha = 0f;

                    // Kotak dasar speaker
                    if (px >= 11 && px <= 22 && py >= 24 && py <= 40) alpha = 1f;

                    // Corong trapesium
                    if (px >= 22 && px <= 36)
                    {
                        float t = (px - 22f) / 14f;
                        float yMin = Mathf.Lerp(24f, 11f, t);
                        float yMax = Mathf.Lerp(40f, 53f, t);
                        if (py >= yMin && py <= yMax) alpha = 1f;
                    }

                    // Gelombang suara 1
                    float d1 = Vector2.Distance(new Vector2(px, py), new Vector2(30f, 32f));
                    float a1 = Mathf.Atan2(py - 32f, px - 30f) * Mathf.Rad2Deg;
                    if (d1 >= 12f && d1 <= 15f && a1 >= -45f && a1 <= 45f) alpha = 1f;

                    // Gelombang suara 2
                    float d2 = Vector2.Distance(new Vector2(px, py), new Vector2(30f, 32f));
                    float a2 = Mathf.Atan2(py - 32f, px - 30f) * Mathf.Rad2Deg;
                    if (d2 >= 21f && d2 <= 24f && a2 >= -45f && a2 <= 45f) alpha = 1f;

                    // Gelombang suara 3
                    float d3 = Vector2.Distance(new Vector2(px, py), new Vector2(30f, 32f));
                    float a3 = Mathf.Atan2(py - 32f, px - 30f) * Mathf.Rad2Deg;
                    if (d3 >= 30f && d3 <= 33f && a3 >= -45f && a3 <= 45f) alpha = 1f;

                    if (alpha > 0f) cols[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(cols);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private void Awake()
        {
            cachedNetIdentity = GetComponent<NetworkIdentity>();
            try
            {
                cachedOutputSampleRate = AudioSettings.outputSampleRate;
                if (cachedOutputSampleRate <= 0) cachedOutputSampleRate = 48000;
            }
            catch
            {
                cachedOutputSampleRate = 48000;
            }
            minVoiceDistance = Mathf.Clamp(minVoiceDistance, 0.5f, 1.5f);
            maxVoiceDistance = Mathf.Clamp(maxVoiceDistance, 4.0f, 8.0f);
            isToggleActive = openMicByDefault;
            IsSpeaking = openMicByDefault;
            SetupSpatialAudioSource();
        }

        private void Start()
        {
            bool isOffline = !NetworkClient.active && !NetworkServer.active;
            if (SafeIsLocalPlayer || isOffline)
            {
                InitializeLocalVoice();
            }
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();
            InitializeLocalVoice();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            if (!SafeIsLocalPlayer)
            {
                if (spatialAudioSource != null)
                {
                    spatialAudioSource.mute = false;
                    if (!spatialAudioSource.isPlaying)
                    {
                        spatialAudioSource.Play();
                    }
                }
            }
        }

        private void SetupSpatialAudioSource()
        {
            // Gunakan child GameObject khusus agar AudioSource + OnAudioFilterRead tidak bentrok
            // dengan AudioSource lain pada root PlayerCharacter (PlayerHealth, RoleManager, dll).
            Transform emitterTransform = transform.Find("VoiceAudioEmitter");
            GameObject emitterObj = emitterTransform != null ? emitterTransform.gameObject : new GameObject("VoiceAudioEmitter");
            emitterObj.transform.SetParent(transform, false);
            emitterObj.transform.localPosition = new Vector3(0f, 1.6f, 0f);

            spatialAudioSource = emitterObj.GetComponent<AudioSource>();
            if (spatialAudioSource == null)
            {
                spatialAudioSource = emitterObj.AddComponent<AudioSource>();
            }

            var emitter = emitterObj.GetComponent<VoiceAudioEmitter>();
            if (emitter == null)
            {
                emitter = emitterObj.AddComponent<VoiceAudioEmitter>();
            }
            emitter.Initialize(this);

            spatialAudioSource.volume = 1.0f;
            spatialAudioSource.spatialBlend = 1.0f; // 100% 3D Spasial
            spatialAudioSource.minDistance = minVoiceDistance;
            spatialAudioSource.maxDistance = maxVoiceDistance;
            spatialAudioSource.rolloffMode = rolloffMode;
            spatialAudioSource.dopplerLevel = 0f;
            spatialAudioSource.spread = 0f;
            spatialAudioSource.playOnAwake = false;
            spatialAudioSource.loop = true;
            spatialAudioSource.priority = 10;

            if (spatialAudioSource.clip == null)
            {
                spatialAudioSource.clip = AudioClip.Create("VoiceLoopSilent", 48000, 1, 48000, false);
            }

            if (SafeIsLocalPlayer && !loopbackSelfAudio)
            {
                spatialAudioSource.mute = true;
                if (spatialAudioSource.isPlaying)
                {
                    spatialAudioSource.Stop();
                }
            }
            else
            {
                spatialAudioSource.mute = false;
                if (!spatialAudioSource.isPlaying)
                {
                    spatialAudioSource.Play();
                }
            }
        }

        private void InitializeLocalVoice()
        {
            if (isLocalInitialized) return;
            isLocalInitialized = true;
            LocalInstance = this;

            minVoiceDistance = Mathf.Clamp(minVoiceDistance, 0.5f, 1.5f);
            maxVoiceDistance = Mathf.Clamp(maxVoiceDistance, 4.0f, 8.0f);
            isToggleActive = openMicByDefault;
            IsSpeaking = openMicByDefault;

            if (spatialAudioSource != null)
            {
                if (!loopbackSelfAudio)
                {
                    spatialAudioSource.mute = true;
                    if (spatialAudioSource.isPlaying)
                    {
                        spatialAudioSource.Stop();
                    }
                }
                else
                {
                    spatialAudioSource.mute = false;
                    if (!spatialAudioSource.isPlaying)
                    {
                        spatialAudioSource.Play();
                    }
                }
            }

            StartMicrophoneCapture();
            BuildLocalVoiceHUD();

            if (NetworkClient.active)
            {
                CmdSetSpeaking(IsSpeaking);
            }
        }

        private void StartMicrophoneCapture()
        {
            if (Microphone.devices == null || Microphone.devices.Length == 0)
            {
                Debug.LogWarning("[ProximityVoiceChat] Tidak ada perangkat mikrofon yang terdeteksi.");
                return;
            }

            activeMicDevice = null;
            if (Pucaci.UI.SettingsManager.Instance != null && !string.IsNullOrEmpty(Pucaci.UI.SettingsManager.Instance.MicDevice))
            {
                foreach (var d in Microphone.devices)
                {
                    if (d == Pucaci.UI.SettingsManager.Instance.MicDevice)
                    {
                        activeMicDevice = d;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(activeMicDevice))
            {
                activeMicDevice = Microphone.devices[0];
            }

            int minFreq, maxFreq;
            Microphone.GetDeviceCaps(activeMicDevice, out minFreq, out maxFreq);
            hardwareSampleRate = 48000;
            if (maxFreq > 0)
            {
                if (minFreq == maxFreq)
                {
                    hardwareSampleRate = minFreq;
                }
                else
                {
                    hardwareSampleRate = Mathf.Clamp(hardwareSampleRate, minFreq, maxFreq);
                }
            }

            Debug.Log($"<color=#00FFAA>[ProximityVoiceChat] Memulai mikrofon: {activeMicDevice} ({hardwareSampleRate} Hz)</color>");
            micClip = Microphone.Start(activeMicDevice, true, 10, hardwareSampleRate);
            lastSamplePosition = 0;
            sampleBuffer = new float[hardwareSampleRate];
        }

        private float voiceKeyDownTime = 0f;

        /// <summary>
        /// Dipanggil saat tombol V mulai ditekan (Push-to-Talk & Tap Toggle).
        /// </summary>
        public void OnVoiceKeyDown()
        {
            voiceKeyDownTime = Time.time;
            isToggleActive = !isToggleActive;
            IsSpeaking = isToggleActive;
            Debug.Log($"<color=#00FFAA>[ProximityVoiceChat] Voice Key Down! IsSpeaking={IsSpeaking}</color>");
        }

        /// <summary>
        /// Dipanggil saat tombol V dilepas. Jika ditahan lama (> 0.25s) maka mode PTT selesai (mati).
        /// </summary>
        public void OnVoiceKeyUp()
        {
            float holdDuration = Time.time - voiceKeyDownTime;
            if (holdDuration >= 0.25f)
            {
                isToggleActive = false;
                IsSpeaking = false;
                Debug.Log("<color=#FFAA00>[ProximityVoiceChat] Voice PTT Released -> Mute</color>");
            }
        }

        /// <summary>
        /// Dipanggil langsung untuk toggle on/off mic dengan sekali pencet / klik tombol HUD.
        /// </summary>
        public void ToggleVoice()
        {
            isToggleActive = !isToggleActive;
            IsSpeaking = isToggleActive;
            Debug.Log($"<color=#00FFAA>[ProximityVoiceChat] Voice Toggled: {isToggleActive}</color>");
        }

        private void Update()
        {
            isVoiceStale = (Time.time - lastVoiceReceivedTime > 0.35f);

            bool isLocal = SafeIsLocalPlayer || (!NetworkClient.active && !NetworkServer.active);
            isLocalPlayerCached = isLocal;

            if (isLocal)
            {
                if (!isLocalInitialized)
                {
                    InitializeLocalVoice();
                }

                // Deteksi input tombol V untuk mute/unmute open mic
                CheckInputState();

                // Jalankan transmisi audio jika sedang berbicara
                UpdateLocalVoiceTransmission();

                // Perbarui indikator voice di kanan bawah (sejajar bar darah)
                UpdateLocalVoiceHUD();
            }
            else
            {
                UpdateRemoteProximityAttenuation();
            }
        }

        private void UpdateRemoteProximityAttenuation()
        {
            float atten = 0f;
            Vector3 listenerPos = Vector3.zero;
            bool hasListener = false;

            if (LocalInstance != null)
            {
                listenerPos = LocalInstance.transform.position;
                hasListener = true;
            }
            else if (Camera.main != null)
            {
                listenerPos = Camera.main.transform.position;
                hasListener = true;
            }

            if (hasListener)
            {
                float dist = Vector3.Distance(listenerPos, transform.position);
                if (dist <= minVoiceDistance)
                {
                    atten = 1f;
                }
                else if (dist < maxVoiceDistance)
                {
                    float t = Mathf.InverseLerp(minVoiceDistance, maxVoiceDistance, dist);
                    atten = Mathf.Pow(1f - t, 2.2f);
                }
                else
                {
                    atten = 0f;
                }
            }

            float volMult = 0.8f;
            if (Pucaci.UI.SettingsManager.Instance != null)
            {
                volMult = Mathf.Clamp01(Pucaci.UI.SettingsManager.Instance.MasterVolume) *
                          Mathf.Clamp01(Pucaci.UI.SettingsManager.Instance.VoiceVolume);
            }

            currentRemoteVoiceGain = atten * volMult;

            if (spatialAudioSource != null)
            {
                spatialAudioSource.volume = currentRemoteVoiceGain;
                spatialAudioSource.mute = (atten <= 0.001f);
            }
        }

        private void CheckInputState()
        {
            bool isVDown = false;
            bool isVUp = false;
            bool isVHeld = false;

#if ENABLE_INPUT_SYSTEM
            try
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (kb != null)
                {
                    isVDown = kb.vKey.wasPressedThisFrame;
                    isVUp = kb.vKey.wasReleasedThisFrame;
                    isVHeld = kb.vKey.isPressed;
                }
            }
            catch { }
#endif

            if (!isVDown && !isVUp && !isVHeld)
            {
                try
                {
                    isVDown = Input.GetKeyDown(pushToTalkKey);
                    isVUp = Input.GetKeyUp(pushToTalkKey);
                    isVHeld = Input.GetKey(pushToTalkKey);
                }
                catch { }
            }

            if (isVDown)
            {
                voiceKeyDownTime = Time.time;
                isToggleActive = !isToggleActive;
            }

            // Suara aktif jika Open Mic / toggle aktif
            bool shouldSpeak = isToggleActive;
            if (IsSpeaking != shouldSpeak)
            {
                IsSpeaking = shouldSpeak;
                Debug.Log($"<color=#00FFAA>[ProximityVoiceChat] Status Bicara: {IsSpeaking} (Toggle={isToggleActive})</color>");
                if (NetworkClient.active)
                {
                    CmdSetSpeaking(IsSpeaking);
                }
            }
        }

        private void UpdateLocalVoiceTransmission()
        {
            if (!IsSpeaking)
            {
                // Saat tidak bicara, sinkronkan posisi rekaman agar saat tombol ditekan audio tidak basi/tertunda
                if (!string.IsNullOrEmpty(activeMicDevice))
                {
                    lastSamplePosition = Microphone.GetPosition(activeMicDevice);
                }
                CurrentMicLevel = 0f;
                return;
            }

            // Fallback simulasi suara jika perangkat mikrofon fisik tidak terdeteksi
            if (micClip == null || string.IsNullOrEmpty(activeMicDevice))
            {
                if (Time.time >= nextPacketTime)
                {
                    nextPacketTime = Time.time + packetInterval;
                    int simSamples = (int)(voipSampleRate * packetInterval);
                    float[] simChunk = new float[simSamples];
                    float phase = Time.time * 440f * 2f * Mathf.PI;
                    for (int i = 0; i < simSamples; i++)
                    {
                        simChunk[i] = Mathf.Sin(phase + (float)i / voipSampleRate * 440f * 2f * Mathf.PI) * 0.15f;
                    }
                    CurrentMicLevel = 0.15f;
                    byte[] simBytes = FloatToPcm16(simChunk);
                    if (NetworkClient.active) SendVoiceChunked(simBytes, voipSampleRate);
                    if (loopbackSelfAudio) ReceiveVoicePacket(simBytes, voipSampleRate);
                }
                return;
            }

            int currentMicPos = Microphone.GetPosition(activeMicDevice);
            if (currentMicPos < 0 || currentMicPos == lastSamplePosition) return;

            int samplesToRead = 0;
            if (currentMicPos > lastSamplePosition)
            {
                samplesToRead = currentMicPos - lastSamplePosition;
            }
            else
            {
                samplesToRead = (micClip.samples - lastSamplePosition) + currentMicPos;
            }

            if (Time.time >= nextPacketTime && samplesToRead > 0)
            {
                nextPacketTime = Time.time + packetInterval;

                if (samplesToRead > sampleBuffer.Length)
                {
                    samplesToRead = sampleBuffer.Length;
                }

                float[] chunk = new float[samplesToRead];
                if (currentMicPos > lastSamplePosition)
                {
                    micClip.GetData(chunk, lastSamplePosition);
                }
                else
                {
                    int firstPart = micClip.samples - lastSamplePosition;
                    float[] part1 = new float[firstPart];
                    micClip.GetData(part1, lastSamplePosition);
                    Array.Copy(part1, 0, chunk, 0, firstPart);

                    int secondPart = currentMicPos;
                    if (secondPart > 0)
                    {
                        float[] part2 = new float[secondPart];
                        micClip.GetData(part2, 0);
                        Array.Copy(part2, 0, chunk, firstPart, secondPart);
                    }
                }

                lastSamplePosition = currentMicPos;

                // Hitung volume RMS untuk VU meter
                float sum = 0f;
                for (int i = 0; i < chunk.Length; i++)
                {
                    sum += chunk[i] * chunk[i];
                }
                CurrentMicLevel = Mathf.Sqrt(sum / chunk.Length);

                // Downsample ke 16.000 Hz untuk pengiriman VoIP yang efisien
                float[] voipChunk = Downsample(chunk, hardwareSampleRate, voipSampleRate);
                byte[] pcmBytes = FloatToPcm16(voipChunk);

                // Kirim via Unreliable channel dalam potongan <= 800 byte agar selalu di bawah batas MTU/batch Mirror (1190 byte)
                if (NetworkClient.active)
                {
                    SendVoiceChunked(pcmBytes, voipSampleRate);
                }

                // Loopback sidetone lokal
                if (loopbackSelfAudio)
                {
                    ReceiveVoicePacket(pcmBytes, voipSampleRate);
                }
            }
        }

        private const int MaxVoipChunkBytes = 800; // 400 sampel PCM16 = 25ms @ 16kHz, aman di bawah batas batch 1190 byte

        private void SendVoiceChunked(byte[] pcmBytes, int sampleRate)
        {
            if (pcmBytes == null || pcmBytes.Length == 0) return;
            if (pcmBytes.Length <= MaxVoipChunkBytes)
            {
                CmdSendVoice(pcmBytes, sampleRate);
                return;
            }

            int offset = 0;
            while (offset < pcmBytes.Length)
            {
                int count = Mathf.Min(MaxVoipChunkBytes, pcmBytes.Length - offset);
                // Pastikan kelipatan 2 byte (PCM16)
                if ((count & 1) != 0 && count > 1) count--;
                byte[] slice = new byte[count];
                Buffer.BlockCopy(pcmBytes, offset, slice, 0, count);
                CmdSendVoice(slice, sampleRate);
                offset += count;
            }
        }

        #region Mirror Network Commands & SyncVar
        private void OnSyncSpeakingChanged(bool oldVal, bool newVal)
        {
        }

        [Command(channel = Channels.Unreliable)]
        private void CmdSetSpeaking(bool speaking)
        {
            syncIsSpeaking = speaking;
        }

        [Command(channel = Channels.Unreliable)]
        private void CmdSendVoice(byte[] pcmData, int sampleRate)
        {
            if (pcmData == null || pcmData.Length == 0) return;

            float relayRange = maxVoiceDistance + 4f;
            var senderConn = netIdentity != null ? netIdentity.connectionToClient : null;
            foreach (var conn in NetworkServer.connections.Values)
            {
                if (conn == null || conn == senderConn || conn.identity == null) continue;
                if (Vector3.Distance(transform.position, conn.identity.transform.position) <= relayRange)
                {
                    TargetReceiveVoice(conn, pcmData, sampleRate);
                }
            }
        }

        [TargetRpc(channel = Channels.Unreliable)]
        private void TargetReceiveVoice(NetworkConnectionToClient target, byte[] pcmData, int sampleRate)
        {
            if (SafeIsLocalPlayer) return;
            ReceiveVoicePacket(pcmData, sampleRate);
        }
        #endregion

        private void ReceiveVoicePacket(byte[] pcmData, int sampleRate)
        {
            float[] samples = Pcm16ToFloat(pcmData);
            if (samples == null || samples.Length == 0) return;

            remoteSampleRate = sampleRate;

            lock (ringLock)
            {
                bool wasSilent = (Time.time - lastVoiceReceivedTime > 0.35f);
                if (wasSilent)
                {
                    playbackPosition = writeIndex;
                }

                for (int i = 0; i < samples.Length; i++)
                {
                    ringBuffer[writeIndex] = samples[i];
                    writeIndex = (writeIndex + 1) % RingBufferSize;
                }
            }

            lastVoiceReceivedTime = Time.time;

            if (spatialAudioSource != null)
            {
                spatialAudioSource.mute = false;
                if (!spatialAudioSource.isPlaying)
                {
                    spatialAudioSource.Play();
                }
            }
        }

        /// <summary>
        /// Dipanggil oleh VoiceAudioEmitter child object untuk mengalirkan suara ke AudioSource 3D secara real-time.
        /// </summary>
        internal void ProcessAudioFilterRead(float[] data, int channels)
        {
            if (isLocalPlayerCached && !loopbackSelfAudio)
            {
                for (int i = 0; i < data.Length; i++) data[i] = 0f;
                return;
            }

            int outputRate = cachedOutputSampleRate > 0 ? cachedOutputSampleRate : 48000;
            float resampleRatio = (float)remoteSampleRate / outputRate;

            lock (ringLock)
            {
                int currentPos = (int)playbackPosition % RingBufferSize;
                int buffered = (writeIndex >= currentPos)
                    ? (writeIndex - currentPos)
                    : (RingBufferSize - currentPos + writeIndex);

                // Jika audio hening > 0.35 detik, buffer hampir kosong, atau di luar jangkauan suara
                float gain = isLocalPlayerCached ? 1f : currentRemoteVoiceGain;
                if (buffered < 64 || isVoiceStale || gain <= 0.001f)
                {
                    for (int i = 0; i < data.Length; i++) data[i] = 0f;
                    return;
                }

                // Kompensasi latensi: jika tertumpuk lebih dari 0.2 detik, percepat playback
                if (buffered > 9600)
                {
                    playbackPosition = (writeIndex - 3200 + RingBufferSize) % RingBufferSize;
                }

                for (int i = 0; i < data.Length; i += channels)
                {
                    int curIdx = (int)playbackPosition % RingBufferSize;
                    int nextIdx = (curIdx + 1) % RingBufferSize;
                    float frac = playbackPosition - (int)playbackPosition;

                    float sample = Mathf.Lerp(ringBuffer[curIdx], ringBuffer[nextIdx], frac) * gain;

                    for (int c = 0; c < channels; c++)
                    {
                        data[i + c] = sample;
                    }

                    playbackPosition += resampleRatio;
                    if (playbackPosition >= RingBufferSize)
                    {
                        playbackPosition -= RingBufferSize;
                    }
                }
            }
        }

        #region Audio Resampling & Conversion Helpers
        private static float[] Downsample(float[] input, int srcRate, int dstRate)
        {
            if (srcRate == dstRate || input.Length == 0) return input;
            int dstLength = (int)((long)input.Length * dstRate / srcRate);
            if (dstLength <= 0) return new float[0];

            float[] output = new float[dstLength];
            float ratio = (float)srcRate / dstRate;
            for (int i = 0; i < dstLength; i++)
            {
                float srcIndex = i * ratio;
                int idx = (int)srcIndex;
                int next = Mathf.Min(idx + 1, input.Length - 1);
                float frac = srcIndex - idx;
                output[i] = Mathf.Lerp(input[idx], input[next], frac);
            }
            return output;
        }

        private static byte[] FloatToPcm16(float[] samples)
        {
            byte[] bytes = new byte[samples.Length * 2];
            for (int i = 0; i < samples.Length; i++)
            {
                short val = (short)Mathf.Clamp(samples[i] * 32767f, -32768f, 32767f);
                bytes[i * 2] = (byte)(val & 0xFF);
                bytes[i * 2 + 1] = (byte)((val >> 8) & 0xFF);
            }
            return bytes;
        }

        private static float[] Pcm16ToFloat(byte[] bytes)
        {
            int sampleCount = bytes.Length / 2;
            float[] floats = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                short val = (short)(bytes[i * 2] | (bytes[i * 2 + 1] << 8));
                floats[i] = val / 32768f;
            }
            return floats;
        }
        #endregion

        #region Visual Overhead Indicator (Di atas kepala pemain)
        private void CreateOverheadIndicator()
        {
            if (overheadVoiceIndicator != null) return;
            overheadVoiceIndicator = new GameObject("OverheadVoiceIndicator");
            overheadVoiceIndicator.transform.SetParent(transform, false);
            overheadVoiceIndicator.transform.localPosition = new Vector3(0f, 2.45f, 0f);
            overheadVoiceIndicator.transform.localScale = new Vector3(0.70f, 0.70f, 0.70f);

            overheadVoiceRenderer = overheadVoiceIndicator.AddComponent<SpriteRenderer>();
            overheadVoiceRenderer.sprite = GetSpeakerSprite();
            // Shader Sprites/Default yang unlit agar logo sound berpendar terang di malam hari
            var unlitMat = new Material(Shader.Find("Sprites/Default"));
            overheadVoiceRenderer.material = unlitMat;
            overheadVoiceRenderer.color = new Color(0f, 1f, 0.65f, 1f); // Neon green
            overheadVoiceRenderer.sortingOrder = 100;

            overheadVoiceIndicator.SetActive(false);
        }

        private void UpdateOverheadVisuals(bool isTalking)
        {
            if (overheadVoiceIndicator != null)
            {
                if (overheadVoiceIndicator.activeSelf != isTalking)
                {
                    overheadVoiceIndicator.SetActive(isTalking);
                }

                if (isTalking)
                {
                    overheadVoiceIndicator.transform.localPosition = new Vector3(0f, 2.45f, 0f);
                    float pulse = 0.70f + Mathf.PingPong(Time.time * 2.5f, 0.10f);
                    overheadVoiceIndicator.transform.localScale = new Vector3(pulse, pulse, pulse);

                    Camera cam = Camera.main;
                    if (cam == null) cam = FindObjectOfType<Camera>();
                    if (cam != null)
                    {
                        // Billboard murni: selalu sejajar datar sempurna dengan layar kamera
                        overheadVoiceIndicator.transform.rotation = cam.transform.rotation;
                    }
                }
            }
        }
        #endregion

        #region Local Voice Indicator HUD (Kanan Bawah sejajar Bar Darah)
        private void BuildLocalVoiceHUD()
        {
            if (localVoiceHudRoot != null) return;

            Canvas targetCanvas = null;
            var healthUi = FindObjectOfType<Pucaci.UI.HealthUI>();
            if (healthUi != null)
            {
                targetCanvas = healthUi.GetComponentInParent<Canvas>();
            }
            if (targetCanvas == null)
            {
                var hudObj = new GameObject("VoiceIndicatorCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                targetCanvas = hudObj.GetComponent<Canvas>();
                targetCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                targetCanvas.sortingOrder = 50;
                var scaler = hudObj.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }

            // Panel kecil di kanan bawah sejajar dengan HealthBarPanel (y = 16)
            localVoiceHudRoot = new GameObject("VoiceIndicatorBadge", typeof(RectTransform), typeof(Image), typeof(Button));
            localVoiceHudRoot.transform.SetParent(targetCanvas.transform, false);

            var rt = localVoiceHudRoot.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-32f, 16f);
            rt.sizeDelta = new Vector2(144f, 34f);

            localVoiceHudBg = localVoiceHudRoot.GetComponent<Image>();
            localVoiceHudBg.color = new Color(0.07f, 0.09f, 0.12f, 0.85f);

            var btn = localVoiceHudRoot.GetComponent<Button>();
            btn.onClick.AddListener(ToggleVoice);

            // Ikon speaker
            var iconObj = new GameObject("VoiceIcon", typeof(RectTransform), typeof(Image));
            iconObj.transform.SetParent(localVoiceHudRoot.transform, false);
            var iconRt = iconObj.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0f, 0.5f);
            iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.pivot = new Vector2(0f, 0.5f);
            iconRt.anchoredPosition = new Vector2(8f, 0f);
            iconRt.sizeDelta = new Vector2(20f, 20f);
            localVoiceHudIcon = iconObj.GetComponent<Image>();
            localVoiceHudIcon.sprite = GetSpeakerSprite();
            localVoiceHudIcon.preserveAspect = true;

            // Teks status "MIC [V]" / "MUTE [V]"
            var lblObj = new GameObject("VoiceLabel", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
            lblObj.transform.SetParent(localVoiceHudRoot.transform, false);
            var lblRt = lblObj.GetComponent<RectTransform>();
            lblRt.anchorMin = new Vector2(0f, 0f);
            lblRt.anchorMax = new Vector2(1f, 1f);
            lblRt.offsetMin = new Vector2(32f, 4f);
            lblRt.offsetMax = new Vector2(-8f, -2f);
            localVoiceHudLabel = lblObj.GetComponent<TMPro.TextMeshProUGUI>();
            localVoiceHudLabel.fontSize = 12f;
            localVoiceHudLabel.fontStyle = TMPro.FontStyles.Bold;
            localVoiceHudLabel.enableWordWrapping = false;
            localVoiceHudLabel.alignment = TMPro.TextAlignmentOptions.Left;

            // Garis level suara tipis di bagian bawah badge
            var lvlBgObj = new GameObject("LevelBg", typeof(RectTransform), typeof(Image));
            lvlBgObj.transform.SetParent(localVoiceHudRoot.transform, false);
            var lvlBgRt = lvlBgObj.GetComponent<RectTransform>();
            lvlBgRt.anchorMin = new Vector2(0f, 0f);
            lvlBgRt.anchorMax = new Vector2(1f, 0f);
            lvlBgRt.pivot = new Vector2(0.5f, 0f);
            lvlBgRt.anchoredPosition = new Vector2(0f, 0f);
            lvlBgRt.sizeDelta = new Vector2(0f, 3f);
            lvlBgObj.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);

            var lvlFillObj = new GameObject("LevelFill", typeof(RectTransform), typeof(Image));
            lvlFillObj.transform.SetParent(lvlBgObj.transform, false);
            var lvlFillRt = lvlFillObj.GetComponent<RectTransform>();
            lvlFillRt.anchorMin = new Vector2(0f, 0f);
            lvlFillRt.anchorMax = new Vector2(0f, 1f);
            lvlFillRt.offsetMin = Vector2.zero;
            lvlFillRt.offsetMax = Vector2.zero;
            localVoiceHudLevelFill = lvlFillObj.GetComponent<Image>();
            localVoiceHudLevelFill.color = new Color(0.15f, 0.95f, 0.55f, 1f);
        }

        private void UpdateLocalVoiceHUD()
        {
            if (localVoiceHudRoot == null) return;

            bool active = IsSpeaking;
            if (localVoiceHudIcon != null)
            {
                localVoiceHudIcon.color = active
                    ? new Color(0.18f, 0.96f, 0.58f, 1f)
                    : new Color(0.90f, 0.30f, 0.32f, 0.85f);
            }
            if (localVoiceHudLabel != null)
            {
                localVoiceHudLabel.text = active ? "VOICE [V]" : "MUTE [V]";
                localVoiceHudLabel.color = active
                    ? new Color(0.88f, 1f, 0.94f, 1f)
                    : new Color(0.75f, 0.75f, 0.78f, 0.85f);
            }
            if (localVoiceHudBg != null)
            {
                localVoiceHudBg.color = active
                    ? new Color(0.06f, 0.14f, 0.11f, 0.88f)
                    : new Color(0.10f, 0.08f, 0.09f, 0.82f);
            }
            if (localVoiceHudLevelFill != null)
            {
                float norm = active ? Mathf.Clamp01(CurrentMicLevel * 8f) : 0f;
                var rt = localVoiceHudLevelFill.rectTransform;
                rt.anchorMax = new Vector2(Mathf.Lerp(rt.anchorMax.x, norm, Time.deltaTime * 16f), 1f);
            }
        }
        #endregion

        private void OnDestroy()
        {
            if (localVoiceHudRoot != null)
            {
                Destroy(localVoiceHudRoot);
            }
            if (micClip != null && !string.IsNullOrEmpty(activeMicDevice))
            {
                if (Microphone.IsRecording(activeMicDevice))
                {
                    Microphone.End(activeMicDevice);
                }
            }
        }
    }

    /// <summary>
    /// Komponen audio emitter khusus pada child GameObject agar OnAudioFilterRead
    /// terikat secara eksklusif ke spatialAudioSource tanpa bentrok dengan AudioSource lain pada root player.
    /// </summary>
    public class VoiceAudioEmitter : MonoBehaviour
    {
        private ProximityVoiceChat owner;

        public void Initialize(ProximityVoiceChat voiceChat)
        {
            owner = voiceChat;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (owner != null)
            {
                owner.ProcessAudioFilterRead(data, channels);
            }
            else
            {
                for (int i = 0; i < data.Length; i++) data[i] = 0f;
            }
        }
    }
}
