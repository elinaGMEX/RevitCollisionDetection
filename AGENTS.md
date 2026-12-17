# Repository Guidelines

## Project Structure & Module Organization

- `src/SectionCheck/` contains the C# collision engine, Revit integration, Windows Forms UI, JSON configuration, and `assets/` icons.
- `src/SectionCheck.Loader/` contains the persistent loader and update workflow.
- `tests/` contains standalone C# regression runners; `tests/NativeAudit/` holds checks executed inside Revit.
- `scripts/` provides build, packaging, and test entry points; `installer/` contains installation scripts.
- `docs/` documents configuration, releases, and acceptance evidence. Generated files belong in ignored `.build/`, `dist/`, or `outputs/` directories.

## Build, Test, and Development Commands

Run from the repository root in Windows PowerShell with Revit 2023 installed:

```powershell
./src/SectionCheck/build.ps1
./scripts/Build-Package.ps1
./scripts/Test-Coordination.ps1
./scripts/Test-PipeDiameterFilter.ps1
./scripts/Build-Delivery.ps1 -Mode DEV
```

These compile the runtime DLL, create an installation package, run coordination and diameter-filter regressions, and create a DEV update delivery, respectively. Build the DLL before running tests that consume `src/SectionCheck/release/SectionCheck.dll`. Scripts accepting `-RevitPath` can target a nondefault API directory. Compilation uses the Windows .NET Framework `csc.exe`; there is no solution-based `dotnet test` workflow. Run the installed add-in inside Revit for interactive development.

## Coding Style & Naming Conventions

Follow the surrounding compact C# style: spaces rather than tabs, typically one-space indentation within types, PascalCase types and methods, and camelCase parameters and locals. Keep syntax compatible with the existing Framework compiler. Use descriptive feature filenames and PowerShell `Verb-Noun.ps1` names. No dedicated formatter or linter is configured; avoid unrelated reformatting.

## Testing Guidelines

Tests use custom executable runners rather than a unit-test framework. Name regression files `*Tests.cs` and corresponding entry scripts `Test-*.ps1`. Add assertions to the relevant feature runner and run affected checks. No numeric coverage threshold is configured. Geometry and linked-model behavior require native Revit validation; follow `docs/TESTING.md` and record acceptance evidence. RELEASE delivery requires matching native acceptance proof.

## Commit & Pull Request Guidelines

History uses imperative subjects such as `Add DN50 minimum pipe diameter result filter`; release commits use `Release <version>: <summary>`. Keep commits focused. PRs should describe behavior changes, link relevant issues, list checks and native-validation limitations, and include screenshots for UI changes. Keep private models, user reports, local settings, and compiled binaries out of Git.
