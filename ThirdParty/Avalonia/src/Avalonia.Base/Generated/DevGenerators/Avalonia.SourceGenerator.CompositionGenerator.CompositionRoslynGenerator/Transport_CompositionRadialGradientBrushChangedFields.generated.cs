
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
enum CompositionRadialGradientBrushChangedFields : byte
{
    Center = 1,
    CenterAnimated = 2,
    GradientOrigin = 4,
    GradientOriginAnimated = 8,
    RadiusX = 16,
    RadiusXAnimated = 32,
    RadiusY = 64,
    RadiusYAnimated = 128
}