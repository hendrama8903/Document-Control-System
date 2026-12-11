// QMS markup on a P4D registration (2026-12-10, Hendra). Loaded by PDFBookPreview.cshtml when the
// viewer is opened with ?markup=<registration>. Document Control marks the document up while
// checking it (Draft / Checking): pen, highlight, box and notes. The registrant sees the marks
// read-only, also later from the revision history. The PDF itself is never changed.
// Positions are stored as 0..1 of the page as it is upright in the viewer (rotation 0), so a mark
// stays in its place at any zoom or rotation. pdf-book.js fires "bk:sheet" when a page is drawn.
(function () {
    var cfg = window.BOOK_MARKUP;
    if (!cfg) return;

    var SVG = "http://www.w3.org/2000/svg";
    var COLORS = ["#D92D20", "#1570EF", "#079455"];
    var HIGHLIGHT = "#FACC15";
    var marks = [], canEdit = false, loaded = false, visible = true;
    var tool = null, color = COLORS[0], undoStack = [];
    var pages = {};               // page -> { sheet, layer, svg, group, pins, rotation }

    // ------------------------------------------------------------------ geometry
    // (u, v) on the upright page -> (x, y) on the sheet as shown, both 0..1
    function toView(u, v, r) {
        if (r === 90) return [1 - v, u];
        if (r === 180) return [1 - u, 1 - v];
        if (r === 270) return [v, 1 - u];
        return [u, v];
    }
    function fromView(x, y, r) {
        if (r === 90) return [y, 1 - x];
        if (r === 180) return [1 - x, 1 - y];
        if (r === 270) return [1 - y, x];
        return [x, y];
    }
    function matrix(r) {
        if (r === 90) return "matrix(0,1,-1,0,1,0)";
        if (r === 180) return "matrix(-1,0,0,-1,1,1)";
        if (r === 270) return "matrix(0,-1,1,0,0,1)";
        return "";
    }
    function round(n) { return Math.round(n * 10000) / 10000; }

    // ------------------------------------------------------------------ helpers
    function el(tag, attrs, parent) {
        var e = document.createElementNS(SVG, tag);
        for (var k in attrs) e.setAttribute(k, attrs[k]);
        if (parent) parent.appendChild(e);
        return e;
    }
    function html(tag, cls, parent, text) {
        var e = document.createElement(tag);
        if (cls) e.className = cls;
        if (text != null) e.textContent = text;
        if (parent) parent.appendChild(e);
        return e;
    }
    function when(at) {
        var d = new Date(at);
        if (isNaN(d)) return "";
        var m = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"][d.getMonth()];
        var p = function (n) { return (n < 10 ? "0" : "") + n; };
        return p(d.getDate()) + " " + m + " " + d.getFullYear() + " " + p(d.getHours()) + ":" + p(d.getMinutes());
    }
    var toastTimer = null;
    function toast(text, bad) {
        var t = document.getElementById("mk-toast") || html("div", "", document.body);
        t.id = "mk-toast";
        t.className = bad ? "bad" : "";
        t.textContent = text;
        t.style.display = "block";
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { t.style.display = "none"; }, 2600);
    }
    function post(url, data) {
        var body = new URLSearchParams();
        for (var k in data) if (data[k] != null) body.append(k, data[k]);
        return fetch(url, { method: "POST", credentials: "same-origin", body: body })
            .then(function (r) { if (!r.ok) throw new Error("HTTP " + r.status); return r.json(); });
    }

    // ------------------------------------------------------------------ the layer on a page
    function layerFor(page, sheet, rotation) {
        var info = pages[page];
        if (!info || info.sheet !== sheet) {
            var layer = html("div", "mk-layer");
            var svg = el("svg", { viewBox: "0 0 1 1", preserveAspectRatio: "none", "class": "mk-svg" }, layer);
            var group = el("g", {}, svg);
            var pins = html("div", "mk-pins", layer);
            info = pages[page] = { sheet: sheet, layer: layer, svg: svg, group: group, pins: pins, rotation: 0 };
            layer.addEventListener("pointerdown", function (e) { startDraw(e, page); });
        }
        info.rotation = rotation;
        sheet.appendChild(info.layer);           // always above the canvas drawn last
        updateLayerMode();
        return info;
    }

    function strokeWidth(info, kind) {
        var w = info.sheet.clientWidth || 700;
        var base = kind === "HIGHLIGHT" ? 16 : 2.6;
        return Math.max(1, base * w / 760);
    }

    function drawMark(info, m, preview) {
        var pts = m.points;
        var node;
        if (m.kind === "PEN" || m.kind === "HIGHLIGHT") {
            node = el("polyline", {
                points: pts.map(function (p) { return p[0] + "," + p[1]; }).join(" "),
                fill: "none",
                stroke: m.kind === "HIGHLIGHT" ? HIGHLIGHT : m.color,
                "stroke-width": strokeWidth(info, m.kind),
                "stroke-linecap": m.kind === "HIGHLIGHT" ? "butt" : "round",
                "stroke-linejoin": "round",
                "stroke-opacity": m.kind === "HIGHLIGHT" ? 0.4 : 1,
                "vector-effect": "non-scaling-stroke",
                "class": "mk-mark"
            }, info.group);
        } else if (m.kind === "BOX" && pts.length >= 2) {
            var x = Math.min(pts[0][0], pts[1][0]), y = Math.min(pts[0][1], pts[1][1]);
            node = el("rect", {
                x: x, y: y, width: Math.abs(pts[1][0] - pts[0][0]), height: Math.abs(pts[1][1] - pts[0][1]),
                fill: m.color, "fill-opacity": 0.06, stroke: m.color, "stroke-width": strokeWidth(info, "BOX"),
                "vector-effect": "non-scaling-stroke", "class": "mk-mark"
            }, info.group);
        } else if (m.kind === "NOTE") {
            var at = toView(pts[0][0], pts[0][1], info.rotation);
            var pin = html("button", "mk-pin", info.pins);
            pin.type = "button";
            pin.style.left = (at[0] * 100) + "%";
            pin.style.top = (at[1] * 100) + "%";
            pin.style.background = m.color;
            pin.innerHTML = '<i class="fa fa-comment"></i>';
            pin.title = m.note || "";
            pin.addEventListener("pointerdown", function (e) { e.stopPropagation(); });
            pin.addEventListener("click", function (e) { e.stopPropagation(); if (tool === "ERASE") removeMark(m); else showNote(m, pin); });
            node = pin;
        }
        if (node && !preview) {
            node.dataset.id = m.id;
            if (m.kind !== "NOTE") node.addEventListener("click", function (e) { if (tool === "ERASE") { e.stopPropagation(); removeMark(m); } });
            m.node = node;
        }
        return node;
    }

    function renderPage(page) {
        var info = pages[page];
        if (!info || !loaded) return;
        info.group.setAttribute("transform", matrix(info.rotation));
        while (info.group.firstChild) info.group.removeChild(info.group.firstChild);
        info.pins.innerHTML = "";
        marks.forEach(function (m) { if (m.page === page) drawMark(info, m); });
        info.layer.style.display = visible ? "" : "none";
    }

    var jumpTo = null;            // read only: open at the first marked page
    document.addEventListener("bk:sheet", function (e) {
        var d = e.detail;
        layerFor(d.page, d.sheet, d.rotation);
        renderPage(d.page);
        jumpIfReady();
    });
    function jumpIfReady() {
        if (jumpTo && window.bkViewer && Object.keys(pages).length) {
            var p = jumpTo;
            jumpTo = null;
            if (p > 1) setTimeout(function () { window.bkViewer.goToPage(p); }, 150);
        }
    }

    // ------------------------------------------------------------------ drawing
    var drawing = null;
    function pointOn(info, e) {
        var r = info.layer.getBoundingClientRect();
        var x = Math.min(1, Math.max(0, (e.clientX - r.left) / r.width));
        var y = Math.min(1, Math.max(0, (e.clientY - r.top) / r.height));
        var p = fromView(x, y, info.rotation);
        return [round(p[0]), round(p[1])];
    }

    function startDraw(e, page) {
        if (!tool || tool === "ERASE" || !canEdit || e.button > 0) return;
        var info = pages[page];
        e.preventDefault();
        var p = pointOn(info, e);
        // the click that opens the note editor must not reach the "click outside closes it" handler
        if (tool === "NOTE") { e.stopPropagation(); openNoteEditor(page, p); return; }
        drawing = { page: page, info: info, mark: { kind: tool, color: color, points: [p], page: page } };
        info.layer.setPointerCapture(e.pointerId);
        drawing.node = drawMark(info, drawing.mark, true);
        info.layer.addEventListener("pointermove", moveDraw);
        info.layer.addEventListener("pointerup", endDraw);
        info.layer.addEventListener("pointercancel", endDraw);
    }
    function moveDraw(e) {
        if (!drawing) return;
        var p = pointOn(drawing.info, e), pts = drawing.mark.points;
        if (drawing.mark.kind === "BOX") { pts[1] = p; }
        else {
            var last = pts[pts.length - 1];
            if (Math.abs(p[0] - last[0]) + Math.abs(p[1] - last[1]) < 0.002) return;
            pts.push(p);
        }
        if (drawing.node) drawing.node.remove();
        drawing.node = drawMark(drawing.info, drawing.mark, true);
    }
    function endDraw() {
        if (!drawing) return;
        var d = drawing;
        drawing = null;
        d.info.layer.removeEventListener("pointermove", moveDraw);
        d.info.layer.removeEventListener("pointerup", endDraw);
        d.info.layer.removeEventListener("pointercancel", endDraw);
        if (d.node) d.node.remove();
        var pts = d.mark.points;
        if (d.mark.kind === "BOX" && (pts.length < 2 || Math.abs(pts[1][0] - pts[0][0]) < 0.005 || Math.abs(pts[1][1] - pts[0][1]) < 0.005)) return;
        if (d.mark.kind !== "BOX" && pts.length < 2) pts.push([pts[0][0] + 0.002, pts[0][1] + 0.002]);
        save(d.mark);
    }

    function save(m) {
        marks.push(m);
        renderPage(m.page);
        post(cfg.urls.add, { ctrlId: cfg.ctrlId, page: m.page, kind: m.kind, color: m.color, data: JSON.stringify(m.points), note: m.note })
            .then(function (r) {
                if (!r || !r.status) throw new Error((r && r.message) || "The markup could not be saved.");
                m.id = r.id; m.by = r.by; m.at = r.at; m.mine = true;
                undoStack.push(m);
                renderPage(m.page);
                refreshList();
            })
            .catch(function (err) {
                marks.splice(marks.indexOf(m), 1);
                renderPage(m.page);
                toast(err.message || "The markup could not be saved.", true);
            });
    }

    function removeMark(m) {
        if (!canEdit) return;
        if (!m.mine) { toast("You can only remove your own markup.", true); return; }
        post(cfg.urls.remove, { markId: m.id })
            .then(function (r) {
                if (!r || !r.status) throw new Error((r && r.message) || "The markup could not be removed.");
                marks.splice(marks.indexOf(m), 1);
                undoStack = undoStack.filter(function (x) { return x !== m; });
                closePopover();
                renderPage(m.page);
                refreshList();
            })
            .catch(function (err) { toast(err.message, true); });
    }

    // ------------------------------------------------------------------ notes
    var popover = null;
    function closePopover() { if (popover) { popover.remove(); popover = null; } }
    function placePopover(anchorRect) {
        var w = popover.offsetWidth, h = popover.offsetHeight;
        var left = Math.min(window.innerWidth - w - 10, Math.max(10, anchorRect.left + anchorRect.width / 2 - w / 2));
        var top = anchorRect.bottom + 8 + h > window.innerHeight ? anchorRect.top - h - 8 : anchorRect.bottom + 8;
        popover.style.left = left + "px";
        popover.style.top = Math.max(10, top) + "px";
    }

    function showNote(m, pin) {
        closePopover();
        popover = html("div", "mk-popover", document.body);
        html("div", "mk-popover-text", popover, m.note || "");
        html("div", "mk-popover-meta", popover, [m.by, when(m.at)].filter(Boolean).join(" · "));
        if (canEdit && m.mine) {
            var del = html("button", "mk-link-danger", popover, "Remove note");
            del.type = "button";
            del.addEventListener("click", function () { removeMark(m); });
        }
        placePopover(pin.getBoundingClientRect());
    }

    function openNoteEditor(page, p) {
        closePopover();
        var info = pages[page], at = toView(p[0], p[1], info.rotation), r = info.layer.getBoundingClientRect();
        popover = html("div", "mk-popover mk-editor", document.body);
        html("div", "mk-popover-title", popover, "Note on page " + page);
        var ta = html("textarea", "", popover);
        ta.maxLength = 500;
        ta.rows = 4;
        ta.placeholder = "What should be corrected here?";
        var foot = html("div", "mk-editor-foot", popover);
        var cancel = html("button", "mk-btn", foot, "Cancel");
        var ok = html("button", "mk-btn mk-btn-primary", foot, "Add Note");
        cancel.type = ok.type = "button";
        cancel.addEventListener("click", closePopover);
        ok.addEventListener("click", function () {
            var text = ta.value.trim();
            if (!text) { ta.focus(); return; }
            closePopover();
            save({ kind: "NOTE", color: color, points: [p], page: page, note: text });
        });
        ta.addEventListener("keydown", function (e) {
            if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) ok.click();
            if (e.key === "Escape") { e.stopPropagation(); closePopover(); }
        });
        placePopover({ left: r.left + at[0] * r.width - 1, width: 2, top: r.top + at[1] * r.height, bottom: r.top + at[1] * r.height });
        ta.focus();
    }

    document.addEventListener("pointerdown", function (e) {
        if (popover && !popover.contains(e.target) && !(e.target.closest && e.target.closest(".mk-pin"))) closePopover();
    });

    // ------------------------------------------------------------------ toolbar and list
    var bar = html("div", "mk-bar", document.body);
    bar.setAttribute("role", "toolbar");
    bar.setAttribute("aria-label", "Markup");
    var head = html("div", "mk-bar-head", bar);
    head.innerHTML = '<i class="fa fa-pencil-square-o"></i> <span>QMS Markup</span>';
    var tools = html("div", "mk-tools", bar);

    function button(icon, title, onClick, parent) {
        var b = html("button", "mk-tool", parent || tools);
        b.type = "button";
        b.title = title;
        b.setAttribute("aria-label", title);
        b.innerHTML = icon;
        b.addEventListener("click", onClick);
        return b;
    }
    var toolButtons = {};
    function setTool(t) {
        tool = tool === t ? null : t;
        Object.keys(toolButtons).forEach(function (k) { toolButtons[k].classList.toggle("active", tool === k); });
        updateLayerMode();
        closePopover();
    }
    function updateLayerMode() {
        document.body.classList.toggle("mk-drawing", !!tool && tool !== "ERASE");
        document.body.classList.toggle("mk-erasing", tool === "ERASE");
        document.body.dataset.mkTool = tool || "";
    }

    var editTools = html("div", "mk-edit", tools);
    toolButtons.PEN = button('<i class="fa fa-pencil"></i>', "Pen", function () { setTool("PEN"); }, editTools);
    toolButtons.HIGHLIGHT = button('<i class="fa fa-paint-brush"></i>', "Highlight", function () { setTool("HIGHLIGHT"); }, editTools);
    toolButtons.BOX = button('<i class="fa fa-square-o"></i>', "Box", function () { setTool("BOX"); }, editTools);
    toolButtons.NOTE = button('<i class="fa fa-comment-o"></i>', "Note", function () { setTool("NOTE"); }, editTools);
    toolButtons.ERASE = button('<i class="fa fa-eraser"></i>', "Remove a markup (click it)", function () { setTool("ERASE"); }, editTools);
    var colorWrap = html("div", "mk-colors", editTools);
    COLORS.forEach(function (c) {
        var s = html("button", "mk-color" + (c === color ? " active" : ""), colorWrap);
        s.type = "button";
        s.style.background = c;
        s.title = "Colour";
        s.addEventListener("click", function () {
            color = c;
            Array.prototype.forEach.call(colorWrap.children, function (x) { x.classList.toggle("active", x === s); });
        });
    });
    button('<i class="fa fa-undo"></i>', "Undo my last markup (Ctrl+Z)", function () {
        var last = undoStack[undoStack.length - 1];
        if (last) removeMark(last); else toast("Nothing to undo.");
    }, editTools);

    var eye = button('<i class="fa fa-eye"></i>', "Hide markup", function () {
        visible = !visible;
        eye.innerHTML = visible ? '<i class="fa fa-eye"></i>' : '<i class="fa fa-eye-slash"></i>';
        eye.title = visible ? "Hide markup" : "Show markup";
        Object.keys(pages).forEach(function (p) { pages[p].layer.style.display = visible ? "" : "none"; });
    });
    var listBtn = button('<i class="fa fa-list"></i><b class="mk-count">0</b>', "Markup list", function () { list.classList.toggle("open"); refreshList(); });

    var list = html("div", "mk-list", document.body);
    function refreshList() {
        listBtn.querySelector(".mk-count").textContent = marks.filter(function (m) { return m.id; }).length;
        if (!list.classList.contains("open")) return;
        // beside the toolbar, whatever its width
        list.style.right = (window.innerWidth - bar.getBoundingClientRect().left + 10) + "px";
        list.innerHTML = "";
        var top = html("div", "mk-list-head", list, "Markup");
        var x = html("button", "mk-list-close", top);
        x.type = "button";
        x.innerHTML = "&times;";
        x.addEventListener("click", function () { list.classList.remove("open"); });
        var saved = marks.filter(function (m) { return m.id; }).sort(function (a, b) { return a.page - b.page || a.id - b.id; });
        if (!saved.length) html("div", "mk-list-empty", list, canEdit ? "No markup yet. Pick a tool and mark the page." : "No markup on this document.");
        var labels = { PEN: "Pen", HIGHLIGHT: "Highlight", BOX: "Box", NOTE: "Note" };
        saved.forEach(function (m) {
            var item = html("button", "mk-item", list);
            item.type = "button";
            html("span", "mk-item-page", item, "p. " + m.page);
            var body = html("span", "mk-item-body", item);
            html("b", "", body, m.kind === "NOTE" ? m.note : labels[m.kind]);
            html("small", "", body, [m.by, when(m.at)].filter(Boolean).join(" · "));
            item.addEventListener("click", function () { if (window.bkViewer) window.bkViewer.goToPage(m.page); });
        });
    }

    // keyboard: Esc leaves a tool before the viewer closes; Ctrl+Z undoes
    window.addEventListener("keydown", function (e) {
        if (e.target && e.target.tagName === "TEXTAREA") return;
        if (e.key === "Escape" && (tool || popover)) { e.stopImmediatePropagation(); closePopover(); if (tool) setTool(tool); }
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "z" && canEdit) {
            e.preventDefault(); e.stopImmediatePropagation();
            var last = undoStack[undoStack.length - 1];
            if (last) removeMark(last);
        }
    }, true);

    // ------------------------------------------------------------------ load
    fetch(cfg.urls.get + "?ctrlId=" + encodeURIComponent(cfg.ctrlId), { credentials: "same-origin" })
        .then(function (r) { if (!r.ok) throw new Error("HTTP " + r.status); return r.json(); })
        .then(function (r) {
            if (!r || !r.status) throw new Error((r && r.message) || "The markup could not be loaded.");
            canEdit = !!r.canEdit;
            marks = (r.marks || []).map(function (m) {
                var points = [];
                try { points = JSON.parse(m.data) || []; } catch (e) { points = []; }
                return { id: m.id, page: m.page, kind: m.kind, color: m.color, points: points, note: m.note, by: m.by, at: m.at, mine: m.mine };
            });
            loaded = true;
            bar.classList.toggle("can-edit", canEdit);
            head.querySelector("span").textContent = canEdit ? "QMS Markup" : "QMS Markup (read only)";
            Object.keys(pages).forEach(function (p) { renderPage(parseInt(p, 10)); });
            refreshList();
            if (!canEdit && marks.length) {
                list.classList.add("open");
                refreshList();
                jumpTo = Math.min.apply(null, marks.map(function (m) { return m.page; }));
                jumpIfReady();
            }
        })
        .catch(function (err) {
            bar.classList.add("mk-error");
            head.querySelector("span").textContent = "Markup not available";
            toast(err.message, true);
        });
})();
