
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
    internal unsafe partial class CompositionTarget : CompositionObject
    {
        CompositionTargetChangedFields _changedFieldsOfCompositionTarget;
        internal new ServerCompositionTarget Server { get; }

        internal CompositionTarget(Compositor compositor, ServerCompositionTarget server) : base(compositor, server)
        {
            Server = (ServerCompositionTarget)server;
            InitializeDefaults();
        }

        CompositionVisual? _root;
        public CompositionVisual? Root
        {
            get
            {
                return _root;
            }

            set
            {
                var changed = false;
                if (_root != value)
                {
                    ValidateRootChange(_root, value);
                    OnRootChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _root = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.Root;
                        RegisterForSerialization();
                    }
                }

                _root = value;
                if (changed)
                    OnRootChanged();
            }
        }

        partial void ValidateRootChange(CompositionVisual? oldValue, CompositionVisual? newValue);
        partial void OnRootChanged();
        partial void OnRootChanging();
        bool _isEnabled;
        public bool IsEnabled
        {
            get
            {
                return _isEnabled;
            }

            set
            {
                var changed = false;
                if (_isEnabled != value)
                {
                    ValidateIsEnabledChange(_isEnabled, value);
                    OnIsEnabledChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _isEnabled = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.IsEnabled;
                        RegisterForSerialization();
                    }
                }

                _isEnabled = value;
                if (changed)
                    OnIsEnabledChanged();
            }
        }

        partial void ValidateIsEnabledChange(bool oldValue, bool newValue);
        partial void OnIsEnabledChanged();
        partial void OnIsEnabledChanging();
        RendererDebugOverlays _debugOverlays;
        public RendererDebugOverlays DebugOverlays
        {
            get
            {
                return _debugOverlays;
            }

            set
            {
                var changed = false;
                if (_debugOverlays != value)
                {
                    ValidateDebugOverlaysChange(_debugOverlays, value);
                    OnDebugOverlaysChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _debugOverlays = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.DebugOverlays;
                        RegisterForSerialization();
                    }
                }

                _debugOverlays = value;
                if (changed)
                    OnDebugOverlaysChanged();
            }
        }

        partial void ValidateDebugOverlaysChange(RendererDebugOverlays oldValue, RendererDebugOverlays newValue);
        partial void OnDebugOverlaysChanged();
        partial void OnDebugOverlaysChanging();
        LayoutPassTiming _lastLayoutPassTiming;
        internal LayoutPassTiming LastLayoutPassTiming
        {
            get
            {
                return _lastLayoutPassTiming;
            }

            set
            {
                var changed = false;
                if (_lastLayoutPassTiming != value)
                {
                    ValidateLastLayoutPassTimingChange(_lastLayoutPassTiming, value);
                    OnLastLayoutPassTimingChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _lastLayoutPassTiming = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.LastLayoutPassTiming;
                        RegisterForSerialization();
                    }
                }

                _lastLayoutPassTiming = value;
                if (changed)
                    OnLastLayoutPassTimingChanged();
            }
        }

        partial void ValidateLastLayoutPassTimingChange(LayoutPassTiming oldValue, LayoutPassTiming newValue);
        partial void OnLastLayoutPassTimingChanged();
        partial void OnLastLayoutPassTimingChanging();
        double _scaling;
        public double Scaling
        {
            get
            {
                return _scaling;
            }

            set
            {
                var changed = false;
                if (_scaling != value)
                {
                    ValidateScalingChange(_scaling, value);
                    OnScalingChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _scaling = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.Scaling;
                        RegisterForSerialization();
                    }
                }

                _scaling = value;
                if (changed)
                    OnScalingChanged();
            }
        }

        partial void ValidateScalingChange(double oldValue, double newValue);
        partial void OnScalingChanged();
        partial void OnScalingChanging();
        Size _size;
        public Size Size
        {
            get
            {
                return _size;
            }

            set
            {
                var changed = false;
                if (_size != value)
                {
                    ValidateSizeChange(_size, value);
                    OnSizeChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _size = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.Size;
                        RegisterForSerialization();
                    }
                }

                _size = value;
                if (changed)
                    OnSizeChanged();
            }
        }

        partial void ValidateSizeChange(Size oldValue, Size newValue);
        partial void OnSizeChanged();
        partial void OnSizeChanging();
        CompositionTransparencyLevel _transparencyLevel;
        public CompositionTransparencyLevel TransparencyLevel
        {
            get
            {
                return _transparencyLevel;
            }

            set
            {
                var changed = false;
                if (_transparencyLevel != value)
                {
                    ValidateTransparencyLevelChange(_transparencyLevel, value);
                    OnTransparencyLevelChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _transparencyLevel = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.TransparencyLevel;
                        RegisterForSerialization();
                    }
                }

                _transparencyLevel = value;
                if (changed)
                    OnTransparencyLevelChanged();
            }
        }

        partial void ValidateTransparencyLevelChange(CompositionTransparencyLevel oldValue, CompositionTransparencyLevel newValue);
        partial void OnTransparencyLevelChanged();
        partial void OnTransparencyLevelChanging();
        Avalonia.Media.Color _backgroundColor;
        public Avalonia.Media.Color BackgroundColor
        {
            get
            {
                return _backgroundColor;
            }

            set
            {
                var changed = false;
                if (_backgroundColor != value)
                {
                    ValidateBackgroundColorChange(_backgroundColor, value);
                    OnBackgroundColorChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _backgroundColor = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.BackgroundColor;
                        RegisterForSerialization();
                    }
                }

                _backgroundColor = value;
                if (changed)
                    OnBackgroundColorChanged();
            }
        }

        partial void ValidateBackgroundColorChange(Avalonia.Media.Color oldValue, Avalonia.Media.Color newValue);
        partial void OnBackgroundColorChanged();
        partial void OnBackgroundColorChanging();
        object? _platformSpecificSceneInfo;
        public object? PlatformSpecificSceneInfo
        {
            get
            {
                return _platformSpecificSceneInfo;
            }

            set
            {
                var changed = false;
                if (_platformSpecificSceneInfo != value)
                {
                    ValidatePlatformSpecificSceneInfoChange(_platformSpecificSceneInfo, value);
                    OnPlatformSpecificSceneInfoChanging();
                    changed = true;
                    {
                        // Update the backing value
                        _platformSpecificSceneInfo = value;
                        // Register object for serialization in the next batch
                        _changedFieldsOfCompositionTarget |= CompositionTargetChangedFields.PlatformSpecificSceneInfo;
                        RegisterForSerialization();
                    }
                }

                _platformSpecificSceneInfo = value;
                if (changed)
                    OnPlatformSpecificSceneInfoChanged();
            }
        }

        partial void ValidatePlatformSpecificSceneInfoChange(object? oldValue, object? newValue);
        partial void OnPlatformSpecificSceneInfoChanged();
        partial void OnPlatformSpecificSceneInfoChanging();
        void InitializeDefaults()
        {
            InitializeDefaultsExtra();
        }

        partial void InitializeDefaultsExtra();
        private protected override void SerializeChangesCore(BatchStreamWriter writer)
        {
            base.SerializeChangesCore(writer);
            writer.Write(_changedFieldsOfCompositionTarget);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.Root) == CompositionTargetChangedFields.Root)
                writer.WriteObject(_root?.Server!);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.IsEnabled) == CompositionTargetChangedFields.IsEnabled)
                writer.Write(_isEnabled);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.DebugOverlays) == CompositionTargetChangedFields.DebugOverlays)
                writer.Write(_debugOverlays);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.LastLayoutPassTiming) == CompositionTargetChangedFields.LastLayoutPassTiming)
                writer.Write(_lastLayoutPassTiming);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.Scaling) == CompositionTargetChangedFields.Scaling)
                writer.Write(_scaling);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.Size) == CompositionTargetChangedFields.Size)
                writer.Write(_size);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.TransparencyLevel) == CompositionTargetChangedFields.TransparencyLevel)
                writer.Write(_transparencyLevel);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.BackgroundColor) == CompositionTargetChangedFields.BackgroundColor)
                writer.Write(_backgroundColor);
            if ((_changedFieldsOfCompositionTarget & CompositionTargetChangedFields.PlatformSpecificSceneInfo) == CompositionTargetChangedFields.PlatformSpecificSceneInfo)
                writer.WriteObject(_platformSpecificSceneInfo);
            {
                _changedFieldsOfCompositionTarget = default;
            }
        }
    }
}