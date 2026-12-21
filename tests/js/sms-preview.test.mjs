// Unit tests for the live SMS preview. Run with: node --test "tests/js/*.test.mjs"
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.document = { querySelector: () => null, querySelectorAll: () => [] };
const { createPreviewer } = await import('../../src/Booker.Web/wwwroot/js/modules/sms-preview.js');

function fakeTimers() {
    const pending = new Map();
    let next = 1;
    return {
        setTimer: (fn) => { const id = next++; pending.set(id, fn); return id; },
        clearTimer: (id) => { pending.delete(id); },
        fire: async () => { const fns = [...pending.values()]; pending.clear(); await Promise.all(fns.map((fn) => fn())); },
        get count() { return pending.size; },
    };
}

test('asks the server once after typing stops', async () => {
    const timers = fakeTimers();
    const asked = [];
    const shown = [];
    const update = createPreviewer({
        fetchPreview: async (template) => { asked.push(template); return { text: template.toUpperCase() }; },
        render: (data) => shown.push(data.text),
        ...timers,
    });
    update('h');
    update('he');
    update('hello');
    assert.equal(timers.count, 1);
    await timers.fire();
    assert.deepEqual(asked, ['hello']);
    assert.deepEqual(shown, ['HELLO']);
});

test('ignores an answer that arrives after a newer one', async () => {
    const timers = fakeTimers();
    const shown = [];
    const answers = [];
    const update = createPreviewer({
        fetchPreview: (template) => new Promise((resolve) => answers.push(() => resolve({ text: template }))),
        render: (data) => shown.push(data.text),
        ...timers,
    });
    update('old');
    const first = timers.fire();
    update('new');
    const second = timers.fire();
    answers[1]();
    await second;
    answers[0]();
    await first;
    assert.deepEqual(shown, ['new']);
});

test('shows nothing when the server refuses', async () => {
    const timers = fakeTimers();
    const shown = [];
    const update = createPreviewer({ fetchPreview: async () => null, render: (d) => shown.push(d), ...timers });
    update('x');
    await timers.fire();
    assert.deepEqual(shown, []);
});
