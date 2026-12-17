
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
    unsafe partial class ServerCompositionGradientStop : ServerRenderResource
    {
        internal ServerCompositionGradientStop(ServerCompositor compositor) : base(compositor)
        {
            Initialize();
        }

        partial void Initialize();
        partial void DeserializeChangesExtra(BatchStreamReader c);
        Avalonia.Media.Color _color;
        public Avalonia.Media.Color Color { get => _color; set => SetAnimatedValue(s_IdOfColorProperty, out _color, value); }

        internal readonly static CompositionProperty<Avalonia.Media.Color> s_IdOfColorProperty = CompositionProperty.Register<ServerCompositionGradientStop, Avalonia.Media.Color>("Color", obj => ((ServerCompositionGradientStop)obj)._color, (obj, v) => ((ServerCompositionGradientStop)obj)._color = v, obj => ((ServerCompositionGradientStop)obj)._color);
        double _offset;
        public double Offset { get => _offset; set => SetAnimatedValue(s_IdOfOffsetProperty, out _offset, value); }

        internal readonly static CompositionProperty<double> s_IdOfOffsetProperty = CompositionProperty.Register<ServerCompositionGradientStop, double>("Offset", obj => ((ServerCompositionGradientStop)obj)._offset, (obj, v) => ((ServerCompositionGradientStop)obj)._offset = v, obj => ((ServerCompositionGradientStop)obj)._offset);
        protected override void DeserializeChangesCore(BatchStreamReader reader, TimeSpan committedAt)
        {
            base.DeserializeChangesCore(reader, committedAt);
            DeserializeChangesExtra(reader);
            var changed = reader.Read<CompositionGradientStopChangedFields>();
            if ((changed & CompositionGradientStopChangedFields.ColorAnimated) == CompositionGradientStopChangedFields.ColorAnimated)
                SetAnimatedValue(s_IdOfColorProperty, ref _color, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionGradientStopChangedFields.Color) == CompositionGradientStopChangedFields.Color)
                Color = reader.Read<Avalonia.Media.Color>();
            if ((changed & CompositionGradientStopChangedFields.OffsetAnimated) == CompositionGradientStopChangedFields.OffsetAnimated)
                SetAnimatedValue(s_IdOfOffsetProperty, ref _offset, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionGradientStopChangedFields.Offset) == CompositionGradientStopChangedFields.Offset)
                Offset = reader.Read<double>();
            OnFieldsDeserialized(changed);
        }

        partial void OnFieldsDeserialized(CompositionGradientStopChangedFields changed);
        public override CompositionProperty? GetCompositionProperty(string name)
        {
            if (name == "Color")
                return s_IdOfColorProperty;
            if (name == "Offset")
                return s_IdOfOffsetProperty;
            return base.GetCompositionProperty(name);
        }
    }
}