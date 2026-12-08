# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]
<details>
<summary>In development changes</summary>

</details>

## [0.1.8] - 2026-12-08
<details>
<summary>Changes since 0.1.7</summary>

- **Runtime services** - instance launching is now delegated to dedicated
  `IProcessService` and `ISandboxService` implementations. `InstanceLaunchService`
  selects the regular or sandboxed runtime based on configuration and platform
  support, and relays `StopAsync`/`IsRunning` to both runtimes. A shared
  `ProcessHelper.StartCommand` runs pre- and post-launch commands through the
  platform shell (`cmd`, `zsh`, `sh`) with optional environment variables.
- **Game arguments** - `VersionMeta.GetGameArguments` and `ArgumentMeta.GetGameArgs`
  return the game arguments as a list of `--key value` entries instead of a single
  concatenated string, including for legacy argument strings.
  `ArgumentBuilder.QuoteArg` is now public and correctly escapes values containing
  spaces, quotes, backslashes and shell metacharacters. Classpath files are written
  to unique names in the SDK temporary directory.
- **Newer Java versions** - installation enables a classpath file for Java 9 and
  newer through the argument builder options instead of configuring it manually.
- **Service namespaces** - services were organized into `Instance`, `Logging` and
  `Runtime` namespaces under `Services.Abstractions` and `Services.Implementations`.
- **Documentation** - added the missing XML documentation for the runtime services
  and instance launch constructors.
- **Breaking changes** - `VersionMeta.GetGameArgumentString` and
  `ArgumentMeta.GetGameArgString` were replaced by `GetGameArguments`/`GetGameArgs`,
  which return `List<string>`; service interface namespaces moved to their
  `Instance`, `Logging` and `Runtime` sub-namespaces.

</details>

## [0.1.7] - 2026-12-07
<details>
<summary>Changes since 0.1.6</summary>

- **Wrapper launching** - the launch wrapper now splits game arguments without empty
  entries, and the trailing newline is no longer part of the base64-encoded argument
  payload, fixing wrapper launches when the generated arguments contain extra spaces.
- **Instance output** - the process standard output and error streams are now pumped
  and logged when no custom log path is configured, instead of only in debug builds.
- **Logging** - log level names are formatted with the invariant culture
  (`ToUpperInvariant`), avoiding locale-specific casing.

</details>

## [0.1.6] - 2026-12-07
<details>
<summary>Changes since 0.1.5</summary>

- **Custom JVM arguments** - `GameDetails.JvmArgs` values that contain multiple
  space-separated arguments are now split into individual JVM arguments instead of
  being passed as a single argument, so values such as `-Xmx2G -XX:+UseG1GC` work as
  expected.
- **Tests** - argument parsing tests were updated for unquoted classpath file entries
  and multi-value metadata rules.

</details>

## [0.1.5] - 2026-12-06
<details>
<summary>Changes since 0.1.4</summary>

- **Sandboxed launching (experimental)** - `GameDetails.EnableSandbox` launches the
  game inside a sandbox through the `Microsoft.Mxc.Sdk` package: a process container on
  Windows, Bubblewrap on Linux and Seatbelt on macOS. The sandbox receives access to the
  game, assets, libraries, cache, Java and temporary directories plus the installed JVMs,
  inherits the relevant environment variables (including `JAVA_HOME`) and applies a
  network policy. Sandbox support is detected at runtime; when it is unavailable the game
  is launched normally and a warning is logged. Known issue: on older mc versions
  that do not support raw mouse input, the mouse does not work correctly inside the
  sandbox on Windows.
- **Process results** - `IInstanceLaunchService.LaunchAsync` now returns a
  `BeaconProcess` instead of a `Process`. `BeaconProcess` wraps either a regular
  `Process` or an MXC `MxcProcess` and exposes `HasExited`, `Close()` and an `OnExited`
  event, so sandboxed and normal launches are handled the same way.
- **Argument handling** - command-line parsing moved to
  `ProcessHelper.SplitArguments`, which respects quotes and escape sequences and is now
  used for wrapper commands and generated arguments. Argument rules produce lists and
  handle non-string entries, Forge arguments are nullable, and values containing spaces
  are quoted consistently. The classpath now uses the correct platform separator and the
  redundant classpath quoting was removed.
- **Java directory** - `PathDetails` accepts a `javaDir` constructor argument and exposes
  `PathDetails.JavaDir`, letting the sandbox grant access to the configured Java
  directory. `OsHelper.OnPath` checks whether an executable is available on `PATH`.
- **Bug fixes** - corrected path separator handling and nullable native classifiers.
- **Breaking changes** - `OSHelper` was renamed to `OsHelper`; `ClientDetails.UUID` is
  now `Uuid`; `GameHelper.isNewer` and `GameHelper.GetOfflinePlayerUUID` are now
  `IsNewer` and `GetOfflinePlayerUuid`; `FileSystemHelper.CheckSHA1` and
  `CheckSHA256` are now `CheckSha1` and `CheckSha256`; and `PackageName.GetURL` is now
  `GetUrl`.
- **Dependencies** - added `Microsoft.Mxc.Sdk` for sandboxing.
- **Documentation** - the installing and launching guide and the API reference describe
  sandboxing, mark it as experimental and document the known raw mouse input issue.

</details>

## [0.1.4] - 2026-12-01
<details>
<summary>Changes since 0.1.3</summary>

- **Jar mods** - `InstanceConfiguration.JarMods` can now list jar mods to apply to a vanilla client. During installation the vanilla jar is unpacked, each mod is overlaid onto it and a cached patched jar is used for launching; `META-INF` directories are stripped to avoid signature issues, and ASM 5.2 replaces ASM 4.1 for Java 8+ compatibility.
- **File handling** - `FileSystemHelper.MoveDirectory` now honors the `overwrite` flag when copying files, and version directory names use culture-invariant lowercasing.

</details>

## [0.1.3] - 2026-10-30
<details>
<summary>Changes since 0.1.2</summary>

- **Installation** - `IInstanceInstallService.InstallAsync` accepts an optional `Stopwatch` so callers can monitor the duration of each installation stage. The stage timings are now logged at debug level and only when a stopwatch is supplied.
- **Authentication & Java** - access token expiration and the Java version cache now use UTC (`DateTime.UtcNow`) instead of local time, avoiding incorrect expiry/caching on machines that are not in the UTC time zone.

</details>

## [0.1.2] - 2026-10-28
<details>
<summary>Changes since 0.1.1</summary>

- **Logging** - Added `CustomLogFilePath` property and made `LogLevel` settable in `CapturingBeaconLogger` for improved test support.
- **Logging** - `InstanceLaunchService` now uses dependency injection to resolve loggers (including `JavaVirtualMachine` logger) with configurable log levels and custom log file paths.
- **Examples** - Integrated dependency injection for logging across all example worker classes (`ExampleFabricWorker`, `ExampleForgeWorker`, `ExampleNeoForgeWorker`, `ExampleQuiltWorker`, `ExampleVanillaWorker`), resolving loggers via `IServiceProvider`.
- **Documentation** - Added XML documentation for `JavaVirtualMachine` and `BeaconLogger.CustomLogFilePath`.

</details>

## [0.1.1] - 2026-10-21
<details>
<summary>Changes since 0.1.0</summary>

- **Token re-protection** - `IEncryptionService.Reprotect` now decrypts with unknown
  formats ignored, so a value that is stored in plaintext or in a foreign scheme is
  encrypted with the current scheme instead of failing. `Account.SetAccessToken` and
  `Account.SetRefreshToken` therefore accept plaintext and already encrypted tokens.
  `Reprotect` no longer clears the array it was given.
- **Support file integrity** - the legacy Forge compatibility libraries in
  `LibrariesConfig.Forge` now ship with their SHA1 hashes, so missing libraries are
  downloaded and verified like every other file.
- **Java 7 runtimes** - Azul Zulu mirrors for Java 7 are available for Windows, Linux
  and macOS next to the existing Temurin builds.
- **Java download layout** - `DownloadJavaVersionAsync` takes a `targetDir` and
  extracts the archive into a `jdk{majorVersion}` subdirectory of it, replacing an
  existing installation of the same version.
- **Forge and NeoForge manifests** - the manifest downloads parse the maven metadata
  XML and extract the available versions from it.
- **Logging** - the automatic JVM error logging moved to the debug level, and the
  SSL socket options of the `default` `HttpClient` no longer carry loggers.
- **Samples** - `ExampleLoginWorker` signs in with a Microsoft account or plays
  offline, and `ExampleForgeWorker`, `ExampleNeoForgeWorker` and `ExampleQuiltWorker`
  install and launch their respective loader instances.

</details>

## [0.1.0] - 2026-10-20
<details>
<summary>Initial release</summary>

This is the first published version. Interim development changes that were already
superseded along the way are omitted.

- **Authentication** - Microsoft OAuth2 device code flow and browser redirect flow
  (local `HttpListener` callback), Xbox Live / XSTS token exchange, Minecraft access
  token retrieval, game ownership checks and profile fetching/refresh. Refresh tokens
  are stored encrypted at rest through `IEncryptionService`.
- **Accounts & profiles** - `Account` model with encrypted access/refresh tokens,
  login refresh, and Mojang skin/cape management (change, upload, reset skins;
  show/hide capes) through `IMojangSkinService`.
- **Configuration** - a single `BeaconConfiguration` root (`Auth`, `DataProtection`,
  `Http`, `Endpoints`, `Logging`, `Libraries`) registered as a singleton by
  `AddBeaconServices`. All properties carry `JsonPropertyName` attributes so the
  configuration can be bound from JSON. `DataProtectionConfig` provides the key ring
  directory and per-platform fallback material.
- **Downloads** - everything is fetched through a shared named `HttpClient`
  (`default`) created via `IHttpClientFactory`, with gzip/deflate decompression,
  redirects, optional TLS 1.2 enforcement, retries on `429`/`408`, SHA-1 integrity
  checks, and configurable parallel download limits (`MaxParallelDownloads`,
  `BufferSize`, `TempFileSuffix`).
- **Manifests** - cached Mojang version manifest plus Fabric, Quilt, Forge and
  NeoForge loader manifests through `IManifestService`.
- **Instance installation** - `IInstanceInstallService` downloads and verifies the
  version JSON, client jar, assets (pre-1.6, legacy and modern layouts), libraries,
  natives, mappings and logging config, reports every stage through a single
  `IProgressReporter`, and populates the instance's argument builder. Pre-launch and
  post-exit commands, wrapper commands and environment variables are supported.
- **Mod loaders** - Fabric, Quilt, NeoForge and Forge across its whole history:
  early (up to 1.5.1), classic (1.5.2 - 1.7.2), legacy (1.7.10 - 1.12.x) and modern
  (1.12.2+) install flows, including the patched-jar flow for classic versions and
  the Forge processors for modern ones.
- **Support files** - the launch wrapper and the legacy Forge compatibility
  libraries are downloaded on demand from URLs configured in
  `BeaconConfiguration.Libraries` (`LibrariesConfig`/`FileEntry`) instead of being
  embedded in the assembly, so mirrors can be swapped without rebuilding the SDK.
- **Java management** - `IJavaService` locates installed JVMs, inspects their
  version/architecture, and downloads the required JDK from configurable mirrors.
- **Launching** - `IInstanceLaunchService` builds JVM and game arguments from the
  version metadata (including legacy argument formats), picks the classpath or a
  `classpath.txt` file for Java 9+, extracts natives, masks the access token in
  logs, starts the process and tracks/stops running instances.
- **Logging** - `IBeaconLogger<T>` with a configurable minimum level, console output
  (color-coded per level), optional forwarding to the host's `ILogger<T>`, and
  `ILogWriter`, a hosted background writer that appends entries to
  `LoggingConfig.DefaultLogFilePath` with per-path serialization (rotation is left
  to the application, see the example).
- **Progress reporting** - `IProgressReporter` with typed `EProgressKind` stages
  plus percentage/task-count updates, suitable for driving a UI.
- **DI & hosting** - `BeaconBootstrap.AddBeaconServices` registers every service as
  a singleton, the log writer as a hosted service, a `NullLogger<>` fallback, and
  the named `default` `HttpClient`.
- **Platform support** - Windows, Linux and macOS, with OS-specific library/natives
  handling, executable permissions and process control helpers.
- **Packaging** - targets .NET 10 with trimming and AOT analyzers enabled,
  source-generated `System.Text.Json` contexts, symbols (`.snupkg`) and embedded
  sources for debugging.
- **Documentation & samples** - getting started, authentication, installing &
  launching, Java management and API reference guides under `docs/`, a runnable
  `BeaconSDK.Example` (vanilla, Fabric, Quilt, Forge and NeoForge workers), and a
  unit test suite.

</details>


[unreleased]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.7...HEAD
[0.1.7]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.6...v0.1.7
[0.1.6]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.5...v0.1.6
[0.1.5]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.4...v0.1.5
[0.1.4]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.3...v0.1.4
[0.1.3]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/TavstalDev/BeaconSDK/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/TavstalDev/BeaconSDK/releases/tag/v0.1.0
