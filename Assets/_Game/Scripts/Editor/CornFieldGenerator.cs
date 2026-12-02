using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Pucaci.Props;

namespace Pucaci.Editor
{
    public static class CornFieldGenerator
    {
        private const string GameplayScenePath = "Assets/_Game/Scenes/Gameplay.unity";
        private const string MeshOutputDir = "Assets/_Game/Models/Environment/GeneratedCorn";
        private const string CornMaterialPath = "Assets/_Game/Models/Environment/Materials/Material.017.mat";

        [MenuItem("Pucaci/Environment/Rebuild Real Corn Field Physics")]
        public static void GenerateCornFields()
        {
            var scene = EditorSceneManager.OpenScene(GameplayScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError($"[CornFieldGenerator] Failed to open scene: {GameplayScenePath}");
                return;
            }

            // 1. Bersihkan Grass dan Grass New dari komponen CornPlantPhysics & ekstra colliders
            CleanUpGrass();

            // 2. Siapkan direktori untuk menyimpan mesh asset
            if (!Directory.Exists(MeshOutputDir))
            {
                Directory.CreateDirectory(MeshOutputDir);
                AssetDatabase.Refresh();
            }

            var cornMat = AssetDatabase.LoadAssetAtPath<Material>(CornMaterialPath);
            if (cornMat == null)
            {
                Debug.LogError($"[CornFieldGenerator] Material tidak ditemukan di: {CornMaterialPath}");
                return;
            }

            var env = GameObject.Find("Environment_Desa");
            if (env == null)
            {
                Debug.LogError("[CornFieldGenerator] Environment_Desa tidak ditemukan!");
                return;
            }

            // 3. Cari Circle.003 dan Circle.027 di Environment_Desa
            Transform corn1Transform = null;
            Transform corn2Transform = null;

            for (int i = 0; i < env.transform.childCount; i++)
            {
                var child = env.transform.GetChild(i);
                var mf = child.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    if (mf.sharedMesh.name == "Circle.003") corn1Transform = child;
                    else if (mf.sharedMesh.name == "Circle.027") corn2Transform = child;
                }
            }

            if (corn1Transform == null || corn2Transform == null)
            {
                Debug.LogError($"[CornFieldGenerator] Circle.003: {corn1Transform != null}, Circle.027: {corn2Transform != null}");
                return;
            }

            // 4. Hapus container lama jika sudah pernah di-generate sebelumnya
            var oldField1 = GameObject.Find("Kebun_Jagung_1");
            if (oldField1 != null) UnityEngine.Object.DestroyImmediate(oldField1);
            var oldField2 = GameObject.Find("Kebun_Jagung_2");
            if (oldField2 != null) UnityEngine.Object.DestroyImmediate(oldField2);

            // 5. Generate stalks untuk Circle.003 (Kebun Jagung 1)
            BuildStalksForField(corn1Transform, "Kebun_Jagung_1", "Stalk_1_", cornMat);

            // 6. Generate stalks untuk Circle.027 (Kebun Jagung 2)
            BuildStalksForField(corn2Transform, "Kebun_Jagung_2", "Stalk_2_", cornMat);

            // 7. Nonaktifkan renderer dan collider pada objek mesh gabungan lama
            DisableOldObject(corn1Transform);
            DisableOldObject(corn2Transform);

            // 8. Pastikan CornFieldManager ada di scene
            var manager = GameObject.FindObjectOfType<CornFieldManager>();
            if (manager == null)
            {
                var mGo = new GameObject("CornFieldManager");
                manager = mGo.AddComponent<CornFieldManager>();
            }

            // 9. Simpan scene
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            Debug.Log("[CornFieldGenerator] SELESAI! Seluruh pohon jagung (108 batang) telah dipisahkan menjadi objek fisik interaktif dengan solid collider & push displacement!");
        }

        private static void CleanUpGrass()
        {
            var grassObjects = new string[] { "Grass", "Grass New" };
            int cleanedPhysics = 0;
            int cleanedColliders = 0;

            foreach (var gName in grassObjects)
            {
                var root = GameObject.Find(gName);
                if (root == null) continue;

                var cornPhysics = root.GetComponentsInChildren<CornPlantPhysics>(true);
                foreach (var cp in cornPhysics)
                {
                    UnityEngine.Object.DestroyImmediate(cp);
                    cleanedPhysics++;
                }

                // Kembalikan collider ke kondisi normal jika ada capsule collider non-standar
                var capsules = root.GetComponentsInChildren<CapsuleCollider>(true);
                foreach (var cap in capsules)
                {
                    UnityEngine.Object.DestroyImmediate(cap);
                    cleanedColliders++;
                }

                // Pastikan audio source sfx di rumput dihapus
                var audios = root.GetComponentsInChildren<AudioSource>(true);
                foreach (var a in audios)
                {
                    UnityEngine.Object.DestroyImmediate(a);
                }
            }

            Debug.Log($"[CornFieldGenerator] Cleaned Grass: {cleanedPhysics} CornPlantPhysics, {cleanedColliders} CapsuleColliders dihapus.");
        }

        private static void DisableOldObject(Transform target)
        {
            var mr = target.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;

            var cols = target.GetComponents<Collider>();
            foreach (var c in cols) c.enabled = false;
        }

        private static void BuildStalksForField(Transform parentSource, string containerName, string stalkPrefix, Material cornMat)
        {
            var sourceMf = parentSource.GetComponent<MeshFilter>();
            var sourceMesh = sourceMf.sharedMesh;
            var verts = sourceMesh.vertices;
            var normals = sourceMesh.normals;
            var uvs = sourceMesh.uv;
            var tris = sourceMesh.triangles;
            int triCount = tris.Length / 3;

            // Disjoint set untuk mengelompokkan segitiga yang menyatu
            int[] parent = new int[triCount];
            for (int i = 0; i < triCount; i++) parent[i] = i;

            int Find(int i)
            {
                while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
                return i;
            }
            void Union(int i, int j)
            {
                int rI = Find(i);
                int rJ = Find(j);
                if (rI != rJ) parent[rI] = rJ;
            }

            var vertToTris = new Dictionary<Vector3, List<int>>();
            for (int t = 0; t < triCount; t++)
            {
                for (int j = 0; j < 3; j++)
                {
                    var v = verts[tris[t * 3 + j]];
                    var q = new Vector3(Mathf.Round(v.x * 100f) / 100f, Mathf.Round(v.y * 100f) / 100f, Mathf.Round(v.z * 100f) / 100f);
                    if (!vertToTris.TryGetValue(q, out var list))
                    {
                        list = new List<int>();
                        vertToTris[q] = list;
                    }
                    list.Add(t);
                }
            }

            foreach (var kvp in vertToTris)
            {
                var list = kvp.Value;
                for (int i = 1; i < list.Count; i++) Union(list[0], list[i]);
            }

            var islandTris = new Dictionary<int, List<int>>();
            for (int t = 0; t < triCount; t++)
            {
                int root = Find(t);
                if (!islandTris.TryGetValue(root, out var list))
                {
                    list = new List<int>();
                    islandTris[root] = list;
                }
                list.Add(t);
            }

            var stems = new List<(int root, Vector3 center, List<int> tris)>();
            var otherIslands = new List<(int root, Vector3 center, List<int> tris)>();

            foreach (var kvp in islandTris)
            {
                var list = kvp.Value;
                Vector3 c = Vector3.zero;
                foreach (int t in list)
                {
                    c += verts[tris[t * 3]];
                    c += verts[tris[t * 3 + 1]];
                    c += verts[tris[t * 3 + 2]];
                }
                c /= (list.Count * 3);

                if (list.Count == 166) stems.Add((kvp.Key, c, list));
                else otherIslands.Add((kvp.Key, c, list));
            }

            var stalkTriangles = new List<List<int>>();
            for (int i = 0; i < stems.Count; i++)
            {
                var tList = new List<int>(stems[i].tris);
                stalkTriangles.Add(tList);
            }

            foreach (var other in otherIslands)
            {
                int bestStem = 0;
                float bestDistSq = float.MaxValue;
                for (int i = 0; i < stems.Count; i++)
                {
                    float dx = other.center.x - stems[i].center.x;
                    float dz = other.center.z - stems[i].center.z;
                    float d = dx * dx + dz * dz;
                    if (d < bestDistSq)
                    {
                        bestDistSq = d;
                        bestStem = i;
                    }
                }
                stalkTriangles[bestStem].AddRange(other.tris);
            }

            // Buat parent container
            var container = new GameObject(containerName);
            container.transform.position = Vector3.zero;
            container.transform.rotation = Quaternion.identity;
            container.transform.localScale = Vector3.one;

            // Buat mesh dan GameObject untuk tiap batang pohon jagung
            for (int s = 0; s < stems.Count; s++)
            {
                var tList = stalkTriangles[s];

                // Temukan titik terendah (base) dari batang pohon ini di mesh local space
                float minY = float.MaxValue;
                Vector3 stemBaseLocal = stems[s].center;
                foreach (int t in stems[s].tris)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        float y = verts[tris[t * 3 + j]].y;
                        if (y < minY) minY = y;
                    }
                }
                stemBaseLocal.y = minY;

                // Titik base dalam world space
                Vector3 stemBaseWorld = parentSource.TransformPoint(stemBaseLocal);

                // Kumpulkan vertex dan buat mesh baru dengan pivot tepat di base pohon
                var newVerts = new List<Vector3>();
                var newNormals = new List<Vector3>();
                var newUvs = new List<Vector2>();
                var newTris = new List<int>();
                var vertIndexMap = new Dictionary<int, int>();

                foreach (int t in tList)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int oldIdx = tris[t * 3 + j];
                        if (!vertIndexMap.TryGetValue(oldIdx, out int newIdx))
                        {
                            newIdx = newVerts.Count;
                            Vector3 wv = parentSource.TransformPoint(verts[oldIdx]);
                            Vector3 relPos = wv - stemBaseWorld; // Relatif terhadap stemBaseWorld
                            newVerts.Add(relPos);

                            if (normals != null && normals.Length > oldIdx)
                            {
                                Vector3 wn = parentSource.TransformDirection(normals[oldIdx]).normalized;
                                newNormals.Add(wn);
                            }
                            if (uvs != null && uvs.Length > oldIdx)
                            {
                                newUvs.Add(uvs[oldIdx]);
                            }

                            vertIndexMap[oldIdx] = newIdx;
                        }
                        newTris.Add(newIdx);
                    }
                }

                var stalkMesh = new Mesh();
                stalkMesh.name = $"{stalkPrefix}{s:D2}_Mesh";
                stalkMesh.SetVertices(newVerts);
                if (newNormals.Count == newVerts.Count) stalkMesh.SetNormals(newNormals);
                else stalkMesh.RecalculateNormals();
                if (newUvs.Count == newVerts.Count) stalkMesh.SetUVs(0, newUvs);
                stalkMesh.SetTriangles(newTris, 0);
                stalkMesh.RecalculateBounds();

                string assetPath = $"{MeshOutputDir}/{containerName}_{stalkPrefix}{s:D2}.asset";
                AssetDatabase.CreateAsset(stalkMesh, assetPath);

                // Buat GameObject batang pohon jagung
                var stalkGo = new GameObject($"{stalkPrefix}{s:D2}");
                stalkGo.transform.SetParent(container.transform, false);
                stalkGo.transform.position = stemBaseWorld;
                stalkGo.transform.rotation = Quaternion.identity;
                stalkGo.transform.localScale = Vector3.one;

                var mf = stalkGo.AddComponent<MeshFilter>();
                mf.sharedMesh = stalkMesh;

                var mr = stalkGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = cornMat;

                // Solid CapsuleCollider (TIDAK tembus, solid)
                var col = stalkGo.AddComponent<CapsuleCollider>();
                col.isTrigger = false;
                col.radius = 0.35f;
                col.height = 4.2f;
                col.center = new Vector3(0f, 2.1f, 0f);

                // Komponen Fisika Geser / Senggol (Tanpa Audio)
                var physics = stalkGo.AddComponent<CornPlantPhysics>();
            }

            Debug.Log($"[CornFieldGenerator] Berhasil membuat {stems.Count} batang pohon jagung untuk {containerName}!");
        }
    }
}
