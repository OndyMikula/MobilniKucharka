window.mkSwipe = (function () {
    var EDGE = 28, LOCK = 6, ANIM = 260;
    var COMMIT_DIST = 0.1, FLICK_SPEED = 0.25, FLICK_MIN = 18;
    var ref = null, host = null, track = null, pill = null;
    var enabled = false, inited = false, mountedAll = false;
    var current = 0, count = 4;
    var s = null, busy = false, suppressUntil = 0, busyTimer = 0;

    function blocked(el) {
        return !!(el.closest && el.closest('input,textarea,select,.rating-slider,.star-rating,.no-swipe')) ||
            !!document.querySelector('.modal-overlay,.dev-full');
    }

    // Pozice pásu: aktuální záložka + posun prstu
    function place(dx, animate) {
        track.style.transition = animate ? 'transform ' + ANIM + 'ms cubic-bezier(.2,0,0,1)' : 'none';
        track.style.transform = 'translate3d(calc(' + (-current * 100) + '% + ' + dx + 'px),0,0)';
    }

    function lockBusy() {
        busy = true;
        clearTimeout(busyTimer);
        busyTimer = setTimeout(function () { busy = false; }, ANIM + 30);
    }

    function goTo(i, animate) {
        current = i;
        place(0, animate);
        if (animate) lockBusy();
    }

    function paintPill(dx, w) {
        if (!pill) return;
        pill.style.transition = 'none';
        pill.style.transform = 'translateX(' + ((current - dx / w) * 100) + '%)';
    }

    function pillTo(i) {
        if (!pill) return;
        pill.style.removeProperty('transition');
        pill.style.transform = 'translateX(' + (i * 100) + '%)';
    }

    function pillReset() {
        if (!pill) return;
        pill.style.removeProperty('transition');
        pill.style.removeProperty('transform');
    }

    function down(e) {
        if (!enabled || busy || !e.isPrimary) return;
        if (e.clientX < EDGE || e.clientX > window.innerWidth - EDGE || blocked(e.target)) return;

        pill = document.querySelector('.nav-pill');

        // První dotek připojí všechny záložky
        if (!mountedAll && ref) {
            mountedAll = true;
            ref.invokeMethodAsync('MountAll');
        }

        s = {
            id: e.pointerId, x0: e.clientX, y0: e.clientY, dx: 0,
            locked: false, edge: false, w: window.innerWidth, raf: 0,
            pts: [{ t: performance.now(), x: e.clientX }]
        };
    }

    function frame() {
        if (!s) return;
        s.raf = 0;
        place(s.dx, false);
        if (!s.edge) paintPill(s.dx, s.w);
    }

    function move(e) {
        if (!s || e.pointerId !== s.id) return;

        var dx = e.clientX - s.x0, dy = e.clientY - s.y0;

        s.pts.push({ t: performance.now(), x: e.clientX });
        if (s.pts.length > 8) s.pts.shift();

        if (!s.locked) {
            if (Math.abs(dy) >= 10 && Math.abs(dy) > Math.abs(dx)) { s = null; return; }
            if (Math.abs(dx) < LOCK || Math.abs(dx) <= Math.abs(dy) * 1.2) return;
            s.locked = true;
            if (host.setPointerCapture) host.setPointerCapture(e.pointerId);
        }

        s.edge = (dx > 0 && current === 0) || (dx < 0 && current === count - 1);
        s.dx = s.edge ? dx * 0.25 : dx;
        if (!s.raf) s.raf = requestAnimationFrame(frame);
    }

    // Rychlost z posledních 100 ms (px/ms)
    function speedOf(g) {
        var pts = g.pts, last = pts[pts.length - 1];
        if (performance.now() - last.t > 100) return 0;

        var first = last;
        for (var i = pts.length - 1; i >= 0; i--) {
            if (last.t - pts[i].t <= 100) first = pts[i]; else break;
        }
        return (last.x - first.x) / Math.max(last.t - first.t, 1);
    }

    function up(e) {
        if (!s || e.pointerId !== s.id) return;
        var g = s;
        s = null;
        if (g.raf) cancelAnimationFrame(g.raf);
        if (!g.locked) return;

        suppressUntil = performance.now() + 350;

        var dir = g.dx < 0 ? 1 : -1;
        var target = current + dir;
        var v = speedOf(g);
        var flick = Math.abs(v) > FLICK_SPEED && Math.abs(g.dx) > FLICK_MIN && (v < 0) === (g.dx < 0);
        var commit = target >= 0 && target < count && (Math.abs(g.dx) > g.w * COMMIT_DIST || flick);

        if (commit) {
            goTo(target, true);
            pillTo(target);
            ref.invokeMethodAsync('SwipeToTab', dir);
        } else {
            goTo(current, true);
            pillReset();
        }
    }

    function cancel(e) {
        if (!s || e.pointerId !== s.id) return;
        var wasLocked = s.locked;
        s = null;
        if (wasLocked) { goTo(current, true); pillReset(); }
    }

    // Po tažení nesmí projít klepnutí
    document.addEventListener('click', function (e) {
        if (performance.now() < suppressUntil) {
            e.stopImmediatePropagation();
            e.preventDefault();
        }
    }, true);

    return {
        init: function (dotNetRef) {
            ref = dotNetRef;
            host = document.querySelector('.page-content');
            track = document.querySelector('.pager-track');
            if (!host || !track) return;
            host.addEventListener('pointerdown', down, { passive: true });
            host.addEventListener('pointermove', move, { passive: true });
            host.addEventListener('pointerup', up, { passive: true });
            host.addEventListener('pointercancel', cancel, { passive: true });
        },
        setState: function (on, i, n) {
            enabled = on;
            count = n;
            if (!track) return;

            if (!inited) {
                inited = true;
                current = i;
                place(0, false);
            } else if (i !== current) {
                goTo(i, true);
            }

            if (!s) {
                pill = document.querySelector('.nav-pill');
                pillReset();
            }
        }
    };
})();