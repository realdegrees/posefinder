#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Posefinder.Unity
{
    /// <summary>Collects lines, arrows and points in world space and renders them as one mesh.</summary>
    sealed class DebugLines
    {
        readonly List<Vector3> _positions = new();
        readonly List<Color> _colors = new();
        readonly List<Vector4> _tangents = new();
        readonly List<Vector2> _corners = new();
        readonly List<int> _indices = new();
        GameObject? _object;
        Mesh _mesh = null!;
        Material _material = null!;

        public void Clear()
        {
            _positions.Clear();
            _colors.Clear();
            _tangents.Clear();
            _corners.Clear();
            _indices.Clear();
        }

        /// <param name="width">Half of the width in metres.</param>
        public void Line(Vector3 from, Vector3 to, Color color, float width) => Segment(from, to, color, color, width, width);

        /// <summary>A smooth line through points, fading from one opacity to another.</summary>
        /// <param name="end">Share of the line at its end over which it fades out.</param>
        public void Curve(IReadOnlyList<Vector3> points, int count, Color color, float width, float alphaFrom, float alphaTo, float end = 0f)
        {
            int first = _positions.Count;
            for (int i = 0; i < count; i++)
            {
                Vector3 along = points[Mathf.Min(i + 1, count - 1)] - points[Mathf.Max(i - 1, 0)];
                if (along.sqrMagnitude < 1e-10f) along = Vector3.forward * 1e-3f;
                float share = i / (count - 1f);
                color.a = Mathf.Lerp(alphaFrom, alphaTo, share) * (end > 0f ? Mathf.Clamp01((1f - share) / end) : 1f);
                Pair(points[i], along, color, width);
                if (i > 0) Quad(first + i * 2 - 2);
            }
        }

        /// <summary>A line with an arrowhead at its end.</summary>
        public void Arrow(Vector3 from, Vector3 way, Color color, float width)
        {
            float length = way.magnitude, head = Mathf.Min(length * 0.5f, width * 9f);
            if (length < 1e-3f) return;
            Vector3 neck = from + way * ((length - head) / length);
            Segment(from, neck, color, color, width, width);
            Segment(neck, from + way, color, color, width * 3.2f, 0f);
        }

        public void Point(Vector3 at, Color color, float radius)
        {
            int first = _positions.Count;
            for (int i = 0; i < 4; i++) Vertex(at, color, new Vector4(0f, 0f, 0f, radius), new Vector2(i % 2 * 2 - 1, i / 2 * 2 - 1));
            Quad(first);
        }

        /// <summary>A circle on the ground.</summary>
        public void Ring(Vector3 at, float radius, Color color, float width)
        {
            const int Steps = 28;
            int first = _positions.Count;
            for (int i = 0; i <= Steps; i++)
            {
                float angle = i * 2f * Mathf.PI / Steps;
                var way = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                Pair(at + way * radius, new Vector3(way.z, 0f, -way.x), color, width);
                if (i > 0) Quad(first + i * 2 - 2);
            }
        }

        void Segment(Vector3 from, Vector3 to, Color start, Color end, float widthFrom, float widthTo)
        {
            int first = _positions.Count;
            Pair(from, to - from, start, widthFrom);
            Pair(to, to - from, end, widthTo);
            Quad(first);
        }

        void Pair(Vector3 at, Vector3 along, Color color, float width)
        {
            along.Normalize();
            var tangent = new Vector4(along.x, along.y, along.z, width);
            Vertex(at, color, tangent, new Vector2(-1f, 0f));
            Vertex(at, color, tangent, new Vector2(1f, 0f));
        }

        void Vertex(Vector3 at, Color color, Vector4 tangent, Vector2 corner)
        {
            _positions.Add(at);
            _colors.Add(QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color);
            _tangents.Add(tangent);
            _corners.Add(corner);
        }

        void Quad(int first)
        {
            _indices.Add(first);
            _indices.Add(first + 1);
            _indices.Add(first + 2);
            _indices.Add(first + 2);
            _indices.Add(first + 1);
            _indices.Add(first + 3);
        }

        public void Render(string name, Shader? shader)
        {
            if (_object == null)
            {
                if (_positions.Count == 0 || shader == null) return;
                _object = new GameObject(name) { hideFlags = HideFlags.DontSave };
                _mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                _mesh.MarkDynamic();
                _material = new Material(shader);
                _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
                var renderer = _object.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = _material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            _mesh.Clear();
            _mesh.SetVertices(_positions);
            _mesh.SetColors(_colors);
            _mesh.SetUVs(0, _tangents);
            _mesh.SetUVs(1, _corners);
            _mesh.SetTriangles(_indices, 0);
        }

        public void Release()
        {
            if (_object == null) return;
            Object.Destroy(_mesh);
            Object.Destroy(_material);
            Object.Destroy(_object);
            _object = null;
        }
    }
}
