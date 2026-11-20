// Master Data > Management System (IMS tahap 1, 2026-11-19).
// Server values come from managementSystemConfig in Views/ManagementSystem/Index.cshtml.
var msCfg = managementSystemConfig;
var msEditing = null;   // the row being edited; null = new

// Number pattern per level (P2, 2026-11-20) - the same lists ManagementSystemController allows
// short enough to read whole in the select; the example beside it shows the full number
var MS_PATTERN_LABEL = {
    COMPANY_YEAR: "Company + year",
    COMPANY_PROCESS: "Company + process",
    COMPANY_SYSTEM: "Company + system code",
    DEPARTMENT: "Department based",
    PARENT: "Under a parent document"
};
var MS_LEVEL_PATTERNS = [
    ["COMPANY_YEAR", "COMPANY_SYSTEM"],
    ["COMPANY_PROCESS", "COMPANY_SYSTEM"],
    ["DEPARTMENT", "COMPANY_SYSTEM"],
    ["DEPARTMENT", "COMPANY_SYSTEM", "PARENT"]
];
var MS_QMS_PATTERNS = ["COMPANY_YEAR", "COMPANY_PROCESS", "DEPARTMENT", "DEPARTMENT"];
var MS_LEVEL_DOC = ["PDM", "PRO", "SOP", "FR"];   // a typical category per level, for the example

// what a number of this pattern looks like
function msPatternExample(pattern, level, numberCode) {
    var doc = MS_LEVEL_DOC[level - 1], num = numberCode || "???";
    switch (pattern) {
        case "COMPANY_YEAR": return "HMMI/" + doc + "/" + new Date().getFullYear() + "/001";
        case "COMPANY_PROCESS": return "HMMI/" + doc + "/<process>/001";
        case "COMPANY_SYSTEM": return "HMMI/" + doc + "/" + num + "/001";
        case "DEPARTMENT": return "<div>/" + doc + "-<dept>-<sec>/001";
        case "PARENT": return "HMMI/" + doc + "/" + num + "/PRO-001/001";
    }
    return "";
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
    [["#msCreators", "#msCreatorsCount", "Everyone"], ["#msControllers", "#msControllersCount", "Not listed"]].forEach(function (x) {
        var n = ($(x[0]).val() || []).length;
        $(x[1]).text(n ? n + " selected" : x[2]).toggleClass("is-empty", !n);
    });
}

function msRefreshExamples() {
    var num = $("#msNumberCode").val();
    for (var level = 1; level <= 4; level++) {
        var text = msPatternExample($("#msPattern" + level).val(), level, num);
        $("#msPatternExample" + level).text(text).attr("title", text);
    }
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
                        $("<span class='ms-num'>").attr("title", MS_PATTERN_LABEL[p] || p).text(msPatternExample(p, i + 1, o.value)).appendTo($line);
                    });
                }
            },
            { caption: "Creators", minWidth: 180, allowSorting: false, cellTemplate: function (c, o) { people(c, o.data.Creators); } },
            {
                caption: "Document Control", minWidth: 180, allowSorting: false,
                cellTemplate: function (c, o) {
                    if (!o.data.Controllers || !o.data.Controllers.length) $("<span class='ms-muted'>").text("-").appendTo(c);
                    else people(c, o.data.Controllers);
                }
            },
            { dataField: "Documents", caption: "Documents", width: 100, alignment: "center" },
            {
                dataField: "Active", caption: "Status", width: 110, alignment: "center",
                cellTemplate: function (c, o) { $("<span class='ms-state'>").addClass(o.value ? "on" : "off").text(o.value ? "Active" : "Archived").appendTo(c); }
            },
            {
                caption: "", width: 70, alignment: "center", visible: msCfg.canEdit, allowSorting: false,
                cellTemplate: function (c, o) {
                    $("<button type='button' class='dp-icon-btn' title='Edit'><i class='fa fa-pencil'></i></button>")
                        .on("click", function () { msOpen(o.data); }).appendTo(c);
                }
            }
        ]
    }));

    $("#btn_refresh").on("click", function () { $("#datagrid").dxDataGrid("instance").refresh(); });
    $("#btn_add").on("click", function () { msOpen(null); });
    $("#btn_save").on("click", msSave);
    $("#msCode, #msNumberCode").on("input", function () { this.value = this.value.toUpperCase().replace(/[^A-Z0-9]/g, ""); });

    MS_LEVEL_PATTERNS.forEach(function (list, i) {
        var $sel = $("#msPattern" + (i + 1));
        list.forEach(function (p) { $("<option>").val(p).text(MS_PATTERN_LABEL[p]).appendTo($sel); });
    });
    $(".ms-pattern").on("change", msRefreshExamples);
    $("#msNumberCode").on("input", msRefreshExamples);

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
    $("#msActive").prop("checked", row ? row.Active : true);
    var patterns = (row && row.Patterns) || MS_QMS_PATTERNS;
    for (var level = 1; level <= 4; level++) $("#msPattern" + level).val(patterns[level - 1] || MS_QMS_PATTERNS[level - 1]);
    msRefreshExamples();
    $("#msCreators").val(row ? row.Creators.map(function (p) { return p.username; }) : []).trigger("change");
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
        Active: $("#msActive").is(":checked"),
        Patterns: [1, 2, 3, 4].map(function (l) { return $("#msPattern" + l).val(); }),
        Creators: $("#msCreators").val() || [],
        Controllers: $("#msControllers").val() || []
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
