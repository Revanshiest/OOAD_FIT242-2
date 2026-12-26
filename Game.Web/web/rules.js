function element(tag, className, text) {
  const node = document.createElement(tag);
  node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function editor(rule, value) {
  const input = element(rule.range ? "input" : "select", rule.range ? "input mono" : "select");
  if (rule.range) {
    input.type = "number";
    input.min = rule.range.minimum;
    input.max = rule.range.maximum;
    input.step = 1;
    input.required = true;
  } else {
    input.add(new Option("Да", "true"));
    input.add(new Option("Нет", "false"));
  }
  input.id = `rule-${rule.ruleId}`;
  input.value = value;
  return input;
}

function card(rule, approved, apply) {
  const value = approved.get(rule.ruleId) ?? rule.value;
  const changed = approved.has(rule.ruleId);
  const form = element("form", `rule-item${changed ? " is-approved" : ""}`);
  const input = editor(rule, value);
  const label = element("label", "rule-row", rule.name);
  label.htmlFor = input.id;
  const range = rule.range ? ` (${input.min}..${input.max})` : "";
  const hint = element("span", "field-hint mono", `${rule.ruleId}${range}`);
  const actions = element("div", "rule-row");
  const save = element("button", "btn btn--sm btn--secondary", "Применить");
  const reset = element("button", "btn btn--sm", "Сбросить");
  reset.type = "button";
  reset.disabled = !changed;
  reset.title = `Значение набора: ${rule.value}`;
  reset.addEventListener("click", () => apply(rule, rule.value));
  form.addEventListener("submit", event => {
    event.preventDefault();
    apply(rule, input.value);
  });
  actions.append(save, reset);
  form.append(label, hint, input, actions);
  return form;
}

export function bindRules({ api, state, elements, showAlert }) {
  const raw = document.getElementById("rules-json");
  const status = document.getElementById("rules-status");
  const replace = document.getElementById("rules-apply-json");
  let generation = 0;

  function report(message, kind) {
    status.className = `field-hint field-hint--${kind}`;
    status.textContent = message;
  }

  function render(model) {
    state.readModel = model;
    const lobby = state.createdLobbyCode;
    elements.presetSelect.disabled = Boolean(lobby);
    elements.rulesScopeHint.textContent = lobby
      ? `Изменения действуют только для лобби ${lobby}. Настройки может менять создатель до запуска матча.`
      : "Личные настройки действуют в тренировке. В общем поиске учитывается только разрешение подбора бота.";
    const approved = new Map(model.approvedRules.map(rule => [rule.ruleId, rule.value]));
    const scope = lobby ? `Лобби ${lobby}` : "Личные настройки";
    elements.rulesReadModelMeta.textContent = `${scope} / ${model.ruleSetId} / ${model.version} / Изменено: ${approved.size}`;
    elements.rulesList.replaceChildren(...model.availableRules.map(rule => card(rule, approved, apply)));
    const overrides = Object.fromEntries(model.availableRules.filter(rule => approved.has(rule.ruleId))
      .map(rule => [rule.ruleId, rule.range ? Number(approved.get(rule.ruleId)) : approved.get(rule.ruleId) === "true"]));
    raw.value = JSON.stringify(overrides, null, 2);
    replace.disabled = false;
  }

  async function update(request, message = "") {
    const current = ++generation;
    const id = state.selectedRuleSetId;
    const code = state.createdLobbyCode || undefined;
    elements.rulesList.inert = true;
    replace.disabled = true;
    try {
      const result = await request(id, code);
      if (current !== generation || !state.accessToken || id !== state.selectedRuleSetId
          || code !== (state.createdLobbyCode || undefined)) return;
      render(result);
      report(message, "ok");
    } catch (error) {
      if (error.name === "AbortError" || current !== generation) return;
      report(error instanceof SyntaxError ? "Проверьте синтаксис JSON." : error.message, "error");
    } finally {
      if (current === generation) {
        elements.rulesList.inert = false;
        replace.disabled = !state.readModel;
      }
    }
  }

  function apply(rule, value) {
    void update((id, code) => value === rule.value
      ? api.unapproveRule(id, rule.ruleId, code)
      : api.approveRule(id, { ...rule, value }, code), "Настройка сохранена.");
  }

  function clearRuleSelection() {
    generation++;
    state.readModel = null;
    state.selectedRuleSetId = "";
    elements.presetSelect.replaceChildren();
    elements.presetSelect.disabled = false;
    elements.rulesReadModelMeta.textContent = "";
    elements.rulesScopeHint.textContent = "";
    elements.rulesList.replaceChildren();
    elements.rulesList.inert = false;
    raw.value = "";
    status.textContent = "";
    replace.disabled = true;
  }

  function refreshRuleReadModel() {
    state.readModel = null;
    elements.rulesList.replaceChildren();
    raw.value = "";
    return update(api.getRuleReadModel);
  }

  async function loadRulePresets() {
    try {
      const { presets } = await api.getRulePresets();
      elements.presetSelect.replaceChildren(...presets.map(({ ruleSetId }) => new Option(ruleSetId, ruleSetId)));
      state.selectedRuleSetId = elements.presetSelect.value;
      await refreshRuleReadModel();
    } catch (error) {
      if (error.name !== "AbortError") showAlert(elements.globalBanner, error.message, "error");
    }
  }

  elements.presetSelect.addEventListener("change", () => {
    state.selectedRuleSetId = elements.presetSelect.value;
    void refreshRuleReadModel();
  });
  elements.btnSelectRules.addEventListener("click", refreshRuleReadModel);
  replace.addEventListener("click", () => void update((id, code) =>
    api.replaceRules(id, raw.value, code), "Набор настроек заменен."));
  return { refreshRuleReadModel, loadRulePresets, clearRuleSelection };
}
