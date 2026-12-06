using UnityEngine;
using Mirror;

namespace Pucaci.Gameplay
{
    /// <summary>
    /// Objek Sesajen mistis yang tersebar di Desa Pucaci.
    /// Survivor harus mendekati dan menghancurkan seluruh sesajen untuk mengusir Kuntilanak dan memenangkan game.
    /// Impostor (Kuntilanak dalam wujud manusia) dapat memperbaiki kembali sesajen yang sudah hancur.
    /// </summary>
    public class SesajenItem : NetworkBehaviour
    {
        [Header("State")]
        [SyncVar(hook = nameof(OnDestroyedStateChanged))]
        private bool isDestroyed = false;

        public bool IsDestroyed => isDestroyed;

        [Header("Interaction Settings")]
        [Tooltip("Waktu yang dibutuhkan survivor untuk menghancurkan sesajen (detik)")]
        [SerializeField] private float destructionTime = 18.0f;
        public float DestructionTime => destructionTime;

        [Tooltip("Waktu yang dibutuhkan Impostor (wujud manusia) untuk memperbaiki sesajen (detik)")]
        [SerializeField] private float repairTime = 18.0f;
        public float RepairTime => repairTime;

        [Header("Visual Elements")]
        [SerializeField] private GameObject visualContainer;
        [SerializeField] private Light candleLight;
        [SerializeField] private ParticleSystem incenseSmokeParticles;

        [Header("Ruins / Remains Elements (Bekas Sesajen Hancur)")]
        [Tooltip("Kontainer objek fisik pecahan dan abu sesajen yang hancur")]
        [SerializeField] private GameObject ruinsContainer;

        [Tooltip("Cahaya pendaran bara mistis / sinyal gaib pada bekas sesajen hancur")]
        [SerializeField] private Light ruinsBeaconLight;

        [Header("Audio Elements")]
        [SerializeField] private AudioSource ambientAudio;
        [SerializeField] private AudioSource sfxAudio;
        [SerializeField] private AudioClip destroySfxClip;
        [Range(0f, 1f)]
        [SerializeField] private float destroySfxVolume = 0.85f;
        [SerializeField] private AudioClip repairSfxClip;
        [Range(0f, 1f)]
        [SerializeField] private float repairSfxVolume = 0.85f;

        [Header("Skill Check Noise Alert")]
        [SerializeField] private AudioClip skillCheckFailNoiseClip;
        [Range(0f, 1f)]
        [SerializeField] private float skillCheckFailNoiseVolume = 1.0f;
        [SerializeField] private float skillCheckFailNoiseMaxDistance = 65.0f;
        [SerializeField] private float noiseFlashDuration = 0.7f;

        private AudioSource noiseAlertAudio;
        private float noiseFlashTimer = 0f;
        private Collider rootCollider;
        private float lightOriginalIntensity = 1.6f;
        private float flickerSeed;

        private void Awake()
        {
            flickerSeed = Random.Range(0f, 100f);
            rootCollider = GetComponent<Collider>();
            if (rootCollider != null)
            {
                rootCollider.isTrigger = true;
            }
            var childColliders = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < childColliders.Length; i++)
            {
                if (childColliders[i] != null) childColliders[i].isTrigger = true;
            }
            if (candleLight != null)
            {
                lightOriginalIntensity = candleLight.intensity;
            }

            ResolveReferences();
            SetupAudios();
        }

        private void Start()
        {
            ResolveReferences();
            ApplyInitialStateVisuals();
        }

        public void ResolveReferences()
        {
            if (visualContainer == null)
            {
                var vis = transform.Find("Visual");
                if (vis != null) visualContainer = vis.gameObject;
            }

            if (ruinsContainer == null)
            {
                var r = transform.Find("Ruins");
                if (r != null) ruinsContainer = r.gameObject;
            }

            if (candleLight == null)
            {
                var cl = transform.Find("Candle_Light");
                if (cl != null) candleLight = cl.GetComponent<Light>();
            }

            if (incenseSmokeParticles == null)
            {
                var ism = transform.Find("Incense_Smoke");
                if (ism != null) incenseSmokeParticles = ism.GetComponent<ParticleSystem>();
            }

            if (ruinsBeaconLight == null && ruinsContainer != null)
            {
                var rbl = ruinsContainer.transform.Find("Ruins_Beacon");
                if (rbl != null) ruinsBeaconLight = rbl.GetComponent<Light>();
            }
        }

        private void ApplyInitialStateVisuals()
        {
            if (visualContainer != null)
            {
                visualContainer.SetActive(!isDestroyed);
            }

            if (candleLight != null)
            {
                candleLight.enabled = !isDestroyed;
            }

            if (ruinsContainer != null)
            {
                ruinsContainer.SetActive(isDestroyed);
            }

            if (ruinsBeaconLight != null)
            {
                ruinsBeaconLight.enabled = isDestroyed;
            }
        }

        private void SetupAudios()
        {
            // Pastikan tidak memutar suara ambien bising prosedural pada sesajen
            if (ambientAudio != null && ambientAudio.isPlaying)
            {
                ambientAudio.Stop();
            }

            if (sfxAudio == null)
            {
                sfxAudio = gameObject.AddComponent<AudioSource>();
                sfxAudio.playOnAwake = false;
                sfxAudio.spatialBlend = 0.65f;
                sfxAudio.minDistance = 4.0f;
                sfxAudio.maxDistance = 35.0f;
                sfxAudio.volume = 1.0f;
            }

            if (destroySfxClip == null)
            {
                destroySfxClip = Resources.Load<AudioClip>("Audio/Sesajen_Destroy");
            }

            if (repairSfxClip == null)
            {
                repairSfxClip = Resources.Load<AudioClip>("Audio/Sesajen_Repair");
            }

            if (noiseAlertAudio == null)
            {
                noiseAlertAudio = gameObject.AddComponent<AudioSource>();
                noiseAlertAudio.playOnAwake = false;
                noiseAlertAudio.spatialBlend = 0.75f;
                noiseAlertAudio.minDistance = 8.0f;
                noiseAlertAudio.maxDistance = skillCheckFailNoiseMaxDistance;
                noiseAlertAudio.volume = 1.0f;
            }

            if (skillCheckFailNoiseClip == null)
            {
                skillCheckFailNoiseClip = Resources.Load<AudioClip>("Audio/Sabotage_Spark");
                if (skillCheckFailNoiseClip == null)
                {
                    skillCheckFailNoiseClip = Resources.Load<AudioClip>("Audio/Screech_Monster");
                }
            }
        }

        private void Update()
        {
            if (noiseFlashTimer > 0f)
            {
                noiseFlashTimer = Mathf.Max(0f, noiseFlashTimer - Time.deltaTime);
            }

            if (isDestroyed)
            {
                // Pendaran bara mistis pada bekas sesajen hancur (denyut gaib)
                if (ruinsBeaconLight != null && ruinsBeaconLight.enabled)
                {
                    float pulse = 0.50f + 0.25f * Mathf.Sin(Time.time * 4f);
                    if (noiseFlashTimer > 0f)
                    {
                        pulse += 3.5f * Mathf.Abs(Mathf.Sin(Time.time * 35f));
                    }
                    ruinsBeaconLight.intensity = pulse;
                }
                return;
            }

            // Efek kedip lilin temaram mistis
            if (candleLight != null)
            {
                float noise = Mathf.PerlinNoise(Time.time * 8f, flickerSeed);
                float baseIntensity = lightOriginalIntensity * (0.85f + noise * 0.35f);
                if (noiseFlashTimer > 0f)
                {
                    baseIntensity += 4.0f * Mathf.Abs(Mathf.Sin(Time.time * 35f));
                }
                candleLight.intensity = baseIntensity;
            }
        }

        public static bool CanInteractWithSesajen()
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

        /// <summary>
        /// Dipanggil oleh survivor saat selesai menahan tombol interaksi untuk menghancurkan sesajen.
        /// </summary>
        public void DestroySesajen()
        {
            if (isDestroyed || !CanInteractWithSesajen()) return;

            if (NetworkServer.active)
            {
                isDestroyed = true;
                ExecuteDestructionEffects();
                SesajenManager.Instance?.NotifySesajenDestroyed(this);
            }
            else if (NetworkClient.active)
            {
                CmdRequestDestroy();
            }
            else
            {
                // Mode offline / singleplayer / Editor simulation
                isDestroyed = true;
                ExecuteDestructionEffects();
            }
        }

        [Command(requiresAuthority = false)]
        private void CmdRequestDestroy(NetworkConnectionToClient sender = null)
        {
            if (sender != null && sender.identity != null)
            {
                var roleManager = sender.identity.GetComponent<Pucaci.Player.PlayerRoleManager>();
                if (roleManager != null && roleManager.IsImpostor)
                {
                    Debug.Log($"[SESAJEN] CmdRequestDestroy diabaikan: Impostor hanya menipu di {gameObject.name}");
                    return;
                }
            }
            if (isDestroyed || !CanInteractWithSesajen()) return;
            isDestroyed = true;
            ExecuteDestructionEffects();
            SesajenManager.Instance?.NotifySesajenDestroyed(this);
            Debug.Log($"[SESAJEN] CmdRequestDestroy diterima server untuk {gameObject.name}");
        }

        /// <summary>
        /// Dinonaktifkan: Hantu/Impostor tidak diperbolehkan memperbaiki sesajen.
        /// </summary>
        public void RepairSesajen()
        {
            return;
        }

        [Command(requiresAuthority = false)]
        private void CmdRequestRepair()
        {
            // Hantu/Impostor tidak diperbolehkan memperbaiki sesajen
            return;
        }

        private void OnDestroyedStateChanged(bool oldVal, bool newVal)
        {
            if (newVal)
            {
                ExecuteDestructionEffects();
            }
            else
            {
                ExecuteRepairEffects();
            }
        }

        private void ExecuteDestructionEffects()
        {
            // Matikan visual utuh & efek lilin/dupa
            if (visualContainer != null)
            {
                visualContainer.SetActive(false);
            }

            if (candleLight != null)
            {
                candleLight.enabled = false;
            }

            if (incenseSmokeParticles != null)
            {
                incenseSmokeParticles.Stop();
            }

            if (ambientAudio != null && ambientAudio.isPlaying)
            {
                ambientAudio.Stop();
            }

            // Tampilkan visual bekas sesajen hancur (abu, pecahan nampan, arang, bara api gaib)
            if (ruinsContainer != null)
            {
                ruinsContainer.SetActive(true);
            }

            if (ruinsBeaconLight != null)
            {
                ruinsBeaconLight.enabled = true;
            }

            // Mainkan suara hancur & jeritan gaib
            PlayDestructionAudio();

            // Tetap aktifkan collider sebagai trigger agar pemain impostor bisa mendeteksi & memperbaikinya
            if (rootCollider != null)
            {
                rootCollider.enabled = true;
                rootCollider.isTrigger = true;
            }

            // Notifikasi ke manager objektif
            if (SesajenManager.Instance != null)
            {
                SesajenManager.Instance.NotifySesajenDestroyed(this);
            }
        }

        private void ExecuteRepairEffects()
        {
            // Sembunyikan bekas sesajen hancur
            if (ruinsContainer != null)
            {
                ruinsContainer.SetActive(false);
            }

            if (ruinsBeaconLight != null)
            {
                ruinsBeaconLight.enabled = false;
            }

            // Nyalakan kembali visual & efek lilin/dupa utuh
            if (visualContainer != null)
            {
                visualContainer.SetActive(true);
            }

            if (candleLight != null)
            {
                candleLight.enabled = true;
            }

            if (incenseSmokeParticles != null)
            {
                incenseSmokeParticles.Play();
            }

            if (ambientAudio != null && ambientAudio.clip != null && !ambientAudio.isPlaying)
            {
                ambientAudio.Play();
            }

            // Tetap jadikan trigger agar tidak menghalangi pergerakan player
            if (rootCollider != null)
            {
                rootCollider.enabled = true;
                rootCollider.isTrigger = true;
            }

            // Mainkan suara perbaikan gaib (denting lonceng/gong ritual suci)
            PlayRepairAudio();

            // Notifikasi ke manager objektif
            if (SesajenManager.Instance != null)
            {
                SesajenManager.Instance.NotifySesajenRepaired(this);
            }
        }

        private void PlayDestructionAudio()
        {
            if (sfxAudio == null || destroySfxClip == null)
            {
                SetupAudios();
            }

            AudioClip clipToPlay = destroySfxClip != null ? destroySfxClip : (sfxAudio != null ? sfxAudio.clip : null);
            if (sfxAudio != null && clipToPlay != null)
            {
                sfxAudio.PlayOneShot(clipToPlay, destroySfxVolume);
            }
        }

        private void PlayRepairAudio()
        {
            if (sfxAudio == null || repairSfxClip == null)
            {
                SetupAudios();
            }

            AudioClip clipToPlay = repairSfxClip != null ? repairSfxClip : (sfxAudio != null ? sfxAudio.clip : null);
            if (sfxAudio != null && clipToPlay != null)
            {
                sfxAudio.PlayOneShot(clipToPlay, repairSfxVolume);
            }
        }

        /// <summary>
        /// Dipanggil saat pemain meleset pada Skill Check sehingga sesajen mengeluarkan suara keras & kilatan cahaya yang membocorkan posisi.
        /// </summary>
        public void TriggerSkillCheckNoiseAlert()
        {
            if (!CanInteractWithSesajen()) return;

            if (NetworkServer.active)
            {
                RpcPlaySkillCheckNoiseAlert();
            }
            else if (NetworkClient.active)
            {
                CmdTriggerSkillCheckNoiseAlert();
            }
            else
            {
                ExecuteSkillCheckNoiseEffects();
            }
        }

        [Command(requiresAuthority = false)]
        private void CmdTriggerSkillCheckNoiseAlert()
        {
            if (!CanInteractWithSesajen()) return;
            RpcPlaySkillCheckNoiseAlert();
        }

        [ClientRpc]
        private void RpcPlaySkillCheckNoiseAlert()
        {
            ExecuteSkillCheckNoiseEffects();
        }

        private void ExecuteSkillCheckNoiseEffects()
        {
            noiseFlashTimer = noiseFlashDuration;

            if (noiseAlertAudio == null || skillCheckFailNoiseClip == null)
            {
                SetupAudios();
            }

            if (noiseAlertAudio != null && skillCheckFailNoiseClip != null)
            {
                noiseAlertAudio.maxDistance = skillCheckFailNoiseMaxDistance;
                noiseAlertAudio.PlayOneShot(skillCheckFailNoiseClip, skillCheckFailNoiseVolume);
            }
        }
    }
}
