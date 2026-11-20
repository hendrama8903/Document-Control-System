// Master Data > Appointment (Management System P4, 2026-11-20).
// Server values come from appointmentConfig in Views/Appointment/Index.cshtml.
var apCfg = appointmentConfig;
var apEditing = null;   // the row being edited; null = new

var AP_STATE = { CURRENT: { text: "Current", cls: "on" }, UPCOMING: { text: "Upcoming", cls: "soon" }, ENDED: { text: "Ended", cls: "off" } };

function apInitials(name) {
    var parts = String(name || "?").trim().split(/\s+/);
    return ((parts[0] || "?").charAt(0) + (parts.length > 1 ? parts[parts.length - 1].charAt(0) : "")).toUpperCase();
}
function apTitleCase(name) {
    return String(name || "").toLowerCase().replace(/(^|[\s.'-])([a-z])/g, function (m, p, c) { return p + c.toUpperCase(); });
}
function apDate(value) { return value ? moment(value).format("DD MMM YYYY") : ""; }
function apIsoDate(value) { return value ? moment(value).format("YYYY-MM-DD") : ""; }

$(document).ready(function () {
    var store = new DevExpress.data.CustomStore({
        key: "Id",
        loadMode: "raw",
        load: function () {
            var d = $.Deferred();
            $.ajax({ type: "POST", url: apCfg.urls.search, dataType: "json" })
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

    $("#datagrid").dxDataGrid(dmsGridOptions({
        dataSource: store,
        height: computeGridHeight(),
        wordWrapEnabled: true,
        noDataText: "No appointment yet. Add the holders of Ketua P2K3 and Sekretaris P2K3.",
        grouping: { autoExpandAll: true },
        columns: [
            { dataField: "PositionName", caption: "Role", groupIndex: 0 },
            {
                dataField: "FullName", caption: "Appointed Person", minWidth: 220,
                cellTemplate: function (c, o) {
                    var $p = $("<span class='ap-person'>").attr("title", o.data.Username).appendTo(c);
                    $("<span class='ms-avatar sm'>").text(apInitials(o.value)).appendTo($p);
                    $("<span>").text(apTitleCase(o.value)).appendTo($p);
                }
            },
            { dataField: "DecreeNo", caption: "Decree No. (SK)", minWidth: 160, cellTemplate: function (c, o) { c.text(o.value || "-"); } },
            { dataField: "ValidFrom", caption: "Valid From", dataType: "date", width: 120, cellTemplate: function (c, o) { c.text(apDate(o.value)); } },
            {
                dataField: "ValidTo", caption: "Valid To", dataType: "date", width: 120,
                cellTemplate: function (c, o) { if (o.value) c.text(apDate(o.value)); else $("<span class='ms-muted'>").text("Open").appendTo(c); }
            },
            {
                dataField: "State", caption: "Status", width: 110, alignment: "center",
                cellTemplate: function (c, o) {
                    var s = AP_STATE[o.value] || AP_STATE.ENDED;
                    $("<span class='ms-state'>").addClass(s.cls).text(s.text).appendTo(c);
                }
            },
            { dataField: "Remark", caption: "Remark", minWidth: 140, visible: false },
            {
                caption: "", width: 90, alignment: "center", allowSorting: false, visible: apCfg.canEdit || apCfg.canDelete,
                cellTemplate: function (c, o) {
                    if (apCfg.canEdit) {
                        $("<button type='button' class='dp-icon-btn' title='Edit'><i class='fa fa-pencil'></i></button>")
                            .on("click", function () { apOpen(o.data); }).appendTo(c);
                    }
                    if (apCfg.canDelete) {
                        $("<button type='button' class='dp-icon-btn' title='Remove'><i class='fa fa-trash'></i></button>")
                            .on("click", function () { apRemove(o.data); }).appendTo(c);
                    }
                }
            }
        ]
    }));

    $("#btn_refresh").on("click", function () { $("#datagrid").dxDataGrid("instance").refresh(); });
    $("#btn_add").on("click", function () { apOpen(null); });
    $("#btn_save").on("click", apSave);

    $.getJSON(apCfg.urls.options).done(function (result) {
        if (!result || result.status !== true) return;
        var $pos = $("#apPosition").empty();
        $("<option>").val("").appendTo($pos);
        (result.positions || []).forEach(function (p) { $("<option>").val(p.id).text(p.name).appendTo($pos); });
        $pos.select2({ placeholder: "- Choose -", dropdownParent: $("#modalApForm"), width: "100%", minimumResultsForSearch: Infinity });

        var users = (result.users || []).map(function (u) {
            return { id: u.username, text: (u.name || u.username) + " " + u.username, name: u.name || u.username, username: u.username };
        });
        $("#apUser").empty().append($("<option>").val("")).select2({
            data: users,
            placeholder: "Search by name or username…",
            dropdownParent: $("#modalApForm"),
            width: "100%",
            allowClear: true,
            templateResult: function (item) {
                if (item.loading || !item.id) return item.text;
                var $row = $("<div class='ap-opt'>");
                $("<span class='ms-avatar'>").text(apInitials(item.name)).appendTo($row);
                var $t = $("<span class='ap-opt-text'>").appendTo($row);
                $("<span class='ap-opt-name'>").text(apTitleCase(item.name)).appendTo($t);
                $("<span class='ap-opt-user'>").text(item.username).appendTo($t);
                return $row;
            },
            templateSelection: function (item) {
                if (!item.id) return item.text;
                return $("<span>").text(apTitleCase(item.name || item.text) + " (" + (item.username || item.id) + ")");
            }
        });
    });
});

function apOpen(row) {
    apEditing = row;
    $("#apFormTitle").text(row ? "Edit Appointment" : "New Appointment");
    $("#apPosition").val(row ? String(row.PositionId) : "").trigger("change");
    $("#apUser").val(row ? row.Username : "").trigger("change");
    $("#apDecree").val(row ? (row.DecreeNo || "") : "");
    $("#apFrom").val(row ? apIsoDate(row.ValidFrom) : moment().format("YYYY-MM-DD"));
    $("#apTo").val(row ? apIsoDate(row.ValidTo) : "");
    $("#apRemark").val(row ? (row.Remark || "") : "");
    $("#modalApForm").modal("show");
}

function apSave() {
    var data = {
        Id: apEditing ? apEditing.Id : 0,
        PositionId: parseInt($("#apPosition").val(), 10) || 0,
        Username: $("#apUser").val(),
        DecreeNo: $("#apDecree").val(),
        ValidFrom: $("#apFrom").val(),
        ValidTo: $("#apTo").val(),
        Remark: $("#apRemark").val()
    };
    if (!data.PositionId || !data.Username || !data.ValidFrom) { showErrorMesgGrowl("Role, Appointed Person and Valid From are required."); return; }
    var $btn = $("#btn_save").prop("disabled", true);
    $.ajax({ type: "POST", url: apCfg.urls.save, data: data, dataType: "json" })
        .done(function (result) {
            if (result && result.status === true) {
                showSuccessMesgGrowl(result.message);
                $("#modalApForm").modal("hide");
                $("#datagrid").dxDataGrid("instance").refresh();
            } else {
                showErrorMesgGrowl((result && result.message) || "Could not save.");
            }
        })
        .fail(function () { showErrorMesgGrowl("Could not save."); })
        .always(function () { $btn.prop("disabled", false); });
}

function apRemove(row) {
    var label = $("<div>").text(apTitleCase(row.FullName) + " as " + row.PositionName).html();
    showDangerConfirm("Remove the appointment of <b>" + label + "</b>? Documents submitted from now on will not go to this person for this role. Approvals already made keep their approver.",
        function () {
            $.ajax({ type: "POST", url: apCfg.urls.remove, data: { id: row.Id }, dataType: "json" })
                .done(function (result) {
                    if (result && result.status === true) {
                        showSuccessMesgGrowl(result.message);
                        $("#datagrid").dxDataGrid("instance").refresh();
                    } else {
                        showErrorMesgGrowl((result && result.message) || "Could not remove.");
                    }
                });
        }, "Remove");
}
