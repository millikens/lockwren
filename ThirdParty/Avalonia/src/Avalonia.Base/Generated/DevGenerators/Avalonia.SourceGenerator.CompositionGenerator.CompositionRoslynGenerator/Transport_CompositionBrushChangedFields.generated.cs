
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

[System.Flags]
enum CompositionBrushChangedFields : byte
{
    Opacity = 1,
    OpacityAnimated = 2,
    TransformOrigin = 4,
    Transform = 8,
    RelativeTransform = 16
}