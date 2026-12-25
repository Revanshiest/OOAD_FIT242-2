export class ApiError extends Error {
  constructor(status, errorCode, message) {
    super(message || errorCode || `HTTP ${status}`);
    this.status = status;
    this.errorCode = errorCode || "RequestFailed";
  }
}

export function createApiClient(getAccessToken, onUnauthorized) {
  async function request(path, options = {}) {
    const headers = {
      Accept: "application/json",
      ...(options.body ? { "Content-Type": "application/json" } : {}),
      ...(options.headers || {})
    };

    const token = getAccessToken();
    if (options.authenticated !== false && token) {
      headers.Authorization = `Bearer ${token}`;
    }

    const response = await fetch(path, {
      method: options.method || "GET",
      headers,
      body: options.body ? JSON.stringify(options.body) : undefined,
      cache: "no-store"
    });

    const rawText = await response.text();
    let payload = null;
    if (rawText) {
      try {
        payload = JSON.parse(rawText);
      } catch {
        payload = null;
      }
    }

    if (response.status === 401 && options.redirectOnUnauthorized !== false) {
      onUnauthorized();
    }

    if (!response.ok) {
      throw new ApiError(
        response.status,
        payload?.errorCode || payload?.rejectionReason || "RequestFailed",
        payload?.message || payload?.rejectionReason || `Request failed with status ${response.status}.`
      );
    }

    return payload;
  }

  return {
    healthCheck: () => request("/", { authenticated: false, redirectOnUnauthorized: false }),
    register: (playerId, email, password) =>
      request("/auth/register", {
        method: "POST",
        authenticated: false,
        redirectOnUnauthorized: false,
        body: { playerId, email, password }
      }),
    verify: (challengeId, code) =>
      request("/auth/verify", {
        method: "POST",
        authenticated: false,
        redirectOnUnauthorized: false,
        body: { challengeId, code }
      }),
    login: (identifier, password) =>
      request("/auth/login", {
        method: "POST",
        authenticated: false,
        redirectOnUnauthorized: false,
        body: { identifier, password }
      }),
    logout: () =>
      request("/auth/logout", {
        method: "POST",
        body: {}
      }),
    getLobbyStatus: () => request("/lobby/status"),
    getRulePresets: () => request("/rules/presets"),
    selectRuleSet: (ruleSetId) =>
      request("/rules/select", { method: "POST", body: { ruleSetId } }),
    approveRule: (ruleSetId, rule, inviteCode) =>
      request("/rules/approve", {
        method: "POST",
        body: inviteCode ? { ruleSetId, rule, inviteCode } : { ruleSetId, rule }
      }),
    unapproveRule: (ruleSetId, ruleId, inviteCode) =>
      request("/rules/unapprove", {
        method: "POST",
        body: inviteCode ? { ruleSetId, ruleId, inviteCode } : { ruleSetId, ruleId }
      }),
    getRuleReadModel: (ruleSetId, inviteCode) => {
      const query = inviteCode
        ? `ruleSetId=${encodeURIComponent(ruleSetId)}&inviteCode=${encodeURIComponent(inviteCode)}`
        : `ruleSetId=${encodeURIComponent(ruleSetId)}`;
      return request(`/rules/read-model?${query}`);
    },
    joinMatchmaking: (ruleSetId) =>
      request("/matchmaking/join", { method: "POST", body: { ruleSetId } }),
    startBotTraining: (ruleSetId) =>
      request("/matchmaking/training", { method: "POST", body: { ruleSetId } }),
    cancelMatchmaking: () =>
      request("/matchmaking/cancel", { method: "POST", body: {} }),
    getMatchmakingStatus: () => request("/matchmaking/status"),
    createPrivateLobby: (ruleSetId) =>
      request("/lobbies/create", { method: "POST", body: { ruleSetId } }),
    joinPrivateLobby: (inviteCode) =>
      request("/lobbies/join", { method: "POST", body: { inviteCode } }),
    closePrivateLobby: (inviteCode) =>
      request("/lobbies/close", { method: "POST", body: { inviteCode } }),
    getMatchSnapshot: (matchId) =>
      request(`/matches/${encodeURIComponent(matchId)}/snapshot`),
    forfeitMatch: (matchId) =>
      request(`/matches/${encodeURIComponent(matchId)}/forfeit`, { method: "POST", body: {} }),
    getServerStats: () => request("/server/stats"),
    sendGameCommand: (matchId, command, args) => {
      const token = getAccessToken();
      return request("/", {
        method: "POST",
        authenticated: false,
        redirectOnUnauthorized: false,
        body: {
          key: 0,
          id: matchId,
          token,
          command,
          args
        }
      });
    }
  };
}
