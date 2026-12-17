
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
    unsafe partial class ServerCompositionConicGradientBrush : ServerCompositionGradientBrush
    {
        internal ServerCompositionConicGradientBrush(ServerCompositor compositor) : base(compositor)
        {
            Initialize();
        }

        partial void Initialize();
        partial void DeserializeChangesExtra(BatchStreamReader c);
        double _angle;
        public double Angle { get => _angle; set => SetAnimatedValue(s_IdOfAngleProperty, out _angle, value); }

        internal readonly static CompositionProperty<double> s_IdOfAngleProperty = CompositionProperty.Register<ServerCompositionConicGradientBrush, double>("Angle", obj => ((ServerCompositionConicGradientBrush)obj)._angle, (obj, v) => ((ServerCompositionConicGradientBrush)obj)._angle = v, obj => ((ServerCompositionConicGradientBrush)obj)._angle);
        Avalonia.RelativePoint _center;
        public Avalonia.RelativePoint Center { get => _center; set => SetAnimatedValue(s_IdOfCenterProperty, out _center, value); }

        internal readonly static CompositionProperty<Avalonia.RelativePoint> s_IdOfCenterProperty = CompositionProperty.Register<ServerCompositionConicGradientBrush, Avalonia.RelativePoint>("Center", obj => ((ServerCompositionConicGradientBrush)obj)._center, (obj, v) => ((ServerCompositionConicGradientBrush)obj)._center = v, obj => ((ServerCompositionConicGradientBrush)obj)._center);
        protected override void DeserializeChangesCore(BatchStreamReader reader, TimeSpan committedAt)
        {
            base.DeserializeChangesCore(reader, committedAt);
            DeserializeChangesExtra(reader);
            var changed = reader.Read<CompositionConicGradientBrushChangedFields>();
            if ((changed & CompositionConicGradientBrushChangedFields.AngleAnimated) == CompositionConicGradientBrushChangedFields.AngleAnimated)
                SetAnimatedValue(s_IdOfAngleProperty, ref _angle, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionConicGradientBrushChangedFields.Angle) == CompositionConicGradientBrushChangedFields.Angle)
                Angle = reader.Read<double>();
            if ((changed & CompositionConicGradientBrushChangedFields.CenterAnimated) == CompositionConicGradientBrushChangedFields.CenterAnimated)
                SetAnimatedValue(s_IdOfCenterProperty, ref _center, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionConicGradientBrushChangedFields.Center) == CompositionConicGradientBrushChangedFields.Center)
                Center = reader.Read<Avalonia.RelativePoint>();
            OnFieldsDeserialized(changed);
        }

        partial void OnFieldsDeserialized(CompositionConicGradientBrushChangedFields changed);
        public override CompositionProperty? GetCompositionProperty(string name)
        {
            if (name == "Angle")
                return s_IdOfAngleProperty;
            if (name == "Center")
                return s_IdOfCenterProperty;
            return base.GetCompositionProperty(name);
        }
    }
}