window.mkCrop = (function () {
    var MIN_W = 0.25;
    var stage, img, box, aspect, guideAspect, view, n, drag, init;

    // výška/šířka boxu ve zlomcích zobrazeného obrázku
    function k() { return view.w / (view.h * aspect); }

    function render() {
        box.style.left = (view.left + n.x * view.w) + 'px';
        box.style.top = (view.top + n.y * view.h) + 'px';
        box.style.width = (n.w * view.w) + 'px';
        box.style.height = (n.h * view.h) + 'px';
    }

    function layout() {
        var sr = stage.getBoundingClientRect(), ir = img.getBoundingClientRect();
        view = { left: ir.left - sr.left, top: ir.top - sr.top, w: ir.width, h: ir.height };
        var kk = k();

        if (!n) {
            var w = init ? init.w : (kk <= 1 ? 1 : 1 / kk);
            w = Math.min(Math.max(w, 0.05), Math.min(1, 1 / kk));
            n = { w: w, h: w * kk, x: 0, y: 0 };
            n.x = init ? Math.min(Math.max(init.x, 0), 1 - n.w) : (1 - n.w) / 2;
            n.y = init ? Math.min(Math.max(init.y, 0), 1 - n.h) : (1 - n.h) / 2;
        } else {
            n.h = n.w * kk;
        }
        render();
    }

    function pos(e) {
        var sr = stage.getBoundingClientRect();
        return { x: (e.clientX - sr.left - view.left) / view.w, y: (e.clientY - sr.top - view.top) / view.h };
    }

    function down(e) {
        if (!view) return;
        var h = e.target.getAttribute && e.target.getAttribute('data-h');
        drag = { id: e.pointerId, mode: h || 'move', p0: pos(e), n0: { x: n.x, y: n.y, w: n.w, h: n.h } };
        box.setPointerCapture(e.pointerId);
        e.preventDefault();
    }

    function move(e) {
        if (!drag || e.pointerId !== drag.id) return;
        var p = pos(e), n0 = drag.n0, kk = k();

        if (drag.mode === 'move') {
            n.x = Math.min(Math.max(n0.x + p.x - drag.p0.x, 0), 1 - n.w);
            n.y = Math.min(Math.max(n0.y + p.y - drag.p0.y, 0), 1 - n.h);
        } else {
            var left = drag.mode.indexOf('l') >= 0, top = drag.mode.indexOf('t') >= 0;
            var ax = left ? n0.x + n0.w : n0.x;     // kotva = protější roh
            var ay = top ? n0.y + n0.h : n0.y;
            var want = left ? ax - p.x : p.x - ax;
            var max = Math.min(left ? ax : 1 - ax, (top ? ay : 1 - ay) / kk);
            var w = Math.min(Math.max(want, Math.min(MIN_W, max)), max);

            n.w = w;
            n.h = w * kk;
            n.x = left ? ax - w : ax;
            n.y = top ? ay - n.h : ay;
        }
        render();
    }

    function up() { drag = null; }

    // "x;y;w;h" -> objekt, jinak null
    function parse(text) {
        if (!text) return null;
        var p = text.split(';').map(parseFloat);
        return (p.length === 4 && p.every(isFinite)) ? { x: p[0], y: p[1], w: p[2] } : null;
    }

    return {
        start: function (stageEl, imgEl, boxEl, aspectRatio, guide, initial) {
            stage = stageEl; img = imgEl; box = boxEl;
            aspect = aspectRatio; guideAspect = guide;
            init = parse(initial);
            n = null; view = null; drag = null;

            box.onpointerdown = down;
            box.onpointermove = move;
            box.onpointerup = up;
            box.onpointercancel = up;

            var g = box.querySelector('.crop-guide');
            var f = guideAspect > 0 ? guideAspect / aspect : 1;
            if (g) {
                if (f < 0.97) {
                    g.style.display = 'block';
                    g.style.width = (f * 100) + '%';
                    g.style.left = ((1 - f) / 2 * 100) + '%';
                } else {
                    g.style.display = 'none';
                }
            }

            if (img.complete && img.naturalWidth) layout(); else img.onload = layout;
        },
        getRect: function () {
            return n ? [n.x, n.y, n.w, n.h] : [0, 0, 1, 1];
        }
    };
})();