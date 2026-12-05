using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Pucaci.Player;

namespace Pucaci.UI
{
    /// <summary>
    /// Menampilkan foto/portrait karakter aktif + health bar di pojok kiri bawah layar.
    /// Otomatis mengikuti perubahan wujud (Manusia / Penyamaran / Kuntilanak).
    /// </summary>
    public class CharacterPortraitHUD : MonoBehaviour
    {
        public static CharacterPortraitHUD Instance { get; private set; }

        private Image portraitImage;
        private CanvasGroup canvasGroup;

        private CharacterModelManager localModelMgr;
        private PlayerRoleManager localRoleMgr;
        private PlayerHealth localHealth;
        private CharacterType lastDisplayedType = (CharacterType)(-1);

        private readonly Dictionary<CharacterType, Sprite> portraitCache = new Dictionary<CharacterType, Sprite>();

        public static CharacterPortraitHUD EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindObjectOfType<CharacterPortraitHUD>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            var go = new GameObject("CharacterPortraitHUD");
            return go.AddComponent<CharacterPortraitHUD>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            BuildUI();
        }

        private void BuildUI()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 48;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            canvasGroup = gameObject.AddComponent<CanvasGroup>();
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;

            // Container kiri bawah
            var rootObj = new GameObject("PortraitContainer", typeof(RectTransform));
            rootObj.transform.SetParent(transform, false);
            var rootRt = rootObj.GetComponent<RectTransform>();
            rootRt.anchorMin = new Vector2(0f, 0f);
            rootRt.anchorMax = new Vector2(0f, 0f);
            rootRt.pivot = new Vector2(0f, 0f);
            rootRt.anchoredPosition = new Vector2(28f, 28f);
            rootRt.sizeDelta = new Vector2(106f, 118f);

            // Polaroid frame (putih krem sedikit miring seperti referensi)
            var frameObj = new GameObject("PortraitFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            frameObj.transform.SetParent(rootObj.transform, false);
            var frameRt = frameObj.GetComponent<RectTransform>();
            frameRt.anchorMin = new Vector2(0.5f, 1f);
            frameRt.anchorMax = new Vector2(0.5f, 1f);
            frameRt.pivot = new Vector2(0.5f, 1f);
            frameRt.anchoredPosition = Vector2.zero;
            frameRt.sizeDelta = new Vector2(102f, 114f);
            frameRt.localRotation = Quaternion.Euler(0f, 0f, 2f);
            frameObj.GetComponent<Image>().color = new Color(0.92f, 0.89f, 0.82f, 1f);

            // Inner dark border
            var innerObj = new GameObject("InnerBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            innerObj.transform.SetParent(frameObj.transform, false);
            var innerRt = innerObj.GetComponent<RectTransform>();
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(5f, 6f);
            innerRt.offsetMax = new Vector2(-5f, -5f);
            innerObj.GetComponent<Image>().color = new Color(0.14f, 0.22f, 0.26f, 1f);

            // Portrait image
            var imgObj = new GameObject("PortraitImage", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imgObj.transform.SetParent(innerObj.transform, false);
            var imgRt = imgObj.GetComponent<RectTransform>();
            imgRt.anchorMin = Vector2.zero;
            imgRt.anchorMax = Vector2.one;
            imgRt.sizeDelta = Vector2.zero;
            portraitImage = imgObj.GetComponent<Image>();
            portraitImage.preserveAspect = true;
        }

        private void Update()
        {
            if (localModelMgr == null || localHealth == null)
            {
                ResolveLocalPlayer();
            }

            if (localModelMgr == null)
            {
                if (canvasGroup != null) canvasGroup.alpha = 0f;
                return;
            }

            if (canvasGroup != null) canvasGroup.alpha = 1f;

            CharacterType activeType = localModelMgr.ActiveCharacterType;
            if (localRoleMgr != null && localRoleMgr.IsImpostor && localRoleMgr.IsKuntilanakForm)
            {
                activeType = CharacterType.Kuntilanak;
            }

            if (activeType != lastDisplayedType)
            {
                lastDisplayedType = activeType;
                if (portraitImage != null)
                {
                    portraitImage.sprite = LoadPortraitSprite(activeType);
                }
            }
        }

        private void ResolveLocalPlayer()
        {
            var players = FindObjectsOfType<PlayerCharacterController>();
            foreach (var p in players)
            {
                var netSetup = p.GetComponent<Pucaci.Network.PlayerNetworkSetup>();
                bool isLocal = (netSetup == null) || (p.TryGetComponent<Mirror.NetworkIdentity>(out var id) && id.isLocalPlayer);
                if (isLocal)
                {
                    localModelMgr = p.GetComponent<CharacterModelManager>();
                    localRoleMgr = p.GetComponent<PlayerRoleManager>();
                    localHealth = p.GetComponent<PlayerHealth>();
                    break;
                }
            }
        }

        private Sprite LoadPortraitSprite(CharacterType type)
        {
            if (portraitCache.TryGetValue(type, out var cached) && cached != null)
            {
                return cached;
            }

            Sprite sp = Resources.Load<Sprite>($"UI/Portraits/Portrait_{type}");
            if (sp == null)
            {
                sp = Resources.Load<Sprite>("UI/Portraits/Portrait_Laras");
            }
            portraitCache[type] = sp;
            return sp;
        }
    }
}
