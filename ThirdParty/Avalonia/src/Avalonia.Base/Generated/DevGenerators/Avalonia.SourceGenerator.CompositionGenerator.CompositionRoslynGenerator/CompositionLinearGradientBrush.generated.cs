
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
    public unsafe partial class CompositionLinearGradientBrush : CompositionGradientBrush
    {
        CompositionLinearGradientBrushChangedFields _changedFieldsOfCompositionLinearGradientBrush;
        internal new ServerCompositionLinearGradientBrush Server { get; }

        internal CompositionLinearGradientBrush(Compositor compositor, ServerCompositionLinearGradientBrush server) : base(compositor, server)
        {
            Server = (ServerCompositionLinearGradientBrush)server;
            InitializeDefaults();
        }

        Avalonia.RelativePoint _startPoint;
        public Avalonia.RelativePoint StartPoint
        {
            get
            {
                return _startPoint;
            }

            set
            {
                var changed = false;
                if (_startPoint != value)
                {
                    ValidateStartPointChange(_startPoint, value);
                    OnStartPointChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _startPoint = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionLinearGradientBrush |= CompositionLinearGradientBrushChangedFields.StartPoint;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionLinearGradientBrush.s_IdOfStartPointProperty);
                        _changedFieldsOfCompositionLinearGradientBrush &= ~CompositionLinearGradientBrushChangedFields.StartPointAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("StartPoint", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionLinearGradientBrush |= CompositionLinearGradientBrushChangedFields.StartPointAnimated;
                                PendingAnimations[ServerCompositionLinearGradientBrush.s_IdOfStartPointProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "StartPoint", value);
                        }
                    }
                }

                _startPoint = value;
                if (changed)
                    OnStartPointChanged();
            }
        }

        partial void ValidateStartPointChange(Avalonia.RelativePoint oldValue, Avalonia.RelativePoint newValue);
        partial void OnStartPointChanged();
        partial void OnStartPointChanging();
        Avalonia.RelativePoint _endPoint;
        public Avalonia.RelativePoint EndPoint
        {
            get
            {
                return _endPoint;
            }

            set
            {
                var changed = false;
                if (_endPoint != value)
                {
                    ValidateEndPointChange(_endPoint, value);
                    OnEndPointChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _endPoint = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionLinearGradientBrush |= CompositionLinearGradientBrushChangedFields.EndPoint;
                        RegisterForSerialization();
                        // Reset previous animation if any
                        PendingAnimations.Remove(ServerCompositionLinearGradientBrush.s_IdOfEndPointProperty);
                        _changedFieldsOfCompositionLinearGradientBrush &= ~CompositionLinearGradientBrushChangedFields.EndPointAnimated;
                        // Check for implicit animations
                        if (ImplicitAnimations != null && ImplicitAnimations.TryGetValue("EndPoint", out var animation) == true)
                        {
                            // Animation affects only current property
                            if (animation is CompositionAnimation a)
                            {
                                _changedFieldsOfCompositionLinearGradientBrush |= CompositionLinearGradientBrushChangedFields.EndPointAnimated;
                                PendingAnimations[ServerCompositionLinearGradientBrush.s_IdOfEndPointProperty] = a.CreateInstance(this.Server, value);
                            }

                            // Animation is triggered by the current field, but does not necessary affects it
                            StartAnimationGroup(animation, "EndPoint", value);
                        }
                    }
                }

                _endPoint = value;
                if (changed)
                    OnEndPointChanged();
            }
        }

        partial void ValidateEndPointChange(Avalonia.RelativePoint oldValue, Avalonia.RelativePoint newValue);
        partial void OnEndPointChanged();
        partial void OnEndPointChanging();
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionLinearGradientBrush);
            if ((_changedFieldsOfCompositionLinearGradientBrush & CompositionLinearGradientBrushChangedFields.StartPointAnimated) == CompositionLinearGradientBrushChangedFields.StartPointAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionLinearGradientBrush.s_IdOfStartPointProperty));
            else if ((_changedFieldsOfCompositionLinearGradientBrush & CompositionLinearGradientBrushChangedFields.StartPoint) == CompositionLinearGradientBrushChangedFields.StartPoint)
                writer.Write(_startPoint);
            if ((_changedFieldsOfCompositionLinearGradientBrush & CompositionLinearGradientBrushChangedFields.EndPointAnimated) == CompositionLinearGradientBrushChangedFields.EndPointAnimated)
                writer.WriteObject(PendingAnimations.GetAndRemove(ServerCompositionLinearGradientBrush.s_IdOfEndPointProperty));
            else if ((_changedFieldsOfCompositionLinearGradientBrush & CompositionLinearGradientBrushChangedFields.EndPoint) == CompositionLinearGradientBrushChangedFields.EndPoint)
                writer.Write(_endPoint);
            {
                _changedFieldsOfCompositionLinearGradientBrush = default;
            }
        }

        internal override void StartAnimation(string propertyName, CompositionAnimation animation, Avalonia.Rendering.Composition.Expressions.ExpressionVariant? finalValue)
        {
            if (propertyName == "StartPoint")
            {
                var current = _startPoint;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionLinearGradientBrush.s_IdOfStartPointProperty] = server;
                _changedFieldsOfCompositionLinearGradientBrush |= CompositionLinearGradientBrushChangedFields.StartPointAnimated;
                RegisterForSerialization();
                return;
            }

            if (propertyName == "EndPoint")
            {
                var current = _endPoint;
                var server = animation.CreateInstance(this.Server, finalValue);
                PendingAnimations[ServerCompositionLinearGradientBrush.s_IdOfEndPointProperty] = server;
                _changedFieldsOfCompositionLinearGradientBrush |= CompositionLinearGradientBrushChangedFields.EndPointAnimated;
                RegisterForSerialization();
                return;
            }

            base.StartAnimation(propertyName, animation, finalValue);
        }
    }
}