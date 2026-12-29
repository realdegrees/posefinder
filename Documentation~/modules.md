[Posefinder](../README.md)

# Modules
A component derived from `MotionModule` extends a character. **Motion Pose Layer** and **Motion Airborne** are modules; both are optional.

| Member | Purpose |
|---|---|
| `BeforeSearch`, `AfterSearch` | Read and change the state of the character in each step |
| `TorsoOffset` | Additional yaw, pitch and roll of the torso. The head keeps its direction and stabilized hands their path |
| `OnAttach` | Insert animation jobs before or after foot locking |
| `OnTeleported`, `OnResumed` | Reset state after a discontinuity |
| `OnDrawDebug` | Draw lines and values in the debug view |

```csharp
public sealed class TorsoTurn : MotionModule
{
    public float yaw = 20f;

    protected override void BeforeSearch(float deltaTime) => TorsoOffset = new TorsoOffset(yaw);
}
```

The current state is available without a module: `MotionCharacter.Matcher` provides the clip, the frame, its tags and the search result, `RenderedRoot` the position of the rendered
character, and `EventTriggered` the events of the clips.
