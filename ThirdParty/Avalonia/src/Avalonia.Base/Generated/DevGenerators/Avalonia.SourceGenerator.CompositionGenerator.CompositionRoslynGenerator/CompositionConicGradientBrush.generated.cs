
#nullable enable
#pragma warning disable CS0108, CS0114

using System;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using Avalonia.Rendering.Composition.Server;
using Avalonia.Rendering.Composition.Transport;
using Avalonia.Rendering.Composition.Animations;

namespace Avalonia.Rendering.Composition
{
    public unsafe partial class CompositionConicGradientBrush : CompositionGradientBrush
    {
        CompositionConicGradientBrushChangedFields _changedFieldsOfCompositionConicGradientBrush;
        internal new ServerCompositionConicGradientBrush Server { get; }

        internal CompositionConicGradientBrush(Compositor compositor, ServerCompositionConicGradientBrush server) : base(compositor, server)
        {
            Server = (ServerCompositionConicGradientBrush)server;
            InitializeDefaults();
        }

        double _angle;
        public double Angle
        {
            get
            {
                return _angle;
            }

            set
            {
                var changed = false;
                if (_angle != value)
                {
                    ValidateAngleChange(_angle, value);
                    OnAngleChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _angle = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionConicGradientBrush |= CompositionConicGradientBrushChangedFields.Angle;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionConicGradientBrush.s_IdOfAngleProperty);
                        _changedFieldsOfCompositionConicGradientBrush &= ~CompositionConicGradientBrushChangedFields.AngleAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Angle", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionConicGradientBrush |= CompositionConicGradientBrushChangedFields.AngleAnimated;
                                PendingAnimations[ServerCompositionConicGradientBrush.s_IdOfAngleProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "Angle", value);
                        }
                    }
                }

                _angle = value;
                if (changed)
                    OnAngleChanged();
            }
        }

        partial void ValidateAngleChange(double oldValue, double newValue);
        partial void OnAngleChanged();
        partial void OnAngleChanging();
        Avalonia.RelativePoint _center;
        public Avalonia.RelativePoint Center
        {
            get
            {
                return _center;
            }

            set
            {
                var changed = false;
                if (_center != value)
                {
                    ValidateCenterChange(_center, value);
                    OnCenterChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _center = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionConicGradientBrush |= CompositionConicGradientBrushChangedFields.Center;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionConicGradientBrush.s_IdOfCenterProperty);
                        _changedFieldsOfCompositionConicGradientBrush &= ~CompositionConicGradientBrushChangedFields.CenterAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Center", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionConicGradientBrush |= CompositionConicGradientBrushChangedFields.CenterAnimated;
                                PendingAnimations[ServerCompositionConicGradientBrush.s_IdOfCenterProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "Center", value);
                        }
                    }
                }

                _center = value;
                if (changed)
                    OnCenterChanged();
            }
        }

        partial void ValidateCenterChange(Avalonia.RelativePoint oldValue, Avalonia.RelativePoint newValue);
        partial void OnCenterChanged();
        partial void OnCenterChanging();
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionConicGradientBrush);
            if ((_changedFieldsOfCompositionConicGradientBrush & CompositionConicGradientBrushChangedFields.AngleAnimated) == CompositionConicGradientBrushChangedFields.AngleAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionConicGradientBrush.s_IdOfAngleProperty));
            else if ((_changedFieldsOfCompositionConicGradientBrush & CompositionConicGradientBrushChangedFields.Angle) == CompositionConicGradientBrushChangedFields.Angle)
                writer.Write(_angle);
            if ((_changedFieldsOfCompositionConicGradientBrush & CompositionConicGradientBrushChangedFields.CenterAnimated) == CompositionConicGradientBrushChangedFields.CenterAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionConicGradientBrush.s_IdOfCenterProperty));
            else if ((_changedFieldsOfCompositionConicGradientBrush & CompositionConicGradientBrushChangedFields.Center) == CompositionConicGradientBrushChangedFields.Center)
                writer.Write(_center);
            {
                _changedFieldsOfCompositionConicGradientBrush = default;
            }
        }

        internal override void StartAnimation(string propertyName, CompositionAnimation animation, Avalonia.Rendering.Composition.Expressions.ExpressionVariant? finalValue)
        {
            if (propertyName == "Angle")
            {
                var current = _angle;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionConicGradientBrush.s_IdOfAngleProperty] = server;
                _changedFieldsOfCompositionConicGradientBrush |= CompositionConicGradientBrushChangedFields.AngleAnimated;
                RegisterForSerialization();
                return;
            }

            if (propertyName == "Center")
            {
                var current = _center;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionConicGradientBrush.s_IdOfCenterProperty] = server;
                _changedFieldsOfCompositionConicGradientBrush |= CompositionConicGradientBrushChangedFields.CenterAnimated;
                RegisterForSerialization();
                return;
            }

            base.StartAnimation(propertyName, animation, finalValue);
        }
    }
}