// Unit tests for the page that waits for a Stripe webhook. Run with: node --test "tests/js/*.test.mjs"
import { test } from 'node:test';
import assert from 'node:assert/strict';

const notes = [{ hidden: true }];
let reloads = 0;
let answers = [];
globalThis.document = { querySelector: () => null, querySelectorAll: () => notes };
globalThis.window = { location: { reload: () => { reloads += 1; } }, setTimeout: (fn) => queueMicrotask(fn) };
globalThis.fetch = async () => {
    const state = answers.shift() ?? 'Waiting';
    return { ok: true, status: 200, headers: { get: () => 'application/json' }, json: async () => ({ state }) };
};
const { startPolling } = await import('../../src/Booker.Web/wwwroot/js/modules/poll.js');
const settle = () => new Promise((resolve) => setTimeout(resolve, 20));
const element = { dataset: { kbPoll: '/status', kbPollWhile: 'Waiting' } };

test('reloads once the state is no longer the one it waits on', async () => {
    reloads = 0;
    answers = ['Waiting', 'Waiting', 'Confirmed'];
    startPolling(element, { attempts: 10 });
    await settle();
    assert.equal(reloads, 1);
    assert.equal(notes[0].hidden, true);
});

test('gives up after its attempts and shows the long-wait note without reloading', async () => {
    reloads = 0;
    answers = [];
    startPolling(element, { attempts: 3 });
    await settle();
    assert.equal(reloads, 0);
    assert.equal(notes[0].hidden, false);
});
