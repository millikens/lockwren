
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
    internal unsafe partial class CompositionBackdropEffectCache : CompositionObject
    {
        internal new ServerCompositionBackdropEffectCache Server { get; }

        internal CompositionBackdropEffectCache(Compositor compositor, ServerCompositionBackdropEffectCache server) : base(compositor, server)
        {
            Server = (ServerCompositionBackdropEffectCache)server;
            InitializeDefaults();
        }

        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
        }

        partial void InitializeDefaultsExtra();
    }
}