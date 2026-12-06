using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using Pucaci.Player;

namespace Pucaci.Inventory
{
    /// <summary>
    /// Sistem Inventory untuk setiap pemain.
    /// - 2 slot inventory untuk karakter biasa (Laras, Pak Vincent, Rocky).
    /// - 4 slot inventory khusus untuk Pak Mamat (dikonfigurasi via CharacterInventoryConfig).
    /// - Memegang (equip) 1 item pada satu waktu menggunakan tombol [1], [2], [3], [4] atau klik UI.
    /// - Menangani item Kentongan, Keris, Totem/Jimat, dan Tulup dengan animasi prosedural.
    /// - Seluruh aksi divalidasi di server dan disinkronkan ke seluruh klien.
    /// </summary>
    public class PlayerInventory : NetworkBehaviour
    {
        [Header("Inventory State (Synced)")]
        public readonly SyncList<ItemType> slots = new SyncList<ItemType>();
        private readonly List<ItemType> clientOverrideSlots = new List<ItemType>();
        private bool useClientOverrideSlots = false;

        private IList<ItemType> ActiveSlots =>
            (NetworkClient.active && !NetworkServer.active && useClientOverrideSlots)
                ? (IList<ItemType>)clientOverrideSlots
                : slots;

        [SyncVar(hook = nameof(OnEquippedSlotIndexChanged))]
        private int equippedSlotIndex = -1;

        [Header("Configuration")]
        [SerializeField] private CharacterInventoryConfig characterConfig;
        [SerializeField] private GameObject kerisSlashVfxPrefab;

        [Header("Audio Feedback")]
        [SerializeField] private AudioSource audioSource;

        // References
        private PlayerCharacterController pcc;
        private CharacterModelManager modelManager;
        private Camera playerCamera;
        private PlayerItemAnimator itemAnimator;
        private FlashlightController flashlightController;

        // Visual hand item instance
        private GameObject currentHandItemInstance;
        private Pucaci.VFX.KerisSlashVfx activeKerisVfx;
        private Transform rightHandBone;

        // Cooldown tracking per item
        private Dictionary<ItemType, float> itemCooldownTimers = new Dictionary<ItemType, float>();
        private int kerisComboStep = 0;
        private float kerisComboResetTimer = 0f;
        private const float KerisComboWindow = 1.6f;

        // Events for UI
        public event Action OnInventoryChanged;
        public event Action<int> OnEquippedChanged;
        public event Action<string> OnFeedbackMessage;
        public event Action<Vector3> OnKentonganAlertReceived;

        public int EquippedSlotIndex => predictedEquippedSlotIndex ?? equippedSlotIndex;
        public ItemType EquippedItem
        {
            get
            {
                var currentSlots = ActiveSlots;
                int idx = EquippedSlotIndex;
                return (idx >= 0 && idx < currentSlots.Count) ? currentSlots[idx] : ItemType.None;
            }
        }
        private int? predictedEquippedSlotIndex;
        public int SlotCount => ActiveSlots.Count;
        public GameObject CurrentHandItemInstance => currentHandItemInstance;
        public Transform RightHandBone => rightHandBone;

        public int MaxSlots
        {
            get
            {
                if (modelManager == null)
                {
                    modelManager = GetComponent<CharacterModelManager>();
                }
                CharacterType charType = CharacterType.Laras;
                if (modelManager != null)
                {
                    charType = modelManager.ActiveCharacterType;
                }
                var config = characterConfig != null ? characterConfig : CharacterInventoryConfig.Instance;
                return config.GetMaxSlotsForCharacter(charType);
            }
        }

        public bool IsFull => ActiveSlots.Count >= MaxSlots;

        public bool IsItemEquipped(ItemType type)
        {
            var currentSlots = ActiveSlots;
            return (equippedSlotIndex >= 0 && equippedSlotIndex < currentSlots.Count && currentSlots[equippedSlotIndex] == type);
        }

        public ItemType GetItemAtSlot(int index)
        {
            var currentSlots = ActiveSlots;
            if (index >= 0 && index < currentSlots.Count)
            {
                return currentSlots[index];
            }
            return ItemType.None;
        }

        public float GetCooldownNormalized(ItemType type)
        {
            if (!itemCooldownTimers.ContainsKey(type)) return 0f;
            var cfg = ItemConfig.GetDefaultConfig(type);
            float rem = itemCooldownTimers[type];
            return (cfg.cooldown > 0f) ? Mathf.Clamp01(rem / cfg.cooldown) : 0f;
        }

        private void Awake()
        {
            pcc = GetComponent<PlayerCharacterController>();
            modelManager = GetComponent<CharacterModelManager>();
            flashlightController = GetComponent<FlashlightController>();
            itemAnimator = GetComponent<PlayerItemAnimator>();
            if (itemAnimator == null)
            {
                itemAnimator = gameObject.AddComponent<PlayerItemAnimator>();
            }

            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.spatialBlend = 0.5f;
            }
            if (characterConfig == null)
            {
                characterConfig = CharacterInventoryConfig.Instance;
            }
            if (modelManager != null)
            {
                modelManager.OnCharacterChanged += HandleCharacterChanged;
            }
        }

        private void OnDestroy()
        {
            if (modelManager != null)
            {
                modelManager.OnCharacterChanged -= HandleCharacterChanged;
            }
        }

        private bool IsInGhostForm()
        {
            var roleMgr = GetComponent<Pucaci.Player.PlayerRoleManager>();
            if (roleMgr != null && roleMgr.IsKuntilanakForm) return true;
            if (modelManager != null && modelManager.ActiveCharacterType == Pucaci.Player.CharacterType.Kuntilanak) return true;
            return false;
        }

        private bool IsOwnerDead()
        {
            var hp = GetComponent<Pucaci.Player.PlayerHealth>();
            return hp != null && hp.IsDead;
        }

        public void RefreshForLifeStateChanged(bool dead)
        {
            if (flashlightController == null)
            {
                flashlightController = GetComponent<FlashlightController>();
            }
            if (flashlightController != null)
            {
                flashlightController.SetDeadState(dead);
            }
            RefreshHandVisual();
        }

        private void HandleCharacterChanged(CharacterType newChar)
        {
            if (newChar == CharacterType.Kuntilanak || IsInGhostForm())
            {
                if (equippedSlotIndex != -1)
                {
                    if (NetworkClient.active && isLocalPlayer)
                    {
                        CmdEquipSlot(-1);
                    }
                    else if (!NetworkClient.active)
                    {
                        equippedSlotIndex = -1;
                        OnEquippedChanged?.Invoke(-1);
                    }
                }
            }
            else if (equippedSlotIndex >= MaxSlots)
            {
                equippedSlotIndex = -1;
            }
            FindRightHandBone();
            RefreshHandVisual();
            OnInventoryChanged?.Invoke();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            slots.Callback -= OnSlotsListChanged;
            slots.Callback += OnSlotsListChanged;
            EnsureStarterItems();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            slots.Callback -= OnSlotsListChanged;
            slots.Callback += OnSlotsListChanged;
            FindRightHandBone();
            RefreshHandVisual();
            OnInventoryChanged?.Invoke();
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();
            if (NetworkClient.active && !NetworkServer.active)
            {
                CmdRequestInventorySync();
            }
        }

        private void Start()
        {
            playerCamera = Camera.main;
            if (!NetworkClient.active && !NetworkServer.active)
            {
                EnsureStarterItems();
            }
            FindRightHandBone();
            RefreshHandVisual();
            OnInventoryChanged?.Invoke();
        }

        private void EnsureStarterItems()
        {
            if (slots.Count == 0)
            {
                slots.Add(ItemType.Flashlight);
                equippedSlotIndex = 0;
            }
        }

        public bool HasItem(ItemType type)
        {
            var currentSlots = ActiveSlots;
            for (int i = 0; i < currentSlots.Count; i++)
            {
                if (currentSlots[i] == type) return true;
            }
            return false;
        }

        public void DropKerisOnDeath()
        {
            int kerisIdx = -1;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] == ItemType.Keris)
                {
                    kerisIdx = i;
                    break;
                }
            }
            if (kerisIdx < 0) return;

            slots.RemoveAt(kerisIdx);
            if (equippedSlotIndex == kerisIdx)
            {
                equippedSlotIndex = slots.Count > 0 ? 0 : -1;
            }
            else if (equippedSlotIndex > kerisIdx)
            {
                equippedSlotIndex--;
            }

            RefreshHandVisual();
            OnInventoryChanged?.Invoke();

            if (NetworkServer.active)
            {
                SendInventorySnapshotToOwner();
                Pucaci.Network.PucaciNetworkManager.singleton?.ServerDropKerisAt(transform.position);
            }
            else if (!NetworkClient.active)
            {
                var go = new GameObject("WorldKeris_Dropped");
                go.transform.position = transform.position + Vector3.up * 0.25f;
                var pickup = go.AddComponent<WorldItemPickup>();
                pickup.ConfigureRuntimeItem(ItemType.Keris, -1);
            }
        }

        private void Update()
        {
            UpdateCooldowns();

            bool isLocal = (isLocalPlayer || (!NetworkClient.active && !NetworkServer.active));
            if (!isLocal) return;
            if (Pucaci.UI.MultiplayerNetworkHUD.IsChatTyping) return;

            HandlePickupInput();
            HandleSlotInput();
            HandleUseInput();
        }

        private void HandlePickupInput()
        {
            if (IsOwnerDead() || IsInGhostForm())
            {
                Pucaci.UI.PlayerInventoryUI.Instance?.HideInteractPrompt();
                return;
            }

            WorldItemPickup nearest = null;
            float minDist = 2.6f;

            var allPickups = FindObjectsOfType<WorldItemPickup>();
            foreach (var p in allPickups)
            {
                if (p == null) continue;
                float dist = Vector3.Distance(transform.position, p.transform.position);
                if (dist < minDist)
                {
                    minDist = dist;
                    nearest = p;
                }
            }

            if (nearest != null)
            {
                string itemName = ItemConfig.GetItemDisplayName(nearest.ItemType);
                Pucaci.UI.PlayerInventoryUI.Instance?.ShowInteractPrompt($"[E] Ambil {itemName}");

                if (IsKeyJustPressed(KeyCode.E, Key.E))
                {
                    if (nearest.ItemType == ItemType.Keris && HasItem(ItemType.Keris))
                    {
                        ShowToast("Kamu sudah membawa Keris!");
                        PlayFeedbackSound(false);
                    }
                    else if (IsFull)
                    {
                        ShowToast($"Inventory Penuh! (Maks {MaxSlots} Slot)");
                        PlayFeedbackSound(false);
                    }
                    else if (nearest.ManagedKerisId >= 0)
                    {
                        if (NetworkClient.active)
                        {
                            CmdPickupManagedKeris(nearest.ManagedKerisId);
                        }
                        else
                        {
                            LocalPickupWorldItem(nearest);
                        }
                    }
                    else
                    {
                        var netId = nearest.GetComponent<NetworkIdentity>();
                        if (NetworkClient.active && netId != null)
                        {
                            CmdPickupWorldItem(netId);
                        }
                        else
                        {
                            LocalPickupWorldItem(nearest);
                        }
                    }
                }
            }
            else
            {
                Pucaci.UI.PlayerInventoryUI.Instance?.HideInteractPrompt();
            }
        }

        private void LocalPickupWorldItem(WorldItemPickup pickup)
        {
            if (pickup == null) return;
            if (slots.Count >= MaxSlots)
            {
                ShowToast($"Inventory Penuh! (Maks {MaxSlots} Slot)");
                PlayFeedbackSound(false);
                return;
            }

            ItemType type = pickup.ItemType;
            slots.Add(type);

            if (equippedSlotIndex == -1)
            {
                equippedSlotIndex = slots.Count - 1;
            }

            PlayFeedbackSound(true);
            ShowToast($"Mengambil {ItemConfig.GetItemDisplayName(type)} (Slot {slots.Count})");
            FindRightHandBone();
            RefreshHandVisual();
            OnInventoryChanged?.Invoke();

            Destroy(pickup.gameObject);
        }

        private void UpdateCooldowns()
        {
            if (kerisComboResetTimer > 0f)
            {
                kerisComboResetTimer = Mathf.Max(0f, kerisComboResetTimer - Time.deltaTime);
                if (kerisComboResetTimer <= 0f)
                {
                    kerisComboStep = 0;
                }
            }

            if (itemCooldownTimers.Count == 0) return;

            var keys = new List<ItemType>(itemCooldownTimers.Keys);
            foreach (var key in keys)
            {
                if (itemCooldownTimers[key] > 0f)
                {
                    itemCooldownTimers[key] = Mathf.Max(0f, itemCooldownTimers[key] - Time.deltaTime);
                }
            }
        }

        #region Input Handling

        private void HandleSlotInput()
        {
            // Jangan baca input slot jika menu pemilihan penyamaran [X] sedang terbuka
            if (Pucaci.UI.DisguiseSelectionUI.Instance != null && Pucaci.UI.DisguiseSelectionUI.Instance.IsOpen)
            {
                return;
            }

            // Tombol 1: Slot 0
            if (IsKeyJustPressed(KeyCode.Alpha1, Key.Digit1) || IsKeyJustPressed(KeyCode.Keypad1, Key.Numpad1))
            {
                TrySelectSlot(0);
            }
            // Tombol 2: Slot 1
            else if (IsKeyJustPressed(KeyCode.Alpha2, Key.Digit2) || IsKeyJustPressed(KeyCode.Keypad2, Key.Numpad2))
            {
                TrySelectSlot(1);
            }
            // Tombol 3: Slot 2
            else if (IsKeyJustPressed(KeyCode.Alpha3, Key.Digit3) || IsKeyJustPressed(KeyCode.Keypad3, Key.Numpad3))
            {
                TrySelectSlot(2);
            }
            // Tombol 4: Slot 3
            else if (IsKeyJustPressed(KeyCode.Alpha4, Key.Digit4) || IsKeyJustPressed(KeyCode.Keypad4, Key.Numpad4))
            {
                TrySelectSlot(3);
            }
        }

        private bool IsKeyJustPressed(KeyCode legacyKey, Key newKey)
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                var control = Keyboard.current[newKey];
                if (control != null && control.wasPressedThisFrame) return true;
            }
#endif
            try
            {
                return Input.GetKeyDown(legacyKey);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Memilih atau melepas slot inventory tertentu (0-3).
        /// Dapat dipanggil dari keyboard shortcut [1-4] maupun klik mouse di UI inventory.
        /// </summary>
        public void TrySelectSlot(int slotIndex)
        {
            if (IsOwnerDead()) return;
            if (IsInGhostForm())
            {
                PlayFeedbackSound(false);
                ShowToast("Wujud hantu tidak dapat memegang item!");
                return;
            }

            int max = MaxSlots;
            if (slotIndex >= max)
            {
                ShowToast($"Karakter ini hanya memiliki {max} Slot!");
                PlayFeedbackSound(false);
                return;
            }

            // Kasus 1: Slot Kosong
            var currentSlots = ActiveSlots;
            if (slotIndex >= currentSlots.Count || currentSlots[slotIndex] == ItemType.None)
            {
                PlayFeedbackSound(false);
                ShowToast($"Slot [{slotIndex + 1}] Kosong!");
                return;
            }

            // Kasus 2: Slot Berisi Item
            int targetIdx = (EquippedSlotIndex == slotIndex) ? -1 : slotIndex;
            if (NetworkClient.active)
            {
                // Client-side prediction agar ganti ke tangan kosong <-> senter/item langsung 0ms tanpa menunggu round-trip Relay
                predictedEquippedSlotIndex = targetIdx;
                RefreshHandVisual();
                OnEquippedChanged?.Invoke(targetIdx);
                CmdEquipSlot(targetIdx);
            }
            else
            {
                equippedSlotIndex = targetIdx;
                RefreshHandVisual();
                OnEquippedChanged?.Invoke(targetIdx);
            }
            PlayFeedbackSound(true);
        }

        private void HandleUseInput()
        {
            if (IsOwnerDead() || IsInGhostForm()) return;
            var currentSlots = ActiveSlots;
            int activeIdx = EquippedSlotIndex;
            if (activeIdx < 0 || activeIdx >= currentSlots.Count) return;

            ItemType current = currentSlots[activeIdx];
            if (current == ItemType.None) return;

            // Jangan gunakan item jika kursor sedang bebas untuk klik UI atau menu terbuka
            bool isUsePressed = false;
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) isUsePressed = true;
#else
            if (Input.GetMouseButtonDown(0)) isUsePressed = true;
#endif
            if (Cursor.lockState != CursorLockMode.Locked && !isUsePressed) return;

            if (isUsePressed)
            {
                if (current == ItemType.Flashlight)
                {
                    if (flashlightController == null) flashlightController = GetComponent<FlashlightController>();
                    flashlightController?.ToggleFlashlight();
                    return;
                }

                if (pcc != null && pcc.IsLockedBySesajenInteraction())
                {
                    return;
                }

                if (current == ItemType.Keris)
                {
                    var chokeMech = GetComponent<KuntilanakChokeMechanic>();
                    if (chokeMech != null && chokeMech.IsBeingChoked)
                    {
                        ShowToast("Sedang dicekik! Hanya teman dengan Keris yang bisa menolong.");
                        return;
                    }
                }

                // Cek cooldown
                if (itemCooldownTimers.ContainsKey(current) && itemCooldownTimers[current] > 0f)
                {
                    return;
                }

                Vector3 origin = transform.position + Vector3.up * 1.4f;
                Vector3 dir = transform.forward;
                if (playerCamera != null)
                {
                    origin = playerCamera.transform.position;
                    dir = playerCamera.transform.forward;
                }

                var config = ItemConfig.GetDefaultConfig(current);
                itemCooldownTimers[current] = config.cooldown;

                // Mainkan animasi item di tangan lokal seketika
                if (current == ItemType.Keris && pcc != null && pcc.HasAttackAnimator())
                {
                    kerisComboStep = (kerisComboResetTimer > 0f) ? ((kerisComboStep % 3) + 1) : 1;
                    kerisComboResetTimer = KerisComboWindow;
                    pcc.TriggerKerisCombo(kerisComboStep);
                    PlayKerisSlashVfx(kerisComboStep - 1);
                    if (NetworkClient.active)
                    {
                        CmdTriggerKerisCombo(kerisComboStep);
                    }
                }
                else
                {
                    TriggerItemAnimation(current);
                }

                if (NetworkClient.active)
                {
                    CmdUseItem(current, origin, dir);
                }
                else
                {
                    ExecuteItemLocal(current, config, origin, dir);
                }
            }
        }

        public void TriggerItemAnimation(ItemType type)
        {
            if (itemAnimator != null)
            {
                itemAnimator.PlayUseAnimation(type, currentHandItemInstance, rightHandBone);
            }
            if (type == ItemType.Keris)
            {
                PlayKerisSlashVfx(0);
            }
        }

        public void PlayKerisSlashVfx(int comboIndex)
        {
            if (activeKerisVfx == null && EquippedItem == ItemType.Keris)
            {
                FindRightHandBone();
                RefreshHandVisual();
            }
            if (activeKerisVfx != null)
            {
                if (!activeKerisVfx.gameObject.activeSelf)
                {
                    activeKerisVfx.gameObject.SetActive(true);
                }
                activeKerisVfx.Play(comboIndex);
            }
        }

        [Command]
        private void CmdTriggerKerisCombo(int comboStep)
        {
            RpcTriggerKerisCombo(comboStep);
        }

        [ClientRpc(includeOwner = false)]
        private void RpcTriggerKerisCombo(int comboStep)
        {
            if (pcc == null) pcc = GetComponent<PlayerCharacterController>();
            if (pcc != null && pcc.HasAttackAnimator())
            {
                pcc.TriggerKerisCombo(comboStep);
            }
            PlayKerisSlashVfx(comboStep - 1);
        }

        private void ExecuteItemLocal(ItemType type, ItemConfig config, Vector3 origin, Vector3 dir)
        {
            switch (type)
            {
                case ItemType.Kentongan:
                    PlayProceduralKentonganSFX(transform.position, 1.0f);
                    OnKentonganAlertReceived?.Invoke(transform.position);
                    break;

                case ItemType.Keris:
                    PlayProceduralSlashSFX(false);
                    Vector3 offSlashDir = Vector3.ProjectOnPlane(dir, Vector3.up);
                    if (offSlashDir.sqrMagnitude < 0.0001f) offSlashDir = transform.forward;
                    offSlashDir.Normalize();
                    Vector3 offlineOrigin = (transform.position + Vector3.up * 1.1f) - offSlashDir * 0.45f;
                    RaycastHit[] offlineHits = Physics.SphereCastAll(offlineOrigin, 1.15f, offSlashDir, config.range + 0.45f);
                    System.Array.Sort(offlineHits, (a, b) => a.distance.CompareTo(b.distance));
                    foreach (var hit in offlineHits)
                    {
                        if (hit.collider.transform.IsChildOf(transform)) continue;

                        var targetPcc = hit.collider.GetComponentInParent<PlayerCharacterController>();
                        if (targetPcc != null && targetPcc != pcc)
                        {
                            var ghostVanish = targetPcc.GetComponent<KuntilanakGhostVanish>();
                            var roleMgr = targetPcc.GetComponent<PlayerRoleManager>();
                            var modelMgr = targetPcc.GetComponent<CharacterModelManager>();
                            var hp = targetPcc.GetComponent<PlayerHealth>();

                            if (ghostVanish != null && ghostVanish.IsGhostForm)
                            {
                                if (audioSource != null)
                                {
                                    audioSource.pitch = 1.3f;
                                    audioSource.PlayOneShot(CreateEtherealWhooshClip());
                                }
                                break;
                            }

                            bool isFullGhostForm = (roleMgr != null && roleMgr.IsKuntilanakForm) ||
                                                   (modelMgr != null && modelMgr.ActiveCharacterType == CharacterType.Kuntilanak);
                            if (!isFullGhostForm)
                            {
                                float distXZ = Vector2.Distance(
                                    new Vector2(transform.position.x, transform.position.z),
                                    new Vector2(targetPcc.transform.position.x, targetPcc.transform.position.z));
                                if (distXZ > 1.85f) continue;
                            }

                            if (hp != null && !hp.IsDead)
                            {
                                PlayProceduralSlashSFX(true);
                                hp.TakeDamage(config.damage);
                                break;
                            }
                        }
                    }
                    break;

                case ItemType.Totem:
                    if (audioSource != null)
                    {
                        audioSource.pitch = 0.9f;
                        audioSource.PlayOneShot(CreateHolyWardClip());
                    }
                    break;

                case ItemType.Tulup:
                    if (audioSource != null)
                    {
                        audioSource.pitch = 1.1f;
                        audioSource.PlayOneShot(CreateBreatheShootClip());
                    }
                    GameObject projPrefab = Resources.Load<GameObject>("Items/GarlicProjectile");
#if UNITY_EDITOR
                    if (projPrefab == null)
                    {
                        projPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Items/GarlicProjectile.prefab");
                    }
#endif
                    if (projPrefab != null)
                    {
                        var proj = Instantiate(projPrefab, origin + dir * 0.4f, Quaternion.LookRotation(dir));
                        var gp = proj.GetComponent<GarlicProjectile>();
                        if (gp != null) gp.Initialize(dir, config.projectileSpeed, config.damage, 0);
                    }
                    break;
            }
        }

        #endregion

        #region Server Commands

        [Command]
        public void CmdEquipSlot(int slotIndex)
        {
            if (slotIndex < -1 || slotIndex >= slots.Count) return;

            if (slotIndex >= 0 && (IsOwnerDead() || IsInGhostForm()))
            {
                return;
            }

            if (slotIndex >= 0 && slots[slotIndex] == ItemType.None)
            {
                return;
            }

            equippedSlotIndex = slotIndex;
        }

        [Command]
        public void CmdAddItem(ItemType type)
        {
            if (type == ItemType.None) return;

            if (slots.Count >= MaxSlots)
            {
                RpcShowToast("Inventory Penuh!");
                return;
            }

            slots.Add(type);

            if (equippedSlotIndex == -1 && !IsInGhostForm())
            {
                equippedSlotIndex = slots.Count - 1;
            }

            RpcPlayPickupSFX();
        }

        [Command]
        public void CmdRequestInventorySync()
        {
            EnsureStarterItems();
            SendInventorySnapshotToOwner();
        }

        [Command]
        public void CmdPickupManagedKeris(int kerisId)
        {
            if (IsOwnerDead() || IsInGhostForm()) return;
            if (HasItem(ItemType.Keris))
            {
                SendInventorySnapshotToOwner();
                TargetShowToast(connectionToClient, "Kamu sudah membawa Keris!");
                return;
            }
            if (slots.Count >= MaxSlots)
            {
                SendInventorySnapshotToOwner();
                TargetShowToast(connectionToClient, $"Inventory Penuh! (Maks {MaxSlots} Slot)");
                return;
            }

            var netMgr = Pucaci.Network.PucaciNetworkManager.singleton;
            if (netMgr == null || !netMgr.TryServerClaimKeris(kerisId, transform.position))
            {
                TargetShowToast(connectionToClient, "Gagal mengambil Keris (terlalu jauh atau sudah diambil).");
                return;
            }

            slots.Add(ItemType.Keris);
            if (equippedSlotIndex == -1)
            {
                equippedSlotIndex = slots.Count - 1;
            }
            SendInventorySnapshotToOwner();
            RpcRemoveManagedKerisVisual(kerisId);
            RpcPlayPickupSFX();
            TargetShowToast(connectionToClient, $"Mengambil Keris (Slot {slots.Count})");
        }

        [ClientRpc(channel = Channels.Reliable)]
        private void RpcRemoveManagedKerisVisual(int kerisId)
        {
            Pucaci.Network.PucaciNetworkManager.singleton?.ClientRemoveManagedKerisVisual(kerisId);
        }

        [Command]
        public void CmdPickupWorldItem(NetworkIdentity pickupIdentity)
        {
            if (pickupIdentity == null) return;
            if (IsOwnerDead() || IsInGhostForm()) return;
            var pickup = pickupIdentity.GetComponent<WorldItemPickup>();
            if (pickup == null) return;

            if (Vector3.Distance(transform.position, pickupIdentity.transform.position) > 5.0f) return;

            ItemType type = pickup.ItemType;
            if (type == ItemType.Keris && HasItem(ItemType.Keris))
            {
                SendInventorySnapshotToOwner();
                TargetShowToast(connectionToClient, "Kamu sudah membawa Keris!");
                return;
            }

            if (slots.Count >= MaxSlots)
            {
                SendInventorySnapshotToOwner();
                TargetShowToast(connectionToClient, $"Inventory Penuh! (Maks {MaxSlots} Slot)");
                return;
            }

            slots.Add(type);

            if (equippedSlotIndex == -1)
            {
                equippedSlotIndex = slots.Count - 1;
            }

            SendInventorySnapshotToOwner();
            RpcPlayPickupSFX();
            TargetShowToast(connectionToClient, $"Mengambil {ItemConfig.GetItemDisplayName(type)} (Slot {slots.Count})");

            NetworkServer.Destroy(pickupIdentity.gameObject);
        }

        [Command]
        public void CmdUseItem(ItemType type, Vector3 aimOrigin, Vector3 aimDir)
        {
            if (IsOwnerDead() || IsInGhostForm()) return;
            if (!IsItemEquipped(type)) return;
            if (type == ItemType.Keris)
            {
                var chokeMech = GetComponent<KuntilanakChokeMechanic>();
                if (chokeMech != null && chokeMech.IsBeingChoked) return;
            }

            var config = ItemConfig.GetDefaultConfig(type);

            // Broadcast animasi ke seluruh client (Keris ditangani langsung oleh CmdTriggerKerisCombo agar tidak bentrok)
            if (type != ItemType.Keris)
            {
                RpcBroadcastItemAnimation(type);
            }

            switch (type)
            {
                case ItemType.Kentongan:
                    ExecuteKentongan(config);
                    break;

                case ItemType.Keris:
                    ExecuteKeris(config, aimOrigin, aimDir);
                    break;

                case ItemType.Totem:
                    ExecuteTotem(config);
                    break;

                case ItemType.Tulup:
                    ExecuteTulup(config, aimOrigin, aimDir);
                    break;
            }
        }

        private void ExecuteKentongan(ItemConfig config)
        {
            Vector3 soundPos = transform.position;
            float radius = config.alertRadius;

            var allPlayers = FindObjectsOfType<PlayerCharacterController>();
            foreach (var other in allPlayers)
            {
                if (other.gameObject == gameObject) continue;

                float dist = Vector3.Distance(soundPos, other.transform.position);
                if (dist <= radius)
                {
                    var otherInv = other.GetComponent<PlayerInventory>();
                    if (otherInv != null)
                    {
                        otherInv.RpcReceiveKentonganAlert(soundPos);
                    }
                }
            }

            RpcPlayKentonganSound(soundPos);
        }

        private void ExecuteKeris(ItemConfig config, Vector3 aimOrigin, Vector3 aimDir)
        {
            float range = config.range;
            float damage = config.damage;
            const float sweepRadius = 1.15f;
            const float backOffset = 0.45f;

            Vector3 dir = Vector3.ProjectOnPlane(aimDir, Vector3.up);
            if (dir.sqrMagnitude < 0.0001f) dir = transform.forward;
            dir.Normalize();
            Vector3 bodyOrigin = transform.position + Vector3.up * 1.1f;
            Ray ray = new Ray(bodyOrigin - dir * backOffset, dir);
            RaycastHit[] hits = Physics.SphereCastAll(ray, sweepRadius, range + backOffset);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            bool hitTarget = false;

            foreach (var hit in hits)
            {
                if (hit.collider.transform.IsChildOf(transform)) continue;

                var targetPcc = hit.collider.GetComponentInParent<PlayerCharacterController>();
                if (targetPcc != null)
                {
                    var ghostVanish = targetPcc.GetComponent<KuntilanakGhostVanish>();
                    var roleManager = targetPcc.GetComponent<PlayerRoleManager>();
                    var modelManager = targetPcc.GetComponent<CharacterModelManager>();
                    var health = targetPcc.GetComponent<PlayerHealth>();

                    if (ghostVanish != null && ghostVanish.IsGhostForm)
                    {
                        hitTarget = true;
                        RpcPlayKerisMissEthereal(hit.point);
                        Debug.Log("[Keris] Serangan menembus! Kuntilanak sedang berwujud arwah tembus pandang.");
                        break;
                    }

                    bool isFullGhostForm = (roleManager != null && roleManager.IsKuntilanakForm) ||
                                           (modelManager != null && modelManager.ActiveCharacterType == CharacterType.Kuntilanak);
                    if (!isFullGhostForm)
                    {
                        float distXZ = Vector2.Distance(
                            new Vector2(transform.position.x, transform.position.z),
                            new Vector2(targetPcc.transform.position.x, targetPcc.transform.position.z));
                        if (distXZ > 1.85f) continue;
                    }

                    if (health != null && !health.IsDead)
                    {
                        health.TakeDamage(damage);
                        if (roleManager != null && roleManager.IsImpostor &&
                            targetPcc.TryGetComponent<KuntilanakChokeMechanic>(out var targetChoke))
                        {
                            targetChoke.ApplyKerisChokeLock(4.0f);
                        }
                        hitTarget = true;
                        RpcPlayKerisHit(hit.point);
                        Debug.Log($"[Keris] Berhasil melukai {(isFullGhostForm ? "Hantu" : "Manusia")}! Damage: {damage}, Sisa HP: {health.CurrentHealth}/{health.MaxHealth}");
                        break;
                    }
                }
            }

            if (!hitTarget)
            {
                RpcPlayKerisSwing();
            }
        }

        private void ExecuteTotem(ItemConfig config)
        {
            RpcPlayTotemWardWave(transform.position);
        }

        private void ExecuteTulup(ItemConfig config, Vector3 aimOrigin, Vector3 aimDir)
        {
            Vector3 spawnPos = transform.position + Vector3.up * 1.35f + transform.forward * 0.4f;

            var projObj = new GameObject("GarlicProjectile_Spawned");
            projObj.transform.position = spawnPos;

            var proj = projObj.AddComponent<GarlicProjectile>();
            proj.Initialize(aimDir, config.projectileSpeed, config.damage, netId);

            NetworkServer.Spawn(projObj);

            RpcPlayTulupShoot(spawnPos);
        }

        #endregion

        #region Client RPCs & Feedback

        [ClientRpc]
        public void RpcBroadcastItemAnimation(ItemType type)
        {
            TriggerItemAnimation(type);
        }

        [ClientRpc]
        public void RpcReceiveKentonganAlert(Vector3 soundPos)
        {
            OnKentonganAlertReceived?.Invoke(soundPos);
            PlayProceduralKentonganSFX(soundPos, 1.0f);
        }

        [ClientRpc]
        private void RpcPlayKentonganSound(Vector3 soundPos)
        {
            PlayProceduralKentonganSFX(soundPos, 1.0f);
        }

        [ClientRpc]
        private void RpcPlayKerisSwing()
        {
            PlayProceduralSlashSFX(false);
        }

        [ClientRpc]
        private void RpcPlayKerisHit(Vector3 pos)
        {
            PlayProceduralSlashSFX(true);
        }

        [ClientRpc]
        private void RpcPlayKerisMissEthereal(Vector3 pos)
        {
            if (audioSource != null)
            {
                audioSource.pitch = 1.3f;
                audioSource.PlayOneShot(CreateEtherealWhooshClip());
            }
        }

        [ClientRpc]
        private void RpcPlayTotemWardWave(Vector3 pos)
        {
            if (audioSource != null)
            {
                audioSource.pitch = 0.9f;
                audioSource.PlayOneShot(CreateHolyWardClip());
            }
        }

        [ClientRpc]
        private void RpcPlayTulupShoot(Vector3 pos)
        {
            if (audioSource != null)
            {
                audioSource.pitch = 1.1f;
                audioSource.PlayOneShot(CreateBreatheShootClip());
            }
        }

        [ClientRpc]
        private void RpcPlayPickupSFX()
        {
            PlayFeedbackSound(true);
        }

        public void ShowToast(string msg)
        {
            bool isLocal = (isLocalPlayer || (!NetworkClient.active && !NetworkServer.active));
            if (isLocal)
            {
                OnFeedbackMessage?.Invoke(msg);
            }
        }

        [ClientRpc]
        private void RpcShowToast(string msg)
        {
            ShowToast(msg);
        }

        [TargetRpc]
        private void TargetShowToast(NetworkConnectionToClient target, string msg)
        {
            OnFeedbackMessage?.Invoke(msg);
        }

        private void SendInventorySnapshotToOwner()
        {
            if (!NetworkServer.active || connectionToClient == null) return;
            var arr = new ItemType[slots.Count];
            for (int i = 0; i < slots.Count; i++) arr[i] = slots[i];
            TargetSyncInventorySnapshot(connectionToClient, arr, equippedSlotIndex);
        }

        [TargetRpc]
        private void TargetSyncInventorySnapshot(NetworkConnectionToClient target, ItemType[] serverSlots, int serverEquipped)
        {
            if (NetworkServer.active) return;

            bool differs = (serverSlots == null) || (serverSlots.Length != slots.Count);
            if (!differs)
            {
                for (int i = 0; i < serverSlots.Length; i++)
                {
                    if (serverSlots[i] != slots[i])
                    {
                        differs = true;
                        break;
                    }
                }
            }

            clientOverrideSlots.Clear();
            if (serverSlots != null)
            {
                clientOverrideSlots.AddRange(serverSlots);
            }
            useClientOverrideSlots = differs;

            if (differs || equippedSlotIndex != serverEquipped)
            {
                predictedEquippedSlotIndex = null;
                equippedSlotIndex = serverEquipped;
                RefreshHandVisual();
                OnInventoryChanged?.Invoke();
                OnEquippedChanged?.Invoke(serverEquipped);
            }
        }

        private void PlayFeedbackSound(bool success)
        {
            if (audioSource == null) return;
            audioSource.pitch = success ? 1.15f : 0.85f;
            audioSource.PlayOneShot(CreateBeepClip(success ? 750f : 300f, 0.08f));
        }

        #endregion

        #region Visual Model in Hand

        private void OnEquippedSlotIndexChanged(int oldVal, int newVal)
        {
            bool matchesPrediction = predictedEquippedSlotIndex.HasValue && predictedEquippedSlotIndex.Value == newVal;
            predictedEquippedSlotIndex = null;
            equippedSlotIndex = newVal;
            if (!matchesPrediction)
            {
                RefreshHandVisual();
                OnEquippedChanged?.Invoke(newVal);
            }
        }

        private void OnSlotsListChanged(SyncList<ItemType>.Operation op, int itemIndex, ItemType oldItem, ItemType newItem)
        {
            useClientOverrideSlots = false;
            RefreshHandVisual();
            OnInventoryChanged?.Invoke();
        }

        public void FindRightHandBone()
        {
            rightHandBone = null;

            if (modelManager != null && modelManager.ActiveModel != null)
            {
                var anim = modelManager.ActiveModel.GetComponent<Animator>();
                if (anim != null && anim.isHuman)
                {
                    rightHandBone = anim.GetBoneTransform(HumanBodyBones.RightHand);
                }

                if (rightHandBone == null)
                {
                    var bones = modelManager.ActiveModel.GetComponentsInChildren<Transform>(true);
                    foreach (var b in bones)
                    {
                        if (b.name.Contains("RightHand") && !b.name.Contains("Thumb") && !b.name.Contains("Index"))
                        {
                            rightHandBone = b;
                            break;
                        }
                    }
                }
            }

            if (rightHandBone == null)
            {
                var bones = GetComponentsInChildren<Transform>(false);
                foreach (var b in bones)
                {
                    if (b.name.Contains("RightHand") && !b.name.Contains("Thumb") && !b.name.Contains("Index"))
                    {
                        rightHandBone = b;
                        break;
                    }
                }
            }

            if (rightHandBone == null)
            {
                var bones = GetComponentsInChildren<Transform>(true);
                foreach (var b in bones)
                {
                    if (b.name.Contains("RightHand") && !b.name.Contains("Thumb") && !b.name.Contains("Index"))
                    {
                        rightHandBone = b;
                        break;
                    }
                }
            }
        }

        public void RefreshHandVisual()
        {
            if (currentHandItemInstance != null)
            {
                Destroy(currentHandItemInstance);
                currentHandItemInstance = null;
                activeKerisVfx = null;
            }

            bool hideItem = IsInGhostForm() || IsOwnerDead();
            ItemType equipped = hideItem ? ItemType.None : EquippedItem;

            if (flashlightController == null)
            {
                flashlightController = GetComponent<FlashlightController>();
            }
            if (flashlightController != null)
            {
                flashlightController.SetEquippedInHand(equipped == ItemType.Flashlight);
            }

            if (equipped == ItemType.None || equipped == ItemType.Flashlight) return;

            if (rightHandBone == null || !rightHandBone.gameObject.activeInHierarchy)
            {
                rightHandBone = null;
                FindRightHandBone();
            }

            if (rightHandBone == null) return;

            // Buat instance model 3D item di tangan kanan
            currentHandItemInstance = CreateHandItemVisual(equipped, rightHandBone);
        }

        private GameObject CreateHandItemVisual(ItemType type, Transform parentBone)
        {
            GameObject itemObj = new GameObject($"Equipped_{type}");
            itemObj.transform.SetParent(parentBone, false);

            // Normalisasi skala terhadap lossyScale tulang tangan agar ukuran item konsisten di semua karakter (misal Pak Vincent/Laras)
            Vector3 parentScale = parentBone.lossyScale;
            itemObj.transform.localScale = new Vector3(
                Mathf.Abs(parentScale.x) > 0.0001f ? 1f / parentScale.x : 1f,
                Mathf.Abs(parentScale.y) > 0.0001f ? 1f / parentScale.y : 1f,
                Mathf.Abs(parentScale.z) > 0.0001f ? 1f / parentScale.z : 1f
            );

            var prefab = ItemVisualUtility.LoadItemModelPrefab(type);
            if (prefab != null)
            {
                var visual = Instantiate(prefab, itemObj.transform);
                visual.name = "Model";
                CharacterType activeChar = modelManager != null ? modelManager.ActiveCharacterType : CharacterType.PakMamat;
                ItemVisualUtility.ApplyHandTransform(visual, type, activeChar);

                var cols = visual.GetComponentsInChildren<Collider>();
                foreach (var c in cols) Destroy(c);

                if (type == ItemType.Keris)
                {
                    AttachKerisSlashVfx(itemObj.transform);
                }

                return itemObj;
            }
            var fallback = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fallback.transform.SetParent(itemObj.transform, false);
            fallback.transform.localScale = Vector3.one * 0.08f;
            var fCol = fallback.GetComponent<Collider>();
            if (fCol != null) Destroy(fCol);

            return itemObj;
        }

        private void AttachKerisSlashVfx(Transform itemRoot)
        {
            GameObject vfxPrefab = kerisSlashVfxPrefab;
            if (vfxPrefab == null)
            {
                vfxPrefab = Resources.Load<GameObject>("VFX/KerisSlashVFX");
            }
#if UNITY_EDITOR
            if (vfxPrefab == null)
            {
                vfxPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/VFX/KerisSlash/Prefabs/KerisSlashVFX.prefab");
            }
#endif
            if (vfxPrefab == null || itemRoot == null) return;

            var vfxObj = Instantiate(vfxPrefab, itemRoot, false);
            vfxObj.name = "KerisSlashVFX";
            vfxObj.transform.localPosition = Vector3.zero;
            vfxObj.transform.localRotation = Quaternion.identity;
            activeKerisVfx = vfxObj.GetComponent<Pucaci.VFX.KerisSlashVfx>();
        }

        #endregion

        #region Procedural Audio Generators

        private void PlayProceduralKentonganSFX(Vector3 pos, float volume)
        {
            var tempObj = new GameObject("KentonganSound_Temp");
            tempObj.transform.position = pos;
            var src = tempObj.AddComponent<AudioSource>();
            src.spatialBlend = 0.85f;
            src.minDistance = 3f;
            src.maxDistance = 40f;
            src.volume = volume;

            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * 0.45f);
            AudioClip clip = AudioClip.Create("KentonganKnock", totalSamples, 1, sampleRate, false);
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 18f);
                float knock = Mathf.Sin(2f * Mathf.PI * 340f * t) * 0.7f
                            + Mathf.Sin(2f * Mathf.PI * 680f * t) * 0.35f
                            + Mathf.Sin(2f * Mathf.PI * 1050f * t) * 0.15f;
                float woodClick = (UnityEngine.Random.value * 2f - 1f) * Mathf.Exp(-t * 70f) * 0.5f;
                samples[i] = Mathf.Clamp((knock + woodClick) * env, -1f, 1f);
            }
            clip.SetData(samples, 0);

            src.clip = clip;
            src.Play();
            Destroy(tempObj, 0.7f);
        }

        private void PlayProceduralSlashSFX(bool isHit)
        {
            if (audioSource == null) return;
            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * (isHit ? 0.22f : 0.16f));
            AudioClip clip = AudioClip.Create("KerisSlash", totalSamples, 1, sampleRate, false);
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * (isHit ? 24f : 35f));
                float noise = (UnityEngine.Random.value * 2f - 1f) * 0.7f;
                float metallicRing = isHit ? Mathf.Sin(2f * Mathf.PI * 1400f * t) * 0.4f : 0f;
                samples[i] = (noise + metallicRing) * env;
            }
            clip.SetData(samples, 0);

            audioSource.pitch = isHit ? 1.0f : 1.25f;
            audioSource.PlayOneShot(clip);
        }

        private AudioClip CreateEtherealWhooshClip()
        {
            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * 0.35f);
            AudioClip clip = AudioClip.Create("EtherealMiss", totalSamples, 1, sampleRate, false);
            float[] samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Sin(Mathf.PI * (t / 0.35f));
                float tone = Mathf.Sin(2f * Mathf.PI * (220f + t * 400f) * t) * 0.5f;
                samples[i] = tone * env;
            }
            clip.SetData(samples, 0);
            return clip;
        }

        private AudioClip CreateHolyWardClip()
        {
            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * 0.5f);
            AudioClip clip = AudioClip.Create("HolyWard", totalSamples, 1, sampleRate, false);
            float[] samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 6f);
                float bell = Mathf.Sin(2f * Mathf.PI * 528f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 1056f * t) * 0.3f;
                samples[i] = bell * env;
            }
            clip.SetData(samples, 0);
            return clip;
        }

        private AudioClip CreateBreatheShootClip()
        {
            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * 0.2f);
            AudioClip clip = AudioClip.Create("TulupBlow", totalSamples, 1, sampleRate, false);
            float[] samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 22f);
                float breath = (UnityEngine.Random.value * 2f - 1f) * 0.8f;
                samples[i] = breath * env;
            }
            clip.SetData(samples, 0);
            return clip;
        }

        private AudioClip CreateBeepClip(float freq, float duration)
        {
            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * duration);
            AudioClip clip = AudioClip.Create("Beep", totalSamples, 1, sampleRate, false);
            float[] samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 20f);
                samples[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.4f;
            }
            clip.SetData(samples, 0);
            return clip;
        }

        #endregion
    }
}
