// MedReach guided tour. No dependencies and no network calls, so it works on a LAN with no internet.
// Content lives in tour-content.js; this file is identical in the Web and Field apps.
(function () {
    'use strict';

    var config = null;
    var run = null;
    var ui = {};

    function el(tag, cls, text) {
        var node = document.createElement(tag);
        if (cls) { node.className = cls; }
        if (text) { node.textContent = text; }
        return node;
    }

    function button(cls, text, onClick) {
        var node = el('button', cls, text);
        node.type = 'button';
        node.addEventListener('click', onClick);
        return node;
    }

    // Drawn inline so they show on a LAN with no internet.
    var ICONS = {
        compass: '<circle cx="12" cy="12" r="9"/><path d="M15.5 8.5l-2 5-5 2 2-5z"/>',
        screen: '<rect x="3" y="4" width="18" height="14" rx="3"/><path d="M3 9h18M8 21h8"/>',
        route: '<circle cx="6" cy="18" r="2.5"/><circle cx="18" cy="6" r="2.5"/><path d="M8.5 18H15a3 3 0 000-6H9a3 3 0 010-6h6.5"/>',
        close: '<path d="M6 6l12 12M18 6L6 18"/>'
    };

    function icon(name, cls) {
        var node = el('span', cls);
        node.setAttribute('aria-hidden', 'true');
        node.innerHTML = '<svg viewBox="0 0 24 24">' + ICONS[name] + '</svg>';
        return node;
    }

    function store(key, value) {
        try {
            if (value === undefined) { return window.localStorage.getItem(key); }
            window.localStorage.setItem(key, value);
        } catch (e) { /* storage blocked: the tour still works, it is just offered again */ }
        return null;
    }

    function route() {
        var base = new URL(document.baseURI).pathname;
        var path = window.location.pathname;
        if (path.indexOf(base) === 0) { path = path.slice(base.length); }
        return path.replace(/^\/+|\/+$/g, '').toLowerCase();
    }

    function isShown(node) {
        if (!node || !node.getClientRects().length) { return false; }
        if (window.getComputedStyle(node).visibility === 'hidden') { return false; }
        var r = node.getBoundingClientRect();
        // Off-canvas menus sit entirely to the left or right of the screen.
        return r.width > 0 && r.height > 0 && r.right > 1 && r.left < window.innerWidth - 1;
    }

    function find(selector) {
        var nodes = document.querySelectorAll(selector);
        for (var i = 0; i < nodes.length; i++) {
            if (isShown(nodes[i])) { return nodes[i]; }
        }
        return null;
    }

    function wait(ms) {
        return new Promise(function (resolve) { window.setTimeout(resolve, ms); });
    }

    async function waitFor(selector, timeout) {
        var end = Date.now() + timeout;
        var node = find(selector);
        while (!node && Date.now() < end) {
            await wait(80);
            node = find(selector);
        }
        return node;
    }

    // Open the phone/tablet side menu or a collapsed menu group so the target can be seen.
    async function reveal(step) {
        if (!step.sel) { return null; }

        var menu = config.menu;
        if (menu) {
            var shell = document.querySelector(menu.shell);
            var isOpen = shell && shell.classList.contains(menu.openClass);
            if (step.inMenu && !isOpen && find(menu.opener)) {
                find(menu.opener).click();
                await wait(380);
            } else if (!step.inMenu && isOpen && find(menu.closer)) {
                find(menu.closer).click();
                await wait(380);
            }
        }

        var target = find(step.sel);
        if (!target && step.group) {
            var toggle = find(step.group);
            // An already open group has rendered everything this role can see, so don't wait on it.
            if (toggle && !toggle.classList.contains('is-open')) {
                toggle.click();
                await waitFor(step.group + '.is-open', 1500);
                target = await waitFor(step.sel, 300);
            }
        }
        return target;
    }

    function place() {
        if (!run || !ui.card) { return; }
        var target = run.target;
        var spot = ui.spot;
        var card = ui.card;
        var vw = window.innerWidth;
        var vh = window.innerHeight;

        if (target && !isShown(target)) {
            // Blazor may have re-rendered the element; look it up again.
            target = run.target = find(run.steps[run.index].sel);
        }

        spot.classList.toggle('is-empty', !target);
        if (!target) {
            spot.style.cssText = 'top:50%;left:50%;width:0;height:0';
            card.style.top = Math.max(12, (vh - card.offsetHeight) / 2) + 'px';
            card.style.left = Math.max(12, (vw - card.offsetWidth) / 2) + 'px';
            return;
        }

        var r = target.getBoundingClientRect();
        var pad = 6;
        var top = Math.max(4, r.top - pad);
        var bottom = Math.min(vh - 4, r.bottom + pad);
        spot.style.top = top + 'px';
        spot.style.left = (r.left - pad) + 'px';
        spot.style.width = (r.width + pad * 2) + 'px';
        spot.style.height = Math.max(0, bottom - top) + 'px';

        var cw = card.offsetWidth;
        var ch = card.offsetHeight;
        var x = r.left + r.width / 2 - cw / 2;
        var y;
        if (bottom + 12 + ch <= vh) {
            y = bottom + 12;
        } else if (top - 12 - ch >= 0) {
            y = top - 12 - ch;
        } else {
            y = vh - ch - 12;
            if (r.right + 16 + cw <= vw) { x = r.right + 16; y = Math.max(12, top); }
        }
        card.style.left = Math.min(Math.max(12, x), Math.max(12, vw - cw - 12)) + 'px';
        card.style.top = Math.min(Math.max(12, y), Math.max(12, vh - ch - 12)) + 'px';
    }

    async function show(index, direction) {
        if (!run || run.busy) { return; }
        var current = run;
        current.busy = true;

        while (index >= 0 && index < current.steps.length) {
            var step = current.steps[index];
            var target = await reveal(step);
            if (run !== current) { return; }
            if (!step.sel || target) {
                current.index = index;
                current.target = target;
                if (target) {
                    var r = target.getBoundingClientRect();
                    if (r.top < 70 || r.bottom > window.innerHeight - 110) {
                        target.scrollIntoView({ block: r.height > window.innerHeight * 0.6 ? 'start' : 'center' });
                    }
                }
                ui.title.textContent = step.title;
                ui.text.textContent = step.text;
                // No total: menu items hidden from this role are only discovered as the tour reaches them.
                ui.count.textContent = 'Step ' + (index + 1);
                ui.back.disabled = index === 0;
                var last = index === current.steps.length - 1;
                ui.next.textContent = last ? 'Finish' : 'Next';
                ui.next.classList.toggle('is-finish', last);
                ui.bar.style.width = ((index + 1) / current.steps.length * 100) + '%';
                current.busy = false;
                ui.card.classList.remove('is-entering');
                void ui.card.offsetWidth; // restart the entrance animation
                ui.card.classList.add('is-entering');
                place();
                ui.next.focus({ preventScroll: true });
                return;
            }
            // Not available to this role or not on screen: drop it so the step numbers stay continuous.
            current.steps.splice(index, 1);
            if (direction < 0) { index -= 1; }
        }

        current.busy = false;
        if (!current.steps.length) {
            // Never leave a press of Guide with no response.
            current.steps.push({ title: 'Nothing to point out yet', text: 'This screen has no items to explain right now. Try again once it has loaded or has records.' });
            show(0, 1);
        } else if (index >= current.steps.length) {
            stop();
        }
    }

    function onKey(e) {
        if (!run) { return; }
        if (e.key === 'Escape') { stop(); }
        else if (e.key === 'ArrowRight') { show(run.index + 1, 1); }
        else if (e.key === 'ArrowLeft') { show(run.index - 1, -1); }
    }

    function start(steps) {
        stop();
        closeChooser();

        ui.block = el('div', 'mr-tour-block');
        ui.spot = el('div', 'mr-tour-spot');
        ui.card = el('div', 'mr-tour-card');
        ui.card.setAttribute('role', 'dialog');
        ui.card.setAttribute('aria-modal', 'true');
        ui.card.setAttribute('aria-labelledby', 'mr-tour-title');

        ui.count = el('span', 'mr-tour-count');
        ui.title = el('h2', 'mr-tour-title');
        ui.title.id = 'mr-tour-title';
        ui.text = el('p', 'mr-tour-text');
        ui.back = button('mr-tour-btn', 'Back', function () { show(run.index - 1, -1); });
        ui.next = button('mr-tour-btn is-primary', 'Next', function () { show(run.index + 1, 1); });

        var heading = el('div');
        heading.append(ui.count, ui.title);
        var close = button('mr-tour-close', '', stop);
        close.setAttribute('aria-label', 'Close the guide');
        close.append(icon('close'));
        var head = el('div', 'mr-tour-head');
        head.append(icon('compass', 'mr-tour-badge'), heading, close);

        var progress = el('div', 'mr-tour-progress');
        ui.bar = el('span');
        progress.append(ui.bar);

        var actions = el('div', 'mr-tour-actions');
        actions.append(button('mr-tour-btn is-link', 'Skip tour', stop), el('span', 'mr-tour-gap'), ui.back, ui.next);
        ui.card.append(head, progress, ui.text, actions);
        document.body.append(ui.block, ui.spot, ui.card);

        run = { steps: steps.slice(), index: 0, target: null, busy: false, path: route() };
        document.addEventListener('keydown', onKey);
        show(0, 1);
    }

    function stop() {
        if (!run) { return; }
        run = null;
        document.removeEventListener('keydown', onKey);
        ui.block.remove();
        ui.spot.remove();
        ui.card.remove();
        ui.card = null;
        var menu = config.menu;
        if (menu) {
            var shell = document.querySelector(menu.shell);
            if (shell && shell.classList.contains(menu.openClass) && find(menu.closer)) { find(menu.closer).click(); }
        }
    }

    function screenTour() {
        var current = route();
        for (var i = 0; i < config.screens.length; i++) {
            if (config.screens[i].match.test(current)) { return config.screens[i]; }
        }
        return null;
    }

    function closeChooser() {
        if (ui.chooser) { ui.chooser.remove(); ui.chooser = null; }
    }

    function openChooser() {
        if (ui.chooser) { closeChooser(); return; }
        var box = ui.chooser = el('div', 'mr-tour-chooser');
        var signedIn = !!document.querySelector(config.signedIn);
        var screen = screenTour();

        var head = el('div', 'mr-tour-chooser-head');
        head.append(el('strong', null, 'How can we help?'), el('span', null, 'Pick a quick walkthrough'));
        var list = el('div', 'mr-tour-chooser-list');
        box.append(head, list);

        if (screen) {
            list.append(choice('screen', 'Explain this screen', 'What each part of this page does', function () {
                start(screen.steps);
            }));
        }
        if (signedIn) {
            list.append(choice('route', 'Tour the whole app', 'Walk through the main features', function () {
                if (route() === '') {
                    start(config.appTour);
                    return;
                }
                closeChooser();
                store(config.key + '.resume', '1');
                var home = document.querySelector(config.homeLink);
                if (home) { home.click(); }
            }));
        }
        document.body.append(box);
    }

    function choice(iconName, title, hint, onClick) {
        var node = button('mr-tour-choice', '', onClick);
        var copy = el('span');
        copy.append(el('b', null, title), el('small', null, hint));
        node.append(icon(iconName, 'mr-tour-choice-ico'), copy);
        return node;
    }

    // Keeps the Guide button present (Blazor can re-render around it) and follows navigation.
    function tick() {
        if (!document.body) { return; }

        var ready = !!document.querySelector(config.signedIn) || !!screenTour();
        if (ready && !ui.fab) {
            ui.fab = button('mr-tour-fab', '', openChooser);
            ui.fab.setAttribute('aria-label', 'Open the app guide');
            ui.fab.append(icon('compass', 'mr-tour-fab-ico'), el('span', null, 'Guide'));
        }
        if (ui.fab) {
            if (!ready) { ui.fab.remove(); }
            else if (!ui.fab.isConnected) { document.body.append(ui.fab); }
        }

        if (run) {
            if (route() !== run.path) { stop(); }
            else { place(); }
            return;
        }

        if (route() !== '' || !document.querySelector(config.signedIn) || !find(config.homeReady)) { return; }

        if (store(config.key + '.resume') === '1') {
            store(config.key + '.resume', '0');
            start(config.appTour);
        } else if (!store(config.key + '.seen')) {
            store(config.key + '.seen', '1');   // offered automatically once per browser
            start(config.appTour);
        }
    }

    window.medreachTour = {
        init: function (options) {
            config = options;
            window.setInterval(tick, 250);
            window.addEventListener('resize', function () {
                // Rotating a tablet can push the highlighted item off screen: bring it back.
                if (run && run.target) { run.target.scrollIntoView({ block: 'center' }); }
                place();
            });
            window.addEventListener('scroll', place, true);
            document.addEventListener('click', function (e) {
                if (ui.chooser && !ui.chooser.contains(e.target) && !(ui.fab && ui.fab.contains(e.target))) { closeChooser(); }
            });
        }
    };
})();
