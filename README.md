# BELF Client

Кроссплатформенный Native AOT-агент BELF для Windows, Linux и macOS.
SaaS и Self-hosted используют один и тот же бинарник: режим подключения
выбирается при установке и сохраняется во внешнем `appsettings.json`.
В Windows WebUI открывается в отдельной оболочке BELF со встроенным WebView2;
в Linux и macOS используется системный браузер.

В режиме SaaS клиент подключается к публичному API и использует бережные
интервалы для Cloudflare Worker. В SelfHosted он подключается к локальному
[belf-self](https://github.com/DRM-Digital-Revolution-Makers/belf-self) по LAN/Ethernet и
может использовать LAN-discovery. Веб-интерфейс в обоих режимах загружается с
выбранного сервера; Node.js, Docker и исходники сервера для сборки клиента не нужны.

Серверы находятся в отдельных репозиториях. Этот репозиторий не содержит и не
собирает SaaS/backend-код.

## Конфигурации

- **BELF Cloud (SaaS)**
  - WebUI и BELF API gateway: `https://cloud.belf.uz`
  - Supabase API/Auth: `https://uxvsybswaxxkqrwjqmnt.supabase.co`
  - realtime: существующий Worker на `wss://cloud.belf.uz/ws`
- **Self-hosted**
  - WebUI и API берутся из адреса, введённого в установщике;
  - для автоматической установки можно передать отдельные `--web-url`,
    `--api-url` и `--supabase-url`.

Старый `ServerUrl` сохраняется как совместимый alias для `ApiUrl`.

## Сборка

Требуются .NET SDK 10 и PowerShell 7. Native AOT надо собирать на целевой ОС:
cross-OS линковка не поддерживается.

~~~powershell
dotnet restore Belf.Client.slnx -p:NuGetAuditMode=all
dotnet build Belf.Client.slnx -c Release -p:PublishAot=false
dotnet test Belf.Client.slnx -c Release --no-build

./client/scripts/build-client.ps1 -Version 2.0.3 -RuntimeIdentifier win-x64
./client/scripts/build-client.ps1 -Version 2.0.3 -RuntimeIdentifier linux-x64
./client/scripts/build-client.ps1 -Version 2.0.3 -RuntimeIdentifier osx-x64
~~~

Скрипт сначала компилирует `BELF.Installer`, затем `BELF.Client`, Windows
WebView2-оболочку (только для `win-x64`) и activation bootstrap, после чего
создаёт платформенный пакет:

- Windows: NSIS `BELF_Client_<version>_win-x64_Setup.exe`;
- Linux/macOS: `BELF_Client_<version>_<rid>.tar.gz` с Native AOT-установщиком
  и каталогом `payload`.

Для Windows нужен NSIS 3 (`makensis`). Для подписанного Windows update ZIP
передайте `-UpdateSigningKeyPath` или переменную
`BELF_UPDATE_SIGNING_PRIVATE_PEM`; приватный ключ в репозиторий не кладётся.

`ConnectionMode` принимает `Auto`, `SaaS` и `SelfHosted`. `Auto` выбирает SaaS
для публичного HTTPS-адреса и SelfHosted для HTTP, localhost и частного
LAN-адреса. Для управляемого развёртывания лучше указывать режим явно.
См. [настройку BELF Self по LAN](docs/LAN.md). `ServerUrl`, `ClientId` и
`EncryptionKey` в `appsettings.json` оставлены пустыми: их выдаёт администратор при
настройке.
Установку службы и изменение сетевых настроек выполняют на целевом ПК,
а не при сборке исходников.

## Установка

Windows: запустите NSIS Setup, выберите язык (English по умолчанию или
Русский), затем выберите SaaS или Self-hosted. Для встроенного окна нужен
Microsoft Edge WebView2 Runtime; если он недоступен, клиент предложит открыть
WebUI в системном браузере.

UI и фоновый агент запускаются независимо. Закрытие окна BELF завершает только
WebView2-оболочку. Windows Service `BELFClientAgent` автоматически стартует с
системой и продолжает heartbeat, системную телеметрию и серверный канал. Скрытый
session-agent автоматически стартует при входе каждого сотрудника, собирает
foreground-активность и скриншоты (а при включённой функции — историю браузеров)
и отправляет их на сервер; при недоступности API данные сохраняются в локальной
очереди и отправляются повторно. В Linux агент работает как `systemd`-сервис с
`Restart=always`, в macOS — как `LaunchDaemon` с `KeepAlive`.

Linux/macOS:

~~~bash
tar -xzf BELF_Client_2.0.3_linux-x64.tar.gz
sudo ./BELF.Installer
~~~

Установщик сохраняет существующие `ClientId` и `EncryptionKey` при обновлении,
а при чистой установке генерирует их. В Linux он регистрирует systemd unit,
в macOS — LaunchDaemon.

Скриншоты в macOS используют системный `screencapture`. В Linux нужен один из
инструментов: `grim`, `gnome-screenshot`, `scrot` или ImageMagick `import`.
Live View пока включается только в Windows; основная телеметрия, процессы,
подключения, внешние тома и WebUI работают на всех трёх ОС.

Дополнительно: [настройка LAN](docs/LAN.md) и
[источник переноса](docs/SOURCE.md).
