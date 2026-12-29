[Posefinder](../README.md)

# Traversal and jumps
## Traversal
Create an asset with **Assets > Create > Posefinder > Motion Traversal** and assign the database. It contains a list of moves with the obstacle sizes they support. For the clips
of the Game Animation Sample the list is created by a button. **Measure Clips** detects the position of the obstacle, the contact times and the hands that touch it.

```csharp
var obstacle = new Obstacle(front: edge.ToNumerics(), yaw, height, depth);
bool started = traversal.Begin(character, obstacle, approachSpeed, exitSpeed, free: Hands.Right);
```

- `Begin` selects the move by height, depth, approach speed and free hands, and warps its path to the obstacle. The warp is limited to the phases in which neither feet nor hands
  have contact.
- `free` is optional. If a hand carries an object, only moves that do not need it are selected and the pose layer keeps controlling that arm. If no move is suitable, `Begin` returns
  false.
- With `PathTiming.Clip` the clip moves the transform at its captured speed. With `PathTiming.Simulation` the game moves the transform and the clip is synchronized with its position.
- The selection uses integer arithmetic only and has the same result on all machines.

Detecting obstacles in the scene is the responsibility of the game. Individual clips can be warped without the asset by `MotionCharacter.Play` and a `WarpedPath`.

## Jumps and falls
Add a **Motion Airborne** component and assign the tag `airborne` to the jump, fall and landing clips. **Impacts** lists landings that need their own clips, each with a tag and a minimum
vertical speed. By default this is `heavy` from 9 m/s.

```csharp
airborne.IsAirborne = !isGrounded;
airborne.TimeToLanding = Prediction.TimeToLanding(heightAboveGround, verticalVelocity, gravity);
```

The game simulates the vertical movement. The component selects the takeoff clip by velocity, then the landing clip whose first contact coincides with the landing. If the time to
landing is not known, the landing clip starts at ground contact. `MotionAirborne.Filter` restricts the clips by further tags, for example to use other jumps while an object is carried.
