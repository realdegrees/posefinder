[Posefinder](../README.md)

# Pose layering
The **Motion Pose Layer** component plays poses and clips on top of the locomotion. In the clips below, blue marks body parts controlled by the pose search and orange those
controlled by a layered clip.

<div align="center">

<img src="Clips/poses.webp" width="820" alt="Four characters run and crouch in parallel: no pose, a one-handed pose with weight 0.6, with weight 0.9, and a two-handed pose. The arms are colored by the weight of the pose">

</div>

## Pose masks
A **Pose Mask** defines the weight of a clip on each bone, from 0 (locomotion) to 1 (clip). Create one with **Assets > Create > Posefinder > Pose Mask**. The inspector shows a weight per
body part, which can be expanded into the individual bones.

- The bones are those of the Humanoid skeleton, so a mask applies to every character.
- Other transforms, such as attachment points, are listed by name.
- The spine bones share one weight, because the torso is rotated as a whole. The weight of a foot reduces its foot locking.
- **Import Avatar Mask** takes the active parts and transforms of an Avatar Mask.
- The package contains the masks *Arms*, *Arms and Torso*, *Upper Body*, *Left Arm*, *Right Arm* and *Full Body*. They are regular assets and can be copied and edited.

Weights can be changed at runtime, for example `mask[HumanBodyBones.RightHand] = 0.5f`. Changed weights apply from the next step on. Assigning a different mask starts a blended transition.

## Base pose
The base pose is active as long as no other clip plays, for example the pose for carrying an object. It can be set at any time:

```csharp
var layer = GetComponent<MotionPoseLayer>();

layer.SetBasePose(new LayerPose(carryPose, carryMask));
```

Alternatively, the component selects the pose from a list. The list can be edited in the inspector or set by script and has any number of entries, each with a clip, a mask, a minimum speed and
tags. The last entry whose conditions are met is used:

```csharp
layer.SetBasePoses(new[]
{
    new BasePose(carryPose, standingMask),
    new BasePose(carryPose, movingMask, minSpeed: 0.6f),
    new BasePose(crouchedPose, carryMask, tags: "crouch"),
});
```

The tags are compared with the `TagFilter` the character requests from the pose search. Layered clips do not have to be part of the database.

## Actions

<div align="center">

<img src="Clips/action.webp" width="820" alt="A character attacks with a torch. The clip controls the whole body until the character starts to run, then the pose search controls the legs while the clip continues on the upper body">

</div>

```csharp
// Full body for 0.8 s. After that, the pose search controls the legs when the character moves, and the mask applies.
layer.Play(new LayerPose(attackClip, upperBodyMask), fullBodyUntil: 0.8f);

// Keeps the hands on the path of the clip while the torso follows the locomotion.
layer.StabilizeHands(from: 0.5f, until: 0.8f);

// Returns to the base pose.
layer.Stop();
```

`LocomotionBlend` defines how much of the locomotion is added to an action while the character moves. The defaults are set in the inspector and can be replaced for each call of `Play`.

| Weight | Description | Default |
|---|---|---|
| Torso Rotation | Yaw and roll of the torso with each step | 0.4 |
| Torso Lean | Lean of the torso | 0.4 |
| Pelvis Height | Share of the pelvis height of the clip. The legs are adapted by inverse kinematics | 0.5 |
| Arm Swing | Arm swing of the locomotion | 0 |
| Stabilization | Accuracy of the hands within the range of `StabilizeHands` | 1 |
| Release | Early return of the upper body to the base pose | 0 |

## Aiming
Set `AimDirection` and pass an `AimAxis` to `Play`, for example `new AimAxis(bow, Vector3.up)`. The torso is rotated until this axis of the bone points in the aim direction. The
pelvis follows within the limits of **Hip Twist**, and the feet step when the limit is reached.

## Limits
- The legs are controlled either by the clip or by the pose search. They are blended during the transition only, since a permanent blend of two gaits causes foot sliding.
- A clip is analyzed on its first use, which takes 1 to 2 ms. `Preload(clips)` performs this while loading.
- Idle clips that do not suit the base pose can be excluded by tags.
