using UnityEngine;
using Pucaci.Player;

namespace Pucaci.Props
{
    /// <summary>
    /// Memberikan efek fisika interaktif di mana pohon jagung memiliki collider SOLID (tidak tembus),
    /// namun saat tersenggol / didorong oleh player, pohon akan tergeser posisinya (slide aside)
    /// dan menekuk miring sehingga player dapat terus melangkah lewat tanpa terblokir.
    /// Setelah player melewatinya, pohon akan membal kembali secara perlahan ke posisi semula.
    /// Tanpa sound effect.
    /// </summary>
    [DisallowMultipleComponent]
    public class CornPlantPhysics : MonoBehaviour
    {
        [Header("Physical Sliding / Displacement (Kegeser)")]
        [Tooltip("Jarak maksimal pohon bisa tergeser saat didorong player")]
        [SerializeField] private float maxSlideDistance = 1.0f;

        [Tooltip("Kecepatan geser pohon saat disenggol player")]
        [SerializeField] private float pushResponsiveness = 9.0f;

        [Tooltip("Kekuatan pegas untuk mengembalikan pohon ke posisi semula")]
        [SerializeField] private float returnStiffness = 25f;

        [Tooltip("Peredam pegas agar gerakan kembali stabil dan natural")]
        [SerializeField] private float returnDamping = 6f;

        [Header("Tilt & Bend (Tekukan Fisik)")]
        [Tooltip("Sudut kemiringan maksimal saat pohon tergeser")]
        [SerializeField] private float maxTiltAngle = 18f;

        private Vector3 initialLocalPosition;
        private Quaternion initialLocalRotation;

        private Vector3 currentOffset = Vector3.zero;
        private Vector3 targetOffset = Vector3.zero;
        private Vector3 slideVelocity = Vector3.zero;

        private float currentTilt = 0f;
        private float tiltVelocity = 0f;
        private Vector3 localTiltAxis = Vector3.right;

        private CapsuleCollider solidCollider;
        private float lastPushedTime = 0f;

        private const float PlantRadius = 0.35f;

        private void Awake()
        {
            initialLocalPosition = transform.localPosition;
            initialLocalRotation = transform.localRotation;

            // Pastikan memiliki CapsuleCollider SOLID (TIDAK TEMBUS)
            solidCollider = GetComponent<CapsuleCollider>();
            if (solidCollider == null)
            {
                solidCollider = gameObject.AddComponent<CapsuleCollider>();
            }

            solidCollider.isTrigger = false; // SOLID! Player tidak nembus
            solidCollider.radius = PlantRadius;
            solidCollider.height = 4.0f;
            solidCollider.center = new Vector3(0f, 2.0f, 0f);

            // Hapus AudioSource jika ada
            var audio = GetComponent<AudioSource>();
            if (audio != null)
            {
                Destroy(audio);
            }
        }

        /// <summary>
        /// Dipanggil langsung oleh CharacterController player saat menabrak/mendorong collider pohon ini.
        /// </summary>
        public void OnPushedByCharacter(Vector3 pusherWorldPos, Vector3 moveDirection, float pusherRadius)
        {
            ApplyPushForce(pusherWorldPos, moveDirection, pusherRadius, 1.0f);
        }

        private void ApplyPushForce(Vector3 pusherWorldPos, Vector3 moveDirection, float pusherRadius, float forceMultiplier)
        {
            Vector3 plantWorldBase = transform.position;
            Vector3 pushDir = plantWorldBase - pusherWorldPos;
            pushDir.y = 0f;

            float dist = pushDir.magnitude;
            if (dist < 0.01f)
            {
                pushDir = moveDirection;
                pushDir.y = 0f;
            }

            if (pushDir.sqrMagnitude < 0.001f)
            {
                pushDir = transform.forward;
            }

            pushDir.Normalize();

            // Bila player sedang bergerak, arahkan geseran sedikit menyamping / searah gerak agar mudah dilewati
            if (moveDirection.sqrMagnitude > 0.05f)
            {
                Vector3 moveDirNorm = moveDirection.normalized;
                moveDirNorm.y = 0f;
                pushDir = Vector3.Lerp(pushDir, moveDirNorm, 0.45f).normalized;
            }

            // Hitung pergeseran di ruang lokal parent
            Vector3 localPushDir = transform.parent != null
                ? transform.parent.InverseTransformDirection(pushDir)
                : pushDir;

            float pushStep = pushResponsiveness * Time.deltaTime * forceMultiplier;
            targetOffset += localPushDir * pushStep;
            targetOffset = Vector3.ClampMagnitude(targetOffset, maxSlideDistance);

            // Sumbu kemiringan tegak lurus arah dorongan
            Vector3 worldTiltAxis = Vector3.Cross(Vector3.up, pushDir).normalized;
            if (worldTiltAxis.sqrMagnitude > 0.01f)
            {
                localTiltAxis = transform.InverseTransformDirection(worldTiltAxis);
            }

            lastPushedTime = Time.time;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Periksa kedekatan dengan pemain aktif untuk auto-geser mulus saat kontak fisik
            CheckPlayerProximityPush();

            // Jika tidak lagi didorong dalam 0.12 detik terakhir, target pergeseran perlahan kembali ke posisi awal
            if (Time.time - lastPushedTime > 0.12f)
            {
                targetOffset = Vector3.MoveTowards(targetOffset, Vector3.zero, 1.8f * dt);
            }

            // Simulasi fisika pegas posisi (Second-Order Damped Spring)
            Vector3 force = (targetOffset - currentOffset) * returnStiffness;
            slideVelocity += (force - (slideVelocity * returnDamping)) * dt;
            currentOffset += slideVelocity * dt;

            // Batasi pergeseran agar tidak melebihi jarak batas
            currentOffset = Vector3.ClampMagnitude(currentOffset, maxSlideDistance * 1.1f);

            // Terapkan translasi posisi lokal (efek pohon tergeser secara fisik)
            transform.localPosition = initialLocalPosition + currentOffset;

            // Hitung kemiringan tekuk proporsional terhadap pergeseran
            float offsetMagnitude = currentOffset.magnitude;
            float targetTilt = Mathf.Clamp01(offsetMagnitude / maxSlideDistance) * maxTiltAngle;
            currentTilt = Mathf.SmoothDamp(currentTilt, targetTilt, ref tiltVelocity, 0.06f);

            if (localTiltAxis.sqrMagnitude > 0.01f)
            {
                transform.localRotation = initialLocalRotation * Quaternion.AngleAxis(currentTilt, localTiltAxis);
            }
        }

        private void CheckPlayerProximityPush()
        {
            var players = PlayerCharacterController.ActivePlayers;
            if (players == null || players.Count == 0) return;

            Vector3 plantPos = transform.position;

            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;

                Vector3 playerPos = p.transform.position;
                Vector3 toPlant = plantPos - playerPos;
                toPlant.y = 0f;

                float dist = toPlant.magnitude;
                float playerRadius = 0.45f;
                float combinedRadius = playerRadius + PlantRadius + 0.1f;

                // Jika player berada dalam jarak kontak fisik / mendorong pohon
                if (dist < combinedRadius)
                {
                    CharacterController cc = p.GetComponent<CharacterController>();
                    Vector3 moveDir = cc != null ? cc.velocity : p.transform.forward;
                    moveDir.y = 0f;

                    float penetration = combinedRadius - dist;
                    float force = Mathf.Clamp(penetration * 4.0f, 1.0f, 5.0f);

                    ApplyPushForce(playerPos, moveDir, playerRadius, force);
                    break;
                }
            }
        }
    }
}
