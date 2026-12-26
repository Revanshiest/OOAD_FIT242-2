const controls = [
  { button: "left", keys: ["a", "arrowleft"], command: "Rotate", args: { deltaDegrees: -15 } },
  { button: "right", keys: ["d", "arrowright"], command: "Rotate", args: { deltaDegrees: 15 } },
  { button: "accel", keys: ["w", "arrowup"], command: "Accelerate", args: { delta: 3 } },
  { button: "brake", keys: ["s", "arrowdown"], command: "Brake", args: { delta: 3 } },
  { button: "stop", keys: ["x"], command: "Stop" },
  { button: "fire", keys: [" "], command: "Fire" }
];

export function bindControls(target, enabled, send, actions = controls) {
  const keys = new Map();
  actions.forEach(({ button, keys: bindings, command, args }) => {
    const run = () => { if (enabled()) void send(command, args); };
    target.getElementById(`ctrl-${button}`)?.addEventListener("click", run);
    bindings.forEach(key => keys.set(key, run));
  });

  target.addEventListener("keydown", event => {
    if (!enabled() || event.target?.closest?.("input,textarea,select,[contenteditable]")) return;
    const run = keys.get(event.key.toLowerCase());
    if (!run) return;
    event.preventDefault();
    run();
  });
}
