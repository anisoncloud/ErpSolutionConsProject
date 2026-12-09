// The till: device link, session open/close (blind count), selling (search/scan, cart, customer, split payment, receipt print),
// returns against a receipt, X/Z reports. The device builds each sale completely (prices, VAT per line, payments, its own receipt
// number and a client sale id) and sends it once through posApi; an unconfirmed sale is kept and sent again with the same id.
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    const show = (id, on = true) => $(id).classList.toggle('d-none', !on);
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    // Money as the server rounds it: 2 decimals, half away from zero.
    const money = x => { const r = Math.round(Math.abs(x) * 100 + 1e-7) / 100; return x < 0 ? -r : r; };
    const fmt = n => Number(n).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const num = v => { const t = String(v ?? '').trim().replace(/,/g, ''); return t === '' ? 0 : Number(t); };
    const methodText = { Cash: 'Cash', Card: 'Card', MobileWallet: 'Mobile wallet', Credit: 'On credit' };

    // Downloaded data (memory now; IndexedDB with offline).
    const data = { products: new Map(), byBarcode: new Map(), customers: new Map(), productsSince: null, customersSince: null };
    let state = null;          // bootstrap
    let cart = [];             // { product, qty, discount }
    let customer = null;       // null = walk-in
    let pendingCustomer = null;
    let returnSale = null;
    let view = 'sell';

    // ---------------------------------------------------------------- helpers

    function message(text, kind = 'danger') {
        const el = $('message');
        el.textContent = text || '';
        el.className = `alert alert-${kind} mb-2` + (text ? '' : ' d-none');
    }

    async function run(button, work) {
        if (button) button.disabled = true;
        message('');
        try { await work(); }
        catch (e) { message(e.message || String(e)); }
        finally { if (button) button.disabled = false; }
    }

    const has = p => !!state && state.permissions.includes(p);
    const receiptKey = () => `erp.pos.receipt.${state.terminal.id}`;
    const pendingKey = () => `erp.pos.pending.${state.terminal.id}`;

    /** The next receipt number on this terminal: carries on from the server's last and this device's last. */
    function nextReceiptNumber() {
        const prefix = state.terminal.receiptPrefix;
        const fromServer = state.lastReceiptNumber ? Number(state.lastReceiptNumber.split('-').pop()) || 0 : 0;
        const fromDevice = Number(localStorage.getItem(receiptKey()) || 0);
        const next = Math.max(fromServer, fromDevice) + 1;
        localStorage.setItem(receiptKey(), String(next));
        return `${prefix}-${String(next).padStart(6, '0')}`;
    }

    // ---------------------------------------------------------------- views

    function setView(v) {
        view = v;
        const linked = !!(state && state.terminal);
        const open = linked && !!state.session;
        show('link', !linked);
        show('open', linked && !open);
        show('sell', open && v === 'sell');
        show('payment', open && v === 'payment');
        show('return', open && v === 'return');
        show('close', open && v === 'close');
        show('btn-return', open && has('POS.Return'));
        show('btn-x', open);
        show('btn-close', open && has('POS.Session.Manage'));
        show('btn-sync', linked);
        if (open && v === 'sell') $('search').focus();
    }

    function render() {
        $('device').textContent = posApi.deviceId();
        $('who').textContent = state ? state.userName : '';
        $('terminal').textContent = state && state.terminal ? `${state.terminal.code} · ${state.terminal.name}` : '';
        $('session-label').textContent = state && state.session ? `session ${state.session.number}` : '';
        if (!state.terminal) {
            const can = state.linkableTerminals.length > 0;
            show('link-form', can);
            show('link-ask', !can);
            $('link-terminal').innerHTML = state.linkableTerminals.map(t => `<option value="${t.id}">${esc(t.code)} - ${esc(t.name)}</option>`).join('');
        }
        show('open-form', has('POS.Session.Manage'));
        show('open-ask', !has('POS.Session.Manage'));
        show('customer-add', has('POS.Customer.Create'));
        renderPending();
        setView(view);
    }

    async function load() {
        state = await posApi.bootstrap();
        render();
    }

    async function sync() {
        const [products, customers] = await Promise.all([posApi.products(data.productsSince), posApi.customers(data.customersSince)]);
        products.items.forEach(p => {
            const old = data.products.get(p.id);
            if (old && old.barcode) data.byBarcode.delete(old.barcode);
            data.products.set(p.id, p);
            if (p.barcode) data.byBarcode.set(p.barcode, p);
        });
        customers.items.forEach(c => data.customers.set(c.id, c));
        data.productsSince = products.since;
        data.customersSince = customers.since;
    }

    // ---------------------------------------------------------------- products and cart

    const sellable = p => p.isActive && p.kind !== 'Service' && p.vatCodeId != null && p.vatRatePercent != null;

    function search(term) {
        const t = term.trim().toLowerCase();
        if (!t) return [];
        return [...data.products.values()].filter(p => sellable(p) &&
            (p.code.toLowerCase().includes(t) || p.name.toLowerCase().includes(t) || (p.barcode && p.barcode.includes(t)))).slice(0, 30);
    }

    function renderResults(list) {
        $('results').innerHTML = list.map(p =>
            `<button type="button" class="list-group-item list-group-item-action d-flex justify-content-between" data-id="${p.id}">
                <span>${esc(p.name)} <small class="text-muted">${esc(p.code)}${p.barcode ? ' · ' + esc(p.barcode) : ''}</small></span>
                <span>${fmt(unitGross(p))}</span></button>`).join('');
    }

    /** The shelf price with VAT. */
    const unitGross = p => p.priceIncludesVat ? p.price : money(p.price * (100 + p.vatRatePercent) / 100);

    function addProduct(p, qty = 1) {
        const line = cart.find(l => l.product.id === p.id && l.discount === 0);
        if (line) line.qty = Math.round((line.qty + qty) * 10000) / 10000;
        else cart.push({ product: p, qty, discount: 0 });
        renderCart();
    }

    /** One line as the server works it out (VAT per line): amount = qty × price − discount; VAT from it. */
    function lineFigures(l) {
        const p = l.product;
        const amount = money(l.qty * p.price) - money(l.discount);
        if (p.priceIncludesVat) {
            const vat = money(amount * p.vatRatePercent / (100 + p.vatRatePercent));
            return { net: money(amount - vat), vat, total: amount };
        }
        const vat = money(amount * p.vatRatePercent / 100);
        return { net: amount, vat, total: money(amount + vat) };
    }

    function totals() {
        const lines = cart.map(l => ({ l, f: lineFigures(l) }));
        const byRate = new Map();
        lines.forEach(({ l, f }) => {
            const r = l.product.vatRatePercent;
            const t = byRate.get(r) || { net: 0, vat: 0 };
            byRate.set(r, { net: money(t.net + f.net), vat: money(t.vat + f.vat) });
        });
        return { lines, total: money(lines.reduce((s, x) => s + x.f.total, 0)), byRate };
    }

    function renderCart() {
        const t = totals();
        $('cart').innerHTML = t.lines.map(({ l, f }, i) =>
            `<tr><td>${esc(l.product.name)}<div class="small text-muted">${esc(l.product.code)} · ${fmt(l.product.price)}${l.product.priceIncludesVat ? '' : ' + VAT'}</div></td>
                <td><input class="form-control form-control-sm" data-qty="${i}" value="${l.qty}" inputmode="decimal" /></td>
                <td class="text-end">${fmt(unitGross(l.product))}</td>
                <td><input class="form-control form-control-sm" data-discount="${i}" value="${l.discount || ''}" inputmode="decimal" /></td>
                <td class="text-end">${fmt(f.total)}</td>
                <td><button class="btn btn-sm btn-outline-danger" data-remove="${i}">×</button></td></tr>`).join('')
            || '<tr><td colspan="6" class="text-muted">Scan or search a product to start.</td></tr>';
        $('total').textContent = fmt(t.total);
        $('vat-summary').innerHTML = [...t.byRate.entries()].map(([r, v]) => `VAT ${r}%: ${fmt(v.vat)} on ${fmt(v.net)}`).join('<br>');
    }

    function onSearchEnter() {
        const term = $('search').value.trim();
        if (!term) return;
        // A scan: "3*code" adds three.
        let qty = 1, code = term;
        const m = term.match(/^(\d+(?:\.\d+)?)\*(.+)$/);
        if (m) { qty = Number(m[1]); code = m[2]; }
        const exact = data.byBarcode.get(code) || [...data.products.values()].find(p => p.code.toLowerCase() === code.toLowerCase());
        if (exact) {
            if (!sellable(exact)) { message(`${exact.name} cannot be sold at the till.`); return; }
            addProduct(exact, qty);
            $('search').value = '';
            renderResults([]);
            return;
        }
        const list = search(term);
        if (list.length === 1) { addProduct(list[0], qty); $('search').value = ''; renderResults([]); }
        else { renderResults(list); if (list.length === 0) message(`Nothing found for "${term}".`, 'warning'); }
    }

    // ---------------------------------------------------------------- customer

    function setCustomer(c) {
        customer = c && !c.isWalkIn ? c : null;
        $('customer').value = customer ? `${customer.name} (${customer.code}${customer.phone ? ', ' + customer.phone : ''})` : '';
        $('customer-results').innerHTML = '';
    }

    function customerSearch(term) {
        const t = term.trim().toLowerCase();
        const digits = t.replace(/\D/g, '');
        if (!t) return [];
        return [...data.customers.values()].filter(c => c.isActive && !c.isWalkIn &&
            (c.name.toLowerCase().includes(t) || c.code.toLowerCase().includes(t) || (digits.length >= 3 && (c.phone || '').replace(/\D/g, '').includes(digits)))).slice(0, 10);
    }

    async function quickAdd(allowDuplicatePhone) {
        if (!pendingCustomer) pendingCustomer = { clientId: posApi.newId() };
        Object.assign(pendingCustomer, { name: $('qa-name').value, phone: $('qa-phone').value, bin: $('qa-bin').value, allowDuplicatePhone });
        const result = await posApi.addCustomer(pendingCustomer);
        if (result.customer) {
            data.customers.set(result.customer.id, result.customer);
            setCustomer(result.customer);
            pendingCustomer = null;
            ['qa-name', 'qa-phone', 'qa-bin'].forEach(id => $(id).value = '');
            show('qa-same', false);
            show('quick-add', false);
            return;
        }
        result.samePhone.forEach(c => data.customers.set(c.id, c));
        $('qa-same-list').innerHTML = result.samePhone.map(c =>
            `<button type="button" class="list-group-item list-group-item-action" data-customer="${c.id}">${esc(c.code)} - ${esc(c.name)} (${esc(c.phone)})${c.isActive ? '' : ' - inactive'}</button>`).join('');
        show('qa-same', true);
    }

    // ---------------------------------------------------------------- payment and sale

    function openPayment() {
        if (cart.length === 0) { message('The cart is empty.', 'warning'); return; }
        for (const l of cart) {
            if (!(l.qty > 0)) { message(`Enter a quantity for ${l.product.name}.`); return; }
            if (l.discount < 0 || money(l.discount) > money(l.qty * l.product.price)) { message(`The discount on ${l.product.name} is not valid.`); return; }
            const gross = money(l.qty * l.product.price);
            if (gross > 0 && l.discount * 100 / gross > state.discountLimitPercent && !has('POS.Discount')) {
                message(`A discount above ${state.discountLimitPercent}% on ${l.product.name} needs POS discount permission.`); return;
            }
        }
        const total = totals().total;
        $('pay-total').textContent = fmt(total);
        $('pay-customer').textContent = customer ? customer.name : 'walk-in customer';
        $('pay-cash').value = total.toFixed(2);
        ['pay-card', 'pay-wallet', 'pay-credit', 'pay-card-ref', 'pay-wallet-ref'].forEach(id => $(id).value = '');
        show('pay-credit-row', !!customer);
        updateChange();
        setView('payment');
        $('pay-cash').select();
    }

    function payments() {
        const list = [
            { method: 'Cash', amount: money(num($('pay-cash').value)) },
            { method: 'Card', amount: money(num($('pay-card').value)), reference: $('pay-card-ref').value || null },
            { method: 'MobileWallet', amount: money(num($('pay-wallet').value)), reference: $('pay-wallet-ref').value || null }
        ];
        if (customer) list.push({ method: 'Credit', amount: money(num($('pay-credit').value)) });
        return list.filter(p => p.amount !== 0);
    }

    function updateChange() {
        const total = totals().total;
        const paid = money(payments().reduce((s, p) => s + p.amount, 0));
        $('pay-change').textContent = paid >= total ? `Change ${fmt(money(paid - total))}` : `Still to pay ${fmt(money(total - paid))}`;
        $('pay-change').className = 'pos-total mb-2 ' + (paid >= total ? 'text-success' : 'text-danger');
    }

    function buildSale() {
        const t = totals();
        return {
            clientSaleId: posApi.newId(),
            receiptNumber: nextReceiptNumber(),
            sessionId: state.session.id,
            customerId: customer ? customer.id : null,
            soldAt: new Date().toISOString(),
            lines: t.lines.map(({ l, f }) => ({
                productId: l.product.id, quantity: l.qty, unitPrice: l.product.price, priceIncludesVat: l.product.priceIncludesVat,
                discount: money(l.discount), vatCodeId: l.product.vatCodeId, vatRatePercent: l.product.vatRatePercent, net: f.net, vat: f.vat, total: f.total
            })),
            payments: payments(),
            total: t.total,
            // For the receipt only (not read by the server).
            print: {
                customer: customer ? customer.name : null,
                lines: t.lines.map(({ l, f }) => ({ name: l.product.name, qty: l.qty, price: unitGross(l.product), discount: l.discount, total: f.total, rate: l.product.vatRatePercent, vat: f.vat }))
            }
        };
    }

    async function complete() {
        const total = totals().total;
        const paid = money(payments().reduce((s, p) => s + p.amount, 0));
        if (paid < total) { message(`Still ${fmt(money(total - paid))} to pay.`); return; }
        const sale = buildSale();
        localStorage.setItem(pendingKey(), JSON.stringify(sale));   // kept until the server confirms it
        await send(sale);
    }

    async function send(sale) {
        let result;
        try { result = await posApi.submitSale(sale); }
        catch (e) {
            // Refused by the server (400): not recorded, so not kept. Anything else: kept to send again with the same id.
            if (e.status === 400) localStorage.removeItem(pendingKey());
            renderPending();
            throw e;
        }
        localStorage.removeItem(pendingKey());
        renderPending();
        printReceipt(sale, result);
        cart = [];
        setCustomer(null);
        renderCart();
        setView('sell');
        message(`Sale ${result.receiptNumber} recorded (${result.number}).` + (result.needsReview ? ' It is flagged for review.' : '')
            + (result.change > 0 ? ` Change ${fmt(result.change)}.` : ''), 'success');
    }

    function renderPending() {
        const raw = state && state.terminal ? localStorage.getItem(pendingKey()) : null;
        show('pending', !!raw);
        if (raw) { const s = JSON.parse(raw); $('pending-info').textContent = `${s.receiptNumber}, ${fmt(s.total)}`; }
    }

    // ---------------------------------------------------------------- printing (80 mm, built on the device)

    function slipHeader() {
        return state.receiptHeader ? `<div class="pre">${esc(state.receiptHeader)}</div><hr>` : '';
    }

    function slipFooter() {
        return state.receiptFooter ? `<hr><div class="pre">${esc(state.receiptFooter)}</div>` : '';
    }

    function printSlip(html) {
        $('slip').innerHTML = html;
        window.print();
    }

    function printReceipt(sale, result) {
        const rates = new Map();
        sale.print.lines.forEach(l => rates.set(l.rate, money((rates.get(l.rate) || 0) + l.vat)));
        printSlip(slipHeader()
            + `<table><tr><td>Receipt</td><td class="r">${esc(result.receiptNumber)}</td></tr><tr><td>Invoice</td><td class="r">${esc(result.number)}</td></tr>`
            + `<tr><td>Date</td><td class="r">${new Date(sale.soldAt).toLocaleString()}</td></tr><tr><td>Cashier</td><td class="r">${esc(state.userName)}</td></tr>`
            + (sale.print.customer ? `<tr><td>Customer</td><td class="r">${esc(sale.print.customer)}</td></tr>` : '') + '</table><hr><table>'
            + sale.print.lines.map(l => `<tr><td colspan="2">${esc(l.name)}</td></tr><tr><td>&nbsp;${l.qty} x ${fmt(l.price)}${l.discount ? ' -' + fmt(l.discount) : ''}</td><td class="r">${fmt(l.total)}</td></tr>`).join('')
            + `</table><hr><table><tr class="big"><td>TOTAL</td><td class="r">${fmt(sale.total)}</td></tr>`
            + [...rates.entries()].map(([r, v]) => `<tr><td>incl. VAT ${r}%</td><td class="r">${fmt(v)}</td></tr>`).join('')
            + sale.payments.map(p => `<tr><td>${methodText[p.method]}</td><td class="r">${fmt(p.amount)}</td></tr>`).join('')
            + (result.change > 0 ? `<tr><td>Change</td><td class="r">${fmt(result.change)}</td></tr>` : '') + '</table>' + slipFooter());
    }

    function printReturn(r) {
        printSlip(slipHeader() + '<h1>RETURN</h1>'
            + `<table><tr><td>Return</td><td class="r">${esc(r.number)}</td></tr><tr><td>Of receipt</td><td class="r">${esc(r.saleReceiptNumber)}</td></tr>`
            + `<tr><td>Date</td><td class="r">${new Date(r.returnedAt).toLocaleString()}</td></tr><tr><td>Customer</td><td class="r">${esc(r.customer)}</td></tr></table><hr><table>`
            + r.lines.map(l => `<tr><td>${esc(l.productName)} x ${l.quantity}</td><td class="r">${fmt(l.total)}</td></tr>`).join('')
            + `</table><hr><table><tr class="big"><td>${r.refundMethod === 'Credit' ? 'CREDITED' : 'REFUNDED'}</td><td class="r">${fmt(r.total)}</td></tr>`
            + `<tr><td>${methodText[r.refundMethod]}</td><td class="r">incl. VAT ${fmt(r.vat)}</td></tr></table><div>Reason: ${esc(r.reason)}</div>` + slipFooter());
    }

    // ---------------------------------------------------------------- returns

    async function findReturnSale() {
        returnSale = await posApi.findSale($('return-receipt').value);
        $('return-title').textContent = `${returnSale.receiptNumber} (${returnSale.number})`;
        $('return-info').textContent = `${new Date(returnSale.soldAt).toLocaleString()}, ${returnSale.customer}, total ${fmt(returnSale.total)}`
            + (returnSale.onCredit ? `, ${fmt(returnSale.creditLeft)} still owed on credit` : '');
        $('return-lines').innerHTML = returnSale.lines.map(l =>
            `<tr><td>${esc(l.productName)} <small class="text-muted">${esc(l.productCode)}</small></td><td class="text-end">${l.quantity}</td><td class="text-end">${l.returned}</td>`
            + `<td class="text-end">${fmt(l.total)}</td><td><input class="form-control form-control-sm text-end" data-return="${l.posSaleLineId}" inputmode="decimal" ${l.returned >= l.quantity ? 'disabled' : ''} /></td></tr>`).join('');
        show('return-method', !returnSale.onCredit);
        show('return-credit', returnSale.onCredit);
        show('return-sale', true);
    }

    async function submitReturn() {
        const lines = [...document.querySelectorAll('[data-return]')].map(i => ({ posSaleLineId: Number(i.dataset.return), quantity: num(i.value) })).filter(l => l.quantity !== 0);
        if (lines.length === 0) { message('Enter a quantity to return.'); return; }
        if (!confirm('Take these goods back and refund?')) return;
        const r = await posApi.submitReturn({
            clientReturnId: returnSale.clientReturnId || (returnSale.clientReturnId = posApi.newId()),
            sessionId: state.session.id, posSaleId: returnSale.id, refundMethod: returnSale.onCredit ? 'Credit' : $('return-method').value,
            reason: $('return-reason').value, returnedAt: new Date().toISOString(), lines
        });
        printReturn(r);
        returnSale = null;
        $('return-receipt').value = '';
        $('return-reason').value = '';
        show('return-sale', false);
        setView('sell');
        message(`Return ${r.number}: ${fmt(r.total)} ${r.refundMethod === 'Credit' ? 'taken off what the customer owes' : 'refunded (' + methodText[r.refundMethod].toLowerCase() + ')'}.`, 'success');
    }

    // ---------------------------------------------------------------- sessions

    async function closeSession() {
        if (!confirm('Close the session with these counts?')) return;
        const result = await posApi.closeSession({
            sessionId: state.session.id, cash: num($('count-cash').value), card: num($('count-card').value), mobileWallet: num($('count-wallet').value), notes: $('count-notes').value
        });
        ['count-cash', 'count-card', 'count-wallet', 'count-notes'].forEach(id => $(id).value = '');
        // What was expected is shown only now, after the blind count.
        $('closed-result').innerHTML = `<h6>Session ${esc(result.number)} closed</h6><table class="table table-sm w-auto"><thead><tr><th>Method</th><th class="text-end">Expected</th><th class="text-end">Counted</th><th class="text-end">Over / short</th></tr></thead><tbody>`
            + result.counts.map(c => `<tr><td>${methodText[c.method]}</td><td class="text-end">${fmt(c.expected)}</td><td class="text-end">${fmt(c.counted)}</td><td class="text-end ${c.difference < 0 ? 'text-danger' : ''}">${fmt(c.difference)}</td></tr>`).join('')
            + `<tr><th colspan="3" class="text-end">Total</th><th class="text-end">${fmt(result.difference)}</th></tr></tbody></table>`
            + `<a class="btn btn-outline-primary btn-sm" target="_blank" href="/Sales/Pos/Report/${result.id}?print=1">Print Z report</a>`;
        show('closed-result', true);
        cart = [];
        renderCart();
        await load();
    }

    // ---------------------------------------------------------------- events

    $('link-button').addEventListener('click', e => run(e.target, async () => { await posApi.linkDevice(Number($('link-terminal').value)); await load(); await sync(); }));
    $('open-button').addEventListener('click', e => run(e.target, async () => { await posApi.openSession(num($('float').value)); show('closed-result', false); view = 'sell'; await load(); }));
    $('btn-sync').addEventListener('click', e => run(e.target, async () => { await sync(); message('Products and customers are up to date.', 'success'); }));
    $('btn-x').addEventListener('click', () => window.open(`/Sales/Pos/Report/${state.session.id}?print=1`, '_blank'));
    $('btn-close').addEventListener('click', () => { $('close-number').textContent = state.session.number; setView('close'); $('count-cash').focus(); });
    $('close-button').addEventListener('click', e => run(e.target, closeSession));
    $('btn-return').addEventListener('click', () => { setView('return'); $('return-receipt').focus(); });
    $('return-find').addEventListener('click', e => run(e.target, findReturnSale));
    $('return-receipt').addEventListener('keydown', e => { if (e.key === 'Enter') run(null, findReturnSale); });
    $('return-button').addEventListener('click', e => run(e.target, submitReturn));
    document.querySelectorAll('[data-back]').forEach(b => b.addEventListener('click', () => setView('sell')));

    $('search').addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); onSearchEnter(); } });
    $('search').addEventListener('input', () => renderResults(search($('search').value)));
    $('results').addEventListener('click', e => {
        const b = e.target.closest('[data-id]');
        if (!b) return;
        addProduct(data.products.get(Number(b.dataset.id)));
        $('search').value = '';
        renderResults([]);
        $('search').focus();
    });
    $('cart').addEventListener('change', e => {
        const t = e.target;
        if (t.dataset.qty) cart[Number(t.dataset.qty)].qty = num(t.value);
        if (t.dataset.discount) cart[Number(t.dataset.discount)].discount = num(t.value);
        renderCart();
    });
    $('cart').addEventListener('click', e => {
        const b = e.target.closest('[data-remove]');
        if (b) { cart.splice(Number(b.dataset.remove), 1); renderCart(); }
    });
    $('clear').addEventListener('click', () => { if (cart.length === 0 || confirm('Clear this sale?')) { cart = []; setCustomer(null); renderCart(); } });
    $('pay').addEventListener('click', openPayment);
    ['pay-cash', 'pay-card', 'pay-wallet', 'pay-credit'].forEach(id => $(id).addEventListener('input', updateChange));
    $('pay-complete').addEventListener('click', e => run(e.target, complete));
    $('pending-retry').addEventListener('click', e => run(e.target, () => send(JSON.parse(localStorage.getItem(pendingKey())))));

    $('customer').addEventListener('input', () => {
        $('customer-results').innerHTML = customerSearch($('customer').value).map(c =>
            `<button type="button" class="list-group-item list-group-item-action" data-customer="${c.id}">${esc(c.name)} <small class="text-muted">${esc(c.code)} ${esc(c.phone)}</small></button>`).join('');
    });
    const chooseCustomer = e => { const b = e.target.closest('[data-customer]'); if (b) { setCustomer(data.customers.get(Number(b.dataset.customer))); show('quick-add', false); } };
    $('customer-results').addEventListener('click', chooseCustomer);
    $('qa-same-list').addEventListener('click', chooseCustomer);
    $('customer-clear').addEventListener('click', () => setCustomer(null));
    $('customer-add').addEventListener('click', () => { show('quick-add', true); $('qa-name').focus(); });
    $('qa-cancel').addEventListener('click', () => { show('quick-add', false); pendingCustomer = null; });
    $('qa-button').addEventListener('click', e => run(e.target, () => quickAdd(false)));
    $('qa-anyway').addEventListener('click', e => run(e.target, () => quickAdd(true)));

    document.addEventListener('keydown', e => {
        if (e.key === 'F2') { e.preventDefault(); setView('sell'); $('search').focus(); }
        else if (e.key === 'F9' && view === 'sell') { e.preventDefault(); openPayment(); }
        else if (e.key === 'F7' && has('POS.Return') && state.session) { e.preventDefault(); setView('return'); $('return-receipt').focus(); }
        else if (e.key === 'Escape' && view !== 'sell') setView('sell');
        else if (e.key === 'Enter' && view === 'payment' && e.target.tagName === 'INPUT') { e.preventDefault(); run($('pay-complete'), complete); }
    });

    run(null, async () => {
        await load();
        if (state.terminal) await sync();
        renderCart();
        // Product and customer changes every 5 minutes.
        setInterval(() => { if (state && state.terminal) sync().catch(() => { }); }, 5 * 60 * 1000);
    });
})();
