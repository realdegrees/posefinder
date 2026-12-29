# Importing the Game Animation Sample
Epic's Game Animation Sample contains clips for walking, running, sprinting and crouching in all directions, including starts, stops and turns, as well as slides, jumps, vaults and
climbs. This tool exports the clips from a local copy of the sample and imports them into Unity.

The clips are provided by Epic Games under the [Fab Standard License](https://www.fab.com/eula). It covers private and commercial projects and is not limited to Unreal Engine, but it does
not permit redistributing the clips on their own. This repository therefore contains neither the clips nor a database baked from them.

## Requirements
- Game Animation Sample, downloaded with the Epic Games Launcher
- Unreal Engine in the version of the sample. It is only used for the export and is started without a user interface
- About 25 GB of free disk space in addition to Unreal Engine
- About 10 GB of free memory during the export

## Steps
1. In the Epic Games Launcher, open **Fab** and add the
   [Game Animation Sample](https://www.fab.com/listings/880e319a-a59e-4ed2-b268-b32dac7fa016) to your library. It is available free of charge.
2. In the Fab library, select **Create Project** and wait for the download. If several versions are offered, select the one that matches your installation of Unreal Engine.
3. In Unity, select **Tools > Posefinder > Import Game Animation Sample Clips** and choose the project folder of the sample. The matching installation of Unreal Engine is detected
   automatically. If none is found, the window shows the required version.
4. Press **Export and Import**. The first start of Unreal Engine takes several minutes. The export can be cancelled and continued later.
5. Press **Bake Motion Database**. This creates a Humanoid model on the skeleton of the sample, a Motion Source with tag rules, and the database.

Assign the database to the **Motion Character** component of any Humanoid character.

## Notes
- The clips are authored on Epic's UEFN mannequin and are retargeted by Unity's Humanoid system.
- Foot contacts, footstep events and the ranges the search must not select are exported from the sample to a `.motion.json` file next to each clip.
- The forward speed of the clips is 5 m/s for running and 2 m/s for walking. Small differences to the speeds of the game are compensated by stride warping.
- The clips can be removed from the project after the bake. Clips can be added to or removed from the database without them. A different sample rate or model requires all source files.
