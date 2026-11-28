# WinMiniPrint

An experimental WPF rewrite of the Windows Zoemini print utility, based on [m4mmon/canon_zoemini2](https://github.com/m4mmon/canon_zoemini2), the original GitHub project. The window layout, controls, theme, and preview frame are declared in **WinMiniPrint/MainWindow.xaml** so they remain editable in Visual Studio's WPF designer. The code-behind handles events and image transforms; it does not construct the interface at runtime. By: **VexThatProtogen**.

The app includes:

- A Windows Bluetooth picker filtered to Canon Mini Printer, PV223, and Ivy 2 devices.
- Manual Bluetooth address entry and printer status checks.
- Photo loading, rotation, 0.25×–3× zoom, drag-to-position, axis snap, fit/fill, and print enhancement. Scale and rotation stay centered on the print frame.
- The PV-223 command framing, status, and JPEG print sequence ported from the Python project.
- The MIT license is available from the **License** button and in the repository's **LICENSE** file.

## Build

Requires the .NET 10 SDK and Windows Desktop targeting pack. Run:

    dotnet build .\WinMiniPrint\WinMiniPrint.csproj

## Publish one framework-dependent EXE

The **win-x64-framework-dependent** profile bundles the app and its dependencies into one EXE, while relying on the computer to have the matching .NET 10 Desktop Runtime installed. Run:

    dotnet publish .\WinMiniPrint\WinMiniPrint.csproj -c Release -p:PublishProfile=win-x64-framework-dependent

The output is under **WinMiniPrint\bin\Publish\win-x64-framework-dependent**. No third-party NuGet packages are currently used.

## Notes

- Pair the printer in **Windows Settings → Bluetooth & devices** before connecting.
- The native device picker selects a printer; Windows Settings handles pairing.
- Printing to a physical printer has not yet been verified from this C# rewrite.
