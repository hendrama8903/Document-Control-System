// Master Data > Document Numbering (P8 2026-11-25, P9 2026-11-26): tabs Number Format / Format Library / Counters / Number Mapping.
// Server values come from documentNumberingConfig in Views/MSequence/Index.cshtml.
var dnCfg = documentNumberingConfig;

function dnEsc(s) { return $("<div>").text(s == null ? "" : s).html(); }
function dnDate(d, fmt) { return d ? moment(d).format(fmt || "DD MMM YYYY") : ""; }

// ======================================================================
// Number Format
// ======================================================================
var npRows = [], npCompany = "HMMI", npEditing = null, npShowInactive = false;

// The format library (P9, 2026-11-26): a format is a template of tokens, e.g. {COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}.
// npFormats comes from MSequence/Formats with the tokens and what they stand for.
var npFormats = [], npTokens = [];
function npFormat(code) { return npFormats.filter(function (f) { return f.Code === code; })[0] || null; }
function npFormatName(code) { var f = npFormat(code); return f ? f.Name : (code || "-"); }
function npTokenMeaning(token) { var t = npTokens.filter(function (x) { return x.token === token; })[0]; return t ? t.meaning : token; }

var NP_LEVEL_DOC = ["PDM", "PRO", "SOP", "FR"];   // a typical category per level when a system has none yet
// the colour of a part
var NP_KIND = { COMPANY: "co", CATEGORY: "cat", SYSTEM: "sys", YEAR: "yr", YY: "yr", MONTH: "yr", PROCESS: "proc",
                DIVISION: "div", DEPARTMENT: "dept", SECTION: "sec", PARENT: "par", SEQ: "seq" };

// the parts of an example number: [text, kind, token] or a literal string
function npParts(template, level, numberCode, sampleCode) {
    var now = new Date(), year = String(now.getFullYear());
    var values = {
        COMPANY: npCompany, CATEGORY: sampleCode || NP_LEVEL_DOC[(level || 3) - 1] || "SOP", SYSTEM: numberCode || "???",
        YEAR: year, YY: year.slice(-2), MONTH: ("0" + (now.getMonth() + 1)).slice(-2),
        PROCESS: "PD", DIVISION: "QCD", DEPARTMENT: "PQA", SECTION: "01", PARENT: "PRO-001"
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
function npExampleHtml(template, level, numberCode, sampleCode) {
    var html = npParts(template, level, numberCode, sampleCode).map(function (p) {
        return typeof p === "string" ? '<span class="np-sep">' + dnEsc(p) + '</span>'
            : '<span class="np-part np-part-' + p[1] + '" title="' + dnEsc(p[1] === "bad" ? "Unknown token" : npTokenMeaning(p[2])) + '">' + dnEsc(p[0]) + '</span>';
    }).join("");
    return '<span class="np-example">' + html + '</span>';
}
function npSample(row, i) {
    return (row.SampleCodes || [])[i] || ((row.LevelCategories || [])[i] || "").split(",")[0].trim() || null;
}
function npDescribe(list) {
    return (list || []).map(function (p, i) { return "L" + (i + 1) + " " + npFormatName(p); }).join(" · ");
}

function npLoad() {
    $.when($.getJSON(dnCfg.urls.patterns), $.getJSON(dnCfg.urls.formats)).done(function (a, b) {
        var r = a[0], f = b[0];
        npFormats = (f && f.status === true && f.data) || [];
        npTokens = (f && f.tokens) || [];
        npRows = (r && r.status === true && r.data) || [];
        npCompany = (r && r.company) || "HMMI";
        npRender();
        fmRender();
        var $sys = $("#npMapSystem");
        if ($sys.children().length <= 1) npRows.forEach(function (x) { $("<option>").val(x.Code).text(x.Code).appendTo($sys); });
    }).fail(function () {
        showErrorMesgGrowl("The number formats could not be loaded.");
    });
}


var npGridReady = false;

// one row per system; inactive systems only when asked
function npRender() {
    var inactive = npRows.filter(function (r) { return !r.Active; }).length;
    $("#npInactiveWrap").toggle(inactive > 0);
    $("#npInactiveText").text("Show inactive systems (" + inactive + ")");
    var list = npRows.filter(function (r) { return r.Active || npShowInactive; });
    if (!npGridReady) npInitGrid();
    $("#npGrid").dxDataGrid("instance").option("dataSource", list);
}

function npLevelColumn(i) {
    return {
        caption: "Level " + (i + 1), minWidth: 210, allowSorting: false,
        cellTemplate: function (c, o) {
            var row = o.data, p = (row.Patterns || [])[i], cats = (row.LevelCategories || [])[i];
            // the format name and the categories of the level on hover, not as a line under the number
            $(npExampleHtml((row.Templates || [])[i], i + 1, row.NumberCode, npSample(row, i)))
                .attr("title", npFormatName(p) + "\n" + (cats ? "Categories: " + cats : "No category at this level yet"))
                .appendTo(c);
        }
    };
}

function npInitGrid() {
    npGridReady = true;
    $("#npGrid").dxDataGrid(dmsGridOptions({
        dataSource: [],
        keyExpr: "Code",
        headerFilter: { visible: false },
        paging: { pageSize: 25 },
        wordWrapEnabled: true,
        noDataText: "No management system.",
        onRowPrepared: function (e) { if (e.rowType === "data" && !e.data.Active) e.rowElement.addClass("np-row-inactive"); },
        columns: [
            {
                dataField: "Code", caption: "System", minWidth: 190, fixed: true,
                cellTemplate: function (c, o) {
                    var r = o.data;
                    c.append('<span class="np-sys np-sys-' + dnEsc(String(r.Code).toLowerCase()) + '">' + dnEsc(r.Code) + '</span>'
                        + (r.Active ? "" : ' <span class="np-archived">inactive</span>')
                        + '<div class="np-name">' + dnEsc(r.Name) + '</div>'
                        + '<div class="np-kind">' + (r.NumberCode ? "Number code " + dnEsc(r.NumberCode) : "No number code")
                        + " · " + r.Documents + " doc" + (r.Documents === 1 ? "" : "s") + '</div>');
                }
            },
            npLevelColumn(0), npLevelColumn(1), npLevelColumn(2), npLevelColumn(3),
            {
                caption: "Last Change", width: 190, allowSorting: false,
                cellTemplate: function (c, o) {
                    var r = o.data;
                    c.append(r.ChangedDt ? dnEsc(dnDate(r.ChangedDt)) + '<div class="np-kind">' + dnEsc(r.ChangedBy) + '</div>'
                        : '<span class="np-kind">Never changed</span>');
                    // a change waiting for its effective date (P7)
                    if (r.ScheduledLogId) {
                        $("<div class='np-sched-badge'>").html('<i class="fa fa-clock-o"></i> Changes ' + dnEsc(dnDate(r.ScheduledDate)))
                            .attr("title", npDescribe(r.ScheduledPatterns) + "\n" + (r.ScheduledBy || "") + ": " + (r.ScheduledReason || ""))
                            .appendTo(c);
                    }
                }
            },
            {
                caption: "Action", width: 72, alignment: "center", allowSorting: false,
                cellTemplate: function (c, o) {
                    $("<button>").attr({ type: "button", title: "More actions" }).addClass("dp-act-kebab")
                        .html('<i class="fa fa-ellipsis-v"></i>')
                        .on("click", function (e) { e.stopPropagation(); npRowMenu($(this), o.data); })
                        .appendTo(c);
                }
            }
        ]
    }));
}

function npRowMenu($btn, row) {
    var $menu = buildRowActionMenu();
    $menu.empty();
    if (dnCfg.canPattern) {
        if (row.ScheduledLogId) {
            $menu.append(menuItem("dp-menu-delete", "fa-times", "Cancel change of " + dnDate(row.ScheduledDate), function () { npCancelScheduled(row); }));
        } else {
            $menu.append(menuItem("dp-menu-edit", "fa-pencil", "Change Format", function () { npOpen(row); }));
        }
        $menu.append('<li class="divider"></li>');
    }
    $menu.append(menuItem("dp-menu-edit", "fa-history", "History", function () { npShowLog(row); }));
    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() }).show();
}

function npRefreshExamples() {
    if (!npEditing) return;
    var changed = false;
    for (var level = 1; level <= 4; level++) {
        var p = $("#npPattern" + level).val(), f = npFormat(p);
        $("#npExample" + level).replaceWith($(npExampleHtml(f ? f.Template : "", level, npEditing.NumberCode, npSample(npEditing, level - 1)))
            .attr({ id: "npExample" + level, title: f ? f.Template : "" }));
        if (p !== npEditing.Patterns[level - 1]) changed = true;
    }
    var warn = changed && npEditing.Documents > 0
        ? npEditing.Code + " already has " + npEditing.Documents + " document(s). They keep their numbers; only documents created from the effective date follow the new format."
        : "";
    $("#npWarn").toggle(!!warn).find("span").text(warn);
}

function npIsLater(dateText) { return !!dateText && dateText > moment().format("YYYY-MM-DD"); }

function npRefreshEffectiveHint() {
    var d = $("#npEffective").val();
    $("#npEffectiveHint").text(npIsLater(d)
        ? "Scheduled: the current format stays until " + moment(d).format("DD MMM YYYY") + "; new documents from that day follow the new one."
        : "Today: new documents follow the new format at once. Pick the date the revised numbering guideline takes effect to schedule it.");
}

function npOpen(row) {
    npEditing = row;
    $("#npFormTitle").text("Change Format - " + row.Code);
    $("#npFormSub").text(row.Name + (row.NumberCode ? " · number code " + row.NumberCode : " · no number code"));
    // the formats of the library for each level: active ones (and the one in use, even if deactivated since)
    var blocked = 0;
    for (var level = 1; level <= 4; level++) {
        var $sel = $("#npPattern" + level).empty(), current = row.Patterns[level - 1];
        npFormats.filter(function (f) { return f.Levels.indexOf(level) >= 0 && (f.Active || f.Code === current); }).forEach(function (f) {
            var needsCode = f.Template.indexOf("{SYSTEM}") >= 0 && !row.NumberCode;
            if (needsCode) blocked++;
            $("<option>").val(f.Code).text(f.Name + (needsCode ? " (needs a number code)" : "") + (f.Active ? "" : " (inactive)"))
                .attr("title", f.Template).prop("disabled", needsCode && f.Code !== current).appendTo($sel);
        });
        $sel.val(current);
    }
    $("#npNoCode").toggle(!row.NumberCode && blocked > 0).find("span").text(row.NumberCode ? ""
        : row.Code + " has no number code, so formats with {SYSTEM} cannot be chosen. Set its number code in Management System first (e.g. " + row.Code + "), then change the format here.");
    $("#npReason").val("");
    var today = moment().format("YYYY-MM-DD");
    $("#npEffective").attr("min", today).attr("max", moment().add(2, "years").format("YYYY-MM-DD")).val(today);
    npRefreshEffectiveHint();
    npRefreshExamples();
    $("#modalNpForm").modal("show");
}

function npSave() {
    var patterns = [1, 2, 3, 4].map(function (l) { return $("#npPattern" + l).val(); });
    var reason = $.trim($("#npReason").val());
    var effective = $("#npEffective").val();
    if (!effective) { showErrorMesgGrowl("Choose the effective date."); $("#npEffective").focus(); return; }
    if (effective < moment().format("YYYY-MM-DD")) { showErrorMesgGrowl("The effective date cannot be in the past."); $("#npEffective").focus(); return; }
    if (reason.length < 5) { showErrorMesgGrowl("Give the reason for the change."); $("#npReason").focus(); return; }
    var later = npIsLater(effective);
    var go = function () {
        var $btn = $("#btn_npSave").prop("disabled", true);
        $.ajax({ type: "POST", url: dnCfg.urls.savePattern, dataType: "json", traditional: true,
                 data: { code: npEditing.Code, patterns: patterns, reason: reason, effectiveDate: effective } })
            .done(function (r) {
                if (r && r.status === true) { showSuccessMesgGrowl(r.message); $("#modalNpForm").modal("hide"); npLoad(); }
                else showErrorMesgGrowl((r && r.message) || "Could not save.");
            })
            .fail(function () { showErrorMesgGrowl("Could not save."); })
            .always(function () { $btn.prop("disabled", false); });
    };
    var when = later ? " from <b>" + dnEsc(moment(effective).format("DD MMM YYYY")) + "</b>" : "";
    if (npEditing.Documents > 0 || later) {
        showWarningConfirm("Change the number format of <b>" + dnEsc(npEditing.Code) + "</b>" + when + "? "
            + (npEditing.Documents > 0 ? "Its " + npEditing.Documents + " document(s) keep their numbers; " : "")
            + "new documents" + (later ? " from that day" : "") + " follow the new format.", go, later ? "Schedule" : "Change");
    } else {
        go();
    }
}

function npCancelScheduled(row) {
    showWarningConfirm("Cancel the change of <b>" + dnEsc(row.Code) + "</b> scheduled for <b>" + dnEsc(dnDate(row.ScheduledDate))
        + "</b>? The current format stays.", function () {
            $.ajax({ type: "POST", url: dnCfg.urls.cancelPattern, dataType: "json", data: { code: row.Code, logId: row.ScheduledLogId } })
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

function npShowLog(row) {
    npOpenLog("Format History - " + row.Code);
    $.getJSON(dnCfg.urls.patternLog, { code: row.Code }).done(function (r) {
        var list = (r && r.status === true && r.data) || [];
        if (!list.length) { $("#npLogBody").html('<div class="np-empty">No change since the format was set up.</div>'); return; }
        var describe = function (csv) { return npDescribe((csv || "").split(",")); };
        var html = '<table class="np-table"><thead><tr><th>Saved</th><th>Effective</th><th>By</th><th>From → To</th><th>Reason</th></tr></thead><tbody>';
        list.forEach(function (g) {
            var st = String(g.STATUS || "APPLIED").toLowerCase();
            html += "<tr><td>" + dnEsc(dnDate(g.CHANGED_DT, "DD MMM YYYY HH:mm")) + "</td>"
                + "<td>" + dnEsc(dnDate(g.EFFECTIVE_DATE)) + "<div><span class='np-status np-status-" + dnEsc(st) + "'>"
                + dnEsc(st.charAt(0).toUpperCase() + st.slice(1)) + "</span></div>"
                + (g.CANCELLED_DT ? "<div class='np-kind'>by " + dnEsc(g.CANCELLED_BY_NAME) + ", " + dnEsc(dnDate(g.CANCELLED_DT)) + "</div>" : "") + "</td>"
                + "<td>" + dnEsc(g.CHANGED_BY_NAME) + "</td>"
                + "<td><div class='np-kind'>" + dnEsc(describe(g.OLD_PATTERNS)) + "</div><div>" + dnEsc(describe(g.NEW_PATTERNS)) + "</div>"
                + "<div class='np-kind'>" + dnEsc(g.DOCUMENTS) + " document(s) kept their numbers</div></td>"
                + "<td>" + dnEsc(g.REASON) + "</td></tr>";
        });
        $("#npLogBody").html(html + "</tbody></table>");
    });
}

// ======================================================================
// Format Library (P9, 2026-11-26): the templates a system can number its levels with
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
        headerFilter: { visible: false },
        paging: { pageSize: 25 },
        wordWrapEnabled: true,
        noDataText: "No number format.",
        onRowPrepared: function (e) { if (e.rowType === "data" && !e.data.Active) e.rowElement.addClass("np-row-inactive"); },
        columns: [
            {
                dataField: "Name", caption: "Format", minWidth: 200,
                cellTemplate: function (c, o) {
                    var f = o.data;
                    c.append('<div class="np-name" style="color:#101828;font-weight:600;">' + dnEsc(f.Name) + '</div>'
                        + '<div class="np-kind">' + dnEsc(f.Code) + (f.BuiltIn ? ' · <span class="fm-badge">built-in</span>' : '')
                        + (f.Active ? '' : ' · <span class="np-archived">inactive</span>') + '</div>');
                }
            },
            {
                dataField: "Template", caption: "Template / Example", minWidth: 280,
                cellTemplate: function (c, o) {
                    var f = o.data;
                    c.append(npExampleHtml(f.Template, f.Levels[0] || 3, "K3L", null));
                    $("<div class='fm-template'>").text(f.Template).appendTo(c);
                }
            },
            {
                dataField: "Levels", caption: "Levels", width: 110, alignment: "center",
                cellTemplate: function (c, o) { c.text((o.value || []).map(function (l) { return "L" + l; }).join(" ")); }
            },
            {
                caption: "Used By", minWidth: 150,
                cellTemplate: function (c, o) {
                    var f = o.data;
                    if (!f.UsedBy.length && !f.ScheduledFor.length) { $("<span class='np-kind'>").text("Not used").appendTo(c); return; }
                    f.UsedBy.forEach(function (u) { $("<span class='fm-use'>").text(u).appendTo(c); });
                    f.ScheduledFor.forEach(function (u) { $("<span class='fm-use fm-use-later'>").attr("title", "Scheduled").text(u).appendTo(c); });
                }
            },
            {
                caption: "Action", width: 72, alignment: "center", allowSorting: false,
                cellTemplate: function (c, o) {
                    $("<button>").attr({ type: "button", title: "More actions" }).addClass("dp-act-kebab")
                        .html('<i class="fa fa-ellipsis-v"></i>')
                        .on("click", function (e) { e.stopPropagation(); fmRowMenu($(this), o.data); })
                        .appendTo(c);
                }
            }
        ]
    }));
}

function fmRowMenu($btn, f) {
    var $menu = buildRowActionMenu();
    $menu.empty();
    if (dnCfg.canPattern) {
        $menu.append(menuItem("dp-menu-edit", "fa-pencil", f.Locked ? "Edit name" : "Edit", function () { fmOpen(f, false); }));
        $menu.append(menuItem("dp-menu-edit", "fa-files-o", "Duplicate", function () { fmOpen(f, true); }));
        if (!f.BuiltIn || !f.Active) {
            $menu.append('<li class="divider"></li>');
            $menu.append(menuItem("dp-menu-edit", "fa-power-off", f.Active ? "Deactivate" : "Activate", function () { fmToggle(f); }));
        }
        if (!f.Locked) $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete", function () { fmDelete(f); }));
    } else {
        $menu.append(menuItem("dp-menu-edit", "fa-eye", "View", function () { fmOpen(f, false); }));
    }
    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() }).show();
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
    $("#fmTokens button").prop("disabled", locked);
    $("#fmLocked").toggle(locked).find("span").text(locked
        ? (f.BuiltIn ? "A built-in format" : "This format has been used (" + f.UsedBy.concat(f.ScheduledFor).join(", ") + ")")
          + ": its template and levels stay, so numbers already given can be traced. Duplicate it to make a variant." : "");
    $("#btn_fmSave").toggle(dnCfg.canPattern);
    fmRefreshPreview();
    $("#modalFmForm").modal("show");
}

function fmLevels() { return $(".fm-level:checked").map(function () { return parseInt(this.value, 10); }).get(); }

// the example at once, the server's check (length with the longest codes, ...) after a pause
function fmRefreshPreview() {
    var tpl = $.trim($("#fmTemplate").val()), levels = fmLevels();
    $("#fmExample").html(tpl ? npExampleHtml(tpl, levels[0] || 3, "K3L", null) : "");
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

// a token button puts its token where the cursor is
function fmInsertToken(token) {
    var el = document.getElementById("fmTemplate"), v = el.value;
    var start = el.selectionStart != null ? el.selectionStart : v.length, end = el.selectionEnd != null ? el.selectionEnd : v.length;
    el.value = v.substring(0, start) + token + v.substring(end);
    el.focus();
    el.selectionStart = el.selectionEnd = start + token.length;
    fmRefreshPreview();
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
var ncRows = [], ncSystem = "", ncGridReady = false, ncEditing = null, ncReset = false;

function ncLoad() {
    $.getJSON(dnCfg.urls.counters).done(function (r) {
        ncRows = (r && r.status === true && r.data) || [];
        ncRenderChips();
        ncApplyFilter();
    }).fail(function () { showErrorMesgGrowl("The counters could not be loaded."); });
}

function ncRenderChips() {
    var counts = {}, unused = 0;
    ncRows.forEach(function (c) { if (c.System) counts[c.System] = (counts[c.System] || 0) + 1; else unused++; });
    var chips = [["", "All", ncRows.length]];
    Object.keys(counts).sort().forEach(function (s) { chips.push([s, s, counts[s]]); });
    if (unused) chips.push(["-", "Not used yet", unused]);
    var $c = $("#ncChips").empty();
    chips.forEach(function (x) {
        $("<button type='button' class='nc-chip'>").toggleClass("active", ncSystem === x[0])
            .html(dnEsc(x[1]) + " <span>" + x[2] + "</span>")
            .on("click", function () { ncSystem = x[0]; ncRenderChips(); ncApplyFilter(); }).appendTo($c);
    });
}

function ncApplyFilter() {
    var q = $.trim($("#ncSearch").val() || "").toLowerCase();
    var list = ncRows.filter(function (c) {
        if (ncSystem === "-" && c.System) return false;
        if (ncSystem && ncSystem !== "-" && c.System !== ncSystem) return false;
        return !q || (c.Code || "").toLowerCase().indexOf(q) >= 0 || (c.Category || "").toLowerCase().indexOf(q) >= 0;
    });
    if (!ncGridReady) ncInitGrid();
    $("#ncGrid").dxDataGrid("instance").option("dataSource", list);
}

function ncInitGrid() {
    ncGridReady = true;
    var canAct = dnCfg.canEdit || dnCfg.canReset;
    $("#ncGrid").dxDataGrid(dmsGridOptions({
        dataSource: [],
        keyExpr: "Code",
        headerFilter: { visible: false },
        sorting: { mode: "single" },
        wordWrapEnabled: true,
        noDataText: "No counter. A counter is made by the first document of a new prefix.",
        columns: [
            {
                dataField: "Code", caption: "Prefix", minWidth: 170,
                // a key of a P9 format holds {#n} where the n digits go: shown as ####
                cellTemplate: function (c, o) {
                    $("<span class='np-num'>").text(String(o.value).replace(/\{#(\d)\}/, function (m, n) { return new Array(parseInt(n, 10) + 1).join("#"); })).appendTo(c);
                }
            },
            {
                dataField: "System", caption: "System", width: 90, alignment: "center",
                cellTemplate: function (c, o) {
                    if (o.value) $("<span class='np-sys np-sys-" + dnEsc(String(o.value).toLowerCase()) + "'>").text(o.value).appendTo(c);
                    else $("<span class='np-kind'>").text("not used yet").appendTo(c);
                }
            },
            { dataField: "Level", caption: "Level", width: 70, alignment: "center", customizeText: function (e) { return e.value ? "L" + e.value : "-"; } },
            { dataField: "Category", caption: "Category", width: 95, alignment: "center", customizeText: function (e) { return e.value || "-"; } },
            { dataField: "LastNo", caption: "Last Number", width: 105, alignment: "center", dataType: "number" },
            { dataField: "NextNumber", caption: "Next Number", minWidth: 190, cellTemplate: function (c, o) { $("<span class='np-num nc-next'>").text(o.value).appendTo(c); } },
            { dataField: "Documents", caption: "Documents", width: 100, alignment: "center", dataType: "number" },
            { dataField: "LastUsed", caption: "Last Used", width: 115, dataType: "date", customizeText: function (e) { return e.value ? dnDate(e.value) : "-"; } },
            {
                dataField: "ChangedDt", caption: "Last Change", width: 170, dataType: "date",
                cellTemplate: function (c, o) {
                    c.append(dnEsc(dnDate(o.value, "DD MMM YYYY HH:mm")) + '<div class="np-kind">' + dnEsc(o.data.ChangedBy || "") + '</div>');
                    if (o.data.Changes) {
                        $("<a href='#' class='nc-changes'>").text(o.data.Changes + " manual change" + (o.data.Changes === 1 ? "" : "s"))
                            .on("click", function (e) { e.preventDefault(); ncShowLog(o.data); }).appendTo(c);
                    }
                }
            },
            {
                caption: "Action", width: 72, alignment: "center", allowSorting: false,
                cellTemplate: function (c, o) {
                    $("<button>").attr({ type: "button", title: "More actions" }).addClass("dp-act-kebab")
                        .html('<i class="fa fa-ellipsis-v"></i>')
                        .on("click", function (e) { e.stopPropagation(); ncRowMenu($(this), o.data); })
                        .appendTo(c);
                }
            }
        ]
    }));
}

function ncRowMenu($btn, row) {
    var $menu = buildRowActionMenu();
    $menu.empty();
    if (dnCfg.canEdit) $menu.append(menuItem("dp-menu-edit", "fa-arrow-up", "Edit (raise)", function () { ncOpen(row, false); }));
    if (dnCfg.canReset) $menu.append(menuItem("dp-menu-delete", "fa-undo", "Reset (lower)", function () { ncOpen(row, true); }));
    if (dnCfg.canEdit || dnCfg.canReset) $menu.append('<li class="divider"></li>');
    $menu.append(menuItem("dp-menu-edit", "fa-history", "History", function () { ncShowLog(row); }));
    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() }).show();
}

function ncOpen(row, reset) {
    ncEditing = row; ncReset = reset;
    if (reset && row.LastNo <= row.HighestUsed) {
        showErrorMesgGrowl("Counter " + row.Code + " cannot go lower: a document already carries number " + row.LastNo + ".");
        return;
    }
    $("#ncTitle").text((reset ? "Reset Counter - " : "Edit Counter - ") + row.Code);
    $("#ncSub").text(reset ? "Lower the last number (never below a number a document carries)" : "Raise the last number (skip numbers)");
    $("#ncHead").toggleClass("np-modal-head-danger", reset);
    $("#ncIcon").attr("class", "fa " + (reset ? "fa-undo" : "fa-arrow-up"));
    $("#ncFacts").html(
        '<div><span>Last number</span><b>' + row.LastNo + '</b></div>'
        + '<div><span>Highest on a document</span><b>' + (row.HighestUsed || "-") + '</b></div>'
        + '<div><span>Documents</span><b>' + row.Documents + '</b></div>');
    var min = reset ? row.HighestUsed : row.LastNo + 1, max = reset ? row.LastNo - 1 : 99999;
    $("#ncLastNo").attr({ min: min, max: max }).val(reset ? row.HighestUsed : row.LastNo + 1);
    $("#ncReason").val("");
    ncRefreshPreview();
    $("#modalNcForm").modal("show");
}

function ncRefreshPreview() {
    if (!ncEditing) return;
    var n = parseInt($("#ncLastNo").val(), 10);
    var ok = !isNaN(n) && n >= 0;
    $("#ncNext").html(ok ? "The next document gets <span class='np-num'>" + dnEsc(ncEditing.Code + "/" + ("00" + (n + 1)).slice(-Math.max(3, String(n + 1).length))) + "</span>" : "");
    var warn = "";
    if (ok && !ncReset && n > ncEditing.LastNo + 1) warn = "Numbers " + (ncEditing.LastNo + 1) + " to " + n + " will be skipped and never given.";
    if (ok && ncReset && n < ncEditing.LastNo) warn = "Numbers " + (n + 1) + " to " + ncEditing.LastNo + " will be given again. No document carries them, but check printed or emailed copies.";
    $("#ncWarn").toggle(!!warn).find("span").text(warn);
}

function ncSave() {
    var n = parseInt($("#ncLastNo").val(), 10);
    var reason = $.trim($("#ncReason").val());
    if (isNaN(n)) { showErrorMesgGrowl("Enter the new last number."); $("#ncLastNo").focus(); return; }
    if (!ncReset && n <= ncEditing.LastNo) { showErrorMesgGrowl("Edit raises the number: enter more than " + ncEditing.LastNo + "."); return; }
    if (ncReset && (n >= ncEditing.LastNo || n < ncEditing.HighestUsed)) {
        showErrorMesgGrowl("Enter a number from " + ncEditing.HighestUsed + " to " + (ncEditing.LastNo - 1) + "."); return;
    }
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
    if (ncReset) showDangerConfirm("Reset <b>" + dnEsc(ncEditing.Code) + "</b> from " + ncEditing.LastNo + " to " + n + "?", go, "Reset");
    else go();
}

function ncShowLog(row) {
    npOpenLog("Counter History - " + row.Code);
    $.getJSON(dnCfg.urls.counterLog, { type: row.Type, code: row.Code }).done(function (r) {
        var list = (r && r.status === true && r.data) || [];
        if (!list.length) { $("#npLogBody").html('<div class="np-empty">No manual change: the counter only moved with new documents.</div>'); return; }
        var html = '<table class="np-table"><thead><tr><th>When</th><th>Action</th><th>From → To</th><th>By</th><th>Reason</th></tr></thead><tbody>';
        list.forEach(function (g) {
            var reset = g.ACTION === "RESET";
            html += "<tr><td>" + dnEsc(dnDate(g.CHANGED_DT, "DD MMM YYYY HH:mm")) + "</td>"
                + "<td><span class='np-status " + (reset ? "np-status-reset" : "np-status-applied") + "'>" + (reset ? "Reset" : "Edit") + "</span></td>"
                + "<td>" + dnEsc(g.OLD_NO) + " → <b>" + dnEsc(g.NEW_NO) + "</b></td>"
                + "<td>" + dnEsc(g.CHANGED_BY_NAME) + "</td><td>" + dnEsc(g.REASON) + "</td></tr>";
        });
        $("#npLogBody").html(html + "</tbody></table>");
    });
}

// ======================================================================
// Number Mapping
// ======================================================================
var npMapLoaded = false;
function npMapParams() {
    return { system: $("#npMapSystem").val() || "", from: $("#npMapFrom").val() || "", to: $("#npMapTo").val() || "" };
}

function npLoadMapping() {
    var p = npMapParams();
    if (p.from && p.to && p.from > p.to) { showErrorMesgGrowl("'Changed From' is after 'To'."); return; }
    npMapLoaded = true;
    $("#npMapBody").html('<div class="np-empty"><i class="fa fa-spinner fa-spin"></i> Loading…</div>');
    $.getJSON(dnCfg.urls.mapping, p).done(function (r) {
        var list = (r && r.status === true && r.data) || [];
        if (!list.length) { $("#npMapBody").html('<div class="np-empty">No document was renumbered in this period.</div>'); return; }
        var html = '<table class="np-table"><thead><tr><th>Old Number</th><th></th><th>New Number</th><th>Document Name</th><th>System</th>'
            + '<th>Department</th><th>Rev.</th><th>Changed</th><th>Status</th></tr></thead><tbody>';
        list.forEach(function (m) {
            html += "<tr><td><span class='np-num'>" + dnEsc(m.OldCode) + "</span></td>"
                + "<td class='np-arrow'><i class='fa fa-long-arrow-right'></i></td>"
                + "<td><span class='np-num'>" + dnEsc(m.NewCode) + "</span>"
                + (m.CurrentCode && m.CurrentCode !== m.NewCode ? "<div class='np-kind'>Current: " + dnEsc(m.CurrentCode) + "</div>" : "") + "</td>"
                + "<td>" + dnEsc(m.Title) + "<div class='np-kind'>" + dnEsc([m.Category, m.Level ? "Level " + m.Level : ""].filter(Boolean).join(" · ")) + "</div></td>"
                + "<td>" + dnEsc(m.System) + "</td>"
                + "<td>" + dnEsc(m.Department) + "</td>"
                + "<td>" + dnEsc(m.Revision != null ? ("0" + m.Revision).slice(-2) : "") + "</td>"
                + "<td>" + dnEsc(dnDate(m.ChangedDt)) + "<div class='np-kind'>" + dnEsc(m.ChangedBy) + "</div></td>"
                + "<td>" + dnEsc(m.Status) + "</td></tr>";
        });
        $("#npMapBody").html(html + "</tbody></table>");
    }).fail(function () { $("#npMapBody").html('<div class="np-empty">The mapping could not be loaded.</div>'); });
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
    if (tab === "counters") {
        if (!ncGridReady) ncLoad();
        else $("#ncGrid").dxDataGrid("instance").updateDimensions();
    }
    if (tab === "format" && npGridReady) $("#npGrid").dxDataGrid("instance").updateDimensions();
    if (tab === "library" && fmGridReady) $("#fmGrid").dxDataGrid("instance").updateDimensions();
    if (tab === "mapping" && !npMapLoaded) npLoadMapping();
}

$(document).ready(function () {
    $(".dn-tab").on("click", function () { dnShowTab($(this).data("tab")); });

    // Number Format
    $(".np-pattern").on("change", npRefreshExamples);
    $("#btn_npSave").on("click", npSave);
    $("#npEffective").on("change input", npRefreshEffectiveHint);
    $("#npShowInactive").on("change", function () { npShowInactive = this.checked; npRender(); });
    $("#npRefresh").on("click", npLoad);

    // Format Library
    $("#fmRefresh").on("click", npLoad);
    $("#btn_fmNew").on("click", function () { fmOpen(null, false); });
    $("#btn_fmSave").on("click", fmSave);
    $("#fmTemplate").on("input", fmRefreshPreview);
    $(".fm-level").on("change", fmRefreshPreview);
    $("#fmTokens").on("click", "button", function () { fmInsertToken($(this).data("token")); });

    // Counters
    $("#ncSearch").on("input", ncApplyFilter);
    $("#ncClear").on("click", function () { $("#ncSearch").val(""); ncSystem = ""; ncRenderChips(); ncApplyFilter(); });
    $("#ncRefresh").on("click", ncLoad);
    $("#ncExport").on("click", function () { window.location = dnCfg.urls.countersExcel; });
    $("#ncLastNo").on("input change", ncRefreshPreview);
    $("#btn_ncSave").on("click", ncSave);

    // Number Mapping
    $("#btn_npMapShow").on("click", npLoadMapping);
    $("#btn_npMapExcel").on("click", function () { window.location = dnCfg.urls.mappingExcel + "?" + $.param(npMapParams()); });

    npLoad();
    var tab = "format";
    try { tab = localStorage.getItem(DN_TAB_KEY) || "format"; } catch (e) { }
    dnShowTab(["format", "library", "counters", "mapping"].indexOf(tab) >= 0 ? tab : "format");
});
