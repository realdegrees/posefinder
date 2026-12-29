[Posefinder](../README.md)

# Character setup
Add a **Motion Character** component next to the Animator and assign the database. An Animator Controller is not required and has no effect.

Without further code, the trajectory is extrapolated from the movement of the transform. For accurate starts, stops and turns, implement `IMotionInput` and predict the movement
from the player input:

```csharp
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

public sealed class PlayerInput : MonoBehaviour, IMotionInput
{
    // Condition on the selectable frames. Tags are obtained with MotionDatabase.Tags("crouch").
    public TagFilter Filter => _isCrouching
        ? new TagFilter { All = _crouchTag }
        : new TagFilter { None = _crouchTag };

    // Predicted position and yaw, time seconds from now.
    public RootPose At(float time)
    {
        Vector2 offset = Prediction.Constant(_velocity, _targetVelocity, _acceleration, time);
        return new RootPose(transform.position.ToNumerics() + new Vector3(offset.X, 0f, offset.Y), YawAt(time));
    }
}
```

The prediction has to match the movement the game performs afterwards. `Prediction` contains functions for constant acceleration, smoothed velocities, movement along a curve
and free fall. Games with a custom movement simulation can evaluate that simulation instead.

- **Manual updates:** add the characters to a `MotionGroup`, disable **Automatic** and call `Step(deltaTime)` after the simulation.
- **Teleports:** call `MotionCharacter.NotifyTeleport()`.

## Movement modes
| Mode | Root of the character |
|---|---|
| Simulation | Moved by the game. The rendered root follows within the limits of the root offset |
| Root Motion | Moved by the clips |
| Blended | Moved by the clips and pulled toward the position given by the game |

In **Simulation** mode the transform always has the simulated position. The rendered character may lag behind a sudden change of velocity and catches up, which conveys weight
without delaying the input. The limits can be changed at runtime with `MotionCharacter.RootOffset`.

## Movement states
The package defines no movement states. A state is a tag of the clips, and the input requests it with its `TagFilter`. The same mechanism covers crouching, crawling, hovering or
carrying a heavy object:

```csharp
public TagFilter Filter => new TagFilter { All = database.Tags(_state) };   // "stand", "crouch", "prone" or "hover"
```

Corrections that assume a character on its feet can be disabled for a state under **Movement States** of the Motion Character, or by script:

| State | Stride Warping | Foot Locking | Hip Twist |
|---|---|---|---|
| `crouch` | on | on | on |
| `prone`: crawling on the ground | off | off | off |
| `hover`: floating above the ground | off | off | on |

```csharp
character.SetStates(new[]
{
    new MotionState("prone", MotionFeature.StrideWarping | MotionFeature.FootLocking | MotionFeature.HipTwist),
    new MotionState("hover", MotionFeature.StrideWarping | MotionFeature.FootLocking),
});
```

States without an entry use all corrections. Base poses are selected by the same tags. `MotionCharacter.DisabledFeatures` disables corrections independently of the tags, and
all limits, such as the root offset, can be changed at runtime.

## Settings
| Setting | Description | Default |
|---|---|---|
| Root Offset: Half-Life | Time in which half of the offset is reduced | 0.14 s |
| Root Offset: Max Translation | Maximum horizontal offset. 0 disables it | 0.45 m |
| Root Offset: Max Rotation | Maximum difference in yaw | 60° |
| Search Interval | Time between two searches | 0.1 s |
| Continuing Pose Bias | Cost by which another frame has to be lower than the current one | 1 |
| Reselect History | Time in which recently played frames of the current clip are not selected | 1 s |
| Blend Time | Duration of the inertial blend | 0.3 s |
| Trajectory Tolerance | Change of the desired trajectory that triggers a search early | 0.5 m |
| Stride Warping | Adapts step length, step direction and playback rate to the velocity | on |
| Foot Locking | Locks the feet to the ground during contacts | on |
| Cull When Invisible | Does not animate characters that no camera sees. Disable it if bones are used for hit detection | on |

`MotionCharacter.PoseInterval` reduces the update rate of the animation for distant characters.
