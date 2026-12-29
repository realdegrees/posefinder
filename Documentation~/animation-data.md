[Posefinder](../README.md)

# Animation data
## Game Animation Sample
Epic's **Game Animation Sample** contains several hundred clips recorded for motion matching and is the recommended starting point.
**Tools > Posefinder > Import Game Animation Sample Clips** exports them from a local copy of the sample, imports them and creates a configured Motion Source.
Requirements and steps are listed in the [import guide](../Tools~/Game%20Animation%20Sample/README.md). The clips are not included in this package.

## Custom clips
1. Create a source with **Assets > Create > Posefinder > Motion Source**.
2. Assign the Humanoid **model** the clips were authored on and the folders that contain them.
3. Press **Bake**. The Motion Database is created next to the source.

The search can only select recorded motion. Provide starts, stops, turns and loops in all directions for every speed the game uses. The inspector of the database shows which
speeds and directions are covered.

- **Tag rules** assign tags by terms in the asset path, for example `crouch` to all clips in `/Crouch/`. At runtime the search is filtered by these tags.
- **Incremental bake:** only new and modified clips are sampled. Clips whose source file is missing are kept until they are removed, so the source files do not have to remain in the project.
  A different model or sample rate requires a complete bake with all source files.
- **Generic clips** are supported if their bones have the same names as those of the model.
- **Size:** a database with 780 clips and 88,611 poses at 30 frames per second takes 35 MB and is shared by all characters.

<details>
<summary><b>Clip annotations</b></summary>
<br>

**Window > Posefinder > Clip Annotations** edits data that cannot be derived from the file name or the motion:
- tags for a time range of a clip,
- ranges the search does not select, for example the wind-up of a jump,
- foot contacts, if the detected ones are incorrect,
- events, reported by `MotionCharacter.EventTriggered`.

Annotations are saved next to the clip as `<clip>.motion.json`.
</details>
