# Paul’s Picture Launcher 0.2.1 Beta

This build fixes TLS negotiation for automatic updates. If you have 0.2.0, run this installer once to update the bootstrapper.

Test the launcher with three sample products on Windows x64. No Paul’s Picture account is required. The demo sign-in and product downloads run on your computer. There are no commercial products or real game services in this preview.

## Installation

Download Setup.exe and compare its SHA-256 with Setup.sha256 before running it. The installer does not have a Windows publisher certificate. Do not ignore a security alert or disable Windows protections.

Setup installs the launcher for your Windows account and includes the Microsoft .NET runtime. It adds a Start menu entry and offers a desktop shortcut. You can uninstall it from Windows Settings under Apps. Product data and preferences are retained.

## What to try

- Install Project Aurora, pause a download and resume it.
- Try Project Summit with the simulated sign-in. Never enter real credentials.
- Inspect an image locally with Picture Tools.
- Use Settings to simulate a new product release and test updates and file repair.

Optional automatic launcher updates contact GitHub at startup. The launcher checks the signature and package digest before updating. Run Setup.exe again to change this option. The in-app update simulation applies to the sample products only.

Tested on Windows 10 x64. Windows 11 hardware validation is pending.
