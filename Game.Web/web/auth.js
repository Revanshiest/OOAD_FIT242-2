export function normalizeCode(raw, length) {
  const code = raw.replace(/\s/g, "");
  return /^\d+$/.test(code) && code.length === length ? code : null;
}

export function bindAuthentication({ state, timers, elements, api, showAlert, hideAlert, addLog, saveSession, showAppShell }) {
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

    const captions = {
      login: ["Вход в лобби", "Используйте идентификатор игрока или адрес электронной почты и пароль."],
      register: ["Регистрация игрока", "На указанный адрес придет одноразовый код."],
      verify: ["Подтверждение почты", `Введите код из письма. Количество цифр: ${state.codeLength}.`]
    };
    [elements.authCardTitle.textContent, elements.authCardSubtitle.textContent] = captions[tabName];
    if (isVerify) elements.code.focus();
    if (!isVerify) clearInterval(timers.otpCountdown);
  }

  function wirePasswordToggle(buttonEl, inputEl) {
    buttonEl.addEventListener("click", () => {
      inputEl.type = inputEl.type === "password" ? "text" : "password";
    });
  }

  function startOtpCountdown(expiresAtUtc) {
    if (timers.otpCountdown) {
      clearInterval(timers.otpCountdown);
    }
    state.otpExpiresAtMs = new Date(expiresAtUtc).getTime();

    const update = () => {
      const now = Date.now();
      elements.otpTtl.textContent = formatDuration(state.otpExpiresAtMs - now);

    };
    update();
    timers.otpCountdown = setInterval(update, 500);
  }

  elements.tabLogin.addEventListener("click", () => switchAuthTab("login"));
  elements.tabRegister.addEventListener("click", () => switchAuthTab("register"));
  elements.verifyBack.addEventListener("click", () => switchAuthTab("login"));

  wirePasswordToggle(elements.toggleLoginPassword, elements.loginPassword);
  wirePasswordToggle(elements.toggleRegisterPassword, elements.registerPassword);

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
      if (error.name === "AbortError") return;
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
      state.codeLength = result.codeLength;
      elements.verifyPlayerLabel.textContent = result.playerId;
      elements.registerPassword.value = "";
      elements.registerPasswordConfirm.value = "";
      elements.code.value = "";
      startOtpCountdown(result.expiresAtUtc);
      switchAuthTab("verify");
      showAlert(elements.authAlert, "Код подтверждения отправлен на почту.", "success");
    } catch (error) {
      if (error.name === "AbortError") return;
      showAlert(elements.authAlert, error.message, "error");
    }
  });

  elements.verifyForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    hideAlert(elements.authAlert);
    const code = normalizeCode(elements.code.value, state.codeLength);
    if (!code) {
      showAlert(elements.authAlert, `Ожидается цифр: ${state.codeLength}.`, "error");
      return;
    }
    try {
      const result = await api.verify(state.pendingChallengeId, code);
      saveSession(result);
      elements.code.value = "";
      if (timers.otpCountdown) {
        clearInterval(timers.otpCountdown);
      }
      addLog(`Email подтвержден: playerId=${result.playerId}`);
      showAppShell();
    } catch (error) {
      if (error.name === "AbortError") return;
      showAlert(elements.authAlert, error.message, "error");
    }
  });
  return { switchAuthTab };
}
