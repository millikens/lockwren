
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

namespace Avalonia.Rendering.Composition.Server
{
    unsafe partial class ServerCompositionBrush : ServerRenderResource
    {
        internal ServerCompositionBrush(ServerCompositor compositor) : base(compositor)
        {
            Initialize();
        }

        partial void Initialize();
        partial void DeserializeChangesExtra(BatchStreamReader c);
        double _opacity;
        public double Opacity { get => _opacity; set => SetAnimatedValue(s_IdOfOpacityProperty, out _opacity, value); }

        internal readonly static CompositionProperty<double> s_IdOfOpacityProperty = CompositionProperty.Register<ServerCompositionBrush, double>("Opacity", obj => ((ServerCompositionBrush)obj)._opacity, (obj, v) => ((ServerCompositionBrush)obj)._opacity = v, obj => ((ServerCompositionBrush)obj)._opacity);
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
                    OnTransformOriginChanging();
                    changed = true;
                }

                SetValue(s_IdOfTransformOriginProperty, ref _transformOrigin, value);
                if (changed)
                    OnTransformOriginChanged();
            }
        }

        partial void OnTransformOriginChanged();
        partial void OnTransformOriginChanging();
        internal readonly static CompositionProperty<RelativePoint> s_IdOfTransformOriginProperty = CompositionProperty.Register<ServerCompositionBrush, RelativePoint>("TransformOrigin", obj => ((ServerCompositionBrush)obj)._transformOrigin, (obj, v) => ((ServerCompositionBrush)obj)._transformOrigin = v, null);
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
                    OnTransformChanging();
                    changed = true;
                }

                SetValue(s_IdOfTransformProperty, ref _transform, value);
                if (changed)
                    OnTransformChanged();
            }
        }

        partial void OnTransformChanged();
        partial void OnTransformChanging();
        internal readonly static CompositionProperty<Avalonia.Media.ITransform?> s_IdOfTransformProperty = CompositionProperty.Register<ServerCompositionBrush, Avalonia.Media.ITransform?>("Transform", obj => ((ServerCompositionBrush)obj)._transform, (obj, v) => ((ServerCompositionBrush)obj)._transform = v, null);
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
                    OnRelativeTransformChanging();
                    changed = true;
                }

                SetValue(s_IdOfRelativeTransformProperty, ref _relativeTransform, value);
                if (changed)
                    OnRelativeTransformChanged();
            }
        }

        partial void OnRelativeTransformChanged();
        partial void OnRelativeTransformChanging();
        internal readonly static CompositionProperty<Avalonia.Media.ITransform?> s_IdOfRelativeTransformProperty = CompositionProperty.Register<ServerCompositionBrush, Avalonia.Media.ITransform?>("RelativeTransform", obj => ((ServerCompositionBrush)obj)._relativeTransform, (obj, v) => ((ServerCompositionBrush)obj)._relativeTransform = v, null);
        protected override void DeserializeChangesCore(BatchStreamReader reader, TimeSpan committedAt)
        {
            base.DeserializeChangesCore(reader, committedAt);
            DeserializeChangesExtra(reader);
            var changed = reader.Read<CompositionBrushChangedFields>();
            if ((changed & CompositionBrushChangedFields.OpacityAnimated) == CompositionBrushChangedFields.OpacityAnimated)
                SetAnimatedValue(s_IdOfOpacityProperty, ref _opacity, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionBrushChangedFields.Opacity) == CompositionBrushChangedFields.Opacity)
                Opacity = reader.Read<double>();
            if ((changed & CompositionBrushChangedFields.TransformOrigin) == CompositionBrushChangedFields.TransformOrigin)
                TransformOrigin = reader.Read<RelativePoint>();
            if ((changed & CompositionBrushChangedFields.Transform) == CompositionBrushChangedFields.Transform)
                Transform = reader.ReadObject<Avalonia.Media.ITransform?>();
            if ((changed & CompositionBrushChangedFields.RelativeTransform) == CompositionBrushChangedFields.RelativeTransform)
                RelativeTransform = reader.ReadObject<Avalonia.Media.ITransform?>();
            OnFieldsDeserialized(changed);
        }

        partial void OnFieldsDeserialized(CompositionBrushChangedFields changed);
        public override CompositionProperty? GetCompositionProperty(string name)
        {
            if (name == "Opacity")
                return s_IdOfOpacityProperty;
            return base.GetCompositionProperty(name);
        }
    }
}