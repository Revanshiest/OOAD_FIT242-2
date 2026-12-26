import test from "node:test";
import assert from "node:assert/strict";
import { createApiClient } from "../web/api.js";

test("successful malformed response is a protocol failure", async t => {
  t.mock.method(globalThis, "fetch", async () => new Response("{"));
  const api = createApiClient(() => "token", () => {});
  await assert.rejects(api.getRulePresets(), { errorCode: "InvalidResponse" });
});

test("late unauthorized response cannot clear a new session", async t => {
  let complete;
  let redirects = 0;
  t.mock.method(globalThis, "fetch", () => new Promise(resolve => { complete = resolve; }));
  const api = createApiClient(() => "token", () => redirects++);
  const pending = api.getMatchmakingStatus();
  api.cancelPending();
  complete(new Response("{}", { status: 401 }));
  await assert.rejects(pending, { name: "AbortError" });
  assert.equal(redirects, 0);
});

test("rule import preserves duplicate keys for validation by the server", async t => {
  let sent;
  t.mock.method(globalThis, "fetch", async (path, request) => {
    sent = { path, ...request };
    return new Response("{}");
  });
  const api = createApiClient(() => "token", () => {});
  await api.replaceRules("duel", '{"max-ticks":61,"max-ticks":70}', "ABCDEF");
  assert.equal(sent.path, "/rules/replace");
  assert.equal(sent.headers.Authorization, "Bearer token");
  assert.match(sent.body, /"max-ticks":61,"max-ticks":70/);
  assert.equal(JSON.parse(sent.body).inviteCode, "ABCDEF");
  await assert.rejects(api.replaceRules("duel", "[]"), /JSON/);
});
