using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Pucaci.UI
{
    /// <summary>
    /// Layar pembuka (Intro Splash) saat game pertama kali dijalankan,
    /// menampilkan logo tim dan kredit "Team Diapain dulu biar apa gitu" dengan background putih.
    /// </summary>
    public class TeamIntroSplash : MonoBehaviour
    {
        private static bool hasPlayedOnce = false;

        private CanvasGroup rootGroup;
        private CanvasGroup contentGroup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void ShowOnLaunch()
        {
            if (hasPlayedOnce) return;
            if (SceneManager.GetActiveScene().name != "MainMenu") return;

            hasPlayedOnce = true;
            var go = new GameObject("TeamIntroSplash");
            DontDestroyOnLoad(go);
            go.AddComponent<TeamIntroSplash>();
        }

        private void Awake()
        {
            BuildUI();
            StartCoroutine(PlaySplashRoutine());
        }

        private void BuildUI()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 9999;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();
            rootGroup = gameObject.AddComponent<CanvasGroup>();
            rootGroup.alpha = 1f;
            rootGroup.blocksRaycasts = true;

            var bgObj = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgObj.transform.SetParent(transform, false);
            var bgRt = bgObj.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            bgObj.GetComponent<Image>().color = Color.white;

            var contentHolder = new GameObject("ContentHolder", typeof(RectTransform), typeof(CanvasGroup));
            contentHolder.transform.SetParent(transform, false);
            var holderRt = contentHolder.GetComponent<RectTransform>();
            holderRt.anchorMin = Vector2.zero;
            holderRt.anchorMax = Vector2.one;
            holderRt.offsetMin = Vector2.zero;
            holderRt.offsetMax = Vector2.zero;
            contentGroup = contentHolder.GetComponent<CanvasGroup>();
            contentGroup.alpha = 0f;

            // Logo Tim dari Resources/UI/TeamLogo
            Sprite logoSprite = LoadTeamLogoSprite();
            if (logoSprite != null)
            {
                var logoObj = new GameObject("TeamLogo", typeof(RectTransform), typeof(Image));
                logoObj.transform.SetParent(contentHolder.transform, false);
                var logoRt = logoObj.GetComponent<RectTransform>();
                logoRt.anchorMin = new Vector2(0.5f, 0.5f);
                logoRt.anchorMax = new Vector2(0.5f, 0.5f);
                logoRt.anchoredPosition = new Vector2(0f, 120f);
                logoRt.sizeDelta = new Vector2(260f, 260f);

                var logoImg = logoObj.GetComponent<Image>();
                logoImg.sprite = logoSprite;
                logoImg.preserveAspect = true;
                logoImg.color = Color.white;
            }

            var subObj = new GameObject("Subtitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            subObj.transform.SetParent(contentHolder.transform, false);
            var subRt = subObj.GetComponent<RectTransform>();
            subRt.anchorMin = new Vector2(0.5f, 0.5f);
            subRt.anchorMax = new Vector2(0.5f, 0.5f);
            subRt.anchoredPosition = new Vector2(0f, -45f);
            subRt.sizeDelta = new Vector2(900f, 40f);
            var subTmp = subObj.GetComponent<TextMeshProUGUI>();
            subTmp.text = "DIPERSEMBAHKAN OLEH";
            subTmp.fontSize = 18f;
            subTmp.characterSpacing = 6f;
            subTmp.alignment = TextAlignmentOptions.Center;
            subTmp.color = new Color(0.36f, 0.39f, 0.45f, 0.9f);

            var titleObj = new GameObject("TeamName", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleObj.transform.SetParent(contentHolder.transform, false);
            var titleRt = titleObj.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0.5f, 0.5f);
            titleRt.anchorMax = new Vector2(0.5f, 0.5f);
            titleRt.anchoredPosition = new Vector2(0f, -108f);
            titleRt.sizeDelta = new Vector2(1400f, 110f);
            var titleTmp = titleObj.GetComponent<TextMeshProUGUI>();
            titleTmp.text = "<b>Team Diapain dulu biar apa gitu</b>";
            titleTmp.fontSize = 52f;
            titleTmp.alignment = TextAlignmentOptions.Center;
            titleTmp.color = new Color(0.11f, 0.13f, 0.17f, 1f);
        }

        private static Sprite LoadTeamLogoSprite()
        {
            var sprite = Resources.Load<Sprite>("UI/TeamLogo");
            if (sprite != null) return sprite;

            var tex = Resources.Load<Texture2D>("UI/TeamLogo");
            if (tex != null)
            {
                return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            }
            return null;
        }

        private bool IsSkipPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame) return true;
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) return true;
#else
            if (Input.anyKeyDown || Input.GetMouseButtonDown(0)) return true;
#endif
            return false;
        }

        private IEnumerator PlaySplashRoutine()
        {
            // Tunggu hingga Unity splash screen selesai sepenuhnya sebelum mulai hitung durasi intro tim
            while (!UnityEngine.Rendering.SplashScreen.isFinished)
            {
                yield return null;
            }

            float fadeIn = 0.9f;
            float t = 0f;
            while (t < fadeIn)
            {
                t += Time.unscaledDeltaTime;
                contentGroup.alpha = Mathf.Clamp01(t / fadeIn);
                yield return null;
            }
            contentGroup.alpha = 1f;

            float hold = 4.2f;
            t = 0f;
            while (t < hold)
            {
                if (t > 0.8f && IsSkipPressed()) break;
                t += Time.unscaledDeltaTime;
                yield return null;
            }

            float fadeOut = 0.9f;
            t = 0f;
            while (t < fadeOut)
            {
                t += Time.unscaledDeltaTime;
                rootGroup.alpha = 1f - Mathf.Clamp01(t / fadeOut);
                yield return null;
            }

            Destroy(gameObject);
        }
    }
}
