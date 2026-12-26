import { createArenaRenderer } from "./arena.js";
import { bindControls } from "./controls.js";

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

function formatMatchStatus(status) {
  return MATCH_STATUS_LABELS[status] || status || "ОЖИДАНИЕ";
}

function formatCompletionReason(reason) {
  return COMPLETION_REASON_LABELS[reason] || reason || "-";
}

export function bindMatchView({ state, elements, api, addLog, showAlert, switchView, refreshRuleReadModel }) {
  let arenaRenderer = null;
  let requestId = 0;
  let reading = false;

  function activate() {
    arenaRenderer ??= createArenaRenderer(elements.arenaCanvas, updateArenaHud);
    arenaRenderer.resetFit();
    if (state.activeMatchId) void pollMatchSnapshot();
    else resetArenaUi();
  }

  function deactivate() {
    requestId++;
    reading = false;
    arenaRenderer?.destroy();
    arenaRenderer = null;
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

  function openMatchArena(matchId) {
    state.activeMatchId = matchId;
    state.myShipId = "";
    if (state.createdLobbyCode) {
      state.createdLobbyCode = "";
      void refreshRuleReadModel();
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
    if (reading || !state.activeMatchId || !arenaRenderer || state.activeMatchId === state.lastCompletedMatchId) {
      return;
    }
    reading = true;
    const id = ++requestId;
    const match = state.activeMatchId;
    try {
      const snapshot = await api.getMatchSnapshot(state.activeMatchId);
      if (requestId !== id || match !== state.activeMatchId || state.activeView !== "arena") return;
      const participant = (snapshot.participants || []).find((item) => item.playerId === state.playerId);
      if (participant) {
        state.myShipId = participant.shipId;
      }
      arenaRenderer.updateSnapshot(snapshot, state.playerId);
    } catch (error) {
      if (error.name === "AbortError") return;
      if (requestId === id) addLog(`Ошибка чтения снимка: ${error.message}`, true);
    } finally {
      if (requestId === id) reading = false;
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
      elements.hudMyAngle.textContent = `${myShip.angleDegrees} град.`;
      elements.hudMyCd.textContent = String(myShip.cooldownTicks);
      elements.hudMyScore.textContent = String(myShip.score);
    }

    if (snapshot.status === "Completed") {
      state.lastCompletedMatchId = snapshot.matchId;
      elements.arenaForfeit.classList.add("hidden");
      const winners = snapshot.winnerPlayerIds ?? [snapshot.winnerPlayerId].filter(Boolean);
      const won = winners.includes(state.playerId);
      const draw = !winners.length;
      elements.resultTitle.textContent = draw ? "Ничья" : won ? "Победа" : "Поражение";
      elements.resultSummary.textContent = draw
        ? "Бой завершился без победителя."
        : `Победители: ${winners.join(", ")}`;
      elements.resultMeta.textContent = `Причина: ${formatCompletionReason(snapshot.completionReason)} / Тик: ${snapshot.tick}`;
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
      if (error.name === "AbortError") return;
      addLog(`Команда ${command} отклонена: ${error.message}`, true);
    }
  }

  elements.arenaFit.addEventListener("click", () => arenaRenderer?.resetFit());
  elements.arenaZoomIn.addEventListener("click", () => arenaRenderer?.zoomIn());
  elements.arenaZoomOut.addEventListener("click", () => arenaRenderer?.zoomOut());
  elements.arenaBackLobby.addEventListener("click", () => switchView("pregame"));
  elements.resultReturnBtn.addEventListener("click", () => {
    state.activeMatchId = "";
    state.myShipId = "";
    resetArenaUi();
    switchView("pregame");

  });
  elements.arenaForfeit.addEventListener("click", async () => {
    if (!state.activeMatchId) {
      return;
    }
    try {
      await api.forfeitMatch(state.activeMatchId);
      addLog("Отправлена команда выхода из матча.");
    } catch (error) {
      if (error.name === "AbortError") return;
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  bindControls(document, () => state.activeView === "arena" && state.activeMatchId
    && state.lastCompletedMatchId !== state.activeMatchId, sendShipCommand);
  return { activate, deactivate, openMatchArena, pollMatchSnapshot, resetArenaUi };
}
