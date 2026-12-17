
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
    public unsafe partial class CompositionGradientStop : CompositionObject
    {
        CompositionGradientStopChangedFields _changedFieldsOfCompositionGradientStop;
        internal new ServerCompositionGradientStop Server { get; }

        internal CompositionGradientStop(Compositor compositor, ServerCompositionGradientStop server) : base(compositor, server)
        {
            Server = (ServerCompositionGradientStop)server;
            InitializeDefaults();
        }

        Avalonia.Media.Color _color;
        public Avalonia.Media.Color Color
        {
            get
            {
                return _color;
            }

            set
            {
                var changed = false;
                if (_color != value)
                {
                    ValidateColorChange(_color, value);
                    OnColorChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _color = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionGradientStop |= CompositionGradientStopChangedFields.Color;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionGradientStop.s_IdOfColorProperty);
                        _changedFieldsOfCompositionGradientStop &= ~CompositionGradientStopChangedFields.ColorAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Color", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionGradientStop |= CompositionGradientStopChangedFields.ColorAnimated;
                                PendingAnimations[ServerCompositionGradientStop.s_IdOfColorProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "Color", value);
                        }
                    }
                }

                _color = value;
                if (changed)
                    OnColorChanged();
            }
        }

        partial void ValidateColorChange(Avalonia.Media.Color oldValue, Avalonia.Media.Color newValue);
        partial void OnColorChanged();
        partial void OnColorChanging();
        double _offset;
        public double Offset
        {
            get
            {
                return _offset;
            }

            set
            {
                var changed = false;
                if (_offset != value)
                {
                    ValidateOffsetChange(_offset, value);
                    OnOffsetChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _offset = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionGradientStop |= CompositionGradientStopChangedFields.Offset;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionGradientStop.s_IdOfOffsetProperty);
                        _changedFieldsOfCompositionGradientStop &= ~CompositionGradientStopChangedFields.OffsetAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Offset", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionGradientStop |= CompositionGradientStopChangedFields.OffsetAnimated;
                                PendingAnimations[ServerCompositionGradientStop.s_IdOfOffsetProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "Offset", value);
                        }
                    }
                }

                _offset = value;
                if (changed)
                    OnOffsetChanged();
            }
        }

        partial void ValidateOffsetChange(double oldValue, double newValue);
        partial void OnOffsetChanged();
        partial void OnOffsetChanging();
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionGradientStop);
            if ((_changedFieldsOfCompositionGradientStop & CompositionGradientStopChangedFields.ColorAnimated) == CompositionGradientStopChangedFields.ColorAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionGradientStop.s_IdOfColorProperty));
            else if ((_changedFieldsOfCompositionGradientStop & CompositionGradientStopChangedFields.Color) == CompositionGradientStopChangedFields.Color)
                writer.Write(_color);
            if ((_changedFieldsOfCompositionGradientStop & CompositionGradientStopChangedFields.OffsetAnimated) == CompositionGradientStopChangedFields.OffsetAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionGradientStop.s_IdOfOffsetProperty));
            else if ((_changedFieldsOfCompositionGradientStop & CompositionGradientStopChangedFields.Offset) == CompositionGradientStopChangedFields.Offset)
                writer.Write(_offset);
            {
                _changedFieldsOfCompositionGradientStop = default;
            }
        }

        internal override void StartAnimation(string propertyName, CompositionAnimation animation, Avalonia.Rendering.Composition.Expressions.ExpressionVariant? finalValue)
        {
            if (propertyName == "Color")
            {
                var current = _color;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionGradientStop.s_IdOfColorProperty] = server;
                _changedFieldsOfCompositionGradientStop |= CompositionGradientStopChangedFields.ColorAnimated;
                RegisterForSerialization();
                return;
            }

            if (propertyName == "Offset")
            {
                var current = _offset;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionGradientStop.s_IdOfOffsetProperty] = server;
                _changedFieldsOfCompositionGradientStop |= CompositionGradientStopChangedFields.OffsetAnimated;
                RegisterForSerialization();
                return;
            }

            base.StartAnimation(propertyName, animation, finalValue);
        }
    }
}