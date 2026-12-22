window.mkBounce = (function () {
    var SELECTOR = '.recipe-cards-container,.search-results-container,.bookmarks-grid';
    var MAX = 120, SOFT = 240;
    var st = null;

    // Odpor roste s tažením, strop MAX
    function rubber(d) { return MAX * (1 - Math.exp(-d / SOFT)); }

    function apply(px) {
        var c = st.c;
        c.__bt = (c.__bt || 0) + 1;
        c.style.transition = 'none';
        c.style.transform = 'translate3d(0,' + px + 'px,0)';
        st.off = px;
    }

    function release() {
        if (!st || st.off === 0) return;

        var c = st.c;
        var id = c.__bt = (c.__bt || 0) + 1;
        c.style.transition = 'transform 420ms cubic-bezier(.22,1.25,.36,1)';
        c.style.transform = 'translate3d(0,0,0)';
        st.off = 0;

        // Transform se po návratu uklidí, ať nerozbije fixní prvky uvnitř
        setTimeout(function () {
            if (c.__bt !== id) return;
            c.style.transition = '';
            c.style.transform = '';
        }, 470);
    }

    function start(e) {
        if (e.touches.length !== 1) return;
        var c = e.target.closest && e.target.closest(SELECTOR);
        if (!c) return;

        var t = e.touches[0];
        st = { c: c, x0: t.clientX, y0: t.clientY, last: t.clientY, dir: 0, anchor: 0, off: 0, dead: false };
    }

    function move(e) {
        if (!st || st.dead) return;

        var t = e.touches[0], c = st.c, y = t.clientY;

        // Vodorovné tažení patří přepínání záložek
        if (st.dir === 0 && Math.abs(t.clientX - st.x0) > Math.abs(y - st.y0) + 8) { st.dead = true; return; }

        if (st.dir === 0) {
            var top = c.scrollTop <= 0;
            var bottom = c.scrollTop + c.clientHeight >= c.scrollHeight - 1;

            if (top && y > st.last) { st.dir = 1; st.anchor = y; }
            else if (bottom && y < st.last) { st.dir = -1; st.anchor = y; }
        }

        st.last = y;
        if (st.dir === 0) return;

        var d = (y - st.anchor) * st.dir;
        if (d <= 0) {
            release();
            st.dir = 0;
            return;
        }

        apply(rubber(d) * st.dir);
    }

    function end() {
        release();
        st = null;
    }

    document.addEventListener('touchstart', start, { passive: true });
    document.addEventListener('touchmove', move, { passive: true });
    document.addEventListener('touchend', end, { passive: true });
    document.addEventListener('touchcancel', end, { passive: true });

    return {};
})();