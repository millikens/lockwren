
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
    unsafe partial class ServerCompositionLinearGradientBrush : ServerCompositionGradientBrush
    {
        internal ServerCompositionLinearGradientBrush(ServerCompositor compositor) : base(compositor)
        {
            Initialize();
        }

        partial void Initialize();
        partial void DeserializeChangesExtra(BatchStreamReader c);
        Avalonia.RelativePoint _startPoint;
        public Avalonia.RelativePoint StartPoint { get => _startPoint; set => SetAnimatedValue(s_IdOfStartPointProperty, out _startPoint, value); }

        internal readonly static CompositionProperty<Avalonia.RelativePoint> s_IdOfStartPointProperty = CompositionProperty.Register<ServerCompositionLinearGradientBrush, Avalonia.RelativePoint>("StartPoint", obj => ((ServerCompositionLinearGradientBrush)obj)._startPoint, (obj, v) => ((ServerCompositionLinearGradientBrush)obj)._startPoint = v, obj => ((ServerCompositionLinearGradientBrush)obj)._startPoint);
        Avalonia.RelativePoint _endPoint;
        public Avalonia.RelativePoint EndPoint { get => _endPoint; set => SetAnimatedValue(s_IdOfEndPointProperty, out _endPoint, value); }

        internal readonly static CompositionProperty<Avalonia.RelativePoint> s_IdOfEndPointProperty = CompositionProperty.Register<ServerCompositionLinearGradientBrush, Avalonia.RelativePoint>("EndPoint", obj => ((ServerCompositionLinearGradientBrush)obj)._endPoint, (obj, v) => ((ServerCompositionLinearGradientBrush)obj)._endPoint = v, obj => ((ServerCompositionLinearGradientBrush)obj)._endPoint);
        protected override void DeserializeChangesCore(BatchStreamReader reader, TimeSpan committedAt)
        {
            base.DeserializeChangesCore(reader, committedAt);
            DeserializeChangesExtra(reader);
            var changed = reader.Read<CompositionLinearGradientBrushChangedFields>();
            if ((changed & CompositionLinearGradientBrushChangedFields.StartPointAnimated) == CompositionLinearGradientBrushChangedFields.StartPointAnimated)
                SetAnimatedValue(s_IdOfStartPointProperty, ref _startPoint, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionLinearGradientBrushChangedFields.StartPoint) == CompositionLinearGradientBrushChangedFields.StartPoint)
                StartPoint = reader.Read<Avalonia.RelativePoint>();
            if ((changed & CompositionLinearGradientBrushChangedFields.EndPointAnimated) == CompositionLinearGradientBrushChangedFields.EndPointAnimated)
                SetAnimatedValue(s_IdOfEndPointProperty, ref _endPoint, committedAt, reader.ReadObject<IAnimationInstance>());
            else if ((changed & CompositionLinearGradientBrushChangedFields.EndPoint) == CompositionLinearGradientBrushChangedFields.EndPoint)
                EndPoint = reader.Read<Avalonia.RelativePoint>();
            OnFieldsDeserialized(changed);
        }

        partial void OnFieldsDeserialized(CompositionLinearGradientBrushChangedFields changed);
        public override CompositionProperty? GetCompositionProperty(string name)
        {
            if (name == "StartPoint")
                return s_IdOfStartPointProperty;
            if (name == "EndPoint")
                return s_IdOfEndPointProperty;
            return base.GetCompositionProperty(name);
        }
    }
}