// Approval Workflow Setup. Server values come from workflowDocConfig in _Javascript.cshtml.
// Simplified 2026-12-14 (SQL/WorkflowSimplify_Migration_20261214.sql): no creator level - step 1 of
// every workflow is the creator; one workflow serves one or more categories of its level (none =
// the default of the level); steps at or below the creator's level are skipped and, when none is
// left, the approval goes up to the next position above the creator (fn_WorkflowDoc_Steps).
var gCanEdit = workflowDocConfig.canEdit;
var gCanDelete = workflowDocConfig.canDelete;
var gCanAdd = workflowDocConfig.canAdd;

var WFD_LABELS = ["Diperiksa Oleh", "Disetujui Oleh", "Dibuat Oleh"];

function wfdEsc(s) { return $("<div>").text(s == null ? "" : s).html(); }

function updateActionButtons() {
    var row = getSelectedRowData();
    var selected = row != null;

    $("#btn_edit").prop("disabled", !selected);
    $("#btn_delete").prop("disabled", !selected);
    $("#btn_duplicate").prop("disabled", !selected);
    $("#btn_toggle_active").prop("disabled", !selected);
    $("#btn_toggle_active span").text(selected && row.IS_ACTIVE === false ? "Activate" : "Deactivate");
}

function wfRenderStats(data) {
    var total = data.length;
    var levels = new Set(data.map(function (r) { return r.DOCUMENT_LEVEL; })).size;
    var steps = data.reduce(function (sum, r) { return sum + (parseInt(r.WORKFLOW_SEQ) || 0); }, 0);

    var lastUpdated = null;
    data.forEach(function (r) {
        var dt = r.CHANGED_DT || r.CREATED_DT;
        if (dt != null && (lastUpdated == null || moment(dt).isAfter(lastUpdated))) {
            lastUpdated = dt;
        }
    });

    $("#wfStatTotal").text(total);
    $("#wfStatLevels").text(levels);
    $("#wfStatSteps").text(steps);
    $("#wfStatLastUpdated").html(lastUpdated != null
        ? moment(lastUpdated).format("DD MMM YYYY") + "<br><span style='font-size:11px;font-weight:600;color:#66788A;'>" + moment(lastUpdated).format("HH:mm") + "</span>"
        : "-");
}

$(document).ready(function () {
    $("#btn_add").prop("disabled", false);
    $("#btn_edit").prop("disabled", true);
    $("#btn_delete").prop("disabled", true);
    $("#btn_duplicate").prop("disabled", true);
    $("#btn_toggle_active").prop("disabled", true);

    var gridStore = new DevExpress.data.CustomStore({
        key: "WORKFLOW_DOC_ID",
        loadMode: "raw",
        load: function () {
            var d = $.Deferred();

            $.ajax({
                type: "POST",
                url: workflowDocConfig.urls.search,
                data: {
                    draw: 1,
                    start: 0,
                    length: 100000,
                    initialMode: false
                }
            }).done(function (result) {
                var data = result.data == "" ? [] : result.data;
                wfRenderStats(data);
                d.resolve(data);
            }).fail(function () {
                d.reject("Data loading error");
            });

            return d.promise();
        }
    });

    $("#datagrid").dxDataGrid(dmsGridOptions({
        dataSource: gridStore,
        height: computeGridHeight(),
        filterRow: { visible: false, applyFilter: "auto" },
        searchPanel: { visible: false, highlightCaseSensitive: false },
        wordWrapEnabled: true,
        selection: {
            mode: "multiple",
            showCheckBoxesMode: "always",
            allowSelectAll: false
        },
        onSelectionChanged: function (e) {
            if (dmsKeepOneSelected(e)) return;
            updateActionButtons();
        },
        onRowPrepared: function (e) {
            if (e.rowType === "data" && e.data.IS_ACTIVE === false) {
                e.rowElement.addClass("wf-row-inactive");
            }
        },
        columns: [
            { type: "selection", width: 40, fixed: true, fixedPosition: "left" },
            {
                caption: "No",
                width: 50,
                alignment: "center",
                allowHiding: false,
                allowFiltering: false,
                fixed: true,
                fixedPosition: "left",
                cellTemplate: function (container, options) {
                    var pageIndex = options.component.pageIndex();
                    var pageSize = options.component.pageSize();
                    container.text(pageIndex * pageSize + options.row.rowIndex + 1);
                }
            },
            { dataField: "WORKFLOW_NAME", caption: "Workflow Name", fixed: true, fixedPosition: "left" },
            { dataField: "DOCUMENT_LEVEL", caption: "Level", alignment: "center" },
            {
                // empty = the default of its level (categories without a workflow of their own)
                dataField: "CATEGORY_CODES",
                caption: "Document Categories",
                calculateCellValue: function (r) { return r.CATEGORY_CODES || "Default (other categories of this level)"; }
            },
            {
                dataField: "POSITION_NAME",
                caption: "Approval Steps",
                cellTemplate: function (container, options) {
                    container.text(options.data.POSITION_NAME || "");
                    if ((options.data.POSITION_NAME || "").indexOf("*") >= 0) {
                        container.attr("title", "* = mandatory approver");
                    }
                }
            },
            {
                caption: "Status",
                alignment: "center",
                calculateCellValue: function (rowData) { return rowData.IS_ACTIVE === false ? "Inactive" : "Active"; },
                cellTemplate: function (container, options) {
                    $("<span>").addClass(options.value === "Active" ? "wf-status-active" : "wf-status-inactive").text(options.value).appendTo(container);
                }
            },
            { dataField: "CREATED_BY", caption: "Created By", visible: false },
            {
                dataField: "CREATED_DT",
                caption: "Created Date",
                alignment: "right",
                visible: false,
                cellTemplate: function (container, options) {
                    var value = options.data.CREATED_DT;
                    container.text(value != null ? moment(value).format("DD-MM-YYYY") : "");
                }
            },
            { dataField: "CHANGED_BY", caption: "Changed By", visible: false },
            {
                dataField: "CHANGED_DT",
                caption: "Changed Date",
                alignment: "right",
                visible: false,
                cellTemplate: function (container, options) {
                    var value = options.data.CHANGED_DT;
                    container.text(value != null ? moment(value).format("DD-MM-YYYY") : "");
                }
            },
            {
                caption: "Action",
                alignment: "center",
                width: 70,
                allowHiding: false,
                allowFiltering: false,
                fixed: true,
                fixedPosition: "right",
                cellTemplate: function (container, options) {
                    var row = options.data;

                    $("<button>")
                        .attr({ type: "button", title: "More actions" })
                        .addClass("dp-act-kebab")
                        .html('<i class="fa fa-ellipsis-v"></i>')
                        .on("click", function (e) {
                            e.stopPropagation();
                            openRowActionMenu($(this), row);
                        })
                        .appendTo(container);
                }
            }
        ]
    }));

    bindGridToolbar("columns filters reset refresh resize");

    $('body').tooltip({ selector: '[data-toggle="tooltip"]' });
});

function openRowActionMenu($btn, row) {
    var $menu = buildRowActionMenu();
    $menu.empty();
    var grid = $("#datagrid").dxDataGrid("instance");

    if (gCanEdit) {
        $menu.append(menuItem("dp-menu-edit", "fa-pencil-square-o", "Edit", function () {
            grid.selectRows([row.WORKFLOW_DOC_ID], false);
            onEditPrepare();
        }));
    }

    if (gCanAdd) {
        $menu.append(menuItem("dp-menu-edit", "fa-files-o", "Duplicate", function () {
            onDuplicatePrepare(row);
        }));
    }

    if (gCanEdit) {
        $menu.append(menuItem("dp-menu-edit", "fa-power-off", row.IS_ACTIVE === false ? "Activate" : "Deactivate", function () {
            onToggleActivePrepare(row);
        }));
    }

    if (gCanDelete) {
        $menu.append('<li class="divider"></li>');
        $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete", function () {
            grid.selectRows([row.WORKFLOW_DOC_ID], false);
            onDeletePrepare();
        }));
    }

    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() })
        .show();
}

// ======================================================================
// Form
// ======================================================================
var gScreenMode = null;
var gId = null;
var gPositions = [];      // [{ id, name, level }] active positions (WorkflowDoc/GetPositions)
var detailData = [];      // approval steps after the creator: { POSITION_ID, POSITION_NAME, LABEL, IS_MANDATORY }

function wfdPosition(id) {
    return gPositions.filter(function (p) { return String(p.id) === String(id); })[0] || null;
}

function wfdLoadPositions() {
    return $.getJSON(workflowDocConfig.urls.getPositions).done(function (r) {
        gPositions = (r && r.status === true && r.data) || [];
        var $sel = $("#addEditPositionName2").empty().append(new Option("", "", false, false));
        gPositions.forEach(function (p) {
            $sel.append(new Option(p.name + (p.level != null ? " (level " + p.level + ")" : ""), p.id, false, false));
        });
        $sel.val("").trigger("change.select2");
    });
}

// The steps: the creator (fixed) then the approval steps, each with its label and Mandatory.
function renderDetail() {
    var $list = $("#wfdSteps").empty();
    $list.append(
        '<li class="wfd-step wfd-step-creator">' +
            '<span class="wfd-drag wfd-drag-off"><i class="fa fa-lock"></i></span>' +
            '<span class="wfd-level-badge">1</span>' +
            '<div class="wfd-step-main"><b>Creator</b><span>The person who submits the document</span></div>' +
            '<div class="wfd-step-label">Dibuat Oleh</div>' +
            '<div class="wfd-step-mand"></div><div class="wfd-step-act"></div>' +
        '</li>');

    detailData.forEach(function (d, i) {
        var p = wfdPosition(d.POSITION_ID);
        var labels = WFD_LABELS.slice();
        if (d.LABEL && labels.indexOf(d.LABEL) < 0) labels.push(d.LABEL);
        var options = labels.map(function (l) {
            return '<option value="' + wfdEsc(l) + '"' + (l === d.LABEL ? " selected" : "") + '>' + wfdEsc(l) + '</option>';
        }).join("");
        $list.append(
            '<li class="wfd-step" data-index="' + i + '">' +
                '<span class="wfd-drag" title="Drag to change the order"><i class="fa fa-bars"></i></span>' +
                '<span class="wfd-level-badge">' + (i + 2) + '</span>' +
                '<div class="wfd-step-main"><b>' + wfdEsc(d.POSITION_NAME || (p ? p.name : "?")) + '</b>' +
                    '<span>' + (p && p.level != null ? "Position level " + p.level : "") + '</span></div>' +
                '<div class="wfd-step-label"><select class="form-control input-sm wfd-label">' + options + '</select></div>' +
                '<label class="wfd-step-mand" title="If nobody holds this position for the document, it cannot be submitted. Unchecked steps are skipped instead.">' +
                    '<input type="checkbox" class="wfd-mandatory"' + (d.IS_MANDATORY ? " checked" : "") + ' /> Mandatory</label>' +
                '<div class="wfd-step-act"><button type="button" class="wfd-row-btn wfd-row-delete" title="Remove"><i class="fa fa-trash"></i></button></div>' +
            '</li>');
    });
    if (!detailData.length) {
        $list.append('<li class="wfd-step-empty">No approval step yet - choose a position below and click Add Step.</li>');
    }
}

// Drag & drop order: native HTML5 drag on the grip (2026-11-10).
var gDragIndex = null;

function bindDetailDragDrop() {
    var $list = $("#wfdSteps");

    $list.on("mousedown", ".wfd-step:not(.wfd-step-creator) .wfd-drag", function () {
        if (detailData.length > 1) $(this).closest("li").attr("draggable", "true");
    });
    $(document).on("mouseup", function () {
        $("#wfdSteps li[draggable]").removeAttr("draggable");
    });
    $list.on("dragstart", ".wfd-step[data-index]", function (e) {
        gDragIndex = parseInt($(this).data("index"), 10);
        e.originalEvent.dataTransfer.effectAllowed = "move";
        e.originalEvent.dataTransfer.setData("text/plain", String(gDragIndex));
        $(this).addClass("wfd-dragging");
    });
    $list.on("dragover", ".wfd-step[data-index]", function (e) {
        if (gDragIndex === null) return;
        e.preventDefault();
        var rect = this.getBoundingClientRect();
        var below = e.originalEvent.clientY > rect.top + rect.height / 2;
        $("#wfdSteps .wfd-step").removeClass("wfd-drop-above wfd-drop-below");
        $(this).addClass(below ? "wfd-drop-below" : "wfd-drop-above");
    });
    $list.on("drop", ".wfd-step[data-index]", function (e) {
        if (gDragIndex === null) return;
        e.preventDefault();
        var target = parseInt($(this).data("index"), 10);
        if ($(this).hasClass("wfd-drop-below")) target++;
        var from = gDragIndex;
        endDetailDrag();
        if (target > from) target--;
        if (target === from) return;
        var moved = detailData.splice(from, 1)[0];
        detailData.splice(target, 0, moved);
        renderDetail();
    });
    $list.on("dragend", ".wfd-step", endDetailDrag);
}

function endDetailDrag() {
    gDragIndex = null;
    $("#wfdSteps .wfd-step").removeClass("wfd-dragging wfd-drop-above wfd-drop-below").removeAttr("draggable");
}

// A new step goes last and becomes the "Disetujui Oleh" step; the step that was last moves to
// "Diperiksa Oleh". The labels can be changed per step.
function onAddDetail() {
    var id = $("#addEditPositionName2").val();
    var p = wfdPosition(id);
    if (!p) { showErrorMesgGrowl("Choose a position first."); return; }
    if (detailData.some(function (d) { return String(d.POSITION_ID) === String(id); })) {
        showErrorMesgGrowl(p.name + " is already in the steps.");
        return;
    }
    var last = detailData[detailData.length - 1];
    if (last && last.LABEL === "Disetujui Oleh") last.LABEL = "Diperiksa Oleh";
    detailData.push({ POSITION_ID: p.id, POSITION_NAME: p.name, LABEL: "Disetujui Oleh", IS_MANDATORY: true });
    $("#addEditPositionName2").val("").trigger("change");
    renderDetail();
}

function mapDetailRows(data) {
    return data.filter(function (d) { return d.IS_CREATOR !== true; }).map(function (d) {
        return { POSITION_ID: d.POSITION_ID, POSITION_NAME: d.POSITION_NAME, LABEL: d.LABEL, IS_MANDATORY: d.IS_MANDATORY === true };
    });
}

// The categories of the chosen level as checkboxes, code only (the name on hover) (2026-12-14);
// none ticked = the default workflow of that level. A category used by another active workflow
// has a link icon; ticking it moves it here (asked on Save, sp_Workflow_DocSetCategories @MOVE).
var gCatRequest = 0;

function wfdLoadCategories(level, selectedIds) {
    var $box = $("#wfdCats");
    var selected = (selectedIds || []).map(String);
    if (!level) {
        $box.html('<div class="wfd-cats-empty">Choose the Level first.</div>');
        wfdUpdateCatCount();
        return;
    }
    var req = ++gCatRequest;
    $box.html('<div class="wfd-cats-empty"><i class="fa fa-spinner fa-spin"></i> Loading…</div>');
    $.getJSON(workflowDocConfig.urls.getLevelCategories, { level: level, workflowId: gScreenMode == 'EDIT' ? gId : null })
        .done(function (r) {
            if (req !== gCatRequest) return;
            var list = (r && r.status === true && r.data) || [];
            if (!list.length) {
                $box.html('<div class="wfd-cats-empty">No category in Level ' + wfdEsc(level) + '.</div>');
                wfdUpdateCatCount();
                return;
            }
            $box.empty();
            list.forEach(function (c) {
                var id = String(c.DOCUMENT_ID), checked = selected.indexOf(id) >= 0;
                var other = c.USED_BY && !checked ? c.USED_BY : "";
                $('<label class="wfd-cat">')
                    .toggleClass("is-other", !!other)
                    .toggleClass("is-inactive", c.DELETE_FLAG == 1)
                    .attr("title", c.DOCUMENT_CODE + " - " + (c.DOCUMENT_NAME || "")
                        + (c.DELETE_FLAG == 1 ? " (inactive)" : "")
                        + (other ? "\nNow in workflow: " + other + " - ticking it moves it here" : ""))
                    .append($('<input type="checkbox" class="wfd-cat-cb">').val(id)
                        .attr("data-code", c.DOCUMENT_CODE).attr("data-other", other).prop("checked", checked))
                    .append($('<span class="wfd-cat-code">').text(c.DOCUMENT_CODE))
                    .append(other ? $('<i class="fa fa-link wfd-cat-link">') : null)
                    .appendTo($box);
            });
            wfdUpdateCatCount();
        })
        .fail(function () { $box.html('<div class="wfd-cats-empty">The categories could not be loaded.</div>'); });
}

function wfdSelectedCategories() {
    return $("#wfdCats .wfd-cat-cb:checked").map(function () { return this.value; }).get();
}

function wfdUpdateCatCount() {
    var n = wfdSelectedCategories().length;
    $("#wfdCatLegend").toggle($("#wfdCats .wfd-cat.is-other").length > 0);
    $("#wfdCats .wfd-cat").each(function () { $(this).toggleClass("is-checked", $(this).find("input").is(":checked")); });
    $("#wfdCatCount").text(!$("#wfdCats .wfd-cat").length ? "" : n ? n + " selected" : "none = default of this level");
}

// Peringatan dampak dari server, lalu konfirmasi sebelum perubahan dijalankan.
function confirmWithImpact(id, action, question, onYes) {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: workflowDocConfig.urls.getImpact,
        data: { id: id, action: action },
        success: function (result) {
            popUpProgressHide();
            if (result.status == true) {
                var lines = result.lines.concat([question]).map(function (line) { return $("<div>").text(line).html(); });
                var message = lines.join("<br><br>");
                if (action == "DELETE") {
                    showDangerConfirm(message, onYes, "Delete");
                } else if (result.warning) {
                    showWarningConfirm(message, onYes, "Deactivate");
                } else {
                    showConfirmMesg(message, onYes, "Confirmation");
                }
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function () {
            popUpProgressHide();
            showErrorMesgGrowl("Could not check the impact of this change.");
        }
    });
}

$(document).ready(function () {
    setLevelSelect2("addEditWorkflowDocLevel", workflowDocConfig.urls.systemValues, "Choose");
    $("#addEditPositionName2").select2({ placeholder: "- Choose a position to add -", allowClear: true, width: "100%" });
    wfdLoadPositions();

    $("#addEditWorkflowDocLevel").on("change", function () {
        if (gScreenMode == 'EDIT') return;
        wfdLoadCategories($(this).val(), []);
    });
    $("#wfdCats").on("change", ".wfd-cat-cb", wfdUpdateCatCount);

    $("#btn_add").on("click", function () { onAddPrepare(); });
    $("#btn_edit").on("click", function () { onEditPrepare(); });
    $("#btn_delete").on("click", function () { onDeletePrepare(); });
    $("#btn_duplicate").on("click", function () { onDuplicatePrepare(getSelectedRowData()); });
    $("#btn_toggle_active").on("click", function () { onToggleActivePrepare(getSelectedRowData()); });
    $("#btn_save").on("click", function () { confirmAddEditData(); });
    $("#btn_add_detail").on("click", onAddDetail);

    $("#wfdSteps").on("change", ".wfd-label", function () {
        detailData[$(this).closest("li").data("index")].LABEL = $(this).val();
    });
    $("#wfdSteps").on("change", ".wfd-mandatory", function () {
        detailData[$(this).closest("li").data("index")].IS_MANDATORY = $(this).is(":checked");
    });
    $("#wfdSteps").on("click", ".wfd-row-delete", function () {
        detailData.splice($(this).closest("li").data("index"), 1);
        renderDetail();
    });

    bindDetailDragDrop();
    bindGridToolbar("stats");
});

function openForm(title) {
    $('#modal-title').html(title);
    renderDetail();
    $("#modalAddEdit").modal({ backdrop: 'static', keyboard: false });
}

function onAddPrepare() {
    gScreenMode = 'ADD';
    gId = null;
    $("#datagrid").dxDataGrid("instance").clearSelection();
    $("#addEditWorkflowName").val("");
    $("#addEditWorkflowDocLevel").val(null).trigger("change").prop('disabled', false);
    wfdLoadCategories("", []);
    $("#addEditPositionName2").val("").trigger("change");
    detailData = [];
    openForm("New Workflow");
}

function loadWorkflow(row, done) {
    $.ajax({
        type: "POST",
        url: workflowDocConfig.urls.getByCode,
        data: { WORKFLOW_DOC_ID: row.WORKFLOW_DOC_ID, DOCUMENT_LEVEL: row.DOCUMENT_LEVEL },
        success: function (result) {
            if (result.status == true) done(result.data || []);
            else showErrorMesgGrowl(result.message);
        },
        error: function (result) { showErrorMesgGrowl(result); }
    });
}

function onEditPrepare() {
    var row = getSelectedRowData();
    if (row == null) return;

    loadWorkflow(row, function (data) {
        var first = data[0] || {};
        gScreenMode = 'EDIT';
        gId = row.WORKFLOW_DOC_ID;
        $("#addEditWorkflowName").val(first.WORKFLOW_NAME || row.WORKFLOW_NAME || "");
        var level = String(row.DOCUMENT_LEVEL);
        $('#addEditWorkflowDocLevel').select2("trigger", "select", { data: { id: level, text: level } });
        // the level stays: its categories belong to it (make a new workflow for another level)
        $("#addEditWorkflowDocLevel").prop("disabled", true);
        wfdLoadCategories(level, first.CATEGORY_IDS ? String(first.CATEGORY_IDS).split(",") : []);
        detailData = mapDetailRows(data);
        openForm("Edit Workflow" + (row.IS_ACTIVE === false ? " (Inactive)" : ""));
    });
}

// Duplicate = a new workflow filled from this one, without its categories (a category has one
// active workflow) - choose the categories, then save.
function onDuplicatePrepare(row) {
    if (row == null) return;
    loadWorkflow(row, function (data) {
        onAddPrepare();
        var level = String(row.DOCUMENT_LEVEL);
        $('#addEditWorkflowDocLevel').select2("trigger", "select", { data: { id: level, text: level } });
        $("#addEditWorkflowName").val(((data[0] || {}).WORKFLOW_NAME || row.WORKFLOW_NAME || "") + " (Copy)");
        detailData = mapDetailRows(data);
        openForm("Duplicate Workflow");
        showSuccessMesgGrowl("Choose the categories of the new workflow, then save.");
    });
}

function onDeletePrepare() {
    var row = getSelectedRowData();
    if (row == null) return;
    gId = row.WORKFLOW_DOC_ID;
    confirmWithImpact(gId, "DELETE", "Delete workflow \"" + (row.WORKFLOW_NAME || "") + "\"? This cannot be undone.", deleteData);
}

function onToggleActivePrepare(row) {
    if (row == null) return;
    var activate = row.IS_ACTIVE === false;
    confirmWithImpact(row.WORKFLOW_DOC_ID, activate ? "ACTIVATE" : "DEACTIVATE",
        activate ? "Activate this workflow?" : "Deactivate this workflow?",
        function () { setActive(row.WORKFLOW_DOC_ID, activate); });
}

function setActive(id, isActive) {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: workflowDocConfig.urls.setActive,
        data: { id: id, isActive: isActive },
        success: function (result) {
            popUpProgressHide();
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function confirmAddEditData() {
    if (!$.trim($("#addEditWorkflowName").val())) {
        showErrorMesgGrowl("Workflow Name cannot be empty.");
    } else if (!$("#addEditWorkflowDocLevel").val()) {
        showErrorMesgGrowl("Document Level cannot be empty.");
    } else if (detailData.length == 0) {
        showErrorMesgGrowl("Add at least one approval step.");
    } else {
        // categories ticked here that another workflow uses now: they move to this one
        var moves = {};
        $("#wfdCats .wfd-cat-cb:checked").each(function () {
            var other = $(this).attr("data-other");
            if (other) (moves[other] = moves[other] || []).push($(this).attr("data-code"));
        });
        var moveText = Object.keys(moves).map(function (w) { return moves[w].join(", ") + ' from "' + w + '"'; }).join("; ");
        var question = (moveText ? "These categories will move to this workflow: " + moveText + ". " : "")
            + (gScreenMode == 'EDIT' ? "Save the changes?" : "Save this workflow?");
        if (gScreenMode == 'EDIT') confirmWithImpact(gId, "EDIT", question, addEditData);
        else if (moveText) showWarningConfirm(wfdEsc(question), addEditData, "Save");
        else showConfirmMesg(question, addEditData, "Confirmation");
    }
}

function addEditData() {
    var categories = wfdSelectedCategories().join(",");
    var payload = detailData.map(function (d, i) {
        return {
            WORKFLOW_DOC_ID: gScreenMode == 'EDIT' ? gId : null,
            DOCUMENT_LEVEL: $('#addEditWorkflowDocLevel').val(),
            WORKFLOW_NAME: $.trim($("#addEditWorkflowName").val()),
            CATEGORY_IDS: categories,
            WORKFLOW_SEQ: i + 2,
            POSITION_ID: d.POSITION_ID,
            LABEL: d.LABEL,
            IS_MANDATORY: d.IS_MANDATORY === true
        };
    });

    popUpProgressShow();
    $.ajax({
        contentType: 'application/json; charset=utf-8',
        type: "POST",
        url: workflowDocConfig.urls.addEdit,
        data: JSON.stringify(payload),
        success: function (result) {
            popUpProgressHide();
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
                $("#modalAddEdit").modal('hide');
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function deleteData() {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: workflowDocConfig.urls.deleteData,
        dataType: 'json',
        traditional: true,
        data: { WORKFLOW_DOC_ID: gId },
        success: function (result) {
            popUpProgressHide();
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}
