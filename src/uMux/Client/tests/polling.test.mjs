import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';
import ts from 'typescript';

function setup() {
  const timers = new Map();
  let time = 0;
  let calls = 0;
  let visibility;
  const document = {
    hidden: false,
    addEventListener: (_, fn) => visibility = fn,
    removeEventListener: () => visibility = undefined,
  };
  const window = {
    setTimeout(fn, delay) { timers.set(fn, delay); return fn; },
    clearTimeout(fn) { timers.delete(fn); },
  };
  const noop = () => () => {};
  const lit = {
    customElement: noop, property: noop, state: noop,
    UmbLitElement: class {
      connectedCallback() { this.isConnected = true; }
      disconnectedCallback() { this.isConnected = false; }
    },
  };
  function load(path) {
    const source = readFileSync(new URL('../src/' + path + '.ts', import.meta.url), 'utf8');
    const { outputText } = ts.transpileModule(source, { compilerOptions: {
      module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true,
    }});
    const exports = {};
    runInNewContext(outputText, { exports, document, window, AbortController,
      Date: { now: () => time }, require: id => id.startsWith('./api') ? api : lit });
    return exports;
  }
  const api = load('api/types.gen');
  api.Umux = { getStatus: async () => { calls++; return { data: api.AssetStatus.PREPARING }; } };
  api.client = { get: async () => ({ response: { status: 200 }, data: { assetId: 'done' } }) };
  const Editor = load('property-editor-ui-mux-sync.element').default;
  const editor = new Editor();
  editor.connectedCallback();
  return { editor, timers, api, calls: () => calls,
    hide(hidden) { document.hidden = hidden; visibility(); },
    async tick() {
      const [[fn, delay]] = timers;
      timers.delete(fn);
      time += delay;
      await fn();
      return delay;
    },
  };
}

const flush = () => new Promise(setImmediate);

test('one loop per video, backoff, pause in hidden tabs and stop on disconnect', async () => {
  const fixture = setup();
  const { editor, timers, calls, hide, tick } = fixture;
  for (let i = 0; i < 3; i++) editor.value = { MuxAssetId: 'a' };
  await flush();
  assert.equal(calls(), 1);
  assert.equal(await tick(), 5000);
  assert.equal(await tick(), 10000);
  hide(true);
  assert.equal(timers.size, 0);
  hide(false);
  await flush();
  assert.equal(calls(), 4);
  editor.disconnectedCallback();
  assert.equal(timers.size, 0);
});

test('stop after deadline and ignore stale responses when a queued upload replaces an asset', async () => {
  const { editor, timers, tick, api } = setup();
  editor.value = { MuxAssetId: 'a' };
  await flush();
  for (let i = 0; timers.size && i < 50; i++) await tick();
  assert.equal(timers.size, 0);
  let resolve;
  api.Umux.getStatus = () => new Promise(done => resolve = done);
  editor.value = { MuxAssetId: 'b' };
  editor.value = { JobId: 'job' };
  resolve({ data: api.AssetStatus.ERRORED });
  await flush();
  assert.equal(editor._status, api.AssetStatus.READY);
  assert.equal(editor._resolved.MuxAssetId, 'done');
  assert.equal(timers.size, 0);
});
