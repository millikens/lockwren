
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
    public unsafe partial class CompositionSolidColorBrush : CompositionBrush
    {
        CompositionSolidColorBrushChangedFields _changedFieldsOfCompositionSolidColorBrush;
        internal new ServerCompositionSolidColorBrush Server { get; }

        internal CompositionSolidColorBrush(Compositor compositor, ServerCompositionSolidColorBrush server) : base(compositor, server)
        {
            Server = (ServerCompositionSolidColorBrush)server;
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
                        _changedFieldsOfCompositionSolidColorBrush |= CompositionSolidColorBrushChangedFields.Color;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionSolidColorBrush.s_IdOfColorProperty);
                        _changedFieldsOfCompositionSolidColorBrush &= ~CompositionSolidColorBrushChangedFields.ColorAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("Color", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionSolidColorBrush |= CompositionSolidColorBrushChangedFields.ColorAnimated;
                                PendingAnimations[ServerCompositionSolidColorBrush.s_IdOfColorProperty] = a.CreateInstance(this.Server, value);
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
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionSolidColorBrush);
            if ((_changedFieldsOfCompositionSolidColorBrush & CompositionSolidColorBrushChangedFields.ColorAnimated) == CompositionSolidColorBrushChangedFields.ColorAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionSolidColorBrush.s_IdOfColorProperty));
            else if ((_changedFieldsOfCompositionSolidColorBrush & CompositionSolidColorBrushChangedFields.Color) == CompositionSolidColorBrushChangedFields.Color)
                writer.Write(_color);
            {
                _changedFieldsOfCompositionSolidColorBrush = default;
            }
        }

        internal override void StartAnimation(string propertyName, CompositionAnimation animation, Avalonia.Rendering.Composition.Expressions.ExpressionVariant? finalValue)
        {
            if (propertyName == "Color")
            {
                var current = _color;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionSolidColorBrush.s_IdOfColorProperty] = server;
                _changedFieldsOfCompositionSolidColorBrush |= CompositionSolidColorBrushChangedFields.ColorAnimated;
                RegisterForSerialization();
                return;
            }

            base.StartAnimation(propertyName, animation, finalValue);
        }
    }
}