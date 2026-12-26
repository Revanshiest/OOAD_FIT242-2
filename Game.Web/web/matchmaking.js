export function bindMatchmaking({ api, state, elements, addLog, showAlert, hideAlert, switchView, openMatchArena, refreshRuleReadModel }) {
  function showStatus(status) {
    const waiting = status.state === "Queued";
    const matched = status.state === "Matched" && status.matchId;
    const labels = {
      Idle: ["blue", "Ожидание"],
      Queued: ["amber", "Поиск соперника"],
      Matched: ["mint", status.isBotMatch ? "Матч с ботом" : "Матч найден"]
    };
    const [color, label] = labels[status.state] || labels.Idle;
    elements.matchmakingBadge.className = `badge badge--${color}`;
    elements.matchmakingBadge.textContent = label;
    elements.queueInfo.classList.toggle("hidden", !waiting);
    elements.queuePosition.textContent = String(status.queuePosition || 1);
    elements.queueElapsed.textContent = `${status.elapsedSeconds || 0} с`;
    elements.btnFindMatch.classList.toggle("hidden", waiting);
    elements.btnCancelMatch.classList.toggle("hidden", !waiting);
    elements.btnOpenActiveMatch.classList.toggle("hidden", !matched && !state.activeMatchId);
    if (matched && state.activeMatchId !== matched && state.lastCompletedMatchId !== matched) openMatchArena(matched);
  }

  let sequence = 0;
  async function pollMatchmakingStatus() {
    const current = ++sequence;
    try {
      const status = await api.getMatchmakingStatus();
      if (current === sequence) showStatus(status);
    } catch (error) {
      if (error.name === "AbortError") return;
      if (error.name !== "AbortError") elements.matchmakingBadge.textContent = "Статус недоступен";
    }
  }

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
      if (error.name === "AbortError") return;
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  elements.btnCancelMatch.addEventListener("click", async () => {
    try {
      await api.cancelMatchmaking();
      addLog("Поиск матча отменен.");
      await pollMatchmakingStatus();
    } catch (error) {
      if (error.name === "AbortError") return;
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
      if (error.name === "AbortError") return;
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
      if (error.name === "AbortError") return;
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
      if (error.name === "AbortError") return;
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
      if (joined.matchId) openMatchArena(joined.matchId);
      else showAlert(elements.globalBanner, "Ожидание остальных участников лобби.");
    } catch (error) {
      if (error.name === "AbortError") return;
      showAlert(elements.globalBanner, error.message, "error");
    }
  });

  return { pollMatchmakingStatus };
}
