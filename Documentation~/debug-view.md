[Posefinder](../README.md)

# Debug view
Add a **Motion Debug View** component. It is displayed in the Game view and in builds, for any number of characters.

<div align="center">

<img src="Clips/course.webp" width="820" alt="A character runs a closed course: it vaults a low wall, steps onto a block, jumps a gap, climbs a high block, drops to the ground, runs a curve, vaults a rail, slides under a bar, walks sideways and backwards and crouches. Lines show the predicted path, the selected clip and the next best clips">

</div>

By default it shows how the pose search decides. Every layer has its own switch in the inspector.

| Layer | Default | Display |
|---|---|---|
| Predicted Path | On | Trajectory the search is queried with. Points mark the compared times, arrows the headings. In the air it shows the fall to the landing |
| Selected Clip | On | Trajectory of the selected clip at the same times, with its height. A traversal move shows its warped path to the end of the clip |
| Next Best Clips | On | Trajectories of the three other clips with the lowest costs in the last search |
| Transitions | On | Marks on the path where the playback changed to another clip or frame |
| Locked Feet | On | Feet that are locked to the ground |
| Modules | On | Output of the modules |
| Status | On | Current clip, its tags and its cost in one line |
| Legend | On | Names of the colors |
| Pose Features | Off | Compared bone positions and velocities |
| Velocity | Off | Current and desired velocity. The arrow length is proportional to the speed |
| Path History | Off | Path of the last 1.5 s |
| Root Offset | Off | Distance between the simulated and the rendered root |
| Layer Weights | Off | Body colored by the weight of the layered clips |
| Panel | Off | Playback, layer weights, closest candidates and cost per channel |

**Trajectory Time** defines how far the lines look ahead, 0.6 s by default. The search still compares all times of the schema. A disabled component has no cost. The next best clips
require an additional search on the main thread for every character that shows them, about 1.5 ms with 88,000 poses, ten times per second.

| Observation | Meaning |
|---|---|
| The two main lines match | The database contains a clip for this movement |
| The selected clip leaves the predicted path | No clip fits this speed or direction, or the filter excludes it |
| The next best clips lie close together | Several clips fit equally well |
| Transitions follow each other closely | The search alternates between similar clips. **Continuing Pose Bias** reduces this |
| Feet slide | Incorrect contacts, or a large difference between the speed of the clip and the character |
