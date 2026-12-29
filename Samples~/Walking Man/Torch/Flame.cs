#nullable enable
using UnityEngine;

namespace Posefinder.Sample
{
    /// <summary>Varies the intensity of a light.</summary>
    [RequireComponent(typeof(Light))]
    public sealed class Flame : MonoBehaviour
    {
        public float intensity = 1.5f, unrest = 0.35f;
        Light _light = null!;

        void Awake() => _light = GetComponent<Light>();

        void Update()
        {
            float now = Mathf.PerlinNoise(Time.time * 5f, 0f) * 0.7f + Mathf.PerlinNoise(Time.time * 13f, 5f) * 0.3f;
            _light.intensity = intensity * (1f + (now - 0.5f) * 2f * unrest);
        }
    }
}
