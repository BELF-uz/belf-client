# BELF Client

Единый Windows-клиент BELF для SaaS и BELF Self: агент, desktop shell,
модули, activation bootstrap, скрипты установки/обновления и три набора
тестов. Бинарник и протокол одинаковы; меняются только `ServerUrl` и
`ConnectionMode`.

В режиме SaaS клиент подключается к публичному API и использует бережные
интервалы для Cloudflare Worker. В SelfHosted он подключается к локальному
[belf-self](https://github.com/DRM-Digital-Revolution-Makers/belf-self) по LAN/Ethernet и
может использовать LAN-discovery. Веб-интерфейс в обоих режимах загружается с
выбранного сервера; Node.js, Docker и исходники сервера для сборки клиента не нужны.

## Сборка и тесты

Windows x64, .NET SDK 10.0.400 или совместимый 10.0.4xx/новее по global.json:

~~~powershell
dotnet restore Belf.Client.slnx -p:NuGetAuditMode=all
dotnet build Belf.Client.slnx -c Release --no-restore
dotnet test Belf.Client.slnx -c Release --no-build --no-restore
.\client\scripts\build-client.ps1 -Version 2.0.3 -SkipInstaller
~~~

Последняя команда публикует клиент и activation bootstrap в artifacts/client/.
Для EXE-установщика нужен NSIS 3 (makensis.exe); уберите -SkipInstaller.
Для подписанного ZIP обновления передайте -UpdateSigningKeyPath с внешним PEM
или BELF_UPDATE_SIGNING_PRIVATE_PEM. Приватные ключи не хранятся в Git.
Без ключа скрипт собирает бинарные файлы, но не создаёт deployable update ZIP.

## Подключение

`ConnectionMode` принимает `Auto`, `SaaS` и `SelfHosted`. `Auto` выбирает SaaS
для публичного HTTPS-адреса и SelfHosted для HTTP, localhost и частного
LAN-адреса. Для управляемого развёртывания лучше указывать режим явно.
См. [настройку BELF Self по LAN](docs/LAN.md). `ServerUrl`, `ClientId` и
`EncryptionKey` в `appsettings.json` оставлены пустыми: их выдаёт администратор при
настройке.
Установку службы и изменение сетевых настроек выполняют на целевом ПК,
а не при сборке исходников.

Каталоги client/ и относительные пути проектов сохранены для совместимости
скриптов. [Источник и границы переноса](docs/SOURCE.md).
