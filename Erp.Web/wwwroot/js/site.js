// Shell behaviour shared by every page: the sidebar on small screens, status badges coloured by their word,
// and wide tables that scroll sideways instead of breaking the page.
(function () {
    'use strict';

    // ---- sidebar on small screens
    document.addEventListener('click', e => {
        if (e.target.closest('[data-sidebar-toggle]')) document.body.classList.toggle('sidebar-open');
        else if (e.target.closest('[data-sidebar-close]')) document.body.classList.remove('sidebar-open');
    });
    document.addEventListener('keydown', e => { if (e.key === 'Escape') document.body.classList.remove('sidebar-open'); });

    // ---- status badges: neutral badges get a colour from the status they show
    const tones = [
        ['status-bad', /^(cancel+ed|rejected|reversed|expired|overdue|void|inactive|blocked|failed|refused|lost|short)\b/i],
        ['status-good', /^(approved|posted|paid|accepted|delivered|received|completed?|done|active|awarded|won|live|matched|sent to accounting|customer|supplier|ok|reconciled|closed)\b/i],
        ['status-wait', /^(submitted|pending|waiting|in review|inspected|partly|partial|partially|sent|ordered|in progress|development|review|open|needs review|flagged|draft sent)\b/i],
        ['status-info', /^(prospect|new|backlog|maintenance|feedback)\b/i],
        ['status-idle', /^(draft|not sent|none)\b/i]
    ];

    function colourBadges(root) {
        root.querySelectorAll('.badge.text-bg-light, .badge.text-bg-secondary, .badge.bg-light, .badge.bg-secondary').forEach(b => {
            if (b.dataset.toned) return;
            b.dataset.toned = '1';
            const word = b.textContent.trim();
            const hit = tones.find(([, re]) => re.test(word));
            if (hit) b.classList.add(hit[0]);
        });
    }

    // ---- wide tables scroll inside the sheet
    function wrapTables(root) {
        root.querySelectorAll('.app-content table.table').forEach(t => {
            if (t.closest('.table-responsive') || t.dataset.noWrap !== undefined) return;
            const wrap = document.createElement('div');
            wrap.className = 'table-responsive';
            t.parentNode.insertBefore(wrap, t);
            wrap.appendChild(t);
        });
    }

    function enhance(root) {
        colourBadges(root);
        wrapTables(root);
    }

    document.addEventListener('DOMContentLoaded', () => {
        enhance(document);
        // Content added later (partials loaded by script) gets the same treatment.
        new MutationObserver(list => list.forEach(m => m.addedNodes.forEach(n => { if (n.nodeType === 1) enhance(n); })))
            .observe(document.querySelector('.app-content') || document.body, { childList: true, subtree: true });
    });
})();
