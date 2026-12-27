# Building and installing

[Português](pt-BR/COMPILAR.md)

## What is needed
- Windows 10 or later, with Visual Studio 2017 or 2019 (or its Build Tools) and the **Universal Windows Platform** workload.
- A Windows 10 SDK. The project asks for 15063; another one is chosen with `TargetPlatformVersion`, as below.
  This version was built with 16299.
- Optional: the .NET Framework 4.5 targeting pack, to build the small Discord helper used on the PC. Without it, keep
  `SkipDiscordBridge=true` as below and the helper which comes with the source is packed.
- Internet access for the first build (NuGet: `Microsoft.NETCore.UniversalWindowsPlatform` 5.1.0, `Win2D.uwp` 1.21.0).

The code is **C# 6**: the project also serves Visual Studio 2015. New `.cs` and `.xaml` files must be listed in
`YouTube.csproj`; what lies in `Assets` is included by itself.

## Command line
In a *Developer PowerShell for Visual Studio*, inside the `YouTube` folder:

```powershell
msbuild YouTube.csproj /restore /p:Configuration=Release /p:Platform=ARM /p:TargetPlatformVersion=10.0.16299.0 /p:AppxBundle=Never /p:AppxPackageSigningEnabled=false /p:SkipDiscordBridge=true "/p:SolutionDir=$((Resolve-Path ..).Path)\\"
```

Use `x64` or `x86` instead of `ARM` for a PC. The package appears in `YouTube\AppPackages`, not yet signed.

If the build stops with `MSB3644`, the 4.5 pack is missing: add `SkipDiscordBridge`.

Release builds go through .NET Native and take several minutes. With Visual Studio, open `YouTube.sln`, choose the
platform and use *Project > Store > Create App Packages*.

## Signing
The key which signed earlier packages is not part of the source, and never should be. Make one whose name is the same
as `Publisher` in `Package.appxmanifest`:

```powershell
$c = New-SelfSignedCertificate -Type Custom -Subject "CN=zemonkamin" -KeyUsage DigitalSignature -FriendlyName "YouTube UWP" -CertStoreLocation "Cert:\CurrentUser\My" -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
```

```powershell
Export-Certificate -Cert $c -FilePath YouTube.cer
```

```powershell
signtool sign /fd SHA256 /sha1 $c.Thumbprint AppPackages\path\to\package.appx
```

Raise `Version` in `Package.appxmanifest` for every package: Windows refuses a different package with the same number.

## One package for every platform
Build ARM, x64 and x86 as above, put the three unsigned `.appx` in one folder, and in the same PowerShell:

```powershell
makeappx bundle /d folder /p YouTube_x86_x64_arm.appxbundle /bv 4.0.0.1
```

The three packages and `/bv` must carry the same version. Sign the `.appxbundle` like a package. The files of
`Dependencies` are not part of it: a device which never had the app still needs them first.

## Installing on a phone
1. *Settings > Update & security > For developers*: turn on **Developer mode**.
2. Copy the `.appx`, the `.cer` and the folder `Dependencies` from the package to the phone.
3. On a first installation, open the three files of `Dependencies` (ARM), then the `.cer`.
4. Open the `.appx`. The phone often shows no progress; wait a minute or two.

Install **over** the existing app. Uninstalling erases the sign-ins and the downloads.
