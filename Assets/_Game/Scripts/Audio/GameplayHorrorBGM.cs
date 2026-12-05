using System.Collections;
using UnityEngine;
using Pucaci.UI;

namespace Pucaci.Audio
{
    /// <summary>
    /// Mengelola backsound horor dan ambien malam desa selama gameplay berlangsung.
    /// Tersinkronisasi dengan pengaturan MasterVolume dan MusicVolume dari SettingsManager.
    /// </summary>
    public class GameplayHorrorBGM : MonoBehaviour
    {
        public static GameplayHorrorBGM Instance { get; private set; }

        [Header("BGM & Ambience Clips")]
        [SerializeField] private AudioClip ambienceLoopClip;
        [SerializeField] private AudioClip tensionBgmClip;
        [SerializeField] private AudioClip[] eerieAccentClips;

        [Header("Volume Settings")]
        [Range(0f, 1f)]
        [SerializeField] private float ambienceBaseVolume = 0.38f;
        [Range(0f, 1f)]
        [SerializeField] private float tensionBgmBaseVolume = 0.24f;
        [Range(0f, 1f)]
        [SerializeField] private float accentBaseVolume = 0.28f;

        [Header("Eerie Accent Timing (detik)")]
        [SerializeField] private Vector2 accentIntervalRange = new Vector2(22f, 45f);

        private AudioSource ambienceSource;
        private AudioSource tensionSource;
        private AudioSource accentSource;
        private float currentFade = 0f;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // Pastikan volume BGM cukup terdengar meski nilai serialisasi di scene sebelumnya sangat kecil
            ambienceBaseVolume = Mathf.Max(ambienceBaseVolume, 0.35f);
            tensionBgmBaseVolume = Mathf.Max(tensionBgmBaseVolume, 0.22f);
            accentBaseVolume = Mathf.Max(accentBaseVolume, 0.26f);

            SetupSources();
            ResolveFallbackClipsInEditor();
        }

        private void Start()
        {
            if (SettingsManager.Instance != null)
            {
                SettingsManager.Instance.OnSettingsChanged += ApplyVolumeSettings;
            }

            StartPlayback();
            StartCoroutine(FadeInRoutine());
            StartCoroutine(EerieAccentRoutine());
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (SettingsManager.Instance != null)
            {
                SettingsManager.Instance.OnSettingsChanged -= ApplyVolumeSettings;
            }
        }

        private void SetupSources()
        {
            ambienceSource = Create2DSource("AmbienceSource", true);
            tensionSource = Create2DSource("TensionSource", true);
            accentSource = Create2DSource("AccentSource", false);
        }

        private AudioSource Create2DSource(string childName, bool loop)
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f;
            src.volume = 0f;
            return src;
        }

        private void ResolveFallbackClipsInEditor()
        {
#if UNITY_EDITOR
            if (ambienceLoopClip == null)
            {
                ambienceLoopClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                    "Assets/_Game/Audio/Ambience/Pucaci_Horror_Environment.wav");
            }
            if (tensionBgmClip == null)
            {
                tensionBgmClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                    "Assets/_Game/Audio/Ambience/01_Drone_Low.wav");
            }
            if (eerieAccentClips == null || eerieAccentClips.Length == 0)
            {
                var c1 = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                    "Assets/_Game/Audio/Ambience/05_Tension_Accents.wav");
                var c2 = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                    "Assets/_Game/Audio/Ambience/06_Angklung_Bamboo.wav");
                if (c1 != null && c2 != null) eerieAccentClips = new[] { c1, c2 };
                else if (c1 != null) eerieAccentClips = new[] { c1 };
                else if (c2 != null) eerieAccentClips = new[] { c2 };
            }
#endif
        }

        private void StartPlayback()
        {
            if (ambienceLoopClip != null && ambienceSource != null)
            {
                ambienceSource.clip = ambienceLoopClip;
                ambienceSource.Play();
            }

            if (tensionBgmClip != null && tensionSource != null)
            {
                tensionSource.clip = tensionBgmClip;
                tensionSource.Play();
            }

            ApplyVolumeSettings();
        }

        private float GetMusicMultiplier()
        {
            if (SettingsManager.Instance == null) return 0.8f;
            return Mathf.Clamp01(SettingsManager.Instance.MasterVolume) *
                   Mathf.Clamp01(SettingsManager.Instance.MusicVolume);
        }

        public void ApplyVolumeSettings()
        {
            float mult = GetMusicMultiplier() * currentFade;
            if (ambienceSource != null) ambienceSource.volume = ambienceBaseVolume * mult;
            if (tensionSource != null) tensionSource.volume = tensionBgmBaseVolume * mult;
        }

        private IEnumerator FadeInRoutine()
        {
            float elapsed = 0f;
            float duration = 2.5f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                currentFade = Mathf.Clamp01(elapsed / duration);
                ApplyVolumeSettings();
                yield return null;
            }
            currentFade = 1f;
            ApplyVolumeSettings();
        }

        private IEnumerator EerieAccentRoutine()
        {
            while (true)
            {
                float wait = Random.Range(accentIntervalRange.x, accentIntervalRange.y);
                yield return new WaitForSeconds(wait);

                if (eerieAccentClips != null && eerieAccentClips.Length > 0 && accentSource != null)
                {
                    AudioClip clip = eerieAccentClips[Random.Range(0, eerieAccentClips.Length)];
                    if (clip != null)
                    {
                        float vol = accentBaseVolume * GetMusicMultiplier();
                        if (vol > 0.01f)
                        {
                            accentSource.PlayOneShot(clip, vol);
                        }
                    }
                }
            }
        }
    }
}
