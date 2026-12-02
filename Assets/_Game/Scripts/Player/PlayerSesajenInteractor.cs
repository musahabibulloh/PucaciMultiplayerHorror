using UnityEngine;
using Mirror;
using Pucaci.Gameplay;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Pucaci.Player
{
    public enum SesajenInteractionMode
    {
        None = 0,
        Destroy = 1,
        Repair = 2,
        BlockedMustBeHuman = 3,
        BlockedGameNotStarted = 4
    }

    /// <summary>
    /// Menangani interaksi sesajen:
    /// 1. Survivor: Mendekati dan menghancurkan sesajen yang masih utuh.
    /// 2. Impostor (Wujud Manusia): 
    ///    - BISA MENGHANCURKAN sesajen utuh (sebagai tipu daya/kamuflase agar teman setim bingung mencari impostor).
    ///    - BISA MEMPERBAIKI sesajen yang hancur.
    /// 3. Impostor (Wujud Kuntilanak): Dilarang memperbaiki sesajen (harus bertransformasi jadi manusia).
    /// </summary>
    public class PlayerSesajenInteractor : NetworkBehaviour
    {
        [Header("Settings")]
        [Tooltip("Jarak maksimal interaksi mata ke sesajen (meter)")]
        [SerializeField] private float interactRange = 2.8f;

        [Tooltip("Layer mask untuk mendeteksi sesajen")]
        [SerializeField] private LayerMask sesajenLayers = ~0;

        [Header("Process SFX")]
        [Tooltip("SFX yang berputar selama proses menghancurkan/memperbaiki sesajen")]
        [SerializeField] private AudioClip processSfxClip;
        [Range(0f, 1f)]
        [SerializeField] private float processSfxVolume = 0.6f;

        private AudioSource processAudioSource;
        private CharacterModelManager modelManager;
        private PlayerRoleManager roleManager;
        private PlayerCharacterController characterController;
        private Camera playerCamera;
        private SesajenItem currentAimSesajen;

        private SesajenInteractionMode currentMode = SesajenInteractionMode.None;
        private bool isInteracting = false;
        private bool isPlayingDestroyAnim = false;
        private bool requireReleaseBeforeRetry = false;
        private float failedMessageTimer = 0f;
        private Vector3 interactionStartPosition;
        private float interactionTimer = 0f;

        public SesajenItem CurrentAimSesajen => currentAimSesajen;
        public SesajenInteractionMode CurrentMode => currentMode;
        public bool IsInteracting => isInteracting;
        public bool HasFailedInteraction => failedMessageTimer > 0f || requireReleaseBeforeRetry;

        public float InteractionProgress
        {
            get
            {
                if (currentAimSesajen == null) return 0f;
                float duration = (currentMode == SesajenInteractionMode.Repair)
                    ? currentAimSesajen.RepairTime
                    : currentAimSesajen.DestructionTime;
                return duration > 0f ? Mathf.Clamp01(interactionTimer / duration) : 0f;
            }
        }

        private void Awake()
        {
            modelManager = GetComponent<CharacterModelManager>();
            roleManager = GetComponent<PlayerRoleManager>();
            characterController = GetComponent<PlayerCharacterController>();
            SetupProcessAudio();
        }

        private void SetupProcessAudio()
        {
            if (processAudioSource == null)
            {
                processAudioSource = gameObject.AddComponent<AudioSource>();
                processAudioSource.playOnAwake = false;
                processAudioSource.loop = true;
                processAudioSource.spatialBlend = 0.6f;
                processAudioSource.minDistance = 2.5f;
                processAudioSource.maxDistance = 22.0f;
                processAudioSource.volume = processSfxVolume;
            }

            if (processSfxClip == null)
            {
                processSfxClip = Resources.Load<AudioClip>("Audio/Sesajen_Process");
            }
        }

        private void SetProcessAudioPlaying(bool play)
        {
            if (processAudioSource == null || processSfxClip == null)
            {
                SetupProcessAudio();
            }

            if (processAudioSource == null) return;

            if (play)
            {
                if (processSfxClip != null)
                {
                    processAudioSource.clip = processSfxClip;
                    processAudioSource.volume = processSfxVolume;
                    if (!processAudioSource.isPlaying)
                    {
                        processAudioSource.Play();
                    }
                }
            }
            else
            {
                if (processAudioSource.isPlaying)
                {
                    processAudioSource.Stop();
                }
            }
        }

        private void Start()
        {
            FindPlayerCamera();
        }

        private void FindPlayerCamera()
        {
            if (playerCamera != null) return;
            playerCamera = GetComponentInChildren<Camera>(true);
            if (playerCamera == null)
            {
                playerCamera = Camera.main;
            }
        }

        private void Update()
        {
            // Hanya aktif untuk pemain lokal
            bool isLocal = true;
            if (netIdentity != null && (NetworkClient.active || NetworkServer.active))
            {
                try { isLocal = isLocalPlayer; } catch { isLocal = true; }
            }
            if (!isLocal) return;

            if (failedMessageTimer > 0f)
            {
                failedMessageTimer = Mathf.Max(0f, failedMessageTimer - Time.deltaTime);
            }

            if (playerCamera == null)
            {
                FindPlayerCamera();
                if (playerCamera == null) return;
            }

            DetectSesajenInCrosshair();
            HandleInteractionInput();
        }

        private void DetectSesajenInCrosshair()
        {
            SesajenItem detected = null;

            Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
            if (Physics.Raycast(ray, out RaycastHit hit, interactRange, sesajenLayers, QueryTriggerInteraction.Collide))
            {
                var sesajen = hit.collider.GetComponentInParent<SesajenItem>();
                if (sesajen != null)
                {
                    detected = sesajen;
                }
            }

            // Fallback: deteksi lingkaran jika raycast tipis luput
            if (detected == null)
            {
                Collider[] overlaps = Physics.OverlapSphere(transform.position + transform.forward * 1.0f + Vector3.up * 0.4f, 1.4f, sesajenLayers, QueryTriggerInteraction.Collide);
                foreach (var col in overlaps)
                {
                    var sesajen = col.GetComponentInParent<SesajenItem>();
                    if (sesajen != null)
                    {
                        detected = sesajen;
                        break;
                    }
                }
            }

            if (detected == null)
            {
                ResetInteraction();
                currentAimSesajen = null;
                currentMode = SesajenInteractionMode.None;
                return;
            }

            currentAimSesajen = detected;
            EvaluateInteractionMode();
        }

        public static bool IsMatchStarted()
        {
            if (Pucaci.Network.PucaciNetworkManager.singleton != null)
            {
                return Pucaci.Network.PucaciNetworkManager.singleton.IsMatchStarted;
            }
            if (!NetworkClient.active && !NetworkServer.active)
            {
                return true;
            }
            return false;
        }

        private void EvaluateInteractionMode()
        {
            if (currentAimSesajen == null)
            {
                currentMode = SesajenInteractionMode.None;
                return;
            }

            // Sesajen hanya bisa dihancurkan saat game dimulai
            if (!IsMatchStarted())
            {
                currentMode = SesajenInteractionMode.BlockedGameNotStarted;
                return;
            }

            if (roleManager == null) roleManager = GetComponent<PlayerRoleManager>();
            bool isImpostor = (roleManager != null && roleManager.IsImpostor);
            bool isHumanForm = (roleManager != null && roleManager.IsHumanForm);

            if (!isImpostor)
            {
                // SURVIVOR: Hanya bisa menghancurkan sesajen yang belum hancur
                if (!currentAimSesajen.IsDestroyed)
                {
                    currentMode = SesajenInteractionMode.Destroy;
                }
                else
                {
                    currentMode = SesajenInteractionMode.None;
                }
            }
            else
            {
                // IMPOSTOR
                if (currentAimSesajen.IsDestroyed)
                {
                    if (isHumanForm)
                    {
                        // Impostor dalam wujud manusia: BISA MEMPERBAIKI SESAJEN
                        currentMode = SesajenInteractionMode.Repair;
                    }
                    else
                    {
                        // Impostor dalam wujud Kuntilanak: DILARANG MEMPERBAIKI
                        currentMode = SesajenInteractionMode.BlockedMustBeHuman;
                    }
                }
                else
                {
                    // Sesajen masih utuh
                    if (isHumanForm)
                    {
                        // Impostor dalam wujud manusia: BISA MENGHANCURKAN SESAJEN
                        // Gunanya sebagai kamuflase/tipuan agar rekan satu tim mengira ia adalah survivor biasa
                        currentMode = SesajenInteractionMode.Destroy;
                    }
                    else
                    {
                        // Impostor dalam wujud Kuntilanak: Tidak menghancurkan sesajen dalam wujud hantu
                        currentMode = SesajenInteractionMode.None;
                    }
                }
            }
        }

        private void HandleInteractionInput()
        {
            bool isHoldingE = CheckInteractionButton();

            if (requireReleaseBeforeRetry && !isHoldingE)
            {
                requireReleaseBeforeRetry = false;
            }

            if (currentAimSesajen == null || currentMode == SesajenInteractionMode.None || currentMode == SesajenInteractionMode.BlockedMustBeHuman || currentMode == SesajenInteractionMode.BlockedGameNotStarted)
            {
                ResetInteraction();
                return;
            }

            if (requireReleaseBeforeRetry)
            {
                ResetInteraction();
                return;
            }

            if (isHoldingE)
            {
                if (!isInteracting)
                {
                    // Jika tombol gerak masih ditekan saat baru mulai menahan E, gagalkan agar harus diam
                    if (CheckMovementOrJumpInput())
                    {
                        FailInteraction();
                        return;
                    }

                    interactionStartPosition = transform.position;
                    isInteracting = true;
                    interactionTimer = 0f;
                }
                else
                {
                    // Saat sedang menghancurkan/memperbaiki: jika mencoba bergerak (WASD/lompat) atau posisi bergeser, GAGAL!
                    Vector2 curXZ = new Vector2(transform.position.x, transform.position.z);
                    Vector2 startXZ = new Vector2(interactionStartPosition.x, interactionStartPosition.z);
                    if (CheckMovementOrJumpInput() || Vector2.Distance(curXZ, startXZ) > 0.25f)
                    {
                        FailInteraction();
                        return;
                    }
                }

                interactionTimer += Time.deltaTime;

                if (currentMode == SesajenInteractionMode.Destroy || currentMode == SesajenInteractionMode.Repair)
                {
                    if (!isPlayingDestroyAnim)
                    {
                        isPlayingDestroyAnim = true;
                        SendDestroySesajenAnimation(true);
                    }
                    else if (characterController != null)
                    {
                        // Jaga agar karakter tetap dalam posisi duduk selama proses 10 detik berlangsung
                        characterController.MaintainSesajenSittingLoop();
                    }
                }

                float targetDuration = (currentMode == SesajenInteractionMode.Repair)
                    ? currentAimSesajen.RepairTime
                    : currentAimSesajen.DestructionTime;

                if (interactionTimer >= targetDuration)
                {
                    isPlayingDestroyAnim = false;
                    failedMessageTimer = 0f;
                    SetProcessAudioPlaying(false);
                    SendFinishSesajenAnimation();

                    if (currentMode == SesajenInteractionMode.Destroy)
                    {
                        currentAimSesajen.DestroySesajen();
                    }
                    else if (currentMode == SesajenInteractionMode.Repair)
                    {
                        currentAimSesajen.RepairSesajen();
                    }

                    ResetInteraction();
                    currentAimSesajen = null;
                    currentMode = SesajenInteractionMode.None;
                }
            }
            else
            {
                ResetInteraction();
            }
        }

        private void FailInteraction()
        {
            requireReleaseBeforeRetry = true;
            failedMessageTimer = 1.6f;
            ResetInteraction();
        }

        private bool CheckMovementOrJumpInput()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.sKey.isPressed ||
                    Keyboard.current.aKey.isPressed || Keyboard.current.dKey.isPressed ||
                    Keyboard.current.upArrowKey.isPressed || Keyboard.current.downArrowKey.isPressed ||
                    Keyboard.current.leftArrowKey.isPressed || Keyboard.current.rightArrowKey.isPressed ||
                    Keyboard.current.spaceKey.isPressed)
                {
                    return true;
                }
            }
            if (Gamepad.current != null && Gamepad.current.leftStick.ReadValue().sqrMagnitude > 0.04f)
            {
                return true;
            }
#else
            if (Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.1f ||
                Mathf.Abs(Input.GetAxisRaw("Vertical")) > 0.1f ||
                Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.A) ||
                Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.D) ||
                Input.GetKey(KeyCode.Space))
            {
                return true;
            }
#endif
            return false;
        }

        private void SendDestroySesajenAnimation(bool play)
        {
            SetProcessAudioPlaying(play);

            if (characterController == null)
            {
                characterController = GetComponent<PlayerCharacterController>();
            }

            // Putar atau batalkan langsung pada klien lokal (juga berlaku untuk mode offline/singleplayer)
            if (characterController != null)
            {
                if (play)
                {
                    characterController.TriggerDestroySesajen();
                }
                else
                {
                    characterController.CancelDestroySesajen();
                }
            }

            // Sinkronkan animasi ke pemain lain pada mode multiplayer
            if (netIdentity != null && (NetworkClient.active || NetworkServer.active))
            {
                if (NetworkServer.active && isServer)
                {
                    RpcSetDestroySesajenAnim(play);
                }
                else if (NetworkClient.active && isLocalPlayer)
                {
                    CmdSetDestroySesajenAnim(play);
                }
            }
        }

        private void SendFinishSesajenAnimation()
        {
            if (characterController == null)
            {
                characterController = GetComponent<PlayerCharacterController>();
            }

            if (characterController != null)
            {
                characterController.FinishDestroySesajen();
            }

            if (netIdentity != null && (NetworkClient.active || NetworkServer.active))
            {
                if (NetworkServer.active && isServer)
                {
                    RpcFinishDestroySesajenAnim();
                }
                else if (NetworkClient.active && isLocalPlayer)
                {
                    CmdFinishDestroySesajenAnim();
                }
            }
        }

        [Command]
        private void CmdFinishDestroySesajenAnim()
        {
            RpcFinishDestroySesajenAnim();
        }

        [ClientRpc(includeOwner = false)]
        private void RpcFinishDestroySesajenAnim()
        {
            SetProcessAudioPlaying(false);
            if (characterController == null)
            {
                characterController = GetComponent<PlayerCharacterController>();
            }
            if (characterController != null)
            {
                characterController.FinishDestroySesajen();
            }
        }

        [Command]
        private void CmdSetDestroySesajenAnim(bool play)
        {
            RpcSetDestroySesajenAnim(play);
        }

        [ClientRpc(includeOwner = false)]
        private void RpcSetDestroySesajenAnim(bool play)
        {
            SetProcessAudioPlaying(play);

            if (characterController == null)
            {
                characterController = GetComponent<PlayerCharacterController>();
            }

            if (characterController != null)
            {
                if (play)
                {
                    characterController.TriggerDestroySesajen();
                }
                else
                {
                    characterController.CancelDestroySesajen();
                }
            }
        }

        private void ResetInteraction()
        {
            if (isPlayingDestroyAnim)
            {
                isPlayingDestroyAnim = false;
                SendDestroySesajenAnimation(false);
            }

            isInteracting = false;
            interactionTimer = 0f;
        }

        private bool CheckInteractionButton()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.eKey.isPressed) return true;
#else
            if (Input.GetKey(KeyCode.E)) return true;
#endif
            return false;
        }
    }
}
