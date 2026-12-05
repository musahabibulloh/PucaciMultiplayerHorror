using Mirror;
using UnityEngine;
using Pucaci.Player;

namespace Pucaci.Network
{
    [DisallowMultipleComponent]
    public class PlayerNetworkSetup : NetworkBehaviour
    {
        [Header("Components to isolate")]
        [SerializeField] private PlayerCharacterController characterController;
        [SerializeField] private CharacterController unityCharacterController;
        [SerializeField] private GameObject cameraRoot;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private AudioListener audioListener;
        [SerializeField] private SkinnedMeshRenderer characterRenderer;
        [SerializeField] private SpectatorController spectatorController;

        [Header("Name Tag (Billboard Overhead)")]
        [SerializeField] private GameObject nameTagObject;
        [SerializeField] private TextMesh nameTagText;

        private Vector3 lastRemotePosition;
        private bool hasRecordedRemotePos = false;

        [SyncVar]
        private bool netIsGrounded = true;
        private bool lastSentGrounded = true;
        private float remoteJumpAirTimer = 0f;
        private float remoteAirborneElapsed = 0f;
        private float remoteVerticalStillTime = 0f;

        [SyncVar(hook = nameof(OnNetSlideChanged))]
        private bool netIsSliding = false;

        [SyncVar(hook = nameof(OnNetFlashlightChanged))]
        private bool netFlashlightOn = true;

        [SyncVar]
        private float netAimPitch = 0f;
        private float lastSentAimPitch = 0f;
        private float nextAimPitchSendTime = 0f;

        private static bool showSyncDebugOverlay = false;

        public void NotifyLocalFlashlightState(bool on)
        {
            if (isLocalPlayer && NetworkClient.active)
            {
                CmdSetFlashlightState(on);
            }
        }

        [Command]
        private void CmdSetFlashlightState(bool on)
        {
            netFlashlightOn = on;
        }

        [Command(channel = Channels.Unreliable)]
        private void CmdSetAimPitch(float pitch)
        {
            netAimPitch = Mathf.Clamp(pitch, -85f, 85f);
        }

        private void OnNetFlashlightChanged(bool oldVal, bool newVal)
        {
            if (!isLocalPlayer)
            {
                GetComponent<FlashlightController>()?.ApplyNetworkFlashlightState(newVal);
            }
        }

        public void NotifyLocalSlide(bool sliding)
        {
            if (isLocalPlayer && NetworkClient.active)
            {
                CmdSetSliding(sliding);
            }
        }

        [Command]
        private void CmdSetSliding(bool sliding)
        {
            netIsSliding = sliding;
        }

        private void OnNetSlideChanged(bool oldVal, bool newVal)
        {
            if (!isLocalPlayer && characterController != null)
            {
                characterController.PlayRemoteSlideAnimation(newVal);
            }
        }

        public void NotifyLocalJump()
        {
            if (isLocalPlayer && NetworkClient.active)
            {
                lastSentGrounded = false;
                CmdNotifyJump();
            }
        }

        [Command]
        private void CmdNotifyJump()
        {
            netIsGrounded = false;
            RpcNotifyJump();
        }

        [ClientRpc(includeOwner = false)]
        private void RpcNotifyJump()
        {
            if (remoteJumpAirTimer > 0.1f) return;
            remoteJumpAirTimer = 0.85f;
            remoteAirborneElapsed = 0f;
            remoteVerticalStillTime = 0f;
            if (characterController != null)
            {
                characterController.PlayRemoteJumpAnimation();
            }
        }

        [Command]
        private void CmdSetGrounded(bool grounded)
        {
            netIsGrounded = grounded;
        }

        private void Awake()
        {
            if (characterController == null)
            {
                characterController = GetComponent<PlayerCharacterController>();
            }

            if (unityCharacterController == null)
            {
                unityCharacterController = GetComponent<CharacterController>();
            }

            // Inisialisasi CapsuleCollider fisik tubuh (untuk blocking collision antar pemain di multiplayer)
            var bodyCol = GetComponent<CapsuleCollider>();
            if (bodyCol == null)
            {
                bodyCol = gameObject.AddComponent<CapsuleCollider>();
            }
            if (bodyCol != null && unityCharacterController != null)
            {
                bodyCol.height = unityCharacterController.height;
                bodyCol.radius = unityCharacterController.radius;
                bodyCol.center = unityCharacterController.center;
                bodyCol.isTrigger = false;
                bodyCol.enabled = false;
            }

            if (cameraRoot == null)
            {
                Transform camRootTransform = transform.Find("CameraRoot");
                if (camRootTransform != null)
                {
                    cameraRoot = camRootTransform.gameObject;
                }
            }

            if (playerCamera == null && cameraRoot != null)
            {
                playerCamera = cameraRoot.GetComponentInChildren<Camera>(true);
            }

            if (audioListener == null && cameraRoot != null)
            {
                audioListener = cameraRoot.GetComponentInChildren<AudioListener>(true);
            }

            if (characterRenderer == null)
            {
                characterRenderer = GetComponentInChildren<SkinnedMeshRenderer>();
            }

            if (spectatorController == null)
            {
                spectatorController = GetComponent<SpectatorController>();
            }

            // Pastikan komponen Proximity Voice Chat terpasang di setiap karakter
            if (GetComponent<ProximityVoiceChat>() == null)
            {
                gameObject.AddComponent<ProximityVoiceChat>();
            }

            // Pastikan komponen Inventory terpasang di setiap karakter
            if (GetComponent<Pucaci.Inventory.PlayerInventory>() == null)
            {
                gameObject.AddComponent<Pucaci.Inventory.PlayerInventory>();
            }
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();

            // Aktifkan kontrol, CharacterController, kamera, dan audio listener untuk pemain lokal
            if (unityCharacterController != null)
            {
                unityCharacterController.enabled = true;
            }

            // Pada pemain lokal, matikan CapsuleCollider agar tidak ganda dengan CharacterController lokal
            var localBodyCol = GetComponent<CapsuleCollider>();
            if (localBodyCol != null)
            {
                localBodyCol.enabled = false;
            }

            if (characterController != null)
            {
                characterController.enabled = true;
            }

            if (cameraRoot != null)
            {
                cameraRoot.SetActive(true);
            }

            if (playerCamera != null)
            {
                playerCamera.enabled = true;
                playerCamera.gameObject.SetActive(true);
            }

            if (audioListener != null)
            {
                audioListener.enabled = true;
            }

            // Inisialisasi sistem spectator untuk pemain lokal jika sewaktu-waktu mati
            if (spectatorController == null)
            {
                spectatorController = gameObject.AddComponent<SpectatorController>();
            }
            if (spectatorController != null)
            {
                spectatorController.Initialize(cameraRoot != null ? cameraRoot.transform : null, playerCamera);
            }

            var health = GetComponent<PlayerHealth>();
            if (health != null)
            {
                health.OnDeathEvent += HandleLocalPlayerDeath;
                health.OnReviveEvent += HandleLocalPlayerRevive;
            }

            // Matikan SceneCamera / LobbyCamera jika ada di scene agar kamera beralih ke karakter lokal
            var sceneCam = GameObject.Find("SceneCamera");
            if (sceneCam != null)
            {
                sceneCam.SetActive(false);
            }

            // Sembunyikan name tag di atas kepala diri sendiri
            if (nameTagObject != null)
            {
                nameTagObject.SetActive(false);
            }

            // Daftarkan ke MinimapController jika ada
            if (Pucaci.UI.MinimapController.Instance != null)
            {
                Pucaci.UI.MinimapController.Instance.SetTarget(transform);
            }

            // Daftarkan ke StaminaUI jika ada
            if (Pucaci.UI.StaminaUI.Instance != null && characterController != null)
            {
                Pucaci.UI.StaminaUI.Instance.SetTarget(characterController);
            }

            // Daftarkan ke HealthUI jika ada
            if (Pucaci.UI.HealthUI.Instance != null && TryGetComponent<Pucaci.Player.PlayerHealth>(out var localHealth))
            {
                Pucaci.UI.HealthUI.Instance.SetTarget(localHealth);
            }

            // Inisialisasi PlayerInventoryUI untuk pemain lokal jika belum ada di scene
            if (FindObjectOfType<Pucaci.UI.PlayerInventoryUI>() == null)
            {
                var uiObj = new GameObject("PlayerInventoryUI");
                var ui = uiObj.AddComponent<Pucaci.UI.PlayerInventoryUI>();
                var inv = GetComponent<Pucaci.Inventory.PlayerInventory>();
                if (inv != null) ui.SetTargetInventory(inv);
            }

            // Pastikan ChokeHUDUI selalu aktif untuk efek layar gelap saat dicekik & flash merah serangan
            if (FindObjectOfType<Pucaci.UI.ChokeHUDUI>() == null)
            {
                Canvas hudCanvas = FindObjectOfType<Canvas>();
                if (hudCanvas != null)
                {
                    var chokeHudObj = new GameObject("ChokeHUDUI", typeof(RectTransform), typeof(CanvasGroup));
                    chokeHudObj.transform.SetParent(hudCanvas.transform, false);
                    chokeHudObj.AddComponent<Pucaci.UI.ChokeHUDUI>();
                }
            }
        }

        private void HandleLocalPlayerDeath()
        {
            if (isLocalPlayer && spectatorController != null)
            {
                var rm = GetComponent<Pucaci.Player.PlayerRoleManager>();
                if (rm != null && rm.IsImpostor)
                {
                    spectatorController.StartSelfCorpseSpectating();
                }
                else
                {
                    spectatorController.StartSpectating();
                }
            }
        }

        private void HandleLocalPlayerRevive()
        {
            if (isLocalPlayer && spectatorController != null)
            {
                spectatorController.StopSpectating();
            }
        }

        private void OnDestroy()
        {
            var health = GetComponent<PlayerHealth>();
            if (health != null)
            {
                health.OnDeathEvent -= HandleLocalPlayerDeath;
                health.OnReviveEvent -= HandleLocalPlayerRevive;
            }

            if (isLocalPlayer)
            {
                var sceneCam = GameObject.Find("SceneCamera");
                if (sceneCam != null)
                {
                    sceneCam.SetActive(true);
                }
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            if (!isLocalPlayer)
            {
                DisableNonLocalComponents();
            }
        }

        private void Start()
        {
            if (!isLocalPlayer)
            {
                DisableNonLocalComponents();
            }
        }

        private void DisableNonLocalComponents()
        {
            // Matikan pergerakan lokal dan pembacaan input
            if (characterController != null)
            {
                characterController.EnsureRemoteHierarchyInitialized();
                characterController.enabled = false;
            }
            GetComponent<FlashlightController>()?.ApplyNetworkFlashlightState(netFlashlightOn);

            // Matikan CharacterController bawaan Unity agar NetworkTransform dapat memindahkan objek secara mulus tanpa tahanan fisika
            if (unityCharacterController == null)
            {
                unityCharacterController = GetComponent<CharacterController>();
            }

            // Pada remote player, aktifkan CapsuleCollider solid agar pemain lokal tidak bisa menembus tubuh pemain lain
            var remoteBodyCol = GetComponent<CapsuleCollider>();
            if (remoteBodyCol == null)
            {
                remoteBodyCol = gameObject.AddComponent<CapsuleCollider>();
            }
            if (remoteBodyCol != null && unityCharacterController != null)
            {
                remoteBodyCol.height = unityCharacterController.height;
                remoteBodyCol.radius = unityCharacterController.radius;
                remoteBodyCol.center = unityCharacterController.center;
                remoteBodyCol.isTrigger = false;
                remoteBodyCol.enabled = true;
            }
            if (unityCharacterController != null)
            {
                unityCharacterController.enabled = false;
            }

            // Matikan kamera dan audio listener untuk mencegah bentrok dan duplikat
            if (playerCamera != null)
            {
                playerCamera.enabled = false;
                playerCamera.gameObject.SetActive(false);
            }

            if (audioListener != null)
            {
                audioListener.enabled = false;
            }

            if (cameraRoot != null)
            {
                cameraRoot.SetActive(false);
            }

            // Pastikan mesh karakter terlihat oleh pemain lain (ShadowCastingMode.On)
            if (characterRenderer != null)
            {
                characterRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }

            // Inisialisasi name tag jika belum ada
            bool isLocal = false;
            try { isLocal = isLocalPlayer; } catch { isLocal = true; }
            bool matchStarted = (PucaciNetworkManager.singleton != null && PucaciNetworkManager.singleton.IsMatchStarted);

            if (nameTagObject != null)
            {
                nameTagObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (isLocalPlayer)
            {
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.f9Key.wasPressedThisFrame)
                {
                    showSyncDebugOverlay = !showSyncDebugOverlay;
                }
#endif
                if (characterController != null && NetworkClient.active)
                {
                    bool groundedNow = characterController.IsGrounded;
                    if (groundedNow != lastSentGrounded)
                    {
                        lastSentGrounded = groundedNow;
                        CmdSetGrounded(groundedNow);
                    }

                    if (cameraRoot != null && Time.time >= nextAimPitchSendTime)
                    {
                        float pitch = cameraRoot.transform.localEulerAngles.x;
                        if (pitch > 180f) pitch -= 360f;
                        if (Mathf.Abs(pitch - lastSentAimPitch) > 1.5f)
                        {
                            lastSentAimPitch = pitch;
                            nextAimPitchSendTime = Time.time + 0.06f;
                            CmdSetAimPitch(pitch);
                        }
                    }
                }
                return;
            }

            // Untuk karakter pemain lain di layar kita:
            // Hitung kecepatan dan translasi gerak nyata dari NetworkTransform
            // lalu update animasi (jalan/lari/idle/mundur/strafe/lompat) secara mulus
            if (!isLocalPlayer)
            {
                if (remoteJumpAirTimer > 0f)
                {
                    remoteJumpAirTimer = Mathf.Max(0f, remoteJumpAirTimer - Time.deltaTime);
                }

                if (characterController != null && characterController.IsDead)
                {
                    return;
                }

                if (!hasRecordedRemotePos)
                {
                    lastRemotePosition = transform.position;
                    hasRecordedRemotePos = true;
                    return;
                }

                Vector3 delta = transform.position - lastRemotePosition;
                lastRemotePosition = transform.position;

                if (characterController != null)
                {
                    bool rawAirborne = !netIsGrounded || remoteJumpAirTimer > 0f;
                    if (rawAirborne)
                    {
                        remoteAirborneElapsed += Time.deltaTime;
                        if (Mathf.Abs(delta.y) < 0.004f)
                        {
                            remoteVerticalStillTime += Time.deltaTime;
                        }
                        else
                        {
                            remoteVerticalStillTime = 0f;
                        }
                    }
                    else
                    {
                        remoteAirborneElapsed = 0f;
                        remoteVerticalStillTime = 0f;
                    }

                    // Cegah pose lompat membeku di udara saat mendarat di pohon/pagar/lereng
                    bool remoteGrounded = !rawAirborne || remoteVerticalStillTime > 0.22f || remoteAirborneElapsed > 1.15f;
                    characterController.UpdateRemoteMovement(delta, Time.deltaTime, remoteGrounded, netIsSliding);
                    if (characterController.IsMaintainingSesajenSit)
                    {
                        characterController.MaintainSesajenSittingLoop();
                    }
                }
            }
        }

        private void CreateOverheadNameTag()
        {
            // Penamaan karakter di atas kepala dinonaktifkan sepenuhnya di dalam game
            if (nameTagObject != null) nameTagObject.SetActive(false);
        }

        private void LateUpdate()
        {
            bool isLocal = false;
            try { isLocal = isLocalPlayer; } catch { isLocal = true; }

            if (!isLocal && characterController != null)
            {
                // Terapkan pitch pandangan owner ke cameraRoot remote agar arah senter & tangan mengikuti owner
                if (cameraRoot != null)
                {
                    Quaternion targetPitch = Quaternion.Euler(netAimPitch, 0f, 0f);
                    cameraRoot.transform.localRotation = Quaternion.Slerp(cameraRoot.transform.localRotation, targetPitch, Time.deltaTime * 18f);
                }

                // Biarkan NetworkTransformReliable menjadi satu-satunya pengatur posisi Y agar kaki tidak masuk tanah/bertarung dengan interpolasi
                characterController.LockRemoteModelAndHipsLateUpdate();
            }

            // Pastikan label nama pemain lain selalu menghadap kamera aktif
            bool matchStarted = (PucaciNetworkManager.singleton != null && PucaciNetworkManager.singleton.IsMatchStarted);
            bool isOffline = (!NetworkClient.active && !NetworkServer.active);

            if (isLocal || matchStarted || isOffline)
            {
                if (nameTagObject != null && nameTagObject.activeSelf)
                {
                    nameTagObject.SetActive(false);
                }
                return;
            }

            if (nameTagObject != null && nameTagObject.activeSelf)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Vector3 lookDir = nameTagObject.transform.position - cam.transform.position;
                    if (lookDir.sqrMagnitude > 0.001f)
                    {
                        nameTagObject.transform.rotation = Quaternion.LookRotation(lookDir);
                    }
                }
            }
        }

        public void HideNameTag()
        {
            if (nameTagObject != null)
            {
                nameTagObject.SetActive(false);
            }
        }

        private void OnGUI()
        {
            if (!showSyncDebugOverlay || !isLocalPlayer) return;

            var all = FindObjectsOfType<PlayerNetworkSetup>();
            GUILayout.BeginArea(new Rect(14, 140, 440, 260), GUI.skin.box);
            GUILayout.Label($"[SyncDebug F9] SendRate={NetworkServer.sendRate} BufferMult={PucaciNetworkManager.singleton?.snapshotSettings.bufferTimeMultiplier}");
            foreach (var p in all)
            {
                if (p == null) continue;
                var fc = p.GetComponent<FlashlightController>();
                string tag = p.isLocalPlayer ? "OWNER" : "REMOTE";
                GUILayout.Label($"{tag} netId={p.netId} pos={p.transform.position:F2} grounded={p.netIsGrounded} light={p.netFlashlightOn}/{(fc != null && fc.IsFlashlightOn)} pitch={p.netAimPitch:F1}");
            }
            GUILayout.EndArea();
        }

        public void UpdateNameTagText(string newText)
        {
            if (nameTagObject != null)
            {
                nameTagObject.SetActive(false);
            }
        }

        public void UpdateNameTag(string newText) => UpdateNameTagText(newText);

        public void SetupRenderer(SkinnedMeshRenderer newRenderer)
        {
            characterRenderer = newRenderer;
            if (characterRenderer != null)
            {
                bool isLocal = false;
                try
                {
                    isLocal = isLocalPlayer;
                }
                catch
                {
                    isLocal = true;
                }

                if (!isLocal)
                {
                    var allRenderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    foreach (var r in allRenderers)
                    {
                        if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    }
                }
            }
        }
    }
}
