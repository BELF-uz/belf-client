# BELF Client

- `BelfProctor.csproj` — Native AOT-агент для Windows, Linux и macOS.
- `Desktop/` — нативная WebView-оболочка для Windows, Linux и macOS; агент запускает её для `--desktop`.
- `--session-agent` — скрытый Windows-процесс автозапуска для foreground-активности и скриншотов вне Session 0.
- `Installer/` — кроссплатформенный Native AOT-установщик и конфигуратор.
- `ActivationBootstrap/` — активация и установка модулей.
- `nsis/setup.nsi` — Windows NSIS Setup с выбором SaaS/Self-hosted.
- `scripts/build-client.ps1` — единственный поддерживаемый build-скрипт.
- `scripts/package-linux.sh` / `package-macos.sh` — `.deb`/`.rpm` и `.pkg`/`.dmg`.
- `tests/` — unit, integration и system тесты.

Подробные команды, конфигурация endpoint-ов и ограничения платформ описаны в
[README репозитория](../README.md).

Один и тот же бинарник работает с BELF SaaS и BELF Self. Тип подключения
задаётся `ProctorSettings.ConnectionMode` (`Auto`, `SaaS`, `SelfHosted`), а адрес —
`ServerUrl`. Веб-панель поставляется выбранным сервером; у клиента нет вложенного
frontend-проекта или зависимости от исходников сервера.
