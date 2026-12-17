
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
enum CompositionConicGradientBrushChangedFields : byte
{
    Angle = 1,
    AngleAnimated = 2,
    Center = 4,
    CenterAnimated = 8
}