# BELF Client

- `BelfProctor.csproj` — Native AOT-агент для Windows, Linux и macOS.
- `Installer/` — кроссплатформенный Native AOT-установщик для Linux/macOS.
- `ActivationBootstrap/` — активация и установка модулей.
- `nsis/setup.nsi` — Windows NSIS Setup с выбором SaaS/Self-hosted.
- `scripts/build-client.ps1` — единственный поддерживаемый build-скрипт.
- `tests/` — unit, integration и system тесты.

Подробные команды, конфигурация endpoint-ов и ограничения платформ описаны в
[README репозитория](../README.md).
