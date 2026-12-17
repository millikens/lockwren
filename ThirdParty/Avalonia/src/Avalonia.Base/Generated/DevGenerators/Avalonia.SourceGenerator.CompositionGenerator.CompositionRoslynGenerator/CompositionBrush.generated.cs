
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
    public unsafe partial class CompositionBrush : CompositionObject
    {
        CompositionBrushChangedFields _changedFieldsOfCompositionBrush;
        internal new ServerCompositionBrush Server { get; }

        internal CompositionBrush(Compositor compositor, ServerCompositionBrush server) : base(compositor, server)
        {
            Server = (ServerCompositionBrush)server;
            InitializeDefaults();
        }

        double _opacity;
        public double Opacity
        {
            get
            {
                return _opacity;
            }

            set
            {
                var changed = false;
                if (_opacity != value)
                {
                    ValidateOpacityChange(_opacity, value);
                    OnOpacityChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _opacity = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionBrush |= CompositionBrushChangedFields.Opacity;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionBrush.s_IdOfOpacityProperty);
                        _changedFieldsOfCompositionBrush &= ~CompositionBrushChangedFields.OpacityAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Opacity", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionBrush |= CompositionBrushChangedFields.OpacityAnimated;
                                PendingAnimations[ServerCompositionBrush.s_IdOfOpacityProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "Opacity", value);
                        }
                    }
                }

                _opacity = value;
                if (changed)
                    OnOpacityChanged();
            }
        }

        partial void ValidateOpacityChange(double oldValue, double newValue);
        partial void OnOpacityChanged();
        partial void OnOpacityChanging();
        RelativePoint _transformOrigin;
        public RelativePoint TransformOrigin
        {
            get
            {
                return _transformOrigin;
            }

            set
            {
                var changed = false;
                if (_transformOrigin != value)
                {
                    ValidateTransformOriginChange(_transformOrigin, value);
                    OnTransformOriginChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _transformOrigin = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionBrush |= CompositionBrushChangedFields.TransformOrigin;
                        RegisterForSerialization();
                    }
                }

                _transformOrigin = value;
                if (changed)
                    OnTransformOriginChanged();
            }
        }

        partial void ValidateTransformOriginChange(RelativePoint oldValue, RelativePoint newValue);
        partial void OnTransformOriginChanged();
        partial void OnTransformOriginChanging();
        Avalonia.Media.ITransform? _transform;
        public Avalonia.Media.ITransform? Transform
        {
            get
            {
                return _transform;
            }

            set
            {
                var changed = false;
                if (_transform != value)
                {
                    ValidateTransformChange(_transform, value);
                    OnTransformChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _transform = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionBrush |= CompositionBrushChangedFields.Transform;
                        RegisterForSerialization();
                    }
                }

                _transform = value;
                if (changed)
                    OnTransformChanged();
            }
        }

        partial void ValidateTransformChange(Avalonia.Media.ITransform? oldValue, Avalonia.Media.ITransform? newValue);
        partial void OnTransformChanged();
        partial void OnTransformChanging();
        Avalonia.Media.ITransform? _relativeTransform;
        public Avalonia.Media.ITransform? RelativeTransform
        {
            get
            {
                return _relativeTransform;
            }

            set
            {
                var changed = false;
                if (_relativeTransform != value)
                {
                    ValidateRelativeTransformChange(_relativeTransform, value);
                    OnRelativeTransformChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _relativeTransform = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionBrush |= CompositionBrushChangedFields.RelativeTransform;
                        RegisterForSerialization();
                    }
                }

                _relativeTransform = value;
                if (changed)
                    OnRelativeTransformChanged();
            }
        }

        partial void ValidateRelativeTransformChange(Avalonia.Media.ITransform? oldValue, Avalonia.Media.ITransform? newValue);
        partial void OnRelativeTransformChanged();
        partial void OnRelativeTransformChanging();
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
            Opacity = 1;
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionBrush);
            if ((_changedFieldsOfCompositionBrush & CompositionBrushChangedFields.OpacityAnimated) == CompositionBrushChangedFields.OpacityAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionBrush.s_IdOfOpacityProperty));
            else if ((_changedFieldsOfCompositionBrush & CompositionBrushChangedFields.Opacity) == CompositionBrushChangedFields.Opacity)
                writer.Write(_opacity);
            if ((_changedFieldsOfCompositionBrush & CompositionBrushChangedFields.TransformOrigin) == CompositionBrushChangedFields.TransformOrigin)
                writer.Write(_transformOrigin);
            if ((_changedFieldsOfCompositionBrush & CompositionBrushChangedFields.Transform) == CompositionBrushChangedFields.Transform)
                writer.WriteObject(_transform);
            if ((_changedFieldsOfCompositionBrush & CompositionBrushChangedFields.RelativeTransform) == CompositionBrushChangedFields.RelativeTransform)
                writer.WriteObject(_relativeTransform);
            {
                _changedFieldsOfCompositionBrush = default;
            }
        }

        internal override void StartAnimation(string propertyName, CompositionAnimation animation, Avalonia.Rendering.Composition.Expressions.ExpressionVariant? finalValue)
        {
            if (propertyName == "Opacity")
            {
                var current = _opacity;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionBrush.s_IdOfOpacityProperty] = server;
                _changedFieldsOfCompositionBrush |= CompositionBrushChangedFields.OpacityAnimated;
                RegisterForSerialization();
                return;
            }

            base.StartAnimation(propertyName, animation, finalValue);
        }
    }
}