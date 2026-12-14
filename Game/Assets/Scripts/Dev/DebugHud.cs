using DailyKartCup.Kart;
using UnityEngine;

namespace DailyKartCup.Dev
{
    /// <summary>
    /// Developer overlay for tuning, toggled with F1: speed, slide, drift and frame time.
    /// Keep an eye on the frame time: above 16.7 ms means we're dropping below 60 fps.
    /// </summary>
    public class DebugHud : MonoBehaviour
    {
        public KartController kart;

        bool visible;
        float smoothedFrameTime;

        void Update()
        {
            if (kart != null && kart.Input.ToggleDebugPressed) visible = !visible;
            smoothedFrameTime = Mathf.Lerp(smoothedFrameTime, Time.unscaledDeltaTime, 0.05f);
        }

        void OnGUI()
        {
            if (!visible || kart == null) return;

            GUI.matrix = Matrix4x4.identity;
            var m = kart.Motion;
            float fps = smoothedFrameTime > 0f ? 1f / smoothedFrameTime : 0f;
            string drift = m.IsDrifting ? $"{(m.DriftDirection > 0 ? "right" : "left")} {m.DriftTime:0.0}s" : "-";

            var area = new Rect(10, Screen.height / 2f - 60, 240, 120);
            GUI.Box(area, "Debug (F1)");
            GUI.Label(new Rect(area.x + 10, area.y + 22, 220, 20), $"Speed: {kart.SpeedKmh:0} km/h");
            GUI.Label(new Rect(area.x + 10, area.y + 42, 220, 20), $"Slide: {m.LateralSpeed:0.0} m/s");
            GUI.Label(new Rect(area.x + 10, area.y + 62, 220, 20), $"Drift: {drift}");
            GUI.Label(new Rect(area.x + 10, area.y + 82, 220, 20), $"FPS: {fps:0} ({smoothedFrameTime * 1000f:0.0} ms)");
        }
    }
}
