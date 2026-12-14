using DailyKartCup.CameraRig;
using DailyKartCup.Core;
using DailyKartCup.Dev;
using DailyKartCup.Kart;
using DailyKartCup.Online;
using DailyKartCup.Race;
using DailyKartCup.UI;
using DailyKartCup.World;
using UnityEngine;

namespace DailyKartCup
{
    /// <summary>
    /// The one component the scene needs. On Play it:
    ///   1. works out today's challenge (track + kart) from the date,
    ///   2. builds the track, the kart and the camera,
    ///   3. starts the race, the online service and the UI.
    ///
    /// Setup: empty scene → empty GameObject → add this component → Play.
    /// </summary>
    public class GameBootstrap : MonoBehaviour
    {
        [Header("Server")]
        [Tooltip("Where the ASP.NET Core API runs. Leave the default when running the Api project locally.")]
        public string apiBaseUrl = "http://localhost:5080";

        [Tooltip("Public address of the game for invite links, e.g. https://you.itch.io/daily-kart-cup")]
        public string publicGameUrl = "";

        [Header("Testing")]
        [Tooltip("Play another day's track, e.g. 2027-01-31. Empty = today (UTC). Online times only count for today.")]
        public string overrideDate = "";

        void Awake()
        {
            // 60 physics steps per second: lap times are counted in these steps,
            // and the server assumes the same rate when it checks a lap.
            Time.fixedDeltaTime = DailyChallenge.StepSeconds;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 1;

            var date = System.DateTime.UtcNow;
            if (!string.IsNullOrEmpty(overrideDate) && DailyChallenge.TryParseDateKey(overrideDate, out var custom)) date = custom;
            var daily = DailyChallenge.ForDate(date);

            TrackBuilder.Build(daily.Track);
            EnsureLight();

            var kart = BuildKart(daily);
            var cam = BuildCamera(kart.transform);
            kart.Restarted += cam.SnapToTarget;

            var online = gameObject.AddComponent<OnlineService>();
            online.apiBaseUrl = apiBaseUrl;
            online.publicGameUrl = publicGameUrl;

            var race = gameObject.AddComponent<RaceManager>();
            race.Setup(daily, kart, online);

            gameObject.AddComponent<GameHud>().Setup(race, online);
            gameObject.AddComponent<DebugHud>().kart = kart;

            online.Init(daily.DateKey);
        }

        static KartController BuildKart(DailyChallenge daily)
        {
            Vector3 position = TrackBuilder.ToWorld(daily.Track.StartPosition, 0.35f);
            Quaternion rotation = Quaternion.Euler(0f, daily.Track.StartYawDegrees, 0f);

            var go = new GameObject("Kart");
            go.transform.SetPositionAndRotation(position, rotation);

            // One box collider with no friction, so the kart slides along walls instead
            // of sticking to them. Our own grip code handles the road.
            var collider = go.AddComponent<BoxCollider>();
            collider.size = new Vector3(1.3f, 0.6f, 2.1f);
            collider.material = new PhysicsMaterial("Kart")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounciness = 0.1f,
            };

            var body = go.AddComponent<Rigidbody>();
            body.mass = 150f;
            body.centerOfMass = new Vector3(0f, -0.2f, 0f);

            go.AddComponent<KartInput>();
            var controller = go.AddComponent<KartController>();
            controller.tuning = daily.Kart;
            controller.SetSpawn(position, rotation);

            KartVisual.Build(go.transform, KartVisual.PlayerColor);
            return controller;
        }

        static KartCamera BuildCamera(Transform target)
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            cam.fieldOfView = 65f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.8f, 0.95f);

            // Note: don't use ?? with Unity components. Unity overrides "== null" for
            // destroyed objects, but ?? ignores that override. TryGetComponent is safe.
            if (!cam.TryGetComponent(out KartCamera rig)) rig = cam.gameObject.AddComponent<KartCamera>();
            rig.target = target;
            rig.SnapToTarget();
            return rig;
        }

        static void EnsureLight()
        {
            if (FindAnyObjectByType<Light>() != null) return;
            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }
    }
}
