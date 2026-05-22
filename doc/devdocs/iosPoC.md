# iOS PoC Bring-Up

Goal: get the Avalonia Purple Pen port running on iOS with a practical file
model for existing events. Purple Pen core still expects normal file paths, so
the mobile host imports user-picked files into the app sandbox and then gives
those local paths to the existing controller.

## Current Shape

- `src/AvPurplePen.iOS/` is a separate iOS head project. It links the existing
  `AvPurplePen` views/resources and avoids making the normal macOS build depend
  on the iOS workload.
- `ApplicationStartup` contains service registration shared by desktop and iOS.
- `App.axaml.cs` now supports both desktop `MainWindow` and mobile
  `ISingleViewApplicationLifetime`.
- `MobileMainView` is the first iOS root view. It can choose a `.ppen`, choose a
  map, import both into app storage, load the event, and display the map plus
  control descriptions.
- `MobileDocumentStore` persists `bookmarks.json` with:
  - local sandbox paths for the `.ppen` and map
  - storage-provider bookmarks for the original user-selected files
  - display names and update time

## Two-File Model

1. User chooses the Purple Pen `.ppen` through the platform storage picker.
2. User chooses the map file through the platform storage picker.
3. The app copies both files into:
   `Documents/PurplePen/MobileDocuments/` on iOS.
4. The app saves any available storage-provider bookmarks in `bookmarks.json`.
5. On launch, if local copies are missing and bookmarks still resolve, the app
   recreates the sandbox copies from those bookmarks.
6. Loading uses the local `.ppen` path. If the event cannot find its map by
   basename in the same directory, the mobile shell applies the separately
   imported map path after the event load completes.

## Build Commands

Desktop/macOS validation remains:

```bash
env DOTNET=/Users/ethan/.dotnet/dotnet ./build-mac.sh
env DOTNET=/Users/ethan/.dotnet/dotnet ./test-mac.sh --no-build
```

iOS project validation, once the workload is installed:

```bash
/Users/ethan/.dotnet/dotnet workload install ios
/Users/ethan/.dotnet/dotnet build src/AvPurplePen.iOS/AvPurplePen.iOS.csproj
```

The iOS project is intentionally not in `PPen.Mac.slnx` yet, so contributors
without the iOS workload can keep building the macOS host.
