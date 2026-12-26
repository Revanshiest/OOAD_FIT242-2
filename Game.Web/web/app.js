import { createApiClient } from "./api.js";
import { getElements } from "./elements.js";
import { bindAuthentication } from "./auth.js";
import { bindTelemetry } from "./telemetry.js";
import { bindMatchView } from "./match-view.js";
import { bindMatchmaking } from "./matchmaking.js";
import { bindRules } from "./rules.js";

function start() {
  const SESSION_KEY = "actor_arena_session";

  const state = {
    accessToken: "",
    playerId: "",
    sessionId: "",
    expiresAtUtc: "",
    activeView: "pregame",
    selectedRuleSetId: "",
    readModel: null,
    activeMatchId: "",
    myShipId: "",
    createdLobbyCode: "",
    pendingChallengeId: "",
    otpExpiresAtMs: 0,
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

  const elements = getElements();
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
    state.logs.forEach(entry => {
      const row = document.createElement("div");
      row.className = `log-entry${entry.isError ? " log-entry--error" : ""}`;
      row.textContent = `[${entry.timestamp}] ${entry.message}`;
      elements.eventLog.appendChild(row);
    });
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

  function clearSession() {
    state.accessToken = "";
    state.playerId = "";
    state.sessionId = "";
    state.expiresAtUtc = "";
    state.activeMatchId = "";
    state.myShipId = "";
    state.createdLobbyCode = "";
    state.lastCompletedMatchId = "";
    matchView.deactivate();
    matchView.resetArenaUi();
    clearRuleSelection();
    state.logs = [];
    renderLogs();
    elements.createdLobbyCode.textContent = "";
    elements.joinLobbyInput.value = "";
    elements.globalBanner.textContent = "";
    hideAlert(elements.globalBanner);
    elements.createdLobbyBox.classList.add("hidden");
    elements.btnCloseLobby.classList.add("hidden");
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

    if (viewName !== "arena") matchView.deactivate();
    const activate = { arena: matchView.activate, telemetry: refreshServerStats, profile: refreshProfile };
    void activate[viewName]?.();
  }

  function startAuthenticatedTimers() {
    stopAuthenticatedTimers();
    timers.matchmaking = setInterval(() => void pollMatchmakingStatus(), 1500);
    timers.snapshot = setInterval(() => {
      if (state.activeMatchId && state.activeView === "arena") {
        void matchView.pollMatchSnapshot();
      }
    }, 100);
    timers.stats = setInterval(() => {
      if (state.activeView === "telemetry") {
        void refreshServerStats();
      }
    }, 2500);
  }

  function stopAuthenticatedTimers() {
    api.cancelPending();
    ["matchmaking", "snapshot", "stats"].forEach(key => {
      if (timers[key]) {
        clearInterval(timers[key]);
        timers[key] = null;
      }
    });
  }

  async function loadInitialAuthenticatedData() {
    await Promise.all([refreshProfile(), loadRulePresets(), pollMatchmakingStatus()]);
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
  const shared = { state, elements, api, addLog, showAlert, hideAlert };
  const { switchAuthTab } = bindAuthentication({ ...shared, timers, saveSession, showAppShell });
  const { refreshServerStats, refreshProfile } = bindTelemetry(shared);
  const { refreshRuleReadModel, loadRulePresets, clearRuleSelection } = bindRules(shared);
  const matchView = bindMatchView({ ...shared, switchView, refreshRuleReadModel });
  const { pollMatchmakingStatus } = bindMatchmaking({
    ...shared, switchView, openMatchArena: matchView.openMatchArena, refreshRuleReadModel
  });
  document.querySelectorAll(".nav-btn").forEach((button) => {
    button.addEventListener("click", () => switchView(button.dataset.view));
  });

  const performLogout = async () => {
    try {
      await api.logout();
    } catch {
      showAlert(elements.authAlert, "Не удалось подтвердить выход на сервере.", "error");
    }
    clearSession();
    stopAuthenticatedTimers();
    showAuthScreen();
  };
  elements.sidebarLogout.addEventListener("click", performLogout);
  elements.profileLogout.addEventListener("click", performLogout);

  renderLogs();
  void pollHealth();
  timers.health = setInterval(() => void pollHealth(), 8000);

  if (restoreSession()) {
    showAppShell();
  } else {
    showAuthScreen();
  }

}

start();
