using Mirror;
using UnityEngine;
using Pucaci.Network;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Pucaci.Player
{
    [DisallowMultipleComponent]
    public class CharacterModelManager : NetworkBehaviour
    {
        [Header("Character Models")]
        [Tooltip("Root GameObject model Laras")]
        [SerializeField] private GameObject modelLaras;

        [Tooltip("Root GameObject model Pak Mamat")]
        [SerializeField] private GameObject modelPakMamat;

        [Tooltip("Root GameObject model Kuntilanak")]
        [SerializeField] private GameObject modelKuntilanak;

        [Tooltip("Root GameObject model Pak Vincent")]
        [SerializeField] private GameObject modelPakVincent;

        [Tooltip("Root GameObject model Rocky")]
        [SerializeField] private GameObject modelRocky;

        [Header("First-Person Custom Meshes")]
        [Tooltip("Mesh khusus tangan saja untuk Pak Mamat di tampilan FPP")]
        [SerializeField] private Mesh pakMamatArmsMesh;
        [Tooltip("Mesh tubuh utuh asli Pak Mamat (Cube) untuk tampilan TPP")]
        [SerializeField] private Mesh pakMamatFullBodyMesh;

        [Header("Component References")]
        [SerializeField] private PlayerCharacterController characterController;
        [SerializeField] private FlashlightController flashlightController;
        [SerializeField] private PlayerFootstepAudio footstepAudio;
        [SerializeField] private PlayerNetworkSetup networkSetup;
        [SerializeField] private KuntilanakGhostVanish ghostVanish;

        [Header("Development Tools")]
        [Tooltip("Aktifkan shortcut tombol [9] untuk berganti karakter saat development")]
        [SerializeField] private bool enableDevCharacterSwitch = true;

        [SyncVar(hook = nameof(OnCharacterIndexChanged))]
        private int characterIndex = -1;
        private int localCharacterIndex = -1;

        public event System.Action<CharacterType> OnCharacterChanged;

        public CharacterType ActiveCharacterType => (CharacterType)Mathf.Max(0, (characterIndex >= 0 ? characterIndex : localCharacterIndex));

        private void Update()
        {
            if (!enableDevCharacterSwitch) return;

            bool isLocal = (netIdentity == null || (!NetworkClient.active && !NetworkServer.active) || isLocalPlayer);
            if (!isLocal) return;

            bool pressed9 = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                pressed9 = Keyboard.current.digit9Key.wasPressedThisFrame || Keyboard.current.numpad9Key.wasPressedThisFrame;
            }
#else
            pressed9 = Input.GetKeyDown(KeyCode.Alpha9) || Input.GetKeyDown(KeyCode.Keypad9);
#endif
            if (pressed9)
            {
                int nextIdx = ((int)ActiveCharacterType + 1) % 5;
                CharacterType nextChar = (CharacterType)nextIdx;
                SelectCharacter(nextChar);
                Pucaci.UI.PlayerInventoryUI.Instance?.ShowToastFeedback($"[DEV] Karakter: {CharacterSelectionData.GetCharacterName(nextChar)}");
            }
        }
        public GameObject ActiveModel
        {
            get
            {
                int idx = characterIndex >= 0 ? characterIndex : localCharacterIndex;
                return (idx == 4) ? modelRocky : ((idx == 3) ? modelPakVincent : ((idx == 2) ? modelKuntilanak : ((idx == 1) ? modelPakMamat : modelLaras)));
            }
        }

        private void Awake()
        {
            if (characterController == null) characterController = GetComponent<PlayerCharacterController>();
            if (flashlightController == null) flashlightController = GetComponent<FlashlightController>();
            if (footstepAudio == null) footstepAudio = GetComponent<PlayerFootstepAudio>();
            if (networkSetup == null) networkSetup = GetComponent<PlayerNetworkSetup>();
            if (ghostVanish == null) ghostVanish = GetComponent<KuntilanakGhostVanish>();

            AutoResolveModels();
        }

        private void Start()
        {
            // Jika mode offline / singleplayer: acak 1 warga (0 = Laras, 1 = Pak Mamat, 3 = Pak Vincent, 4 = Rocky)
            if (!NetworkClient.active && !NetworkServer.active)
            {
                int[] villagers = { 0, 1, 3, 4 };
                int randomVillager = villagers[UnityEngine.Random.Range(0, villagers.Length)];
                ApplyCharacter(randomVillager);
            }
            else if (characterIndex >= 0)
            {
                ApplyCharacter(characterIndex);
            }
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();

            // Karakter ditentukan secara server-authoritative (acak oleh server, tidak bisa dipilih manual)
            if (characterIndex >= 0)
            {
                ApplyCharacter(characterIndex);
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            if (characterIndex >= 0)
            {
                ApplyCharacter(characterIndex);
            }
        }

        [Server]
        public void SetServerCharacter(int index)
        {
            characterIndex = Mathf.Clamp(index, 0, 4);
        }

        [Command]
        private void CmdSetCharacter(int index)
        {
            characterIndex = index;
        }

        private void OnCharacterIndexChanged(int oldIndex, int newIndex)
        {
            ApplyCharacter(newIndex);
        }

        public void AutoResolveModels()
        {
            if (modelLaras == null)
            {
                var t = transform.Find("Model_Laras") ?? transform.Find("Model");
                if (t != null) modelLaras = t.gameObject;
            }

            if (modelPakMamat == null)
            {
                var t = transform.Find("Model_PakMamat") ?? transform.Find("Model_Mamat");
                if (t != null) modelPakMamat = t.gameObject;
            }

            if (modelKuntilanak == null)
            {
                var t = transform.Find("Model_Kuntilanak") ?? transform.Find("Model_Kunti");
                if (t != null) modelKuntilanak = t.gameObject;
            }

            if (modelPakVincent == null)
            {
                var t = transform.Find("Model_PakVincent") ?? transform.Find("Model_Vincent");
                if (t != null) modelPakVincent = t.gameObject;
            }

            if (modelRocky == null)
            {
                var t = transform.Find("Model_Rocky") ?? transform.Find("Model_MasRocky");
                if (t != null) modelRocky = t.gameObject;
            }

            if (pakMamatArmsMesh == null)
            {
#if UNITY_EDITOR
                pakMamatArmsMesh = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>("Assets/_Game/Models/Character/Pak Mamat/PakMamat_ArmsOnly.asset");
#endif
            }

            if (pakMamatFullBodyMesh == null && modelPakMamat != null)
            {
                var smr = modelPakMamat.GetComponentInChildren<SkinnedMeshRenderer>();
                if (smr != null && smr.sharedMesh != null && smr.sharedMesh != pakMamatArmsMesh)
                {
                    pakMamatFullBodyMesh = smr.sharedMesh;
                }
            }

            if (pakMamatFullBodyMesh == null)
            {
#if UNITY_EDITOR
                var assets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/_Game/Models/Character/Pak Mamat/Breathing Idle.fbx");
                foreach (var a in assets)
                {
                    if (a is Mesh m && m.name == "Cube")
                    {
                        pakMamatFullBodyMesh = m;
                        break;
                    }
                }
#endif
            }

            // Pasang Toon Outline kartunis ramping & tegas ala comic cartoon (Inverted Hull) ke setiap model
            if (modelLaras != null) Pucaci.Rendering.ToonOutlineApplier.ApplyTo(modelLaras, 3.8f);
            if (modelPakMamat != null) Pucaci.Rendering.ToonOutlineApplier.ApplyTo(modelPakMamat, 3.8f);
            if (modelKuntilanak != null) Pucaci.Rendering.ToonOutlineApplier.ApplyTo(modelKuntilanak, 3.8f);
            if (modelPakVincent != null) Pucaci.Rendering.ToonOutlineApplier.ApplyTo(modelPakVincent, 3.8f);
            if (modelRocky != null) Pucaci.Rendering.ToonOutlineApplier.ApplyTo(modelRocky, 3.8f);
        }

        public Mesh GetOriginalFullBodyMesh(CharacterType type)
        {
            if (type == CharacterType.PakMamat) return pakMamatFullBodyMesh;
            if (type == CharacterType.Laras && modelLaras != null) return modelLaras.GetComponentInChildren<SkinnedMeshRenderer>()?.sharedMesh;
            if (type == CharacterType.Kuntilanak && modelKuntilanak != null) return modelKuntilanak.GetComponentInChildren<SkinnedMeshRenderer>()?.sharedMesh;
            if (type == CharacterType.PakVincent && modelPakVincent != null) return modelPakVincent.GetComponentInChildren<SkinnedMeshRenderer>()?.sharedMesh;
            if (type == CharacterType.Rocky && modelRocky != null) return modelRocky.GetComponentInChildren<SkinnedMeshRenderer>()?.sharedMesh;
            return null;
        }

        public void SelectCharacter(CharacterType type)
        {
            CharacterSelectionData.CurrentCharacter = type;
            int idx = (int)type;
            ApplyCharacter(idx);

            if (netIdentity != null && isLocalPlayer && NetworkClient.isConnected)
            {
                CmdSetCharacter(idx);
            }
        }

        public void ApplyCharacter(int index)
        {
            int clamped = Mathf.Clamp(index, 0, 4);
            localCharacterIndex = clamped;
            if (netIdentity != null && (isServer || NetworkServer.active))
            {
                characterIndex = clamped;
            }

            AutoResolveModels();

            int activeIdx = characterIndex >= 0 ? characterIndex : localCharacterIndex;
            bool isLaras = (activeIdx == 0);
            bool isMamat = (activeIdx == 1);
            bool isKunti = (activeIdx == 2);
            bool isVincent = (activeIdx == 3);
            bool isRocky = (activeIdx == 4);

            if (modelLaras != null) modelLaras.SetActive(isLaras);
            if (modelPakMamat != null)
            {
                // Jika Pak Mamat sedang dinonaktifkan, pastikan mesh-nya dikembalikan ke full-body
                // agar tidak tertinggal dalam keadaan terpotong (tangan saja)
                if (!isMamat && pakMamatFullBodyMesh != null)
                {
                    var mamatSmr = modelPakMamat.GetComponentInChildren<SkinnedMeshRenderer>();
                    if (mamatSmr != null)
                    {
                        mamatSmr.sharedMesh = pakMamatFullBodyMesh;
                    }
                }
                modelPakMamat.SetActive(isMamat);
            }
            if (modelKuntilanak != null) modelKuntilanak.SetActive(isKunti);
            if (modelPakVincent != null) modelPakVincent.SetActive(isVincent);
            if (modelRocky != null) modelRocky.SetActive(isRocky);

            GameObject targetModelObj = isRocky ? modelRocky : (isVincent ? modelPakVincent : (isKunti ? modelKuntilanak : (isMamat ? modelPakMamat : modelLaras)));
            if (targetModelObj == null) return;

            // Armature & Mesh FBX Pak Vincent memiliki offset X = +0.716134f bawaan export Blender.
            // Berikan kompensasi offset X negatif agar seluruh tubuh dan tulangnya tepat di tengah (center)
            Vector3 modelOffset = isVincent ? new Vector3(-0.716134f, 0f, 0f) : Vector3.zero;

            Transform targetTransform = targetModelObj.transform;
            targetTransform.localPosition = modelOffset;

            Animator targetAnim = targetModelObj.GetComponent<Animator>() ?? targetModelObj.GetComponentInChildren<Animator>();
            if (targetAnim != null)
            {
                targetAnim.applyRootMotion = false;
            }

            SkinnedMeshRenderer targetRenderer = targetModelObj.GetComponentInChildren<SkinnedMeshRenderer>();
            var applier = Pucaci.Rendering.ToonOutlineApplier.ApplyTo(targetModelObj, 3.8f);
            if (applier != null)
            {
                applier.ApplyOutline();
                applier.SetOutlineEnabled(true);
            }

            bool isLocal = true;
            try { isLocal = isLocalPlayer; } catch {}

            if (characterController != null)
            {
                Mesh customFppMesh = (isMamat && isLocal) ? pakMamatArmsMesh : null;
                Mesh targetFullBodyMesh = isMamat ? pakMamatFullBodyMesh : (targetRenderer != null ? targetRenderer.sharedMesh : null);
                characterController.SetupCharacterModel(targetTransform, targetAnim, targetRenderer, customFppMesh, isKunti, modelOffset, targetFullBodyMesh);
            }

            if (flashlightController != null)
            {
                flashlightController.SetupFlashlightModel(targetTransform);
            }

            if (footstepAudio != null)
            {
                footstepAudio.SetupFootstepBones(targetTransform, isKunti);
            }

            if (ghostVanish != null)
            {
                ghostVanish.SetKuntilanakActive(isKunti, targetTransform);
            }

            if (networkSetup != null)
            {
                if (targetRenderer != null) networkSetup.SetupRenderer(targetRenderer);
                string charName = CharacterSelectionData.GetCharacterName((CharacterType)clamped);
                networkSetup.UpdateNameTagText(charName);
            }

            OnCharacterChanged?.Invoke(ActiveCharacterType);
        }
    }
}
