function keyValue([label, value]) {
  const item = document.createElement("div");
  item.className = "kv-item";
  const name = document.createElement("span");
  name.className = "kv-label";
  name.textContent = label;
  const text = document.createElement("span");
  text.className = "kv-value mono";
  text.textContent = value;
  item.append(name, text);
  return item;
}

export function bindTelemetry({ elements, state, api, addLog }) {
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
      elements.statsSummary.replaceChildren(...summaryEntries.map(keyValue));

      const cards = (stats.workers || []).map(worker => {
        const card = document.createElement("article");
        card.className = "glass-card panel-card";
        const heading = document.createElement("h3");
        heading.textContent = `Поток ${worker.threadId}`;
        const grid = document.createElement("div");
        grid.className = "kv-grid";
        grid.append(...[
          ["Игр", worker.gameCount], ["Входящая очередь", worker.pendingInputMessages],
          ["Команд в очередях", worker.totalQueuedCommandCount]
        ].map(keyValue));
        card.append(heading, grid);
        return card;
      });
      elements.workerCards.replaceChildren(...cards);
    } catch (error) {
      if (error.name === "AbortError") return;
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
      elements.profileKv.replaceChildren(...entries.map(keyValue));
    } catch (error) {
      if (error.name === "AbortError") return;
      addLog(`Ошибка профиля: ${error.message}`, true);
    }
  }

  elements.btnRefreshStats.addEventListener("click", () => void refreshServerStats());
  elements.btnRefreshProfile.addEventListener("click", () => void refreshProfile());
  return { refreshServerStats, refreshProfile };
}
