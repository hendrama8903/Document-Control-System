// Master Data > Management System (IMS tahap 1, 2026-11-19).
// Server values come from managementSystemConfig in Views/ManagementSystem/Index.cshtml.
var msCfg = managementSystemConfig;
var msEditing = null;   // the row being edited; null = new

// Number format per level - shown read-only here; set in Document Numbering (P5 2026-11-21). P9 (2026-11-26):
// a format is a template ({COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}); the example fills it with sample codes.
var MS_LEVEL_DOC = ["PDM", "PRO", "SOP", "FR"];   // a typical category per level, for the example

function msTemplateExample(template, level, numberCode) {
    var year = String(new Date().getFullYear());
    var values = {
        COMPANY: "HMMI", CATEGORY: MS_LEVEL_DOC[level - 1], SYSTEM: numberCode || "???", YEAR: year, YY: year.slice(-2),
        MONTH: ("0" + (new Date().getMonth() + 1)).slice(-2), PROCESS: "PD", DIVISION: "QCD", DEPARTMENT: "PQA", SECTION: "01", PARENT: "PRO-001"
    };
    return String(template || "").replace(/\{([A-Z]+)(?::(\d+))?\}/g, function (m, token, digits) {
        if (token === "SEQ") return ("0000000" + "1").slice(-(digits ? parseInt(digits, 10) : 3));
        return values.hasOwnProperty(token) ? values[token] : m;
    });
}

// ---- people pickers (Creators / Document Control) ----
function msInitials(name) {
    var parts = String(name || "?").trim().split(/\s+/);
    return ((parts[0] || "?").charAt(0) + (parts.length > 1 ? parts[parts.length - 1].charAt(0) : "")).toUpperCase();
}
function msTitleCase(name) {
    return String(name || "").toLowerCase().replace(/(^|[\s.'-])([a-z])/g, function (m, p, c) { return p + c.toUpperCase(); });
}
// a row in the list: initials, name, username
function msPersonOption(item) {
    if (item.loading || !item.id) return item.text;
    var name = item.name || item.text;
    var $row = $("<div class='ms-opt'>");
    $("<span class='ms-avatar'>").text(msInitials(name)).appendTo($row);
    var $txt = $("<span class='ms-opt-text'>").appendTo($row);
    $("<span class='ms-opt-name'>").text(msTitleCase(name)).appendTo($txt);
    $("<span class='ms-opt-user'>").text(item.username || item.id).appendTo($txt);
    return $row;
}
// a chosen person: initials and name; the username is the tooltip
function msPersonChip(item) {
    if (!item.id) return item.text;
    var name = item.name || item.text;
    var $chip = $("<span class='ms-chip'>").attr("title", msTitleCase(name) + " (" + (item.username || item.id) + ")");
    $("<span class='ms-avatar sm'>").text(msInitials(name)).appendTo($chip);
    $("<span class='ms-chip-name'>").text(msTitleCase(name)).appendTo($chip);
    return $chip;
}
function msRefreshCounts() {
    [["#msCreators", "#msCreatorsCount", "None"], ["#msCreatorDepts", "#msCreatorDeptsCount", "None"], ["#msControllers", "#msControllersCount", "Not listed"]].forEach(function (x) {
        var n = ($(x[0]).val() || []).length;
        $(x[1]).text(n ? n + " selected" : x[2]).toggleClass("is-empty", !n);
    });
}

$(document).ready(function () {
    var store = new DevExpress.data.CustomStore({
        key: "Code",
        loadMode: "raw",
        load: function () {
            var d = $.Deferred();
            $.ajax({ type: "POST", url: msCfg.urls.search, dataType: "json" })
                .done(function (result) {
                    if (!result || result.status !== true) {
                        showErrorMesgGrowl((result && result.message) || "The list could not be loaded.");
                        d.resolve([]);
                        return;
                    }
                    d.resolve(result.data || []);
                })
                .fail(function () { d.reject("Data loading error"); });
            return d.promise();
        }
    });

    var people = function (c, list) {
        if (!list || !list.length) { $("<span class='ms-muted'>").text("Everyone").appendTo(c); return; }
        list.forEach(function (p) { $("<span class='ms-person'>").attr("title", p.username).text(p.name || p.username).appendTo(c); });
    };

    $("#datagrid").dxDataGrid(dmsGridOptions({
        dataSource: store,
        height: computeGridHeight(),
        wordWrapEnabled: true,
        noDataText: "No management system.",
        // one row at a time, like the other master pages: select it, then Edit / Deactivate / Delete
        selection: { mode: "single", showCheckBoxesMode: "always" },
        onSelectionChanged: msUpdateButtons,
        onRowPrepared: function (e) { if (e.rowType === "data" && !e.data.Active) e.rowElement.addClass("ms-row-inactive"); },
        columns: [
            { dataField: "Code", caption: "Code", width: 90, cellTemplate: function (c, o) { $("<span class='ms-code'>").text(o.value).appendTo(c); } },
            {
                dataField: "Name", caption: "Name", minWidth: 220,
                cellTemplate: function (c, o) {
                    c.text(o.value || "");
                    if (o.data.Standard) $("<div class='ms-muted'>").text(o.data.Standard).appendTo(c);
                }
            },
            {
                dataField: "NumberCode", caption: "Numbering", width: 250, allowSorting: false,
                cellTemplate: function (c, o) {
                    var $box = $("<div class='ms-levels'>").appendTo(c);
                    (o.data.Patterns || []).forEach(function (p, i) {
                        var $line = $("<div>").appendTo($box);
                        $("<b>").text("L" + (i + 1)).appendTo($line);
                        var tpl = (o.data.Templates || [])[i];
                        $("<span class='ms-num'>").attr("title", p + (tpl ? ": " + tpl : "")).text(msTemplateExample(tpl, i + 1, o.value)).appendTo($line);
                    });
                }
            },
            {
                caption: "Creators", minWidth: 220, allowSorting: false,
                cellTemplate: function (c, o) {
                    var depts = o.data.CreatorDepts || [], named = o.data.Creators || [];
                    if (!depts.length && !named.length) { $("<span class='ms-muted'>").text("Everyone").appendTo(c); return; }
                    depts.forEach(function (d) { $("<span class='ms-person'>").attr("title", d.name).text(d.code + " dept.").appendTo(c); });
                    if (named.length) people(c, named);
                }
            },
            {
                caption: "Document Control", minWidth: 180, allowSorting: false, visible: msCfg.controlPerSystem,
                cellTemplate: function (c, o) {
                    if (!o.data.Controllers || !o.data.Controllers.length) $("<span class='ms-muted'>").text("-").appendTo(c);
                    else people(c, o.data.Controllers);
                }
            },
            { dataField: "Documents", caption: "Documents", width: 100, alignment: "center" },
            {
                dataField: "Active", caption: "Status", width: 110, alignment: "center",
                cellTemplate: function (c, o) { $("<span class='ms-state'>").addClass(o.value ? "on" : "off").text(o.value ? "Active" : "Inactive").appendTo(c); }
            },
            {
                caption: "Action", width: 80, alignment: "center", allowSorting: false, visible: msCfg.canEdit || msCfg.canDelete,
                cellTemplate: function (c, o) {
                    $("<button>").attr({ type: "button", title: "More actions" }).addClass("dp-act-kebab")
                        .html('<i class="fa fa-ellipsis-v"></i>')
                        .on("click", function (e) { e.stopPropagation(); msRowMenu($(this), o.data); })
                        .appendTo(c);
                }
            }
        ]
    }));

    $("#btn_edit").on("click", function () { var r = msSelected(); if (r) msOpen(r); });
    $("#btn_delete").on("click", function () { var r = msSelected(); if (r) msToggleActive(r); });
    $("#btn_remove").on("click", function () { var r = msSelected(); if (r) msRemove(r); });

    $("#btn_refresh").on("click", function () { $("#datagrid").dxDataGrid("instance").refresh(); });
    $("#btn_add").on("click", function () { msOpen(null); });
    $("#btn_save").on("click", msSave);
    $("#msCode, #msNumberCode").on("input", function () { this.value = this.value.toUpperCase().replace(/[^A-Z0-9]/g, ""); });

    $.getJSON(msCfg.urls.users).done(function (result) {
        // text = what the search matches (name and username); name / username are shown apart
        var options = ((result && result.data) || []).map(function (u) {
            return { id: u.username, text: (u.name || u.username) + " " + u.username, name: u.name || u.username, username: u.username };
        });
        ["#msCreators", "#msControllers"].forEach(function (id) {
            $(id).select2({
                data: options,
                placeholder: "Search by name or username…",
                dropdownParent: $("#modalMsForm"),
                width: "100%",
                closeOnSelect: false,   // pick several people in one go
                templateResult: msPersonOption,
                templateSelection: msPersonChip
            }).on("change", msRefreshCounts);
        });
        msRefreshCounts();
    });

    $.getJSON(msCfg.urls.departments).done(function (result) {
        if (!result || result.status !== true) return;
        $("#msCreatorDepts").select2({
            data: (result.departments || []).map(function (d) { return { id: d.id, text: d.code + " - " + d.name + (d.division ? " (" + d.division + ")" : "") }; }),
            placeholder: "Search by department code or name…",
            dropdownParent: $("#modalMsForm"),
            width: "100%",
            closeOnSelect: false
        }).on("change", msRefreshCounts);
    });
});

function msOpen(row) {
    msEditing = row;
    $("#msFormTitle").text(row ? "Edit " + row.Code : "New Management System");
    $("#msCode").val(row ? row.Code : "").prop("disabled", !!row);
    $("#msName").val(row ? row.Name : "");
    $("#msStandard").val(row ? (row.Standard || "") : "");
    $("#msNumberCode").val(row ? (row.NumberCode || "") : "").prop("disabled", !!(row && row.Documents > 0));
    $("#msNumberLock").toggle(!!(row && row.Documents > 0));
    $("#msSortNo").val(row ? row.SortNo : 0);
    $("#msCreators").val(row ? row.Creators.map(function (p) { return p.username; }) : []).trigger("change");
    $("#msCreatorDepts").val(row ? (row.CreatorDepts || []).map(function (d) { return String(d.id); }) : []).trigger("change");
    $("#msControllers").val(row ? row.Controllers.map(function (p) { return p.username; }) : []).trigger("change");
    $("#modalMsForm").modal("show");
}

function msSave() {
    var data = {
        IsNew: !msEditing,
        Code: $("#msCode").val(),
        Name: $("#msName").val(),
        Standard: $("#msStandard").val(),
        NumberCode: $("#msNumberCode").val(),
        SortNo: parseInt($("#msSortNo").val(), 10) || 0,
        Creators: $("#msCreators").val() || [],
        Controllers: $("#msControllers").val() || [],
        CreatorDepts: $("#msCreatorDepts").val() || []
    };
    if (!data.Code || !data.Name) { showErrorMesgGrowl("Code and Name are required."); return; }
    var $btn = $("#btn_save").prop("disabled", true);
    $.ajax({ type: "POST", url: msCfg.urls.save, data: data, dataType: "json" })
        .done(function (result) {
            if (result && result.status === true) {
                showSuccessMesgGrowl(result.message);
                $("#modalMsForm").modal("hide");
                $("#datagrid").dxDataGrid("instance").refresh();
            } else {
                showErrorMesgGrowl((result && result.message) || "Could not save.");
            }
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { $btn.prop("disabled", false); });
}

// ---- toolbar and row actions, like the other master pages (2026-11-21) ----
function msSelected() {
    var rows = $("#datagrid").dxDataGrid("instance").getSelectedRowsData();
    return rows.length ? rows[0] : null;
}

function msUpdateButtons() {
    var r = msSelected();
    $("#btn_edit").prop("disabled", !r);
    $("#btn_delete").prop("disabled", !r).find("span").text(r && !r.Active ? "Activate" : "Deactivate");
    $("#btn_remove").prop("disabled", !r || r.IsUsed);
}

function msRowMenu($btn, row) {
    var $menu = buildRowActionMenu();
    $menu.empty();
    var grid = $("#datagrid").dxDataGrid("instance");
    if (msCfg.canEdit) {
        $menu.append(menuItem("dp-menu-edit", "fa-pencil-square-o", "Edit", function () { grid.selectRows([row.Code], false); msOpen(row); }));
    }
    if (msCfg.canDelete) {
        $menu.append('<li class="divider"></li>');
        $menu.append(menuItem("dp-menu-edit", "fa-power-off", row.Active ? "Deactivate" : "Activate", function () { grid.selectRows([row.Code], false); msToggleActive(row); }));
        if (!row.IsUsed) {
            $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete", function () { grid.selectRows([row.Code], false); msRemove(row); }));
        }
    }
    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() }).show();
}

function msPost(url, data) {
    popUpProgressShow();
    $.ajax({ type: "POST", url: url, data: data, dataType: "json" })
        .done(function (r) {
            if (r && r.status === true) {
                showSuccessMesgGrowl(r.message);
                $("#datagrid").dxDataGrid("instance").refresh();
                $("#datagrid").dxDataGrid("instance").clearSelection();
            } else {
                showErrorMesgGrowl((r && r.message) || "Could not save.");
            }
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { popUpProgressHide(); });
}

function msToggleActive(row) {
    var code = $("<div>").text(row.Code).html();
    if (row.Active) {
        showWarningConfirm("Deactivate <b>" + code + "</b>? It takes no new documents; its documents, categories and workflows stay, and it can be activated again.",
            function () { msPost(msCfg.urls.setActive, { code: row.Code, active: false }); }, "Deactivate");
    } else {
        showConfirmMesg("Activate <b>" + code + "</b>? It takes new documents from now on - check that its categories, approval workflows and creators are set.",
            function () { msPost(msCfg.urls.setActive, { code: row.Code, active: true }); }, "Confirmation");
    }
}

function msRemove(row) {
    if (row.IsUsed) { showErrorMesgGrowl(row.Code + " has documents or categories: deactivate it instead."); return; }
    showDangerConfirm("Delete <b>" + $("<div>").text(row.Code).html() + "</b>? It has no documents and no categories. This cannot be undone.",
        function () { msPost(msCfg.urls.remove, { code: row.Code }); }, "Delete");
}
