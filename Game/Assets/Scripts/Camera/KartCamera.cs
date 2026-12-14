using UnityEngine;

namespace DailyKartCup.CameraRig
{
    /// <summary>
    /// A simple chase camera that sits behind and above the kart.
    /// Runs in LateUpdate, after the kart has moved this frame, so it never lags a frame behind.
    /// </summary>
    public class KartCamera : MonoBehaviour
    {
        public Transform target;
        public float distance = 6f;
        public float height = 2.5f;
        public float lookAheadHeight = 1f;

        [Tooltip("Lower = camera snaps to the kart, higher = camera trails behind more smoothly.")]
        public float followSmoothTime = 0.12f;

        [Tooltip("How quickly the camera swings round to face the kart's direction.")]
        public float rotationSharpness = 8f;

        Vector3 velocity;
        float yaw;

        void Start()
        {
            if (target != null) yaw = target.eulerAngles.y;
        }

        void LateUpdate()
        {
            if (target == null) return;

            // Swing smoothly towards the kart's heading. The exponential form keeps it
            // frame-rate independent: it feels the same at 30 or 144 fps.
            float t = 1f - Mathf.Exp(-rotationSharpness * Time.deltaTime);
            yaw = Mathf.LerpAngle(yaw, target.eulerAngles.y, t);

            Quaternion orbit = Quaternion.Euler(0f, yaw, 0f);
            Vector3 desired = target.position + orbit * new Vector3(0f, height, -distance);

            transform.position = Vector3.SmoothDamp(transform.position, desired, ref velocity, followSmoothTime);
            transform.LookAt(target.position + Vector3.up * lookAheadHeight);
        }

        /// <summary>Jump straight to the right place, e.g. after a restart.</summary>
        public void SnapToTarget()
        {
            if (target == null) return;
            yaw = target.eulerAngles.y;
            Quaternion orbit = Quaternion.Euler(0f, yaw, 0f);
            transform.position = target.position + orbit * new Vector3(0f, height, -distance);
            transform.LookAt(target.position + Vector3.up * lookAheadHeight);
            velocity = Vector3.zero;
        }
    }
}
