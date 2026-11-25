# Windows-клиент BELF

Команды сборки, тестов и создания NSIS-установщика находятся в
[README репозитория](../README.md). Настройка подключения — в
[LAN.md](../docs/LAN.md).

- BelfProctor.csproj — self-contained Windows x64 агент и desktop shell.
- ActivationBootstrap/ — активация клиентской установки.
- Services/, Models/, UI/ — модули и интерфейс клиента.
- tests/ — unit, integration и system тесты.
- scripts/ — сборка, установка и обновление.
- inno-setup/setup.nsi — текущий NSIS-установщик; имя каталога сохранено.

Веб-панель поставляется сервером из отдельного belf-self. У клиента нет
вложенного frontend-проекта или зависимости от исходников сервера.
