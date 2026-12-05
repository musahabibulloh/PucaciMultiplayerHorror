using System.IO;
using Pucaci.Inventory;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Pucaci.EditorTools
{
    /// <summary>
    /// Memastikan model item (Keris, Kentongan, Totem, Tulup) dan KerisSlashVFX tersedia di folder Resources
    /// sebelum Build dijalankan sehingga Resources.Load bekerja di Standalone (.exe).
    /// </summary>
    public class RuntimeResourcesSync : IPreprocessBuildWithReport
    {
        public int callbackOrder => -10;

        public void OnPreprocessBuild(BuildReport report)
        {
            SyncRuntimeResources();
        }

        [MenuItem("Pucaci/Sync Runtime Resources")]
        public static void SyncRuntimeResources()
        {
            EnsureFolder("Assets/_Game/Resources");
            EnsureFolder("Assets/_Game/Resources/Items");
            EnsureFolder("Assets/_Game/Resources/VFX");

            EnsureModelPrefab(ItemType.Kentongan, "Assets/_Game/Resources/Items/Kentongan.prefab");
            EnsureModelPrefab(ItemType.Keris, "Assets/_Game/Resources/Items/Keris.prefab");
            EnsureModelPrefab(ItemType.Totem, "Assets/_Game/Resources/Items/Totem.prefab");
            EnsureModelPrefab(ItemType.Tulup, "Assets/_Game/Resources/Items/Tulup.prefab");

            const string srcVfx = "Assets/_Game/VFX/KerisSlash/Prefabs/KerisSlashVFX.prefab";
            const string dstVfx = "Assets/_Game/Resources/VFX/KerisSlashVFX.prefab";
            if (File.Exists(srcVfx) && !File.Exists(dstVfx))
            {
                AssetDatabase.CopyAsset(srcVfx, dstVfx);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void EnsureModelPrefab(ItemType type, string dstPrefabPath)
        {
            if (File.Exists(dstPrefabPath)) return;

            string srcPath = ItemVisualUtility.GetModelAssetPath(type);
            var srcObj = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
            if (srcObj == null) return;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(srcObj);
            if (inst == null) return;

            PrefabUtility.SaveAsPrefabAsset(inst, dstPrefabPath);
            Object.DestroyImmediate(inst);
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;
            string parent = Path.GetDirectoryName(folderPath).Replace('\\', '/');
            string name = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
