#nullable enable
using System;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Default input that extrapolates the trajectory from the movement of the transform. An <see cref="IMotionInput"/> that uses the player input provides
    /// stops and changes of direction earlier.</summary>
    sealed class TransformInput : IMotionInput
    {
        readonly Transform _body;
        MovementTrend _trend;

        public TransformInput(Transform body, MotionDatabase database, string excludedTags)
        {
            _body = body;
            string[] tags = Array.ConvertAll(excludedTags.Split(','), tag => tag.Trim());
            Filter = new TagFilter { None = database.Tags(Array.FindAll(tags, tag => tag.Length > 0)) };
        }

        public TagFilter Filter { get; }

        public void Look(float dt) => _trend.Look(_body.ToRootPose(), dt);

        public RootPose At(float time) => _trend.At(_body.ToRootPose(), time);
    }
}
