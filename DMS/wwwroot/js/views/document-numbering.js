// Master Data > Document Numbering (P8 2026-11-25, P9 2026-11-26, P10 2026-12-16): tabs Number (one grid of counters with
// the level's format, Set Number / Reset / Delete / History) and Library (the formats).
// Server values come from documentNumberingConfig in Views/MSequence/Index.cshtml.
var dnCfg = documentNumberingConfig;

function dnEsc(s) { return $("<div>").text(s == null ? "" : s).html(); }
function dnDate(d, fmt) { return d ? moment(d).format(fmt || "DD MMM YYYY") : ""; }

// ======================================================================
// Number Format
// ======================================================================
var npState = null, npCompany = "HMMI";   // npState: MSequence/LevelFormats (NumberLevelService.LevelFormats)

// The format library (P9, 2026-11-26): a format is a template of tokens, e.g. {COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}.
// npFormats comes from MSequence/Formats with the tokens and what they stand for.
var npFormats = [], npTokens = [];
function npFormat(code) { return npFormats.filter(function (f) { return f.Code === code; })[0] || null; }
function npFormatName(code) { var f = npFormat(code); return f ? f.Name : (code || "-"); }
function npTokenMeaning(token) { var t = npTokens.filter(function (x) { return x.token === token; })[0]; return t ? t.meaning : token; }

var NP_LEVEL_DOC = ["PDM", "PRO", "SOP", "FR"];   // the usual category of each level, for the examples
// the colour of a part
var NP_KIND = { COMPANY: "co", CATEGORY: "cat", YEAR: "yr", YY: "yr", MONTH: "yr", PROCESS: "proc",
                DIVISION: "div", DEPARTMENT: "dept", SECTION: "sec", SEQ: "seq" };

// the parts of an example number: [text, kind, token] or a literal string
function npParts(template, level, sampleCode) {
    var now = new Date(), year = String(now.getFullYear());
    var values = {
        COMPANY: npCompany, CATEGORY: sampleCode || NP_LEVEL_DOC[(level || 3) - 1] || "SOP",
        YEAR: year, YY: year.slice(-2), MONTH: ("0" + (now.getMonth() + 1)).slice(-2),
        PROCESS: "PD", DIVISION: "QCD", DEPARTMENT: "PQA", SECTION: "01"
    };
    var parts = [], re = /\{([A-Z]+)(?::(\d+))?\}/g, last = 0, m, t = template || "";
    while ((m = re.exec(t))) {
        if (m.index > last) parts.push(t.substring(last, m.index));
        var tok = m[1];
        if (tok === "SEQ") {
            var w = m[2] ? parseInt(m[2], 10) : 3;
            parts.push([("0000000" + "1").slice(-Math.max(1, Math.min(w, 7))), "seq", tok]);
        } else {
            parts.push([values.hasOwnProperty(tok) ? values[tok] : m[0], NP_KIND[tok] || "bad", tok]);
        }
        last = re.lastIndex;
    }
    if (last < t.length) parts.push(t.substring(last));
    return parts;
}
// an example number with each part coloured; hovering a part names it
function npExampleHtml(template, level, sampleCode) {
    var html = npParts(template, level, sampleCode).map(function (p) {
        return typeof p === "string" ? '<span class="np-sep">' + dnEsc(p) + '</span>'
            : '<span class="np-part np-part-' + p[1] + '" title="' + dnEsc(p[1] === "bad" ? "Unknown token" : npTokenMeaning(p[2])) + '">' + dnEsc(p[0]) + '</span>';
    }).join("");
    return '<span class="np-example">' + html + '</span>';
}
// the same example as plain text, for the grids
function npExampleText(template, level, sampleCode) {
    return npParts(template, level, sampleCode).map(function (p) { return typeof p === "string" ? p : p[0]; }).join("");
}
// a category of the level for its example: the usual one, else the first
function npSample(i) {
    var cats = ((npState && npState.LevelCategories[i]) || "").split(",").map($.trim);
    return cats.indexOf(NP_LEVEL_DOC[i]) >= 0 ? NP_LEVEL_DOC[i] : (cats[0] || null);
}
// "L3: QCD/SOP-PQA-01/001 → HMMI/SOP/2027/001" for each level that changes (2026-12-16: examples, not names)
function npDescribeChange(oldList, newList) {
    var lines = [];
    (newList || []).forEach(function (code, i) {
        var before = (oldList || [])[i];
        if (before === code) return;
        lines.push("Level " + (i + 1) + ": " + npExampleOfCode(before, i + 1) + " → " + npExampleOfCode(code, i + 1));
    });
    return lines;
}

function npLoad() {
    $.when($.getJSON(dnCfg.urls.levelFormats), $.getJSON(dnCfg.urls.formats)).done(function (a, b) {
        var r = a[0], f = b[0];
        npFormats = (f && f.status === true && f.data) || [];
        npTokens = (f && f.tokens) || [];
        npState = (r && r.status === true && r.data) || null;
        npCompany = (r && r.company) || "HMMI";
        npRender();
        fmRender();
        ncLoad();
    }).fail(function () {
        showErrorMesgGrowl("The number formats could not be loaded.");
    });
}


// the banner over the Number grid: last format change and a change waiting for its date
// (the format of a level is shown on every row of that level in the grid, see ncLoad)
function npRender() {
    var s = npState;
    $("#npLastChange").text(s && s.ChangedDt ? "Last change " + dnDate(s.ChangedDt) + " by " + s.ChangedBy : "");
    // a change waiting for its effective date (P7)
    var waiting = !!(s && s.ScheduledLogId);
    $("#npSched").toggle(waiting).find("span").html(!waiting ? ""
        : "Change scheduled from <b>" + dnEsc(dnDate(s.ScheduledDate)) + "</b> - "
          + npDescribeChange(s.Formats, s.ScheduledFormats).map(dnEsc).join("; ")
          + " (" + dnEsc(s.ScheduledBy) + ": " + dnEsc(s.ScheduledReason) + ")");
}

// the same No / Action (kebab) columns as the other master grids (e.g. division-master.js)
function dnNoColumn() {
    return {
        caption: "No", width: 50, alignment: "center", allowHiding: false, allowFiltering: false, allowSorting: false,
        fixed: true, fixedPosition: "left",
        cellTemplate: function (c, o) {
            var g = o.component, size = g.option("paging.enabled") === false ? 0 : g.pageSize();
            c.text(g.pageIndex() * size + o.row.rowIndex + 1);
        }
    };
}
function dnActionColumn(openMenu) {
    return {
        caption: "Action", alignment: "center", width: 70, allowHiding: false, allowFiltering: false, allowSorting: false,
        fixed: true, fixedPosition: "right",
        cellTemplate: function (c, o) {
            $("<button>").attr({ type: "button", title: "More actions" }).addClass("dp-act-kebab")
                .html('<i class="fa fa-ellipsis-v"></i>')
                .on("click", function (e) { e.stopPropagation(); openMenu($(this), o.data); })
                .appendTo(c);
        }
    };
}
function dnShowMenu($menu, $btn) {
    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() }).show();
}

// ---- Change the format of a level: one full form (2026-12-16) ----
//  current vs new preview, "Start from" a library format, the parts builder, when it starts and why.
//  The format belongs to the whole level (every row of the level in the Number grid shows it).
var npOpenLevel = 1;

// what the parts are called for people (the codes {COMPANY} ... stay inside): the words of the QMS numbering
// guideline QAD/ACU-QPA-03/004 (2026-12-17); NP_PART_EN = the English name shown next to them
var NP_PART_NAMES = { COMPANY: "Kode Perusahaan", CATEGORY: "Kode Dokumen", YEAR: "Tahun", YY: "Tahun (2 digit)", MONTH: "Bulan",
                      PROCESS: "Kelompok Proses", DIVISION: "Kode Divisi", DEPARTMENT: "Kode Departemen", SECTION: "Kode Section/Area",
                      SEQ: "Nomor Urut Dokumen" };
var NP_PART_EN = { COMPANY: "Company Code", CATEGORY: "Document Code", YEAR: "Year", YY: "Year, 2 digits", MONTH: "Month",
                   PROCESS: "Process Group", DIVISION: "Division Code", DEPARTMENT: "Department Code", SECTION: "Section/Area Code",
                   SEQ: "Running Number" };
var NP_SEPARATORS = [["/", "/"], ["-", "-"], [".", "."], ["_", "_"], ["", "none"]];

function npLevels() { return $(".np-level-cb:checked").map(function () { return parseInt(this.value, 10); }).get(); }
function npNorm(t) { return String(t || "").replace(/\{SEQ\}/g, "{SEQ:3}"); }
function npExampleOfCode(code, level) { var f = npFormat(code); return f ? npExampleText(f.Template, level, npSample(level - 1)) : (code || "-"); }

// "Company · Document type · Year · Running number"
function npWords(template) {
    var b = npParse(template);
    return b ? b.parts.map(function (p) { return NP_PART_NAMES[p.token] || p.token; }).join(" · ") : "Custom text";
}

// ---- template <-> parts and separators ----
function npParse(template) {
    var re = /\{([A-Z]+)(?::(\d+))?\}/g, parts = [], seps = [], last = 0, m, t = template || "";
    if (!$.trim(t)) return { parts: [], seps: [] };   // every part removed (2026-12-17): an empty builder, checked on save
    while ((m = re.exec(t))) {
        var lit = t.substring(last, m.index);
        if (!parts.length) { if (lit) return null; }
        else { if (lit.length > 1 || (lit && "/-._".indexOf(lit) < 0)) return null; seps.push(lit); }
        parts.push({ token: m[1], width: m[1] === "SEQ" ? (m[2] ? parseInt(m[2], 10) : 3) : 0 });
        last = re.lastIndex;
    }
    if (last < t.length || !parts.length) return null;
    return { parts: parts, seps: seps };
}
function npCompose(b) {
    return b.parts.map(function (p, i) {
        return "{" + p.token + (p.token === "SEQ" ? ":" + p.width : "") + "}" + (i < b.seps.length ? b.seps[i] : "");
    }).join("");
}

// ---- Assign / Change Format: the format is picked from the Library (2026-12-17) ----
// formats are made and edited in the Library tab only; here the level just chooses one of them
var npChosen = null;
// P12 (2026-12-17): the same dialog gives one category its own format (npCategory = "SPR"), null = the whole level
var npCategory = null;

function npCategoryFormat(cat) { return (npState && npState.CategoryFormats && npState.CategoryFormats[cat]) || null; }
// the format the dialog changes: the category's own one, or the level's
function npCurrentCode() { return npCategory ? npCategoryFormat(npCategory) : npState.Formats[npOpenLevel - 1]; }
// the format a category is numbered with now: its own, else its level's
function npEffectiveCode(level, cat) { return npCategoryFormat(cat) || npState.Formats[level - 1]; }

// the active formats for the level, the current one first (it stays offered even when made inactive);
// for a category the level's own format is left out (Unassign gives that one back)
function npPickList(level) {
    var cur = npCurrentCode(), levelFmt = npState.Formats[level - 1];
    var list = npFormats.filter(function (f) {
        if (npCategory && f.Code === levelFmt) return false;
        return f.Code === cur || (f.Active && f.Levels.indexOf(level) >= 0);
    });
    return list.sort(function (a, b) { return (b.Code === cur) - (a.Code === cur); });
}

function npRenderPick() {
    var level = npOpenLevel, cur = npCurrentCode(), $p = $("#npPick").empty(), list = npPickList(level);
    if (!list.length) {
        $p.html('<div class="np-empty">The Library has no ' + (npCategory ? "other " : "") + 'active format for Level ' + level + '. Make one in the Library first.</div>');
        return;
    }
    list.forEach(function (f) {
        var $b = $('<button type="button" class="np-pick-item">').attr("data-code", f.Code).toggleClass("selected", f.Code === npChosen);
        var $t = $('<div class="np-pick-text">');
        $t.append($('<div class="np-pick-name">').text(f.Name)
            .append(f.Code === cur ? ' <span class="np-status np-status-applied">Current</span>' : ""));
        $t.append($('<div class="np-pick-parts">').text(npWords(f.Template)));
        if (f.Description) $t.append($('<div class="np-pick-desc">').text(f.Description));
        $b.append('<span class="np-pick-radio"></span>', $t,
            $('<span class="np-num np-pick-example">').text(npExampleText(f.Template, level, npCategory || npSample(level - 1))));
        $p.append($b);
    });
}

function npPickChanged(code) {
    var f = npFormat(code);
    npChosen = f ? f.Code : null;
    $("#npTemplate").val(f ? f.Template : "");
    $("#npPick .np-pick-item").each(function () { $(this).toggleClass("selected", $(this).attr("data-code") === npChosen); });
    // "Also apply to": only the levels the chosen format is for
    $(".np-level-cb").each(function () {
        var l = parseInt(this.value, 10), ok = !!f && f.Levels.indexOf(l) >= 0;
        if (!ok) $(this).prop("checked", false);
        $(this).prop("disabled", !ok || l === npOpenLevel)
            .closest("label").toggleClass("np-disabled", !ok).attr("title", ok ? null : "The chosen format is not for Level " + l);
    });
    npRenderSummary();
}

// ---- shared by both builders (2026-12-17): every part always on show (click = add), chips dragged into order ----
// the parts as buttons under the format; a part already in the number is shown ticked and cannot be added twice
function dnRenderPalette($pal, b, locked) {
    $pal.empty();
    if (!b) return;
    var used = {};
    b.parts.forEach(function (p) { used[p.token] = true; });
    npTokens.forEach(function (t) {
        var inIt = !!used[t.token];
        $('<button type="button" class="np-pal-item">').attr("data-token", t.token).toggleClass("used", inIt)
            .prop("disabled", inIt || locked)
            .attr("title", (inIt ? "Already in the number. " : "") + t.meaning + " - e.g. " + t.sample)
            .append($('<i class="fa">').addClass(inIt ? "fa-check" : "fa-plus"))
            .append(document.createTextNode(" " + (NP_PART_NAMES[t.token] || t.token)))
            .append(NP_PART_EN[t.token] ? $('<span class="np-pal-en">').text("(" + NP_PART_EN[t.token] + ")") : null)
            .appendTo($pal);
    });
}

function dnAddPart(b, token) {
    var n = b.parts.length;
    var k = n && b.parts[n - 1].token === "SEQ" && token !== "SEQ" ? n - 1 : n;    // before the running number
    b.parts.splice(k, 0, { token: token, width: token === "SEQ" ? 3 : 0 });
    if (n > 0) b.seps.splice(k === n ? n - 1 : k, 0, "/");
}

// drag a part to a new place (2026-12-17, pointer based so it shows well):
//  the part floats under the pointer, its place stays as a dashed gap, the other parts make room at once
//  (flex "order": chip k at 2k, separator j at 2j+1, so the separators stay where they are). Esc cancels.
function dnBindChipDrag(chipsSel, getBuilder, isLocked, changed) {
    var d = null;
    function chips() { return $(chipsSel).children(".np-chip"); }
    function layout(order) {   // order[k] = the part shown at place k
        chips().each(function () { $(this).css("order", 2 * order.indexOf(parseInt($(this).attr("data-i"), 10))); });
        $(chipsSel).children(".np-sep-sel").each(function () { $(this).css("order", 2 * parseInt($(this).attr("data-i"), 10) + 1); });
    }
    function finish(apply) {
        if (!d) return;
        var s = d; d = null;
        $(document).off(".dnchip");
        if (!s.started) return;
        s.$ghost.remove();
        $(chipsSel).removeClass("np-chips-dragging");
        chips().removeClass("np-placeholder").css("order", "");
        $(chipsSel).children(".np-sep-sel").css("order", "");
        $("body").removeClass("np-grabbing");
        var b = getBuilder();
        if (apply && b && s.order.join() !== s.start.join()) {
            b.parts = s.order.map(function (i) { return b.parts[i]; });
            changed();
        }
    }
    $(chipsSel).on("pointerdown", ".np-chip.np-movable", function (e) {
        if (e.button !== 0 || $(e.target).closest("select, button").length || isLocked() || !getBuilder()) return;
        e.preventDefault();
        var $chip = $(this), n = chips().length, start = [];
        for (var k = 0; k < n; k++) start.push(k);
        d = { $chip: $chip, from: parseInt($chip.attr("data-i"), 10), x: e.clientX, y: e.clientY, started: false, start: start, order: start.slice() };
        $(document).on("pointermove.dnchip", function (ev) {
            if (!d) return;
            if (!d.started) {
                if (Math.abs(ev.clientX - d.x) + Math.abs(ev.clientY - d.y) < 5) return;
                var r = d.$chip[0].getBoundingClientRect();
                d.dx = d.x - r.left; d.dy = d.y - r.top;
                d.$ghost = d.$chip.clone().addClass("np-chip-ghost").css({ width: r.width, height: r.height }).appendTo("body");
                d.$chip.addClass("np-placeholder");
                $(chipsSel).addClass("np-chips-dragging");
                $("body").addClass("np-grabbing");
                d.started = true;
            }
            d.$ghost.css({ left: ev.clientX - d.dx, top: ev.clientY - d.dy });
            // the new place = how many of the other parts are before the pointer (row by row, then left to right)
            var place = 0;
            chips().not(d.$chip).each(function () {
                var r = this.getBoundingClientRect();
                if (ev.clientY > r.bottom || (ev.clientY >= r.top && ev.clientX > r.left + r.width / 2)) place++;
            });
            var order = d.start.filter(function (i) { return i !== d.from; });
            order.splice(place, 0, d.from);
            if (order.join() !== d.order.join()) { d.order = order; layout(order); }
        });
        $(document).on("pointerup.dnchip", function () { finish(true); });
        $(document).on("pointercancel.dnchip", function () { finish(false); });
        $(document).on("keydown.dnchip", function (ev) { if (ev.key === "Escape") finish(false); });
    });
}

// ---- step 3: when + summary ----
function npEffectiveValue() {
    return $("input[name=npWhen]:checked").val() === "today" ? moment().format("YYYY-MM-DD") : $("#npEffective").val();
}

function npRenderSummary() {
    if (npCategory) { npRenderCategorySummary(); return; }
    var levels = npLevels(), first = levels[0] || npOpenLevel, template = $.trim($("#npTemplate").val());
    var effective = npEffectiveValue(), later = npIsLater(effective);
    var docs = levels.reduce(function (s, l) { return s + (npState.LevelDocuments[l - 1] || 0); }, 0);
    var oldTpl = npState.Templates[first - 1];
    $("#npCmpOld").html(oldTpl ? '<span class="np-num">' + dnEsc(npExampleText(oldTpl, first, npSample(first - 1))) + '</span>'
                               : '<span class="np-kind">Not assigned</span>');
    if (!template) {
        $("#npCmpNew").html('<span class="np-kind">Choose a format below</span>');
        $("#npSummary").empty();
        return;
    }
    $("#npCmpNew").html(npExampleHtml(template, first, npSample(first - 1)));

    var lv = levels.map(function (l) { return "Level " + l; }).join(", ");
    var when = later ? "from <b>" + dnEsc(moment(effective).format("DD MMM YYYY")) + "</b>" : "<b>from today</b>";
    var items = ["New documents of " + dnEsc(lv) + " " + when + " are numbered like <span class='np-num'>"
        + dnEsc(npExampleText(template, first, npSample(first - 1))) + "</span>."];
    if (later) items.push("Until then the current format stays.");
    if (docs > 0) items.push("The <b>" + docs + "</b> document(s) already issued keep their numbers.");
    items.push("The running number starts at 001 for each new prefix. To continue from another number, use <b>Counters &rarr; Set Number</b> after the first document.");
    $("#npSummary").html(items.map(function (x) { return "<li>" + x + "</li>"; }).join(""));
    $("#btn_npSave").html(later ? '<i class="fa fa-clock-o"></i> Schedule' : '<i class="fa fa-save"></i> Save');
}

// a category's own format: at once, for that category only
function npRenderCategorySummary() {
    var level = npOpenLevel, cat = npCategory, template = $.trim($("#npTemplate").val());
    var oldCode = npEffectiveCode(level, cat), oldF = npFormat(oldCode);
    $("#npCmpOld").html(oldF ? '<span class="np-num">' + dnEsc(npExampleText(oldF.Template, level, cat)) + '</span>'
        + '<div class="np-kind">' + (npCategoryFormat(cat) ? "Own format" : "Level " + level + " format") + '</div>'
        : '<span class="np-kind">Not assigned</span>');
    if (!template) { $("#npCmpNew").html('<span class="np-kind">Choose a format below</span>'); $("#npSummary").empty(); return; }
    $("#npCmpNew").html(npExampleHtml(template, level, cat));
    var docs = (npState.CategoryDocuments && npState.CategoryDocuments[cat]) || 0;
    var items = ["New <b>" + dnEsc(cat) + "</b> documents <b>from today</b> are numbered like <span class='np-num'>"
        + dnEsc(npExampleText(template, level, cat)) + "</span>."];
    items.push("The other categories of Level " + level + " keep the level's format.");
    if (docs > 0) items.push("The <b>" + docs + "</b> " + dnEsc(cat) + " document(s) already issued keep their numbers.");
    items.push("To number " + dnEsc(cat) + " like the rest of the level again, use <b>Unassign Format</b> on its row.");
    $("#npSummary").html(items.map(function (x) { return "<li>" + x + "</li>"; }).join(""));
    $("#btn_npSave").html('<i class="fa fa-save"></i> Save');
}

function npIsLater(dateText) { return !!dateText && dateText > moment().format("YYYY-MM-DD"); }

// ---- open / save ----
// category (P12): give that category its own format instead of changing the whole level
function npOpen(level, category) {
    if (!npState) return;
    npOpenLevel = level;
    npCategory = category || null;
    $(".np-level-only").toggle(!npCategory);
    var cur = npCurrentCode();
    if (npCategory) {
        $("#npFormTitle").text("Category Format - " + npCategory + " (Level " + level + ")");
        $("#npFormSub").text("Number " + npCategory + " differently from the rest of Level " + level);
    } else {
        $("#npFormTitle").text((cur ? "Change Format - Level " : "Assign Format - Level ") + level);
        $("#npFormSub").text("Choose a format from the Library, then when it starts");
    }
    $(".np-level-cb").each(function () { $(this).prop("checked", parseInt(this.value, 10) === level); });
    // a level without a format (Unassign Format) starts on the first format offered for it
    npChosen = cur || ((npPickList(level)[0] || {}).Code) || null;
    $("#npReason").val("");
    $("input[name=npWhen][value=today]").prop("checked", true);
    $("#npEffective").val(moment().add(1, "days").format("YYYY-MM-DD")).prop("disabled", true)
        .attr("min", moment().add(1, "days").format("YYYY-MM-DD")).attr("max", moment().add(2, "years").format("YYYY-MM-DD"));
    npRenderPick();
    npPickChanged(npChosen);
    $("#modalNpForm").modal("show");
}

function npSave() {
    if (npCategory) { npSaveCategory(); return; }
    var levels = npLevels();
    if (!npChosen) { showErrorMesgGrowl("Choose a format from the Library."); return; }
    var formats = npState.Formats.map(function (c) { return c || ""; });
    levels.forEach(function (l) { formats[l - 1] = npChosen; });
    if (formats.join() === npState.Formats.map(function (c) { return c || ""; }).join()) {
        showErrorMesgGrowl("This is already the format of the level: choose another one."); return;
    }
    var reason = $.trim($("#npReason").val());
    var effective = npEffectiveValue();
    if (!levels.length) { showErrorMesgGrowl("Choose at least one level."); return; }
    if (!effective || ($("input[name=npWhen]:checked").val() === "date" && !npIsLater(effective))) {
        showErrorMesgGrowl("Choose a start date after today, or start today."); $("#npEffective").focus(); return;
    }
    if (reason.length < 5) { showErrorMesgGrowl("Give the reason for the change."); $("#npReason").focus(); return; }
    var later = npIsLater(effective);
    var $btn = $("#btn_npSave").prop("disabled", true);
    $.ajax({ type: "POST", url: dnCfg.urls.saveLevelFormats, dataType: "json", traditional: true,
             data: { formats: formats, reason: reason, effectiveDate: effective } })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalNpForm").modal("hide"); npLoad(); }
            else showErrorMesgGrowl((r && r.message) || "Could not save.");
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { $btn.prop("disabled", false); });
}

function npCancelScheduled() {
    var row = npState;
    if (!row || !row.ScheduledLogId) return;
    showWarningConfirm("Cancel the change scheduled for <b>" + dnEsc(dnDate(row.ScheduledDate))
        + "</b>? The current format stays.", function () {
            $.ajax({ type: "POST", url: dnCfg.urls.cancelLevelFormats, dataType: "json", data: { logId: row.ScheduledLogId } })
                .done(function (r) {
                    if (r && r.status === true) { showSuccessMesgGrowl(r.message); npLoad(); }
                    else showErrorMesgGrowl((r && r.message) || "Could not cancel.");
                })
                .fail(function () { showErrorMesgGrowl("Could not cancel."); });
        }, "Cancel Change");
}

function npOpenLog(title) {
    $("#npLogTitle").text(title);
    $("#npLogBody").html('<div class="np-empty"><i class="fa fa-spinner fa-spin"></i> Loading…</div>');
    $("#modalNpLog").modal("show");
}

function npShowLog() {
    npOpenLog("Format History");
    $.getJSON(dnCfg.urls.levelFormatLog).done(function (r) {
        var list = (r && r.status === true && r.data) || [];
        if (!list.length) { $("#npLogBody").html('<div class="np-empty">No change since the format was set up.</div>'); return; }
        var html = '<table class="np-table"><thead><tr><th>Saved</th><th>Effective</th><th>By</th><th>From → To</th><th>Reason</th></tr></thead><tbody>';
        list.forEach(function (g) {
            var st = String(g.STATUS || "APPLIED").toLowerCase();
            html += "<tr><td>" + dnEsc(dnDate(g.CHANGED_DT, "DD MMM YYYY HH:mm")) + "</td>"
                + "<td>" + dnEsc(dnDate(g.EFFECTIVE_DATE)) + "<div><span class='np-status np-status-" + dnEsc(st) + "'>"
                + dnEsc(st.charAt(0).toUpperCase() + st.slice(1)) + "</span></div>"
                + (g.CANCELLED_DT ? "<div class='np-kind'>by " + dnEsc(g.CANCELLED_BY_NAME) + ", " + dnEsc(dnDate(g.CANCELLED_DT)) + "</div>" : "") + "</td>"
                + "<td>" + dnEsc(g.CHANGED_BY_NAME) + "</td>"
                + "<td>" + npDescribeChange((g.OLD_FORMATS || "").split(","), (g.NEW_FORMATS || "").split(",")).map(function (x) { return "<div>" + dnEsc(x) + "</div>"; }).join("")
                + "<div class='np-kind'>" + dnEsc(g.DOCUMENTS) + " document(s) kept their numbers</div></td>"
                + "<td>" + dnEsc(g.REASON) + "</td></tr>";
        });
        $("#npLogBody").html(html + "</tbody></table>");
    });
}

// ======================================================================
// Format Library (P9, 2026-11-26): the templates a level can be numbered with
// ======================================================================
var fmGridReady = false, fmEditing = null, fmValidateTimer = null, fmValidateSeq = 0;

function fmRender() {
    if (!$("#fmGrid").length) return;
    if (!fmGridReady) fmInitGrid();
    $("#fmGrid").dxDataGrid("instance").option("dataSource", npFormats);
}

function fmInitGrid() {
    fmGridReady = true;
    $("#fmGrid").dxDataGrid(dmsGridOptions({
        dataSource: [],
        keyExpr: "Code",
        columns: [
            dnNoColumn(),
            { dataField: "Code", caption: "Code", fixed: true, fixedPosition: "left" },
            {
                // the description under the name (2026-12-17), so the note is seen without opening the format
                dataField: "Name", caption: "Format Name", minWidth: 200,
                calculateFilterExpression: function (text) { return [["Name", "contains", text], "or", ["Description", "contains", text]]; },
                cellTemplate: function (c, o) {
                    $('<div class="fm-name">').text(o.value || "").appendTo(c);
                    if (o.data.Description) $('<div class="fm-desc">').text(o.data.Description).attr("title", o.data.Description).appendTo(c);
                }
            },
            { dataField: "Description", caption: "Description", visible: false },
            { dataField: "Template", caption: "Format" },
            { caption: "Example", calculateCellValue: function (f) { return npExampleText(f.Template, f.Levels[0] || 3); } },
            { dataField: "Levels", caption: "Levels", alignment: "center", calculateCellValue: function (f) { return (f.Levels || []).map(function (l) { return "L" + l; }).join(", "); } },
            {
                caption: "Used By",
                calculateCellValue: function (f) {
                    var list = f.UsedBy.concat(f.ScheduledFor.map(function (u) { return u + " (scheduled)"; })).concat(f.UsedByCategories || []);
                    return list.length ? list.join(", ") : "Not used";
                }
            },
            { caption: "Type", alignment: "center", calculateCellValue: function (f) { return f.BuiltIn ? "Built-in" : "Custom"; } },
            { dataField: "Active", caption: "Status", alignment: "center", calculateCellValue: function (f) { return f.Active ? "Active" : "Inactive"; } },
            dnActionColumn(fmRowMenu)
        ]
    }));
}

function fmRowMenu($btn, f) {
    var $menu = buildRowActionMenu();
    $menu.empty();
    if (dnCfg.canPattern) {
        $menu.append(menuItem("dp-menu-edit", "fa-pencil", f.Locked ? "Edit name" : "Edit", function () { fmOpen(f, false); }));
        $menu.append(menuItem("dp-menu-edit", "fa-files-o", "Duplicate", function () { fmOpen(f, true); }));
        var inUse = f.UsedBy.length > 0 || f.ScheduledFor.length > 0 || (f.UsedByCategories || []).length > 0;
        if (!f.Active || !inUse) {
            $menu.append('<li class="divider"></li>');
            $menu.append(menuItem("dp-menu-edit", "fa-power-off", f.Active ? "Deactivate" : "Activate", function () { fmToggle(f); }));
        }
        if (!f.Locked && !inUse) $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete", function () { fmDelete(f); }));
        // why there is no Delete (2026-12-17), so nobody has to guess
        var why = inUse ? "In use by " + f.UsedBy.concat(f.ScheduledFor).concat(f.UsedByCategories || []).join(", ")
                          + ": Unassign it there (Number tab) first, then it can be deleted."
                : f.Locked ? "Numbers have been given with it: it can only be deactivated." : "";
        if (why) $menu.append('<li class="divider"></li>', $('<li class="nc-menu-note">').append($('<i class="fa fa-info-circle">'), $("<span>").text(why)));
    } else {
        $menu.append(menuItem("dp-menu-edit", "fa-eye", "View", function () { fmOpen(f, false); }));
    }
    dnShowMenu($menu, $btn);
}

// f = the format to edit (or copy when duplicate); null = new
function fmOpen(f, duplicate) {
    var isNew = !f || duplicate;
    fmEditing = isNew ? null : f;
    fmClearErrors();
    var locked = !isNew && f.Locked;
    $("#fmTitle").text(isNew ? (duplicate ? "Duplicate Format" : "New Format") : (dnCfg.canPattern ? "Edit Format - " : "Format - ") + f.Code);
    $("#fmCode").val(isNew ? (duplicate ? (f.Code + "_2").substring(0, 20) : "") : f.Code).prop("disabled", !isNew);
    $("#fmName").val(f ? (duplicate ? f.Name + " (copy)" : f.Name) : "");
    $("#fmTemplate").val(f ? f.Template : "{COMPANY}/{CATEGORY}/{SEQ:3}").prop("disabled", locked);
    $(".fm-level").each(function () { $(this).prop("checked", f ? f.Levels.indexOf(parseInt(this.value, 10)) >= 0 : true).prop("disabled", locked); });
    // the document types of each level under its name on the card
    // the document types of each level: a count on the card, the list in a tooltip on hover
    $(".fm-level-tip").each(function () {
        var level = parseInt($(this).attr("data-level"), 10);
        var cats = ((npState && npState.LevelCategories[level - 1]) || "").split(",").map($.trim).filter(Boolean);
        var $tip = $(this).empty().append($('<span class="fm-tip-title">').text("Document types of Level " + level));
        if (cats.length) $tip.append($('<span class="fm-tip-list">').append(cats.map(function (c) { return $('<span class="fm-tip-code">').text(c); })));
        else $tip.append($('<span class="fm-tip-empty">').text("No active document type"));
        $(".fm-level-count[data-level=" + level + "]").text(cats.length + " type" + (cats.length === 1 ? "" : "s"));
    });
    fmLockedForm = locked;
    fmBuilder = npParse($("#fmTemplate").val());
    fmRenderBuilder();
    $("#fmLocked").toggle(locked).find("span").text(locked
        ? "Numbers have been given with this format (" + (f.UsedBy.concat(f.ScheduledFor).concat(f.UsedByCategories || []).join(", ") || "earlier changes") + ")"
          + ": its template and levels stay, so they can be traced. Duplicate it to make a variant." : "");
    $("#btn_fmSave").toggle(dnCfg.canPattern);
    fmRefreshPreview();
    $("#modalFmForm").modal("show");
}

function fmLevels() { return $(".fm-level:checked").map(function () { return parseInt(this.value, 10); }).get(); }

// the example at once, the server's check (length with the longest codes, ...) after a pause
function fmRefreshPreview() {
    var tpl = $.trim($("#fmTemplate").val()), levels = fmLevels();
    $("#fmExample").html(tpl ? npExampleHtml(tpl, levels[0] || 3) : "");
    $("#fmCheck").removeClass("ok bad").html('<i class="fa fa-spinner fa-spin"></i> Checking…');
    clearTimeout(fmValidateTimer);
    var seq = ++fmValidateSeq;
    fmValidateTimer = setTimeout(function () {
        $.ajax({ type: "POST", url: dnCfg.urls.validateFormat, dataType: "json", traditional: true, data: { template: tpl, levels: levels } })
            .done(function (r) {
                if (seq !== fmValidateSeq) return;
                var err = r && r.error;
                $("#fmCheck").toggleClass("bad", !!err).toggleClass("ok", !err)
                    .html(err ? '<i class="fa fa-exclamation-circle"></i> ' + dnEsc(err) : '<i class="fa fa-check-circle"></i> Valid template');
            });
    }, 350);
}

// ---- the parts builder of the New / Edit Format form (same look as step 2 of Change Format, 2026-12-16) ----
var fmBuilder = null, fmLockedForm = false;

function fmRenderBuilder() {
    var $c = $("#fmChips").empty(), b = fmBuilder, locked = fmLockedForm;
    dnRenderPalette($("#fmPalette"), b, locked || !dnCfg.canPattern);
    if (!b) {
        $c.html('<div class="np-empty">This format contains custom text. Use "Edit as text" below.</div>');
        return;
    }
    if (!b.parts.length) { $c.html('<div class="np-empty">Empty. Click the parts below to build the number.</div>'); return; }
    var canDrag = !locked && dnCfg.canPattern && b.parts.length > 1;
    b.parts.forEach(function (p, i) {
        var $chip = $('<span class="np-chip">').attr("data-i", i).toggleClass("np-movable", canDrag);
        if (canDrag) $chip.append('<span class="np-grip" title="Drag to move"><i class="fa fa-ellipsis-v"></i><i class="fa fa-ellipsis-v"></i></span>');
        $chip.append($('<span class="np-chip-name">').text(NP_PART_NAMES[p.token] || p.token).attr("title", (NP_PART_EN[p.token] ? NP_PART_EN[p.token] + ": " : "") + npTokenMeaning(p.token)));
        if (p.token === "SEQ") {
            var $w = $('<select class="np-width-sel fm-width-sel" title="Digits of the running number">').prop("disabled", locked);
            for (var w = 1; w <= 6; w++) $w.append($("<option>").val(w).text(w + " digit"));
            $chip.append($w.val(p.width));
        }
        // every part can be removed (2026-12-17); the check says what is missing (Kode Dokumen / Nomor Urut Dokumen)
        $chip.append($('<button type="button" class="np-chip-btn fm-rm" title="Remove">').html('<i class="fa fa-times"></i>').prop("disabled", locked));
        $c.append($chip);
        if (i < b.parts.length - 1) {
            var $s = $('<select class="np-sep-sel fm-sep-sel" title="What is written between the two parts">').attr("data-i", i).prop("disabled", locked);
            NP_SEPARATORS.forEach(function (x) { $s.append($("<option>").val(x[0]).text(x[1])); });
            $c.append($s.val(b.seps[i]));
        }
    });
}

function fmBuilderChanged() {
    if (fmBuilder) $("#fmTemplate").val(npCompose(fmBuilder));
    fmClearErrors("format");
    fmRenderBuilder();
    fmRefreshPreview();
}

// ---- the field that is wrong is marked red with its message under it (2026-12-17) ----
var FM_FIELDS = { code: "#fmCode", name: "#fmName", format: "#fmChips", levels: ".fm-levels" };

function fmClearErrors(field) {
    var keys = field ? [field] : Object.keys(FM_FIELDS);
    keys.forEach(function (k) {
        var $f = $("#modalFmForm").find(FM_FIELDS[k]);
        $f.removeClass("fm-invalid");
        $f.next(".fm-error").remove();
    });
}

function fmFieldError(field, msg) {
    var $f = $("#modalFmForm").find(FM_FIELDS[field]);
    fmClearErrors(field);
    $f.addClass("fm-invalid").after($('<div class="fm-error">').append('<i class="fa fa-exclamation-circle"></i> ', $("<span>").text(msg)));
}

// which field a message of the server is about
function fmErrorField(msg) {
    var m = String(msg || "");
    if (/^Code\b|^Code:|already exists/i.test(m)) return "code";
    if (/^Name\b/i.test(m)) return "name";
    if (/level/i.test(m) && !/\{|Kode|Nomor|part|template|token|separator/i.test(m)) return "levels";
    return "format";
}

// what the form can tell before asking the server
function fmCheckForm(data) {
    var errors = {};
    if (!data.Code) errors.code = "Code is required.";
    else if (!/^[A-Z0-9_]{2,20}$/.test(data.Code)) errors.code = "Code: 2-20 capital letters, digits or _.";
    if (!data.Name) errors.name = "Name is required.";
    var b = npParse(data.Template);
    var tokens = b ? b.parts.map(function (p) { return p.token; }) : [];
    if (!data.Template) errors.format = "Add the parts of the number (at least Kode Dokumen and Nomor Urut Dokumen).";
    else if (b && tokens.indexOf("CATEGORY") < 0) errors.format = "Add Kode Dokumen (Document Code).";
    else if (b && tokens.indexOf("SEQ") < 0) errors.format = "Add Nomor Urut Dokumen (Running Number).";
    if (!data.Levels.length) errors.levels = "Tick at least one level.";
    return errors;
}

function fmSave() {
    var data = {
        IsNew: !fmEditing,
        Code: $.trim($("#fmCode").val()).toUpperCase(),
        Name: $.trim($("#fmName").val()),
        Template: $.trim($("#fmTemplate").val()),
        Description: fmEditing ? (fmEditing.Description || "") : "",   // no Description field any more (2026-12-17): an edit keeps it
        Levels: fmLevels(),
        // no Order field any more (2026-12-17): the Library sorts itself (in use first, then by name)
        SortNo: fmEditing ? fmEditing.SortNo : 100
    };
    fmClearErrors();
    var errors = data.IsNew || !fmLockedForm ? fmCheckForm(data) : fmCheckForm($.extend({}, data, { Template: "{CATEGORY}{SEQ}", Levels: [1] }));
    var keys = Object.keys(errors);
    if (keys.length) {
        keys.forEach(function (k) { fmFieldError(k, errors[k]); });
        $("#modalFmForm").find(FM_FIELDS[keys[0]]).first().each(function () { this.scrollIntoView({ block: "center", behavior: "smooth" }); if (this.focus) this.focus(); });
        showErrorMesgGrowl("Check the fields marked red.");
        return;
    }
    var $btn = $("#btn_fmSave").prop("disabled", true);
    $.ajax({ type: "POST", url: dnCfg.urls.saveFormat, dataType: "json", data: data })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalFmForm").modal("hide"); npLoad(); }
            else {
                var msg = (r && r.message) || "Could not save.";
                if (r && r.message) fmFieldError(fmErrorField(msg), msg);
                showErrorMesgGrowl(msg);
            }
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { $btn.prop("disabled", false); });
}

function fmPost(url, data) {
    $.ajax({ type: "POST", url: url, dataType: "json", data: data })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); npLoad(); }
            else showErrorMesgGrowl((r && r.message) || "Could not save.");
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); });
}

function fmToggle(f) {
    if (f.Active) showWarningConfirm("Deactivate <b>" + dnEsc(f.Code) + "</b>? It is no longer offered in Change Format; numbers already given stay.",
        function () { fmPost(dnCfg.urls.formatSetActive, { code: f.Code, active: false }); }, "Deactivate");
    else fmPost(dnCfg.urls.formatSetActive, { code: f.Code, active: true });
}

function fmDelete(f) {
    showDangerConfirm("Delete <b>" + dnEsc(f.Code) + "</b>? It was never used. This cannot be undone.",
        function () { fmPost(dnCfg.urls.deleteFormat, { code: f.Code }); }, "Delete");
}

// ======================================================================
// Counters
// ======================================================================
var ncRows = [], ncGridReady = false, ncEditing = null, ncReset = false;

// The Number grid (2026-12-16): one row per counter, plus a row for each document type without a counter yet.
// The format is the level's, taken from npState; a change waiting for its date is shown on the rows of its level.
function ncLoad() {
    $.getJSON(dnCfg.urls.counters).done(function (r) {
        var s = npState;
        ncRows = ((r && r.status === true && r.data) || []).map(function (c) {
            var i = c.Level ? c.Level - 1 : -1;
            // P12: a category with its own format shows that one, the rest their level's
            c.OwnFormat = s && i >= 0 && c.Category ? npCategoryFormat(c.Category) : null;
            c.Format = c.OwnFormat || (s && i >= 0 ? s.Formats[i] : "");
            c.FormatName = c.Format ? npFormatName(c.Format) : (c.Level ? "Not assigned" : "-");
            var f = c.OwnFormat ? npFormat(c.OwnFormat) : null;
            c.Template = f ? f.Template : (s && i >= 0 ? s.Templates[i] : "");
            c.Example = c.Template ? npExampleText(c.Template, c.Level, c.Category || npSample(i)) : "";
            c.Scheduled = !c.OwnFormat && s && i >= 0 && s.ScheduledLogId && s.ScheduledFormats && s.ScheduledFormats[i] && s.ScheduledFormats[i] !== s.Formats[i]
                ? "From " + dnDate(s.ScheduledDate) + ": " + npExampleOfCode(s.ScheduledFormats[i], c.Level) : "";
            return c;
        });
        if (!ncGridReady) ncInitGrid();
        $("#ncGrid").dxDataGrid("instance").clearSelection();
        $("#ncGrid").dxDataGrid("instance").option("dataSource", ncRows);
        ncUpdateButtons();
    }).fail(function () { showErrorMesgGrowl("The counters could not be loaded."); });
}

function ncStatus(r) {
    if (r.Level && !r.Format) return "No format";
    return r.HasCounter ? "In use" : "Not used yet";
}

// why a row has nothing to delete, said in the menu (2026-12-17) instead of leaving people looking for a Delete
function ncRowNote(row) {
    if (row.HasCounter) return "";
    var s = "No counter yet: it is made by the first document of " + (row.Category || "this type") + ".";
    s += " To remove this row, deactivate " + (row.Category || "the type") + " in Master Data > Document Category.";
    if (row.Level && !row.Format) s = "Level " + row.Level + " has no format: assign one before documents can be numbered. " + s;
    return s;
}

function ncTicked() { return ncGridReady ? $("#ncGrid").dxDataGrid("instance").getSelectedRowsData()[0] : null; }

// the toolbar acts on the ticked row; what a row allows decides which buttons are on
function ncCan(row) {
    var waiting = !!(npState && npState.ScheduledLogId);
    return {
        format: !!row && !!row.Level && !waiting,
        // release the level's format: only while the level has no documents
        // on a row with its own format (P12) Unassign releases that one; else the level's
        unassign: !!row && !!row.Level && (!!row.OwnFormat
            || (!waiting && !!npState.Formats[row.Level - 1] && npState.LevelDocuments[row.Level - 1] === 0)),
        // P12: give the row's category its own format
        own: !!row && !!row.Level && !!row.Category,
        setNumber: !!row && row.HasCounter,
        reset: !!row && row.HasCounter && row.LastNo > row.HighestUsed,
        del: !!row && row.HasCounter && row.Documents === 0,
        history: !!row && row.HasCounter
    };
}
function ncUpdateButtons() {
    var row = ncTicked(), can = ncCan(row), waiting = !!(npState && npState.ScheduledLogId);
    $("#btn_npChange").prop("disabled", !can.format)
        .attr("title", waiting ? "A change is already scheduled: cancel it first" : "Changes the format of the whole level");
    $("#btn_npUnassign").prop("disabled", !can.unassign)
        .attr("title", row && row.OwnFormat ? "Release the own format of " + row.Category
            : row && row.Level && !can.unassign && npState && npState.LevelDocuments[row.Level - 1] > 0
            ? "The level has documents: use Change Format" : row && row.Level ? "Release the format of Level " + row.Level : null);
    $("#btn_npOwn").prop("disabled", !can.own)
        .attr("title", row && row.Category ? "Number " + row.Category + " differently from the rest of Level " + row.Level : null);
    $("#ncSetNumber").prop("disabled", !can.setNumber);
    $("#ncReset").prop("disabled", !can.reset)
        .attr("title", row && row.HasCounter && !can.reset ? "The last number is already the lowest a document allows" : null);
    $("#ncDelete").prop("disabled", !can.del)
        .attr("title", row && row.HasCounter && !can.del ? "Documents carry this prefix: it cannot be deleted"
            : row && !row.HasCounter ? "No counter yet. To remove the row, deactivate the type in Document Category" : null);
    $("#ncHistory").prop("disabled", !can.history);
}

function dnDateCell(fmt) {
    return function (c, o) { c.text(o.value ? moment(o.value).format(fmt) : ""); };
}

// plain cells, header filters, More Filters / Reset / Refresh / Export - the same as the master grids
function ncInitGrid() {
    ncGridReady = true;
    $("#ncGrid").dxDataGrid(dmsGridOptions({
        dataSource: [],
        keyExpr: "RowKey",
        filterRow: { visible: false, applyFilter: "auto" },
        noDataText: "Data not found.",
        // tick a row, then the functions in the toolbar - one row at a time
        selection: { mode: "multiple", showCheckBoxesMode: "always", allowSelectAll: false },
        onSelectionChanged: function (e) {
            if (dmsKeepOneSelected(e)) return;
            ncUpdateButtons();
        },
        columns: [
            { type: "selection", width: 40, fixed: true, fixedPosition: "left" },
            dnNoColumn(),
            {
                dataField: "Level", caption: "Level", alignment: "center", width: 90,
                calculateCellValue: function (r) { return r.Level ? "Level " + r.Level : "Not used yet"; }
            },
            { dataField: "Category", caption: "Document Type", alignment: "center", width: 120 },
            {
                dataField: "FormatName", caption: "Format", width: 170,
                cellTemplate: function (c, o) {
                    if (o.data.Level && !o.data.Format) $('<span class="nc-no-format">').text("Not assigned").appendTo(c);
                    else c.text(o.value || "");
                    // P12: where the format comes from
                    if (o.data.Level && o.data.Format)
                        $('<div class="nc-fmt-src">').toggleClass("own", !!o.data.OwnFormat)
                            .text(o.data.OwnFormat ? "Own format of " + o.data.Category : "Level " + o.data.Level + " format").appendTo(c);
                }
            },
            {
                // what a row is, in one word (2026-12-17): a row without a counter is only a document type that has not numbered yet
                caption: "Status", alignment: "center", width: 120,
                calculateCellValue: ncStatus,
                cellTemplate: function (c, o) {
                    var css = { "No format": "np-status-scheduled", "In use": "np-status-applied" }[o.value] || "nc-status-idle";
                    $('<span class="np-status">').addClass(css).text(o.value).appendTo(c);
                }
            },
            { dataField: "Example", caption: "Number Example" },
            { dataField: "LastNo", caption: "Last Number", alignment: "center", dataType: "number", width: 110 },
            { dataField: "NextNumber", caption: "Next Number" },
            { dataField: "Documents", caption: "Documents", alignment: "center", dataType: "number", width: 100 },
            { dataField: "LastUsed", caption: "Last Used", alignment: "right", dataType: "date", cellTemplate: dnDateCell("DD-MM-YYYY"), width: 110 },
            { dataField: "Scheduled", caption: "Scheduled Change" },
            // the rest is in the column chooser (no sideways scroll)
            {
                dataField: "Code", caption: "Prefix", visible: false,
                // a key of a P9 format holds {#n} where the n digits go: shown as ####
                calculateCellValue: function (r) { return String(r.Code || "").replace(/\{#(\d)\}/, function (m, n) { return new Array(parseInt(n, 10) + 1).join("#"); }); }
            },
            { dataField: "HighestUsed", caption: "Highest Used", alignment: "center", dataType: "number", visible: false },
            { dataField: "ChangedBy", caption: "Changed By", visible: false },
            { dataField: "ChangedDt", caption: "Changed Date", alignment: "right", dataType: "date", cellTemplate: dnDateCell("DD-MM-YYYY HH:mm"), visible: false },
            { dataField: "Changes", caption: "Manual Changes", alignment: "center", dataType: "number", visible: false },
            dnActionColumn(ncRowMenu)
        ]
    }));
}

// Change Format / Set Number / Reset Counter / Delete Counter / History of a row (what each needs: ncCan)
function ncRowMenu($btn, row) {
    var $menu = buildRowActionMenu(), can = ncCan(row);
    $menu.empty();
    var levelHasFmt = !!(row.Level && npState.Formats[row.Level - 1]);
    if (row.OwnFormat) {
        // P12: a row with its own format is changed and released on its own (the level is not touched)
        if (dnCfg.canPattern) {
            $menu.append(menuItem("dp-menu-edit", "fa-sliders", "Change " + row.Category + " Format", function () { npOpen(row.Level, row.Category); }));
            $menu.append(menuItem("dp-menu-delete", "fa-chain-broken", "Unassign " + row.Category + " Format", function () { npUnassignOpen(row); }));
        }
    } else {
        if (dnCfg.canPattern && can.format) $menu.append(menuItem("dp-menu-edit", "fa-sliders", (levelHasFmt ? "Change" : "Assign") + " Level " + row.Level + " Format", function () { npOpen(row.Level); }));
        if (dnCfg.canPattern && can.unassign) $menu.append(menuItem("dp-menu-delete", "fa-chain-broken", "Unassign Level " + row.Level + " Format", function () { npUnassignOpen(row); }));
        if (dnCfg.canPattern && can.own) $menu.append(menuItem("dp-menu-edit", "fa-tag", "Own Format for " + row.Category, function () { npOpen(row.Level, row.Category); }));
    }
    if (can.own) $menu.append(menuItem("dp-menu-edit", "fa-history", row.Category + " Format History", function () { npCategoryLogOpen(row); }));
    if ((dnCfg.canEdit || dnCfg.canReset) && can.setNumber) $menu.append(menuItem("dp-menu-edit", "fa-pencil-square-o", "Set Number", function () { ncOpen(row, false); }));
    if (dnCfg.canReset && can.reset) $menu.append(menuItem("dp-menu-edit", "fa-undo", "Reset Counter", function () { ncOpen(row, true); }));
    if (dnCfg.canDelete && can.del) $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete Counter", function () { ncDeleteOpen(row); }));
    if (can.history) {
        if ($menu.children().length) $menu.append('<li class="divider"></li>');
        $menu.append(menuItem("dp-menu-edit", "fa-history", "Counter History", function () { ncShowLog(row); }));
    }
    var note = ncRowNote(row);
    if (note) {
        if ($menu.children().length) $menu.append('<li class="divider"></li>');
        $menu.append($('<li class="nc-menu-note">').append($('<i class="fa fa-info-circle">'), $("<span>").text(note)));
    }
    if (!$menu.children().length) { showErrorMesgGrowl("Nothing can be done on this row now."); return; }
    dnShowMenu($menu, $btn);
}

// the number a counter key gives (the same rule as NumberCounterService.Compose)
function ncCompose(key, seq) {
    var m = /\{#(\d)\}/.exec(key || "");
    var pad = function (w) { var s = String(seq); while (s.length < w) s = "0" + s; return s; };
    return m ? key.substring(0, m.index) + pad(parseInt(m[1], 10)) + key.substring(m.index + m[0].length) : key + "/" + pad(3);
}

// Set Number (2026-12-14): one dialog for the next number; raising = Edit, lowering = Reset, decided here
// asReset: the Reset Counter function - the number starts at the lowest a document allows (just after the highest in use)
function ncOpen(row, asReset) {
    ncEditing = row; ncReset = false;
    $("#ncTitle").text((asReset ? "Reset Counter - " : "Set Next Number - ") + ncCompose(row.Code, row.LastNo + 1));
    $("#ncSub").text(asReset ? "Back to the lowest number no document carries" : "The number the next document of this prefix gets");
    $("#ncFacts").html(
        '<div><span>Next number now</span><b>' + (row.LastNo + 1) + '</b></div>'
        + '<div><span>Highest on a document</span><b>' + (row.HighestUsed || "-") + '</b></div>'
        + '<div><span>Documents</span><b>' + row.Documents + '</b></div>');
    var min = dnCfg.canReset ? row.HighestUsed + 1 : row.LastNo + 1, max = dnCfg.canEdit ? 100000 : row.LastNo + 1;
    $("#ncNextNo").attr({ min: min, max: max }).val(asReset ? row.HighestUsed + 1 : row.LastNo + 1);
    $("#ncReason").val("");
    ncRefreshPreview();
    $("#modalNcForm").modal("show");
}

function ncRefreshPreview() {
    if (!ncEditing) return;
    var next = parseInt($("#ncNextNo").val(), 10), last = ncEditing.LastNo;
    var ok = !isNaN(next) && next >= 1;
    ncReset = ok && next - 1 < last;
    $("#ncHead").toggleClass("np-modal-head-danger", ncReset);
    $("#ncIcon").attr("class", "fa " + (ncReset ? "fa-undo" : "fa-sort-numeric-asc"));
    $("#ncNext").html(ok ? "The next document gets <span class='np-num'>" + dnEsc(ncCompose(ncEditing.Code, next)) + "</span>" : "");
    var warn = "";
    if (ok && next > last + 1) warn = "Numbers " + (last + 1) + " to " + (next - 1) + " will be skipped and never given.";
    if (ok && next <= ncEditing.HighestUsed) warn = "Number " + next + " is already used by a document: choose " + (ncEditing.HighestUsed + 1) + " or more.";
    else if (ok && ncReset) warn = "Numbers " + next + " to " + last + " will be given again. No document carries them, but check printed or emailed copies.";
    $("#ncWarn").toggle(!!warn).find("span").text(warn);
}

function ncSave() {
    var next = parseInt($("#ncNextNo").val(), 10);
    var reason = $.trim($("#ncReason").val());
    if (isNaN(next) || next < 1) { showErrorMesgGrowl("Enter the next number."); $("#ncNextNo").focus(); return; }
    var n = next - 1;   // the server keeps the last number given
    if (n === ncEditing.LastNo) { showErrorMesgGrowl("Nothing changed: the next number is already " + next + "."); return; }
    if (n < ncEditing.HighestUsed) { showErrorMesgGrowl("A document already carries number " + ncEditing.HighestUsed + ": choose " + (ncEditing.HighestUsed + 1) + " or more."); return; }
    ncReset = n < ncEditing.LastNo;
    if (ncReset && !dnCfg.canReset) { showErrorMesgGrowl("You may only raise the number (more than " + (ncEditing.LastNo + 1) + ")."); return; }
    if (!ncReset && !dnCfg.canEdit) { showErrorMesgGrowl("You may only lower the number."); return; }
    if (reason.length < 5) { showErrorMesgGrowl("Give the reason for the change."); $("#ncReason").focus(); return; }
    var go = function () {
        var $btn = $("#btn_ncSave").prop("disabled", true);
        $.ajax({ type: "POST", url: dnCfg.urls.counterChange, dataType: "json",
                 data: { type: ncEditing.Type, code: ncEditing.Code, lastNo: n, reason: reason, reset: ncReset } })
            .done(function (r) {
                if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalNcForm").modal("hide"); ncLoad(); }
                else showErrorMesgGrowl((r && r.message) || "Could not save.");
            })
            .fail(function () { showErrorMesgGrowl("Could not save."); })
            .always(function () { $btn.prop("disabled", false); });
    };
    if (ncReset) showDangerConfirm("Lower the next number of <b>" + dnEsc(ncCompose(ncEditing.Code, ncEditing.LastNo + 1)) + "</b> to <b>"
        + dnEsc(ncCompose(ncEditing.Code, next)) + "</b>? Numbers " + next + " to " + ncEditing.LastNo + " will be given again.", go, "Lower");
    else go();
}

// One dialog for a change that needs only a reason (Delete Counter, Unassign Format).
// o: { title, sub, icon, warn, button, url, data (the reason is added), done }
var dnReasonTask = null;
function dnAskReason(o) {
    dnReasonTask = o;
    $("#ncDelTitle").text(o.title);
    $("#ncDelSub").text(o.sub);
    $("#ncDelIcon").attr("class", "fa " + o.icon);
    $("#ncDelWarn span").text(o.warn);
    $("#ncDelReason").val("");
    $("#btn_ncDelete").html('<i class="fa ' + o.icon + '"></i> ' + dnEsc(o.button));
    $("#modalNcDelete").modal("show");
}

function dnReasonSave() {
    var o = dnReasonTask, reason = $.trim($("#ncDelReason").val());
    if (!o) return;
    if (reason.length < 5) { showErrorMesgGrowl("Give the reason for the change."); $("#ncDelReason").focus(); return; }
    var $btn = $("#btn_ncDelete").prop("disabled", true);
    $.ajax({ type: "POST", url: o.url, dataType: "json", data: $.extend({}, o.data, { reason: reason }) })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalNcDelete").modal("hide"); o.done(); }
            else showErrorMesgGrowl((r && r.message) || "Could not save.");
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { $btn.prop("disabled", false); });
}

// Delete Counter: only when no document carries the prefix (the server checks it again)
function ncDeleteOpen(row) {
    dnAskReason({
        title: "Delete Counter - " + row.Code.replace(/\{#(\d)\}/, function (m, n) { return new Array(parseInt(n, 10) + 1).join("#"); }),
        sub: "No document carries this prefix", icon: "fa-trash-o", button: "Delete",
        warn: "The counter (now at " + row.LastNo + ") is removed. The next document of this prefix starts again at "
            + ncCompose(row.Code, 1) + ". This cannot be undone.",
        url: dnCfg.urls.counterDelete, data: { type: row.Type, code: row.Code }, done: ncLoad
    });
}

// Unassign Format (2026-12-17): the level lets go of its Library format, which can then be deleted there.
// Only while the level has no documents (the server checks it again).
// ---- P12: a category's own format ----
function npSaveCategory() {
    if (!npChosen) { showErrorMesgGrowl("Choose a format from the Library."); return; }
    if (npChosen === npCategoryFormat(npCategory)) { showErrorMesgGrowl("This is already the format of " + npCategory + ": choose another one."); return; }
    var reason = $.trim($("#npReason").val());
    if (reason.length < 5) { showErrorMesgGrowl("Give the reason for the change."); $("#npReason").focus(); return; }
    var $btn = $("#btn_npSave").prop("disabled", true);
    $.ajax({ type: "POST", url: dnCfg.urls.saveCategoryFormat, dataType: "json",
             data: { category: npCategory, format: npChosen, reason: reason } })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalNpForm").modal("hide"); npLoad(); }
            else showErrorMesgGrowl((r && r.message) || "Could not save.");
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { $btn.prop("disabled", false); });
}

// Unassign the own format of a category (P12): it follows its level again
function npUnassignCategoryOpen(row) {
    var lf = npFormat(npState.Formats[row.Level - 1]);
    dnAskReason({
        title: "Unassign Format - " + row.Category,
        sub: "Release " + row.FormatName + " from " + row.Category, icon: "fa-chain-broken", button: "Unassign",
        warn: lf ? row.Category + " follows Level " + row.Level + " again: new documents are numbered like "
                   + npExampleText(lf.Template, row.Level, row.Category) + " (" + lf.Name + "). Numbers already given stay."
                 : row.Category + " follows Level " + row.Level + " again, which has no format: new " + row.Category
                   + " documents cannot get a number until one is assigned.",
        url: dnCfg.urls.saveCategoryFormat, data: { category: row.Category, format: "" }, done: npLoad
    });
}

function npCategoryLogOpen(row) {
    npOpenLog("Category Format History - " + row.Category);
    $.getJSON(dnCfg.urls.categoryFormatLog, { category: row.Category }).done(function (r) {
        var list = (r && r.status === true && r.data) || [];
        if (!list.length) { $("#npLogBody").html('<div class="np-empty">' + dnEsc(row.Category) + ' has always followed its level.</div>'); return; }
        var name = function (c) { var f = npFormat(c); return c ? (f ? f.Name : c) : "Level format"; };
        var html = '<table class="np-table"><thead><tr><th>When</th><th>By</th><th>From → To</th><th>Reason</th></tr></thead><tbody>';
        list.forEach(function (g) {
            html += "<tr><td>" + dnEsc(dnDate(g.CHANGED_DT, "DD MMM YYYY HH:mm")) + "</td><td>" + dnEsc(g.CHANGED_BY_NAME) + "</td>"
                + "<td>" + dnEsc(name(g.OLD_FORMAT)) + " → <b>" + dnEsc(name(g.NEW_FORMAT)) + "</b>"
                + "<div class='np-kind'>" + dnEsc(g.DOCUMENTS) + " document(s) kept their numbers</div></td>"
                + "<td>" + dnEsc(g.REASON) + "</td></tr>";
        });
        $("#npLogBody").html(html + "</tbody></table>");
    });
}

function npUnassignOpen(row) {
    if (row.OwnFormat) { npUnassignCategoryOpen(row); return; }
    dnAskReason({
        title: "Unassign Format - Level " + row.Level,
        sub: "Release " + row.FormatName + " from the level", icon: "fa-chain-broken", button: "Unassign",
        warn: "Level " + row.Level + " (" + (npState.LevelCategories[row.Level - 1] || "its document types")
            + ") has no number format until you assign one with Change Format: new documents of this level cannot get a number until then.",
        url: dnCfg.urls.unassignLevelFormat, data: { level: row.Level }, done: npLoad
    });
}

function ncShowLog(row) {
    npOpenLog("Counter History - " + row.Code);
    $.getJSON(dnCfg.urls.counterLog, { type: row.Type, code: row.Code }).done(function (r) {
        var list = (r && r.status === true && r.data) || [];
        if (!list.length) { $("#npLogBody").html('<div class="np-empty">No manual change: the counter only moved with new documents.</div>'); return; }
        var html = '<table class="np-table"><thead><tr><th>When</th><th>Action</th><th>From → To</th><th>By</th><th>Reason</th></tr></thead><tbody>';
        list.forEach(function (g) {
            var reset = g.ACTION === "RESET", gone = g.ACTION === "DELETE";
            html += "<tr><td>" + dnEsc(dnDate(g.CHANGED_DT, "DD MMM YYYY HH:mm")) + "</td>"
                + "<td><span class='np-status " + (reset || gone ? "np-status-reset" : "np-status-applied") + "'>" + (gone ? "Deleted" : reset ? "Lowered" : "Raised") + "</span></td>"
                + (gone ? "<td>was next " + dnEsc(g.OLD_NO + 1) + " → <b>removed</b></td>"
                        : "<td>next " + dnEsc(g.OLD_NO + 1) + " → <b>" + dnEsc(g.NEW_NO + 1) + "</b></td>")
                + "<td>" + dnEsc(g.CHANGED_BY_NAME) + "</td><td>" + dnEsc(g.REASON) + "</td></tr>";
        });
        $("#npLogBody").html(html + "</tbody></table>");
    });
}

// ======================================================================
// Tabs
// ======================================================================
var DN_TAB_KEY = "dms.documentNumbering.tab";
function dnShowTab(tab) {
    $(".dn-tab").removeClass("active").filter("[data-tab=" + tab + "]").addClass("active");
    $(".dn-pane").removeClass("active");
    $("#pane" + tab.charAt(0).toUpperCase() + tab.slice(1)).addClass("active");
    try { localStorage.setItem(DN_TAB_KEY, tab); } catch (e) { }
    if (tab === "number" && ncGridReady) $("#ncGrid").dxDataGrid("instance").updateDimensions();
    if (tab === "library" && fmGridReady) $("#fmGrid").dxDataGrid("instance").updateDimensions();
}

$(document).ready(function () {
    $(".dn-tab").on("click", function () { dnShowTab($(this).data("tab")); });

    // Number Format
    $("#btn_npSave").on("click", npSave);
    // pick a Library format; "Make a new format" goes to the Library and opens New Format there
    $("#npPick").on("click", ".np-pick-item", function () { npPickChanged($(this).attr("data-code")); });
    $("#npToLibrary").on("click", function (e) {
        e.preventDefault();
        $("#modalNpForm").one("hidden.bs.modal", function () { dnShowTab("library"); fmOpen(null, false); }).modal("hide");
    });
    // step 3
    $("input[name=npWhen]").on("change", function () {
        $("#npEffective").prop("disabled", $("input[name=npWhen]:checked").val() === "today");
        npRenderSummary();
    });
    $("#npEffective").on("change input", npRenderSummary);
    $(".np-level-cb").on("change", npRenderSummary);
    $("#btn_npHistory").on("click", npShowLog);
    $("#btn_npChange").on("click", function () { var row = ncTicked(); if (row && row.Level) npOpen(row.Level); });
    $("#btn_npCancelSched").on("click", npCancelScheduled);

    // Library
    $("#fmRefresh").on("click", npLoad);
    $("#btn_fmNew").on("click", function () { fmOpen(null, false); });
    $("#btn_fmSave").on("click", fmSave);
    $("#fmTemplate").on("input", function () {
        fmBuilder = npParse($.trim($(this).val()));
        fmRenderBuilder();
        fmRefreshPreview();
    });
    $(".fm-level").on("change", function () { fmClearErrors("levels"); fmRefreshPreview(); });
    $("#fmCode").on("input", function () { fmClearErrors("code"); });
    $("#fmName").on("input", function () { fmClearErrors("name"); });
    $("#fmChips").on("click", ".fm-rm", function () {
        var i = parseInt($(this).closest(".np-chip").attr("data-i"), 10), b = fmBuilder;
        b.parts.splice(i, 1);
        if (b.seps.length) b.seps.splice(i < b.seps.length ? i : b.seps.length - 1, 1);
        fmBuilderChanged();
    });
    $("#fmChips").on("change", ".fm-sep-sel", function () { fmBuilder.seps[parseInt($(this).attr("data-i"), 10)] = $(this).val(); fmBuilderChanged(); });
    $("#fmChips").on("change", ".fm-width-sel", function () {
        fmBuilder.parts[parseInt($(this).closest(".np-chip").attr("data-i"), 10)].width = parseInt($(this).val(), 10);
        fmBuilderChanged();
    });
    $("#fmPalette").on("click", ".np-pal-item", function () { if (fmBuilder) { dnAddPart(fmBuilder, $(this).attr("data-token")); fmBuilderChanged(); } });
    dnBindChipDrag("#fmChips", function () { return fmBuilder; }, function () { return fmLockedForm || !dnCfg.canPattern; }, fmBuilderChanged);

    // Number grid
    $("#ncFilters").on("click", function () {
        var g = $("#ncGrid").dxDataGrid("instance"), visible = !g.option("filterRow.visible");
        g.option("filterRow.visible", visible);
        $(this).toggleClass("active", visible);
    });
    $("#ncClear").on("click", function () { if (ncGridReady) $("#ncGrid").dxDataGrid("instance").clearFilter(); });
    $("#ncRefresh").on("click", npLoad);   // formats, the banner and the counters together
    $("#ncSetNumber").on("click", function () { var row = ncTicked(); if (row) ncOpen(row, false); });
    $("#ncReset").on("click", function () { var row = ncTicked(); if (row) ncOpen(row, true); });
    $("#ncDelete").on("click", function () { var row = ncTicked(); if (row) ncDeleteOpen(row); });
    $("#ncHistory").on("click", function () { var row = ncTicked(); if (row) ncShowLog(row); });
    $("#ncExport").on("click", function () { window.location = dnCfg.urls.countersExcel; });
    $("#ncNextNo").on("input change", ncRefreshPreview);
    $("#btn_ncSave").on("click", ncSave);
    $("#btn_ncDelete").on("click", dnReasonSave);
    $("#btn_npUnassign").on("click", function () { var row = ncTicked(); if (row && ncCan(row).unassign) npUnassignOpen(row); });
    $("#btn_npOwn").on("click", function () { var row = ncTicked(); if (row && ncCan(row).own) npOpen(row.Level, row.Category); });

    npLoad();
    var tab = "number";
    try { tab = localStorage.getItem(DN_TAB_KEY) || "number"; } catch (e) { }
    if (window.location.hash === "#library") tab = "library";
    dnShowTab(["number", "library"].indexOf(tab) >= 0 ? tab : "number");
});
