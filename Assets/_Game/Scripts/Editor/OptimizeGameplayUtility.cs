using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Pucaci.EditorTools
{
    public static class OptimizeGameplayUtility
    {
        public static void RunOptimization()
        {
            var gp = EditorSceneManager.OpenScene("Assets/_Game/Scenes/Gameplay.unity", OpenSceneMode.Single);

            int removedCols = 0;
            int disabledShadows = 0;
            int markedStatic = 0;
            int removedUnused = 0;

            // 1. Hapus MeshCollider dari pohon hutan luar (sudah dibatasi Desa_Perimeter_InvisibleWalls)
            //    serta matikan castShadows pada semak-semak kecil
            var forest = GameObject.Find("Desa_Perimeter_Forest");
            if (forest != null)
            {
                foreach (Transform c in forest.transform)
                {
                    if (c.name.StartsWith("ForestPohon_"))
                    {
                        foreach (var col in c.GetComponentsInChildren<Collider>(true))
                        {
                            Object.DestroyImmediate(col);
                            removedCols++;
                        }
                    }
                    else if (c.name.StartsWith("ForestBush_"))
                    {
                        foreach (var r in c.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r.shadowCastingMode != ShadowCastingMode.Off)
                            {
                                r.shadowCastingMode = ShadowCastingMode.Off;
                                disabledShadows++;
                            }
                        }
                    }
                }
            }

            // 2. Matikan castShadows pada rumput & jagung kecil agar shadow pass jauh lebih ringan
            foreach (var rName in new[] { "Grass", "Grass New", "Kebun_Jagung_1", "Kebun_Jagung_2" })
            {
                var root = GameObject.Find(rName);
                if (root == null) continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        disabledShadows++;
                    }
                }
            }

            // 3. Matikan bayangan real-time pada SpotLight StreetLamps (hemat 7 shadow map pass/frame)
            var streetLamps = GameObject.Find("StreetLamps");
            int lampShadowsDisabled = 0;
            if (streetLamps != null)
            {
                foreach (var l in streetLamps.GetComponentsInChildren<Light>(true))
                {
                    if (l.type != LightType.Directional && l.shadows != LightShadows.None)
                    {
                        l.shadows = LightShadows.None;
                        lampShadowsDisabled++;
                    }
                }
            }

            // 4. Nonaktifkan/bersihkan objek sisa tidak terpakai di Environment_Desa (Camera, Light, Plane, Plane.001)
            var env = GameObject.Find("Environment_Desa");
            if (env != null)
            {
                foreach (var unusedName in new[] { "Camera", "Light", "Plane", "Plane.001" })
                {
                    var t = env.transform.Find(unusedName);
                    if (t != null && !t.gameObject.activeSelf)
                    {
                        Object.DestroyImmediate(t.gameObject);
                        removedUnused++;
                    }
                }
            }

            // 5. Aktifkan Static Batching + OccludeeStatic pada objek map statis
            var flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic;
            foreach (var sName in new[] { "Environment_Desa", "Environment_Desa_Additions", "Ground_Extension", "Desa_Perimeter_Forest", "StreetLamps", "Tree" })
            {
                var root = GameObject.Find(sName);
                if (root == null) continue;
                foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (GameObjectUtility.GetStaticEditorFlags(tr.gameObject) != flags)
                    {
                        GameObjectUtility.SetStaticEditorFlags(tr.gameObject, flags);
                        markedStatic++;
                    }
                }
            }

            // 6. Aktifkan GPU Instancing pada material environment & vegetasi
            int instancedMats = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/_Game/Models/Environment" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null && !mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                    EditorUtility.SetDirty(mat);
                    instancedMats++;
                }
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(gp);
            Debug.Log($"[OptimizeGameplayUtility] DONE: removedCols={removedCols}, disabledShadows={disabledShadows}, lampShadowsDisabled={lampShadowsDisabled}, removedUnused={removedUnused}, markedStatic={markedStatic}, instancedMats={instancedMats}");
        }
    }
}
