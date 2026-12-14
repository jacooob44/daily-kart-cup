using System.Collections.Generic;
using DailyKartCup.Core;
using DailyKartCup.World;
using UnityEngine;

namespace DailyKartCup.Race
{
    /// <summary>
    /// Replays a recorded lap: a see-through-ish kart that follows the stored
    /// positions. It has no collider, so you drive straight through it.
    /// </summary>
    public class GhostPlayer : MonoBehaviour
    {
        public string Label { get; private set; }
        public int FinishFrame => samples != null ? samples.Count - 1 : 0;
        public bool HasLap => samples != null && samples.Count > 1;

        List<GhostSample> samples;

        public static GhostPlayer Create(string label, Color color)
        {
            var go = new GameObject("Ghost: " + label);
            KartVisual.Build(go.transform, color);
            var ghost = go.AddComponent<GhostPlayer>();
            ghost.Label = label;
            go.SetActive(false);
            return ghost;
        }

        public void SetLap(List<GhostSample> lap, string label = null)
        {
            samples = lap;
            if (label != null) Label = label;
        }

        /// <summary>Put the ghost where it was at this (fractional) frame of its lap.</summary>
        public void ShowAt(float frame, bool visible)
        {
            if (!HasLap || !visible)
            {
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);
            frame = Mathf.Clamp(frame, 0f, samples.Count - 1);
            int i = Mathf.FloorToInt(frame);
            int j = Mathf.Min(i + 1, samples.Count - 1);
            float t = frame - i;

            GhostSample a = samples[i], b = samples[j];
            var position = new Vector3(Mathf.Lerp(a.X, b.X, t), 0.35f, Mathf.Lerp(a.Z, b.Z, t));
            var rotation = Quaternion.Euler(0f, Mathf.LerpAngle(a.Yaw, b.Yaw, t), 0f);
            transform.SetPositionAndRotation(position, rotation);
        }
    }
}
