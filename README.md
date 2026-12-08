# Disk Map

**See what’s taking up space on Windows.** Disk Map turns a drive or folder into a map you can click through. Big tiles use more space. Double-click a folder to look inside, or click once to see its size and what’s in it.

**[Download DiskMap-Setup.exe](https://github.com/PLEXFX/disk-map/releases/download/v1.0.0-beta/DiskMap-Setup.exe)** · [Version 1.0.0-beta, release notes and checksums](https://github.com/PLEXFX/disk-map/releases/tag/v1.0.0-beta)

![Illustration of Disk Map showing a drive treemap; Projects and Media take up the most space.](docs/media/disk-map-overview.svg)

*Illustrations use example files and folders, not screenshots of a real drive.*

## Find what’s using space

- Open the **drive menu** to switch disks, or select **Scan folder**. You can also drop a folder onto the window.
- Use **Largest files** to jump to the biggest files in the scan, or **List** for the current folder’s contents.
- Select a tile to open its details. From there you can open it in File Explorer, drill into a folder, or move an eligible local item to the Windows Recycle Bin after confirming.
- Connected Windows network drives are marked **Network**. Disk Map can scan them, but cannot recycle files from them.

![Illustration of the Video folder selected on the treemap, with its size, contents and actions in the details pane.](docs/media/disk-map-details.svg)

## Install

Download **DiskMap-Setup.exe** and run it on Windows 11 (x64). The setup includes the app runtime; there’s no separate .NET install. This beta installer is unsigned. Windows may show a SmartScreen warning. Check that you downloaded it from this repository’s release page and compare its SHA-256 with the release checksum before running it.

Disk Map scans with your existing Windows permissions. It doesn’t delete anything during a scan. If a volume reports more space used than the scan can account for, **Not counted** shows the difference. That number can include restricted folders and file system overhead; it isn’t a cleanup recommendation.

## Build from source

On Windows with the .NET 10 SDK:

```powershell
dotnet build DiskMap.csproj -c Release -p:Platform=x64
```
