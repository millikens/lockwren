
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
    unsafe partial class ServerCompositionSimpleGeometry : SimpleServerRenderResource
    {
        internal ServerCompositionSimpleGeometry(ServerCompositor compositor) : base(compositor)
        {
            Initialize();
        }

        partial void Initialize();
        partial void DeserializeChangesExtra(BatchStreamReader c);
        Avalonia.Platform.IGeometryImpl? _geometryImpl;
        public Avalonia.Platform.IGeometryImpl? GeometryImpl
        {
            get
            {
                return _geometryImpl;
            }

            set
            {
                var changed = false;
                if (_geometryImpl != value)
                {
                    OnGeometryImplChanging();
                    changed = true;
                }

                SetValue(s_IdOfGeometryImplProperty, ref _geometryImpl, value);
                if (changed)
                    OnGeometryImplChanged();
            }
        }

        partial void OnGeometryImplChanged();
        partial void OnGeometryImplChanging();
        internal readonly static CompositionProperty<Avalonia.Platform.IGeometryImpl?> s_IdOfGeometryImplProperty = CompositionProperty.Register<ServerCompositionSimpleGeometry, Avalonia.Platform.IGeometryImpl?>("GeometryImpl", obj => ((ServerCompositionSimpleGeometry)obj)._geometryImpl, (obj, v) => ((ServerCompositionSimpleGeometry)obj)._geometryImpl = v, null);
        protected override void DeserializeChangesCore(BatchStreamReader reader, TimeSpan committedAt)
        {
            base.DeserializeChangesCore(reader, committedAt);
            DeserializeChangesExtra(reader);
            var changed = reader.Read<CompositionSimpleGeometryChangedFields>();
            if ((changed & CompositionSimpleGeometryChangedFields.GeometryImpl) == CompositionSimpleGeometryChangedFields.GeometryImpl)
                GeometryImpl = reader.ReadObject<Avalonia.Platform.IGeometryImpl?>();
            OnFieldsDeserialized(changed);
        }

        partial void OnFieldsDeserialized(CompositionSimpleGeometryChangedFields changed);
        internal static void SerializeAllChanges(BatchStreamWriter writer, Avalonia.Platform.IGeometryImpl? geometryImpl)
        {
            writer.Write(CompositionSimpleGeometryChangedFields.GeometryImpl);
            writer.WriteObject(geometryImpl);
        }
    }
}