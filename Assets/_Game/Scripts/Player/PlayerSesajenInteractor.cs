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
    ///    - Hanya BERPURA-PURA menghancurkan sesajen (menipu agar tidak dicurigai), sesajen TIDAK benar-benar hancur.
    /// 3. Impostor (Wujud Kuntilanak): Tidak bisa berinteraksi dengan sesajen (harus bertransformasi jadi manusia).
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

        [Header("Skill Check Settings")]
        [SerializeField] private bool enableSkillCheck = true;
        [SerializeField] private float skillCheckNeedleSpeed = 0.95f;
        [SerializeField] private float skillCheckZoneWidth = 0.20f;
        [SerializeField] private float skillCheckSuccessBonusSeconds = 2.0f;
        [SerializeField] private float skillCheckFailPenaltySeconds = 1.2f;
        [SerializeField] private Vector2 skillCheckIntervalRange = new Vector2(1.5f, 2.8f);

        private AudioSource processAudioSource;
        private AudioClip skillCheckHitClip;
        private CharacterModelManager modelManager;
        private PlayerRoleManager roleManager;
        private PlayerCharacterController characterController;
        private Camera playerCamera;
        private SesajenItem currentAimSesajen;

        private SesajenInteractionMode currentMode = SesajenInteractionMode.None;
        private bool isInteracting = false;
        private bool isPlayingDestroyAnim = false;
        [SyncVar(hook = nameof(OnSyncProcessChanged))]
        private bool syncIsPlayingProcess = false;
        private bool requireReleaseBeforeRetry = false;
        private float failedMessageTimer = 0f;
        private Vector3 interactionStartPosition;
        private float interactionTimer = 0f;

        // Skill Check state
        private bool skillCheckActive = false;
        private float skillCheckNeedle = 0f;
        private float skillCheckZoneStart = 0.5f;
        private float nextSkillCheckTimer = 0f;
        private float skillCheckFeedbackTimer = 0f;
        private int skillCheckLastResult = 0; // 0 = none, 1 = hit, -1 = miss

        public SesajenItem CurrentAimSesajen => currentAimSesajen;
        public SesajenInteractionMode CurrentMode => currentMode;
        public bool IsInteracting => isInteracting;
        public bool HasFailedInteraction => failedMessageTimer > 0f || requireReleaseBeforeRetry;
        public bool IsSkillCheckActive => skillCheckActive;
        public float SkillCheckNeedle => skillCheckNeedle;
        public float SkillCheckZoneStart => skillCheckZoneStart;
        public float SkillCheckZoneEnd => skillCheckZoneStart + skillCheckZoneWidth;
        public int SkillCheckFeedbackState => skillCheckFeedbackTimer > 0f ? skillCheckLastResult : 0;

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
            syncInterval = 0f;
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
            if (!isLocal)
            {
                if (syncIsPlayingProcess)
                {
                    characterController?.MaintainSesajenSittingLoop();
                }
                else
                {
                    SetProcessAudioPlaying(false);
                    if (characterController != null && characterController.IsPlayingSesajenAnimation())
                    {
                        characterController.CancelDestroySesajen();
                    }
                }
                return;
            }

            if (failedMessageTimer > 0f)
            {
                failedMessageTimer = Mathf.Max(0f, failedMessageTimer - Time.deltaTime);
            }

            if (skillCheckFeedbackTimer > 0f)
            {
                skillCheckFeedbackTimer = Mathf.Max(0f, skillCheckFeedbackTimer - Time.deltaTime);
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
                    // Hantu/Impostor tidak bisa memperbaiki sesajen
                    currentMode = SesajenInteractionMode.None;
                }
                else
                {
                    // Sesajen masih utuh
                    if (isHumanForm)
                    {
                        // Impostor dalam wujud manusia: Hanya berpura-pura/menipu agar tidak dicurigai (sesajen tidak hancur)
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
                    if (CheckMovementOrJumpInput(true))
                    {
                        FailInteraction();
                        return;
                    }

                    interactionStartPosition = transform.position;
                    isInteracting = true;
                    interactionTimer = 0f;
                    ScheduleNextSkillCheck();
                }
                else
                {
                    // Saat sedang menghancurkan/memperbaiki: jika mencoba bergerak (WASD) atau posisi bergeser, GAGAL!
                    // Tombol Space dibiarkan untuk input Skill Check.
                    Vector2 curXZ = new Vector2(transform.position.x, transform.position.z);
                    Vector2 startXZ = new Vector2(interactionStartPosition.x, interactionStartPosition.z);
                    if (CheckMovementOrJumpInput(false) || Vector2.Distance(curXZ, startXZ) > 0.25f)
                    {
                        FailInteraction();
                        return;
                    }
                }

                interactionTimer += Time.deltaTime;

                float targetDuration = (currentMode == SesajenInteractionMode.Repair)
                    ? currentAimSesajen.RepairTime
                    : currentAimSesajen.DestructionTime;

                UpdateSkillCheck(targetDuration);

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

                if (interactionTimer >= targetDuration)
                {
                    isPlayingDestroyAnim = false;
                    failedMessageTimer = 0f;
                    SetProcessAudioPlaying(false);
                    SendFinishSesajenAnimation();

                    if (currentMode == SesajenInteractionMode.Destroy)
                    {
                        bool isImpostor = (roleManager != null && roleManager.IsImpostor);
                        if (!isImpostor)
                        {
                            currentAimSesajen.DestroySesajen();
                        }
                        else
                        {
                            // Impostor hanya menipu/berpura-pura agar tidak dicurigai; sesajen tetap utuh
                            Debug.Log($"[PlayerSesajenInteractor] Impostor selesai berpura-pura di sesajen '{currentAimSesajen.name}' (sesajen tidak hancur).");
                        }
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

        private bool CheckMovementOrJumpInput(bool includeSpace = true)
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.sKey.isPressed ||
                    Keyboard.current.aKey.isPressed || Keyboard.current.dKey.isPressed ||
                    Keyboard.current.upArrowKey.isPressed || Keyboard.current.downArrowKey.isPressed ||
                    Keyboard.current.leftArrowKey.isPressed || Keyboard.current.rightArrowKey.isPressed ||
                    (includeSpace && Keyboard.current.spaceKey.isPressed))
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
                (includeSpace && Input.GetKey(KeyCode.Space)))
            {
                return true;
            }
#endif
            return false;
        }

        private void ScheduleNextSkillCheck()
        {
            nextSkillCheckTimer = Random.Range(skillCheckIntervalRange.x, skillCheckIntervalRange.y);
        }

        private void UpdateSkillCheck(float targetDuration)
        {
            if (!enableSkillCheck) return;

            if (!skillCheckActive)
            {
                nextSkillCheckTimer -= Time.deltaTime;
                float remainingTime = targetDuration - interactionTimer;
                if (nextSkillCheckTimer <= 0f && remainingTime > 1.3f)
                {
                    skillCheckActive = true;
                    skillCheckNeedle = 0f;
                    skillCheckZoneStart = Random.Range(0.32f, Mathf.Max(0.35f, 0.92f - skillCheckZoneWidth));
                }
                return;
            }

            skillCheckNeedle += skillCheckNeedleSpeed * Time.deltaTime;

            if (IsSkillCheckInputPressed())
            {
                bool hit = skillCheckNeedle >= skillCheckZoneStart &&
                           skillCheckNeedle <= skillCheckZoneStart + skillCheckZoneWidth;
                if (hit)
                {
                    interactionTimer += skillCheckSuccessBonusSeconds;
                    skillCheckActive = false;
                    skillCheckLastResult = 1;
                    skillCheckFeedbackTimer = 0.75f;
                    PlaySkillCheckSuccessAudio();
                    ScheduleNextSkillCheck();
                }
                else
                {
                    TriggerSkillCheckFail();
                }
                return;
            }

            if (skillCheckNeedle >= 1.0f)
            {
                TriggerSkillCheckFail();
            }
        }

        private void TriggerSkillCheckFail()
        {
            interactionTimer = Mathf.Max(0f, interactionTimer - skillCheckFailPenaltySeconds);
            skillCheckActive = false;
            skillCheckLastResult = -1;
            skillCheckFeedbackTimer = 1.2f;
            if (currentAimSesajen != null)
            {
                currentAimSesajen.TriggerSkillCheckNoiseAlert();
            }
            ScheduleNextSkillCheck();
        }

        private bool IsSkillCheckInputPressed()
        {
#if ENABLE_INPUT_SYSTEM
            bool spacePressed = Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
            bool mousePressed = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            return spacePressed || mousePressed;
#else
            return Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(0);
#endif
        }

        private void PlaySkillCheckSuccessAudio()
        {
            if (skillCheckHitClip == null)
            {
                skillCheckHitClip = CreateProceduralChimeClip();
            }
            if (processAudioSource != null && skillCheckHitClip != null)
            {
                processAudioSource.PlayOneShot(skillCheckHitClip, 0.75f);
            }
        }

        private static AudioClip CreateProceduralChimeClip()
        {
            int sampleRate = 22050;
            int length = (int)(sampleRate * 0.18f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-t * 18f);
                data[i] = (Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 1320f * t) * 0.4f) * env * 0.5f;
            }
            var clip = AudioClip.Create("SkillCheckHit", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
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
                    syncIsPlayingProcess = play;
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
            SetProcessAudioPlaying(false);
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
                    syncIsPlayingProcess = false;
                    RpcFinishDestroySesajenAnim();
                }
                else if (NetworkClient.active && isLocalPlayer)
                {
                    CmdFinishDestroySesajenAnim();
                }
            }
        }

        private void OnSyncProcessChanged(bool oldVal, bool newVal)
        {
            if (isLocalPlayer) return;
            SetProcessAudioPlaying(newVal);
            if (characterController == null) characterController = GetComponent<PlayerCharacterController>();
            if (characterController != null)
            {
                if (newVal) characterController.TriggerDestroySesajen();
                else characterController.CancelDestroySesajen();
            }
        }

        [Command(channel = Channels.Reliable)]
        private void CmdFinishDestroySesajenAnim()
        {
            syncIsPlayingProcess = false;
            RpcFinishDestroySesajenAnim();
        }

        [ClientRpc(includeOwner = false, channel = Channels.Reliable)]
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

        [Command(channel = Channels.Reliable)]
        private void CmdSetDestroySesajenAnim(bool play)
        {
            syncIsPlayingProcess = play;
            RpcSetDestroySesajenAnim(play);
        }

        [ClientRpc(includeOwner = false, channel = Channels.Reliable)]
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
            SetProcessAudioPlaying(false);
            if (isPlayingDestroyAnim)
            {
                isPlayingDestroyAnim = false;
                SendDestroySesajenAnimation(false);
            }

            isInteracting = false;
            interactionTimer = 0f;
            skillCheckActive = false;
            skillCheckNeedle = 0f;
            nextSkillCheckTimer = 0f;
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
