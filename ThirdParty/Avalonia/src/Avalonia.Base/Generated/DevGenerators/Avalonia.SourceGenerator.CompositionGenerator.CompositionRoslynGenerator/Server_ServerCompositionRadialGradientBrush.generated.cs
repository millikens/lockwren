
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
    unsafe partial class ServerCompositionRadialGradientBrush : ServerCompositionGradientBrush
    {
        internal ServerCompositionRadialGradientBrush(ServerCompositor compositor) : base(compositor)
        {
            Initialize();
        }

        partial void Initialize();
        partial void DeserializeChangesExtra(BatchStreamReader c);
        Avalonia.RelativePoint _center;
        public Avalonia.RelativePoint Center { get => _center; set => SetAnimatedValue(s_IdOfCenterProperty, out _center, value); }

        internal readonly static CompositionProperty<Avalonia.RelativePoint> s_IdOfCenterProperty = CompositionProperty.Register<ServerCompositionRadialGradientBrush, Avalonia.RelativePoint>("Center", obj => ((ServerCompositionRadialGradientBrush)obj)._center, (obj, v) => ((ServerCompositionRadialGradientBrush)obj)._center = v, obj => ((ServerCompositionRadialGradientBrush)obj)._center);
        Avalonia.RelativePoint _gradientOrigin;
        public Avalonia.RelativePoint GradientOrigin { get => _gradientOrigin; set => SetAnimatedValue(s_IdOfGradientOriginProperty, out _gradientOrigin, value); }

        internal readonly static CompositionProperty<Avalonia.RelativePoint> s_IdOfGradientOriginProperty = CompositionProperty.Register<ServerCompositionRadialGradientBrush, Avalonia.RelativePoint>("GradientOrigin", obj => ((ServerCompositionRadialGradientBrush)obj)._gradientOrigin, (obj, v) => ((ServerCompositionRadialGradientBrush)obj)._gradientOrigin = v, obj => ((ServerCompositionRadialGradientBrush)obj)._gradientOrigin);
        Avalonia.RelativeScalar _radiusX;
        public Avalonia.RelativeScalar RadiusX { get => _radiusX; set => SetAnimatedValue(s_IdOfRadiusXProperty, out _radiusX, value); }

        internal readonly static CompositionProperty<Avalonia.RelativeScalar> s_IdOfRadiusXProperty = CompositionProperty.Register<ServerCompositionRadialGradientBrush, Avalonia.RelativeScalar>("RadiusX", obj => ((ServerCompositionRadialGradientBrush)obj)._radiusX, (obj, v) => ((ServerCompositionRadialGradientBrush)obj)._radiusX = v, obj => ((ServerCompositionRadialGradientBrush)obj)._radiusX);
        Avalonia.RelativeScalar _radiusY;
        public Avalonia.RelativeScalar RadiusY { get => _radiusY; set => SetAnimatedValue(s_IdOfRadiusYProperty, out _radiusY, value); }

        internal readonly static CompositionProperty<Avalonia.RelativeScalar> s_IdOfRadiusYProperty = CompositionProperty.Register<ServerCompositionRadialGradientBrush, Avalonia.RelativeScalar>("RadiusY", obj => ((ServerCompositionRadialGradientBrush)obj)._radiusY, (obj, v) => ((ServerCompositionRadialGradientBrush)obj)._radiusY = v, obj => ((ServerCompositionRadialGradientBrush)obj)._radiusY);
        protected override void DeserializeChangesCore(BatchStreamReader reader, TimeSpan committedAt)
        {
            base.DeserializeChangesCore(reader, committedAt);
            DeserializeChangesExtra(reader);
            var changed = reader.Read<CompositionRadialGradientBrushChangedFields>();
            if ((changed & CompositionRadialGradientBrushChangedFields.CenterAnimated) == CompositionRadialGradientBrushChangedFields.CenterAnimated)
                SetAnimatedValue(s_IdOfCenterProperty, ref _center, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionRadialGradientBrushChangedFields.Center) == CompositionRadialGradientBrushChangedFields.Center)
                Center = reader.Read<Avalonia.RelativePoint>();
            if ((changed & CompositionRadialGradientBrushChangedFields.GradientOriginAnimated) == CompositionRadialGradientBrushChangedFields.GradientOriginAnimated)
                SetAnimatedValue(s_IdOfGradientOriginProperty, ref _gradientOrigin, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionRadialGradientBrushChangedFields.GradientOrigin) == CompositionRadialGradientBrushChangedFields.GradientOrigin)
                GradientOrigin = reader.Read<Avalonia.RelativePoint>();
            if ((changed & CompositionRadialGradientBrushChangedFields.RadiusXAnimated) == CompositionRadialGradientBrushChangedFields.RadiusXAnimated)
                SetAnimatedValue(s_IdOfRadiusXProperty, ref _radiusX, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionRadialGradientBrushChangedFields.RadiusX) == CompositionRadialGradientBrushChangedFields.RadiusX)
                RadiusX = reader.Read<Avalonia.RelativeScalar>();
            if ((changed & CompositionRadialGradientBrushChangedFields.RadiusYAnimated) == CompositionRadialGradientBrushChangedFields.RadiusYAnimated)
                SetAnimatedValue(s_IdOfRadiusYProperty, ref _radiusY, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionRadialGradientBrushChangedFields.RadiusY) == CompositionRadialGradientBrushChangedFields.RadiusY)
                RadiusY = reader.Read<Avalonia.RelativeScalar>();
            OnFieldsDeserialized(changed);
        }

        partial void OnFieldsDeserialized(CompositionRadialGradientBrushChangedFields changed);
        public override CompositionProperty? GetCompositionProperty(string name)
        {
            if (name == "Center")
                return s_IdOfCenterProperty;
            if (name == "GradientOrigin")
                return s_IdOfGradientOriginProperty;
            if (name == "RadiusX")
                return s_IdOfRadiusXProperty;
            if (name == "RadiusY")
                return s_IdOfRadiusYProperty;
            return base.GetCompositionProperty(name);
        }
    }
}