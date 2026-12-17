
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
    public unsafe partial class CompositionRadialGradientBrush : CompositionGradientBrush
    {
        CompositionRadialGradientBrushChangedFields _changedFieldsOfCompositionRadialGradientBrush;
        internal new ServerCompositionRadialGradientBrush Server { get; }

        internal CompositionRadialGradientBrush(Compositor compositor, ServerCompositionRadialGradientBrush server) : base(compositor, server)
        {
            Server = (ServerCompositionRadialGradientBrush)server;
            InitializeDefaults();
        }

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
                        _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.Center;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionRadialGradientBrush.s_IdOfCenterProperty);
                        _changedFieldsOfCompositionRadialGradientBrush &= ~CompositionRadialGradientBrushChangedFields.CenterAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Center", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.CenterAnimated;
                                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfCenterProperty] = a.CreateInstance(this.Server, value);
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
        Avalonia.RelativePoint _gradientOrigin;
        public Avalonia.RelativePoint GradientOrigin
        {
            get
            {
                return _gradientOrigin;
            }

            set
            {
                var changed = false;
                if (_gradientOrigin != value)
                {
                    ValidateGradientOriginChange(_gradientOrigin, value);
                    OnGradientOriginChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _gradientOrigin = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.GradientOrigin;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionRadialGradientBrush.s_IdOfGradientOriginProperty);
                        _changedFieldsOfCompositionRadialGradientBrush &= ~CompositionRadialGradientBrushChangedFields.GradientOriginAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("GradientOrigin", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.GradientOriginAnimated;
                                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfGradientOriginProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "GradientOrigin", value);
                        }
                    }
                }

                _gradientOrigin = value;
                if (changed)
                    OnGradientOriginChanged();
            }
        }

        partial void ValidateGradientOriginChange(Avalonia.RelativePoint oldValue, Avalonia.RelativePoint newValue);
        partial void OnGradientOriginChanged();
        partial void OnGradientOriginChanging();
        Avalonia.RelativeScalar _radiusX;
        public Avalonia.RelativeScalar RadiusX
        {
            get
            {
                return _radiusX;
            }

            set
            {
                var changed = false;
                if (_radiusX != value)
                {
                    ValidateRadiusXChange(_radiusX, value);
                    OnRadiusXChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _radiusX = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.RadiusX;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionRadialGradientBrush.s_IdOfRadiusXProperty);
                        _changedFieldsOfCompositionRadialGradientBrush &= ~CompositionRadialGradientBrushChangedFields.RadiusXAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("RadiusX", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.RadiusXAnimated;
                                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfRadiusXProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "RadiusX", value);
                        }
                    }
                }

                _radiusX = value;
                if (changed)
                    OnRadiusXChanged();
            }
        }

        partial void ValidateRadiusXChange(Avalonia.RelativeScalar oldValue, Avalonia.RelativeScalar newValue);
        partial void OnRadiusXChanged();
        partial void OnRadiusXChanging();
        Avalonia.RelativeScalar _radiusY;
        public Avalonia.RelativeScalar RadiusY
        {
            get
            {
                return _radiusY;
            }

            set
            {
                var changed = false;
                if (_radiusY != value)
                {
                    ValidateRadiusYChange(_radiusY, value);
                    OnRadiusYChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _radiusY = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.RadiusY;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionRadialGradientBrush.s_IdOfRadiusYProperty);
                        _changedFieldsOfCompositionRadialGradientBrush &= ~CompositionRadialGradientBrushChangedFields.RadiusYAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("RadiusY", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.RadiusYAnimated;
                                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfRadiusYProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "RadiusY", value);
                        }
                    }
                }

                _radiusY = value;
                if (changed)
                    OnRadiusYChanged();
            }
        }

        partial void ValidateRadiusYChange(Avalonia.RelativeScalar oldValue, Avalonia.RelativeScalar newValue);
        partial void OnRadiusYChanged();
        partial void OnRadiusYChanging();
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
            RadiusX = RelativeScalar.Middle;
            RadiusY = RelativeScalar.Middle;
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionRadialGradientBrush);
            if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.CenterAnimated) == CompositionRadialGradientBrushChangedFields.CenterAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionRadialGradientBrush.s_IdOfCenterProperty));
            else if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.Center) == CompositionRadialGradientBrushChangedFields.Center)
                writer.Write(_center);
            if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.GradientOriginAnimated) == CompositionRadialGradientBrushChangedFields.GradientOriginAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionRadialGradientBrush.s_IdOfGradientOriginProperty));
            else if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.GradientOrigin) == CompositionRadialGradientBrushChangedFields.GradientOrigin)
                writer.Write(_gradientOrigin);
            if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.RadiusXAnimated) == CompositionRadialGradientBrushChangedFields.RadiusXAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionRadialGradientBrush.s_IdOfRadiusXProperty));
            else if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.RadiusX) == CompositionRadialGradientBrushChangedFields.RadiusX)
                writer.Write(_radiusX);
            if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.RadiusYAnimated) == CompositionRadialGradientBrushChangedFields.RadiusYAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionRadialGradientBrush.s_IdOfRadiusYProperty));
            else if ((_changedFieldsOfCompositionRadialGradientBrush & CompositionRadialGradientBrushChangedFields.RadiusY) == CompositionRadialGradientBrushChangedFields.RadiusY)
                writer.Write(_radiusY);
            {
                _changedFieldsOfCompositionRadialGradientBrush = default;
            }
        }

        internal override void StartAnimation(string propertyName, CompositionAnimation animation, Avalonia.Rendering.Composition.Expressions.ExpressionVariant? finalValue)
        {
            if (propertyName == "Center")
            {
                var current = _center;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfCenterProperty] = server;
                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.CenterAnimated;
                RegisterForSerialization();
                return;
            }

            if (propertyName == "GradientOrigin")
            {
                var current = _gradientOrigin;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfGradientOriginProperty] = server;
                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.GradientOriginAnimated;
                RegisterForSerialization();
                return;
            }

            if (propertyName == "RadiusX")
            {
                var current = _radiusX;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfRadiusXProperty] = server;
                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.RadiusXAnimated;
                RegisterForSerialization();
                return;
            }

            if (propertyName == "RadiusY")
            {
                var current = _radiusY;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionRadialGradientBrush.s_IdOfRadiusYProperty] = server;
                _changedFieldsOfCompositionRadialGradientBrush |= CompositionRadialGradientBrushChangedFields.RadiusYAnimated;
                RegisterForSerialization();
                return;
            }

            base.StartAnimation(propertyName, animation, finalValue);
        }
    }
}