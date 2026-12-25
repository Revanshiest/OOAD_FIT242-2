# Модуль аутентификации и авторизации игроков

Документ описывает гибридную архитектуру модуля `Game/Server/Auth`, контракты доменных команд и событий, интеграцию с `GameServer.Endpoint` и контуром предыгры, конфигурацию SMTP-доставки через нативный Mailpit (без Docker) и зафиксированные отступления от эвристик `AGENTS.md`.

## 1. Слои и пространства имен

| Слой | Путь | Пространство имен | Ответственность |
|------|------|-------------------|-----------------|
| Домен | `Game/Server/Auth/Domain` | `GameServer.Auth.Domain` | Объекты-значения (`PlayerId`, `EmailAddress`, `PlayerPassword`, `PasswordHash`, `SessionId`, `VerificationChallengeId`), `Option<T>`, `AuthResult<T>`, конечные автоматы состояний, спецификации, доменные события и `AuthConfiguration` |
| Порты | `Game/Server/Auth/Ports` | `GameServer.Auth.Ports` | Контракты репозиториев, SMTP-шлюза, генератора секретов, хэшера паролей (`IPasswordHasher`), хэшера OTP/токенов и шины доменных событий |
| Приложение | `Game/Server/Auth/Application` | `GameServer.Auth.Application` | Команды, обработчики регистрации (OTP), входа (ник или email + пароль), подтверждения email, политика `EnterLobbyOnAuthPolicy`, управление сессиями, форматирование письма |
| Инфраструктура | `Game/Server/Auth/Infrastructure` | `GameServer.Auth.Infrastructure` | `CryptographicSecretGenerator`, `Sha256ContextSecretHasher`, `Pbkdf2PasswordHasher`, in-memory и SQLite-репозитории (`Infrastructure/Sqlite`, встроенный DDL `SqliteAuthSchema.sql`), `MailpitSmtpVerificationCodeMailGateway`, `AuthModuleFactory` |
| Предыгра (контракты) | `Game/Server/Auth/Pregame` | `GameServer.Auth.Pregame` | `AuthenticatedPlayerContext`, команды, события, `RuleSelectionReadModel`, порты расширения и `SessionValidatedPregameEntryGateway` |
| Транспорт | `Game/Server/Endpoint` | `GameServer.Endpoint` | `SessionTokenAuthenticator`, `CompositeAuthenticator`, `AuthHttpRoutes`, `AuthHttpRouteHandler`, адаптер в `HttpListenerEndpointAdapter` |
| IoC | `Game/Server/IoC` | `GameServer.IoC` | `RegisterIoCDependencyAuth` (новые ключи `Server.Auth.*`) |

Доменный слой не зависит от HTTP, SMTP и конкретных хранилищ. Паттерн Singleton в модуле не используется.

## 2. Поток команд и событий (гибридная модель)

Идентификатор игрока `id` равен нормализованному уникальному никнейму (`PlayerId`, длина `3..32`, символы `[a-z0-9_-]`, первый символ буква или цифра). Адрес электронной почты (`EmailAddress`) нормализуется и проверяется по длине (до 254 символов, локальная часть до 64) и структуре RFC. Пароль (`PlayerPassword`) имеет длину `8..128` символов и не может состоять только из пробелов.

Ветка регистрации (с подтверждением email через OTP):
1. Команда `CreateAccountCommand(playerId, email, password)`.
2. Проверка уникальности `PlayerId` и `EmailAddress`, проверка cooldown повторной отправки OTP.
3. Хэширование пароля через `Pbkdf2PasswordHasher` (`PBKDF2-SHA256`, соль `16` байт, по умолчанию `600000` итераций). Открытый пароль не сохраняется.
4. Генерация одноразового кода через `RandomNumberGenerator`, отправка на `email` через `IVerificationCodeMailGateway`. При ошибке или таймауте SMTP заявка не сохраняется и аккаунт не создается.
5. Сохранение `VerificationChallenge` с `CodeHash` (SHA-256, привязанным к `otp-v1|challengeId|playerId|code`) и `PendingPasswordHash`.
6. Команда `ConfirmVerificationCodeCommand(challengeId, code)`: проверка состояния, TTL и хэша (`CryptographicOperations.FixedTimeEquals`), атомарный переход в `Verified`, создание активного `PlayerAccount` с `PasswordHash` и публикация `PlayerAuthenticatedOnRegistrationEvent` («игрок прошел аут.»).

Ветка входа (никнейм или email + пароль, без письма):
1. Команда `LoginAccountCommand(identifier, password)`.
2. Если `identifier` содержит `@`, поиск ведется по `EmailAddress`, иначе по `PlayerId`.
3. Проверка пароля через `Pbkdf2PasswordHasher.Verify` (`CryptographicOperations.FixedTimeEquals`). При отсутствии аккаунта выполняется фиктивная проверка (`VerifyAgainstDummy`) и возвращается единый код `InvalidCredentials`.
4. При успешной проверке публикуется `PlayerAuthorizedOnLoginEvent` («игрок прошел авт.»).

Политика перехода в лобби:
- `EnterLobbyOnAuthPolicy` подписана на оба события (`PlayerAuthenticatedOnRegistrationEvent` и `PlayerAuthorizedOnLoginEvent`).
- При получении любого события политика автоматически запускает `EnterLobbyCommand` («пустить в лобби»).
- `EnterLobbyCommandHandler` выпускает `IssuedPlayerSession` с `PlayerId` (`id = ник`), `SessionId`, временем выпуска и истечения, сохраняет только хэш токена (`session-v1|accessToken`), записывает `LobbyEntry` и публикует `PlayerEnteredLobbyEvent` («запуск игрока в лобби»).

## 3. Контракты контура «предыгра»

Точка входа в предыгру — `IPregameEntryGateway.Authorize(rawAccessToken)`, возвращающий `AuthResult<AuthenticatedPlayerContext>`. Невалидные, просроченные и отозванные сессии отклоняются.

Зафиксированы неизменяемые контракты для трех веток схемы:
- Поиск матча: `OrderStartGameCommand`, `MatchSearchStartedEvent`, `EnqueuePlayerInMatchmakingPoolCommand`, `ClientQueuedForMatchEvent`, `IMatchLaunchRulePolicy`, `EnterMatchCommand`, `PlayersLaunchedIntoMatchEvent`, `StartMatchWithPlayersCommand`, `MatchCreationStartedEvent`, `GetGameRulesCommand`, `GameRulesRetrievedEvent`.
- Утверждение правил: `ApproveRuleInRuleListCommand`, `RuleProcessingStartedEvent`, `AddRuleToGameRuleListCommand`, `SelectedRuleIncludedInGameRulesEvent`.
- Выбор правил и модель чтения: `StartSelectingGameRulesCommand`, `RuleSelectionModeEnteredEvent`, `OpenRuleSelectionWindowCommand`, `RuleSelectionWindowOpenedEvent`, `RuleSelectionReadModel`, `IPregameRuleSelectionReadModelQuery`.

## 4. Безопасность и граничные условия

- Генерация OTP, соли пароля и токенов сессий выполняется исключительно через `System.Security.Cryptography.RandomNumberGenerator`.
- Открытые пароли, OTP-коды и токены сессий не сохраняются в репозиториях, не записываются в логи и не возвращаются в сообщениях об ошибках.
- Сравнение хэшей паролей, OTP и токенов сессий выполняется через `CryptographicOperations.FixedTimeEquals`.
- TTL OTP и сессий проверяется через инжектируемый `TimeProvider`: момент `now == expiresAtUtc` допустим, `now > expiresAtUtc` отклоняется.
- Повторная отправка OTP ограничена `ResendCooldown` по `PlayerId` и `EmailAddress`.
- Конкурентные подтверждения одной заявки разрешаются атомарным `TryUpdate` по ссылочному равенству неизменяемых записей: ровно один вызов переводит заявку в `Verified`, остальные получают `ChallengeAlreadyUsed`.
- Команды с префиксом `Server.` по-прежнему отклоняются внешним `Endpoint` с кодом `ForbiddenCommand`.
- Права владения игровыми объектами (`Owner = PlayerId`):
  - `GameItemProperty.Owner` хранит нормализованный `PlayerId` владельца и автоматически сохраняется при миграции/снимках `GameSnapshotService`.
  - После успешной проверки сессии через `SessionTokenAuthenticator` (напрямую или внутри `CompositeAuthenticator`) `Endpoint` проставляет серверное поле `InboundMessage.AuthenticatedPlayerId` (значение из входного JSON клиента игнорируется).
  - `JsonServerCommandDeserializer` автоматически назначает `Owner` при `CreateItem` (и отклоняет попытку подменить поле `owner` в JSON) и оборачивает `Move` в `AuthorizedGameItemCommand` с проверкой `GameItemOwnershipPolicy.EnsureCanControl` на потоке актора игры.
  - Опциональное правило допуска `GameItemOwnershipAdmissionRule` позволяет отклонять несанкционированные `Move` и подмену `owner` уже на входе `Endpoint` с кодом `ForbiddenCommand` (HTTP `403`).
  - Неаутентифицированные через сессию внутренние/legacy-режимы (`WhitelistTokenAuthenticator`, `HmacMessageAuthenticator`) сохраняют прежнее поведение без регрессий.

## 5. HTTP-маршруты и коды ответов

Существующие контракты `GET /` (health-check и query-команды) и `POST /` (JSON-команды) сохранены без изменений.

| Метод | Путь | Вход | Успешный ответ |
|-------|------|------|----------------|
| `POST` | `/auth/register` | `{"playerId":"...","email":"...","password":"..."}` | `202 Accepted` (`challengeId`, `playerId`, `flowType`, `expiresAtUtc`) |
| `POST` | `/auth/verify` | `{"challengeId":"...","code":"..."}` | `200 OK` (`playerId`, `sessionId`, `accessToken`, `issuedAtUtc`, `expiresAtUtc`, `flowType`, `lobbyEnteredAtUtc`) |
| `POST` | `/auth/login` | `{"identifier":"...","password":"..."}` (поддерживаются алиасы `playerId` и `email`) | `200 OK` (`playerId`, `sessionId`, `accessToken`, `issuedAtUtc`, `expiresAtUtc`, `flowType`, `lobbyEnteredAtUtc`) |
| `POST` | `/auth/logout` | Заголовок `Authorization: Bearer <token>` или `{"accessToken":"..."}` | `200 OK` (`{"revoked":true}`) |
| `GET` | `/lobby/status` | Заголовок `Authorization: Bearer <token>` | `200 OK` (`playerId`, `sessionId`, `enteredAtUtc`, `sessionExpiresAtUtc`, `status`) |

Соответствие ошибок: некорректный JSON — `400`; неверный метод — `405`; неизвестный маршрут — `404`; невалидный ввод (`InvalidPlayerId`, `InvalidEmail`, `InvalidPassword`, `InvalidVerificationCode`) — `422`; неверные учетные данные (`InvalidCredentials`) и ошибки сессии — `401`; дубликат или повторное использование (`PlayerIdAlreadyExists`, `EmailAlreadyExists`, `ChallengeAlreadyUsed`) — `409`; отсутствующая заявка — `404`; истекший OTP — `410`; превышение лимита попыток или cooldown — `429`; сбой SMTP — `502`; таймаут SMTP — `504`.

## 6. Ключи IoC

Внешние сборки `Common/core.dll` и `Common/scopes.dll`, а также ранее существовавшие ключи IoC не изменялись. `RegisterIoCDependencyAuth` регистрирует в текущем скоупе:

- `Server.Auth.Configuration`
- `Server.Auth.Module`
- `Server.Auth.Service`
- `Server.Auth.SessionAuthenticator`
- `Server.Auth.PregameEntryGateway`
- `Server.Auth.HttpHandler`
- `Server.Auth.CompositeAuthenticator`

## 7. Конфигурация и переменные окружения

| Переменная окружения | Параметр `AuthConfiguration` | Значение по умолчанию |
|----------------------|------------------------------|-----------------------|
| `AUTH_SMTP_HOST` | `SmtpHost` | `127.0.0.1` |
| `AUTH_SMTP_PORT` | `SmtpPort` | `1025` |
| `AUTH_SMTP_SENDER` | `SenderAddress` | `no-reply@game-server.local` |
| `AUTH_SMTP_TIMEOUT_SECONDS` | `SmtpTimeout` | `5` |
| `AUTH_OTP_LENGTH` | `VerificationCodeLength` | `6` |
| `AUTH_OTP_TTL_SECONDS` | `VerificationCodeTimeToLive` | `300` |
| `AUTH_OTP_MAX_ATTEMPTS` | `MaximumVerificationAttempts` | `5` |
| `AUTH_OTP_COOLDOWN_SECONDS` | `ResendCooldown` | `60` |
| `AUTH_SESSION_TTL_SECONDS` | `SessionTimeToLive` | `3600` |
| `AUTH_PASSWORD_HASH_ITERATIONS` | `PasswordHashIterations` | `600000` (минимум `10000`) |
| `AUTH_STORAGE_PATH` | `StoragePath` | `data/auth-state.db` |

Для продакшн-запуска (`RegisterIoCDependencyAuth` без подмены шлюза и `AuthModuleFactory.CreatePersistent`) аккаунты, хэши паролей, OTP-заявки, сессии и записи лобби сохраняются в SQLite (`Microsoft.Data.Sqlite`, режим `WAL`, `UNIQUE`-индексы на `player_id`, `email` и `token_hash`). Схема таблиц хранится в отдельном встроенном ресурсе `SqliteAuthSchema.sql`. Конкурентные обновления выполняются условным `UPDATE ... WHERE` с проверкой `rowsAffected == 1`. В БД хранятся только хэши (PBKDF2 и SHA-256), открытые пароли, коды и токены не записываются. Директория `data/` добавлена в `.gitignore`.

Автоматизированные unit-тесты используют `AuthModuleFactory.Create` (in-memory); SQLite-персистентность покрыта тестами `SqliteAuthPersistenceTests`.

## 8. Локальный запуск Mailpit без Docker

Установка через WinGet (Windows):

```powershell
winget install -e --id axllent.mailpit
```

Альтернативный способ: скачать архив `mailpit-windows-amd64.zip` со страницы релизов `https://github.com/axllent/mailpit/releases`, распаковать `mailpit.exe` и запустить напрямую.

Запуск локального сервера (SMTP на `127.0.0.1:1025`, Web UI и HTTP API на `http://127.0.0.1:8025`):

```powershell
mailpit
```

Проверка доставленных писем через HTTP API Mailpit:

```powershell
curl.exe -s http://127.0.0.1:8025/api/v1/messages
```

Автоматизированные тесты в `dotnet test` используют `InMemoryVerificationCodeMailGateway` и не требуют запущенного Mailpit.

## 9. Зафиксированные отступления от эвристик AGENTS.md

- `MailpitSmtpVerificationCodeMailGateway` использует стандартный `System.Net.Mail.SmtpClient` с блоком `try/catch` для преобразования сетевых сбоев и таймаутов в типизированные значения `AuthErrorCode` без утечки внутренних деталей.
- `AuthHttpRouteHandler.ParseJsonObject` использует `try/catch (JsonException)` на транспортной границе разбора недоверенного JSON.
- In-memory репозитории используют потокобезопасный `ConcurrentDictionary` как внутренний примитив хранения с неизменяемыми записями и атомарным `TryUpdate`; во внешнем API возвращаются только неизменяемые типы и `Option<T>`.
- `HttpListenerEndpointAdapter` сохраняет существующий императивный цикл чтения потока `ReadBoundedRequestBody` с ограничением размера тела для минимизации аллокаций на транспортной границе.
- Конструкторы DI-сервисов принимают более 3 инфраструктурных зависимостей в пределах исключения F1.
