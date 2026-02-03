# Building SMBLibrary

## Prerequisites

- **Windows:** Visual Studio 2022 or later, or .NET SDK 8.0+
- **Linux/macOS:** .NET SDK 8.0+
- **Supported Targets:** .NET Framework 4.8, .NET 8.0

## Build Instructions

### Using Visual Studio

1. Open `SMBServer.sln`
2. Build > Build Solution (Ctrl+Shift+B)

### Using Command Line

```bash
# Restore NuGet packages (uses Central Package Management)
dotnet restore

# Build all projects
dotnet build SMBServer.sln --configuration Release

# Or build specific project
dotnet build SMBLibrary/SMBLibrary.csproj --configuration Release
```

### Build Output

- **SMBLibrary.dll** - Main library
- **SMBLibrary.Utilities.dll** - Utility library (packaged with main library)
- Both DLLs are required for deployment

## Running Tests

```bash
# Run all tests
dotnet test SMBLibrary.Tests.Unit/SMBLibrary.Tests.Unit.csproj

# Run with detailed output
dotnet test SMBLibrary.Tests.Unit/SMBLibrary.Tests.Unit.csproj --logger "console;verbosity=detailed"
```

## Creating NuGet Packages

```bash
# Pack main library (includes Utilities via PrivateAssets)
dotnet pack SMBLibrary/SMBLibrary.csproj --configuration Release --output nupkg/

# This creates:
# - SMBLibrary.1.5.5.1-syteca1.nupkg (main package)
# - SMBLibrary.1.5.5.1-syteca1.snupkg (symbol package with PDB files)

# Pack Win32 extensions
dotnet pack SMBLibrary.Win32/SMBLibrary.Win32.csproj --configuration Release --output nupkg/

# Pack Adapters
dotnet pack SMBLibrary.Adapters/SMBLibrary.Adapters.csproj --configuration Release --output nupkg/
```

### Symbol Packages

Symbol packages (`.snupkg`) are generated automatically and include PDB files for debugging:

- **Format:** Portable PDB embedded in .snupkg
- **Usage:** If publishing to a NuGet feed, upload both .nupkg and .snupkg
- **Visual Studio:** Will automatically download symbols when debugging if available on symbol server
- **Local Debugging:** PDB files are also included in the main .nupkg for local development

For more information, see [Microsoft's symbol package documentation](https://learn.microsoft.com/en-us/nuget/create-packages/symbol-packages-snupkg).

## Central Package Management

This project uses [Central Package Management](https://learn.microsoft.com/en-us/nuget/consume-packages/central-package-management):

- **Directory.Packages.props** - Defines all NuGet package versions centrally
- **Directory.Build.props** - Common MSBuild properties (LangVersion, lock files)
- **packages.lock.json** - Lock files for reproducible builds

### Adding/Updating Packages

1. Edit `Directory.Packages.props` to change package versions
2. Run `dotnet restore` to regenerate lock files
3. Commit both `.props` and `packages.lock.json` files

## Troubleshooting

**Issue:** Build fails with "Unable to find package"
- **Solution:** Run `dotnet restore --force-evaluate` to refresh package cache

**Issue:** Version conflicts between projects
- **Solution:** All package versions are centralized in `Directory.Packages.props` - edit there, not in .csproj files

**Issue:** Lock file out of sync
- **Solution:** Delete all `packages.lock.json` files and run `dotnet restore`

## Target Framework Notes

- **.NET Framework 4.8** - Windows-only, required for some Windows-specific features
- **.NET 8.0** - Cross-platform, modern runtime with best performance

To target only one framework, edit the `<TargetFrameworks>` property in .csproj files.
