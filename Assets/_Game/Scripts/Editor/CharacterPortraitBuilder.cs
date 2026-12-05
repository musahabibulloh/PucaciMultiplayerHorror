using System.IO;
using UnityEditor;
using UnityEngine;
using Pucaci.Player;

namespace Pucaci.Editor
{
    public static class CharacterPortraitBuilder
    {
        [MenuItem("Tools/Pucaci/Render Character Portraits & Import Sprites")]
        public static void BuildAll()
        {
            string portraitsDir = "Assets/_Game/Resources/UI/Portraits";
            string iconsDir = "Assets/_Game/Resources/UI/Icons";
            Directory.CreateDirectory(portraitsDir);
            Directory.CreateDirectory(iconsDir);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/PlayerCharacter.prefab");
            if (prefab != null)
            {
                RenderPortraitsFromPrefab(prefab, portraitsDir);
            }
            else
            {
                Debug.LogWarning("[CharacterPortraitBuilder] PlayerCharacter.prefab not found.");
            }

            AssetDatabase.Refresh();
            ConfigureFolderAsSprites(iconsDir);
            ConfigureFolderAsSprites(portraitsDir);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CharacterPortraitBuilder] Done rendering portraits and importing sprites.");
        }

        private static void RenderPortraitsFromPrefab(GameObject prefab, string outDir)
        {
            GameObject instance = Object.Instantiate(prefab, new Vector3(0f, -500f, 0f), Quaternion.identity);
            instance.hideFlags = HideFlags.HideAndDontSave;

            var modelMgr = instance.GetComponent<CharacterModelManager>();
            if (modelMgr == null)
            {
                Object.DestroyImmediate(instance);
                return;
            }
            modelMgr.SendMessage("Awake", SendMessageOptions.DontRequireReceiver);

            var camObj = new GameObject("PortraitRenderCam");
            camObj.hideFlags = HideFlags.HideAndDontSave;
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.31f, 0.36f, 1f); // Vintage teal-blue like reference
            cam.fieldOfView = 24f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;

            var keyObj = new GameObject("PortraitKeyLight");
            keyObj.hideFlags = HideFlags.HideAndDontSave;
            var keyLight = keyObj.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.45f;
            keyLight.color = new Color(1f, 0.94f, 0.86f);
            keyObj.transform.rotation = Quaternion.Euler(22f, 155f, 0f);

            const int size = 256;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;

            CharacterType[] types =
            {
                CharacterType.Laras,
                CharacterType.PakMamat,
                CharacterType.Kuntilanak,
                CharacterType.PakVincent,
                CharacterType.Rocky
            };

            foreach (var cType in types)
            {
                modelMgr.ApplyCharacter((int)cType);
                GameObject activeModel = modelMgr.ActiveModel;
                GameObject tempFallbackModel = null;

                if (activeModel == null)
                {
                    string fbxPath = cType switch
                    {
                        CharacterType.PakVincent => "Assets/_Game/Models/Character/Pak Vincent/Idle.fbx",
                        _ => null
                    };
                    if (!string.IsNullOrEmpty(fbxPath))
                    {
                        var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                        if (fbxAsset != null)
                        {
                            tempFallbackModel = Object.Instantiate(fbxAsset, instance.transform.position, instance.transform.rotation);
                            tempFallbackModel.hideFlags = HideFlags.HideAndDontSave;
                            activeModel = tempFallbackModel;
                        }
                    }
                }

                if (activeModel == null) continue;

                // Ensure all renderers are enabled and visible
                var rends = activeModel.GetComponentsInChildren<Renderer>(true);
                Bounds bounds = new Bounds(instance.transform.position + Vector3.up * 1.4f, Vector3.one * 0.5f);
                bool hasBounds = false;
                foreach (var r in rends)
                {
                    if (r == null || r.gameObject.name.Contains("ToonOutline")) continue;
                    r.enabled = true;
                    if (!hasBounds)
                    {
                        bounds = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(r.bounds);
                    }
                }

                // Aim squarely at the head & face (top ~89% of model height)
                float headY = bounds.min.y + bounds.size.y * 0.89f;
                Vector3 focus = new Vector3(bounds.center.x, headY, bounds.center.z);
                float dist = Mathf.Clamp(bounds.size.y * 0.54f, 0.72f, 1.15f);
                Vector3 camPos = focus + instance.transform.forward * dist + instance.transform.right * 0.10f + Vector3.up * 0.05f;
                camObj.transform.position = camPos;
                camObj.transform.LookAt(focus);

                cam.backgroundColor = (cType == CharacterType.Kuntilanak)
                    ? new Color(0.20f, 0.09f, 0.18f, 1f)
                    : new Color(0.16f, 0.31f, 0.36f, 1f);

                cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                byte[] png = tex.EncodeToPNG();
                string path = Path.Combine(outDir, $"Portrait_{cType}.png");
                File.WriteAllBytes(path, png);
                Object.DestroyImmediate(tex);
                if (tempFallbackModel != null) Object.DestroyImmediate(tempFallbackModel);
            }

            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(keyObj);
            Object.DestroyImmediate(camObj);
            Object.DestroyImmediate(instance);
        }

        private static void ConfigureFolderAsSprites(string folder)
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;
                bool changed = false;
                if (importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    changed = true;
                }
                if (importer.spriteImportMode != SpriteImportMode.Single)
                {
                    importer.spriteImportMode = SpriteImportMode.Single;
                    changed = true;
                }
                if (changed)
                {
                    importer.SaveAndReimport();
                }
            }
        }
    }
}
