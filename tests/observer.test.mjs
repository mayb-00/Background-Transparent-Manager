import {test} from 'node:test';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import assert from 'node:assert/strict';
import {observeTransfers} from '../src/BTM.DownloadBridge/observer.mjs';

const challenge = 'a'.repeat(32);
function fixture() {
    const hooks = [];
    function event() {
        const handlers = new Set();
        hooks.push(handlers);
        return {addListener: f => handlers.add(f), removeListener: f => handlers.delete(f),
            fire: value => handlers.forEach(f => f(value))};
    }
    const rows = new Map();
    const downloads = {onCreated: event(), onChanged: event(), onErased: event(), search: async query => {
        if ('id' in query) return rows.has(query.id) ? [rows.get(query.id)] : [];
        assert.deepEqual(query, {state: 'in_progress', limit: 129});
        return [...rows.values()].filter(x => x.state === 'in_progress').slice(0, query.limit);
    }};
    const windows = {onCreated: event(), onRemoved: event(), getAll: async options => {
        assert.deepEqual(options, {populate: false});
        return [{incognito: false}];
    }};
    const put = (id, changes = {}) => {
        const item = {id, incognito: false, paused: false, state: 'in_progress', danger: 'safe', ...changes};
        for (const key of ['url', 'filename', 'referrer', 'finalUrl', 'bytesReceived', 'startTime'])
            Object.defineProperty(item, key, {enumerable: true, get() { throw Error('private field'); }});
        rows.set(id, item);
        return item;
    };
    return {downloads, windows, rows, put, detached: () => hooks.every(x => !x.size)};
}

test('existing transfer, pause, parallel completion, interrupted and canceled slots', async () => {
    const api = fixture(); api.put(412);
    const session = observeTransfers(api);
    try {
        assert.deepEqual(await session.sample(challenge), {v: 1, reply: challenge, open: true, states: 'A'});
        api.put(412, {paused: true}); api.downloads.onChanged.fire({id: 412});
        api.downloads.onCreated.fire(api.put(900, {state: 'complete'}));
        assert.equal((await session.sample(challenge)).states, 'PD');
        api.windows.getAll = async () => [];
        api.put(412, {state: 'interrupted', canResume: true});
        api.downloads.onCreated.fire(api.put(999, {state: 'interrupted', error: 'USER_CANCELED'}));
        api.downloads.onCreated.fire(api.put(1000, {state: 'interrupted', canResume: false}));
        assert.deepEqual(await session.sample(challenge), {v: 1, reply: challenge, open: false, states: 'RDXI'});
    } finally { session.stop(); }
    assert.ok(api.detached());
    await assert.rejects(session.sample(challenge), /unverified/);
});

test('missing slot, private scope, unsafe item, overflow and listener loss never become empty', async () => {
    for (const breakIt of [a => a.rows.clear(), a => a.put(1, {incognito: true}), a => a.put(1, {danger: 'uncommon'}),
        a => a.downloads.onChanged.fire({id: 7}), a => a.downloads.onErased.fire(1),
        a => { a.windows.getAll = async () => [{incognito: true}]; },
        a => { a.downloads.search = async () => { throw Error('private error'); }; },
        a => { for (let i = 2; i <= 129; i++) a.put(i); }]) {
        const api = fixture(); api.put(1);
        const session = observeTransfers(api);
        await session.sample(challenge);
        breakIt(api);
        await assert.rejects(session.sample(challenge), {message: 'unverified'});
        assert.ok(api.detached());
    }
});

test('event in flight forces a fresh snapshot; continuous churn stops after three tries', async () => {
    const api = fixture(); const session = observeTransfers(api);
    let calls = 0;
    api.windows.getAll = async () => {
        if (++calls === 1) api.downloads.onCreated.fire(api.put(22));
        return [];
    };
    assert.equal((await session.sample(challenge)).states, 'A');
    assert.equal(calls, 2);
    api.windows.getAll = async () => { calls++; api.windows.onRemoved.fire(1); return []; };
    await assert.rejects(session.sample(challenge), /unverified/);
    assert.equal(calls, 5);
    assert.ok(api.detached());
});

test('producer to real lab pipe: summaries only, no inferred completion on loss', {timeout: 15000}, async () => {
    const dll = fileURLToPath(new URL('../src/BTM.DownloadBridge/bin/Release/net10.0/BTM.DownloadBridge.dll', import.meta.url));
    const child = spawn(process.env.BTM_DOTNET || 'dotnet', [dll, '--lab'], {windowsHide: true});
    const ended = new Promise((resolve, reject) => { child.once('error', reject); child.once('exit', resolve); });
    const output = child.stdout[Symbol.asyncIterator]();
    let pending = Buffer.alloc(0);
    async function read() {
        while (pending.length < 4 || pending.length < 4 + pending.readUInt32LE()) {
            const next = await output.next();
            assert.equal(next.done, false);
            pending = Buffer.concat([pending, next.value]);
        }
        const n = pending.readUInt32LE();
        assert.ok(n > 0 && n <= 512);
        const msg = JSON.parse(pending.subarray(4, 4 + n));
        pending = pending.subarray(4 + n);
        return msg;
    }
    const api = fixture();
    api.put(55);
    const session = observeTransfers(api);
    try {
        let response = await read();
        async function exchange(expected) {
            const body = Buffer.from(JSON.stringify(await session.sample(response.challenge)));
            const header = Buffer.alloc(4);
            header.writeUInt32LE(body.length);
            child.stdin.write(Buffer.concat([header, body]));
            response = await read();
            assert.equal(response.finding, expected);
        }
        await exchange('WindowPresent');
        api.windows.getAll = async () => [];
        api.put(55, {paused: true});
        await exchange('Paused');
        api.put(55, {state: 'complete'});
        await exchange('Settling');
        api.downloads.onCreated.fire(api.put(56));
        await exchange('Receiving');
        assert.deepEqual([response.pending, response.completed], [1, 1]);
        api.downloads.onErased.fire(55);
        await assert.rejects(session.sample(response.challenge), /unverified/);
        child.stdin.end();
        assert.equal(await ended, 1);
        assert.equal((await output.next()).done, true);
    } finally { session.stop(); child.stdin.end(); }
});

test('overlapping requests invalidate both', async () => {
    const api = fixture(); const session = observeTransfers(api);
    const results = await Promise.allSettled([session.sample(challenge), session.sample(challenge)]);
    assert.deepEqual(results.map(r => r.status), ['rejected', 'rejected']);
    assert.ok(api.detached());
});
