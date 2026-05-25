# AGENTS.md

Short working guide for agents in this repository. The detailed material that used
to live here was moved to [AGENTS-REFERENCE.md](AGENTS-REFERENCE.md); read only
the relevant section when the short guide is not enough.

This file also incorporates the core discipline from
[multica-ai/andrej-karpathy-skills](https://github.com/multica-ai/andrej-karpathy-skills/tree/main):
surface assumptions, keep solutions simple, change only what the task requires,
and verify against clear success criteria.

## Fast Start

- Code lives in `src/`. Ignore `doc/` and `loc/` unless the user explicitly asks.
- Use `src/PPen.slnx` for whole-solution work. The active cross-platform app is
  `src/AvPurplePen/AvPurplePen.csproj`.
- macOS Avalonia flow:
  ```bash
  ./build-mac.sh
  ./test-mac.sh
  ./run-mac.sh
  ```
- If `dotnet` is not on `PATH`, set `DOTNET=/path/to/dotnet`.
- The macOS scripts intentionally avoid the Windows-oriented full solution and
  need the `src/MapModel/PDFsharp` submodule initialized.

## Operating Principles

1. Think before coding. State important assumptions, name ambiguity, and ask when
   guessing would be risky.
2. Prefer the smallest working solution. Do not add speculative features,
   abstractions, configuration, or broad error handling.
3. Make surgical changes. Match local style, avoid drive-by refactors, and clean
   up only unused code created by your own change.
4. Work toward verifiable success. For non-trivial work, decide what will prove
   it is done, then loop through implementation and tests until that check passes.

For trivial one-line fixes, use judgment; the goal is fewer bad assumptions and
smaller diffs, not ceremony.

## Project Map

- `src/AvPurplePen/`: Avalonia UI, views, localization resources, platform code.
- `src/PurplePenViewModels/`: UI-independent ViewModels using
  CommunityToolkit.Mvvm. No Avalonia or platform-specific dependencies.
- `src/PurplePenCore/`: Controller, EventDB, course model, selection, layout, and
  legacy business logic moving out of WinForms.
- `src/PurplePen/`: legacy WinForms app being ported.
- `src/MapModel/`: map model, file import/export, CMYK symbols, and rendering
  backends through `IGraphicsTarget`.

## Architecture Rules

- Rendering logic goes through `src/MapModel/Graphics2D-Shared/IGraphicsTarget.cs`.
  Keep GDI+ and Skia behavior in mind, and implement backend changes where needed.
- Map and symbol colors are CMYK first. Do not assume RGB in model or symbol code.
- Course/event data changes go through `Controller` and `EventDB` so undo/redo and
  selection state stay coherent.
- `CourseView` is an immutable rendering snapshot over mutable `EventDB` data.
- Avalonia code follows MVVM: compiled bindings with `x:DataType`, caller-owned
  `DataContext`, UI text in `src/AvPurplePen/UIText.resx`, and live localization via
  `{resx:Localize}`.
- ViewModels must remain UI-independent, partial, designer-instantiable, and free
  of localized display strings.
- When mobile or iOS runtime behavior changes, prefer a real install/run check
  over compile-only proof.

## Porting Checklist

- Read the WinForms trio before porting a dialog:
  `FormName.Designer.cs`, `FormName.resx`, and `FormName.cs`.
- Preserve control names likely to be referenced by code-behind or tests.
- Convert `TableLayoutPanel` settings from `.resx` into Avalonia `Grid`
  definitions.
- Use opacity plus hit-test disabling when hidden controls must keep their layout
  space; use `IsVisible` only when collapse is intended.
- Show dialogs through `Services.DialogService.ShowDialogAsync(viewModel)` unless
  a specific non-modal owner pattern is required.
- For settings-backed dialogs, expose bindable ViewModel properties and use a
  computed `Settings` bridge rather than WinForms-style `UpdateDialog` /
  `UpdateSettings` methods.

## Test Commands

```bash
# Full solution
dotnet test src/PPen.slnx
dotnet test src/PPen.slnx --settings:src/.runsettings

# Main and ViewModel tests
dotnet test src/PurplePen_Tests/PurplePen_Tests.csproj
dotnet test src/PurplePenViewModels.Tests/PurplePenViewModels.Tests.csproj

# MapModel backend tests
dotnet test src/MapModel/Graphics2D.Tests/Graphics2D.Tests.csproj
dotnet test src/MapModel/Map_PDF.Tests/Map_PDF.Tests.csproj
dotnet test src/MapModel/Map_Skia.Tests/Map_Skia.Tests.csproj
```

`TEST_SILENTRUN=True` means tests must not show UI. Use `ShowUi.runsettings`
only when intentionally debugging UI.

## Detailed Reference Index

Use [AGENTS-REFERENCE.md](AGENTS-REFERENCE.md) for:

- full architecture notes and rendering backend details;
- bitmap resolution behavior in GDI+ and Skia;
- localization and live language switching specifics;
- WinForms-to-Avalonia control mapping;
- Semi.Avalonia template/resource override notes;
- TreeView checkbox and rounded-corner patterns;
- custom control and `StyledProperty` guidance;
- settings-class ViewModel pattern;
- DataGrid styling and validation patterns;
- owned/non-modal dialog and progress dialog behavior;
- file picker ViewModels and command wiring conventions;
- current development focus notes.

Keep this file short. Add new long-form guidance to `AGENTS-REFERENCE.md` and
only promote durable, high-impact rules back into this index.
