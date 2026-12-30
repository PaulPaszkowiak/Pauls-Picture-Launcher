# Paul’s Picture Launcher · Beta

[Windows download](https://github.com/PaulPaszkowiak/Pauls-Picture-Launcher/releases/tag/launcher-v0.2.1) · [Paul’s Picture](https://paulspicture.com/)

This WPF launcher uses local sample products. The demo sign-in does not access a real account. Product installation, pause/resume, signed manifests, updates and repair use a local server.

## Build and run

PowerShell 7, Windows x64, .NET SDK 10.0.405, .NET runtimes 10.0.16 and Windows .NET Framework 4.8 are used for offline packaging. NuGet sources are disabled.

```powershell
./Windows/Build.ps1 0.2.1
./dist/0.2.1/PictureLauncher.exe
```

For offline testing, also build 0.2.0 and run Windows/Channel.ps1 without arguments. The resulting builds use an ephemeral test key. Do not distribute them as the official release. Windows/Audit.ps1 checks archive contents. Windows/Test.ps1 performs real installation, registry changes, update and removal. Only run it in a clean Windows test account.

For the product tests, build Probe and Tests in Release configuration from the repository root and run Tests/bin/Release/net10.0-windows/Checks.exe.

## Architecture

Desktop provides the WPF interface. Core includes the loopback service, temporary authentication, downloads and version activation. Probe hosts the sample products. Windows bundles the runtime, installs per user and checks update signatures. Tests and QA exercise the local release and presentation paths.

When enabled, launcher update checks contact GitHub. See Windows/Release-notes.md for installation and privacy details. Windows/ReleasePublic.xml contains only the public verification key. Never commit signing material, runtime data, personal files or logs.
