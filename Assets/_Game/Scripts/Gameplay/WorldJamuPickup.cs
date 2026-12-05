using UnityEngine;

namespace Pucaci.Gameplay
{
    /// <summary>
    /// Visual Jamu yang mengambang dan berputar di map.
    /// Ketika pemain menyentuh/menabraknya (dideteksi server), darah pemain bertambah
    /// lalu Jamu langsung berpindah ke lokasi acak lain yang jauh.
    /// </summary>
    public class WorldJamuPickup : MonoBehaviour
    {
        public int JamuId { get; private set; }

        private Transform visualRoot;
        private Vector3 basePosition;
        private const float HoverHeight = 0.14f;
        private const float HoverSpeed = 2.2f;
        private const float RotationSpeed = 65f;

        public void Initialize(int id, Vector3 worldPos)
        {
            JamuId = id;
            basePosition = worldPos;
            transform.position = worldPos;
            SetupVisual();
        }

        public void SetTargetPosition(Vector3 worldPos)
        {
            basePosition = worldPos;
            transform.position = worldPos;
        }

        private void SetupVisual()
        {
            if (visualRoot != null) return;

            var vObj = new GameObject("Visual");
            vObj.transform.SetParent(transform, false);
            visualRoot = vObj.transform;

            GameObject modelObj = null;
            var botjoPrefab = Resources.Load<GameObject>("Items/Totem");
            if (botjoPrefab != null)
            {
                modelObj = Instantiate(botjoPrefab, visualRoot);
                modelObj.name = "JamuModel";
                foreach (var c in modelObj.GetComponentsInChildren<Collider>()) Destroy(c);
                modelObj.transform.localScale = Vector3.one * 0.032f;
                modelObj.transform.localPosition = Vector3.zero;
            }
            else
            {
                modelObj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                modelObj.name = "JamuFallback";
                modelObj.transform.SetParent(visualRoot, false);
                modelObj.transform.localScale = new Vector3(0.22f, 0.30f, 0.22f);
                var col = modelObj.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }

            // Warna hijau herbal menyala lembut pada material agar jelas terlihat sebagai Jamu Heal
            var renderers = modelObj.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r == null) continue;
                var mpb = new MaterialPropertyBlock();
                r.GetPropertyBlock(mpb);
                mpb.SetColor("_EmissionColor", new Color(0.15f, 0.75f, 0.30f, 1f));
                r.SetPropertyBlock(mpb);
            }

            // Cahaya aura hijau penyembuh agar mudah ditemukan di malam hari
            var lightObj = new GameObject("JamuGlowLight");
            lightObj.transform.SetParent(visualRoot, false);
            lightObj.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            var l = lightObj.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 4.8f;
            l.intensity = 2.4f;
            l.color = new Color(0.25f, 1.0f, 0.45f);
        }

        private void Update()
        {
            float yOffset = Mathf.Sin(Time.time * HoverSpeed + JamuId * 1.7f) * HoverHeight;
            transform.position = basePosition + new Vector3(0f, yOffset, 0f);
            if (visualRoot != null)
            {
                visualRoot.Rotate(Vector3.up, RotationSpeed * Time.deltaTime, Space.World);
            }
        }
    }
}
