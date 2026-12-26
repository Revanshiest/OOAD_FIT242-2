# Онлайн-матчмейкинг, боевой цикл и веб-интерфейс

Документ описывает реализацию контура предыгры (`Game/Server/Pregame`), минимального живого боевого цикла (`Game/Server/Combat`), HTTP-API предыгры и арены (`Game/Server/Endpoint/PregameHttpRouteHandler.cs`), а также автономного веб-хоста `Game.Web` (чистые HTML5, CSS3, ES Modules, SVG и HTML5 Canvas 2D без этапа сборки клиента).

## 1. Запуск локального окружения

Для запуска игры вместе с Mailpit выполните `docker compose up --build --wait` из корня репозитория. [Инструкция по запуску и настройке портов](../README.md#быстрый-запуск-через-docker-compose) описывает контейнерное окружение. Ниже приведён способ запуска непосредственно на компьютере.

### 1.1 Почтовый сервер Mailpit (без Docker)

Для подтверждения email при регистрации новых аккаунтов запустите локальный Mailpit:

```powershell
mailpit
```

- SMTP: `127.0.0.1:1025`
- Web UI и HTTP API: `http://127.0.0.1:8025`

### 1.2 Запуск сервера и веб-интерфейса (localhost)

```powershell
dotnet run --project Game.Web/Game.Web.csproj --configuration Release -- --port 8080
```

После запуска:

- Веб-интерфейс: `http://127.0.0.1:8080/ui/`
- Health-check: `http://127.0.0.1:8080/` (`{"status":"running"}`)
- SQLite-база аутентификации: `data/auth-state.db` (переопределяется переменной окружения `AUTH_STORAGE_PATH`)

### 1.3 Запуск по локальной сети (`--lan <IPv4>`)

```powershell
dotnet run --project Game.Web/Game.Web.csproj --configuration Release -- --lan 192.168.1.25 --port 8080
```

Параметр `--lan` принимает адрес IPv4 (по умолчанию используется `127.0.0.1`). Поддерживаются дополнительные параметры:

- `--port <1..65535>` — порт HTTP-сервера (по умолчанию `8080`).
- `--workers <1..16>` — число рабочих потоков `WorkerPool`.
- `--web-root <path>` — каталог статических файлов (по умолчанию `<output>/web`).

В Windows для прослушивания не-loopback адреса через `HttpListener` может потребоваться однократная регистрация URL ACL от имени администратора:

```powershell
netsh http add urlacl url=http://192.168.1.25:8080/ user=DOMAIN\User
```

## 2. HTTP-API предыгры, арены и телеметрии

Все маршруты ниже требуют заголовок `Authorization: Bearer <accessToken>` и проверяют активную сессию через `IPregameEntryGateway`. Ответы API содержат `Cache-Control: no-store`. При отсутствии или недействительности сессии возвращается `401 Unauthorized`.

| Метод | Путь | Назначение |
|-------|------|------------|
| `POST` | `/matchmaking/join` | Постановка в очередь по `ruleSetId` (или мгновенный бой с ботом при `trainingWithBot: true`) |
| `POST` | `/matchmaking/training` | Мгновенный запуск тренировочного матча против серверного бота |
| `POST` | `/matchmaking/cancel` | Отмена активного поиска матча |
| `GET` | `/matchmaking/status` | Текущее состояние поиска, позиция, прошедшее время, активный `matchId` |
| `POST` | `/lobbies/create` | Создание приватного лобби по 6-символьному коду приглашения |
| `POST` | `/lobbies/join` | Присоединение по `inviteCode`. Пока политика не выбрала состав, поле `matchId` остаётся пустым |
| `POST` | `/lobbies/close` | Закрытие приватного лобби владельцем |
| `GET` | `/rules/presets` | Список пресетов правил и доступных опциональных правил |
| `POST` | `/rules/select` | Выбор набора правил и открытие окна выбора (`RuleSelectionReadModel`) |
| `POST` | `/rules/approve` | Утверждение отдельного правила (при передаче `inviteCode` — только для указанного приватного лобби) |
| `POST` | `/rules/replace` | Полная замена личных поправок или настроек лобби с проверкой всех значений |
| `POST` | `/rules/unapprove` | Отмена утверждённого правила (при передаче `inviteCode` — только для указанного приватного лобби) |
| `GET` | `/rules/read-model?ruleSetId=...&inviteCode=...` | Получение актуального `RuleSelectionReadModel` (личного или конкретного лобби) |
| `GET` | `/matches/{matchId}/snapshot` | Read-only снимок матча для участников (`403` для посторонних) |
| `POST` | `/matches/{matchId}/forfeit` | Постановка команды сдачи в очередь. Результат определяется режимом и возвращается в снимке матча |
| `GET` | `/server/stats` | Read-only телеметрия `WorkerPool.CollectStatistics()`, активные матчи и очередь |

Пример тела запроса к `/rules/replace` для игрока

```json
{"ruleSetId":"classic-duel","rules":{"ship-health":160,"bot-fallback":false}}
```

Для лобби укажите код приглашения. Сервер использует набор комнаты и проверяет владельца.

```json
{"inviteCode":"ABCDEF","rules":{"projectile-damage":40}}
```

При успехе сервер возвращает версию, базовые правила с ограничениями и действующие поправки. Ошибка проверки даёт HTTP 422, нарушение прав владельца даёт HTTP 403. Изменения становятся видны одновременно. Пустой объект `rules` сбрасывает выбор. Полный пример конфигурации сервера находится в [duel.json](../Game/Server/Rules/duel.json).

Снимок матча содержит `ruleVersion`, `participants[].teamId` и `winnerPlayerIds`. Поле `winnerPlayerId` заполнено только для единственного победителя. Ответ на сдачу подтверждает постановку команды в очередь полем `accepted`. Клиент запрашивает снимки до завершения матча.

Существующие маршруты `GET /`, `POST /`, `POST /auth/register`, `POST /auth/verify`, `POST /auth/login`, `POST /auth/logout` и `GET /lobby/status` сохранены без изменений.

## 3. Команды управления кораблем (`POST /`)

Каждая команда проверяется на принадлежность корабля (`Owner == AuthenticatedPlayerId`) на входе `Endpoint` через `GameItemOwnershipAdmissionRule` (HTTP `403 ForbiddenCommand`) и повторно внутри рабочего потока через `AuthorizedGameItemCommand`.

- `Rotate` — `{"itemId":"ship-1","deltaDegrees":15}` (или `"direction": 1|-1`).
- `Accelerate` — `{"itemId":"ship-1","delta":3}`.
- `Brake` — `{"itemId":"ship-1","delta":3}`.
- `Stop` — `{"itemId":"ship-1"}`.
- `Fire` — `{"itemId":"ship-1"}`.
- Обратная совместимость сохранена для `CreateItem` и `Move`.

Внутренние команды `Server.Match.Initialize`, `Server.Match.Tick` и `Server.Match.Forfeit` защищены префиксом `Server.` и отклоняются внешним `Endpoint`.

## 4. Сценарии ручной проверки

### 4.1 Одиночная игра против бота

1. Запустите `mailpit` и `Game.Web`.
2. Откройте `http://127.0.0.1:8080/ui/`.
3. Зарегистрируйте аккаунт, скопируйте код требуемой длины из `http://127.0.0.1:8025` и подтвердите email.
4. На экране «Обзор и Предыгра» нажмите «Запустить тренировку с ботом».
5. В открывшейся «Арене» управляйте кораблем клавишами `A`/`D` (поворот), `W`/`S` (тяга/тормоз), `X` (стоп), `Space` (выстрел) или экранными кнопками.

### 4.2 Игра вдвоем (две вкладки браузера или два устройства по LAN)

1. Запустите сервер с `--lan <IPv4>` (или на `127.0.0.1` для двух окон инкогнито).
2. Войдите под двумя разными аккаунтами.
3. Вариант А: на обоих клиентах выберите одинаковый набор правил и нажмите «Найти матч».
4. Вариант Б: первый игрок нажимает «Создать лобби» и копирует код; второй вводит код в поле «Код комнаты» и нажимает «Войти».
5. Оба клиента автоматически переключатся на живую Canvas-арену и смогут управлять только собственным кораблем до завершения матча.

## 5. Ключи IoC

Новые зависимости регистрируются через `RegisterIoCDependencyPregame` без изменения существующих ключей:

- `Server.Matchmaking.Configuration`
- `Server.Matchmaking.Pool`
- `Server.Matchmaking.LaunchPolicy`
- `Server.Pregame.RuleCatalog`
- `Server.Pregame.RuleApprovalPort`
- `Server.Pregame.RuleReadModelQuery`
- `Server.Pregame.MatchRegistry`
- `Server.Pregame.MatchCreationPort`
- `Server.Pregame.PrivateLobbyService`
- `Server.Pregame.TickCoordinator`
- `Server.Pregame.BotController`
- `Server.Pregame.HttpHandler`

### Подмена зависимостей области

До выполнения `RegisterIoCDependencyPregame.Execute` зарегистрируйте выбранные зависимости в текущей области IoC. Для незаданных зависимостей используется профиль дуэли. Выбор сохраняется на время жизни области.

| Ключ | Договор |
|---|---|
| `Server.Pregame.Mode` | `MatchMode` определяет правила формирования состава и поведение игрового режима |
| `Server.Matchmaking.LaunchPolicy` | `IMatchLaunchRulePolicy` выбирает участников из очереди или списка гостей с владельцем |
| `Server.Pregame.BotController` | `IBotController` формирует команды бота |
| `Server.Pregame.Launcher` | `IMatchLauncher` подтверждает запуск выбранного состава. Резервированием и фиксацией результата управляет общий модуль |
| `Server.Pregame.Scopes` | `IMatchScopeReader` предоставляет доступ к состоянию матча только для чтения |
| `Server.Pregame.FailureHandler` | `ICommandFailureHandler` обрабатывает исключения при отправке очередного шага конкретного матча |

Если запуск не подтверждён в течение трёх секунд, участники сохраняют позиции в очереди. Закрытое лобби возвращается в состояние до входа гостя. При сбое внешнего исполнителя сервер не повторяет запуск автоматически. Стандартный обработчик пропускает команду инициализации, если ожидание истекло до начала её выполнения.

Сценарии подмен проверяют `ModeContracts`, `TickPlanContracts` и `TickFailureTests`. Согласованность настроек проверяют `JsonRuleContracts`, `RuleImportTests` и `RulePropagationTests`.
