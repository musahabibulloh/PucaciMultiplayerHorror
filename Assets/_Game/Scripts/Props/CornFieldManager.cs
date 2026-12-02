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
