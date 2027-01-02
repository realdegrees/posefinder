#nullable enable
using System.Collections.Generic;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Polar chart of the speeds the clips cover within the stretch range. The angle is the movement direction, the distance from the center the
    /// speed.</summary>
    static class SpeedChart
    {
        static readonly Color Covered = new Color(0.28f, 0.59f, 0.70f), Open = new Color(0.21f, 0.38f, 0.45f), Gap = new Color(0.29f, 0.26f, 0.23f);
        const int Steps = 4;

        /// <param name="tag">Only clips with these tags are shown.</param>
        /// <param name="range">Share by which a clip may be sped up or slowed down.</param>
        /// <param name="runsFrom">See <see cref="MatcherSettings.RunsFrom"/>.</param>
        /// <param name="sprintsFrom">See <see cref="MatcherSettings.RunsFrom"/>.</param>
        public static void Draw(MotionDatabase database, ulong tag, float range, float runsFrom, float sprintsFrom)
        {
            ClipSpeeds speeds = database.Data.Speeds;
            var filter = new TagFilter { All = tag };
            float fastest = 0f;
            for (int d = 0; d < ClipSpeeds.Directions; d++)
                for (int g = 0; g < ClipSpeeds.Groups; g++) fastest = Mathf.Max(fastest, speeds.At(filter, d, g).fastest);
            if (fastest <= 0f)
            {
                EditorGUILayout.HelpBox("No clip moves at a constant speed.", MessageType.Info);
                return;
            }
            Rect rect = GUILayoutUtility.GetRect(100f, 250f, GUILayout.ExpandWidth(true));
            Vector2 centre = rect.center;
            float radius = Mathf.Min(rect.width, rect.height) * 0.5f - 14f, edge = fastest * 1.25f;
            Vector2 off = Event.current.mousePosition - centre;
            string told = " ";
            if (off.magnitude < radius)
            {
                float speed = off.magnitude / radius * edge;
                var velocity = new System.Numerics.Vector2(off.x, -off.y) / off.magnitude * speed;
                int group = speeds.Nearest(velocity, filter, -1, runsFrom, sprintsFrom, out float its);
                told = $"{speed:F1} m/s: " + (group < 0 ? "no clips in this direction" : $"clips of {its:F1} m/s, {(speed >= its ? "+" : "")}{(speed / its - 1f) * 100f:F0} %");
            }
            EditorGUILayout.LabelField(told, EditorStyles.centeredGreyMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                Key(Covered, "Within the range");
                Key(Open, "Slowest and fastest clips");
                Key(Gap, "Gap");
                GUILayout.FlexibleSpace();
            }
            if (Event.current.type != EventType.Repaint) return;

            for (int d = 0; d < ClipSpeeds.Directions; d++)
            {
                Bands(speeds, filter, d, range, edge);
                foreach ((float from, float to, Color color) in Found) Ring(centre, d, from / edge * radius, to / edge * radius, color);
            }
            float every = edge > 12f ? 4f : edge > 5f ? 2f : 1f;
            for (float speed = every; speed < edge; speed += every)
            {
                float at = speed / edge * radius;
                Handles.color = new Color(1f, 1f, 1f, 0.22f);
                Handles.DrawWireDisc(centre, Vector3.forward, at);
                GUI.Label(new Rect(centre.x + 3f, centre.y - at - 14f, 50f, 14f), $"{speed:0} m/s", new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = Color.white } });
            }
            Handles.color = new Color(0.93f, 0.96f, 0.97f);
            for (int d = 0; d < ClipSpeeds.Directions; d++)
                for (int g = 0; g < ClipSpeeds.Groups; g++)
                {
                    (float slowest, float most) = speeds.At(filter, d, g);
                    if (slowest <= 0f) continue;
                    Handles.DrawSolidDisc(centre + Way(d) * (slowest / edge * radius), Vector3.forward, 2f);
                    if (most > slowest * 1.05f) Handles.DrawSolidDisc(centre + Way(d) * (most / edge * radius), Vector3.forward, 2f);
                }
            GUI.Label(new Rect(centre.x - 40f, rect.y - 1f, 80f, 14f), "Forward", EditorStyles.centeredGreyMiniLabel);
            GUI.Label(new Rect(centre.x - 40f, centre.y + radius, 80f, 14f), "Backward", EditorStyles.centeredGreyMiniLabel);
        }

        static readonly List<(float from, float to, Color color)> Found = new List<(float, float, Color)>();
        static readonly List<(float slowest, float fastest)> Speeds = new List<(float, float)>();

        /// <summary>The bands of a direction from the center outward.</summary>
        static void Bands(ClipSpeeds speeds, in TagFilter filter, int direction, float range, float edge)
        {
            Found.Clear();
            Speeds.Clear();
            for (int g = 0; g < ClipSpeeds.Groups; g++) if (speeds.At(filter, direction, g) is (> 0f, _) and var its) Speeds.Add(its);
            Speeds.Sort();
            if (Speeds.Count == 0)
            {
                Found.Add((0f, edge, Gap));
                return;
            }
            float end = Speeds[0].slowest / (1f + range);
            Found.Add((0f, end, Open));
            foreach ((float slowest, float fastest) in Speeds)
            {
                float low = slowest / (1f + range), high = Mathf.Min(fastest * (1f + range), edge);
                if (low > end) Found.Add((end, low, Gap));
                if (high > end) Found.Add((Mathf.Max(low, end), high, Covered));
                end = Mathf.Max(end, high);
            }
            if (end < edge) Found.Add((end, edge, Open));
        }

        static Vector2 Way(float direction)
        {
            float angle = direction / ClipSpeeds.Directions * 2f * Mathf.PI;
            return new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
        }

        static void Ring(Vector2 centre, int direction, float inner, float outer, Color color)
        {
            Handles.color = color;
            for (int i = 0; i < Steps; i++)
            {
                Vector2 a = Way(direction - 0.5f + (float)i / Steps), b = Way(direction - 0.5f + (i + 1f) / Steps);
                Handles.DrawAAConvexPolygon(centre + a * outer, centre + b * outer, centre + b * inner, centre + a * inner);
            }
        }

        static void Key(Color color, string text)
        {
            Rect at = GUILayoutUtility.GetRect(10f, 14f, GUILayout.Width(10f));
            EditorGUI.DrawRect(new Rect(at.x, at.y + 3f, 9f, 9f), color);
            GUILayout.Label(text, EditorStyles.miniLabel);
        }
    }
}
