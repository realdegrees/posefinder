#nullable enable
using System.Collections.Generic;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Duration of the clips of a database per speed and movement direction relative to the character.</summary>
    public sealed class Coverage
    {
        public const int Ways = 16;
        const int FastestMost = 10;
        /// <summary>Minimum duration in seconds for a direction to count as covered.</summary>
        const float Enough = 0.4f;
        /// <summary>Speed in metres per second below which a frame counts as stationary.</summary>
        const float Still = 0.4f;

        static readonly string[] WayNames = { "Forward", "Forward right", "Right", "Backward right", "Backward", "Backward left", "Left", "Forward left" };

        readonly float[] _seconds = new float[Ways * FastestMost];
        readonly HashSet<int>[] _clips = new HashSet<int>[Ways * FastestMost];

        public float Seconds, Standing;
        /// <summary>Number of speed ranges, each 1 m/s wide.</summary>
        public int Rings = 1;

        /// <param name="tags">Only frames with all of these tags are counted.</param>
        public Coverage(MotionData data, ulong tags)
        {
            for (int c = 0; c < data.Database.Clips.Count; c++)
            {
                ClipRange clip = data.Database.Clips[c];
                float each = 1f / clip.FrameRate;
                for (int frame = clip.Start; frame < clip.End; frame++)
                {
                    if ((data.Database.Tags[frame] & tags) != tags) continue;
                    Seconds += each;
                    System.Numerics.Vector2 speed = data.Velocity(frame);
                    float length = speed.Length();
                    if (length < Still)
                    {
                        Standing += each;
                        continue;
                    }
                    int ring = Mathf.Min(FastestMost - 1, (int)length);
                    Rings = Mathf.Max(Rings, ring + 1);
                    int way = Mathf.RoundToInt(Mathf.Atan2(speed.X, speed.Y) / (2f * Mathf.PI) * Ways);
                    int cell = (way + Ways) % Ways * FastestMost + ring;
                    _seconds[cell] += each;
                    (_clips[cell] ??= new HashSet<int>()).Add(c);
                }
            }
        }

        public float At(int way, int ring) => _seconds[way * FastestMost + ring];
        public IReadOnlyCollection<int> ClipsAt(int way, int ring) => _clips[way * FastestMost + ring] ?? (IReadOnlyCollection<int>)System.Array.Empty<int>();

        /// <summary>The directions, out of eight, that are not covered.</summary>
        public List<string> Gaps()
        {
            var gaps = new List<string>();
            for (int way = 0; way < 8; way++)
            {
                float sum = 0f;
                for (int side = -1; side <= 1; side++)
                    for (int ring = 0; ring < FastestMost; ring++) sum += At((way * 2 + side + Ways) % Ways, ring) * (side == 0 ? 1f : 0.5f);
                if (sum < Enough) gaps.Add(WayNames[way]);
            }
            return gaps;
        }

        public static string Name(int way) => way % 2 == 0 ? WayNames[way / 2] : $"{WayNames[way / 2]} to {WayNames[(way / 2 + 1) % 8].ToLowerInvariant()}";

        /// <summary>Draws a polar chart with the forward direction at the top.</summary>
        /// <returns>The field under the mouse, or -1.</returns>
        public (int way, int ring) Draw(Rect rect, (int way, int ring) picked)
        {
            Vector2 centre = rect.center;
            float radius = Mathf.Min(rect.width, rect.height) * 0.5f - 14f, step = radius / Rings, most = 0.01f;
            foreach (float each in _seconds) most = Mathf.Max(most, each);
            bool dark = EditorGUIUtility.isProSkin;
            Vector2 off = Event.current.mousePosition - centre;
            (int way, int ring) under = (-1, -1);
            if (off.magnitude < radius)
                under = ((Mathf.RoundToInt(Mathf.Atan2(off.x, -off.y) / (2f * Mathf.PI) * Ways) + Ways) % Ways, Mathf.Min(Rings - 1, (int)(off.magnitude / step)));
            if (Event.current.type != EventType.Repaint) return under;
            var points = new Vector3[14];
            for (int way = 0; way < Ways; way++)
                for (int ring = 0; ring < Rings; ring++)
                {
                    float has = At(way, ring);
                    // The square root keeps short durations visible next to long ones.
                    Color color = has < 0.05f ? (dark ? new Color(1f, 1f, 1f, 0.04f) : new Color(0f, 0f, 0f, 0.05f))
                        : Color.Lerp(new Color(0.24f, 0.42f, 0.56f), new Color(0.45f, 0.85f, 0.95f), Mathf.Sqrt(has / most));
                    if ((way, ring) == picked) color = new Color(0.95f, 0.62f, 0.3f);
                    else if ((way, ring) == under) color = Color.Lerp(color, Color.white, 0.25f);
                    float gap = 0.015f, inner = ring * step + 1f, outer = (ring + 1) * step - 1f;
                    for (int i = 0; i < 7; i++)
                    {
                        float angle = (way - 0.5f + i / 6f) / Ways * 2f * Mathf.PI;
                        angle += i == 0 ? gap : i == 6 ? -gap : 0f;
                        var to = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
                        points[i] = centre + to * outer;
                        points[13 - i] = centre + to * inner;
                    }
                    Handles.color = color;
                    for (int i = 0; i < 6; i++) Handles.DrawAAConvexPolygon(points[i], points[i + 1], points[12 - i], points[13 - i]);
                }
            var small = new GUIStyle(EditorStyles.centeredGreyMiniLabel);
            GUI.Label(new Rect(centre.x - 40f, rect.y - 1f, 80f, 14f), "Forward", small);
            GUI.Label(new Rect(centre.x - 40f, centre.y + radius, 80f, 14f), "Backward", small);
            for (int ring = 1; ring <= Rings; ring++)
                if (ring == Rings || Rings < 6 || ring % 2 == 0)
                    GUI.Label(new Rect(centre.x + 2f, centre.y - ring * step - 1f, 46f, 13f), $"{ring} m/s", new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = Color.white } });
            return under;
        }
    }
}
