<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Documentation~/Images/banner-dark.png">
  <img src="Documentation~/Images/banner-light.png" width="100%" alt="Posefinder: motion matching for Unity. Six silhouettes of a character go from standing to a sprint">
</picture>

**[Documentation](https://realdegrees.github.io/posefinder/)** &nbsp;·&nbsp; [Get started](#get-started) &nbsp;·&nbsp; [Your own character](https://realdegrees.github.io/posefinder/docs/getting-started/your-character/) &nbsp;·&nbsp; [Troubleshooting](https://realdegrees.github.io/posefinder/docs/troubleshooting/)

Posefinder is multiplayer-ready motion matching: it turns a folder of animation clips into a character that moves. While the game runs, it keeps finding the recorded moment that best fits where the player is going. There is no state machine and no blend tree to build.

<a href="https://realdegrees.github.io/posefinder/docs/troubleshooting/debug-view/"><img src="Documentation~/Clips/course.webp" width="100%" alt="A character runs a course: it vaults a wall, jumps a gap, climbs a high block, slides under a bar, walks and crouches. Lines show the predicted path and the selected clip"></a>

## Built-in modules

Everything here is a module that you add to a character when you need it. If one is missing, [write your own](https://realdegrees.github.io/posefinder/docs/modules/your-own-module/).

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/jumps-and-falls/"><img src="Documentation~/Clips/jumps.webp" width="100%" alt="A character jumps on the spot, jumps while running and steps off a high edge"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/jumps-and-falls/">Jumps and falls</a></b>
      <br>Landings that touch the ground in time, from any height.
    </td>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/vaults-and-climbs/"><img src="Documentation~/Clips/traversal.webp" width="100%" alt="A character vaults three walls and climbs onto a block"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/vaults-and-climbs/">Vaults and climbs</a></b>
      <br>Moves that fit the obstacle, with no markers to place.
    </td>
  </tr>
  <tr></tr>
  <tr>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/pose-layer/actions/"><img src="Documentation~/Clips/actions.webp" width="100%" alt="A character swings a torch and starts to run, with the body colored by what moves it"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/pose-layer/actions/">Actions on the move</a></b>
      <br>Swing, wave or carry while the legs keep running.
    </td>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/foot-ik/"><img src="Documentation~/Clips/foot-ik.webp" width="100%" alt="Two characters walk down stairs and over uneven ground. With the module, the feet stand on the ground"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/foot-ik/">Foot IK</a></b>
      <br>Feet that stand on slopes, stairs and uneven ground.
    </td>
  </tr>
  <tr></tr>
  <tr>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/flinch/"><img src="Documentation~/Clips/flinch.webp" width="100%" alt="Balls hit two characters. One does not react, the other gives way at each hit"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/flinch/">Hit flinch</a></b>
      <br>The body gives way where it is hit, without any clips.
    </td>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/hands/#reach-for-something-with-a-free-hand"><img src="Documentation~/Clips/reach.webp" width="100%" alt="A character reaches for the handle of a glass door, pushes it open and walks through"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/hands/#reach-for-something-with-a-free-hand">Hand targets</a></b>
      <br>Set a target, and the hand reaches for it and holds on.
    </td>
  </tr>
  <tr></tr>
  <tr>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/hands/#hold-an-object-with-both-hands"><img src="Documentation~/Clips/carry.webp" width="100%" alt="A character carries a box with both hands while it walks and turns"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/hands/#hold-an-object-with-both-hands">Carrying things</a></b>
      <br>Both hands stay on the object through starts and turns.
    </td>
    <td width="50%" valign="top">
      <a href="https://realdegrees.github.io/posefinder/docs/modules/pose-layer/aiming/"><img src="Documentation~/Clips/aiming.webp" width="100%" alt="A character aims a bow while crouched, switches to a rifle, aims it and jumps"></a>
      <br><b><a href="https://realdegrees.github.io/posefinder/docs/modules/pose-layer/aiming/">Aiming</a></b>
      <br>Point at a target while moving in any direction.
    </td>
  </tr>
</table>

## Get started

You need Unity 6 with the Built-in or Universal Render Pipeline, and a Humanoid character.

**1. Install the package.** In the Package Manager, select **+ > Install package from git URL**:

```
https://github.com/realdegrees/posefinder.git#v0.3.0
```

**2. Bring in animation clips.** Posefinder comes without any. Use your own, or [import Epic's free Game Animation Sample](https://realdegrees.github.io/posefinder/docs/animation-data/game-animation-sample/) with the included tool. The films on this page show its clips.

**3. Press Play.** [Try the sample scene](https://realdegrees.github.io/posefinder/docs/getting-started/sample/), or follow the guide for your game:
[Third person](https://realdegrees.github.io/posefinder/docs/guides/third-person/) &nbsp;·&nbsp; [Shooter](https://realdegrees.github.io/posefinder/docs/guides/shooter/) &nbsp;·&nbsp; [Multiplayer](https://realdegrees.github.io/posefinder/docs/guides/multiplayer/) &nbsp;·&nbsp; [Crowds](https://realdegrees.github.io/posefinder/docs/guides/crowds/)

## License

[MIT](LICENSE.md). Clips from the Game Animation Sample are subject to the [Fab Standard License](https://www.fab.com/eula).

<sub>Built on the ideas of [Motion Matching](https://www.gdcvault.com/play/1022985/Motion-Matching-and-The-Road) (Clavet), [Learned Motion Matching](https://doi.org/10.1145/3386569.3392440) (Holden et al.) and [Dead Blending](https://www.theorangeduck.com/page/dead-blending) (Holden). The sample character is made from the CC0 [Human Base Meshes](https://www.blender.org/download/demo-files/#assets) of the Blender Foundation by Dan Ulrich.</sub>
