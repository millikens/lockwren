# Lockwren for Android (test version)

An early test of Lockwren on a phone. The screens are Android's own controls,
so nothing comes from NuGet. KeePassLib and the services in `Shared.props` are
the same source files the desktop app uses.

- `Core/`: everything that doesn't need a phone. `../Lockwren.Android.Tests` tests it.
- No internet permission, on purpose. Files are opened through the app that
  keeps them (Google Drive, OneDrive, the phone's own storage).
- Lockwren works on an encrypted copy in its own folder. A save goes there
  first and then to the user's file, so a failed upload loses nothing.
- `CopyNotice.cs`: buttons in a notification that copy from the entry that was open,
  for apps autofill doesn't work in. Off until turned on in Settings.

## Building

Needs the .NET 11 SDK with `dotnet workload install android`, a JDK 21 and the
Android SDK (platform 37, build-tools 37):

    dotnet build Lockwren.Android -c Release -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk>
    dotnet run -c Release --project Lockwren.Android.Tests

## Before a release

- Sign with a key of its own (this one is signed with a debug key), and use a final application ID.
- Bring the list of browsers and who signed them (`Core/Browsers.cs`) up to date.
- Translate the phone's texts; `Tools/Lockwren.Strings` doesn't look here yet.
- Look again at field references (`Core/FieldRefs.cs`) in a security review: an entry in a
  file someone else gave you can name a password in the same file. KeePass does this too.
- Try the passkeys (`Passkeys.cs`) on phones from several makers. The names Android's
  own library uses are written out there, since the library itself comes from NuGet.
- A database's *AutoOpen* entries are followed by file name, among the files already
  opened on the phone: Android has no paths to look for them by.
