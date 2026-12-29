# SiaDeskServer — архитектура

> **Актуальность.** Описанные ниже собственные шапка, `ApplicationSettingsWindow`, `Ui/`-копии `ThemeManager`/`ThemeCard`/`WindowChrome` и локальные `themes/` — исторический срез до миграции. Действующая оболочка с 0.1.128–0.1.132: `SiaGlobe.UI.Kit` (`SiaShellWindow`/`SiaSettingsWindow`), встроенный `ui.manifest.json`; актуальные детали — в [README.md](README.md). С 0.1.132 (28.12.2026): темы и язык — выпадающие списки `presentation: list`; штатный `SiaPrivacyToggle` справа в шапке и положительная опция `showSensitive` (`Ui/Privacy.cs`, `MainWindow.Privacy.cs`) синхронизированы с общими настройками; маска скрывает адреса, порты, логины, сети, пути, ключи и номер сервера, не меняя `Draft`; в манифесте две прикладные опции — `showSensitive` и `showInstanceId`.

`SiaDeskServer` — пульт настройки службы `SiaDeskService`. Интерфейс переделан по Стандартам №1–№2 и эталону SiaBlank. Служба хранит дополнительных клиентов в DPAPI-хранилище и проверяет их логин/пароль и разрешённый IP при входе.

## Слои

- `MainWindow.cs` — оболочка окна: собственная шапка SiaBlank, знак **Ss**, языки, темы, кнопка запуска SiaUpdater слева от шестерёнки настроек, системные кнопки, боковое меню, футер, уведомления, трей. Кнопки выхода в шапке нет. Обновление из шапки вызывает `SelfUpdater.Launch()` и обновляет **сам SiaDeskServer**, показывая немодальное уведомление о результате; дублирующая кнопка из формы настроек убрана.
- `MainWindow.Sections.cs` — «Состояние и служба», «Сеть и брандмауэр», «Журнал», обновление статуса.
- `MainWindow.Demo.cs` — «Демо режим»: тумблер и предпросмотр кадра, который рисует служба.
- `MainWindow.Settings.cs` — раздел «Настройки» службы: захват, FPS, качество, масштаб, курсор, порт, bind; черновик введённых значений переживает пересборку.
- `MainWindow.Access.cs` — «Доступ»: доверие LAN, владелец и пароль/повтор, затем `BuildClientsCard()` из `MainWindow.Clients.cs`, ниже доверенные устройства.
- `MainWindow.Clients.cs` — карточка «Дополнительные клиенты (логин и пароль)»: таблица (логин, «•••• · активен/выключен», разрешённый IP или «любой», изменить/удалить), форма добавления/редактирования (пустой пароль при правке сохраняет прежний), вызовы `/api/auth/clients`, `/api/auth/clients/save`, `/api/auth/clients/delete`. Пароль не возвращается из списка; хранится он только внутри `credentials.bin`.
- `MainWindow.Clip.cs` — «Буфер обмена» и локальный журнал буфера.
- `ApplicationSettingsWindow.cs` — настройки самой программы (SiaBlank `StandardWindow`): язык, тема, шрифт, масштаб, трей, окно, паспорт сборки.
- `Ui/` — перенесённый из SiaDeskClient 0.1.398 проверенный фундамент SiaBlank: `ThemeSpec`, `ThemeManager`, `Localizer`, `ThemeCard`, `WindowChrome`, `UiStyle`, `UiPreferences`, `StandardWindow`, `SiaBlankStyles.axaml`.
- `ServerApi.cs`, `Firewall.cs`, `ServerUpdate.cs`, `ServerPack.cs`, `ClipAgent.cs`, `ClipboardHost.cs` — существующий слой связи с службой и Windows; формат запросов/ответов и файлы данных сохранены.
- `SelfUpdater.cs` — запуск `SiaUpdater.exe` рядом с `SiaDeskServer.exe` с `--id SiaDeskServer` и параметрами самого пульта. `ServerUpdate.Launch()` по-прежнему обслуживает только кнопку «Запустить SiaUpdater» в разделе «Состояние и служба» и обновляет `SiaDeskService`.
- `ApiServer.cs` — локальное API проверок (`/api/section`, `/api/show`, `/api/refresh`, `/api/state`, `/api/screenshot`, `/api/render` и существующие буферные маршруты).

## Этап 1 — буфер обмена на JSON-паспортах

Основной путь — `PassportStage1.cs`; старые громоздкие методы `ClipAgent` оставлены
только для явного ручного/проверочного переноса и автоматически больше не запускаются.

- `ClipAgent.Start()` подключает журнал к `PassportStage1.Log`; фоновый цикл и ручная
  команда `/api/clip/send` вызывают новый `PollAsync` / `SendMyClipboardAsync`. Признак
  `HasMarker()` («в буфере файл самого SiaDesk») блокирует обратную отправку; временный
  диагностический переключатель `/api/clip/auto?on=0|1` отключает только автоматику.
- `WindowsClipboard.Read()` читает `CF_HDROP`, текст, `PNG` или `CF_DIB → PNG`.
  `DibToPng` учитывает цветовые маски `BI_BITFIELDS`/`BI_ALPHABITFIELDS`, находящиеся после
  40-байтного заголовка: без них смещение пикселей было неверным и WinForms-картинка
  терялась. Тот же алгоритм исправлен в `ClipboardDevice.cs` клиента.
- Построитель формирует `sia.passport/1` (`stage: 1`, `passport_id`, `sender_instance_id`,
  `direction`, `sender`, `recipient`, `items`, `totals`, `transport: "metadata-only"`).
  Файл содержит имя, путь, размер и SHA-256; папка — рекурсивное дерево с итоговыми
  размером, SHA-256 и списком потомков; текст — `type: "text"`, UTF-8 размер и SHA-256;
  картинка — `clipboard-image.png`, `type: "image"`, `mime: "image/png"`, размер и SHA-256.
- `SendCurrentClipboardAsync` отправляет **только JSON-паспорт** в
  `POST http://127.0.0.1:<порт службы>/api/passport/publish` и очищает свой прежний staging;
  `PollAsync` опрашивает `GET /api/passport/current?role=server&instance=<ID>`. Учитываются
  `revision` и `service_instance_id`: после перезапуска службы приём начинается с нового
  слота, собственный или уже принятый `passport_id` не обрабатывается повторно.
- Для адресованного серверу паспорта создаётся ровно один файл
  `PassportActive\<passport_id>.json` рядом с exe (запасной путь —
  `%LOCALAPPDATA%\SiaGlobe\SiaDeskServer\PassportActive`; перед выбором папка проверяется
  записью. Это важно под SiaPublish: GUI получает пользовательский токен, но окружение
  службы, и `SpecialFolder.LocalApplicationData` может указывать на недоступный
  `systemprofile`). Выбранный путь кэшируется, но сама папка проверяется и создаётся
  `Directory.CreateDirectory` при каждом обращении к `StageDir`: если папку удалить во
  время работы программы, следующий приём её пересоздаст, а не упадёт с `Could not find
  a part of the path`. Старые JSON удаляются. `ClipboardHost.PutFile(path)` немедленно кладёт настоящий `CF_HDROP` в буфер
  Windows; отложенный `DoProvide`/`MouseWatch` больше не вызываются. Проводник вставляет
  файл сам по Ctrl+V; `TrackPaste` в `PassportStage1` находит побайтово совпавший файл в
  открытой папке (или на Рабочем столе) и пишет цель в журнал `буфер: JSON-файл … вставлен
  в целевую папку: …`. Открытие контекстного меню ничего не создаёт и не запускает.
- `SiaDeskService 0.1.83+` (`src/passport.rs`) хранит один `active` и растущую `revision`,
  отдаёт `service_instance_id` и присутствие сторон; `instance_id` каждого процесса —
  `<UnixTime>-<GUID>`.

**Интерфейс.** Тонкая строка ID (`Ui/InstanceInfoBar.cs`, 24 px, моноширинный текст,
контурная кнопка копирования 24×24, `stroke 1.75`) добавлена под шапкой `MainWindow` и
`Ui/StandardWindow.axaml` (главное окно, разделы, настройки и дочерние формы); тело сдвинуто
вниз, ничего не перекрывается. В `MainWindow.Clip.cs` обновлено описание этапа и показан ID
сервера. Строки `instance.server_id_fmt`, `instance.copy_id` и новый `server.clip.note`
есть во всех `lang/{ru,en,zh}.json` (наборы ключей совпадают). Журналы — технические
сообщения службы, они не переводятся; подписи, кнопки и описание этапа локализованы.

## Этап 2 — потоковая передача после вставки JSON-паспорта

`PassportStage2.cs` работает вместе с `PassportStage1.cs`, `ClipboardHost.cs` и службой
0.1.84 (`src/stage2.rs`). В паспорт добавлен `res_id` для каждого файла/текста/картинки;
`PassportStage2.RememberSources` при успешной публикации запоминает в памяти только
исходящие ресурсы этого процесса (абсолютные пути исходников и снимок text/PNG).

- **Server → Client (сервер — отправитель).** Фоновый цикл `ClipAgent` раз в итерацию
  вызывает `PassportStage2.PollRequestsAsync()`. На `GET /api/stage2/requests?role=server&instance=<AppInfo.InstanceId>`
  приходит просьба получателя; сервер читает свои исходники и шлёт `POST /api/stage2/chunk`
  порциями 262144 байт (нулевой файл — один пустой кусок), затем `POST /api/stage2/done`.
  Прогресс идёт в `siadesk_server_gui.log` строками `этап2: отправка … X / N (%)`.
- **Client → Server (сервер — получатель).** `PassportStage1.TrackPaste` после появления
  JSON в реальной цели вызывает `PassportStage2.ReceiveAsync(id, activeJson, folder,false)`.
  Сервер POST-ит `/api/stage2/request` (точный `target`, сам паспорт, `requester_role=server`),
  опрашивает `/api/stage2/status`, после `ready` скачивает ресурсы `/api/stage2/res`
  потоково в temp рядом с целью, сверяет длину и SHA-256 и переименовывает в конечное имя.
  Вложенные/пустые папки создаются по `items[].children`, пустой файл передаётся и
  создаётся с SHA-256 пустой строки. Сам `<passport_id>.json` не удаляется.
- **Конфликты/дубли.** `FileMatches` пропускает уже существующий файл с теми же размером
  и SHA-256. Если имя занято другим содержимым или каталогом, `AlternativeFile` выбирает
  `имя (2).ext` (не перезаписывая пользовательский файл); занятое имя папки получает
  `папка (2)`. В `PassportStage1` `_seenTargets` помнит сигнатуру каждого целевого JSON:
  повторная вставка того же паспорта в новую папку заново запускает раскладку из уже
  готовой сессии службы, а не дублирует запрос на каждом опросе.
- **Текст/картинка.** Для паспорта без файловых элементов `Receive` сразу запускает
  `ReceiveAsync(...,autoContent:true)`; `RestoreContentAsync` скачивает ресурсы, сверяет
  SHA-256 и вызывает `ClipboardHost.PutContent`. Он кладёт текст (`CF_UNICODETEXT`) и/или
  PNG (`PNG` + `CF_DIB` для Paint и графических редакторов) и ставит маркер SiaDesk, чтобы
  не отправить собственный буфер обратно. В целевые папки text/image не пишутся.
- **Надёжность.** Новый `PassportStage2` использует `StageDir` этапа 1 с
  `Directory.CreateDirectory` при каждом обращении. Ошибка отдельного ресурса помечает
  сессию `failed` с причиной; progress bar клиента скрывается на `done/sent/error`,
  висящих полос нет. Временные `.siadesk-part-*` удаляются только для своего сбойного
  файла; уже записанные файлы и JSON-паспорт сохраняются.

## Темы и языки

`themes/luma-1.json` — тёплая, `themes/vectra-9.json` — тёмная космическая с HUD-уголками и нулевыми радиусами, `themes/kiber-7.json` — светлая учебная. Активная тема сохраняется в `config.json` как `ui_theme`, язык — `ui_language`; остальные поля `config.json` не перезаписываются.

Строки интерфейса лежат в `lang/ru.json`, `en.json`, `zh.json` и имеют одинаковый набор ключей. Ключи `server.*` описывают разделы пульта, общие `settings.*`, `footer.*`, `theme.*`, `tray.*` пришли из SiaBlank. При смене языка/темы окно пересобирается, сохраняя выбранный раздел и введённые значения формы. Технические журналы и сырые ответы службы не переводятся.

## Иконка и трей

Фирменный знак **Ss** — от **SiaDesk Server** (заглавная S — SiaDesk, строчная s — Server). Мастер `Assets/icon-ss-master.svg`, мультиразмерный `icon-ss.ico` 16–256 px, PNG-превью и производный `icon.ico` для exe. Тематические `Assets/tray-ss-luma-1.png`, `tray-ss-kiber-7.png`, `tray-ss-vectra-9.png` меняют `TrayIcon.Icon` и `Window.Icon` сразу при смене темы. Закрытие окна уводит в трей; полный выход — пункт меню трея «Выход». Кнопки выхода в шапке нет.

## Данные и совместимость

`config.json`: `port` локального API пульта, `server_port` службы, `book_number`, плюс `ui_theme`, `ui_language`. Старый `ui.json` SiaSettingsKit читается для шрифта/масштаба/запуска в трей/разворачивания; `template.log`, `siadesk_server_gui.log`, `credentials.bin` службы и `Clip`/`Clipboard` не меняют формат. `credentials.bin` и ключи не попадают в сборку и документацию.

Служба ищется рядом: `AppInfo.BaseDir/../SiaDeskService/SiaDeskService.exe`. Поэтому пульт остаётся в `RELEASE-LOCAL\SiaDesk\SiaDeskServer`, рядом с `SiaDeskService`.

## Сборка и проверка

Выпуск — только через SiaPublish по `build.json` (режим debug, локальная видимость, без GitHub). `Directory.Build.props` направляет `bin/obj` в `SiaSync-Build\Projects\SiaDeskServer`. В артефакты входят exe, нативные библиотеки, `themes`, `lang`, `Assets`; `showcase/` содержит паспорта RU/EN/ZH и превью трёх тем. Проверка: `dotnet build` для синтаксиса, SiaVault scan, SiaPublish check/publish, живой рендер 7 разделов и 3×3 тем/языков, сверка SHA-256 исходников и exe `SiaDeskService` до/после.
