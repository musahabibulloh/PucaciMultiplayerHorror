using System;
using System.Collections;
using UnityEngine;
using Mirror;

namespace Pucaci.Player
{
    /// <summary>
    /// Sistem nyawa (Health) untuk semua karakter, termasuk Kuntilanak dan manusia.
    /// Mengatur damage, penyembuhan, dan status kematian (TriggerDeath).
    /// Mendukung mode offline/lokal maupun multiplayer (Mirror).
    /// </summary>
    [RequireComponent(typeof(PlayerCharacterController))]
    public class PlayerHealth : NetworkBehaviour
    {
        [Header("Health Settings")]
        [Tooltip("Jumlah nyawa / darah maksimal")]
        [SerializeField] private float maxHealth = 100f;

        [SyncVar(hook = nameof(OnSyncHealthChanged))]
        [SerializeField] private float syncHealth = 100f;

        [SyncVar(hook = nameof(OnSyncDeadChanged))]
        [SerializeField] private bool syncDead = false;

        [SerializeField] private float currentHealth = 100f;
        [SerializeField] private bool isDead = false;

        [Header("Ghost Respawn Settings")]
        [Tooltip("Waktu tunggu (detik) sebelum hantu respawn kembali setelah mati")]
        [SerializeField] private float ghostRespawnDelay = 20f;
        [SerializeField] private bool autoRespawnGhost = true;
        [SerializeField] private AudioClip ghostDeathSfxClip;
        [Range(0f, 1f)]
        [SerializeField] private float ghostDeathSfxVolume = 0.75f;

        [SyncVar]
        private double ghostRespawnEndTime = 0d;

        public float CurrentHealth => (NetworkClient.active && !NetworkServer.active) ? syncHealth : currentHealth;
        public float MaxHealth => maxHealth;
        public float HealthNormalized => maxHealth > 0f ? Mathf.Clamp01(CurrentHealth / maxHealth) : 0f;
        public bool IsDead => isDead;
        public float GhostRespawnRemainingSeconds =>
            (isDead && ghostRespawnEndTime > 0d)
                ? Mathf.Max(0f, (float)(ghostRespawnEndTime - GetCurrentClockTime()))
                : 0f;

        public event Action<float, float> OnHealthChangedEvent; // current, max
        public event Action OnDeathEvent;
        public event Action OnReviveEvent;

        private PlayerCharacterController pcc;
        private PlayerCharacterController PCC => pcc != null ? pcc : (pcc = GetComponent<PlayerCharacterController>());
        private Vector3 initialSpawnPosition;
        private Quaternion initialSpawnRotation;
        private Coroutine ghostRespawnCoroutine;

        private void Awake()
        {
            pcc = GetComponent<PlayerCharacterController>();
            currentHealth = maxHealth;
            isDead = false;
            initialSpawnPosition = transform.position;
            initialSpawnRotation = transform.rotation;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            currentHealth = maxHealth;
            syncHealth = maxHealth;
            isDead = false;
            syncDead = false;
            ghostRespawnEndTime = 0d;
            initialSpawnPosition = transform.position;
            initialSpawnRotation = transform.rotation;
        }

        private double GetCurrentClockTime()
        {
            return (NetworkClient.active || NetworkServer.active) ? NetworkTime.time : Time.timeAsDouble;
        }

        private bool IsGhostPlayer()
        {
            var roleManager = GetComponent<PlayerRoleManager>();
            if (roleManager != null) return roleManager.IsImpostor;
            return GetComponent<KuntilanakGhostVanish>() != null;
        }

        public void TakeDamage(float amount)
        {
            if (isDead || amount <= 0f) return;

            if (netIdentity != null && isClient && !isServer)
            {
                CmdTakeDamage(amount);
            }
            else
            {
                ApplyDamage(amount);
            }
        }

        [Command]
        private void CmdTakeDamage(float amount)
        {
            ApplyDamage(amount);
        }

        private void ApplyDamage(float amount)
        {
            if (isDead) return;

            currentHealth = Mathf.Max(0f, currentHealth - amount);
            if (netIdentity != null && (isServer || NetworkServer.active))
            {
                syncHealth = currentHealth;
            }
            OnHealthChangedEvent?.Invoke(currentHealth, maxHealth);

            if (currentHealth <= 0f)
            {
                Die();
            }
            else
            {
                TriggerHitReaction();
            }
        }

        /// <summary>
        /// Langsung menghabisi karakter (contoh: hasil cekikan mematikan 5 detik Kuntilanak).
        /// </summary>
        public void Kill()
        {
            if (netIdentity != null && isClient && !isServer)
            {
                CmdTakeDamage(maxHealth * 2f);
                return;
            }
            Die();
        }

        public void Die()
        {
            if (isDead) return;

            isDead = true;
            currentHealth = 0f;
            if (netIdentity != null && (isServer || NetworkServer.active))
            {
                syncDead = true;
                syncHealth = 0f;
            }

            if (PCC != null)
            {
                PCC.TriggerDeath();
            }

            var choke = GetComponent<KuntilanakChokeMechanic>();
            if (choke != null)
            {
                choke.SetBeingChoked(false, null);
            }

            GetComponent<FlashlightController>()?.SetDeadState(true);
            if (netIdentity == null || !NetworkClient.active || isServer || NetworkServer.active)
            {
                GetComponent<Pucaci.Inventory.PlayerInventory>()?.DropKerisOnDeath();
            }
            GetComponent<Pucaci.Inventory.PlayerInventory>()?.RefreshForLifeStateChanged(true);

            OnDeathEvent?.Invoke();

            if (IsGhostPlayer())
            {
                StartGhostDeathDispersion();
            }
            else
            {
                SetGhostVisualsVisible(false);
            }

            if (Pucaci.Gameplay.SesajenManager.Instance != null)
            {
                Pucaci.Gameplay.SesajenManager.Instance.CheckSurvivorElimination();
            }

            bool canScheduleRespawn = autoRespawnGhost && IsGhostPlayer() &&
                (netIdentity == null || !NetworkClient.active || isServer || NetworkServer.active);
            if (canScheduleRespawn)
            {
                ghostRespawnEndTime = GetCurrentClockTime() + ghostRespawnDelay;
                if (ghostRespawnCoroutine != null)
                {
                    StopCoroutine(ghostRespawnCoroutine);
                }
                ghostRespawnCoroutine = StartCoroutine(GhostRespawnRoutine());
            }
        }

        private IEnumerator GhostRespawnRoutine()
        {
            yield return new WaitForSeconds(ghostRespawnDelay);
            ghostRespawnCoroutine = null;

            if (this == null || !isDead) yield break;
            if (Pucaci.Gameplay.SesajenManager.Instance != null && Pucaci.Gameplay.SesajenManager.Instance.IsGameOver)
            {
                yield break;
            }

            Transform startPos = NetworkManager.singleton != null ? NetworkManager.singleton.GetStartPosition() : null;
            Vector3 respawnPos = startPos != null ? startPos.position : initialSpawnPosition;
            Quaternion respawnRot = startPos != null ? startPos.rotation : initialSpawnRotation;

            transform.SetPositionAndRotation(respawnPos, respawnRot);
            if (netIdentity != null && (isServer || NetworkServer.active))
            {
                RpcTeleportBeforeRevive(respawnPos, respawnRot);
            }

            if (TryGetComponent<PlayerRoleManager>(out var roleMgr) && roleMgr.IsImpostor)
            {
                roleMgr.ForceRevertToHumanOnRespawn();
            }

            Revive(1.0f);
            Debug.Log($"[PlayerHealth] Hantu respawn kembali setelah {ghostRespawnDelay:0} detik.");
        }

        [ClientRpc]
        private void RpcTeleportBeforeRevive(Vector3 respawnPos, Quaternion respawnRot)
        {
            transform.SetPositionAndRotation(respawnPos, respawnRot);
        }

        public void Heal(float amount)
        {
            if (isDead || amount <= 0f) return;

            if (netIdentity != null && isClient && !isServer)
            {
                CmdHeal(amount);
            }
            else
            {
                currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
                if (netIdentity != null && (isServer || NetworkServer.active))
                {
                    syncHealth = currentHealth;
                }
                OnHealthChangedEvent?.Invoke(currentHealth, maxHealth);
            }
        }

        [Command]
        private void CmdHeal(float amount)
        {
            currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
            if (netIdentity != null && (isServer || NetworkServer.active))
            {
                syncHealth = currentHealth;
            }
            OnHealthChangedEvent?.Invoke(currentHealth, maxHealth);
        }

        public void Revive(float healthPercent = 1.0f)
        {
            if (!isDead) return;
            if (!IsGhostPlayer()) return;

            if (ghostRespawnCoroutine != null)
            {
                StopCoroutine(ghostRespawnCoroutine);
                ghostRespawnCoroutine = null;
            }
            if (ghostDispersionCoroutine != null)
            {
                StopCoroutine(ghostDispersionCoroutine);
                ghostDispersionCoroutine = null;
            }
            ghostRespawnEndTime = 0d;

            isDead = false;
            currentHealth = maxHealth * Mathf.Clamp01(healthPercent);
            if (netIdentity != null && (isServer || NetworkServer.active))
            {
                syncDead = false;
                syncHealth = currentHealth;
            }

            if (IsGhostPlayer() && (netIdentity == null || !NetworkClient.active || isServer || NetworkServer.active))
            {
                if (TryGetComponent<PlayerRoleManager>(out var roleMgr))
                {
                    roleMgr.ForceRevertToHumanOnRespawn();
                }
            }

            SetGhostVisualsVisible(true);
            GetComponent<FlashlightController>()?.SetDeadState(false);
            GetComponent<Pucaci.Inventory.PlayerInventory>()?.RefreshForLifeStateChanged(false);

            if (PCC != null)
            {
                PCC.TriggerGetUp();
            }

            var bodyCol = GetComponent<CapsuleCollider>();
            if (bodyCol != null && !isLocalPlayer)
            {
                bodyCol.enabled = true;
            }

            OnHealthChangedEvent?.Invoke(currentHealth, maxHealth);
            OnReviveEvent?.Invoke();
        }

        private void OnSyncHealthChanged(float oldHealth, float newHealth)
        {
            currentHealth = newHealth;
            OnHealthChangedEvent?.Invoke(newHealth, maxHealth);
            if (newHealth < oldHealth && newHealth > 0f && !isDead)
            {
                TriggerHitReaction();
            }
        }

        private Coroutine hitFlashCoroutine;
        private Coroutine ghostDispersionCoroutine;
        private static Material cachedDustMat;
        private static Material cachedEmberMat;

        private void StartGhostDeathDispersion()
        {
            if (!gameObject.activeInHierarchy) return;
            if (ghostDispersionCoroutine != null)
            {
                StopCoroutine(ghostDispersionCoroutine);
            }
            ghostDispersionCoroutine = StartCoroutine(GhostDeathDispersionRoutine());
        }

        private IEnumerator GhostDeathDispersionRoutine()
        {
            Vector3 centerPos = transform.position + Vector3.up * 1.0f;
            SpawnGhostDispersionVFX(centerPos);
            PlayGhostDeathSFX(centerPos);
            yield return new WaitForSeconds(0.45f);
            if (isDead)
            {
                SetGhostVisualsVisible(false);
            }
            ghostDispersionCoroutine = null;
        }

        private void PlayGhostDeathSFX(Vector3 position)
        {
            AudioClip clip = ghostDeathSfxClip;
#if UNITY_EDITOR
            if (clip == null)
            {
                clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Game/Audio/Ghost_Death_Dispersion.wav");
                ghostDeathSfxClip = clip;
            }
#endif
            if (clip == null)
            {
                clip = CreateProceduralGhostDeathClip();
            }
            if (clip == null) return;

            float mult = 0.8f;
            if (Pucaci.UI.SettingsManager.Instance != null)
            {
                mult = Mathf.Clamp01(Pucaci.UI.SettingsManager.Instance.MasterVolume) *
                       Mathf.Clamp01(Pucaci.UI.SettingsManager.Instance.SfxVolume);
            }

            var sfxObj = new GameObject("GhostDeathSFX");
            sfxObj.transform.position = position;
            var src = sfxObj.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = ghostDeathSfxVolume * mult;
            src.spatialBlend = 0.85f;
            src.minDistance = 2.5f;
            src.maxDistance = 28f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.Play();
            Destroy(sfxObj, clip.length + 0.25f);
        }

        private static AudioClip CreateProceduralGhostDeathClip()
        {
            const int sr = 22050;
            const float dur = 1.4f;
            int total = Mathf.RoundToInt(sr * dur);
            float[] samples = new float[total];
            float phase = 0f;

            for (int i = 0; i < total; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Min(1f, t / 0.05f) * Mathf.Exp(-t * 2.4f);
                float freq = 180f + 360f * Mathf.Exp(-t * 2.5f);
                phase += (2f * Mathf.PI * freq) / sr;
                float wail = Mathf.Sin(phase) * 0.45f;
                float dust = (UnityEngine.Random.value * 2f - 1f) * 0.35f * Mathf.Exp(-t * 1.8f);
                samples[i] = Mathf.Clamp((wail + dust) * env, -1f, 1f);
            }

            var clip = AudioClip.Create("GhostDeathProcedural", total, 1, sr, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void SetGhostVisualsVisible(bool visible)
        {
            var renderers = GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r != null) r.enabled = visible;
            }

            var canvases = GetComponentsInChildren<Canvas>(true);
            foreach (var c in canvases)
            {
                if (c != null) c.enabled = visible;
            }
        }

        private static Texture2D CreateSoftDustTexture(bool irregularFlake)
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (irregularFlake)
                    {
                        float angle = Mathf.Atan2(dy, dx);
                        float wobble = 0.16f * Mathf.Sin(angle * 3f + 0.7f) + 0.1f * Mathf.Cos(angle * 5f - 1.1f);
                        dist += wobble;
                    }
                    float alpha = Mathf.Clamp01(1f - dist);
                    alpha = alpha * alpha * (3f - 2f * alpha);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Material CreateTransparentParticleMaterial(bool additive, bool irregularFlake)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            var mat = new Material(shader);
            var tex = CreateSoftDustTexture(irregularFlake);
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_SrcBlend"))
            {
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            }
            if (mat.HasProperty("_DstBlend"))
            {
                mat.SetFloat("_DstBlend", additive
                    ? (float)UnityEngine.Rendering.BlendMode.One
                    : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            }

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive)
            {
                mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            }
            else
            {
                mat.EnableKeyword("_ALPHABLEND_ON");
            }
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = 3100;
            return mat;
        }

        private SkinnedMeshRenderer FindPrimaryGhostSkinnedMesh()
        {
            var skinned = GetComponentsInChildren<SkinnedMeshRenderer>(false);
            foreach (var smr in skinned)
            {
                if (smr != null && smr.enabled && smr.sharedMesh != null && !smr.gameObject.name.Contains("Outline"))
                {
                    return smr;
                }
            }
            return null;
        }

        private void SpawnGhostDispersionVFX(Vector3 centerPos)
        {
            var vfxObj = new GameObject("GhostDeathDispersionVFX");
            vfxObj.transform.position = centerPos;

            if (cachedDustMat == null) cachedDustMat = CreateTransparentParticleMaterial(false, true);
            if (cachedEmberMat == null) cachedEmberMat = CreateTransparentParticleMaterial(true, false);

            var targetSmr = FindPrimaryGhostSkinnedMesh();
            Vector3 driftDir = (transform.right * 1.4f + Vector3.up * 0.85f - transform.forward * 0.4f).normalized;

            // Layer 1: Thanos-snap ash/dust flakes peeling directly off the ghost silhouette
            var dustObj = new GameObject("ThanosDustFlakes");
            dustObj.transform.SetParent(vfxObj.transform, false);
            var dustPs = dustObj.AddComponent<ParticleSystem>();
            var main = dustPs.main;
            main.duration = 0.75f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.11f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = -0.08f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 420;

            var emission = dustPs.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.0f, 120),
                new ParticleSystem.Burst(0.14f, 130),
                new ParticleSystem.Burst(0.30f, 110)
            });

            var shape = dustPs.shape;
            shape.enabled = true;
            if (targetSmr != null)
            {
                shape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
                shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
                shape.skinnedMeshRenderer = targetSmr;
            }
            else
            {
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(0.7f, 1.8f, 0.5f);
            }

            var vel = dustPs.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(driftDir.x * 0.9f, driftDir.x * 2.4f);
            vel.y = new ParticleSystem.MinMaxCurve(0.35f, 1.35f);
            vel.z = new ParticleSystem.MinMaxCurve(driftDir.z * 0.9f, driftDir.z * 2.4f);

            var noise = dustPs.noise;
            noise.enabled = true;
            noise.strength = new ParticleSystem.MinMaxCurve(0.45f, 1.15f);
            noise.frequency = 1.8f;
            noise.scrollSpeed = 0.6f;

            var rotOverLife = dustPs.rotationOverLifetime;
            rotOverLife.enabled = true;
            rotOverLife.z = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f);

            var sizeOverLife = dustPs.sizeOverLifetime;
            sizeOverLife.enabled = true;
            var sizeCurve = new AnimationCurve(
                new Keyframe(0f, 0.75f),
                new Keyframe(0.25f, 1.0f),
                new Keyframe(1f, 0.05f)
            );
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var colorOverLife = dustPs.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.85f, 0.78f, 0.74f), 0f),
                    new GradientColorKey(new Color(0.42f, 0.34f, 0.36f), 0.45f),
                    new GradientColorKey(new Color(0.14f, 0.10f, 0.14f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.75f, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                }
            );
            colorOverLife.color = grad;

            var dustRend = dustObj.GetComponent<ParticleSystemRenderer>();
            dustRend.sharedMaterial = cachedDustMat;

            // Layer 2: Subtle crimson/amber spirit embers inside the dust
            var emberObj = new GameObject("SpiritEmbers");
            emberObj.transform.SetParent(vfxObj.transform, false);
            var emberPs = emberObj.AddComponent<ParticleSystem>();
            var emMain = emberPs.main;
            emMain.duration = 0.65f;
            emMain.loop = false;
            emMain.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.5f);
            emMain.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.65f);
            emMain.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.07f);
            emMain.gravityModifier = -0.15f;
            emMain.simulationSpace = ParticleSystemSimulationSpace.World;
            emMain.maxParticles = 120;

            var emEmission = emberPs.emission;
            emEmission.enabled = true;
            emEmission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.05f, 45),
                new ParticleSystem.Burst(0.22f, 45)
            });

            var emShape = emberPs.shape;
            emShape.enabled = true;
            if (targetSmr != null)
            {
                emShape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
                emShape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
                emShape.skinnedMeshRenderer = targetSmr;
            }
            else
            {
                emShape.shapeType = ParticleSystemShapeType.Sphere;
                emShape.radius = 0.45f;
            }

            var emVel = emberPs.velocityOverLifetime;
            emVel.enabled = true;
            emVel.space = ParticleSystemSimulationSpace.World;
            emVel.x = new ParticleSystem.MinMaxCurve(driftDir.x * 0.8f, driftDir.x * 2.0f);
            emVel.y = new ParticleSystem.MinMaxCurve(0.4f, 1.4f);
            emVel.z = new ParticleSystem.MinMaxCurve(driftDir.z * 0.8f, driftDir.z * 2.0f);

            var emNoise = emberPs.noise;
            emNoise.enabled = true;
            emNoise.strength = 0.7f;
            emNoise.frequency = 2.0f;

            var emCol = emberPs.colorOverLifetime;
            emCol.enabled = true;
            var emGrad = new Gradient();
            emGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.55f, 0.35f), 0f),
                    new GradientColorKey(new Color(0.85f, 0.15f, 0.45f), 0.5f),
                    new GradientColorKey(new Color(0.25f, 0.02f, 0.15f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.9f, 0f),
                    new GradientAlphaKey(0.55f, 0.5f),
                    new GradientAlphaKey(0f, 1f)
                }
            );
            emCol.color = emGrad;

            var emRend = emberObj.GetComponent<ParticleSystemRenderer>();
            emRend.sharedMaterial = cachedEmberMat;

            Destroy(vfxObj, 3.2f);
        }

        private void TriggerHitReaction()
        {
            if (netIdentity == null || isLocalPlayer)
            {
                Pucaci.UI.ChokeHUDUI.Instance?.TriggerRedHitFlash(0.85f);
            }

            var modelMgr = GetComponent<CharacterModelManager>();
            bool isKuntiModel = modelMgr != null && modelMgr.ActiveCharacterType == CharacterType.Kuntilanak;
            if (isKuntiModel && PCC != null)
            {
                PCC.TriggerHit();
            }

            if (gameObject.activeInHierarchy)
            {
                if (hitFlashCoroutine != null)
                {
                    StopCoroutine(hitFlashCoroutine);
                }
                hitFlashCoroutine = StartCoroutine(HitFlashRoutine());
            }
        }

        private IEnumerator HitFlashRoutine()
        {
            var renderers = GetComponentsInChildren<Renderer>(false);
            var propBlock = new MaterialPropertyBlock();
            Color flashColor = new Color(1f, 0.22f, 0.22f, 1f);

            foreach (var r in renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(propBlock);
                propBlock.SetColor("_BaseColor", flashColor);
                propBlock.SetColor("_Color", flashColor);
                propBlock.SetColor("_EmissionColor", new Color(0.8f, 0.1f, 0.1f, 1f));
                r.SetPropertyBlock(propBlock);
            }

            yield return new WaitForSeconds(0.14f);

            propBlock.Clear();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                r.SetPropertyBlock(null);
            }

            hitFlashCoroutine = null;
        }

        private void OnSyncDeadChanged(bool oldDead, bool newDead)
        {
            isDead = newDead;
            if (newDead)
            {
                if (PCC != null)
                {
                    PCC.TriggerDeath();
                }

                var choke = GetComponent<KuntilanakChokeMechanic>();
                if (choke != null)
                {
                    choke.SetBeingChoked(false, null);
                }

                var bodyCol = GetComponent<CapsuleCollider>();
                if (bodyCol != null)
                {
                    bodyCol.enabled = false;
                }

                var nt = GetComponent<Mirror.NetworkTransformBase>();
                if (nt != null)
                {
                    nt.enabled = false;
                }

                GetComponent<FlashlightController>()?.SetDeadState(true);
                GetComponent<Pucaci.Inventory.PlayerInventory>()?.RefreshForLifeStateChanged(true);

                OnDeathEvent?.Invoke();

                if (IsGhostPlayer())
                {
                    StartGhostDeathDispersion();
                }
                else
                {
                    SetGhostVisualsVisible(false);
                }
            }
            else if (!newDead)
            {
                if (ghostDispersionCoroutine != null)
                {
                    StopCoroutine(ghostDispersionCoroutine);
                    ghostDispersionCoroutine = null;
                }
                if (IsGhostPlayer() && (netIdentity == null || !NetworkClient.active || isServer || NetworkServer.active))
            {
                if (TryGetComponent<PlayerRoleManager>(out var roleMgr))
                {
                    roleMgr.ForceRevertToHumanOnRespawn();
                }
            }

            SetGhostVisualsVisible(true);
                GetComponent<FlashlightController>()?.SetDeadState(false);
                GetComponent<Pucaci.Inventory.PlayerInventory>()?.RefreshForLifeStateChanged(false);

                if (PCC != null)
                {
                    PCC.TriggerGetUp();
                }

                var bodyCol = GetComponent<CapsuleCollider>();
                if (bodyCol != null && !isLocalPlayer)
                {
                    bodyCol.enabled = true;
                }

                var nt = GetComponent<Mirror.NetworkTransformBase>();
                if (nt != null)
                {
                    nt.enabled = true;
                }

                OnReviveEvent?.Invoke();
            }
        }
    }
}
