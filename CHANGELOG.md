# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [1.0.26] - 2026-12-29

### Changed

- Shortened the package description and reworded the README overview.

## [1.0.25] - 2026-12-29

### Changed

- Expanded the package description and README with an overview, API reference and limitations.

## [1.0.24] - 2026-12-29

### Added

- .NET 10 support: the package now targets `net10.0` as well as `net8.0`.

### Fixed

- Memory no longer grows with every connection in a long-running proxy. Finished connections are now released.

[1.0.26]: https://www.nuget.org/packages/Proxy.Net/1.0.26
[1.0.25]: https://www.nuget.org/packages/Proxy.Net/1.0.25
[1.0.24]: https://www.nuget.org/packages/Proxy.Net/1.0.24
