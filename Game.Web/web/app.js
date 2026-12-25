import { createApiClient } from "./api.js";
import { createArenaRenderer } from "./arena.js";

const SESSION_KEY = "actor_arena_session";

const PRESET_LABELS = {
  "classic-duel": "Классическая дуэль (1200×800, 100 HP)",
  "rapid-skirmish": "Быстрая схватка (1000×680, 60 HP)",
  "asteroid-gauntlet": "Пояс астероидов (1400×900, 120 HP)"
};

const RULE_NAME_LABELS = {
  "Arena Width": "Ширина арены",
  "Arena Height": "Высота арены",
  "Ship Health": "Прочность корабля",
  "Meteorites": "Количество метеоритов",
  "Max Ticks": "Лимит тиков матча",
  "Torpedo Damage": "Урон торпеды",
  "Reload Ticks": "Перезарядка (тики)",
  "Max Speed": "Макс. скорость корабля",
  "Bot Fallback": "Подключать бота при ожидании",
  "Heavy Torpedoes": "Тяжёлые торпеды",
  "Rapid Reload": "Быстрая перезарядка",
  "Dense Asteroid Field": "Плотное поле астероидов",
  "Overdrive Thrusters": "Форсированные двигатели",
  "Reinforced Hull": "Усиленный корпус",
  "Bot Fallback Enabled": "Автоподбор бота включён"
};

const RULE_ID_LABELS = {
  "arena-width": "Ширина арены",
  "arena-height": "Высота арены",
  "ship-health": "Прочность корабля",
  "meteorite-count": "Количество метеоритов",
  "max-ticks": "Лимит тиков матча",
  "projectile-damage": "Урон торпеды",
  "fire-cooldown": "Перезарядка (тики)",
  "ship-max-speed": "Макс. скорость корабля",
  "bot-fallback": "Подключать бота при ожидании"
};

const MATCH_STATUS_LABELS = {
  Active: "ИДЁТ БОЙ",
  Completed: "ЗАВЕРШЁН",
  Cancelled: "ОТМЕНЁН",
  IDLE: "ОЖИДАНИЕ"
};

const COMPLETION_REASON_LABELS = {
  ShipDestroyed: "корабль уничтожен",
  PlayerForfeited: "выход из матча (сдача)",
  TimeLimit: "истёк лимит времени",
  Draw: "ничья"
};

function formatPresetLabel(ruleSetId) {
  return PRESET_LABELS[ruleSetId] || ruleSetId;
}

function formatRuleName(rule) {
  return RULE_NAME_LABELS[rule.name] || RULE_ID_LABELS[rule.ruleId] || rule.name;
}

function formatRuleValue(value) {
  if (value === "true") {
    return "да";
  }
  if (value === "false") {
    return "нет";
  }
  return value;
}

function formatMatchStatus(status) {
  return MATCH_STATUS_LABELS[status] || status || "ОЖИДАНИЕ";
}

function formatCompletionReason(reason) {
  return COMPLETION_REASON_LABELS[reason] || reason || "-";
}

const state = {
  accessToken: "",
  playerId: "",
  sessionId: "",
  expiresAtUtc: "",
  activeView: "pregame",
  selectedRuleSetId: "classic-duel",
  presets: [],
  availableRules: [],
  readModel: null,
  activeMatchId: "",
  myShipId: "",
  createdLobbyCode: "",
  pendingChallengeId: "",
  otpExpiresAtMs: 0,
  otpCooldownEndMs: 0,
  lastCompletedMatchId: "",
  logs: []
};

const timers = {
  health: null,
  matchmaking: null,
  snapshot: null,
  stats: null,
  otpCountdown: null
};

let arenaRenderer = null;

const elements = {
  authScreen: document.getElementById("auth-screen"),
  appShell: document.getElementById("app-shell"),
  authHealthBadge: document.getElementById("auth-health-badge"),
  sidebarHealth: document.getElementById("sidebar-health"),
  authCardTitle: document.getElementById("auth-card-title"),
  authCardSubtitle: document.getElementById("auth-card-subtitle"),
  authTabs: document.getElementById("auth-tabs"),
  tabLogin: document.getElementById("tab-login"),
  tabRegister: document.getElementById("tab-register"),
  authAlert: document.getElementById("auth-alert"),
  loginForm: document.getElementById("login-form"),
  loginIdentifier: document.getElementById("login-identifier"),
  loginPassword: document.getElementById("login-password"),
  toggleLoginPassword: document.getElementById("toggle-login-password"),
  registerForm: document.getElementById("register-form"),
  registerPlayerId: document.getElementById("register-player-id"),
  registerPlayerHint: document.getElementById("register-player-hint"),
  registerEmail: document.getElementById("register-email"),
  registerPassword: document.getElementById("register-password"),
  registerPasswordHint: document.getElementById("register-password-hint"),
  registerPasswordConfirm: document.getElementById("register-password-confirm"),
  toggleRegisterPassword: document.getElementById("toggle-register-password"),
  verifyForm: document.getElementById("verify-form"),
  verifyPlayerLabel: document.getElementById("verify-player-label"),
  otpCells: Array.from(document.querySelectorAll(".otp-cell")),
  otpTtl: document.getElementById("otp-ttl"),
  otpCooldown: document.getElementById("otp-cooldown"),
  verifyBack: document.getElementById("verify-back"),
  sidebarPlayerId: document.getElementById("sidebar-player-id"),
  sidebarSessionExp: document.getElementById("sidebar-session-exp"),
  sidebarLogout: document.getElementById("sidebar-logout"),
  profileLogout: document.getElementById("profile-logout"),
  globalBanner: document.getElementById("global-banner"),
  presetSelect: document.getElementById("preset-select"),
  matchmakingBadge: document.getElementById("matchmaking-badge"),
  queueInfo: document.getElementById("queue-info"),
  queuePosition: document.getElementById("queue-position"),
  queueElapsed: document.getElementById("queue-elapsed"),
  btnFindMatch: document.getElementById("btn-find-match"),
  btnCancelMatch: document.getElementById("btn-cancel-match"),
  btnStartBot: document.getElementById("btn-start-bot"),
  btnOpenActiveMatch: document.getElementById("btn-open-active-match"),
  btnCreateLobby: document.getElementById("btn-create-lobby"),
  btnCloseLobby: document.getElementById("btn-close-lobby"),
  createdLobbyBox: document.getElementById("created-lobby-box"),
  createdLobbyCode: document.getElementById("created-lobby-code"),
  btnCopyCode: document.getElementById("btn-copy-code"),
  joinLobbyInput: document.getElementById("join-lobby-input"),
  btnJoinLobby: document.getElementById("btn-join-lobby"),
  btnSelectRules: document.getElementById("btn-select-rules"),
  rulesScopeHint: document.getElementById("rules-scope-hint"),
  rulesReadModelMeta: document.getElementById("rules-read-model-meta"),
  rulesList: document.getElementById("rules-list"),
  arenaCanvas: document.getElementById("arena-canvas"),
  arenaMatchId: document.getElementById("arena-match-id"),
  arenaFit: document.getElementById("arena-fit"),
  arenaZoomIn: document.getElementById("arena-zoom-in"),
  arenaZoomOut: document.getElementById("arena-zoom-out"),
  arenaForfeit: document.getElementById("arena-forfeit"),
  arenaBackLobby: document.getElementById("arena-back-lobby"),
  hudTick: document.getElementById("hud-tick"),
  hudStatus: document.getElementById("hud-status"),
  hudMyHp: document.getElementById("hud-my-hp"),
  hudMySpeed: document.getElementById("hud-my-speed"),
  hudMyAngle: document.getElementById("hud-my-angle"),
  hudMyCd: document.getElementById("hud-my-cd"),
  hudMyScore: document.getElementById("hud-my-score"),
  arenaResultOverlay: document.getElementById("arena-result-overlay"),
  resultTitle: document.getElementById("result-title"),
  resultSummary: document.getElementById("result-summary"),
  resultMeta: document.getElementById("result-meta"),
  resultReturnBtn: document.getElementById("result-return-btn"),
  statsSummary: document.getElementById("stats-summary"),
  workerCards: document.getElementById("worker-cards"),
  eventLog: document.getElementById("event-log"),
  profileKv: document.getElementById("profile-kv"),
  btnRefreshStats: document.getElementById("btn-refresh-stats"),
  btnRefreshProfile: document.getElementById("btn-refresh-profile")
};

const api = createApiClient(
  () => state.accessToken,
  () => handleUnauthorized()
);

function addLog(message, isError = false) {
  const timestamp = new Date().toLocaleTimeString("ru-RU");
  state.logs.unshift({ timestamp, message, isError });
  if (state.logs.length > 40) {
    state.logs.pop();
  }
  renderLogs();
}

function renderLogs() {
  elements.eventLog.innerHTML = "";
  if (state.logs.length === 0) {
    const empty = document.createElement("div");
    empty.className = "log-entry";
    empty.textContent = "События отсутствуют.";
    elements.eventLog.appendChild(empty);
    return;
  }
  for (const entry of state.logs) {
    const row = document.createElement("div");
    row.className = `log-entry${entry.isError ? " log-entry--error" : ""}`;
    row.textContent = `[${entry.timestamp}] ${entry.message}`;
    elements.eventLog.appendChild(row);
  }
}

function showAlert(target, message, kind = "info") {
  target.className = `alert alert--${kind}`;
  target.textContent = message;
  target.classList.remove("hidden");
}

function hideAlert(target) {
  target.classList.add("hidden");
}

function saveSession(payload) {
  state.accessToken = payload.accessToken || "";
  state.playerId = payload.playerId || "";
  state.sessionId = payload.sessionId || "";
  state.expiresAtUtc = payload.expiresAtUtc || payload.sessionExpiresAtUtc || "";
  sessionStorage.setItem(
    SESSION_KEY,
    JSON.stringify({
      accessToken: state.accessToken,
      playerId: state.playerId,
      sessionId: state.sessionId,
      expiresAtUtc: state.expiresAtUtc
    })
  );
}

function resetArenaUi() {
  elements.arenaMatchId.textContent = "Нет матча";
  elements.arenaResultOverlay.classList.add("hidden");
  elements.arenaForfeit.classList.add("hidden");
  elements.hudTick.textContent = "0";
  elements.hudStatus.textContent = "ОЖИДАНИЕ";
  elements.hudMyHp.textContent = "-";
  elements.hudMySpeed.textContent = "-";
  elements.hudMyAngle.textContent = "-";
  elements.hudMyCd.textContent = "-";
  elements.hudMyScore.textContent = "-";
  arenaRenderer?.updateSnapshot(null, state.playerId);
}

function clearSession() {
  state.accessToken = "";
  state.playerId = "";
  state.sessionId = "";
  state.expiresAtUtc = "";
  state.activeMatchId = "";
  state.myShipId = "";
  state.createdLobbyCode = "";
  state.lastCompletedMatchId = "";
  resetArenaUi();
  sessionStorage.removeItem(SESSION_KEY);
}

function handleUnauthorized() {
  clearSession();
  stopAuthenticatedTimers();
  showAuthScreen();
  showAlert(elements.authAlert, "Сессия истекла или была отозвана. Выполните вход повторно.", "error");
}

function setHealthBadge(badgeEl, isOnline) {
  const dot = badgeEl.querySelector(".status-dot");
  const text = badgeEl.querySelector("span:last-child");
  dot.className = `status-dot ${isOnline ? "status-dot--online" : "status-dot--offline"}`;
  text.textContent = isOnline ? "Сервер онлайн" : "Нет связи";
}

async function pollHealth() {
  try {
    const result = await api.healthCheck();
    const ok = result?.status === "running";
    setHealthBadge(elements.authHealthBadge, ok);
    setHealthBadge(elements.sidebarHealth, ok);
  } catch {
    setHealthBadge(elements.authHealthBadge, false);
    setHealthBadge(elements.sidebarHealth, false);
  }
}

function formatDuration(ms) {
  const totalSeconds = Math.max(0, Math.ceil(ms / 1000));
  const mins = String(Math.floor(totalSeconds / 60)).padStart(2, "0");
  const secs = String(totalSeconds % 60).padStart(2, "0");
  return `${mins}:${secs}`;
}

function switchAuthTab(tabName) {
  hideAlert(elements.authAlert);
  const isLogin = tabName === "login";
  const isRegister = tabName === "register";
  const isVerify = tabName === "verify";

  elements.authTabs.classList.toggle("hidden", isVerify);
  elements.tabLogin.classList.toggle("is-active", isLogin);
  elements.tabLogin.setAttribute("aria-selected", String(isLogin));
  elements.tabRegister.classList.toggle("is-active", isRegister);
  elements.tabRegister.setAttribute("aria-selected", String(isRegister));

  elements.loginForm.classList.toggle("hidden", !isLogin);
  elements.registerForm.classList.toggle("hidden", !isRegister);
  elements.verifyForm.classList.toggle("hidden", !isVerify);

  if (isLogin) {
    elements.authCardTitle.textContent = "Вход в лобби";
    elements.authCardSubtitle.textContent = "Используйте никнейм или email и пароль.";
  } else if (isRegister) {
    elements.authCardTitle.textContent = "Регистрация игрока";
    elements.authCardSubtitle.textContent = "На указанный email придет одноразовый код подтверждения.";
  } else {
    elements.authCardTitle.textContent = "Подтверждение почты";
    elements.authCardSubtitle.textContent = "Введите 6-значный код из письма Mailpit.";
    elements.otpCells[0]?.focus();
  }
}

function showAuthScreen() {
  elements.authScreen.classList.remove("hidden");
  elements.appShell.classList.add("hidden");
  switchAuthTab("login");
}

function showAppShell() {
  elements.authScreen.classList.add("hidden");
  elements.appShell.classList.remove("hidden");
  elements.sidebarPlayerId.textContent = state.playerId || "-";
  elements.sidebarSessionExp.textContent = state.expiresAtUtc
    ? `До ${new Date(state.expiresAtUtc).toLocaleTimeString("ru-RU")}`
    : "Сессия активна";

  if (!arenaRenderer) {
    arenaRenderer = createArenaRenderer(elements.arenaCanvas, updateArenaHud);
  }

  switchView("pregame");
  startAuthenticatedTimers();
  void loadInitialAuthenticatedData();
}

function switchView(viewName) {
  state.activeView = viewName;
  document.querySelectorAll(".view-section").forEach((section) => {
    section.classList.toggle("hidden", section.id !== `view-${viewName}`);
  });
  document.querySelectorAll(".nav-btn").forEach((button) => {
    button.classList.toggle("is-active", button.dataset.view === viewName);
  });

  if (viewName === "arena" && arenaRenderer) {
    arenaRenderer.resetFit();
    if (state.activeMatchId) {
      void pollMatchSnapshot();
    } else {
      resetArenaUi();
    }
  }
  if (viewName === "telemetry") {
    void refreshServerStats();
  }
  if (viewName === "profile") {
    void refreshProfile();
  }
}

function startAuthenticatedTimers() {
  stopAuthenticatedTimers();
  timers.matchmaking = setInterval(() => void pollMatchmakingStatus(), 1500);
  timers.snapshot = setInterval(() => {
    if (state.activeMatchId && state.activeView === "arena") {
      void pollMatchSnapshot();
    }
  }, 100);
  timers.stats = setInterval(() => {
    if (state.activeView === "telemetry") {
      void refreshServerStats();
    }
  }, 2500);
}

function stopAuthenticatedTimers() {
  for (const key of ["matchmaking", "snapshot", "stats"]) {
    if (timers[key]) {
      clearInterval(timers[key]);
      timers[key] = null;
    }
  }
}

async function loadInitialAuthenticatedData() {
  await Promise.all([refreshProfile(), loadRulePresets(), pollMatchmakingStatus()]);
}

async function loadRulePresets() {
  try {
    const data = await api.getRulePresets();
    state.presets = data.presets || [];
    state.availableRules = data.availableRules || [];
    elements.presetSelect.innerHTML = "";
    for (const preset of state.presets) {
      const option = document.createElement("option");
      option.value = preset.ruleSetId;
      option.textContent = formatPresetLabel(preset.ruleSetId);
      elements.presetSelect.appendChild(option);
    }
    if (state.presets.length > 0 && !state.presets.some((item) => item.ruleSetId === state.selectedRuleSetId)) {
      state.selectedRuleSetId = state.presets[0].ruleSetId;
    }
    elements.presetSelect.value = state.selectedRuleSetId;
    await refreshRuleReadModel();
  } catch (error) {
    addLog(`Ошибка загрузки пресетов: ${error.message}`, true);
  }
}

async function refreshRuleReadModel() {
  try {
    const model = await api.getRuleReadModel(state.selectedRuleSetId, state.createdLobbyCode || undefined);
    state.readModel = model;
    renderRuleReadModel();
  } catch (error) {
    addLog(`Ошибка загрузки модели чтения правил: ${error.message}`, true);
  }
}

function renderRuleReadModel() {
  const model = state.readModel;
  elements.rulesList.innerHTML = "";
  const inLobby = Boolean(state.createdLobbyCode);
  if (elements.rulesScopeHint) {
    elements.rulesScopeHint.textContent = inLobby
      ? `Изменения действуют только для приватного лобби ${state.createdLobbyCode} и не влияют на другие комнаты.`
      : "Создайте приватное лобби, чтобы менять правила для матча 1×1. Вне лобби настройки применяются только к вашей тренировке с ботом.";
  }
  if (!model) {
    elements.rulesReadModelMeta.textContent = "Нет данных модели чтения.";
    return;
  }

  const updatedText = model.updatedAtUtc ? new Date(model.updatedAtUtc).toLocaleTimeString("ru-RU") : "-";
  const scopeLabel = inLobby ? `Лобби: ${state.createdLobbyCode}` : "Личные (бот)";
  elements.rulesReadModelMeta.textContent = `${scopeLabel} · Набор: ${formatPresetLabel(model.ruleSetId)} · Утверждено: ${(model.approvedRules || []).length} · Обновлено: ${updatedText}`;

  const approvedById = new Map((model.approvedRules || []).map((rule) => [rule.ruleId, rule.value]));
  for (const rule of model.availableRules || []) {
    const isApproved = approvedById.get(rule.ruleId) === rule.value;
    const card = document.createElement("div");
    card.className = `rule-item${isApproved ? " is-approved" : ""}`;

    const topRow = document.createElement("div");
    topRow.className = "rule-row";
    const nameEl = document.createElement("strong");
    nameEl.textContent = formatRuleName(rule);
    const valueEl = document.createElement("span");
    valueEl.className = "badge mono";
    valueEl.textContent = formatRuleValue(rule.value);
    topRow.append(nameEl, valueEl);

    const idEl = document.createElement("span");
    idEl.className = "field-hint mono";
    idEl.textContent = `${RULE_ID_LABELS[rule.ruleId] || rule.ruleId} (${rule.ruleId})`;

    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = `btn btn--sm ${isApproved ? "btn--danger" : "btn--secondary"}`;
    btn.textContent = isApproved ? "Отменить" : "Утвердить";
    btn.addEventListener("click", async () => {
      try {
        const lobbyCode = state.createdLobbyCode || undefined;
        if (isApproved) {
          state.readModel = await api.unapproveRule(state.selectedRuleSetId, rule.ruleId, lobbyCode);
          addLog(`Правило отменено: ${formatRuleName(rule)} (${lobbyCode || "лично"})`);
        } else {
          state.readModel = await api.approveRule(state.selectedRuleSetId, rule, lobbyCode);
          addLog(`Правило утверждено: ${formatRuleName(rule)}=${formatRuleValue(rule.value)} (${lobbyCode || "лично"})`);
        }
        renderRuleReadModel();
      } catch (error) {
        showAlert(elements.globalBanner, error.message, "error");
        addLog(`Ошибка изменения правила: ${error.message}`, true);
      }
    });

    card.append(topRow, idEl, btn);
    elements.rulesList.appendChild(card);
  }
}

async function pollMatchmakingStatus() {
  try {
    const status = await api.getMatchmakingStatus();
    if (status.state === "Queued") {
      elements.matchmakingBadge.className = "badge badge--amber";
      elements.matchmakingBadge.textContent = "Поиск соперника";
      elements.queueInfo.classList.remove("hidden");
      elements.queuePosition.textContent = String(status.queuePosition || 1);
      elements.queueElapsed.textContent = `${status.elapsedSeconds || 0} с`;
      elements.btnFindMatch.classList.add("hidden");
      elements.btnCancelMatch.classList.remove("hidden");
    } else if (status.state === "Matched" && status.matchId) {
      elements.matchmakingBadge.className = "badge badge--mint";
      elements.matchmakingBadge.textContent = status.isBotMatch ? "Матч с ботом" : "Матч найден";
      elements.queueInfo.classList.add("hidden");
      elements.btnFindMatch.classList.remove("hidden");
      elements.btnCancelMatch.classList.add("hidden");
      elements.btnOpenActiveMatch.classList.remove("hidden");

      if (state.activeMatchId !== status.matchId && state.lastCompletedMatchId !== status.matchId) {
        openMatchArena(status.matchId);
      }
    } else {
      elements.matchmakingBadge.className = "badge badge--blue";
      elements.matchmakingBadge.textContent = "Ожидание";
      elements.queueInfo.classList.add("hidden");
      elements.btnFindMatch.classList.remove("hidden");
      elements.btnCancelMatch.classList.add("hidden");
      if (!state.activeMatchId) {
        elements.btnOpenActiveMatch.classList.add("hidden");
      }
    }
  } catch {
    // Silent on periodic poll unless 401 triggers redirect
  }
}

function openMatchArena(matchId) {
  state.activeMatchId = matchId;
  state.myShipId = "";
  if (state.createdLobbyCode) {
    state.createdLobbyCode = "";
    elements.createdLobbyBox.classList.add("hidden");
    elements.btnCloseLobby.classList.add("hidden");
  }
  elements.arenaMatchId.textContent = matchId;
  elements.arenaResultOverlay.classList.add("hidden");
  elements.arenaForfeit.classList.remove("hidden");
  elements.btnOpenActiveMatch.classList.remove("hidden");
  addLog(`Подключение к матчу: ${matchId}`);
  switchView("arena");
}

async function pollMatchSnapshot() {
  if (!state.activeMatchId || !arenaRenderer) {
    return;
  }
  try {
    const snapshot = await api.getMatchSnapshot(state.activeMatchId);
    const participant = (snapshot.participants || []).find((item) => item.playerId === state.playerId);
    if (participant) {
      state.myShipId = participant.shipId;
    }
    arenaRenderer.updateSnapshot(snapshot, state.playerId);
  } catch (error) {
    addLog(`Ошибка чтения снимка: ${error.message}`, true);
  }
}

function updateArenaHud(snapshot) {
  elements.hudTick.textContent = String(snapshot.tick || 0);
  elements.hudStatus.textContent = formatMatchStatus(snapshot.status);

  const myShip = (snapshot.items || []).find(
    (item) => item.type === "Ship" && item.owner === state.playerId
  );
  if (myShip) {
    elements.hudMyHp.textContent = `${myShip.health}/${myShip.maxHealth}`;
    elements.hudMySpeed.textContent = String(myShip.thrust);
    elements.hudMyAngle.textContent = `${myShip.angleDegrees}°`;
    elements.hudMyCd.textContent = String(myShip.cooldownTicks);
    elements.hudMyScore.textContent = String(myShip.score);
  }

  if (snapshot.status === "Completed") {
    state.lastCompletedMatchId = snapshot.matchId;
    elements.arenaForfeit.classList.add("hidden");
    const won = snapshot.winnerPlayerId && snapshot.winnerPlayerId === state.playerId;
    const draw = !snapshot.winnerPlayerId;
    elements.resultTitle.textContent = draw ? "Ничья" : won ? "Победа" : "Поражение";
    elements.resultSummary.textContent = draw
      ? "Бой завершился без победителя."
      : `Победитель: ${snapshot.winnerPlayerId}`;
    elements.resultMeta.textContent = `Причина: ${formatCompletionReason(snapshot.completionReason)} · Тик: ${snapshot.tick}`;
    elements.arenaResultOverlay.classList.remove("hidden");
  }
}

async function sendShipCommand(command, extraArgs = {}) {
  if (!state.activeMatchId || !state.myShipId) {
    return;
  }
  try {
    await api.sendGameCommand(state.activeMatchId, command, {
      itemId: state.myShipId,
      ...extraArgs
    });
  } catch (error) {
    addLog(`Команда ${command} отклонена: ${error.message}`, true);
  }
}

async function refreshServerStats() {
  try {
    const stats = await api.getServerStats();
    elements.statsSummary.innerHTML = "";
    const summaryEntries = [
      ["Рабочих потоков", stats.workerCount],
      ["Активных матчей", stats.activeMatches],
      ["Всего матчей", stats.totalMatches],
      ["В очереди поиска", stats.queuedPlayers]
    ];
    for (const [label, value] of summaryEntries) {
      const card = document.createElement("div");
      card.className = "kv-item";
      card.innerHTML = `<span class="kv-label">${label}</span><span class="kv-value mono"><strong>${value}</strong></span>`;
      elements.statsSummary.appendChild(card);
    }

    elements.workerCards.innerHTML = "";
    for (const worker of stats.workers || []) {
      const card = document.createElement("article");
      card.className = "glass-card panel-card";
      card.innerHTML = `
        <div class="panel-head">
          <h3>Worker #${worker.threadId}</h3>
          <span class="badge badge--mint">active</span>
        </div>
        <div class="kv-grid">
          <div class="kv-item"><span class="kv-label">Игр</span><span class="kv-value mono">${worker.gameCount}</span></div>
          <div class="kv-item"><span class="kv-label">Входящая очередь</span><span class="kv-value mono">${worker.pendingInputMessages}</span></div>
          <div class="kv-item"><span class="kv-label">Команд в очередях</span><span class="kv-value mono">${worker.totalQueuedCommandCount}</span></div>
        </div>
      `;
      elements.workerCards.appendChild(card);
    }
  } catch (error) {
    addLog(`Ошибка телеметрии: ${error.message}`, true);
  }
}

async function refreshProfile() {
  try {
    const profile = await api.getLobbyStatus();
    state.playerId = profile.playerId;
    state.sessionId = profile.sessionId;
    state.expiresAtUtc = profile.sessionExpiresAtUtc;
    elements.sidebarPlayerId.textContent = profile.playerId;
    elements.sidebarSessionExp.textContent = `До ${new Date(profile.sessionExpiresAtUtc).toLocaleTimeString("ru-RU")}`;

    elements.profileKv.innerHTML = "";
    const entries = [
      ["Player ID", profile.playerId],
      ["Session ID", profile.sessionId],
      ["Вход в лобби", new Date(profile.enteredAtUtc).toLocaleString("ru-RU")],
      ["Истечение сессии", new Date(profile.sessionExpiresAtUtc).toLocaleString("ru-RU")],
      ["Статус", profile.status]
    ];
    for (const [label, value] of entries) {
      const item = document.createElement("div");
      item.className = "kv-item";
      const labelEl = document.createElement("span");
      labelEl.className = "kv-label";
      labelEl.textContent = label;
      const valueEl = document.createElement("span");
      valueEl.className = "kv-value mono";
      valueEl.textContent = value;
      item.append(labelEl, valueEl);
      elements.profileKv.appendChild(item);
    }
  } catch (error) {
    addLog(`Ошибка профиля: ${error.message}`, true);
  }
}

function wirePasswordToggle(buttonEl, inputEl) {
  buttonEl.addEventListener("click", () => {
    inputEl.type = inputEl.type === "password" ? "text" : "password";
  });
}

function wireOtpInputs() {
  elements.otpCells.forEach((cell, index) => {
    cell.addEventListener("input", () => {
      cell.value = cell.value.replace(/\D/g, "").slice(0, 1);
      if (cell.value && index < elements.otpCells.length - 1) {
        elements.otpCells[index + 1].focus();
      }
    });
    cell.addEventListener("keydown", (event) => {
      if (event.key === "Backspace" && !cell.value && index > 0) {
        elements.otpCells[index - 1].focus();
      }
    });
    cell.addEventListener("paste", (event) => {
      event.preventDefault();
      const digits = (event.clipboardData?.getData("text") || "").replace(/\D/g, "").slice(0, 6);
      elements.otpCells.forEach((target, idx) => {
        target.value = digits[idx] || "";
      });
      const focusIdx = Math.min(digits.length, elements.otpCells.length - 1);
      elements.otpCells[focusIdx]?.focus();
    });
  });
}

function startOtpCountdown(expiresAtUtc) {
  if (timers.otpCountdown) {
    clearInterval(timers.otpCountdown);
  }
  state.otpExpiresAtMs = new Date(expiresAtUtc).getTime();
  state.otpCooldownEndMs = Date.now() + 60000;
  const update = () => {
    const now = Date.now();
    elements.otpTtl.textContent = formatDuration(state.otpExpiresAtMs - now);
    elements.otpCooldown.textContent = formatDuration(state.otpCooldownEndMs - now);
  };
  update();
  timers.otpCountdown = setInterval(update, 500);
}

function wireEvents() {
  elements.tabLogin.addEventListener("click", () => switchAuthTab("login"));
  elements.tabRegister.addEventListener("click", () => switchAuthTab("register"));
  elements.verifyBack.addEventListener("click", () => switchAuthTab("login"));

  wirePasswordToggle(elements.toggleLoginPassword, elements.loginPassword);
  wirePasswordToggle(elements.toggleRegisterPassword, elements.registerPassword);
  wireOtpInputs();

  elements.registerPlayerId.addEventListener("input", () => {
    const value = elements.registerPlayerId.value.trim();
    const valid = /^[a-zA-Z0-9][a-zA-Z0-9_-]{2,31}$/.test(value);
    elements.registerPlayerHint.className = `field-hint ${value.length === 0 ? "" : valid ? "field-hint--ok" : "field-hint--error"}`;
    elements.registerPlayerHint.textContent = valid ? "Корректный никнейм" : "От 3 до 32 символов: латиница, цифры, _ или -";
  });

  elements.registerPassword.addEventListener("input", () => {
    const len = elements.registerPassword.value.length;
    const valid = len >= 8 && len <= 128;
    elements.registerPasswordHint.className = `field-hint ${len === 0 ? "" : valid ? "field-hint--ok" : "field-hint--error"}`;
    elements.registerPasswordHint.textContent = valid ? "Длина пароля корректна" : "Требуется 8..128 символов";
  });

  elements.loginForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    hideAlert(elements.authAlert);
    const identifier = elements.loginIdentifier.value.trim();
    const password = elements.loginPassword.value;
    try {
      const result = await api.login(identifier, password);
      saveSession(result);
      elements.loginPassword.value = "";
      addLog(`Вход выполнен: playerId=${result.playerId}`);
      showAppShell();
    } catch (error) {
      showAlert(elements.authAlert, error.message, "error");
    }
  });

  elements.registerForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    hideAlert(elements.authAlert);
    const playerId = elements.registerPlayerId.value.trim();
    const email = elements.registerEmail.value.trim();
    const password = elements.registerPassword.value;
    const confirm = elements.registerPasswordConfirm.value;
    if (password !== confirm) {
      showAlert(elements.authAlert, "Пароли не совпадают.", "error");
      return;
    }
    try {
      const result = await api.register(playerId, email, password);
      state.pendingChallengeId = result.challengeId;
      elements.verifyPlayerLabel.textContent = result.playerId;
      elements.registerPassword.value = "";
      elements.registerPasswordConfirm.value = "";
      elements.otpCells.forEach((cell) => {
        cell.value = "";
      });
      startOtpCountdown(result.expiresAtUtc);
      switchAuthTab("verify");
      showAlert(elements.authAlert, "Код подтверждения отправлен в Mailpit.", "success");
    } catch (error) {
      showAlert(elements.authAlert, error.message, "error");
    }
  });

  elements.verifyForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    hideAlert(elements.authAlert);
    const code = elements.otpCells.map((cell) => cell.value.trim()).join("");
    if (code.length !== 6) {
      showAlert(elements.authAlert, "Введите все 6 цифр кода.", "error");
      return;
    }
    try {
      const result = await api.verify(state.pendingChallengeId, code);
      saveSession(result);
      elements.otpCells.forEach((cell) => {
        cell.value = "";
      });
      if (timers.otpCountdown) {
        clearInterval(timers.otpCountdown);
      }
      addLog(`Email подтвержден: playerId=${result.playerId}`);
      showAppShell();
    } catch (error) {
      showAlert(elements.authAlert, error.message, "error");
    }
  });

  document.querySelectorAll(".nav-btn").forEach((button) => {
    button.addEventListener("click", () => switchView(button.dataset.view));
  });

  const performLogout = async () => {
    try {
      await api.logout();
    } catch {
      // Clear local session regardless of network state
    }
    clearSession();
    stopAuthenticatedTimers();
    showAuthScreen();
  };
  elements.sidebarLogout.addEventListener("click", performLogout);
  elements.profileLogout.addEventListener("click", performLogout);

  elements.presetSelect.addEventListener("change", () => {
    state.selectedRuleSetId = elements.presetSelect.value;
    void refreshRuleReadModel();
  });

  elements.btnSelectRules.addEventListener("click", async () => {
    try {
      if (state.createdLobbyCode) {
        await refreshRuleReadModel();
      } else {
        state.readModel = await api.selectRuleSet(state.selectedRuleSetId);
        renderRuleReadModel();
      }
      showAlert(elements.globalBanner, `Обновлены правила: ${formatPresetLabel(state.selectedRuleSetId)}`, "success");
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnFindMatch.addEventListener("click", async () => {
    hideAlert(elements.globalBanner);
    try {
      const status = await api.joinMatchmaking(state.selectedRuleSetId);
      addLog(`Поиск матча: state=${status.state}, ruleSet=${state.selectedRuleSetId}`);
      if (status.matchId) {
        openMatchArena(status.matchId);
      } else {
        await pollMatchmakingStatus();
      }
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnCancelMatch.addEventListener("click", async () => {
    try {
      await api.cancelMatchmaking();
      addLog("Поиск матча отменен.");
      await pollMatchmakingStatus();
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnStartBot.addEventListener("click", async () => {
    hideAlert(elements.globalBanner);
    try {
      const status = await api.startBotTraining(state.selectedRuleSetId);
      if (status.matchId) {
        openMatchArena(status.matchId);
      }
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnOpenActiveMatch.addEventListener("click", () => {
    if (state.activeMatchId) {
      switchView("arena");
    }
  });

  elements.btnCreateLobby.addEventListener("click", async () => {
    hideAlert(elements.globalBanner);
    try {
      const lobby = await api.createPrivateLobby(state.selectedRuleSetId);
      state.createdLobbyCode = lobby.inviteCode;
      elements.createdLobbyCode.textContent = lobby.inviteCode;
      elements.createdLobbyBox.classList.remove("hidden");
      elements.btnCloseLobby.classList.remove("hidden");
      await refreshRuleReadModel();
      addLog(`Создано приватное лобби: code=${lobby.inviteCode}`);
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnCloseLobby.addEventListener("click", async () => {
    if (!state.createdLobbyCode) {
      return;
    }
    try {
      await api.closePrivateLobby(state.createdLobbyCode);
      state.createdLobbyCode = "";
      elements.createdLobbyBox.classList.add("hidden");
      elements.btnCloseLobby.classList.add("hidden");
      await refreshRuleReadModel();
      addLog("Приватное лобби закрыто.");
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnCopyCode.addEventListener("click", async () => {
    if (!state.createdLobbyCode) {
      return;
    }
    try {
      await navigator.clipboard.writeText(state.createdLobbyCode);
      showAlert(elements.globalBanner, `Код ${state.createdLobbyCode} скопирован.`, "success");
    } catch {
      showAlert(elements.globalBanner, `Код лобби: ${state.createdLobbyCode}`, "info");
    }
  });

  elements.btnJoinLobby.addEventListener("click", async () => {
    hideAlert(elements.globalBanner);
    const code = elements.joinLobbyInput.value.trim().toUpperCase();
    if (!code) {
      showAlert(elements.globalBanner, "Введите код приватного лобби.", "error");
      return;
    }
    try {
      const joined = await api.joinPrivateLobby(code);
      elements.joinLobbyInput.value = "";
      openMatchArena(joined.matchId);
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.arenaFit.addEventListener("click", () => arenaRenderer?.resetFit());
  elements.arenaZoomIn.addEventListener("click", () => arenaRenderer?.zoomIn());
  elements.arenaZoomOut.addEventListener("click", () => arenaRenderer?.zoomOut());
  elements.arenaBackLobby.addEventListener("click", () => switchView("pregame"));
  elements.resultReturnBtn.addEventListener("click", () => {
    state.activeMatchId = "";
    state.myShipId = "";
    resetArenaUi();
    switchView("pregame");
    void pollMatchmakingStatus();
  });
  elements.arenaForfeit.addEventListener("click", async () => {
    if (!state.activeMatchId) {
      return;
    }
    try {
      await api.forfeitMatch(state.activeMatchId);
      addLog("Отправлена команда выхода из матча.");
    } catch (error) {
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  document.getElementById("ctrl-left").addEventListener("click", () => void sendShipCommand("Rotate", { deltaDegrees: -15 }));
  document.getElementById("ctrl-right").addEventListener("click", () => void sendShipCommand("Rotate", { deltaDegrees: 15 }));
  document.getElementById("ctrl-accel").addEventListener("click", () => void sendShipCommand("Accelerate", { delta: 3 }));
  document.getElementById("ctrl-brake").addEventListener("click", () => void sendShipCommand("Brake", { delta: 3 }));
  document.getElementById("ctrl-stop").addEventListener("click", () => void sendShipCommand("Stop"));
  document.getElementById("ctrl-fire").addEventListener("click", () => void sendShipCommand("Fire"));

  window.addEventListener("keydown", (event) => {
    if (state.activeView !== "arena" || !state.activeMatchId) {
      return;
    }
    if (["INPUT", "TEXTAREA", "SELECT"].includes(document.activeElement?.tagName || "")) {
      return;
    }
    const key = event.key.toLowerCase();
    if (key === "a" || key === "arrowleft") {
      event.preventDefault();
      void sendShipCommand("Rotate", { deltaDegrees: -15 });
    } else if (key === "d" || key === "arrowright") {
      event.preventDefault();
      void sendShipCommand("Rotate", { deltaDegrees: 15 });
    } else if (key === "w" || key === "arrowup") {
      event.preventDefault();
      void sendShipCommand("Accelerate", { delta: 3 });
    } else if (key === "s" || key === "arrowdown") {
      event.preventDefault();
      void sendShipCommand("Brake", { delta: 3 });
    } else if (key === "x") {
      event.preventDefault();
      void sendShipCommand("Stop");
    } else if (key === " ") {
      event.preventDefault();
      void sendShipCommand("Fire");
    }
  });

  elements.btnRefreshStats.addEventListener("click", () => void refreshServerStats());
  elements.btnRefreshProfile.addEventListener("click", () => void refreshProfile());
}

function restoreSession() {
  try {
    const raw = sessionStorage.getItem(SESSION_KEY);
    if (!raw) {
      return false;
    }
    const parsed = JSON.parse(raw);
    if (!parsed?.accessToken) {
      return false;
    }
    state.accessToken = parsed.accessToken;
    state.playerId = parsed.playerId || "";
    state.sessionId = parsed.sessionId || "";
    state.expiresAtUtc = parsed.expiresAtUtc || "";
    return true;
  } catch {
    return false;
  }
}

wireEvents();
renderLogs();
void pollHealth();
timers.health = setInterval(() => void pollHealth(), 8000);

if (restoreSession()) {
  showAppShell();
} else {
  showAuthScreen();
}
