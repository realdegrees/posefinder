#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Drawing functions for the debug output of a <see cref="MotionModule"/>. All positions are in world space, all widths are half widths in metres.</summary>
    public sealed class MotionDebugDraw
    {
        const float Width = 0.010f;

        readonly DebugLines _lines;
        internal readonly List<(string name, string value)> Values = new();

        internal MotionDebugDraw(DebugLines lines) => _lines = lines;

        /// <summary>Length of velocity arrows in metres per m/s, as set in the <see cref="MotionDebugView"/>.</summary>
        public float ArrowScale { get; internal set; }

        public void Line(Vector3 from, Vector3 to, Color color, float width = Width) => _lines.Line(from, to, color, width);
        /// <summary>A line with an arrowhead at its end.</summary>
        public void Arrow(Vector3 from, Vector3 direction, Color color, float width = Width) => _lines.Arrow(from, direction, color, width);
        public void Point(Vector3 position, Color color, float radius = 0.03f) => _lines.Point(position, color, radius);
        /// <summary>A horizontal circle.</summary>
        public void Circle(Vector3 center, float radius, Color color, float width = Width) => _lines.Ring(center, radius, color, width);
        /// <summary>Adds a row to the panel of the debug view.</summary>
        public void Value(string name, string value) => Values.Add((name, value));
    }
}
