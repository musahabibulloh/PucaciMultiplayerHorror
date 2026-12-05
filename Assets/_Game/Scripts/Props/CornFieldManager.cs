using UnityEngine;

namespace Pucaci.Props
{
    /// <summary>
    /// Mengelola kebun pohon jagung interaktif di scene:
    /// - Memastikan pohon jagung memiliki collider SOLID (tidak tembus)
    /// - Mengatur fisika sliding / geser saat didorong atau disenggol player sehingga player bisa lewat
    /// - Mengembalikan pohon ke posisi semula secara pegas alami
    /// - Tanpa efek suara
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class CornFieldManager : MonoBehaviour
    {
        [Header("Configuration")]
        [Tooltip("Pastikan mesh lama yang memblokir nonaktif")]
        [SerializeField] private bool ensureOldMeshesDisabled = true;

        private void Awake()
        {
            if (ensureOldMeshesDisabled)
            {
                DisableOldMergedCornColliders();
            }
            EnsureAllCornHavePhysics();
        }

        public void EnsureAllCornHavePhysics()
        {
            string[] fieldNames = { "Kebun_Jagung_1", "Kebun_Jagung_2" };
            for (int f = 0; f < fieldNames.Length; f++)
            {
                var fieldObj = GameObject.Find(fieldNames[f]);
                if (fieldObj == null) continue;

                for (int i = 0; i < fieldObj.transform.childCount; i++)
                {
                    var child = fieldObj.transform.GetChild(i);
                    if (child == null) continue;
                    if (child.GetComponent<CornPlantPhysics>() == null)
                    {
                        child.gameObject.AddComponent<CornPlantPhysics>();
                    }
                }
            }

            var allRenderers = FindObjectsOfType<MeshRenderer>(true);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                var mr = allRenderers[i];
                if (mr == null || !mr.enabled) continue;
                string n = mr.gameObject.name;
                if (n.IndexOf("Corn", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Jagung", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (n.IndexOf("Manager", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.StartsWith("Kebun_Jagung", System.StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (mr.GetComponent<CornPlantPhysics>() == null && mr.GetComponentInParent<CornPlantPhysics>() == null)
                    {
                        mr.gameObject.AddComponent<CornPlantPhysics>();
                    }
                }
            }
        }

        public void DisableOldMergedCornColliders()
        {
            // Nonaktifkan mesh collider lama (Circle.003 & Circle.027) jika masih aktif
            string[] oldMeshNames = new string[] { "Circle.003", "Circle.027" };
            var env = GameObject.Find("Environment_Desa");
            if (env != null)
            {
                for (int i = 0; i < env.transform.childCount; i++)
                {
                    var child = env.transform.GetChild(i);
                    var mf = child.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        string mName = mf.sharedMesh.name;
                        if (mName == "Circle.003" || mName == "Circle.027")
                        {
                            var r = child.GetComponent<Renderer>();
                            if (r != null) r.enabled = false;
                            var cols = child.GetComponents<Collider>();
                            foreach (var c in cols) c.enabled = false;
                        }
                    }
                }
            }
        }
    }
}
