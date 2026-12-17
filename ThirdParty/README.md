# Third-party code bundled with KeePass (Avalonia UI)

The cross-platform UI (`KeePassAvalonia`) is built on the Avalonia UI toolkit.
Like the original KeePass, the solution uses **no NuGet packages**. Every
library is built here from source, except for a few prebuilt native graphics
libraries (listed below with checksums). Code that could send or receive data
over a network has been removed from the bundled toolkit.

To check this, build with an empty package cache and no package sources. It
succeeds and downloads nothing:

```powershell
$env:NUGET_PACKAGES = "$env:TEMP\empty-pkgs"
dotnet build KeePassAvalonia\KeePassAvalonia.csproj -c Release -p:RestoreSources="$env:TEMP\empty-feed"
```

Requirements: the .NET 11 SDK. The XAML compiler and the code generator are
built against the MSBuild and Roslyn assemblies that ship inside the SDK.

## What is here

| Folder | Upstream | Version / commit | Licence |
|---|---|---|---|
| `Avalonia/` | github.com/AvaloniaUI/Avalonia | 12.2.2, `544998ee` | MIT (`Avalonia/licence.md`) |
| `Avalonia/external/XamlX/` | github.com/kekekeks/XamlX | `f28a1415` (submodule) | MIT (`LICENSE`) |
| `Avalonia/external/Avalonia.DBus/` | github.com/AvaloniaUI/Avalonia.DBus | `cada3ec` (submodule) | MIT (`LICENSE.md`) |
| `SkiaSharp/binding/` (SkiaSharp, HarfBuzzSharp) | github.com/mono/SkiaSharp | v3.119.4, `f568ac94` | MIT (`SkiaSharp/LICENSE.md`) |
| `Tmds.DBus/` (Tmds.DBus.Protocol) | github.com/tmds/Tmds.DBus | 0.94.1, `b4a7fed0` | MIT (`Tmds.DBus/COPYING`) |
| `MicroCom/` (MicroCom.Runtime) | github.com/kekekeks/MicroCom | 0.11.7, `cd2fa3c` | MIT (`MicroCom/LICENSE`) |
| `Mono.Cecil/` (+ Mono.Cecil.Rocks) | github.com/jbevain/cecil | 0.11.6, `5de7d8cb` | MIT (`Mono.Cecil/LICENSE.txt`) |
| `Native/` | prebuilt, see below | | see `Native/licenses/` |

Only the projects the app needs were copied. Tests, samples, the IDE
designer/previewer, browser/mobile back ends and packaging were left out.
From `Markup/Avalonia.Markup.Xaml.Loader`, the runtime XAML loader, only
`CompilerExtensions/` is kept, because the XAML compiler compiles those files in.
Mono.Cecil is used only at build time, by the XAML compiler; it is not shipped
with the app.

Everything is MIT, BSD or similar, which is compatible with KeePass's GPL
(version 2 or later) as long as the notices are kept. These files keep them.
One detail: the prebuilt Skia library also contains small parts under the
Apache License 2.0, such as `piex`, a raw-photo preview reader; the full list is
in `Native/licenses/SkiaSharp-native-THIRD-PARTY-NOTICES.txt`. Apache 2.0 is
compatible with GPL version 3, so the KeePass application as distributed is
under GPL v3 (which KeePass's "or later" allows). The same applied when these
binaries came from NuGet.

## Removed: network code

* **Avalonia.BuildServices**: an MSBuild task that sent anonymous build
  statistics to AvaloniaUI over HTTPS at build time. It is no longer referenced,
  and the `UsedAvaloniaProducts` property that fed it has been removed.
  `AVALONIA_TELEMETRY_OPTOUT` is no longer needed.
* **Avalonia.Remote.Protocol** and **Avalonia.DesignerSupport**: the IDE
  previewer's link (TCP sockets and an HTTP preview server), plus the
  `Avalonia.Controls/Remote/` server code that used it. Removed, as are the
  `AvaloniaFilePreview` target, which started the previewer, and the
  previewer path properties.
* **Tmds.DBus.Protocol**: D-Bus is used only on Linux, to talk to the local
  desktop (menus, input methods, file dialogs, settings) over a Unix socket.
  Support for D-Bus addresses of type `tcp`, a bus on another machine, has
  been removed (`InnerConnection.cs`, `AddressReader.cs`). Avalonia's own
  `Avalonia.DBus` (accessibility on Linux) only ever used Unix sockets.

No remaining bundled source creates a network socket, HTTP client or DNS
lookup. The only other socket code is the Unix-domain sockets for the local
D-Bus. You can check this with a search for `HttpClient`, `TcpClient`,
`WebRequest`, `Dns.` and `new Socket(`. The prebuilt native libraries do not
import any Windows networking library (`ws2_32`, `winhttp`, `wininet`).

## Other changes from upstream

Build plumbing (no behaviour change):

* Single target framework `net11.0`. Upstream builds several, which would
  need reference packs from NuGet.
* Package references replaced with project references to the folders above,
  and with SDK-provided `Microsoft.Build.Framework` / `Microsoft.CodeAnalysis`
  for the build-time projects (`Avalonia.Build.Tasks`, `Avalonia.Generators`).
* Analyzers, Source Link, trimming-analysis packages and NuGet packing removed.
  Upstream's warnings-as-errors is off, because the newer compiler reports
  extra warnings in unmodified upstream code.
* **Generated code is checked in.** Avalonia uses several source generators
  that come as NuGet packages or as in-repo tools: DevGenerators,
  MicroCom.CodeGenerator, Microsoft.Windows.CsWin32, Tmds.DBus.Generator and
  Avalonia.DBus.Generators. Their output for this exact version was captured
  once, from a reference build of upstream 12.2.2, and is in each project's
  `Generated/` folder. The inputs (`*.idl`, `DBusXml/*.xml`,
  `NativeMethods.txt`) stay alongside for reference. The .NET SDK's own
  interop generators (`LibraryImport`, `GeneratedComInterface`) still run
  normally.
* Avalonia's XAML compiler runs in a separate MSBuild task host
  (`TaskFactory="TaskHostFactory"`), so the copy built from source is never
  left locked between builds.
* `Avalonia.Native` (macOS) uses the prebuilt `libAvaloniaNative.dylib`
  instead of building the Xcode project.
* SkiaSharp: `Properties/VersionConstants.cs` added. Upstream generates it at
  build time from `scripts/VERSIONS.txt`.
* Mono.Cecil: `Mono.Cecil.Rocks` (upstream `rocks/`, normally a separate
  assembly) is compiled into `Mono.Cecil`, without its `AssemblyInfo.cs`.

Source changes needed by the newer SDK (no behaviour change):

* `Avalonia.Skia`: `DrawingContextImpl.cs`, `SurfaceRenderTarget.cs` and
  `TransformedGeometryImpl.cs` call `SetMatrix(in …)` / `Transform(in …)`.
  The by-value overloads are marked obsolete-as-error in SkiaSharp's source;
  NuGet's reference assembly hides them, so upstream never sees the error.
  Same native call.
* `Avalonia.Win32.Automation/Interop/ITextRangeProvider.cs`:
  `ComInterfaceOptions.ComObjectWrapper` added. The .NET 11 COM source
  generator requires it, because UI Automation passes text ranges back into
  this interface (SYSLIB1051).

Every C# source change carries a `KeePass fork` comment. The project-file
changes are the ones described above.

## How the app uses it

`KeePassAvalonia.csproj` imports `Avalonia.App.props` at the top and
`Avalonia.App.targets` at the bottom. These replace the Avalonia NuGet
packages. They:

* reference `Avalonia.Desktop` and `Avalonia.Themes.Fluent`;
* build the XAML compiler and the `x:Name` code generator;
* copy the native libraries for the target platform next to the app. That is
  the building machine's platform, or the one given with
  `dotnet publish -r <rid>`: `win-x64`, `win-arm64`, `linux-x64`,
  `linux-arm64`, `osx-x64` or `osx-arm64`.

## Prebuilt native libraries (`Native/`)

These are native C/C++ libraries. Building them needs Google's and
Microsoft's toolchains (gn/ninja, Xcode, etc.), so they are taken unmodified
from the official packages. SHA-256 checksums are in `Native/SHA256SUMS.txt`.
The Windows files carry valid Authenticode signatures from Microsoft
Corporation (Skia, HarfBuzz) and AvaloniaUI OÜ (ANGLE).

| File | From package | Source |
|---|---|---|
| `libSkiaSharp` (win-x64/arm64, linux-x64/arm64, osx) | SkiaSharp.NativeAssets.* 3.119.4 | Skia m119 via mono/SkiaSharp |
| `libHarfBuzzSharp` (same platforms) | HarfBuzzSharp.NativeAssets.* 8.3.1.3 | HarfBuzz 8.3.1 via mono/SkiaSharp |
| `av_libglesv2.dll` (win-x64/arm64) | Avalonia.Angle.Windows.Natives 2.1.27548.20260419 | github.com/AvaloniaUI/angle `1c898059` |
| `libAvaloniaNative.dylib` (osx) | Avalonia.Native 12.2.2 | `native/Avalonia.Native` in the Avalonia repo |

Every native function that the bundled SkiaSharp and HarfBuzzSharp bindings
call is present in each of these libraries (checked: 847 and 311 functions).

## Updating

1. Check out the new upstream tags.
2. Run a normal NuGet-based build of upstream once with
   `-p:EmitCompilerGeneratedFiles=true`, and copy the generator output into
   the `Generated/` folders.
3. Re-apply the changes above. Search for `KeePass fork`.
4. Replace `Native/` from the matching packages and regenerate
   `SHA256SUMS.txt`.
