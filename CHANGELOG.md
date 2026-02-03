# Changelog - Syteca Modifications

This document tracks modifications made by Syteca to the original SMBLibrary project.

**Original Project:** https://github.com/TalAloni/SMBLibrary  
**Modified Version:** https://github.com/Syteca/SMBLibrary  
**License:** LGPL-3.0-or-later

---

## Version 1.5.5.1-syteca1 (2026-02-03)

**Commit Range:** [432e879d..2f5904d](https://github.com/Syteca/SMBLibrary/compare/432e879d...2f5904d)

### ⚠️ BREAKING CHANGES

This release contains **breaking changes** that require code modifications when upgrading:

1. **Synchronous API Removed - Async Only** ([commit 4235421](https://github.com/Syteca/SMBLibrary/commit/42354211806d12844f8261757a1326107eee93ca))
   - **Removed:** All synchronous methods (`Connect()`, `Login()`, `Logoff()`, `Disconnect()`, `TreeConnect()`, etc.)
   - **Added:** Async-only API (`ConnectAsync()`, `LoginAsync()`, `LogoffAsync()`, `DisconnectAsync()`, `TreeConnectAsync()`, etc.)
   - **Impact:** All client code must be updated to use async/await patterns
   - **Migration Guide:** See [ClientExamples.md](ClientExamples.md) for complete async examples

2. **Target Framework Changes**
   - **Removed Support:** .NET Framework 2.0, .NET Framework 4.0, .NET Standard 2.0
   - **Added Support:** .NET Framework 4.8, .NET 8.0
   - **Impact:** Projects targeting older frameworks cannot use this version
   - **Reason:** Modern async/await features require newer framework versions

3. **Namespace Changes**
   - **Old:** `Utilities.*`
   - **New:** `SMBLibrary.Utilities.*`
   - **Impact:** Update all `using` statements referencing utility classes
   - **Affected Classes:** 
     - `Utilities.ByteUtils.*` → `SMBLibrary.Utilities.ByteUtils.*`
     - `Utilities.Conversion.*` → `SMBLibrary.Utilities.Conversion.*`
     - `Utilities.Cryptography.*` → `SMBLibrary.Utilities.Cryptography.*`
     - `Utilities.Generics.*` → `SMBLibrary.Utilities.Generics.*`
     - `Utilities.Threading.*` → `SMBLibrary.Utilities.Threading.*`
   - **Note:** These classes are for internal library use; most users won't reference them directly

4. **Deployment Model Change**
   - **Old:** Single merged assembly (SMBLibrary.dll via ILRepack)
   - **New:** Two assemblies (SMBLibrary.dll + SMBLibrary.Utilities.dll)
   - **Impact:** Deployment scripts must include both DLLs; both ship in single NuGet package

5. **Test Project Renamed**
   - **Old:** `SMBLibrary.Tests`
   - **New:** `SMBLibrary.Tests.Unit`
   - **Impact:** CI/CD pipelines referencing old test project name must be updated

### Added

- **New Async Interfaces**
  - `ISMBClientAsync` - Async methods for SMB client operations
  - `ISMBFileStoreAsync` - Async methods for file store operations  
  - `INTFileStoreAsync` - Async methods for NT file store operations
  
- **SMB2Client Async Methods**
  - `ConnectAsync()` - Asynchronous connection establishment with pipeline-based socket handling
  - `LoginAsync()` - Asynchronous authentication
  - `LogoffAsync()` - Asynchronous session termination
  - `DisconnectAsync()` - Asynchronous disconnection with proper cleanup
  - `TreeConnectAsync()` - Asynchronous tree connection with tuple return values
  - `ListSharesAsync()` - Asynchronous share enumeration
  
- **SMB2FileStore Async Methods**
  - `CreateFileAsync()` - Returns tuple `(NTStatus, handle, FileStatus)` instead of out parameters
  - `CloseFileAsync()` - Asynchronous file closure
  - `ReadFileAsync()` - Returns tuple `(NTStatus, byte[])` instead of out parameters
  - `WriteFileAsync()` - Returns tuple `(NTStatus, bytesWritten)` instead of out parameters
  - `QueryDirectoryAsync()`, `SetFileInformationAsync()`, and other async file operations

- **New Utility Classes**
  - `CancellationTokenTaskSource` - Helper for async operations with cancellation token support
  
- **Central Package Management**
  - `Directory.Build.props` - Common project settings (LangVersion, lock files)
  - `Directory.Packages.props` - Centralized NuGet package version management
  - `packages.lock.json` files for all projects (reproducible builds)

### Changed

- **Test Framework Migration** ([commit 2f5904d](https://github.com/Syteca/SMBLibrary/commit/2f5904dd5f0f30685110cb89ba3907f03aea9c4b))
  - Migrated from MSTest to xUnit for improved async testing support
  - Updated all test assertions to xUnit syntax
  - Affects development/testing only, not distributed library code

- **ConnectionState Architecture** ([commit 4235421](https://github.com/Syteca/SMBLibrary/commit/42354211806d12844f8261757a1326107eee93ca))
  - Refactored from simple wrapper to sealed IDisposable class
  - Added state machine for connection lifecycle management
  - Constructor signature changed to accept event handlers
  - Now includes pipeline-based async packet processing

- **API Return Patterns**
  - Replaced `out` parameters with tuple return values for cleaner async code
  - Example: `CreateFile(out handle, out status, ...)` → `(status, handle, fileStatus) = await CreateFileAsync(...)`

- **Build Configuration**
  - Enabled deterministic builds (`Deterministic=true`, `ContinuousIntegrationBuild=true`)
  - Added symbol package generation (`.snupkg` format)
  - Included PDB files in package output for better debugging
  - Removed ILRepack dependency in favor of MSBuild targets

### Removed

- **All synchronous methods** from SMB2Client and SMB2FileStore
- **ILRepack post-build merging** - Now ships two separate assemblies
- **Support for legacy frameworks** - .NET 2.0, 4.0, .NET Standard 2.0

### Dependencies

- Updated `Microsoft.Bcl.AsyncInterfaces` to 8.0.0 (latest stable, required for async/await support)
- Updated `System.Buffers` to 4.6.0 (performance improvements for memory operations)
- Updated `System.IO.Pipelines` to 8.0.0 (required for pipeline-based socket handling in async implementation)
- All versions selected for compatibility with both .NET Framework 4.8 and .NET 8.0

### Infrastructure

- Moved Utilities to separate assembly - now ships as two DLLs in one NuGet package
- Renamed test project: `SMBLibrary.Tests` → `SMBLibrary.Tests.Unit`
- Updated solution structure with SolutionItems folder for central build configurations
- Added `AssemblyInfo.cs` with `InternalsVisibleTo("SMBLibrary.Tests.Unit")` for test access to internal types

---

## Compliance Notes

**License:** This modified version is distributed under LGPL-3.0-or-later, consistent with the original project.

**Source Code Availability:** All source code modifications are available at https://github.com/Syteca/SMBLibrary

**Modification Notice:** As required by LGPL Section 2, this CHANGELOG documents all modifications made to the original work. Each modified file contains appropriate copyright notices where significant changes were made.

**Original Author:** Tal Aloni (tal.aloni.il@gmail.com)  
**Modifications By:** Syteca (2026)
