using UnityEngine;

namespace DailyKartCup.Kart
{
    /// <summary>
    /// Connects the pure KartSimulation to Unity's physics.
    ///
    /// Each physics step:
    ///   1. read the Rigidbody's real velocity (so wall hits are respected),
    ///   2. let KartSimulation work out the new speed and heading,
    ///   3. write the result back to the Rigidbody.
    ///
    /// We drive the velocity directly instead of using WheelColliders. That is
    /// the usual trick for arcade racers: it is tight and predictable, which is
    /// exactly the "handling" problem we want to fix.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(KartInput))]
    public class KartController : MonoBehaviour
    {
        [Tooltip("All the numbers that decide how the kart feels. Tune these in Play mode.")]
        public KartTuning tuning = new KartTuning();

        [Tooltip("How far below the kart's centre we look for the ground.")]
        public float groundCheckDistance = 0.6f;

        /// <summary>Held in place on the start line (during the countdown).</summary>
        public bool Frozen { get; set; }

        /// <summary>When false the kart ignores the player and just rolls to a stop (after the finish).</summary>
        public bool AcceptInput { get; set; } = true;

        /// <summary>Raised after a restart, so other things (camera, timer) can reset too.</summary>
        public event System.Action Restarted;

        Rigidbody body;
        KartInput input;
        KartMotion motion;
        Vector3 spawnPosition;
        Quaternion spawnRotation;

        public Rigidbody Body => body;
        public KartInput Input => input;
        public KartMotion Motion => motion;
        public bool IsGrounded { get; private set; }

        /// <summary>Speed in km/h, for the HUD.</summary>
        public float SpeedKmh => body != null ? body.linearVelocity.magnitude * 3.6f : 0f;

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            input = GetComponent<KartInput>();

            // Smooths the rendered position between physics steps. Without this the
            // kart visibly stutters when the frame rate and physics rate differ,
            // which players experience as "lag".
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            // We set rotation ourselves. Freezing it stops walls from spinning the kart.
            body.constraints = RigidbodyConstraints.FreezeRotation;

            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
        }

        void FixedUpdate()
        {
            if (Frozen)
            {
                body.linearVelocity = Vector3.zero;
                return;
            }

            IsGrounded = Physics.Raycast(body.position, Vector3.down, groundCheckDistance,
                                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            // In the air: let gravity do its thing, no steering or throttle.
            if (!IsGrounded) return;

            // 1. Read the real velocity, in the kart's own forward/right directions.
            //    Use the Rigidbody's rotation, not transform's: with interpolation on,
            //    transform is a smoothed in-between pose meant for rendering only.
            Vector3 velocity = body.linearVelocity;
            Quaternion current = body.rotation;
            motion.Yaw = current.eulerAngles.y;
            motion.ForwardSpeed = Vector3.Dot(velocity, current * Vector3.forward);
            motion.LateralSpeed = Vector3.Dot(velocity, current * Vector3.right);

            // 2. Run the driving rules.
            KartInputFrame frame = AcceptInput ? input.Current : default;
            motion = KartSimulation.Step(motion, frame, tuning, Time.fixedDeltaTime);

            // 3. Write the result back. Keep the vertical speed so gravity still works.
            Quaternion rotation = Quaternion.Euler(0f, motion.Yaw, 0f);
            body.MoveRotation(rotation);

            Vector3 newVelocity = rotation * new Vector3(motion.LateralSpeed, 0f, motion.ForwardSpeed);
            newVelocity.y = velocity.y;
            body.linearVelocity = newVelocity;
        }

        /// <summary>Instant restart: back to the start line, all speed gone.</summary>
        public void Restart()
        {
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            motion = default;
            Restarted?.Invoke();
        }

        public void SetSpawn(Vector3 position, Quaternion rotation)
        {
            spawnPosition = position;
            spawnRotation = rotation;
        }
    }
}
