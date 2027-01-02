#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    /// <summary>An event at a frame of a clip, for example a footstep.</summary>
    public readonly struct MotionEvent
    {
        /// <summary>Frame in the database.</summary>
        public readonly int Frame;
        /// <summary>Index into the list of event names.</summary>
        public readonly int Id;

        public MotionEvent(int frame, int id)
        {
            Frame = frame;
            Id = id;
        }
    }

    /// <summary>Data of a database that is required at runtime: features, root path, foot contacts and events.</summary>
    public sealed class MotionData
    {
        public Database Database { get; }
        /// <summary>Root path of all clips. Each clip has its own space.</summary>
        public RootPose[] Root { get; }
        /// <summary>Foot contacts per frame: 1 for the left foot, 2 for the right foot.</summary>
        public byte[] Contacts { get; }
        /// <summary>Events in ascending order of frames.</summary>
        public IReadOnlyList<MotionEvent> Events { get; }
        public ClipSpeeds Speeds { get; }

        public MotionData(Database database, RootPose[] root, byte[] contacts, IReadOnlyList<MotionEvent> events)
        {
            if (root.Length != database.FrameCount || contacts.Length != database.FrameCount)
                throw new ArgumentException("Root path and contacts must have one entry per frame.");
            for (int i = 1; i < events.Count; i++)
                if (events[i].Frame < events[i - 1].Frame) throw new ArgumentException("Events must be in ascending order of frames.", nameof(events));
            Database = database;
            Root = root;
            Contacts = contacts;
            Events = events;
            Speeds = new ClipSpeeds(this);
        }

        /// <summary>Root movement of a clip from one frame to another. A looping clip continues at its start, any other clip stops at its ends.</summary>
        /// <param name="from">Frame in the database.</param>
        /// <param name="frames">Number of frames ahead, or back if it is negative.</param>
        public RootPose Movement(in ClipRange clip, float from, float frames)
        {
            int first = clip.Start, last = clip.End - 1, length = last - first;
            float to = from + frames;
            RootPose start = At(Math.Clamp(from, first, last));
            if (!clip.Loops || length <= 0 || to >= first && to <= last) return start.To(At(Math.Clamp(to, first, last)));
            bool ahead = to > last;
            int leave = ahead ? last : first, enter = ahead ? first : last;
            RootPose way = start.To(Root[leave]), lap = Root[enter].To(Root[leave]);
            for (to += ahead ? -length : length; to > last || to < first; to += ahead ? -length : length) way = way.Then(lap);
            return way.Then(Root[enter].To(At(to)));
        }

        readonly Dictionary<ulong, bool> _stands = new Dictionary<ulong, bool>();

        /// <summary>Whether the character stands in a frame of a clip that has none of the given tags.</summary>
        public bool HasStanding(ulong except)
        {
            if (_stands.TryGetValue(except, out bool stands)) return stands;
            foreach (ClipRange clip in Database.Clips)
                for (int frame = clip.Start; frame < clip.End && !stands; frame++)
                    stands = (Database.Tags[frame] & except) == 0 && Velocity(frame, clip).Length() < ClipSpeeds.Still;
            if (_stands.Count >= 64) _stands.Clear();
            return _stands[except] = stands;
        }

        internal RootPose At(float frame)
        {
            int a = (int)frame;
            float t = frame - a;
            if (t <= 0f) return Root[a];
            RootPose from = Root[a], to = Root[a + 1];
            return new RootPose(Vector3.Lerp(from.Position, to.Position, t), from.Yaw + MathF.IEEERemainder(to.Yaw - from.Yaw, 2f * MathF.PI) * t);
        }

        /// <summary>Horizontal root velocity of a clip at a frame in character space, in metres per second.</summary>
        public Vector2 Velocity(int frame) => Velocity(frame, Database.Clips[Database.ClipAt(frame)]);

        public Vector2 Velocity(int frame, in ClipRange clip)
        {
            int before = Math.Max(clip.Start, frame - 1), after = Math.Min(clip.End - 1, frame + 1);
            Vector3 moved = Root[frame].ToLocalDirection(Root[after].Position - Root[before].Position) * (clip.FrameRate / (after - before));
            return new Vector2(moved.X, moved.Z);
        }
    }

    /// <summary>Predicted trajectory of a character.</summary>
    public interface ITrajectory
    {
        /// <param name="time">Time offset in seconds, 0 or greater.</param>
        RootPose At(float time);
    }

    [Serializable]
    public struct MatcherSettings
    {
        /// <summary>Time in seconds between two pose searches.</summary>
        public float SearchInterval;
        /// <summary>Cost by which another frame has to be lower than the current one to be selected.</summary>
        public float ContinuingPoseBias;
        /// <summary>Frames of the current clip less than this time in seconds ahead are not selected.</summary>
        public float JumpThreshold;
        /// <summary>Time in seconds during which recently played frames of the current clip are not selected again.</summary>
        public float ReselectHistory;
        /// <summary>Duration of the inertial blend to a new clip in seconds.</summary>
        public float BlendTime;
        /// <summary>Deviation of the trajectory from the last query in metres that triggers a search before the interval has elapsed.</summary>
        public float TrajectoryTolerance;
        /// <summary>Speeds in metres per second, at the size of the source model, from which the second and the third speed of the clips are used. For clips that walk, run
        /// and sprint these are running and sprinting. At 0 the clips that need the least change are used.</summary>
        public float RunsFrom, SprintsFrom;

        public static MatcherSettings Default => new MatcherSettings { SearchInterval = 0.1f, ContinuingPoseBias = 0.3f, JumpThreshold = 0.2f, ReselectHistory = 1f, BlendTime = 0.3f, TrajectoryTolerance = 0.5f };
    }

    /// <summary>
    /// Playback state of one character. It advances the current clip and determines when a pose search is due. The search itself is executed by the caller, which
    /// allows the searches of many characters to be batched.
    /// </summary>
    /// <remarks>A step consists of <see cref="Advance"/> and <see cref="Prepare"/>, followed by a search and <see cref="Apply"/> if <see cref="Prepare"/> returns
    /// true.</remarks>
    public sealed class Matcher
    {
        const int HistoryLength = 64;

        readonly RootPose[] _history = new RootPose[HistoryLength];
        readonly float[] _historyTime = new float[HistoryLength];
        int _historyCount, _historyNext;
        float _clock, _sinceSearch;
        float[] _raw = Array.Empty<float>();
        Vector2 _lastGoal;
        bool _hasGoal, _due = true;
        float _sinceCut = float.PositiveInfinity;
        int _heldUntil = -1;
        /// <summary>Share of the playback rate, which is reduced to 0 when the character halts.</summary>
        float _flow = 1f;
        /// <summary>Duration in seconds in which a clip comes to a halt.</summary>
        const float HaltTime = 0.15f;
        /// <summary>Speed in metres per second below which the character counts as standing.</summary>
        const float Standing = 0.1f;

        public MatcherSettings Settings = MatcherSettings.Default;
        public MotionData Data { get; private set; }
        /// <summary>Offset of the second search within the search interval, from 0 to 1. Different values distribute the searches of characters that start at the
        /// same time over several frames.</summary>
        public float Phase { get; set; }
        /// <summary>Size of the character relative to the source model.</summary>
        public float Scale { get; set; } = 1f;

        /// <summary>Index of the current clip, or -1 before the first search.</summary>
        public int Clip { get; private set; } = -1;
        /// <summary>Current frame in the database, including the fraction.</summary>
        public float Frame { get; private set; }
        /// <summary>Number of transitions so far.</summary>
        public int Cuts { get; private set; }
        /// <summary>Whether the clip may continue against the filter, as long as the filter is still the one from the start of the clip.</summary>
        bool _continues, _hasPlayFilter;
        TagFilter _playFilter;
        /// <summary>Whether a clip selected by the game is playing. No searches are executed meanwhile.</summary>
        public bool IsHeld => _heldUntil >= 0;
        /// <summary>Whether the character stands although no clip of the database does. The current clip slows to a halt, and its pose is held until the character moves.</summary>
        public bool IsHalted { get; private set; }
        /// <summary>Last frame of a clip selected by the game, or -1.</summary>
        public int HeldUntil => _heldUntil;
        public SearchResult LastResult { get; private set; }
        /// <summary>Query of the last search, for debugging.</summary>
        public float[] LastQuery { get; private set; } = Array.Empty<float>();
        public TagFilter LastFilter { get; private set; }
        /// <summary>Number of searches so far.</summary>
        public int Searches { get; private set; }

        public Matcher(MotionData data) => Data = data;

        /// <summary>Speed of the clips the last search asked for, relative to the desired speed. The trajectory is scaled by it, and <see cref="Stride"/> adapts the
        /// steps to the actual speed.</summary>
        public float Pace { get; private set; } = 1f;
        /// <summary>Speed group of the last search, see <see cref="ClipSpeeds"/>, or -1.</summary>
        public int Group { get; private set; } = -1;

        /// <summary>Whether the steps are adapted to the speed of the character. Otherwise the trajectory is not scaled to the speed of the clips.</summary>
        public bool AdaptsSteps { get; set; } = true;
        /// <summary>Velocity of the character in character space. The search compares the poses with the current one as if it moved in this direction. Otherwise a clip
        /// that moves to the side would be followed by others that do, although the character moves straight. Zero if the character moves as its clip does.</summary>
        public Vector2 RootVelocity { get; set; }

        /// <summary>Whether the character turns in place. Only clips that do not move are selected then, if there are any.</summary>
        public bool TurnsInPlace { get; set; }
        /// <summary>Whether the current clip continues without a search as long as the filter allows it and the trajectory does not change.</summary>
        public bool HoldsClip { get; set; }

        /// <summary>Rotation of the current clip in the next <paramref name="dt"/> seconds in radians.</summary>
        public float TurnIn(float dt, float playback)
        {
            if (Clip < 0) return 0f;
            float to = MathF.Min(Frame + dt * playback * ClipRange.FrameRate, ClipRange.End - 1);
            return Real.Turn(Data.At(to).Yaw - Data.At(Frame).Yaw);
        }

        /// <summary>Rotation in radians until the current clip has turned in place and both feet are on the ground, or 0 if it moves away.</summary>
        /// <param name="time">Time in seconds until then.</param>
        public float TurnLeft(out float time)
        {
            const float Almost = 0.95f, Away = 0.5f;
            time = 0f;
            if (Clip < 0 || IsHeld || ClipRange.Loops) return 0f;
            RootPose[] root = Data.Root;
            int end = NearestFrame, last = ClipRange.End - 1;
            if (Vector3.Distance(root[end].Position, root[last].Position) > Away) return 0f;
            float all = 0f, turned = 0f;
            for (int i = end; i < last; i++) all += Real.Turn(root[i + 1].Yaw - root[i].Yaw);
            for (; end < last && (MathF.Abs(turned) < Almost * MathF.Abs(all) || (Data.Contacts[end] & 3) != 3); end++) turned += Real.Turn(root[end + 1].Yaw - root[end].Yaw);
            time = MathF.Max(0f, end - Frame) / ClipRange.FrameRate;
            return turned;
        }

        public ClipRange ClipRange => Data.Database.Clips[Clip];
        /// <summary>The current frame rounded to a frame of the database.</summary>
        public int NearestFrame => Clip < 0 ? -1 : Math.Clamp((int)MathF.Round(Frame), ClipRange.Start, ClipRange.End - 1);

        /// <summary>The two frames to interpolate and the weight of the second.</summary>
        public void Between(out int first, out int second, out float t)
        {
            first = Math.Clamp((int)Frame, ClipRange.Start, ClipRange.End - 1);
            second = Math.Min(first + 1, ClipRange.End - 1);
            t = Frame - first;
        }

        /// <summary>Time in seconds until a foot leaves or reaches the ground in the current clip, or -1 if that does not happen in time.</summary>
        /// <param name="foot">0 for the left foot, 1 for the right.</param>
        /// <param name="playback">Playback rate of the clip.</param>
        /// <param name="stands">Whether the foot is on the ground now.</param>
        /// <param name="frame">Frame of the database in which that changes.</param>
        public float ContactChange(int foot, float within, float playback, out bool stands, out int frame)
        {
            stands = false;
            frame = -1;
            if (Clip < 0) return -1f;
            ClipRange clip = ClipRange;
            int now = NearestFrame, last = IsHeld ? _heldUntil : clip.End - 1, most = (int)(within * playback * clip.FrameRate), mask = 1 << foot;
            stands = (Data.Contacts[now] & mask) != 0;
            for (int ahead = 1, at = now; ahead <= most; ahead++)
            {
                if (++at > last)
                {
                    if (!clip.Loops || IsHeld) return -1f;
                    // The last frame of a loop is its first.
                    at = clip.Start + 1;
                }
                if ((Data.Contacts[at] & mask) != 0 == stands) continue;
                frame = at;
                return MathF.Max(0f, now + ahead - Frame) / (playback * clip.FrameRate);
            }
            return -1f;
        }

        /// <summary>Switches to another database. The pose is blended.</summary>
        public void Use(MotionData data)
        {
            if (data == Data) return;
            CapturePose();
            Data = data;
            Clip = -1;
            _heldUntil = -1;
            _due = true;
            (Pace, Group) = (1f, -1);
        }

        /// <summary>Plays a clip selected by the game up to and including the frame <paramref name="last"/>.</summary>
        /// <param name="first">Frame in the database.</param>
        public void Play(int first, int last)
        {
            int clip = Data.Database.ClipAt(first);
            if (last < first || last >= Data.Database.Clips[clip].End) throw new ArgumentOutOfRangeException(nameof(last));
            Clip = clip;
            Frame = first;
            _heldUntil = last;
            (_continues, _hasPlayFilter) = (false, false);
            Cuts++;
        }

        /// <summary>Ends the clip selected by the game. The next step executes a search.</summary>
        /// <param name="continues">Whether the clip may continue until a better frame is found, even if the filter does not allow it.</param>
        public void Release(bool continues = false)
        {
            _heldUntil = -1;
            _continues = continues && _hasPlayFilter;
            _due = true;
        }

        /// <summary>Continues from a pose that did not originate from the database, for example after a layered clip has controlled the lower body. The next step
        /// searches for a frame that matches it.</summary>
        /// <param name="places">Positions of the schema bones in character space.</param>
        /// <param name="speeds">World velocities of the schema bones expressed in character space, in metres per second.</param>
        /// <param name="speed">Horizontal root velocity in character space.</param>
        public void StartFrom(ReadOnlySpan<Vector3> places, ReadOnlySpan<Vector3> speeds, Vector2 speed)
        {
            Schema schema = Data.Database.Schema;
            foreach (Channel channel in schema.Channels)
            {
                if (IsTrajectory(channel)) continue;
                _pose[Key(schema, channel)] = channel.Kind switch
                {
                    ChannelKind.BonePosition => places[channel.Bone] / Scale,
                    ChannelKind.BoneVelocity => speeds[channel.Bone] / Scale,
                    _ => new Vector3(speed.X, speed.Y, 0f) / Scale,
                };
            }
            _hasPose = true;
            Clip = -1;
            _heldUntil = -1;
            _due = true;
        }

        /// <summary>Discards the trajectory history after a discontinuous movement of the character.</summary>
        public void NotifyTeleport()
        {
            _historyCount = 0;
            _due = true;
        }

        /// <summary>Advances the current clip.</summary>
        /// <param name="playback">Playback rate. 1 is the captured rate.</param>
        /// <param name="events">Receives the events that were passed.</param>
        public void Advance(float dt, float playback, List<int>? events = null)
        {
            _clock += dt;
            _sinceSearch += dt;
            _sinceCut += dt;
            if (Clip < 0) return;
            _flow = IsHalted && !IsHeld ? MathF.Max(0f, _flow - dt / HaltTime) : 1f;
            playback *= _flow;
            ClipRange clip = ClipRange;
            float from = Frame, to = from + dt * playback * clip.FrameRate;
            int last = IsHeld ? _heldUntil : clip.End - 1;
            if (to < last || last == clip.Start)
            {
                Frame = MathF.Min(to, last);
                Collect(from, Frame, events);
                return;
            }
            Collect(from, last, events);
            if (IsHeld)
            {
                Frame = last;
                Release();
            }
            else if (clip.Loops)
            {
                float over = (to - last) % (clip.End - 1 - clip.Start);
                Frame = clip.Start + over;
                Collect(clip.Start - 0.001f, Frame, events);
            }
            else
            {
                Frame = last;
                _due = true;
            }
        }

        void Collect(float after, float upTo, List<int>? events)
        {
            if (events == null) return;
            IReadOnlyList<MotionEvent> all = Data.Events;
            int first = 0, past = all.Count;
            while (first < past)
            {
                int middle = (first + past) / 2;
                if (all[middle].Frame > after) past = middle;
                else first = middle + 1;
            }
            for (int i = first; i < all.Count && all[i].Frame <= upTo; i++) events.Add(all[i].Id);
        }

        /// <summary>Records the root pose and returns whether a search is due.</summary>
        /// <param name="row">Receives the query, <see cref="Schema.Stride"/> values.</param>
        /// <param name="condition">Condition on the tags of the selectable frames.</param>
        public bool Prepare(RootPose body, ITrajectory ahead, in TagFilter condition, Span<float> row, out SearchRequest request)
        {
            Remember(body);
            request = default;
            TagFilter filter = condition;
            if (IsHeld)
            {
                if (!_hasPlayFilter) (_playFilter, _hasPlayFilter) = (filter, true);
                return false;
            }
            Schema schema = Data.Database.Schema;

            Vector2 goal = Goal(ahead);
            bool surprised = _hasGoal && _sinceCut >= Settled && Vector2.Distance(goal, _lastGoal) > Settings.TrajectoryTolerance;
            int current = NearestFrame;
            if (_continues && (filter.All != _playFilter.All || filter.Any != _playFilter.Any || filter.None != _playFilter.None)) _continues = false;
            filter = Fit(ahead, condition);
            bool allowed = current >= 0 && (_continues || filter.Allows(Data.Database.Tags[current]));
            bool halted = IsHalted;
            IsHalted = allowed && RootVelocity.Length() < Standing && goal.Length() <= Standing * schema.Furthest && !Data.HasStanding(condition.None);
            if (IsHalted) return false;
            _due |= halted;
            if (!_due && !surprised && allowed && (HoldsClip || _sinceSearch < Settings.SearchInterval)) return false;
            if (TurnsInPlace && Data.HasStanding(filter.None | ClipSpeeds.GroupTags)) filter.None |= ClipSpeeds.GroupTags;
            _due = false;
            _sinceSearch = Clip < 0 && !_hasPose ? Phase * Settings.SearchInterval : 0f;
            _lastGoal = goal;
            _hasGoal = true;

            if (_raw.Length != schema.Size) _raw = new float[schema.Size];
            if (current >= 0) ReadPose(current);
            else if (!_hasPose) for (int i = 0; i < _raw.Length; i++) _raw[i] = Data.Database.Mean[i];
            else TakeOverPose(schema);
            for (int c = 0; c < schema.Channels.Count; c++)
            {
                Channel channel = schema.Channels[c];
                int at = schema.Offset(c);
                if (channel.Kind == ChannelKind.TrajectoryPosition)
                {
                    Vector3 local = body.ToLocalPoint(Along(ahead, body, channel.Time).Position) * (Pace / Scale);
                    _raw[at] = local.X;
                    _raw[at + 1] = local.Z;
                }
                else if (channel.Kind == ChannelKind.TrajectoryFacing)
                {
                    Vector2 facing = body.To(Along(ahead, body, channel.Time)).Forward;
                    _raw[at] = facing.X;
                    _raw[at + 1] = facing.Y;
                }
            }
            Data.Database.Normalize(_raw, row);
            if (LastQuery.Length != schema.Stride) LastQuery = new float[schema.Stride];
            row.Slice(0, schema.Stride).CopyTo(LastQuery);
            LastFilter = filter;
            Searches++;

            // The clip ends before the next regular search.
            bool ending = current >= 0 && !ClipRange.Loops && ClipRange.End - 1 - current <= Settings.SearchInterval * ClipRange.FrameRate;
            bool goesOn = allowed && !ending;
            ClipRange shown = current >= 0 ? ClipRange : default;
            request = new SearchRequest
            {
                Filter = filter,
                Current = goesOn ? current : -1,
                ContinuingPoseBias = Settings.ContinuingPoseBias,
                // If the clip has to be left, recently played frames are allowed again.
                SkipFrom = goesOn ? Math.Max(shown.Start, current - (int)(Settings.ReselectHistory * shown.FrameRate)) : 0,
                SkipPast = goesOn ? Math.Min(shown.End, current + 1 + (int)(Settings.JumpThreshold * shown.FrameRate)) : 0,
            };
            return true;
        }

        /// <summary>Applies the result of a search.</summary>
        public void Apply(in SearchResult result)
        {
            LastResult = result;
            if (result.Frame < 0 || Clip >= 0 && result.Frame == NearestFrame) return;
            Frame = result.Frame;
            Clip = Data.Database.ClipAt(result.Frame);
            _continues = false;
            Cuts++;
            _sinceCut = 0f;
        }

        /// <summary>Time in seconds after a transition during which a deviation of the trajectory does not trigger another search.</summary>
        const float Settled = 0.1f;
        /// <summary>Duration in seconds of the end of the trajectory from which the desired speed is measured.</summary>
        const float End = 0.3f;

        /// <summary>Selects the speed of the clips that is closest to the desired one and returns the filter for them.</summary>
        TagFilter Fit(ITrajectory ahead, in TagFilter filter)
        {
            float last = Data.Database.Schema.Furthest;
            if (last < End) return filter;
            RootPose to = ahead.At(last), from = ahead.At(last - End);
            Vector3 moved = to.ToLocalDirection(to.Position - from.Position) / (End * Scale);
            var velocity = new Vector2(moved.X, moved.Z);
            float speed = velocity.Length();
            // While the character stops, the way so far is still seen at the scale of the clip that is playing.
            if (speed < ClipSpeeds.Still) return filter;
            Group = Data.Speeds.Nearest(velocity, filter, Group, Settings.RunsFrom, Settings.SprintsFrom, out float its);
            Pace = Group < 0 || !AdaptsSteps ? 1f : its / speed;
            return Group < 0 ? filter : ClipSpeeds.Only(filter, Group);
        }

        Vector2 Goal(ITrajectory ahead)
        {
            Vector3 at = ahead.At(Data.Database.Schema.Furthest).Position;
            // With a constant velocity the end point of the trajectory moves with the character. The deviation is therefore measured relative to the start point.
            Vector3 from = ahead.At(0f).Position;
            return new Vector2(at.X - from.X, at.Z - from.Z);
        }

        RootPose Along(ITrajectory ahead, RootPose body, float time) => time >= 0f ? ahead.At(time) : Before(body, -time);

        void Remember(RootPose body)
        {
            _history[_historyNext] = body;
            _historyTime[_historyNext] = _clock;
            _historyNext = (_historyNext + 1) % HistoryLength;
            _historyCount = Math.Min(_historyCount + 1, HistoryLength);
        }

        /// <summary>Recorded root pose at a time in the past. Before the first record, the character is assumed to have been stationary.</summary>
        RootPose Before(RootPose body, float ago)
        {
            RootPose later = body;
            float laterTime = _clock;
            for (int i = 1; i <= _historyCount; i++)
            {
                int at = (_historyNext - i + HistoryLength) % HistoryLength;
                float time = _historyTime[at];
                if (_clock - time >= ago)
                {
                    float t = laterTime - time > 1e-6f ? (laterTime - (_clock - ago)) / (laterTime - time) : 0f;
                    RootPose earlier = _history[at];
                    return new RootPose(Vector3.Lerp(later.Position, earlier.Position, t),
                        later.Yaw + MathF.IEEERemainder(earlier.Yaw - later.Yaw, 2f * MathF.PI) * t);
                }
                later = _history[at];
                laterTime = time;
            }
            return later;
        }

        // The current pose in denormalized form, stored per bone and channel so that it can be used with another schema.
        readonly Dictionary<(ChannelKind, string), Vector3> _pose = new Dictionary<(ChannelKind, string), Vector3>();
        bool _hasPose;

        void CapturePose()
        {
            int frame = NearestFrame;
            if (frame < 0) return;
            Schema schema = Data.Database.Schema;
            if (_raw.Length != schema.Size) _raw = new float[schema.Size];
            ReadPose(frame);
            for (int c = 0; c < schema.Channels.Count; c++)
            {
                Channel channel = schema.Channels[c];
                if (IsTrajectory(channel)) continue;
                int at = schema.Offset(c);
                _pose[Key(schema, channel)] = new Vector3(_raw[at], _raw[at + 1], channel.Size > 2 ? _raw[at + 2] : 0f);
            }
            _hasPose = true;
        }

        /// <summary>Denormalized features of a frame. The trajectory part is overwritten afterwards.</summary>
        void ReadPose(int frame)
        {
            Database db = Data.Database;
            int row = frame * db.Schema.Stride;
            for (int i = 0; i < _raw.Length; i++) _raw[i] = db.Scale[i] > 0f ? db.Rows[row + i] / db.Scale[i] + db.Mean[i] : db.Mean[i];
            const float Moving = 0.3f;
            Vector2 clip = Data.Velocity(frame, ClipRange);
            float both = clip.Length() * RootVelocity.Length();
            if (clip.Length() < Moving || RootVelocity.Length() < Moving) return;
            float s = (RootVelocity.X * clip.Y - RootVelocity.Y * clip.X) / both, c = Vector2.Dot(RootVelocity, clip) / both;
            for (int i = 0; i < db.Schema.Channels.Count; i++)
            {
                Channel channel = db.Schema.Channels[i];
                if (channel.Kind != ChannelKind.BoneVelocity && channel.Kind != ChannelKind.RootVelocity) continue;
                int right = db.Schema.Offset(i), ahead = right + channel.Size - 1;
                (_raw[right], _raw[ahead]) = (_raw[right] * c + _raw[ahead] * s, _raw[ahead] * c - _raw[right] * s);
            }
        }

        void TakeOverPose(Schema schema)
        {
            for (int c = 0; c < schema.Channels.Count; c++)
            {
                Channel channel = schema.Channels[c];
                if (IsTrajectory(channel)) continue;
                int at = schema.Offset(c);
                bool known = _pose.TryGetValue(Key(schema, channel), out Vector3 value);
                _raw[at] = known ? value.X : Data.Database.Mean[at];
                _raw[at + 1] = known ? value.Y : Data.Database.Mean[at + 1];
                if (channel.Size > 2) _raw[at + 2] = known ? value.Z : Data.Database.Mean[at + 2];
            }
        }

        static bool IsTrajectory(Channel channel) => channel.Kind == ChannelKind.TrajectoryPosition || channel.Kind == ChannelKind.TrajectoryFacing;
        static (ChannelKind, string) Key(Schema schema, Channel channel) => (channel.Kind, channel.Bone >= 0 ? schema.Bones[channel.Bone] : "");
    }
}
