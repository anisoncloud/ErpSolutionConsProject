// POS API v1 client. Screens call posApi only, never fetch, so that offline mode can later swap this module for
// "save locally, queue, sync" (IndexedDB + service worker) without touching the screens.
(function (global) {
    'use strict';
    const BASE = '/api/pos/v1';
    const DEVICE_KEY = 'erp.pos.deviceId';

    function uuid() {
        if (global.crypto && global.crypto.randomUUID) return global.crypto.randomUUID();
        const b = global.crypto.getRandomValues(new Uint8Array(16));
        b[6] = (b[6] & 0x0f) | 0x40; b[8] = (b[8] & 0x3f) | 0x80;
        const h = Array.from(b, x => x.toString(16).padStart(2, '0')).join('');
        return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
    }

    /** This browser's device id: made once and kept, so a manager can link the device to a terminal. */
    function deviceId() {
        let id = global.localStorage.getItem(DEVICE_KEY);
        if (!id) { id = uuid(); global.localStorage.setItem(DEVICE_KEY, id); }
        return id;
    }

    function token() {
        const el = document.querySelector('input[name="__RequestVerificationToken"]');
        return el ? el.value : '';
    }

    class PosApiError extends Error {
        constructor(message, status) { super(message); this.status = status; }
    }

    async function call(method, path, body) {
        const headers = { 'Accept': 'application/json', 'X-Pos-Device': deviceId() };
        if (method !== 'GET') { headers['Content-Type'] = 'application/json'; headers['RequestVerificationToken'] = token(); }
        let res;
        try {
            res = await fetch(BASE + path, { method, headers, credentials: 'same-origin', body: body === undefined ? undefined : JSON.stringify(body) });
        } catch (e) {
            throw new PosApiError('The server cannot be reached. Check the connection.', 0);
        }
        if (res.status === 401) throw new PosApiError('You are signed out. Sign in again.', 401);
        if (res.status === 403) throw new PosApiError('You do not have permission to do this.', 403);
        const text = await res.text();
        const data = text ? JSON.parse(text) : null;
        if (!res.ok) throw new PosApiError((data && (data.error || data.title)) || `The server answered ${res.status}.`, res.status);
        return data;
    }

    /** Calls a "changed since" endpoint until it has everything; returns the items and the value to pass next time. */
    async function allChanged(path, since) {
        const items = [];
        let next = since || null, more = true;
        while (more) {
            const page = await call('GET', `${path}?take=500${next ? '&changedSince=' + encodeURIComponent(next) : ''}`);
            items.push(...page.items);
            more = page.more && page.items.length > 0;
            next = page.nextSince || next;
        }
        return { items, since: next };
    }

    global.posApi = {
        version: '1',
        newId: uuid,
        deviceId,
        PosApiError,
        bootstrap: () => call('GET', '/bootstrap'),
        linkDevice: terminalId => call('POST', '/device/link', { terminalId }),
        products: since => allChanged('/products', since),
        customers: since => allChanged('/customers', since),
        vatCodes: () => call('GET', '/vatcodes'),
        /** { clientId, name, phone, bin, allowDuplicatePhone } → { customer, samePhone } */
        addCustomer: c => call('POST', '/customers', c),
        openSession: openingFloat => call('POST', '/sessions/open', { openingFloat }),
        /** { sessionId, cash, card, mobileWallet, notes } → the session with expected, counted and difference per method */
        closeSession: count => call('POST', '/sessions/close', count),
        /** A complete sale with its clientSaleId; sending it again returns the first result. */
        submitSale: sale => call('POST', '/sales', sale),
        /** A sale by its receipt number, with what can still be returned. */
        findSale: receipt => call('GET', '/sales/lookup?receipt=' + encodeURIComponent(receipt)),
        /** A return with its clientReturnId; sending it again returns the first result. */
        submitReturn: ret => call('POST', '/returns', ret),
        /** X report (open session) or Z report (closed). */
        report: sessionId => call('GET', `/sessions/${sessionId}/report`)
    };
})(window);
