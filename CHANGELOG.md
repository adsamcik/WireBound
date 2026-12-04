# Changelog

All notable changes to WireBound will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.14.1] - 2026-12-04

### Changed

- **Release Validation** - Published Windows and Linux builds must open the dashboard, start monitoring, and shut down cleanly before packaging.

## [0.14.0] - 2026-11-26

### Added

- **Memory Multi-selection** - Grouped RAM-bar segments highlight all contributing consumers, and app segments include their process rows. Ctrl/Shift selection survives refreshes and filtering; related-process and copy actions support the selected rows.

### Fixed

- **Welcome After Updates** - The welcome screen is limited to a fresh user profile. Reinstalling a newer version preserves completed setup and the start-minimized preference, while update restarts keep showing What's New.
- **Reopening WireBound** - Launching WireBound again brings the existing window forward, including when it is minimized to the tray. Background launches keep it minimized.
- **Memory Disclosure Arrows** - Expand and collapse arrows stay vertically centered when consumer names wrap.

## [0.13.0] - 2026-10-31

### Added

- **Rancher Desktop Memory** - Memory supports local Moby and containerd engines, including containers across Kubernetes namespaces and on-demand process details. Duplicate Docker observations are filtered out.
- **Windows Service Identification** - Processes and Memory show native service names for svchost and standalone services, plus friendly names for built-in Windows programs. Separate host instances retain their own memory totals.
- **Memory Context Menus** - Right-click a consumer to open related processes, expand its contents, or copy available names, paths, process IDs, container IDs, and memory details. Keyboard context menus are supported too.

### Changed

- **Cleaner Memory List** - Unavailable workload placeholders are hidden, and redundant footer explanations have been removed. Memory measurements remain available in row tooltips and context menus.

### Fixed

- **Memory Attribution** - Protected processes and memory compression contribute measured private resident RAM. Resident kernel, cache, and modified-page categories reduce the unclassified remainder, which now expands into explicitly overlapping app observations and coverage details.
- **Manual Helper Startup** - Start Helper can launch the validated bundled helper with a fresh elevation prompt when an old or invalid auto-start task is present. Invalid tasks remain blocked for automatic startup, and Settings now shows progress, cancellation, and error details.

## [0.12.0] - 2026-10-30

### Added

- **Interactive RAM Breakdown** - The capacity bar shows the largest memory consumers, combines multiprocess apps, and supports hover details, keyboard focus, and click-through to the consumer list.
- **VM and Container Details** - Memory includes supported VM hosts, named guest observations, and local Docker container usage, with on-demand container process memory where the engine supports it.

### Changed

- **Unified Memory List** - Apps, VM hosts, guests, individual containers, and system allocations appear together in descending usage order, with expandable process details and search.
- **Memory Presentation** - Available app icons, compact rows, adaptive bar labels, exact sizes, and clearer contrast make memory consumers easier to identify.

### Fixed

- **Physical RAM Accounting** - Measured private resident pages and kernel allocations reconcile with in-use RAM. Shared and unmeasured allocations remain explicit, while overlapping VM, container, and working-set observations stay outside physical totals.
- **Memory Navigation** - Refreshes preserve selection, expansion, and scroll position; bar segments reveal their consumer in the actual desktop app, and slow icon loading no longer blocks a fresh sample.

## [0.11.1] - 2026-10-30

### Added

- **History Local Traffic Filter** - History excludes localhost traffic from app rankings by default, with an option to include it in per-app totals and rankings without reloading the selected period.
- **Startup Validation** - Added desktop launch tests that check the dashboard, active monitoring, startup errors, and clean shutdown.

### Fixed

- **History Loading States** - Local-only history keeps its filter accessible, and superseded date-range requests cannot replace newer results or clear their loading state.
- **Startup Dialogs** - First-run and post-update dialogs open after the main window is ready, including when start-minimized is enabled.
- **Tray Cleanup** - Tray icons are disposed on the UI thread during asynchronous application shutdown.

## [0.11.0] - 2026-10-30

### Added

- **Memory Details** - Added a Memory page with physical RAM capacity, Windows nonpaged kernel pool, an explicit Unattributed remainder, and observed VM host processes.
- **Related Process Views** - Memory observations can open a process-instance filter with opt-in likely matches, a return to Memory, and protection against recycled process IDs.
- **CPU Core Charts** - Added individual CPU-core activity charts to Overview, with optional kernel-time highlighting when the operating system provides it.

### Changed

- **Settings Organization** - Grouped startup, tray, monitoring, display, alerts, data, and update controls into clearer sections.
- **Update Installation** - Downloaded updates wait for an explicit install-and-restart action instead of applying automatically when WireBound starts.

### Fixed

- **Machine Resource Totals** - Processes now uses machine-wide CPU, RAM, and network samples instead of adding per-process measurements into incomplete or overlapping totals.
- **Memory Provider Failures** - Failed operating-system memory reads show unavailable data instead of presenting WireBound's GC memory as machine RAM.
- **Process Review Context** - Process lists retain their viewport during refreshes, and returning from a process investigation preserves the related Memory context.
- **Tray Rendering** - Removed the graph border and rendered tray icons at the taskbar's actual DPI for sharper output at different display scales.
- **What's New Formatting** - Release notes now display Markdown headings, lists, emphasis, and links in the update dialog.
- **Helper Recovery Layout** - Improved the helper-autostart prompt's wrapping and action layout in the application header.
- **Release Notes Extraction** - Release builds correctly select the changelog section for bracketed version headings.
- **Release Toolchain Setup** - The final release job installs the repository-pinned .NET SDK before running packaging tools.

### Security

- **Update Waiting Period** - Installed and portable update checks offer stable releases only after the release and every attached file have been available for at least 24 hours.
- **Update Package Verification** - Downloads and installation recheck the release on GitHub and verify package size and SHA-256, including cached packages and reconstructed delta updates. Withdrawn or changed releases are blocked, and installation waits when the release cannot be checked online.

### Dependencies

- Updated the .NET SDK to 10.0.403 and Microsoft/Entity Framework Core packages to 10.0.14.
- Updated Avalonia to 12.1.4, Tmds.DBus.Protocol to 0.95.2, MessagePack to 3.1.12, and Velopack plus its packaging CLI to 1.2.161.
- Updated Windows tracing to TraceEvent 4.0.0 and wireless-network support to ManagedNativeWifi 3.1.0.
- Updated test dependencies, including TUnit 1.76.45, AwesomeAssertions 9.6.0, and TimeProvider.Testing 10.11.0.

## [0.10.0] - 2026-08-20

### Added

- **Unified Resource Dashboard** - Replaced the network-first overview with one analytical workspace for CPU, memory, disk, and network. Equal resource cards show current values and recent activity, and selecting a card updates the main chart, contributor ranking, contextual controls, and resource drill-down without changing pages.
- **Process Details** - Selecting a running process now opens an in-context detail pane with its identity, executable path, CPU, working set, private memory, current network rates, session totals, process scope, and telemetry availability.
- **In-App Helper Autostart Recovery** - When helper autostart is enabled but its scheduler registration is missing or invalid, WireBound now presents a one-time in-app choice to repair the registration or disable autostart.

### Changed

- **Unified Application Shell** - Removed the left navigation rail and consolidated primary destinations into a compact top bar for Overview, Processes, and Connections, with monitoring state and Settings kept as global actions.
- **Focused Resource Analysis** - Resource selection is manual and stable instead of switching automatically while the user is investigating. CPU, memory, disk, and network use resource-specific charts, units, contributor labels, and contextual controls.
- **Process Workspace** - Reworked the running-process view around a denser table, integrated search, explicit all/user process scopes, larger sortable column targets, compact live totals, and a refresh action that preserves the user's context.
- **Signal and Flow Design System** - Refined color, surface, typography, spacing, focus, button, and chart tokens into a more coherent Fluent-inspired visual language across the shell, dashboard, Processes, Connections, Settings, and tray states.
- **Resource Summary Order** - Standardized resource presentation as CPU, Memory, Disk, then Network and enriched each summary with a clipped, edge-to-edge sparkline.
- **Build Toolchain** - Pinned the .NET SDK to 10.0.302.

### Fixed

- **Live Process Focus** - Process refreshes now reconcile rows in place, preserve the selected process at its visual position, and avoid moving keyboard focus as live values reorder.
- **Dashboard Review Flow** - Restored live sampling and chart updates after the dashboard composition changes, with stable resource focus while new samples arrive.
- **Repeated Scheduler Prompts** - Startup no longer launches helper setup on every run; unresolved registrations are detected without elevation and prompted only once until the user makes a new choice.
- **Settings Layout** - Unified numeric stepper chrome, removed conflicting borders, and allowed settings content to scroll cleanly beneath the fixed header without extra top padding.
- **Resource Card Geometry** - Equalized card targets and clipped edge-to-edge sparklines to the cards' rounded shape so charts meet the left, right, and bottom edges without bleeding outside.
- **Linux Release Validation** - Package checks now verify that the Velopack full package contains a non-empty AppImage payload instead of looking for unpackaged Linux executables.

## [0.9.1] - 2026-08-11

### Added

- **First-Install Welcome** - Installed builds now open with a concise privacy, elevation-helper, and update overview.
- **Installer Validation** - CI and release builds validate the channel manifest, full package, platform launcher, main executable, and elevation helper before artifacts can be published.
- **Published Startup Check** - CI, release builds, and local native-platform publishing construct a dashboard chart from the published executable to catch runtime dependency incompatibilities before packaging.
- **Installation Guide** - Added user-facing clean-install, update, repair, v0.9.0 recovery, and uninstall guidance.

### Changed

- **Update Experience** - Settings now distinguishes checking, up-to-date, available, downloading, ready-to-install, manual-download, and failure states; prepared updates survive app restarts and settings are saved before installation.
- **Branded Setup** - Windows Setup now includes WireBound metadata, icon, welcome text, repair/data-safety guidance, and a completion message. The Windows installer and Linux AppImage are the recommended release downloads.
- **Reproducible Packaging** - The Velopack CLI is repository-pinned, Windows packages build on Windows, Linux packages build on Linux, and releases remain private drafts until both update channels upload successfully.

### Fixed

- **Installer/Data Directory Collision** - Persistent database, logs, icon cache, and elevation secret now live in `WireBoundData`, separate from Velopack's `WireBound` application directory. Legacy data is staged and copied without overwriting existing data.
- **Update File Locks** - The elevated scheduled helper is explicitly stopped before Windows update and uninstall operations.
- **Incomplete Release Successes** - Velopack pack, artifact, and upload failures are no longer ignored by local publishing or GitHub Actions.
- **Missing Release Helper** - Release packages now contain the platform-specific `WireBound.Elevation` executable that the application actually launches instead of the legacy generic helper.
- **Update Fallback State** - A GitHub release-page fallback can no longer be presented as an in-app installable update, and failed checks no longer display as "up to date."
- **Avalonia/LiveCharts Compatibility** - Upgraded to Avalonia 12.1.1 together with the Avalonia-12-compatible LiveCharts 2.1 adapter, fixing the v0.9.0 startup crash caused by mixing Avalonia 12 with the Avalonia 11 chart adapter.
- **Visible Startup Failures** - Fatal Windows startup errors now show an actionable message with the log location instead of silently disappearing.

### Dependencies

- Updated Microsoft/EF packages to 10.0.11, NSubstitute to 6.2.0, and TUnit to 1.64.13.
- Updated Avalonia to 12.1.1 and LiveCharts to `2.1.0-dev-798`, the currently available Avalonia 12 adapter. LiveCharts remains prerelease until its stable 2.1 package is published.
- Pinned `Tmds.DBus.Protocol` 0.94.2, avoiding the vulnerable transitive DBus version.

## [0.9.0] - 2026-08-10

### Added

- **Live Process Monitor** - Apps now show live, per-process CPU and memory usage alongside network activity. Process usage is sampled on demand and exposed through a new core snapshot contract and service.
- **Uninstall Cleanup Hook (Windows)** - Registers a Velopack `OnBeforeUninstallFastCallback` that removes the Registry `Run` startup entry and the "WireBound Elevation Helper" Task Scheduler task before Add/Remove Programs uninstalls the app, so it no longer leaves stray autostart artifacts behind. Each cleanup step is bounded by an internal timeout to stay safely within Velopack's 30-second fast-exit budget.

### Fixed

- **Velopack Packaging (CI)** - Four compounding bugs in `release.yml`/`publish.ps1` meant Velopack had never produced a real Windows Setup.exe / Linux AppImage since it was introduced; the v0.8.0 GitHub Release predates these fixes and only contains the zip/tar.gz archives:
  - `vpk pack --delta ./velopack-prev` used invalid syntax (`--delta` only accepts `None`/`BestSpeed`/`BestSize`, not a path), so `vpk pack` errored and the subsequent upload step found an empty output directory. Fixed by downloading the previous release directly into the pack `--outputDir`, where Velopack auto-detects it for delta generation, and removing the invalid `--delta` path argument.
  - The release workflow's `build` job runs on `ubuntu-latest` for both matrix legs, so `vpk pack` defaulted to packaging for the host OS (Linux) even for the `win-x64` leg. Fixed by adding explicit `[win]`/`[linux]` platform directives (also applied to `publish.ps1`'s local Velopack packaging).
  - `vpk upload github` lacked `--merge true`, so the second matrix leg's upload was silently rejected once the first leg's upload created a release/draft for the same tag. Fixed by adding `--merge true`.
  - Both matrix legs uploaded to GitHub Releases concurrently, so `--merge true` alone could still race if neither leg saw the release created yet. Fixed by uploading each leg's Velopack output as a build artifact instead, and moving the actual `vpk upload github` calls into the single, sequential `release` job (after `softprops/action-gh-release` creates the release), mirroring the existing zip/tar.gz artifact pattern.

### Dependencies

- Updated all direct NuGet dependencies, including Avalonia 12.1.1, .NET/EF Core 10.0.10, Serilog 4.4.0, Velopack 1.2.0, NSubstitute 6.1.0, and TUnit 1.64.6.
- Pinned `SQLitePCLRaw.lib.e_sqlite3` to 3.53.3, resolving its high-severity security advisory.

## [0.8.0] - 2026-07-11

### Security

- **Mutual IPC Authentication** - Server signs the session expiry with the shared secret (HMAC) and includes a `ServerSignature` in `AuthenticateResponse`; both client connections verify the signature before accepting the session, preventing pipe/socket squatting attacks
- **Elevation Hardening** - Symlink/TOCTOU protections in `SecretManager` and `SessionManager`, systemd sandboxing and UID tracking for `LinuxHelperProcessManager`, ACL validation and reparse point checks for `WindowsHelperProcessManager`, graceful shutdown message type
- **Path Traversal Protection** - CSV export paths are validated and constrained to the `.csv` extension; Linux helper binary path is validated to stay within the app directory before `pkexec` elevation
- **Auth Failure Tracking** - `HelperServer` now tracks authentication failures for rate limiting

### Added

- **Self-Updater (Velopack)** - In-app update download, apply, and restart for installed mode (Windows Setup.exe / Linux AppImage) with delta updates and automatic rollback
- **Auto-Download Updates** - Background download when update detected; respects metered network detection; restart always requires user action
- **What's New Dialog** - Post-update dialog showing release notes fetched from GitHub, displayed once after restart
- **Navigation Badge** - Settings nav icon shows dot indicator when update is available
- **Tray Menu Update Item** - "Update available" item in system tray context menu, navigates to Settings
- **Metered Network Detection** - Platform-native detection (Windows WinRT ConnectionCost, Linux nmcli) with Platform.Abstract interface and Stub fallback
- **Portable Mode Fallback** - Non-installed builds show "View Release" link instead of download button; `IsUpdateSupported` distinguishes modes
- **Memory Pressure Monitoring** - Sustained-threshold detection in the network polling background service, configurable threshold/cooldown/floor in Settings, system tray tint and tooltip, breathing pulse animation on the health strip, and messenger-based alerts across ViewModels
- **System Snapshot Persistence** - New `SystemSnapshot` / `MemoryPressureEvent` history tables and repository for historical memory-pressure analysis, surfaced in Charts and System views
- **Elevated Helper Auto-Start** - Register the elevation helper to start at OS login without a UAC/password prompt on every boot (Windows Task Scheduler "highest privileges"; Linux systemd user service), with a toggle in Settings
- **Native AOT for Elevation & IPC** - Elevation helpers and the IPC library now publish as trimmed, Native AOT binaries backed by a source-generated MessagePack resolver (no reflection); Windows helper AOT publish is 6.96 MB
- **Auto Network Adapter Detection** - Automatically selects the primary internet adapter via default gateway routing, with VPN/secondary adapter traffic overlaid as additional chart series and compact stats, plus an auto-switch notification banner
- **Resource Insights Improvements** - Category-colored bars matching the donut palette, search/sort for Top Apps, adaptive summary cards per Memory/CPU toggle, cached merged app data for instant search without re-polling
- **Process Resource Providers & INetworkCostProvider** - New platform abstractions for process-level resource stats and network cost/metering

### Changed

- Broad refactor across security, services, UI, and platform layers (`TimeProvider` injection, `IUiDispatcher` abstraction for testable UI-thread dispatch, `DynamicResource` → `StaticResource` migration, view-aware update coalescing, async chart downsampling)
- Simplified system health strip indicators and improved chart usability
- CI restore no longer hard-fails on lock-file/SDK-patch drift (`--locked-mode` dropped); added a Native AOT validation gate

### Fixed

- **Velopack Packaging** - `release.yml` and `publish.ps1` referenced the stale executable name `WireBound.Avalonia(.exe)`; the app was renamed to `WireBound(.exe)` in a prior release, so Velopack `vpk pack` was silently failing to find the entry executable (masked by `|| true`), preventing installer/AppImage packages from being produced
- **Elevation Helper Crash on .NET 10** - Removed an invalid `PipeOptions` flag (`PIPE_REJECT_REMOTE_CLIENTS`) that crashed the helper immediately on pipe creation
- **Database Migrations** - Rewrote `ApplyMigrations` with comprehensive, idempotent schema coverage and fixed a connection-lifecycle bug that could destroy in-memory test databases
- **Per-App Tracking** - Persist per-app network stats correctly and fix ETW byte counter accumulation across process restarts
- **DNS Resolver Cache** - Remove existing LRU entry before re-adding to prevent duplicate cache entries
- **Deadlock Prevention** - Move `StatsUpdated` event invocation outside the lock in the network monitor
- **Tray/Shutdown** - OS shutdown now closes the app instead of hiding it to tray
- **Polling Interval** - `PeriodicTimer` is recreated on interval change so new intervals take effect immediately
- Numerous smaller fixes: async locking in process tracking, disposed-state checks in `ConnectionsViewModel`, non-blocking `DnsResolverService` disposal, Serilog wired to DI `ILogger<T>`, hardened JSON parsing when fetching update release notes, Insights UI layout/chart-type fixes

### Dependencies

- Bump TUnit from 1.12.93 to 1.17.54
- Bump AwesomeAssertions from 9.3.0 to 9.4.0
- Bump Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.2 to 10.0.3
- Bump Microsoft.Diagnostics.Tracing.TraceEvent from 3.1.29 to 3.1.30
- Bump GitHub Actions: actions/download-artifact (7→8), actions/upload-artifact (6→7), softprops/action-gh-release (2→3)

## [0.7.0] - 2026-02-08

### Security

- **IPC Security Infrastructure** - SecretManager for shared secret storage with OS-level file protection, SessionManager with expiry and concurrency limits, RateLimiter with sliding-window per-client rate limiting
- **Critical Fixes** - Windows pipe ACL uses caller SID, ValidateExecutablePath fails closed, Linux socket permissions 0600 with chmod before listen, Windows secret file gets explicit ACL (current user + SYSTEM only)
- **High Severity Fixes** - Auth rate limiting with per-client failure tracking and auto-disconnect, MessagePack UntrustedData security mode, IPC receive timeout (30s default), connection TOCTOU mitigation, factory race fix with Volatile.Read/Write, SessionManager TOCTOU fix with SemaphoreSlim
- **Linux SO_PEERCRED Validation** - PID/UID validation against launcher for Unix socket connections
- **IPv6 Parsing Fix** - Corrected /proc/net/tcp6 parsing with 4×32-bit little-endian groups

### Added

- **IPC Library** - Binary IPC library for helper process communication using MessagePack protocol with length-prefixed framing
- **Windows Elevation Helper** - Elevated helper process with ETW-based network connection tracking
- **Linux Elevation Helper** - Elevated helper process with /proc-based connection tracking
- **Helper Lifecycle Management** - Task Scheduler integration (Windows) and systemd service (Linux)
- **Elevated Provider Integration** - Elevated network providers wired into platform service factories with retry logic and real-time polling
- **Provider Hot-Swap** - ProcessNetworkService handles runtime provider changes atomically with auto-start
- **Clipboard Copy** - CopyToClipboardAsync implemented using Avalonia clipboard API
- **StubDnsResolverService** - Stub fallback for DNS resolver platform service
- **Theme Support** - Dark/light theme support with accent button style
- **Responsive Navigation Rail** - Collapsible navigation rail with responsive layout
- **Update Check Service** - GitHub releases-based update checking
- **Settings Enhancements** - Theme selector, update check toggle, data export/backup in Settings view
- **Data Export Service** - CSV export for daily/hourly usage data via Settings → Data Management
- **Database Backup** - One-click SQLite backup via Settings → Data Management using safe online backup API
- **AddressUsageRecord Persistence** - Per-address network usage now tracked in database with indexes
- **Accent Button Style** - New `Button.Accent` style for action buttons
- **AccentBrush / SuccessBgTintBrush Resources** - New brush resources for accent-colored text and success backgrounds
- **Docker Test Infrastructure** - Dockerfile and script for running Linux-specific tests in containers
- **Comprehensive Test Suite** - 1194 tests covering elevation, IPC, security, services, helpers, converters, and models

### Changed

- **IPC Protocol** - Migrated from JSON to MessagePack binary serialization with MessageType enum replacing string-based types
- **Overview Layout** - Removed GPU metrics, added responsive layout
- **Removed Obsolete ViewModels** - Removed Dashboard and History ViewModels in favor of Overview and Insights
- **CI/CD** - Added Helper publish step, removed macOS target
- **Applications/Connections Status** - Changed 'COMING SOON' badges to 'LIMITED' to reflect implemented helper-based tracking

### Fixed

- Converter `ConvertBack` methods no longer throw `NotImplementedException`
- Localization service initialized at app startup (`Strings.Initialize`)
- Database migration for `AddressUsageRecords` table on existing databases
- Database backup uses SQLite online backup API instead of file copy (handles locked databases)
- Export/backup buttons guarded against double-click with `IsExporting` flag
- Data export handles null/empty data gracefully with logging
- Connection timestamps use `DateTime.Now` instead of `DateTime.UtcNow` for local desktop context

## [0.6.0] - 2026-02-01

### Security

- **Helper-Based Elevation** - Replaced full-app elevation with minimal helper process pattern
  - Removed legacy full-app elevation code for improved security
  - Updated all UI text to reflect new helper-based elevation approach

### Added

- **System Stats Persistence** - CPU and RAM statistics now recorded to database for historical analysis

### Changed

- **NuGet Central Package Management** - Migrated to centralized package version management
- **Testing Framework** - Migrated from FluentAssertions to AwesomeAssertions
- **Major Refactoring** - Implemented Phases 2-4 of the refactoring roadmap
- **.NET SDK** - Updated to .NET SDK 10.0.102

### Fixed

- **Memory Leaks** - Critical memory leak fixes with Phase 1 disposal implementation
- **CI/CD** - Build now uses global.json for consistent SDK version across environments
- **Code Style** - Fixed whitespace formatting across codebase

### Dependencies

- Bump AwesomeAssertions from 9.0.0 to 9.3.0
- Bump Avalonia and Avalonia.Desktop to latest versions
- Bump GitHub Actions: actions/cache (4→5), actions/upload-artifact (4→6), actions/checkout (4→6), actions/setup-dotnet (4→5), actions/download-artifact (4→7)

## [0.5.0] - 2026-01-24

### Added

- **Unified Monitoring Dashboard** - Major redesign with CPU, Memory, and GPU monitoring
  - New Overview view combining network and system metrics in one dashboard
  - New Insights view with tabbed interface for Network Usage, System Trends, and Correlations
  - CircularGauge control for compact radial progress visualization
  - MiniSparkline control for inline trend visualization
  - SystemHealthStrip header showing CPU/RAM/GPU at a glance
- **CPU and RAM Monitoring** - Real-time system resource tracking
  - Windows: PerformanceCounter and GlobalMemoryStatusEx APIs
  - Linux: /proc/stat and /proc/meminfo parsing
  - Platform-specific providers with stub fallback
- **System History Service** - Historical tracking with hourly/daily aggregation
  - HourlySystemStats and DailySystemStats database tables
  - Correlation analysis between network and system metrics
- **Per-App Network Tracking Infrastructure** - Foundation for per-application monitoring
  - IProcessNetworkProvider interface for platform-specific network monitoring
  - Windows: IP Helper API (GetExtendedTcpTable/GetExtendedUdpTable)
  - Linux: /proc/net/* and /proc/[pid]/fd parsing
  - NetworkPollingBackgroundService for coordinating per-app polling
- **Comprehensive Test Suite** - 311 tests for unified monitoring features
  - OverviewViewModelTests, InsightsViewModelTests, SystemHistoryServiceTests
  - ChartColorsTests, ByteFormatterTests, HourlySystemStatsTests
- **Accessibility** - AutomationProperties added to all interactive elements across views
- **Theme System** - Tinted background colors and selection colors extracted to resources

### Changed

- **Navigation Renamed** - Dashboard → Overview, History → Insights
- **Chart Data Management** - New ChartDataManager class with CircularBuffer for O(1) performance
- **Elevation Service** - Moved to Platform.Abstract with improved security patterns
- **Routes Constants** - Eliminated magic strings in navigation with Routes class
- **Today's Usage Display** - Dashboard shows cumulative daily totals instead of session-only
- **Adapter Selector** - Simplified compact horizontal layout

### Fixed

- Database migrations for missing AppSettings columns (StartMinimized, IsPerAppTrackingEnabled, etc.)
- Session totals no longer randomly switch between VPN and physical adapter
- Chart data buffer performance with CircularBuffer replacing List.RemoveAt(0)

## [0.4.0] - 2026-01-20

### Added

- **Linux Startup Support** - Application can now register for autostart on Linux via XDG autostart (.desktop files)
- **Platform Architecture** - New modular platform abstraction layer
  - `WireBound.Platform.Abstract` - Platform interfaces
  - `WireBound.Platform.Stub` - Fallback implementations
  - `WireBound.Platform.Windows` - Windows-specific services
  - `WireBound.Platform.Linux` - Linux-specific services

### Changed

- **Executable Renamed** - Output is now `WireBound.exe` instead of `WireBound.Avalonia.exe`
- **Refactored Chart Logic** - Centralized chart styling via ChartSeriesFactory
- **DI-based Views** - Views now created through IViewFactory for better testability
- **Improved Lifecycle** - Proper disposal and event unsubscription on shutdown

### Fixed

- Windows startup now properly integrates with Windows Settings > Apps > Startup
- Detects when startup is disabled by user or policy in Windows Settings

## [0.3.0] - 2026-01-16

### Added

- **Adapter Dashboard** - New dashboard section showing all active network adapters with real-time per-adapter traffic stats
- **WiFi Detection** - Cross-platform WiFi info service showing SSID, signal strength, channel, and frequency band
  - Windows: Native WiFi API via ManagedNativeWifi
  - Linux: nmcli/iw command parsing
  - macOS: airport command parsing
- **Tethering Detection** - Automatic detection and labeling of USB and Bluetooth tethered connections
  - Supports Android RNDIS, iPhone USB, and generic USB Ethernet adapters
  - Bluetooth PAN/BNEP interface detection
- **Adapter Badges** - Visual badges showing adapter type (VPN, USB, BT, VM) and WiFi signal percentage
- **History View Enhancements**
  - Column sorting for all data columns
  - Custom date range picker
  - Data cap tracking and progress display
  - Row selection with visual feedback
  - Responsive layout with panel animations
  - Loading/error states with improved export handling
  - Analytics charts and drill-down functionality

### Changed

- **Simplified VPN Panel** - Now shows only VPN traffic speeds and session totals (removed unreliable overhead calculation)
- VPN panel visibility now based on connection status rather than active traffic
- Speed Unit setting changed from toggle to dropdown selector
- Dashboard content now scrollable for smaller screens

### Fixed

- VPN panel flickering when traffic fluctuated (added sticky visibility)
- Database schema migration for UseSpeedInBits column
- Solution nested folder structure causing NuGet restore warning

## [0.2.0] - 2026-01-14

### Changed

- **Migrated from MAUI to Avalonia UI** - Now fully cross-platform (Windows, Linux, macOS)
- Simplified project structure (removed WireBound.Windows)
- Updated CI/CD pipelines to use Linux runners
- Reduced build size by ~55% (108 MB → 49 MB)

### Fixed

- Database migration for existing databases with new schema columns
- Publishing pipeline now correctly implements GetAdapters interface
- Resolved all build warnings
- Fixed RuntimeIdentifier for ReadyToRun compilation

### Removed

- Nightly builds workflow
- MAUI-specific code and dependencies
- Windows-only services (replaced with cross-platform alternatives)

### Technical

- Built with .NET 10 and Avalonia UI (cross-platform)
- MVVM architecture with CommunityToolkit.Mvvm
- LiveCharts2 for real-time charting
- Entity Framework Core with SQLite
- Serilog for structured logging

## [0.0.1] - 2026-01-13

### Added

- Initial release of WireBound
- Real-time network traffic monitoring dashboard
- Download/Upload speed visualization with interactive charts
- Time range selection (1 min, 5 min, 15 min, 1 hour)
- Historical usage tracking (hourly and daily)
- Per-application network usage monitoring
- System tray integration with minimize-to-tray
- Dark/Light theme support
- Network adapter selection
- SQLite database for persistent storage
- Adaptive chart scaling with automatic threshold detection

### Technical

- Built with .NET 10 and Avalonia UI (cross-platform)
- MVVM architecture with CommunityToolkit.Mvvm
- LiveCharts2 for real-time charting
- Entity Framework Core with SQLite
- Serilog for structured logging

## [1.0.0] - TBD

- Initial public release

---

## Release Types

- **Major (X.0.0)**: Breaking changes or major new features
- **Minor (0.X.0)**: New features, backwards compatible
- **Patch (0.0.X)**: Bug fixes and minor improvements
