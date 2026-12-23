import {observeTransfers} from './observer.mjs';

// Called only by the isolated test worker. A disconnect is terminal: no silent retry or inherited state.
export function connectTrial(api, host) {
    if (typeof host !== 'string' || !/^org\.btm\.trial_[0-9a-f]{32}$/.test(host)) throw Error('invalid host');
    const observer = observeTransfers(api);
    let port, waiter, challenge, closed = false, busy = false, deadline, cancelQuery;
    function stop() {
        if (closed) return;
        closed = true;
        clearTimeout(deadline);
        observer.stop();
        cancelQuery?.(Error('unverified'));
        cancelQuery = undefined;
        challenge = undefined;
        if (waiter) { waiter.reject(Error('unverified')); waiter = undefined; }
        if (port) {
            port.onMessage.removeListener(message);
            port.onDisconnect.removeListener(lost);
            try { port.disconnect(); } catch { /* already closed */ }
        }
    }
    function lost() {
        void api.runtime.lastError;
        stop();
    }
    function message(m) {
        if (closed) return;
        if (!waiter || !m || m.v !== 1 || Object.keys(m).sort().join() !== 'attention,challenge,completed,finding,pending,total,v' ||
            typeof m.challenge !== 'string' || !/^[0-9a-f]{32}$/.test(m.challenge) || m.challenge === challenge) return stop();
        if (!challenge) {
            if ([m.finding, m.total, m.pending, m.completed, m.attention].some(v => v !== null)) return stop();
        } else {
            if (!['WindowPresent','Returned','NoWindowBaseline','Receiving','Paused','NeedsAttention','Settling',
                'NoTrackedDownloads','TrackedDownloadsComplete'].includes(m.finding)) return stop();
            if ([m.total, m.pending, m.completed, m.attention].some(v => !Number.isInteger(v) || v < 0 || v > 128) ||
                m.pending + m.completed + m.attention !== m.total) return stop();
        }
        challenge = m.challenge;
        clearTimeout(deadline);
        deadline = setTimeout(stop, 3000);
        waiter.resolve(m);
        waiter = undefined;
    }
    const receive = () => new Promise((resolve, reject) => { waiter = {resolve, reject}; });
    try {
        port = api.runtime.connectNative(host);
        port.onDisconnect.addListener(lost);
        port.onMessage.addListener(message);
    } catch { stop(); throw Error('unverified'); }
    const ready = receive();
    ready.catch(() => {});
    deadline = setTimeout(stop, 3000);
    async function sample() {
        if (closed || busy) { stop(); throw Error('unverified'); }
        busy = true;
        try {
            await ready;
            if (closed) throw Error();
            const interrupted = new Promise((_, reject) => { cancelQuery = reject; });
            const frame = await Promise.race([observer.sample(challenge), interrupted]);
            cancelQuery = undefined;
            if (closed) throw Error();
            const response = receive();
            response.catch(() => {});
            port.postMessage(frame);
            const result = await response;
            const pending = [...frame.states].filter(x => x === 'A' || x === 'P').length;
            const completed = [...frame.states].filter(x => x === 'D').length;
            if (closed || result.total !== frame.states.length || result.pending !== pending || result.completed !== completed ||
                frame.open !== ['WindowPresent','Returned'].includes(result.finding)) throw Error();
            const {finding, total, attention} = result;
            if (finding === 'NoTrackedDownloads' && total !== 0 ||
                finding === 'TrackedDownloadsComplete' && (!total || completed !== total) ||
                finding === 'Settling' && completed !== total ||
                finding === 'NeedsAttention' && !attention ||
                finding === 'Paused' && !frame.states.includes('P') ||
                finding === 'Receiving' && !frame.states.includes('A')) throw Error();
            return {finding, total, pending, completed, attention};
        } catch { stop(); throw Error('unverified'); }
        finally { busy = false; }
    }
    return {sample, stop, connected: () => !closed && !!challenge};
}
