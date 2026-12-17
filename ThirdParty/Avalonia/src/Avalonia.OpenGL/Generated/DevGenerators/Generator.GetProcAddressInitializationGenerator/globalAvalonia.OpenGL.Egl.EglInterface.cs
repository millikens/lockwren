using System;
namespace Avalonia.OpenGL.Egl;
unsafe partial class EglInterface : IEglInterface
{
    delegate* unmanaged[Stdcall]<int>_addr_GetError;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyGetError();
    public  partial int GetError()
    {
        return _addr_GetError();
    }
    delegate* unmanaged[Stdcall]<nint,nint>_addr_GetDisplay;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyGetDisplay(nint a0);
    public  partial nint GetDisplay(nint @nativeDisplay)
    {
        return _addr_GetDisplay(@nativeDisplay);
    }
    delegate* unmanaged[Stdcall]<int,nint,int*,nint>_addr_GetPlatformDisplayExt;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyGetPlatformDisplayExt(int a0,nint a1,int* a2);
    public  partial nint GetPlatformDisplayExt(int @platform, nint @nativeDisplay, int[]? @attrs)
    {
        if (_addr_GetPlatformDisplayExt == null) throw new System.EntryPointNotFoundException("GetPlatformDisplayExt");
        fixed(int* @__p_attrs = attrs)
        return _addr_GetPlatformDisplayExt(@platform, @nativeDisplay, @__p_attrs);
    }
    public  bool IsGetPlatformDisplayExtAvailable => _addr_GetPlatformDisplayExt != null;
    delegate* unmanaged[Stdcall]<nint,int*,int*,int>_addr_Initialize;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyInitialize(nint a0,int* a1,int* a2);
    public  partial bool Initialize(nint @display, out int @major, out int @minor)
    {
        fixed(int* @__p_major = &major)
        fixed(int* @__p_minor = &minor)
        return _addr_Initialize(@display, @__p_major, @__p_minor) != 0;
    }
    delegate* unmanaged[Stdcall]<nint,void>_addr_Terminate;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate void __wasmDummyTerminate(nint a0);
    public  partial void Terminate(nint @display)
    {
        _addr_Terminate(@display);
    }
    delegate* unmanaged[Stdcall]<nint,nint>_addr_GetProcAddress;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyGetProcAddress(nint a0);
    public  partial nint GetProcAddress(nint @proc)
    {
        return _addr_GetProcAddress(@proc);
    }
    delegate* unmanaged[Stdcall]<int,int>_addr_BindApi;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyBindApi(int a0);
    public  partial bool BindApi(int @api)
    {
        return _addr_BindApi(@api) != 0;
    }
    delegate* unmanaged[Stdcall]<int>_addr_QueryApi;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyQueryApi();
    public  partial int QueryApi()
    {
        return _addr_QueryApi();
    }
    delegate* unmanaged[Stdcall]<nint,int*,nint*,int,int*,int>_addr_ChooseConfig;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyChooseConfig(nint a0,int* a1,nint* a2,int a3,int* a4);
    public  partial bool ChooseConfig(nint @display, int[] @attribs, out nint @surfaceConfig, int @numConfigs, out int @choosenConfig)
    {
        fixed(int* @__p_attribs = attribs)
        fixed(nint* @__p_surfaceConfig = &surfaceConfig)
        fixed(int* @__p_choosenConfig = &choosenConfig)
        return _addr_ChooseConfig(@display, @__p_attribs, @__p_surfaceConfig, @numConfigs, @__p_choosenConfig) != 0;
    }
    delegate* unmanaged[Stdcall]<nint,int*,nint*,int,int*,int>_addr_ChooseConfigs;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyChooseConfigs(nint a0,int* a1,nint* a2,int a3,int* a4);
    public  partial bool ChooseConfigs(nint @display, int[] @attribs, nint[]? @configs, int @configSize, out int @numConfigs)
    {
        fixed(int* @__p_attribs = attribs)
        fixed(nint* @__p_configs = configs)
        fixed(int* @__p_numConfigs = &numConfigs)
        return _addr_ChooseConfigs(@display, @__p_attribs, @__p_configs, @configSize, @__p_numConfigs) != 0;
    }
    delegate* unmanaged[Stdcall]<nint,nint,nint,int*,nint>_addr_CreateContext;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyCreateContext(nint a0,nint a1,nint a2,int* a3);
    public  partial nint CreateContext(nint @display, nint @config, nint @share, int[] @attrs)
    {
        fixed(int* @__p_attrs = attrs)
        return _addr_CreateContext(@display, @config, @share, @__p_attrs);
    }
    delegate* unmanaged[Stdcall]<nint,nint,int>_addr_DestroyContext;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyDestroyContext(nint a0,nint a1);
    public  partial bool DestroyContext(nint @display, nint @context)
    {
        return _addr_DestroyContext(@display, @context) != 0;
    }
    delegate* unmanaged[Stdcall]<nint,nint,int*,nint>_addr_CreatePBufferSurface;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyCreatePBufferSurface(nint a0,nint a1,int* a2);
    public  partial nint CreatePBufferSurface(nint @display, nint @config, int[]? @attrs)
    {
        fixed(int* @__p_attrs = attrs)
        return _addr_CreatePBufferSurface(@display, @config, @__p_attrs);
    }
    delegate* unmanaged[Stdcall]<nint,nint,nint,nint,int>_addr_MakeCurrent;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyMakeCurrent(nint a0,nint a1,nint a2,nint a3);
    public  partial bool MakeCurrent(nint @display, nint @draw, nint @read, nint @context)
    {
        return _addr_MakeCurrent(@display, @draw, @read, @context) != 0;
    }
    delegate* unmanaged[Stdcall]<nint>_addr_GetCurrentContext;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyGetCurrentContext();
    public  partial nint GetCurrentContext()
    {
        return _addr_GetCurrentContext();
    }
    delegate* unmanaged[Stdcall]<nint>_addr_GetCurrentDisplay;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyGetCurrentDisplay();
    public  partial nint GetCurrentDisplay()
    {
        return _addr_GetCurrentDisplay();
    }
    delegate* unmanaged[Stdcall]<int,nint>_addr_GetCurrentSurface;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyGetCurrentSurface(int a0);
    public  partial nint GetCurrentSurface(int @readDraw)
    {
        return _addr_GetCurrentSurface(@readDraw);
    }
    delegate* unmanaged[Stdcall]<nint,nint,void>_addr_DestroySurface;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate void __wasmDummyDestroySurface(nint a0,nint a1);
    public  partial void DestroySurface(nint @display, nint @surface)
    {
        _addr_DestroySurface(@display, @surface);
    }
    delegate* unmanaged[Stdcall]<nint,nint,void>_addr_SwapBuffers;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate void __wasmDummySwapBuffers(nint a0,nint a1);
    public  partial void SwapBuffers(nint @display, nint @surface)
    {
        _addr_SwapBuffers(@display, @surface);
    }
    delegate* unmanaged[Stdcall]<nint,nint,uint>_addr_SwapBuffersChecked;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate uint __wasmDummySwapBuffersChecked(nint a0,nint a1);
    internal  partial uint SwapBuffersChecked(nint @display, nint @surface)
    {
        return _addr_SwapBuffersChecked(@display, @surface);
    }
    delegate* unmanaged[Stdcall]<nint,nint,int,int*,uint>_addr_QuerySurface;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate uint __wasmDummyQuerySurface(nint a0,nint a1,int a2,int* a3);
    internal  partial uint QuerySurface(nint @display, nint @surface, int @attribute, out int @value)
    {
        fixed(int* @__p_value = &value)
        return _addr_QuerySurface(@display, @surface, @attribute, @__p_value);
    }
    delegate* unmanaged[Stdcall]<nint,nint,int*,int,uint>_addr_SetDamageRegionKhr;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate uint __wasmDummySetDamageRegionKhr(nint a0,nint a1,int* a2,int a3);
    internal  partial uint SetDamageRegionKhr(nint @display, nint @surface, int[] @rects, int @count)
    {
        if (_addr_SetDamageRegionKhr == null) throw new System.EntryPointNotFoundException("SetDamageRegionKhr");
        fixed(int* @__p_rects = rects)
        return _addr_SetDamageRegionKhr(@display, @surface, @__p_rects, @count);
    }
    internal  bool IsSetDamageRegionKhrAvailable => _addr_SetDamageRegionKhr != null;
    delegate* unmanaged[Stdcall]<nint,nint,int*,int,uint>_addr_SwapBuffersWithDamageKhr;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate uint __wasmDummySwapBuffersWithDamageKhr(nint a0,nint a1,int* a2,int a3);
    internal  partial uint SwapBuffersWithDamageKhr(nint @display, nint @surface, int[] @rects, int @count)
    {
        if (_addr_SwapBuffersWithDamageKhr == null) throw new System.EntryPointNotFoundException("SwapBuffersWithDamageKhr");
        fixed(int* @__p_rects = rects)
        return _addr_SwapBuffersWithDamageKhr(@display, @surface, @__p_rects, @count);
    }
    internal  bool IsSwapBuffersWithDamageKhrAvailable => _addr_SwapBuffersWithDamageKhr != null;
    delegate* unmanaged[Stdcall]<nint,nint,int*,int,uint>_addr_SwapBuffersWithDamageExt;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate uint __wasmDummySwapBuffersWithDamageExt(nint a0,nint a1,int* a2,int a3);
    internal  partial uint SwapBuffersWithDamageExt(nint @display, nint @surface, int[] @rects, int @count)
    {
        if (_addr_SwapBuffersWithDamageExt == null) throw new System.EntryPointNotFoundException("SwapBuffersWithDamageExt");
        fixed(int* @__p_rects = rects)
        return _addr_SwapBuffersWithDamageExt(@display, @surface, @__p_rects, @count);
    }
    internal  bool IsSwapBuffersWithDamageExtAvailable => _addr_SwapBuffersWithDamageExt != null;
    delegate* unmanaged[Stdcall]<nint,int,int>_addr_SwapInterval;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummySwapInterval(nint a0,int a1);
    public  partial bool SwapInterval(nint @display, int @interval)
    {
        return _addr_SwapInterval(@display, @interval) != 0;
    }
    delegate* unmanaged[Stdcall]<nint,nint,nint,int*,nint>_addr_CreateWindowSurface;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyCreateWindowSurface(nint a0,nint a1,nint a2,int* a3);
    public  partial nint CreateWindowSurface(nint @display, nint @config, nint @window, int[]? @attrs)
    {
        fixed(int* @__p_attrs = attrs)
        return _addr_CreateWindowSurface(@display, @config, @window, @__p_attrs);
    }
    delegate* unmanaged[Stdcall]<nint,nint,int,int>_addr_BindTexImage;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyBindTexImage(nint a0,nint a1,int a2);
    public  partial int BindTexImage(nint @display, nint @surface, int @buffer)
    {
        return _addr_BindTexImage(@display, @surface, @buffer);
    }
    delegate* unmanaged[Stdcall]<nint,nint,int,int*,int>_addr_GetConfigAttrib;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyGetConfigAttrib(nint a0,nint a1,int a2,int* a3);
    public  partial bool GetConfigAttrib(nint @display, nint @config, int @attr, out int @rv)
    {
        fixed(int* @__p_rv = &rv)
        return _addr_GetConfigAttrib(@display, @config, @attr, @__p_rv) != 0;
    }
    delegate* unmanaged[Stdcall]<int>_addr_WaitGL;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyWaitGL();
    public  partial bool WaitGL()
    {
        return _addr_WaitGL() != 0;
    }
    delegate* unmanaged[Stdcall]<int>_addr_WaitClient;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyWaitClient();
    public  partial bool WaitClient()
    {
        return _addr_WaitClient() != 0;
    }
    delegate* unmanaged[Stdcall]<int,int>_addr_WaitNative;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyWaitNative(int a0);
    public  partial bool WaitNative(int @engine)
    {
        return _addr_WaitNative(@engine) != 0;
    }
    delegate* unmanaged[Stdcall]<nint,int,nint>_addr_QueryStringNative;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyQueryStringNative(nint a0,int a1);
    public  partial nint QueryStringNative(nint @display, int @i)
    {
        return _addr_QueryStringNative(@display, @i);
    }
    delegate* unmanaged[Stdcall]<nint,int,nint,nint,int*,nint>_addr_CreatePbufferFromClientBuffer;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyCreatePbufferFromClientBuffer(nint a0,int a1,nint a2,nint a3,int* a4);
    public  partial nint CreatePbufferFromClientBuffer(nint @display, int @buftype, nint @buffer, nint @config, int[]? @attrib_list)
    {
        fixed(int* @__p_attrib_list = attrib_list)
        return _addr_CreatePbufferFromClientBuffer(@display, @buftype, @buffer, @config, @__p_attrib_list);
    }
    delegate* unmanaged[Stdcall]<nint,int,nint,nint,int*,nint>_addr_CreatePbufferFromClientBufferPtr;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyCreatePbufferFromClientBufferPtr(nint a0,int a1,nint a2,nint a3,int* a4);
    public  partial nint CreatePbufferFromClientBufferPtr(nint @display, int @buftype, nint @buffer, nint @config, int* @attrib_list)
    {
        return _addr_CreatePbufferFromClientBufferPtr(@display, @buftype, @buffer, @config, @attrib_list);
    }
    delegate* unmanaged[Stdcall]<nint,int,nint*,int>_addr_QueryDisplayAttribExt;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyQueryDisplayAttribExt(nint a0,int a1,nint* a2);
    public  partial bool QueryDisplayAttribExt(nint @display, int @attr, out nint @res)
    {
        if (_addr_QueryDisplayAttribExt == null) throw new System.EntryPointNotFoundException("QueryDisplayAttribExt");
        fixed(nint* @__p_res = &res)
        return _addr_QueryDisplayAttribExt(@display, @attr, @__p_res) != 0;
    }
    public  bool IsQueryDisplayAttribExtAvailable => _addr_QueryDisplayAttribExt != null;
    delegate* unmanaged[Stdcall]<nint,int,nint*,int>_addr_QueryDeviceAttribExt;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyQueryDeviceAttribExt(nint a0,int a1,nint* a2);
    public  partial bool QueryDeviceAttribExt(nint @display, int @attr, out nint @res)
    {
        if (_addr_QueryDeviceAttribExt == null) throw new System.EntryPointNotFoundException("QueryDeviceAttribExt");
        fixed(nint* @__p_res = &res)
        return _addr_QueryDeviceAttribExt(@display, @attr, @__p_res) != 0;
    }
    public  bool IsQueryDeviceAttribExtAvailable => _addr_QueryDeviceAttribExt != null;
    delegate* unmanaged[Stdcall]<nint,nint,int,nint,int*,nint>_addr_CreateImageKHR;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate nint __wasmDummyCreateImageKHR(nint a0,nint a1,int a2,nint a3,int* a4);
    public  partial nint CreateImageKHR(nint @display, nint @context, int @target, nint @clientBuffer, int[] @attribs)
    {
        if (_addr_CreateImageKHR == null) throw new System.EntryPointNotFoundException("CreateImageKHR");
        fixed(int* @__p_attribs = attribs)
        return _addr_CreateImageKHR(@display, @context, @target, @clientBuffer, @__p_attribs);
    }
    public  bool IsCreateImageKHRAvailable => _addr_CreateImageKHR != null;
    delegate* unmanaged[Stdcall]<nint,nint,int>_addr_DestroyImageKHR;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyDestroyImageKHR(nint a0,nint a1);
    public  partial bool DestroyImageKHR(nint @display, nint @image)
    {
        if (_addr_DestroyImageKHR == null) throw new System.EntryPointNotFoundException("DestroyImageKHR");
        return _addr_DestroyImageKHR(@display, @image) != 0;
    }
    public  bool IsDestroyImageKHRAvailable => _addr_DestroyImageKHR != null;
    delegate* unmanaged[Stdcall]<nint,int,int*,int*,int>_addr_QueryDmaBufFormatsEXT;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyQueryDmaBufFormatsEXT(nint a0,int a1,int* a2,int* a3);
    public  partial bool QueryDmaBufFormatsEXT(nint @display, int @maxFormats, int* @formats, out int @numFormats)
    {
        if (_addr_QueryDmaBufFormatsEXT == null) throw new System.EntryPointNotFoundException("QueryDmaBufFormatsEXT");
        fixed(int* @__p_numFormats = &numFormats)
        return _addr_QueryDmaBufFormatsEXT(@display, @maxFormats, @formats, @__p_numFormats) != 0;
    }
    public  bool IsQueryDmaBufFormatsEXTAvailable => _addr_QueryDmaBufFormatsEXT != null;
    delegate* unmanaged[Stdcall]<nint,int,int,ulong*,bool*,int*,int>_addr_QueryDmaBufModifiersEXT;
    [global::System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute(global::System.Runtime.InteropServices.CallingConvention.Cdecl)]
    internal delegate int __wasmDummyQueryDmaBufModifiersEXT(nint a0,int a1,int a2,ulong* a3,bool* a4,int* a5);
    public  partial bool QueryDmaBufModifiersEXT(nint @display, int @format, int @maxModifiers, ulong* @modifiers, bool* @externalOnly, out int @numModifiers)
    {
        if (_addr_QueryDmaBufModifiersEXT == null) throw new System.EntryPointNotFoundException("QueryDmaBufModifiersEXT");
        fixed(int* @__p_numModifiers = &numModifiers)
        return _addr_QueryDmaBufModifiersEXT(@display, @format, @maxModifiers, @modifiers, @externalOnly, @__p_numModifiers) != 0;
    }
    public  bool IsQueryDmaBufModifiersEXTAvailable => _addr_QueryDmaBufModifiersEXT != null;
    void Initialize(Func<string, IntPtr> getProcAddress)
    {
        var addr = IntPtr.Zero;
        // Initializing GetError
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetError");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetError");
        _addr_GetError = (delegate* unmanaged[Stdcall]<int>)addr;
        // Initializing GetDisplay
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetDisplay");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetDisplay");
        _addr_GetDisplay = (delegate* unmanaged[Stdcall]<nint,nint>)addr;
        // Initializing GetPlatformDisplayExt
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetPlatformDisplayEXT");
        _addr_GetPlatformDisplayExt = (delegate* unmanaged[Stdcall]<int,nint,int*,nint>)addr;
        // Initializing Initialize
        addr = IntPtr.Zero;
        addr = getProcAddress("eglInitialize");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_Initialize");
        _addr_Initialize = (delegate* unmanaged[Stdcall]<nint,int*,int*,int>)addr;
        // Initializing Terminate
        addr = IntPtr.Zero;
        addr = getProcAddress("eglTerminate");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_Terminate");
        _addr_Terminate = (delegate* unmanaged[Stdcall]<nint,void>)addr;
        // Initializing GetProcAddress
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetProcAddress");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetProcAddress");
        _addr_GetProcAddress = (delegate* unmanaged[Stdcall]<nint,nint>)addr;
        // Initializing BindApi
        addr = IntPtr.Zero;
        addr = getProcAddress("eglBindAPI");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_BindApi");
        _addr_BindApi = (delegate* unmanaged[Stdcall]<int,int>)addr;
        // Initializing QueryApi
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQueryAPI");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_QueryApi");
        _addr_QueryApi = (delegate* unmanaged[Stdcall]<int>)addr;
        // Initializing ChooseConfig
        addr = IntPtr.Zero;
        addr = getProcAddress("eglChooseConfig");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_ChooseConfig");
        _addr_ChooseConfig = (delegate* unmanaged[Stdcall]<nint,int*,nint*,int,int*,int>)addr;
        // Initializing ChooseConfigs
        addr = IntPtr.Zero;
        addr = getProcAddress("eglChooseConfig");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_ChooseConfigs");
        _addr_ChooseConfigs = (delegate* unmanaged[Stdcall]<nint,int*,nint*,int,int*,int>)addr;
        // Initializing CreateContext
        addr = IntPtr.Zero;
        addr = getProcAddress("eglCreateContext");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_CreateContext");
        _addr_CreateContext = (delegate* unmanaged[Stdcall]<nint,nint,nint,int*,nint>)addr;
        // Initializing DestroyContext
        addr = IntPtr.Zero;
        addr = getProcAddress("eglDestroyContext");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_DestroyContext");
        _addr_DestroyContext = (delegate* unmanaged[Stdcall]<nint,nint,int>)addr;
        // Initializing CreatePBufferSurface
        addr = IntPtr.Zero;
        addr = getProcAddress("eglCreatePbufferSurface");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_CreatePBufferSurface");
        _addr_CreatePBufferSurface = (delegate* unmanaged[Stdcall]<nint,nint,int*,nint>)addr;
        // Initializing MakeCurrent
        addr = IntPtr.Zero;
        addr = getProcAddress("eglMakeCurrent");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_MakeCurrent");
        _addr_MakeCurrent = (delegate* unmanaged[Stdcall]<nint,nint,nint,nint,int>)addr;
        // Initializing GetCurrentContext
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetCurrentContext");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetCurrentContext");
        _addr_GetCurrentContext = (delegate* unmanaged[Stdcall]<nint>)addr;
        // Initializing GetCurrentDisplay
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetCurrentDisplay");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetCurrentDisplay");
        _addr_GetCurrentDisplay = (delegate* unmanaged[Stdcall]<nint>)addr;
        // Initializing GetCurrentSurface
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetCurrentSurface");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetCurrentSurface");
        _addr_GetCurrentSurface = (delegate* unmanaged[Stdcall]<int,nint>)addr;
        // Initializing DestroySurface
        addr = IntPtr.Zero;
        addr = getProcAddress("eglDestroySurface");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_DestroySurface");
        _addr_DestroySurface = (delegate* unmanaged[Stdcall]<nint,nint,void>)addr;
        // Initializing SwapBuffers
        addr = IntPtr.Zero;
        addr = getProcAddress("eglSwapBuffers");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_SwapBuffers");
        _addr_SwapBuffers = (delegate* unmanaged[Stdcall]<nint,nint,void>)addr;
        // Initializing SwapBuffersChecked
        addr = IntPtr.Zero;
        addr = getProcAddress("eglSwapBuffers");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_SwapBuffersChecked");
        _addr_SwapBuffersChecked = (delegate* unmanaged[Stdcall]<nint,nint,uint>)addr;
        // Initializing QuerySurface
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQuerySurface");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_QuerySurface");
        _addr_QuerySurface = (delegate* unmanaged[Stdcall]<nint,nint,int,int*,uint>)addr;
        // Initializing SetDamageRegionKhr
        addr = IntPtr.Zero;
        addr = getProcAddress("eglSetDamageRegionKHR");
        _addr_SetDamageRegionKhr = (delegate* unmanaged[Stdcall]<nint,nint,int*,int,uint>)addr;
        // Initializing SwapBuffersWithDamageKhr
        addr = IntPtr.Zero;
        addr = getProcAddress("eglSwapBuffersWithDamageKHR");
        _addr_SwapBuffersWithDamageKhr = (delegate* unmanaged[Stdcall]<nint,nint,int*,int,uint>)addr;
        // Initializing SwapBuffersWithDamageExt
        addr = IntPtr.Zero;
        addr = getProcAddress("eglSwapBuffersWithDamageEXT");
        _addr_SwapBuffersWithDamageExt = (delegate* unmanaged[Stdcall]<nint,nint,int*,int,uint>)addr;
        // Initializing SwapInterval
        addr = IntPtr.Zero;
        addr = getProcAddress("eglSwapInterval");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_SwapInterval");
        _addr_SwapInterval = (delegate* unmanaged[Stdcall]<nint,int,int>)addr;
        // Initializing CreateWindowSurface
        addr = IntPtr.Zero;
        addr = getProcAddress("eglCreateWindowSurface");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_CreateWindowSurface");
        _addr_CreateWindowSurface = (delegate* unmanaged[Stdcall]<nint,nint,nint,int*,nint>)addr;
        // Initializing BindTexImage
        addr = IntPtr.Zero;
        addr = getProcAddress("eglBindTexImage");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_BindTexImage");
        _addr_BindTexImage = (delegate* unmanaged[Stdcall]<nint,nint,int,int>)addr;
        // Initializing GetConfigAttrib
        addr = IntPtr.Zero;
        addr = getProcAddress("eglGetConfigAttrib");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_GetConfigAttrib");
        _addr_GetConfigAttrib = (delegate* unmanaged[Stdcall]<nint,nint,int,int*,int>)addr;
        // Initializing WaitGL
        addr = IntPtr.Zero;
        addr = getProcAddress("eglWaitGL");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_WaitGL");
        _addr_WaitGL = (delegate* unmanaged[Stdcall]<int>)addr;
        // Initializing WaitClient
        addr = IntPtr.Zero;
        addr = getProcAddress("eglWaitClient");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_WaitClient");
        _addr_WaitClient = (delegate* unmanaged[Stdcall]<int>)addr;
        // Initializing WaitNative
        addr = IntPtr.Zero;
        addr = getProcAddress("eglWaitNative");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_WaitNative");
        _addr_WaitNative = (delegate* unmanaged[Stdcall]<int,int>)addr;
        // Initializing QueryStringNative
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQueryString");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_QueryStringNative");
        _addr_QueryStringNative = (delegate* unmanaged[Stdcall]<nint,int,nint>)addr;
        // Initializing CreatePbufferFromClientBuffer
        addr = IntPtr.Zero;
        addr = getProcAddress("eglCreatePbufferFromClientBuffer");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_CreatePbufferFromClientBuffer");
        _addr_CreatePbufferFromClientBuffer = (delegate* unmanaged[Stdcall]<nint,int,nint,nint,int*,nint>)addr;
        // Initializing CreatePbufferFromClientBufferPtr
        addr = IntPtr.Zero;
        addr = getProcAddress("eglCreatePbufferFromClientBuffer");
        if (addr == IntPtr.Zero) throw new System.EntryPointNotFoundException("_addr_CreatePbufferFromClientBufferPtr");
        _addr_CreatePbufferFromClientBufferPtr = (delegate* unmanaged[Stdcall]<nint,int,nint,nint,int*,nint>)addr;
        // Initializing QueryDisplayAttribExt
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQueryDisplayAttribEXT");
        _addr_QueryDisplayAttribExt = (delegate* unmanaged[Stdcall]<nint,int,nint*,int>)addr;
        // Initializing QueryDeviceAttribExt
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQueryDeviceAttribEXT");
        _addr_QueryDeviceAttribExt = (delegate* unmanaged[Stdcall]<nint,int,nint*,int>)addr;
        // Initializing CreateImageKHR
        addr = IntPtr.Zero;
        addr = getProcAddress("eglCreateImageKHR");
        _addr_CreateImageKHR = (delegate* unmanaged[Stdcall]<nint,nint,int,nint,int*,nint>)addr;
        // Initializing DestroyImageKHR
        addr = IntPtr.Zero;
        addr = getProcAddress("eglDestroyImageKHR");
        _addr_DestroyImageKHR = (delegate* unmanaged[Stdcall]<nint,nint,int>)addr;
        // Initializing QueryDmaBufFormatsEXT
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQueryDmaBufFormatsEXT");
        _addr_QueryDmaBufFormatsEXT = (delegate* unmanaged[Stdcall]<nint,int,int*,int*,int>)addr;
        // Initializing QueryDmaBufModifiersEXT
        addr = IntPtr.Zero;
        addr = getProcAddress("eglQueryDmaBufModifiersEXT");
        _addr_QueryDmaBufModifiersEXT = (delegate* unmanaged[Stdcall]<nint,int,int,ulong*,bool*,int*,int>)addr;
}
}
internal unsafe interface IEglInterface
{
    int GetError();
    uint SwapBuffersChecked(nint @display, nint @surface);
    uint QuerySurface(nint @display, nint @surface, int @attribute, out int @value);
    uint SetDamageRegionKhr(nint @display, nint @surface, int[] @rects, int @count);
    uint SwapBuffersWithDamageKhr(nint @display, nint @surface, int[] @rects, int @count);
    uint SwapBuffersWithDamageExt(nint @display, nint @surface, int[] @rects, int @count);
}
unsafe partial class EglInterface
{
    int IEglInterface.GetError() => GetError();
    uint IEglInterface.SwapBuffersChecked(nint @display, nint @surface) => SwapBuffersChecked(@display, @surface);
    uint IEglInterface.QuerySurface(nint @display, nint @surface, int @attribute, out int @value) => QuerySurface(@display, @surface, @attribute, out @value);
    uint IEglInterface.SetDamageRegionKhr(nint @display, nint @surface, int[] @rects, int @count) => SetDamageRegionKhr(@display, @surface, @rects, @count);
    uint IEglInterface.SwapBuffersWithDamageKhr(nint @display, nint @surface, int[] @rects, int @count) => SwapBuffersWithDamageKhr(@display, @surface, @rects, @count);
    uint IEglInterface.SwapBuffersWithDamageExt(nint @display, nint @surface, int[] @rects, int @count) => SwapBuffersWithDamageExt(@display, @surface, @rects, @count);
}
