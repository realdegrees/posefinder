[Posefinder](../README.md)

# Performance, limits and architecture
## Performance
Measured in the Unity 6000.4 editor on an AMD Ryzen 9 5900X. 100 characters run, turn and stop continuously, all with a layered base pose and half of them with
an aiming or full-arm clip on top. The database contains 751 clips and 86,138 poses.

| Part | Time per frame |
|---|---|
| Update, pose search and preparation of the jobs, main thread | 1.2 ms |
| Evaluation of all poses, Animator update | 3.2 ms |

A frame contains 17 searches on average. The search takes 0.1 ms of the time listed. Characters that are not visible are not animated, and all characters share one database.

## Limits
- Foot locking keeps the feet at their position. It does not adapt them to slopes or stairs; a foot placement solution can be added as a module.
- The search compares horizontal trajectories. Clips for slopes or stairs have to be selected by tags. Jumps are selected by velocity and time to landing, traversal moves by the size of
  the obstacle.
- Obstacle detection, ground detection and networking are the responsibility of the game.
- A database supports up to 63 tags.

## Architecture
1. `MotionBaker` samples the clips and stores poses, root motion and contacts. `DatabaseBuilder` calculates one feature vector per frame from the channels of the `Schema`: bone positions,
   bone velocities, trajectory positions, trajectory headings and the root velocity. Each channel is normalized by its standard deviation.
2. `Search` returns the frame with the lowest weighted squared distance. Bounding boxes over 16 and 64 frames exclude most frames without changing the result.
3. `MotionPoseJob` evaluates the selected pose and the inertial blend. The jobs of the modules follow. `MotionFeetJob` applies foot locking, and modules
   that need the final pose run last.

| Folder | Content |
|---|---|
| `Runtime/Core` | Search, schema, prediction, planning. C# without engine types |
| `Runtime/Unity` | Components, animation jobs, assets, debug view |
| `Editor` | Bake, inspectors, clip annotations |
| `Samples~` | Walking Man |
| `Tools~` | Export of the Game Animation Sample, scripts that generate the sample character |
| `Dotnet~` | Unit tests of the core without Unity: `dotnet test Dotnet~/Tests` |
