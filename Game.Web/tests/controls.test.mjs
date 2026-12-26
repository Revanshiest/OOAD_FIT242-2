import test from "node:test";
import assert from "node:assert/strict";
import { bindControls } from "../web/controls.js";
import { normalizeCode } from "../web/auth.js";

test("button and keyboard invoke the same registered action", () => {
  const calls = [];
  const handlers = {};
  const register = (key, fn) => { handlers[key] = fn; };
  const button = { addEventListener: register };
  const target = { addEventListener: register, getElementById: () => button };
  bindControls(target, () => true, (...args) => calls.push(args),
    [{ button: "left", keys: ["a"], command: "Rotate", args: { deltaDegrees: -15 } }]);
  handlers.click();
  handlers.keydown({ key: "A", preventDefault() {} });
  assert.equal(calls.length, 2);
  assert.deepEqual(calls[0], calls[1]);
  assert.equal(calls[0][0], "Rotate");
});

test("verification accepts the challenge length and preserves leading zeroes", () => {
  assert.equal(normalizeCode("01 23", 4), "0123");
  assert.equal(normalizeCode("00123456", 8), "00123456");
  assert.equal(normalizeCode("0012345678", 10), "0012345678");
  assert.equal(normalizeCode("123456", 4), null);
  assert.equal(normalizeCode("123", 4), null);
});
