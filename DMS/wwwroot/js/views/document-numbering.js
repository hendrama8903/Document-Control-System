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
var npOpenLevel = 1, npBuilder = null;
var npValidateTimer = null, npValidateSeq = 0;

// what the parts are called for people (the codes {COMPANY} ... stay inside)
var NP_PART_NAMES = { COMPANY: "Company", CATEGORY: "Document type", YEAR: "Year", YY: "Year (2 digits)", MONTH: "Month",
                      PROCESS: "Process", DIVISION: "Division", DEPARTMENT: "Department", SECTION: "Section", SEQ: "Running number" };
var NP_REQUIRED = { CATEGORY: true, SEQ: true };          // the server needs them in every format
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

// ---- "Start from": the formats this level can use ----
function npCardTemplates(level) {
    var current = npNorm(npState.Templates[level - 1]), seen = {}, list = [];
    function add(t, isCurrent) {
        var key = npNorm(t);
        if (!t || seen[key]) return;
        seen[key] = true;
        list.push({ template: t, current: isCurrent });
    }
    add(npState.Templates[level - 1], true);
    npFormats.filter(function (f) { return f.Active && (f.Levels.indexOf(level) >= 0 || npNorm(f.Template) === current); })
        .forEach(function (f) { add(f.Template, false); });
    return list;
}

function npRenderPreset() {
    var level = npOpenLevel, $sel = $("#npPreset").empty();
    npCardTemplates(level).forEach(function (c) {
        $("<option>").val(c.template)
            .text(npExampleText(c.template, level, npSample(level - 1)) + "  -  " + npWords(c.template) + (c.current ? "  (current)" : ""))
            .appendTo($sel);
    });
    $sel.val(npState.Templates[level - 1] || "");
}

// ---- step 2: the builder ----
function npRenderBuilder() {
    var $c = $("#npChips").empty(), b = npBuilder;
    if (!b) {
        $c.html('<div class="np-empty">This format contains custom text. Use "Edit as text" below.</div>');
        $("#btn_npAddPart").prop("disabled", true);
        return;
    }
    $("#btn_npAddPart").prop("disabled", false);
    b.parts.forEach(function (p, i) {
        var $chip = $('<span class="np-chip">').attr("data-i", i);
        $chip.append($('<button type="button" class="np-chip-btn np-mv-left" title="Move left">').html('<i class="fa fa-angle-left"></i>').prop("disabled", i === 0));
        $chip.append($('<span class="np-chip-name">').text(NP_PART_NAMES[p.token] || p.token).attr("title", npTokenMeaning(p.token)));
        if (p.token === "SEQ") {
            var $w = $('<select class="np-width-sel" title="Digits of the running number">');
            for (var w = 1; w <= 6; w++) $w.append($("<option>").val(w).text(w + (w === 1 ? " digit" : " digits")));
            $chip.append($w.val(p.width));
        }
        $chip.append($('<button type="button" class="np-chip-btn np-mv-right" title="Move right">').html('<i class="fa fa-angle-right"></i>').prop("disabled", i === b.parts.length - 1));
        if (!NP_REQUIRED[p.token]) $chip.append($('<button type="button" class="np-chip-btn np-rm" title="Remove">').html('<i class="fa fa-times"></i>'));
        else $chip.attr("title", "Every number needs this part");
        $c.append($chip);
        if (i < b.parts.length - 1) {
            var $s = $('<select class="np-sep-sel" title="What is written between the two parts">').attr("data-i", i);
            NP_SEPARATORS.forEach(function (x) { $s.append($("<option>").val(x[0]).text(x[1])); });
            $c.append($s.val(b.seps[i]));
        }
    });
}

function npBuilderChanged() {
    if (npBuilder) $("#npTemplate").val(npCompose(npBuilder));
    npRenderBuilder();
    npRefreshStep2();
}

function npRefreshStep2() {
    var tpl = $.trim($("#npTemplate").val()), level = npOpenLevel;
    npRenderSummary();
    $("#npCheck").removeClass("ok bad").html('<i class="fa fa-spinner fa-spin"></i> Checking…');
    clearTimeout(npValidateTimer);
    var seq = ++npValidateSeq;
    npValidateTimer = setTimeout(function () {
        npValidate(tpl, [level], function (err) {
            if (seq !== npValidateSeq) return;
            if (!err && npNorm(tpl) === npNorm(npState.Templates[level - 1])) err = "Same as the current format.";
            $("#npCheck").toggleClass("bad", !!err).toggleClass("ok", !err)
                .html(err ? '<i class="fa fa-exclamation-circle"></i> ' + dnEsc(err) : '<i class="fa fa-check-circle"></i> Looks good');
        });
    }, 300);
}

function npValidate(template, levels, done) {
    $.ajax({ type: "POST", url: dnCfg.urls.validateFormat, dataType: "json", traditional: true, data: { template: template, levels: levels } })
        .done(function (r) { done(r && r.error ? r.error : null); })
        .fail(function () { done("The format could not be checked."); });
}

// the parts not in the number yet, with what each one is
function npShowAddMenu() {
    var $m = $("#npAddMenu").empty(), used = {};
    if (!npBuilder) return;
    npBuilder.parts.forEach(function (p) { used[p.token] = true; });
    npTokens.filter(function (t) { return !used[t.token]; }).forEach(function (t) {
        $('<button type="button" class="np-add-item">').attr("data-token", t.token)
            .append($("<b>").text(NP_PART_NAMES[t.token] || t.token))
            .append($("<span>").text(t.meaning + " - e.g. " + t.sample))
            .appendTo($m);
    });
    if (!$m.children().length) $m.append('<div class="np-empty">All parts are in the number.</div>');
    $m.toggle();
}

function npAddPart(token) {
    var b = npBuilder, n = b.parts.length;
    var k = n && b.parts[n - 1].token === "SEQ" && token !== "SEQ" ? n - 1 : n;    // before the running number
    b.parts.splice(k, 0, { token: token, width: token === "SEQ" ? 3 : 0 });
    if (n > 0) b.seps.splice(k === n ? n - 1 : k, 0, "/");
    $("#npAddMenu").hide();
    npBuilderChanged();
}

// ---- step 3: when + summary ----
function npEffectiveValue() {
    return $("input[name=npWhen]:checked").val() === "today" ? moment().format("YYYY-MM-DD") : $("#npEffective").val();
}

function npRenderSummary() {
    var levels = npLevels(), first = levels[0] || npOpenLevel, template = $.trim($("#npTemplate").val());
    var effective = npEffectiveValue(), later = npIsLater(effective);
    var docs = levels.reduce(function (s, l) { return s + (npState.LevelDocuments[l - 1] || 0); }, 0);
    var oldEx = npExampleText(npState.Templates[first - 1], first, npSample(first - 1));
    $("#npCmpOld").html('<span class="np-num">' + dnEsc(oldEx) + '</span>');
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

function npIsLater(dateText) { return !!dateText && dateText > moment().format("YYYY-MM-DD"); }

// ---- open / next / back / save ----
function npOpen(level) {
    if (!npState) return;
    npOpenLevel = level;
    var current = npState.Templates[level - 1] || "";
    $("#npFormTitle").text("Change Format - Level " + level);
    $("#npFormSub").text("Change the parts, see the new number, then choose when it starts");
    $("#npTemplate").val(current);
    npBuilder = npParse(current);
    $(".np-level-cb").each(function () { $(this).prop("checked", parseInt(this.value, 10) === level); });
    $("#npReason").val("");
    $("input[name=npWhen][value=today]").prop("checked", true);
    $("#npEffective").val(moment().add(1, "days").format("YYYY-MM-DD")).prop("disabled", true)
        .attr("min", moment().add(1, "days").format("YYYY-MM-DD")).attr("max", moment().add(2, "years").format("YYYY-MM-DD"));
    $("#npAddMenu").hide();
    npRenderPreset();
    npRenderBuilder();
    npRefreshStep2();
    $("#modalNpForm").modal("show");
}

function npSave() {
    var levels = npLevels(), template = $.trim($("#npTemplate").val());
    if (npNorm(template) === npNorm(npState.Templates[npOpenLevel - 1]) && levels.length <= 1) {
        showErrorMesgGrowl("Same as the current format: change a part first."); return;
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
    $.ajax({ type: "POST", url: dnCfg.urls.saveLevelTemplate, dataType: "json", traditional: true,
             data: { levels: levels, template: template, reason: reason, effectiveDate: effective } })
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
            { dataField: "Name", caption: "Format Name" },
            { dataField: "Template", caption: "Format" },
            { caption: "Example", calculateCellValue: function (f) { return npExampleText(f.Template, f.Levels[0] || 3); } },
            { dataField: "Levels", caption: "Levels", alignment: "center", calculateCellValue: function (f) { return (f.Levels || []).map(function (l) { return "L" + l; }).join(", "); } },
            {
                caption: "Used By",
                calculateCellValue: function (f) {
                    var list = f.UsedBy.concat(f.ScheduledFor.map(function (u) { return u + " (scheduled)"; }));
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
        var inUse = f.UsedBy.length > 0 || f.ScheduledFor.length > 0;
        if (!f.Active || !inUse) {
            $menu.append('<li class="divider"></li>');
            $menu.append(menuItem("dp-menu-edit", "fa-power-off", f.Active ? "Deactivate" : "Activate", function () { fmToggle(f); }));
        }
        if (!f.Locked && !inUse) $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete", function () { fmDelete(f); }));
    } else {
        $menu.append(menuItem("dp-menu-edit", "fa-eye", "View", function () { fmOpen(f, false); }));
    }
    dnShowMenu($menu, $btn);
}

// f = the format to edit (or copy when duplicate); null = new
function fmOpen(f, duplicate) {
    var isNew = !f || duplicate;
    fmEditing = isNew ? null : f;
    var locked = !isNew && f.Locked;
    $("#fmTitle").text(isNew ? (duplicate ? "Duplicate Format" : "New Format") : (dnCfg.canPattern ? "Edit Format - " : "Format - ") + f.Code);
    $("#fmCode").val(isNew ? (duplicate ? (f.Code + "_2").substring(0, 20) : "") : f.Code).prop("disabled", !isNew);
    $("#fmName").val(f ? (duplicate ? f.Name + " (copy)" : f.Name) : "");
    $("#fmTemplate").val(f ? f.Template : "{COMPANY}/{CATEGORY}/{SEQ:3}").prop("disabled", locked);
    $("#fmDescription").val(f ? (f.Description || "") : "");
    $("#fmSortNo").val(f ? (duplicate ? 100 : f.SortNo) : 100);
    $(".fm-level").each(function () { $(this).prop("checked", f ? f.Levels.indexOf(parseInt(this.value, 10)) >= 0 : true).prop("disabled", locked); });
    fmLockedForm = locked;
    fmBuilder = npParse($("#fmTemplate").val());
    $("#fmAddMenu").hide();
    fmRenderBuilder();
    $("#fmLocked").toggle(locked).find("span").text(locked
        ? "Numbers have been given with this format (" + (f.UsedBy.concat(f.ScheduledFor).join(", ") || "earlier changes") + ")"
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
    $("#btn_fmAddPart").prop("disabled", !b || locked || !dnCfg.canPattern);
    if (!b) {
        $c.html('<div class="np-empty">This format contains custom text. Use "Edit as text" below.</div>');
        return;
    }
    b.parts.forEach(function (p, i) {
        var $chip = $('<span class="np-chip">').attr("data-i", i);
        $chip.append($('<button type="button" class="np-chip-btn fm-mv-left" title="Move left">').html('<i class="fa fa-angle-left"></i>').prop("disabled", locked || i === 0));
        $chip.append($('<span class="np-chip-name">').text(NP_PART_NAMES[p.token] || p.token).attr("title", npTokenMeaning(p.token)));
        if (p.token === "SEQ") {
            var $w = $('<select class="np-width-sel fm-width-sel" title="Digits of the running number">').prop("disabled", locked);
            for (var w = 1; w <= 6; w++) $w.append($("<option>").val(w).text(w + (w === 1 ? " digit" : " digits")));
            $chip.append($w.val(p.width));
        }
        $chip.append($('<button type="button" class="np-chip-btn fm-mv-right" title="Move right">').html('<i class="fa fa-angle-right"></i>').prop("disabled", locked || i === b.parts.length - 1));
        if (!NP_REQUIRED[p.token]) $chip.append($('<button type="button" class="np-chip-btn fm-rm" title="Remove">').html('<i class="fa fa-times"></i>').prop("disabled", locked));
        else $chip.attr("title", "Every number needs this part");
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
    fmRenderBuilder();
    fmRefreshPreview();
}

function fmShowAddMenu() {
    var $m = $("#fmAddMenu").empty(), used = {};
    if (!fmBuilder) return;
    fmBuilder.parts.forEach(function (p) { used[p.token] = true; });
    npTokens.filter(function (t) { return !used[t.token]; }).forEach(function (t) {
        $('<button type="button" class="np-add-item">').attr("data-token", t.token)
            .append($("<b>").text(NP_PART_NAMES[t.token] || t.token))
            .append($("<span>").text(t.meaning + " - e.g. " + t.sample))
            .appendTo($m);
    });
    if (!$m.children().length) $m.append('<div class="np-empty">All parts are in the number.</div>');
    $m.toggle();
}

function fmAddPart(token) {
    var b = fmBuilder, n = b.parts.length;
    var k = n && b.parts[n - 1].token === "SEQ" && token !== "SEQ" ? n - 1 : n;    // before the running number
    b.parts.splice(k, 0, { token: token, width: token === "SEQ" ? 3 : 0 });
    if (n > 0) b.seps.splice(k === n ? n - 1 : k, 0, "/");
    $("#fmAddMenu").hide();
    fmBuilderChanged();
}

function fmSave() {
    var data = {
        IsNew: !fmEditing,
        Code: $.trim($("#fmCode").val()).toUpperCase(),
        Name: $.trim($("#fmName").val()),
        Template: $.trim($("#fmTemplate").val()),
        Description: $.trim($("#fmDescription").val()),
        Levels: fmLevels(),
        SortNo: parseInt($("#fmSortNo").val(), 10) || 100
    };
    if (!data.Code || !data.Name) { showErrorMesgGrowl("Code and Name are required."); return; }
    var $btn = $("#btn_fmSave").prop("disabled", true);
    $.ajax({ type: "POST", url: dnCfg.urls.saveFormat, dataType: "json", data: data })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalFmForm").modal("hide"); npLoad(); }
            else showErrorMesgGrowl((r && r.message) || "Could not save.");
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
            c.Format = s && i >= 0 ? s.Formats[i] : "";
            c.FormatName = c.Format ? npFormatName(c.Format) : "-";
            c.Template = s && i >= 0 ? s.Templates[i] : "";
            c.Example = c.Template ? npExampleText(c.Template, c.Level, c.Category || npSample(i)) : "";
            c.Scheduled = s && i >= 0 && s.ScheduledLogId && s.ScheduledFormats && s.ScheduledFormats[i] && s.ScheduledFormats[i] !== s.Formats[i]
                ? "From " + dnDate(s.ScheduledDate) + ": " + npExampleOfCode(s.ScheduledFormats[i], c.Level) : "";
            return c;
        });
        if (!ncGridReady) ncInitGrid();
        $("#ncGrid").dxDataGrid("instance").clearSelection();
        $("#ncGrid").dxDataGrid("instance").option("dataSource", ncRows);
        ncUpdateButtons();
    }).fail(function () { showErrorMesgGrowl("The counters could not be loaded."); });
}

function ncTicked() { return ncGridReady ? $("#ncGrid").dxDataGrid("instance").getSelectedRowsData()[0] : null; }

// the toolbar acts on the ticked row; what a row allows decides which buttons are on
function ncCan(row) {
    var waiting = !!(npState && npState.ScheduledLogId);
    return {
        format: !!row && !!row.Level && !waiting,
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
    $("#ncSetNumber").prop("disabled", !can.setNumber);
    $("#ncReset").prop("disabled", !can.reset)
        .attr("title", row && row.HasCounter && !can.reset ? "The last number is already the lowest a document allows" : null);
    $("#ncDelete").prop("disabled", !can.del)
        .attr("title", row && row.HasCounter && !can.del ? "Documents carry this prefix: it cannot be deleted" : null);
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
            { dataField: "FormatName", caption: "Format", width: 170 },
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
    if (dnCfg.canPattern && can.format) $menu.append(menuItem("dp-menu-edit", "fa-sliders", "Change Format", function () { npOpen(row.Level); }));
    if ((dnCfg.canEdit || dnCfg.canReset) && can.setNumber) $menu.append(menuItem("dp-menu-edit", "fa-pencil-square-o", "Set Number", function () { ncOpen(row, false); }));
    if (dnCfg.canReset && can.reset) $menu.append(menuItem("dp-menu-edit", "fa-undo", "Reset Counter", function () { ncOpen(row, true); }));
    if (dnCfg.canDelete && can.del) $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete Counter", function () { ncDeleteOpen(row); }));
    if (can.history) {
        if ($menu.children().length) $menu.append('<li class="divider"></li>');
        $menu.append(menuItem("dp-menu-edit", "fa-history", "Counter History", function () { ncShowLog(row); }));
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

// Delete Counter: only when no document carries the prefix (the server checks it again)
function ncDeleteOpen(row) {
    ncEditing = row;
    $("#ncDelTitle").text("Delete Counter - " + row.Code.replace(/\{#(\d)\}/, function (m, n) { return new Array(parseInt(n, 10) + 1).join("#"); }));
    $("#ncDelWarn span").text("The counter (now at " + row.LastNo + ") is removed. The next document of this prefix starts again at "
        + ncCompose(row.Code, 1) + ". This cannot be undone.");
    $("#ncDelReason").val("");
    $("#modalNcDelete").modal("show");
}

function ncDeleteSave() {
    var reason = $.trim($("#ncDelReason").val());
    if (reason.length < 5) { showErrorMesgGrowl("Give the reason for the delete."); $("#ncDelReason").focus(); return; }
    var $btn = $("#btn_ncDelete").prop("disabled", true);
    $.ajax({ type: "POST", url: dnCfg.urls.counterDelete, dataType: "json", data: { type: ncEditing.Type, code: ncEditing.Code, reason: reason } })
        .done(function (r) {
            if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalNcDelete").modal("hide"); ncLoad(); }
            else showErrorMesgGrowl((r && r.message) || "Could not delete.");
        })
        .fail(function () { showErrorMesgGrowl("Could not delete."); })
        .always(function () { $btn.prop("disabled", false); });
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
    // "Start from": take a ready-made format into the builder
    $("#npPreset").on("change", function () {
        $("#npTemplate").val($(this).val());
        npBuilder = npParse($(this).val());
        npRenderBuilder();
        npRefreshStep2();
    });
    // step 2: the parts
    $("#npChips").on("click", ".np-mv-left", function () {
        var i = parseInt($(this).closest(".np-chip").attr("data-i"), 10), p = npBuilder.parts;
        if (i > 0) { var t = p[i - 1]; p[i - 1] = p[i]; p[i] = t; npBuilderChanged(); }
    });
    $("#npChips").on("click", ".np-mv-right", function () {
        var i = parseInt($(this).closest(".np-chip").attr("data-i"), 10), p = npBuilder.parts;
        if (i < p.length - 1) { var t = p[i + 1]; p[i + 1] = p[i]; p[i] = t; npBuilderChanged(); }
    });
    $("#npChips").on("click", ".np-rm", function () {
        var i = parseInt($(this).closest(".np-chip").attr("data-i"), 10), b = npBuilder;
        b.parts.splice(i, 1);
        if (b.seps.length) b.seps.splice(i < b.seps.length ? i : b.seps.length - 1, 1);
        npBuilderChanged();
    });
    $("#npChips").on("change", ".np-sep-sel", function () { npBuilder.seps[parseInt($(this).attr("data-i"), 10)] = $(this).val(); npBuilderChanged(); });
    $("#npChips").on("change", ".np-width-sel", function () {
        npBuilder.parts[parseInt($(this).closest(".np-chip").attr("data-i"), 10)].width = parseInt($(this).val(), 10);
        npBuilderChanged();
    });
    $("#btn_npAddPart").on("click", function (e) { e.stopPropagation(); npShowAddMenu(); });
    $("#npAddMenu").on("click", ".np-add-item", function () { npAddPart($(this).attr("data-token")); });
    $(document).on("click", function (e) { if (!$(e.target).closest(".np-add-wrap").length) $("#npAddMenu").hide(); });
    // "Edit as text": the parts follow when the text can be read as parts
    $("#npTemplate").on("input", function () {
        npBuilder = npParse($.trim($(this).val()));
        npRenderBuilder();
        npRefreshStep2();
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
    $(".fm-level").on("change", fmRefreshPreview);
    $("#fmChips").on("click", ".fm-mv-left", function () {
        var i = parseInt($(this).closest(".np-chip").attr("data-i"), 10), p = fmBuilder.parts;
        if (i > 0) { var t = p[i - 1]; p[i - 1] = p[i]; p[i] = t; fmBuilderChanged(); }
    });
    $("#fmChips").on("click", ".fm-mv-right", function () {
        var i = parseInt($(this).closest(".np-chip").attr("data-i"), 10), p = fmBuilder.parts;
        if (i < p.length - 1) { var t = p[i + 1]; p[i + 1] = p[i]; p[i] = t; fmBuilderChanged(); }
    });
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
    $("#btn_fmAddPart").on("click", function (e) { e.stopPropagation(); fmShowAddMenu(); });
    $("#fmAddMenu").on("click", ".np-add-item", function () { fmAddPart($(this).attr("data-token")); });
    $(document).on("click", function (e) { if (!$(e.target).closest(".np-add-wrap").length) $("#fmAddMenu").hide(); });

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
    $("#btn_ncDelete").on("click", ncDeleteSave);

    npLoad();
    var tab = "number";
    try { tab = localStorage.getItem(DN_TAB_KEY) || "number"; } catch (e) { }
    if (window.location.hash === "#library") tab = "library";
    dnShowTab(["number", "library"].indexOf(tab) >= 0 ? tab : "number");
});
