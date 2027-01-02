#nullable enable
using Posefinder.Unity;
using UnityEngine;

namespace Posefinder.Sample
{
    /// <summary>Example for <see cref="IMotionInput"/>: moves the character by keyboard input and provides the predicted trajectory. Without input the character
    /// follows a square path. In a game the movement code takes this role.</summary>
    [RequireComponent(typeof(MotionCharacter))]
    public sealed class Walker : MonoBehaviour, IMotionInput
    {
        [Tooltip("Speeds in metres per second. Use the speeds of your clips.")]
        public float walkSpeed = 2f, runSpeed = 5f;
        [Tooltip("Time in seconds in which 90 % of a speed change is reached.")]
        public float response = 0.35f;
        [Tooltip("Time in seconds in which 90 % of a direction change is reached.")]
        public float turnResponse = 0.35f;
        [Tooltip("Tags of clips the character only uses on request. The pose search skips them. Tags the database does not contain are ignored.")]
        public string excludedTags = "crouch, slide, out of slide, airborne, climb, idle break";
        public Camera? view;

        MotionCharacter _character = null!;
        System.Numerics.Vector2 _velocity, _acceleration, _wanted;
        float _yaw, _turning, _wantedYaw, _alone = 10f;
        const string Help = "W A S D: Walk     Shift: Run     Tab: Debug View";
        public const string Missing = "Posefinder contains no animations. Assign a baked Motion Database to the Motion Character of the sample. It is created from your own clips, "
            + "or from those of the Game Animation Sample with Tools > Posefinder > Import Game Animation Sample Clips.";
        bool _forward, _back, _left, _right, _fast;

        public TagFilter Filter => _character.Database is { } database ? new TagFilter { None = database.AnyTag(excludedTags) } : default;
        public Vector3 Velocity => new Vector3(_velocity.X, 0f, _velocity.Y);

        public RootPose At(float time)
        {
            System.Numerics.Vector2 way = Prediction.Eased(_velocity, _acceleration, _wanted, response, time);
            System.Numerics.Vector3 at = transform.position.ToNumerics();
            return new RootPose(new System.Numerics.Vector3(at.X + way.X, at.Y, at.Z + way.Y),
                Prediction.EasedYaw(_yaw, _turning, _wantedYaw, turnResponse, time));
        }

        public System.Numerics.Vector3? DesiredVelocity => new System.Numerics.Vector3(_wanted.X, 0f, _wanted.Y);

        void Awake()
        {
            _character = GetComponent<MotionCharacter>();
            _yaw = _wantedYaw = transform.eulerAngles.y * Mathf.Deg2Rad;
        }

        void Start()
        {
            if (_character.Database == null) Debug.LogWarning(Missing, this);
        }

        // IMGUI events are available with both input systems.
        void OnGUI()
        {
            Event now = Event.current;
            _fast = now.shift;
            if (_character.Database == null)
            {
                GUI.Box(new Rect(Screen.width / 2f - 260f, 24f, 520f, 64f), Missing, new GUIStyle(GUI.skin.box) { wordWrap = true, alignment = TextAnchor.MiddleCenter });
                return;
            }
            GUI.Label(new Rect(16f, Screen.height - 34f, 900f, 24f), Help);
            if (now.type != EventType.KeyDown && now.type != EventType.KeyUp) return;
            bool down = now.type == EventType.KeyDown;
            if (down && now.keyCode == KeyCode.Tab && TryGetComponent(out MotionDebugView debug)) debug.enabled = !debug.enabled;
            if (now.keyCode == KeyCode.W) _forward = down;
            else if (now.keyCode == KeyCode.S) _back = down;
            else if (now.keyCode == KeyCode.A) _left = down;
            else if (now.keyCode == KeyCode.D) _right = down;
        }

        void Update()
        {
            if (_character.Database != null) Step(Time.deltaTime);
        }

        public void Step(float dt)
        {
            if (dt <= 0f) return;
            var keys = new Vector2((_right ? 1f : 0f) - (_left ? 1f : 0f), (_forward ? 1f : 0f) - (_back ? 1f : 0f));
            _alone = keys == Vector2.zero ? _alone + dt : 0f;
            Vector3 way = _alone > 5f ? Round(_alone - 5f) : Along(keys) * (_fast ? runSpeed : walkSpeed);
            _wanted = new System.Numerics.Vector2(way.x, way.z);
            if (way != Vector3.zero) _wantedYaw = Mathf.Atan2(way.x, way.z);

            System.Numerics.Vector2 before = _velocity;
            System.Numerics.Vector2 moved = Prediction.Eased(_velocity, _acceleration, _wanted, response, dt);
            const float Look = 0.001f;
            System.Numerics.Vector2 after = Prediction.Eased(_velocity, _acceleration, _wanted, response, dt + Look);
            _velocity = (after - moved) / Look;
            _acceleration = (_velocity - before) / dt;
            float yaw = Prediction.EasedYaw(_yaw, _turning, _wantedYaw, turnResponse, dt);
            _turning = Mathf.DeltaAngle(_yaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg) * Mathf.Deg2Rad / dt;
            _yaw = yaw;
            transform.SetPositionAndRotation(transform.position + new Vector3(moved.X, 0f, moved.Y), Quaternion.Euler(0f, _yaw * Mathf.Rad2Deg, 0f));
        }

        Vector3 Along(Vector2 keys)
        {
            if (keys == Vector2.zero) return Vector3.zero;
            Vector3 ahead = view != null ? view.transform.forward : Vector3.forward;
            ahead.y = 0f;
            return (Quaternion.LookRotation(ahead) * new Vector3(keys.x, 0f, keys.y)).normalized;
        }

        /// <summary>Velocity along a square path with a pause at three of the corners.</summary>
        Vector3 Round(float time)
        {
            const float Side = 4f, Rest = 1.5f;
            int leg = (int)(time / (Side + Rest));
            if (leg % 4 != 3 && time % (Side + Rest) > Side) return Vector3.zero;
            return Quaternion.Euler(0f, 90f * leg, 0f) * Vector3.forward * (leg % 3 == 1 ? runSpeed : walkSpeed);
        }

        void LateUpdate()
        {
            if (view == null) return;
            Vector3 at = transform.position + Vector3.up * 0.9f;
            view.transform.position = Vector3.Lerp(view.transform.position, at + new Vector3(3.2f, 1.6f, -3.2f), 1f - Mathf.Exp(-6f * Time.deltaTime));
            view.transform.LookAt(at);
        }
    }
}
