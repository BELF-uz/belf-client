# BELF Client

Кроссплатформенный Native AOT-агент BELF для Windows, Linux и macOS.
SaaS и Self-hosted используют один и тот же бинарник: режим подключения
выбирается при установке и сохраняется во внешнем `appsettings.json`.
WebUI открывается в отдельном нативном окне BELF: WebView2 в Windows,
WebKitGTK 4.1 в Linux и WKWebView в macOS. Перехода во внешний браузер нет:
если системный WebView недоступен, клиент показывает явную ошибку установки.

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
dotnet build Belf.Client.slnx -c Release -p:PublishAot=false -m:1
dotnet test Belf.Client.slnx -c Release --no-build

./client/scripts/build-client.ps1 -Version 2.0.3 -RuntimeIdentifier win-x64
./client/scripts/build-client.ps1 -Version 2.0.3 -RuntimeIdentifier linux-x64
./client/scripts/build-client.ps1 -Version 2.0.3 -RuntimeIdentifier osx-x64
~~~

Скрипт сначала компилирует `BELF.Installer`, затем `BELF.Client`, нативную
WebView-оболочку и activation bootstrap, после чего
создаёт платформенный пакет:

- Windows: NSIS `BELF_Client_<version>_win-x64_Setup.exe`;
- Linux: `.deb`, `.rpm` и запасной `.tar.gz`;
- macOS: Installer `.pkg`, образ `.dmg` и запасной `.tar.gz`.

Для Windows нужен NSIS 3 (`makensis`). Для подписанного Windows update ZIP
передайте `-UpdateSigningKeyPath` или переменную
`BELF_UPDATE_SIGNING_PRIVATE_PEM`; приватный ключ в репозиторий не кладётся.
Для Linux-сборки нужны `dpkg-deb` и `rpmbuild`. macOS использует штатные
`clang`, `pkgbuild`, `hdiutil`, `sips` и `iconutil`. Подпись macOS включается переменными
`BELF_MACOS_APPLICATION_IDENTITY` и `BELF_MACOS_INSTALLER_IDENTITY`; без них
CI создаёт корректные, но неподписанные пакеты.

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
Русский), затем выберите SaaS или Self-hosted. Setup проверяет Microsoft Edge
WebView2 Runtime и при необходимости ставит официальный Evergreen Runtime до
замены существующего клиента.

UI и фоновый агент запускаются независимо. Закрытие окна BELF завершает только
WebView2-оболочку. Windows Service `BELFClientAgent` автоматически стартует с
системой и продолжает heartbeat, системную телеметрию и серверный канал. Скрытый
session-agent автоматически стартует при входе каждого сотрудника, собирает
foreground-активность и скриншоты (а при включённой функции — историю браузеров)
и отправляет их на сервер; при недоступности API данные сохраняются в локальной
очереди и отправляются повторно. В Linux агент работает как `systemd`-сервис с
`Restart=always`, в macOS — как `LaunchDaemon` с `KeepAlive`.

Linux (Debian/Ubuntu, Fedora или RHEL 10 с EPEL):

~~~bash
sudo apt install ./BELF_Client_2.0.3_linux-x64.deb
# либо
sudo dnf install ./BELF_Client_2.0.3_linux-x64.rpm
~~~

Пакет устанавливает WebView-зависимости, systemd-службу, ярлык BELF и команды
`belf-client`/`belf-client-configure`. macOS: откройте `.dmg` и запустите
`Install BELF.pkg`; приложение появится в `/Applications`.

Нативные пакеты при первой установке настраивают BELF Cloud. Для Self-hosted
или смены адреса запустите интерактивно `sudo belf-client-configure` либо:

~~~bash
sudo belf-client-configure --mode self --server-url https://belf.company.uz
~~~

При обновлении существующие endpoint-ы, `ClientId` и `EncryptionKey`
сохраняются.

Запасной архив Linux/macOS:

~~~bash
tar -xzf BELF_Client_2.0.3_linux-x64.tar.gz
sudo ./BELF.Installer
~~~

Консольный установщик из архива предлагает выбрать SaaS/Self-hosted, сохраняет
существующие `ClientId` и `EncryptionKey`, а при чистой установке генерирует их.
В Linux он регистрирует systemd unit, в macOS — LaunchDaemon.

Скриншоты в macOS используют системный `screencapture`. В Linux нужен один из
инструментов: `grim`, `gnome-screenshot`, `scrot` или ImageMagick `import`.
Live View пока включается только в Windows; основная телеметрия, процессы,
подключения, внешние тома и WebUI работают на всех трёх ОС.

Дополнительно: [настройка LAN](docs/LAN.md) и
[источник переноса](docs/SOURCE.md).
