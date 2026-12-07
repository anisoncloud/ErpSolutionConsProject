// Till start page: device link, session open/close (blind count), data download and customer quick-add.
// Everything goes through posApi (see pos-api.js).
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    const show = (id, on = true) => $(id).classList.toggle('d-none', !on);
    const money = n => Number(n).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const amount = id => { const v = $(id).value.trim(); return v === '' ? 0 : Number(v.replace(/,/g, '')); };

    // Kept in memory for now; offline mode will keep these in IndexedDB.
    const data = { products: new Map(), customers: new Map(), productsSince: null, customersSince: null, vatCodes: [] };
    let state = null;
    let pendingCustomer = null;

    function message(text, kind = 'danger') {
        const el = $('message');
        el.textContent = text || '';
        el.className = `alert alert-${kind} pos-card` + (text ? '' : ' d-none');
    }

    async function run(button, work) {
        if (button) button.disabled = true;
        message('');
        try { await work(); }
        catch (e) { message(e.message || String(e)); }
        finally { if (button) button.disabled = false; }
    }

    function render() {
        $('device').textContent = posApi.deviceId();
        $('who').textContent = state ? `Signed in as ${state.userName}` : '';
        $('terminal').textContent = state && state.terminal ? `${state.terminal.code} · ${state.terminal.name}` : '';
        const linked = !!(state && state.terminal);
        show('link', !linked);
        if (!linked) {
            const can = state && state.linkableTerminals.length > 0;
            show('link-form', can);
            show('link-ask', !can);
            $('link-terminal').innerHTML = (state ? state.linkableTerminals : [])
                .map(t => `<option value="${t.id}">${t.code} - ${t.name}</option>`).join('');
        }
        const has = p => state && state.permissions.includes(p);
        show('session', linked && has('POS.Session.Manage'));
        show('session-closed', linked && !state.session);
        show('session-open', linked && !!state.session);
        if (linked && state.session) {
            $('session-number').textContent = state.session.number;
            $('session-info').textContent = `Opened ${new Date(state.session.openedAt).toLocaleString()} by ${state.session.openedBy}, float ${money(state.session.openingFloat)}.`;
        }
        show('data', linked);
        show('quick-add', linked && has('POS.Customer.Create'));
    }

    async function load() {
        state = await posApi.bootstrap();
        render();
    }

    async function sync() {
        const [products, customers, vat] = await Promise.all([
            posApi.products(data.productsSince), posApi.customers(data.customersSince), posApi.vatCodes()]);
        products.items.forEach(p => data.products.set(p.id, p));
        customers.items.forEach(c => data.customers.set(c.id, c));
        data.productsSince = products.since;
        data.customersSince = customers.since;
        data.vatCodes = vat;
        const sellable = [...data.products.values()].filter(p => p.isActive && p.kind !== 'Service').length;
        $('data-info').textContent = `${sellable} products to sell, ${data.customers.size} customers, ${vat.length} VAT codes. `
            + `Last download ${new Date().toLocaleTimeString()} (${products.items.length} product and ${customers.items.length} customer changes).`;
    }

    async function addCustomer(allowDuplicatePhone) {
        if (!pendingCustomer) pendingCustomer = { clientId: posApi.newId() };
        Object.assign(pendingCustomer, { name: $('qa-name').value, phone: $('qa-phone').value, bin: $('qa-bin').value, allowDuplicatePhone });
        const result = await posApi.addCustomer(pendingCustomer);
        if (result.customer) {
            data.customers.set(result.customer.id, result.customer);
            message(`${result.customer.name} added as ${result.customer.code}.`, 'success');
            ['qa-name', 'qa-phone', 'qa-bin'].forEach(id => $(id).value = '');
            pendingCustomer = null;
            show('qa-same', false);
            return;
        }
        $('qa-same-list').innerHTML = result.samePhone.map(c => `<li>${c.code} - ${c.name} (${c.phone ?? ''})${c.isActive ? '' : ' - inactive'}</li>`).join('');
        show('qa-same', true);
    }

    $('link-button').addEventListener('click', e => run(e.target, async () => {
        await posApi.linkDevice(Number($('link-terminal').value));
        await load();
        message('This device is now linked.', 'success');
    }));
    $('open-button').addEventListener('click', e => run(e.target, async () => {
        await posApi.openSession(amount('float'));
        show('session-result', false);
        await load();
    }));
    $('close-button').addEventListener('click', e => run(e.target, async () => {
        if (!confirm('Close the session with these counts?')) return;
        const result = await posApi.closeSession({
            sessionId: state.session.id, cash: amount('count-cash'), card: amount('count-card'), mobileWallet: amount('count-wallet'), notes: $('count-notes').value
        });
        // The expected amounts are shown only now, after the blind count.
        $('result-number').textContent = result.number;
        $('result-rows').innerHTML = result.counts.map(c =>
            `<tr><td>${c.method}</td><td class="text-end">${money(c.expected)}</td><td class="text-end">${money(c.counted)}</td>`
            + `<td class="text-end ${c.difference < 0 ? 'text-danger' : ''}">${money(c.difference)}</td></tr>`).join('')
            + `<tr><th colspan="3" class="text-end">Total</th><th class="text-end">${money(result.difference)}</th></tr>`;
        ['count-cash', 'count-card', 'count-wallet', 'count-notes'].forEach(id => $(id).value = '');
        show('session-result', true);
        await load();
    }));
    $('sync-button').addEventListener('click', e => run(e.target, sync));
    $('qa-button').addEventListener('click', e => run(e.target, () => addCustomer(false)));
    $('qa-anyway').addEventListener('click', e => run(e.target, () => addCustomer(true)));

    run(null, async () => {
        await load();
        if (state.terminal) await sync();
    });
})();
