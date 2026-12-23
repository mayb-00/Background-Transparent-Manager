// Opt-in lab producer. Loading this module does nothing. No storage, network or native host registration.
export function observeTransfers(api) {
    const slots = new Set();
    const started = performance.now();
    let last = started;
    const stale = () => performance.now() - last >= 3000 || performance.now() - started >= 1800000;
    let closed = false, busy = false, revision = 0, timer, expiry, frames = 0;
    const hooks = [];
    const stop = () => {
        closed = true;
        clearTimeout(expiry);
        clearTimeout(timer);
        slots.clear();
        for (const [event, fn] of hooks.splice(0)) {
            try { event.removeListener(fn); } catch { /* callbacks also check closed */ }
        }
    };
    const fail = () => { stop(); throw new Error('unverified'); };
    const touch = () => { if (!closed) revision++; };
    const remember = item => {
        if (closed || item.incognito !== false || !Number.isSafeInteger(item.id) || item.id < 0) return stop();
        slots.add(item.id);
        if (slots.size > 128) stop();
    };
    const listen = (event, fn) => { event.addListener(fn); hooks.push([event, fn]); };
    try {
        listen(api.downloads.onCreated, item => { touch(); remember(item); });
        listen(api.downloads.onChanged, change => {
            if (!closed && !slots.has(change.id)) stop();
            touch();
        });
        listen(api.downloads.onErased, stop);
        listen(api.windows.onCreated, touch);
        listen(api.windows.onRemoved, touch);
        expiry = setTimeout(stop, 1800000);
        timer = setTimeout(stop, 3000);
    } catch { fail(); }
    function state(item) {
        if (item.incognito !== false || item.danger !== 'safe') return fail();
        if (item.state === 'in_progress' && typeof item.paused === 'boolean') return item.paused ? 'P' : 'A';
        if (item.state === 'complete' && !item.error) return 'D';
        if (item.state === 'interrupted') return item.error === 'USER_CANCELED' ? 'X' : item.canResume ? 'R' : 'I';
        return fail();
    }
    async function sample(challenge) {
        if (busy || closed || stale() || ++frames > 1800 || typeof challenge !== 'string' || !/^[0-9a-f]{32}$/.test(challenge)) return fail();
        busy = true;
        try {
            for (let attempt = 0; attempt < 3; attempt++) {
                const before = revision;
                const live = await api.downloads.search({state: 'in_progress', limit: 129});
                if (closed || !Array.isArray(live) || live.length > 128) return fail();
                for (const item of live) remember(item);
                if (closed) return fail();
                const codes = await Promise.all([...slots].map(async id => {
                    const rows = await api.downloads.search({id});
                    if (rows.length !== 1 || rows[0].id !== id) return fail();
                    return state(rows[0]);
                }));
                const windows = await api.windows.getAll({populate: false});
                if (closed || stale() || !Array.isArray(windows) || windows.some(w => w.incognito !== false)) return fail();
                if (before !== revision) continue;
                last = performance.now();
                clearTimeout(timer);
                timer = setTimeout(stop, 3000);
                return {v: 1, reply: challenge, open: windows.length !== 0, states: codes.join('')};
            }
            return fail();
        } catch { return fail(); }
        finally { busy = false; }
    }
    return {sample, stop};
}
