<img src=".github/icon.png" width="96" alt="SieveSwipe icon">

# SieveSwipe

[![Release](https://img.shields.io/github/v/release/DHIRAJ-J-S/SieveSwipe?label=release&logo=github)](https://github.com/DHIRAJ-J-S/SieveSwipe/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/DHIRAJ-J-S/SieveSwipe/release.yml?branch=main&label=build)](https://github.com/DHIRAJ-J-S/SieveSwipe/actions/workflows/release.yml)
[![Downloads](https://img.shields.io/github/downloads/DHIRAJ-J-S/SieveSwipe/total?label=downloads)](https://github.com/DHIRAJ-J-S/SieveSwipe/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows 10 1809 or later](https://img.shields.io/badge/Windows-10%201809%2B-0078D4)
![Linux x64](https://img.shields.io/badge/Linux-x64-FCC624?logo=linux&logoColor=black)

A Windows and Linux app for sorting through a messy folder. It shows you one file at a time. Swipe right to keep it, left to delete it, up to skip it. Nothing is deleted until you confirm at the end, and then it goes to the Recycle Bin or Trash.

You can stop partway, save your selections and continue later.

Made with WinUI 3 on Windows and Avalonia on Linux. It works offline.

## Install

### Windows

Download `SieveSwipe-Setup-<version>-x64.exe` from the [latest release](https://github.com/DHIRAJ-J-S/SieveSwipe/releases/latest) and run it. Windows 10 (1809) or later, 64-bit. Nothing else to install.

The installer is not code-signed, so SmartScreen may warn you. Choose **More info**, then **Run anyway**.

### Ubuntu, Debian and Linux Mint

Add the SieveSwipe repository once:

```bash
sudo mkdir -p /etc/apt/keyrings && curl -fsSL https://dhiraj-j-s.github.io/SieveSwipe/sieveswipe.gpg | sudo tee /etc/apt/keyrings/sieveswipe.gpg >/dev/null && echo "deb [arch=amd64 signed-by=/etc/apt/keyrings/sieveswipe.gpg] https://dhiraj-j-s.github.io/SieveSwipe ./" | sudo tee /etc/apt/sources.list.d/sieveswipe.list >/dev/null && sudo apt update
```

Then install it:

```bash
sudo apt install sieveswipe
```

`sudo apt upgrade` updates it along with everything else. To remove it, run `sudo apt remove sieveswipe`.

### Other Linux

```bash
mkdir -p ~/.local/bin && curl -fLo ~/.local/bin/sieveswipe https://github.com/DHIRAJ-J-S/SieveSwipe/releases/latest/download/SieveSwipe-x86_64.AppImage && chmod +x ~/.local/bin/sieveswipe
```

Start it with `~/.local/bin/sieveswipe`. Playing video and sound needs GStreamer, which most desktops already have.

Both need a 64-bit Intel or AMD PC.

## Shortcuts

| Key | Action |
|---|---|
| Right | Keep |
| Left | Mark for deletion |
| Up | Skip. The file comes back once at the end |
| Ctrl+Z | Undo |
| Space | Full-size preview. On Windows this opens [QuickLook](https://github.com/QL-Win/QuickLook), if installed |

USB sticks and network drives often have no Recycle Bin or Trash. You are asked before permanently deleting files there.

## Build

Needs the .NET 9 SDK, and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

```powershell
dotnet test tests/SieveSwipe.Tests
dotnet publish src/SieveSwipe -c Release -r win-x64 --self-contained -p:Platform=x64 -p:DebugType=none -o artifacts/publish
iscc /DAppVersion=1.1.0 installer.iss
```

For Linux, the second command also needs [appimagetool](https://github.com/AppImage/appimagetool):

```bash
dotnet publish src/SieveSwipe.Linux -c Release -r linux-x64 --self-contained -p:DebugType=none -o artifacts/linux
bash src/SieveSwipe.Linux/build-packages.sh artifacts/linux 1.1.0 path/to/appimagetool
```

GitHub Actions builds the installers on every push to `main` and every pull request. To release, push a tag such as `v1.1.0`, and it opens a draft release with the installers attached.

## License

[MIT License](LICENSE)

```text
You’re free to use, tweak, and build on this project.
Have fun with it, break things, improve things 😁
```
