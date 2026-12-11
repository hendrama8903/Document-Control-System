// Document viewer (Views/Preview/PDFBookPreview.cshtml) inside the popup of My Documents and the
// other menus (doc-viewer-modal.js).
//  * Read mode (default since 2026-11-26): one page under the other, scrolled, fitted to the width,
//    so a procedure or form can be read without zooming.
//  * Book mode (request Hendra 2026-11-18): two pages side by side (page 1 alone on the right like
//    a cover), turned in 3D.
// A thumbnail panel, zoom presets (fit width / fit page / 100%) and the choices are remembered per
// browser. Pages are rendered with PDF.js to <canvas>, so the browser's PDF toolbar (print /
// download) is never shown - a deterrent, not a guarantee (same as PDFPreview.cshtml).
(function () {
    var $ = function (id) { return document.getElementById(id); };
    var stage = $("bk-stage"), book = $("bk-book"), scroller = $("bk-scroll");
    var slotL = book.querySelector(".bk-left"), slotR = book.querySelector(".bk-right");
    var leaf = book.querySelector(".bk-leaf");
    var faceFront = leaf.querySelector(".bk-front"), faceBack = leaf.querySelector(".bk-back");
    var pageInput = $("bk-page-input"), thumbs = $("bk-thumbs");

    var pdfDoc = null, n = 0;
    var baseW = 595, baseH = 842;          // page 1 at scale 1 (as rotated), used to fit the screen
    var natW = 595, natH = 842;            // page 1 at scale 1, not rotated by the viewer
    var rotation = 0;                      // viewer rotation on top of the PDF's own: 0/90/180/270
    var mode = "scroll";                   // "scroll" (read) | "spread" (book)
    var fitMode = "width";                 // "width" | "page" | "custom" (zoom presets)
    var zoom = 1;                          // relative to the fit
    var scale = 1;                         // PDF points -> CSS pixels
    var spread = 0;                        // book position
    var current = 1;                       // the page being read
    var cache = {};                        // page number -> Promise<canvas> at the current scale (book)
    var generation = 0;                    // bumps when the scale changes; late renders are dropped
    var busy = false;
    var reduceMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

    var MIN_SCALE = 0.25, MAX_SCALE = 5, ZOOM_STEP = 1.15, MAX_CANVAS = 4096;
    var ACTUAL = 96 / 72;                  // 100% = the paper size on screen
    var PREF_KEY = "dms.docviewer.prefs";

    // ------------------------------------------------------------------ preferences (per browser)
    var prefs = {};
    try { prefs = JSON.parse(localStorage.getItem(PREF_KEY) || "{}") || {}; } catch (e) { prefs = {}; }
    function savePrefs() {
        try { localStorage.setItem(PREF_KEY, JSON.stringify({ mode: mode, fit: fitMode === "custom" ? "width" : fitMode, thumbs: thumbs.classList.contains("open") })); } catch (e) { }
    }

    // ------------------------------------------------------------------ geometry
    function pagesOf(s) {
        if (s === 0) return { l: null, r: 1 };
        var l = 2 * s, r = 2 * s + 1;
        return { l: l <= n ? l : null, r: r <= n ? r : null };
    }
    function spreadCount() { return 1 + Math.floor(n / 2); }
    function spreadOfPage(p) { return p <= 1 ? 0 : Math.floor(p / 2); }

    function stageSize() {
        var cs = getComputedStyle(stage);
        return {
            w: stage.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight),
            h: stage.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom)
        };
    }
    // the scale of a fit: width = the page as wide as the stage (read mode, capped so a wide
    // screen does not blow a page up), page = a whole page (or spread) on screen
    function fitScale(kind) {
        var s = stageSize(), across = mode === "spread" ? 2 : 1;
        var page = Math.min(s.w / (baseW * across), s.h / baseH);
        if (kind === "page" || mode === "spread") return Math.max(0.1, page);
        return Math.max(0.1, Math.min(s.w / baseW, ACTUAL * 1.6));
    }
    function computeScale() {
        if (fitMode === "custom") scale = Math.max(MIN_SCALE, Math.min(MAX_SCALE, scale));
        else scale = fitScale(fitMode) * zoom;
    }

    // ------------------------------------------------------------------ rendering
    function renderPage(p, atScale, maxPx) {
        return pdfDoc.getPage(p).then(function (pg) {
            var vp = pg.getViewport({ scale: atScale, rotation: ((pg.rotate || 0) + rotation) % 360 });
            // sharp on HiDPI screens, but never past the canvas size browsers can draw
            var out = window.devicePixelRatio || 1;
            var biggest = Math.max(vp.width, vp.height);
            if (biggest * out > (maxPx || MAX_CANVAS)) out = (maxPx || MAX_CANVAS) / biggest;
            var canvas = document.createElement("canvas");
            canvas.width = Math.floor(vp.width * out);
            canvas.height = Math.floor(vp.height * out);
            canvas.style.width = Math.floor(vp.width) + "px";
            canvas.style.height = Math.floor(vp.height) + "px";
            var transform = out !== 1 ? [out, 0, 0, out, 0, 0] : null;
            return pg.render({ canvasContext: canvas.getContext("2d"), viewport: vp, transform: transform }).promise
                .then(function () { return canvas; });
        });
    }

    function getCanvas(p) {
        if (!p) return Promise.resolve(null);
        if (cache[p]) return cache[p];
        var gen = generation;
        cache[p] = renderPage(p, scale).then(function (c) { return gen === generation ? c : null; });
        return cache[p];
    }
    function resetCache() { cache = {}; generation++; }

    // ================================================================== READ MODE (scroll)
    var sheets = [], observer = null;

    function buildSheets() {
        scroller.innerHTML = "";
        sheets = [];
        if (observer) observer.disconnect();
        var w = Math.floor(baseW * scale), h = Math.floor(baseH * scale);
        for (var p = 1; p <= n; p++) {
            var sheet = document.createElement("div");
            sheet.className = "bk-sheet";
            sheet.dataset.page = p;
            sheet.style.width = w + "px";
            sheet.style.height = h + "px";
            sheet.innerHTML = '<span class="bk-sheet-no">' + p + '</span>';
            scroller.appendChild(sheet);
            sheets.push(sheet);
        }
        // render a page when it comes near the screen, drop it when it is far away (memory)
        observer = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) {
                var sheet = e.target;
                if (e.isIntersecting) drawSheet(sheet);
                else if (sheet.dataset.drawn) { sheet.querySelector("canvas") && sheet.removeChild(sheet.querySelector("canvas")); delete sheet.dataset.drawn; }
            });
        }, { root: stage, rootMargin: "900px 0px" });
        sheets.forEach(function (s) { observer.observe(s); });
    }

    function drawSheet(sheet) {
        if (sheet.dataset.drawn) return;
        sheet.dataset.drawn = "1";
        var gen = generation, p = parseInt(sheet.dataset.page, 10);
        sheet.classList.add("loading");
        renderPage(p, scale).then(function (canvas) {
            if (gen !== generation || !sheet.dataset.drawn) return;
            var old = sheet.querySelector("canvas");
            if (old) sheet.removeChild(old);
            // a page of another size than page 1 takes its own size
            sheet.style.width = canvas.style.width;
            sheet.style.height = canvas.style.height;
            sheet.appendChild(canvas);
            sheet.classList.remove("loading");
            // the QMS markup layer (pdf-markup.js, 2026-12-10) draws itself over the page
            document.dispatchEvent(new CustomEvent("bk:sheet", { detail: { sheet: sheet, page: p, rotation: rotation, scale: scale } }));
        });
    }

    // the page in the middle of the screen is the current one
    function trackCurrent() {
        if (mode !== "scroll" || !sheets.length) return;
        var mid = stage.scrollTop + stage.clientHeight * 0.35, found = 1;
        for (var i = 0; i < sheets.length; i++) {
            if (sheets[i].offsetTop <= mid) found = i + 1; else break;
        }
        if (found !== current) { current = found; updateUI(); markThumb(); }
    }

    function scrollToPage(p, smooth) {
        var sheet = sheets[p - 1];
        if (!sheet) return;
        current = p;
        stage.scrollTo({ top: sheet.offsetTop - 16, behavior: smooth && !reduceMotion ? "smooth" : "auto" });
        updateUI(); markThumb();
    }

    // re-lay the pages at a new scale and keep the reader at the same spot of the same page
    function relayoutScroll() {
        var p = current, sheet = sheets[p - 1];
        var within = sheet ? (stage.scrollTop - sheet.offsetTop) / Math.max(1, sheet.offsetHeight) : 0;
        generation++;
        buildSheets();
        var target = sheets[p - 1];
        if (target) stage.scrollTop = target.offsetTop + within * target.offsetHeight;
        updateUI();
    }

    // ================================================================== BOOK MODE (spread)
    function prune() {
        var keep = {}, centre = pagesOf(spread).l || pagesOf(spread).r;
        for (var p = centre - 6; p <= centre + 7; p++) keep[p] = true;
        Object.keys(cache).forEach(function (k) { if (!keep[k]) delete cache[k]; });
    }
    function preload() {
        prune();
        [spread - 1, spread + 1].forEach(function (s) {
            if (s < 0 || s >= spreadCount()) return;
            var p = pagesOf(s);
            getCanvas(p.l); getCanvas(p.r);
        });
    }
    function place(slot, canvas) {
        slot.innerHTML = "";
        if (canvas) {
            slot.appendChild(canvas);
            slot.classList.remove("blank");
            slot.style.width = slot.style.height = "";
        } else {
            // an empty half keeps the book's shape (left of the cover, right of the last page)
            slot.classList.add("blank");
            slot.style.width = Math.floor(baseW * scale) + "px";
            slot.style.height = Math.floor(baseH * scale) + "px";
        }
    }
    function showSpread() {
        book.classList.toggle("zoomed", scale > fitScale("page") * 1.001);
        var gen = generation, p = pagesOf(spread);
        return Promise.all([getCanvas(p.l), getCanvas(p.r)]).then(function (c) {
            if (gen !== generation) return;
            place(slotL, c[0]);
            place(slotR, c[1]);
            book.classList.add("ready");
            current = p.l || p.r;
            updateUI(); markThumb();
            preload();
        });
    }
    function turnSpread(dir) {
        var target = spread + dir;
        if (target < 0 || target >= spreadCount()) return;
        busy = true;
        var nw = pagesOf(target), gen = generation;
        Promise.all([getCanvas(nw.l), getCanvas(nw.r)]).then(function (c) {
            if (gen !== generation) { busy = false; return; }
            var newL = c[0], newR = c[1];
            spread = target;
            if (reduceMotion) { place(slotL, newL); place(slotR, newR); finishTurn(); return; }

            // The leaf lies on the page being turned: its front is that page, its back is the
            // page that lands on the other side. The page under it already shows the new one.
            var moving = (dir > 0 ? slotR : slotL).querySelector("canvas");
            var landing = dir > 0 ? newL : newR;
            var w = moving ? moving.offsetWidth : Math.floor(baseW * scale);
            var h = moving ? moving.offsetHeight : Math.floor(baseH * scale);
            faceFront.innerHTML = ""; faceBack.innerHTML = "";
            if (moving) faceFront.appendChild(moving);
            if (landing) faceBack.appendChild(landing);
            leaf.style.width = w + "px";
            leaf.style.height = h + "px";
            leaf.style.left = (dir > 0 ? slotL.offsetWidth : 0) + "px";
            leaf.style.transformOrigin = dir > 0 ? "left center" : "right center";
            leaf.style.transition = "none";
            leaf.style.transform = "rotateY(0deg)";
            leaf.classList.add("turning");
            if (dir > 0) place(slotR, newR); else place(slotL, newL);
            void leaf.offsetWidth;          // start the transition from 0deg
            leaf.style.transition = "";
            leaf.style.transform = dir > 0 ? "rotateY(-180deg)" : "rotateY(180deg)";
            var done = false;
            var end = function () {
                if (done) return;
                done = true;
                if (dir > 0) place(slotL, landing); else place(slotR, landing);
                faceFront.innerHTML = ""; faceBack.innerHTML = "";
                leaf.classList.remove("turning");
                leaf.style.transition = "none";
                leaf.style.transform = "";
                finishTurn();
            };
            leaf.addEventListener("transitionend", end, { once: true });
            setTimeout(end, 900);           // in case transitionend never fires
        });
    }
    function finishTurn() {
        busy = false;
        var p = pagesOf(spread);
        current = p.l || p.r;
        updateUI(); markThumb();
        preload();
        stage.scrollTop = 0;
    }

    // ================================================================== common
    function go(dir) {
        if (busy || !pdfDoc) return;
        if (mode === "spread") turnSpread(dir);
        else scrollToPage(Math.max(1, Math.min(n, current + dir)), true);
    }

    function goToPage(p) {
        if (busy || !pdfDoc || isNaN(p)) return;
        p = Math.max(1, Math.min(n, p));
        if (mode === "scroll") return scrollToPage(p, Math.abs(p - current) <= 3);
        var s = spreadOfPage(p);
        if (s === spread) return updateUI();
        if (Math.abs(s - spread) === 1) return turnSpread(s - spread);
        spread = s;
        showSpread();
    }

    function rerender() {
        computeScale();
        resetCache();
        stage.classList.toggle("is-scroll", mode === "scroll");
        stage.classList.toggle("is-book", mode === "spread");
        book.style.display = mode === "spread" ? "" : "none";
        scroller.style.display = mode === "scroll" ? "" : "none";
        if (mode === "scroll") relayoutScroll();
        else showSpread();
    }

    // zoom: a preset (width / page / actual) or a step from the current scale
    function setFit(kind) {
        if (kind === "actual") { fitMode = "custom"; scale = ACTUAL; }
        else { fitMode = kind; zoom = 1; }
        closeZoomMenu();
        rerender();
        savePrefs();
    }
    function stepZoom(dir) {
        var next = Math.max(MIN_SCALE, Math.min(MAX_SCALE, scale * (dir > 0 ? ZOOM_STEP : 1 / ZOOM_STEP)));
        if (Math.abs(next - scale) < 0.001) return;
        fitMode = "custom";
        scale = next;
        rerender();
    }

    // Rotate every page by 90 degrees (dir 1 = clockwise). Only the view turns; the file is not
    // changed and the next opening starts upright again.
    function rotate(dir) {
        if (busy || !pdfDoc) return;
        rotation = (rotation + (dir > 0 ? 90 : 270)) % 360;
        var sideways = rotation % 180 !== 0;
        baseW = sideways ? natH : natW;
        baseH = sideways ? natW : natH;
        rerender();
        buildThumbs();
    }

    function setMode(m) {
        if (m === mode || busy) return;
        if (m === "spread" && window.BOOK_FORCE_SCROLL) return;   // markup works in read mode only
        var first = current;
        mode = m;
        if (fitMode === "custom") { fitMode = mode === "spread" ? "page" : "width"; zoom = 1; }
        if (mode === "spread") { spread = spreadOfPage(first); if (fitMode === "width") fitMode = "page"; }
        else { current = first; if (fitMode === "page") fitMode = "width"; }
        rerender();
        if (mode === "scroll") scrollToPage(first, false);
        savePrefs();
    }

    // ------------------------------------------------------------------ thumbnails
    var thumbObserver = null;
    function buildThumbs() {
        var list = $("bk-thumb-list");
        list.innerHTML = "";
        if (thumbObserver) thumbObserver.disconnect();
        var tw = 118, th = Math.round(tw * baseH / baseW);
        for (var p = 1; p <= n; p++) {
            var b = document.createElement("button");
            b.type = "button";
            b.className = "bk-thumb";
            b.dataset.page = p;
            b.title = "Page " + p;
            b.innerHTML = '<span class="bk-thumb-img" style="width:' + tw + 'px;height:' + th + 'px"></span><span class="bk-thumb-no">' + p + '</span>';
            b.addEventListener("click", function () { goToPage(parseInt(this.dataset.page, 10)); });
            list.appendChild(b);
        }
        thumbObserver = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) {
                if (!e.isIntersecting) return;
                var b = e.target, box = b.querySelector(".bk-thumb-img");
                if (box.dataset.drawn) return;
                box.dataset.drawn = "1";
                pdfDoc.getPage(parseInt(b.dataset.page, 10)).then(function (pg) {
                    var one = pg.getViewport({ scale: 1, rotation: ((pg.rotate || 0) + rotation) % 360 });
                    return renderPage(parseInt(b.dataset.page, 10), tw / one.width, 400);
                }).then(function (c) { box.innerHTML = ""; c.style.width = "100%"; c.style.height = "auto"; box.style.height = "auto"; box.appendChild(c); });
            });
        }, { root: list, rootMargin: "300px 0px" });
        Array.prototype.forEach.call(list.children, function (b) { thumbObserver.observe(b); });
        markThumb();
    }
    function markThumb() {
        var list = $("bk-thumb-list");
        var visible = mode === "spread" ? [pagesOf(spread).l, pagesOf(spread).r] : [current];
        Array.prototype.forEach.call(list.children, function (b) {
            var on = visible.indexOf(parseInt(b.dataset.page, 10)) >= 0;
            b.classList.toggle("active", on);
            if (on && thumbs.classList.contains("open") && b === list.querySelector(".active")) {
                var top = b.offsetTop - list.scrollTop;
                if (top < 0 || top > list.clientHeight - b.offsetHeight) list.scrollTop = b.offsetTop - list.clientHeight / 3;
            }
        });
    }
    function toggleThumbs(open) {
        open = open === undefined ? !thumbs.classList.contains("open") : open;
        thumbs.classList.toggle("open", open);
        document.body.classList.toggle("bk-thumbs-open", open);
        $("bk-thumbs-btn").classList.toggle("active", open);
        setTimeout(function () { if (pdfDoc) { rerender(); markThumb(); } }, 220);   // the stage got narrower / wider
        savePrefs();
    }

    // ------------------------------------------------------------------ zoom menu
    function openZoomMenu() {
        var menu = $("bk-zoom-menu");
        menu.hidden = !menu.hidden;
        var label = $("bk-zoom-label").getBoundingClientRect();
        menu.style.left = (label.left + label.width / 2) + "px";
    }
    function closeZoomMenu() { $("bk-zoom-menu").hidden = true; }

    // ------------------------------------------------------------------ toolbar state
    function updateUI() {
        var atStart, atEnd;
        if (mode === "spread") {
            var p = pagesOf(spread);
            pageInput.value = p.l && p.r ? p.l + "-" + p.r : String(p.l || p.r);
            atStart = spread === 0;
            atEnd = spread >= spreadCount() - 1;
        } else {
            pageInput.value = String(current);
            atStart = current <= 1;
            atEnd = current >= n;
        }
        $("bk-page-total").textContent = "/ " + n;
        $("bk-first").disabled = $("bk-prev").disabled = $("bk-side-prev").disabled = atStart;
        $("bk-last").disabled = $("bk-next").disabled = $("bk-side-next").disabled = atEnd;
        $("bk-zoom-label").innerHTML = Math.round(scale / ACTUAL * 100) + '% <i class="fa fa-caret-up"></i>';
        $("bk-zoom-out").disabled = scale <= MIN_SCALE + 0.001;
        $("bk-zoom-in").disabled = scale >= MAX_SCALE - 0.001;
        Array.prototype.forEach.call(document.querySelectorAll("#bk-zoom-menu button"), function (b) {
            b.classList.toggle("active", b.dataset.fit === fitMode || (b.dataset.fit === "actual" && fitMode === "custom" && Math.abs(scale - ACTUAL) < 0.001));
        });
        var modeBtn = $("bk-mode");
        modeBtn.classList.toggle("active", mode === "spread");
        modeBtn.innerHTML = mode === "spread" ? '<i class="fa fa-book"></i>' : '<i class="fa fa-book"></i>';
        modeBtn.title = mode === "spread" ? "Back to reading view (B)" : "Book view (B)";
        modeBtn.disabled = n < 2 || !!window.BOOK_FORCE_SCROLL;
        $("bk-rotate-right").classList.toggle("active", rotation !== 0);
        $("bk-rotate-right").title = "Rotate right (R)" + (rotation ? " - now " + rotation + "°" : "");
    }

    // ------------------------------------------------------------------ events
    $("bk-prev").addEventListener("click", function () { go(-1); });
    $("bk-next").addEventListener("click", function () { go(1); });
    $("bk-side-prev").addEventListener("click", function () { go(-1); });
    $("bk-side-next").addEventListener("click", function () { go(1); });
    $("bk-first").addEventListener("click", function () { goToPage(1); });
    $("bk-last").addEventListener("click", function () { goToPage(n); });
    $("bk-zoom-in").addEventListener("click", function () { stepZoom(1); });
    $("bk-zoom-out").addEventListener("click", function () { stepZoom(-1); });
    $("bk-zoom-label").addEventListener("click", function (e) { e.stopPropagation(); openZoomMenu(); });
    Array.prototype.forEach.call(document.querySelectorAll("#bk-zoom-menu button"), function (b) {
        b.addEventListener("click", function (e) { e.stopPropagation(); setFit(b.dataset.fit); });
    });
    document.addEventListener("click", closeZoomMenu);
    $("bk-mode").addEventListener("click", function () { setMode(mode === "spread" ? "scroll" : "spread"); });
    $("bk-thumbs-btn").addEventListener("click", function () { toggleThumbs(); });
    $("bk-fullscreen").addEventListener("click", toggleFullscreen);
    $("bk-rotate-right").addEventListener("click", function () { rotate(1); });
    $("bk-rotate-left").addEventListener("click", function () { rotate(-1); });
    stage.addEventListener("scroll", function () { window.requestAnimationFrame(trackCurrent); }, { passive: true });

    // book: click the right page to go forward, the left page to go back (not while zoomed in)
    slotR.addEventListener("click", function () { if (!book.classList.contains("zoomed") && !slotR.classList.contains("blank")) go(1); });
    slotL.addEventListener("click", function () { if (!book.classList.contains("zoomed") && !slotL.classList.contains("blank")) go(-1); });

    pageInput.addEventListener("focus", function () { pageInput.select(); });
    pageInput.addEventListener("keydown", function (e) {
        if (e.key === "Enter") {
            e.preventDefault();
            goToPage(parseInt(pageInput.value, 10));
            pageInput.blur();
        } else if (e.key === "Escape") {
            updateUI();
            pageInput.blur();
        }
        e.stopPropagation();
    });
    pageInput.addEventListener("blur", updateUI);

    document.addEventListener("keydown", function (e) {
        // typing a markup note is not a shortcut
        if (e.target && (e.target.tagName === "TEXTAREA" || (e.target.tagName === "INPUT" && e.target !== pageInput))) return;
        var k = e.key ? e.key.toLowerCase() : "";
        if ((e.ctrlKey || e.metaKey) && (k === "p" || k === "s")) { e.preventDefault(); e.stopPropagation(); return; }
        if (e.ctrlKey || e.metaKey || e.altKey) return;
        switch (e.key) {
            case "ArrowRight": e.preventDefault(); go(1); break;
            case "ArrowLeft": e.preventDefault(); go(-1); break;
            // read mode scrolls with the page keys; book mode turns
            case "PageDown": case " ": if (mode === "spread") { e.preventDefault(); go(1); } break;
            case "PageUp": if (mode === "spread") { e.preventDefault(); go(-1); } break;
            case "Home": e.preventDefault(); goToPage(1); break;
            case "End": e.preventDefault(); goToPage(n); break;
            case "+": case "=": stepZoom(1); break;
            case "-": stepZoom(-1); break;
            case "0": setFit(mode === "spread" ? "page" : "width"); break;
            case "b": case "B": setMode(mode === "spread" ? "scroll" : "spread"); break;
            case "t": case "T": toggleThumbs(); break;
            case "f": case "F": toggleFullscreen(); break;
            case "r": rotate(1); break;
            case "R": rotate(e.shiftKey ? -1 : 1); break;
            case "Escape":
                if ($("bk-zoom-menu").hidden === false) { closeZoomMenu(); break; }
                // the popup in the parent page closes on Esc too (focus is inside this frame)
                if (!document.fullscreenElement && window.parent !== window)
                    window.parent.postMessage({ type: "dms-docviewer-close" }, window.location.origin);
                break;
        }
    });

    // swipe on touch screens (book mode; read mode scrolls)
    var touchX = null;
    stage.addEventListener("touchstart", function (e) { touchX = mode === "spread" && e.touches.length === 1 && !book.classList.contains("zoomed") ? e.touches[0].clientX : null; }, { passive: true });
    stage.addEventListener("touchend", function (e) {
        if (touchX === null) return;
        var dx = e.changedTouches[0].clientX - touchX;
        if (Math.abs(dx) > 50) go(dx < 0 ? 1 : -1);
        touchX = null;
    });

    function toggleFullscreen() {
        if (document.fullscreenElement) document.exitFullscreen();
        else if (document.documentElement.requestFullscreen) document.documentElement.requestFullscreen().catch(function () { });
    }
    document.addEventListener("fullscreenchange", function () {
        $("bk-fullscreen").innerHTML = document.fullscreenElement ? '<i class="fa fa-compress"></i>' : '<i class="fa fa-expand"></i>';
    });

    var resizeTimer = null, lastWidth = window.innerWidth;
    window.addEventListener("resize", function () {
        clearTimeout(resizeTimer);
        resizeTimer = setTimeout(function () {
            // a fit follows the window; a chosen zoom stays
            if (pdfDoc && !busy && fitMode !== "custom") rerender();
            lastWidth = window.innerWidth;
        }, 150);
    });

    // ------------------------------------------------------------------ deterrents
    document.addEventListener("contextmenu", function (e) { e.preventDefault(); });
    document.addEventListener("dragstart", function (e) { e.preventDefault(); });
    window.addEventListener("beforeprint", function () { $("bk-blocked").style.display = "flex"; });
    window.addEventListener("afterprint", function () { $("bk-blocked").style.display = "none"; });

    // ------------------------------------------------------------------ header info for the popup
    // status, date, owner and the copy, from the server (ViewAttachment); the popup shows them
    try {
        if (window.BOOK_DOC_INFO && window.parent !== window)
            window.parent.postMessage({ type: "dms-docviewer-info", info: window.BOOK_DOC_INFO }, window.location.origin);
    } catch (e) { }

    // ------------------------------------------------------------------ for the markup layer
    window.bkViewer = { goToPage: function (p) { goToPage(p); }, current: function () { return current; } };

    // ------------------------------------------------------------------ load
    fetch(BOOK_PDF_URL, { credentials: "same-origin" })
        .then(function (resp) {
            if (!resp.ok) throw new Error("HTTP " + resp.status);
            return resp.arrayBuffer();
        })
        .then(function (buf) { return pdfjsLib.getDocument({ data: buf }).promise; })
        .then(function (doc) {
            pdfDoc = doc;
            n = doc.numPages;
            return doc.getPage(1);
        })
        .then(function (first) {
            var vp = first.getViewport({ scale: 1 });
            natW = baseW = vp.width;
            natH = baseH = vp.height;
            // the reader's last choice; book mode only where it makes sense (2+ upright pages, wide screen)
            var wantBook = !window.BOOK_FORCE_SCROLL && prefs.mode === "spread" && n >= 2 && baseW <= baseH && stage.clientWidth >= 760;
            mode = wantBook ? "spread" : "scroll";
            fitMode = prefs.fit === "page" || mode === "spread" ? "page" : "width";
            var openThumbs = prefs.thumbs === undefined ? (n > 2 && window.innerWidth >= 1100) : !!prefs.thumbs;
            if (n < 2 || window.innerWidth < 760) openThumbs = false;
            thumbs.classList.toggle("open", openThumbs);
            document.body.classList.toggle("bk-thumbs-open", openThumbs);
            $("bk-thumbs-btn").classList.toggle("active", openThumbs);
            $("bk-thumbs-btn").disabled = n < 2;
            buildThumbs();
            rerender();
        })
        .then(function () {
            $("bk-loading").style.display = "none";
            window.focus();
        })
        .catch(function () {
            $("bk-loading").innerHTML = '<i class="fa fa-exclamation-triangle" style="font-size:28px;color:#F79009"></i><span>The document could not be loaded. Close the viewer and try again.</span>';
        });
})();
