# Changelog - Syteca Modifications

This document tracks modifications made by Syteca to the original SMBLibrary project.

**Original Project:** https://github.com/TalAloni/SMBLibrary  
**Modified Version:** https://github.com/Syteca/SMBLibrary  
**License:** LGPL-3.0-or-later

---

## Version 1.5.5.1-syteca1 (2026)

### Project Restructuring
- **Moved Utilities to separate assembly** (`SMBLibrary.Utilities.csproj`)
  - Extracted utility classes from main library to separate project
  - **Changed deployment model:** Now ships as two separate assemblies (SMBLibrary.dll + SMBLibrary.Utilities.dll) in one NuGet package
  - **Previous model:** Used ILRepack to merge into single assembly at build time
  - Both assemblies are included in the SMBLibrary NuGet package via PrivateAssets
  - Updated namespaces: `Utilities.*` → `SMBLibrary.Utilities.*`

- **Updated target frameworks**
  - Changed from: .NET 2.0, .NET 4.0, .NET Standard 2.0
  - Changed to: .NET 4.8, .NET 8.0
  - Modernized to support current .NET ecosystem

- **Renamed test project** `SMBLibrary.Tests` → `SMBLibrary.Tests.Unit`
  - Better reflects project purpose
  - Maintains all existing tests

### Build System Improvements
- **Added Central Package Management**
  - Introduced `Directory.Build.props` for common project settings
  - Introduced `Directory.Packages.props` for centralized NuGet package version management
  - Added `packages.lock.json` for all projects (reproducible builds)

- **Enhanced package configuration**
  - Enabled deterministic builds (`Deterministic=true`, `ContinuousIntegrationBuild=true`)
  - Added symbol package generation (`.snupkg` format)
  - Included PDB files in package output for better debugging

- **Removed ILRepack dependency**
  - No longer merges Utilities into main assembly
  - Both SMBLibrary.dll and SMBLibrary.Utilities.dll are now deployed separately
  - Utilities assembly is included in NuGet package automatically via MSBuild targets
  - Improved cross-platform build compatibility

### Async API Support
- **Added async interfaces and implementations**
  - New interface: `ISMBClientAsync` - Async methods for SMB client operations
  - New interface: `ISMBFileStoreAsync` - Async methods for file store operations
  - New interface: `INTFileStoreAsync` - Async methods for NT file store operations
  
- **Enhanced SMB2Client with async methods**
  - `ConnectAsync()` - Asynchronous connection establishment
  - `LoginAsync()` - Asynchronous authentication
  - `LogoffAsync()` - Asynchronous session termination
  - `DisconnectAsync()` - Asynchronous disconnection
  - `TreeConnectAsync()` - Asynchronous tree connection
  - Additional async operations for file operations

- **Enhanced SMB2FileStore with async methods**
  - `CreateFileAsync()` - Asynchronous file creation
  - `CloseFileAsync()` - Asynchronous file closure
  - `ReadFileAsync()` - Asynchronous file reading
  - `WriteFileAsync()` - Asynchronous file writing
  - Additional async methods for file system operations

### New Utilities
- **Added `CancellationTokenTaskSource`**
  - Helper class for async operations with cancellation token support
  - Improves async/await pattern implementation

### Dependency Updates
- Updated `Microsoft.Bcl.AsyncInterfaces` to 8.0.0
- Updated `System.Buffers` to 4.6.0
- Updated `System.IO.Pipelines` to 8.0.0

### Dependency Package Updates
- **SMBLibrary.Win32** and **SMBLibrary.Adapters**
  - Updated for compatibility with modified SMBLibrary
  - Changed target frameworks to match: .NET 4.8, .NET 8.0
  - Updated project references to new assembly structure
  - No significant code changes, but no longer compatible with original SMBLibrary due to framework and dependency changes
  - Added to packages.lock.json for reproducible builds

### Copyright Updates
- Added "Copyright © Syteca 2026" to project metadata
- Preserved original copyright "Copyright © Tal Aloni 2014-2025"

### Code Quality
- Fixed namespace inconsistencies after utility extraction
- Maintained backward compatibility for synchronous APIs
- Preserved all existing functionality

---

## Compliance Notes

**License:** This modified version is distributed under LGPL-3.0-or-later, consistent with the original project.

**Source Code Availability:** All source code modifications are available at https://github.com/Syteca/SMBLibrary

**Modification Notice:** As required by LGPL Section 2, this CHANGELOG documents all modifications made to the original work. Each modified file contains appropriate copyright notices where significant changes were made.

**Original Author:** Tal Aloni (tal.aloni.il@gmail.com)  
**Modifications By:** Syteca (2026)
