// DocumentMaintenance. Server values come from documentMaintenanceConfig in the view.
// New Document page (DocumentMaintenance/Create, 2026-11-19): the same script without the list.
var gDmPageMode = typeof documentMaintenancePage !== "undefined" && documentMaintenancePage.pageMode === true;
var gCanDelete = documentMaintenanceConfig.canDelete;

// ---------- "My Approval": dokumen yang sedang menunggu approval user login
// (request Hendra 2026-11-05 - approver dengan banyak dokumen susah menemukan
// mana yang gilirannya). Baris di-highlight, dinaikkan ke atas, dan bisa
// difilter lewat tombol "My Approval" di toolbar. ----------
var gLoginUser = documentMaintenanceConfig.sessionUsernameJson;
var dpMyApprovalOnly = false;

// CURRENT_APPROVER = "approver[,alternate]": an either-of-two step (Management System P4, 2026-11-20)
function isMyApproval(row) {
    return row != null && row.STATUS == 0 && gLoginUser !== ""
        && (row.CURRENT_APPROVER || "").toLowerCase().split(',').indexOf(gLoginUser.toLowerCase()) !== -1;
}

// the approval step is the login user's: the approver, or the alternate of an either-of-two step
function dmIsStepApprover(row) {
    return row != null && (row["APPROVER"] === gCurrentUsername || (row["ALT_APPROVER"] && row["ALT_APPROVER"] === gCurrentUsername));
}

function updateMyApprovalButton(count) {
    $("#dpMyApprovalCount").text(count);
    $("#btn_myApproval").toggle(count > 0 || dpMyApprovalOnly);
}

function setMyApprovalOnly(enabled) {
    dpMyApprovalOnly = enabled;
    $("#btn_myApproval").toggleClass("active", enabled);
    $("#datagrid").dxDataGrid("instance").columnOption("MY_APPROVAL", "filterValue", enabled ? "Y" : undefined);
}

// Shortcut dari pill Status (giliran user login): pilih baris lalu buka form Approval yang sama
// dengan Actions > Approval
function openMyApproval(row) {
    var grid = $("#datagrid").dxDataGrid("instance");
    grid.selectRows([row.DOCUMENT_TRANSACTION_ID], false).then(function () {
        onApprovalPrepare();
    });
}

function updateActionButtons() {
    var row = getSelectedRowData();
    var editable = row != null && row.STATUS != 1 && row.STATUS != 5;

    $("#btn_edit").prop("disabled", !editable);
    $("#btn_delete").prop("disabled", !editable);
    $("#btn_approval").prop("disabled", row == null);
    $("#btn_history").prop("disabled", row == null);
}

// computeGridHeight() cuma bisa MENDUGA tinggi yang pas (padding/border di
// bawah grid - box-body, .adm-content, dst - bervariasi tergantung tema/
// halaman) - kalau dugaannya sedikit kelebihan, browser jadi selalu muncul
// scrollbar walau datanya cuma dikit (dilaporkan Hendra 2026-08-18). Jadi
// dikoreksi ulang di sini SETELAH grid benar-benar dirender: kalau halaman
// ternyata masih overflow dari viewport, kurangi tinggi grid persis sebesar
// overflow itu. Aman dipanggil berkali-kali (tiap onContentReady) - begitu
// overflow-nya 0 dia otomatis berhenti menyesuaikan.
function correctGridHeightOverflow() {
    var overflow = document.documentElement.scrollHeight - window.innerHeight;
    if (overflow <= 2) return;

    var grid = $("#datagrid").dxDataGrid("instance");
    var currentHeight = grid.option("height");
    if (typeof currentHeight === "number") {
        grid.option("height", Math.max(300, currentHeight - overflow - 2));
    }
}

// ---------- docked "Document Status" panel toggle - top-level (not inside
// $(document).ready) so updateHeaderStats() below can reach dpLastWaitingApproval too ----------
var dpLastWaitingApproval = 0;

function refreshToggleBadge() {
    var collapsed = $("#dpLayoutRow").hasClass("stats-collapsed");
    $("#dpToggleBadge").text(dpLastWaitingApproval).toggle(collapsed && dpLastWaitingApproval > 0);
}

function setStatsPanelCollapsed(collapsed) {
    var $row = $("#dpLayoutRow");
    var $icon = $("#btn_toggleStats i");

    $row.toggleClass("stats-collapsed", collapsed);
    $icon.toggleClass("fa-angle-double-right", !collapsed).toggleClass("fa-angle-double-left", collapsed);
    $("#btn_toggleStats").attr("title", collapsed ? "Show Document Status" : "Hide Document Status");
    refreshToggleBadge();

    setTimeout(function () {
        $("#datagrid").dxDataGrid("instance").option("height", computeGridHeight());
    }, 230);
}

$(document).ready(function () {
    if (gDmPageMode) return;   // the list and its grids live on the Index page only
    $("#btn_add").prop("disabled", false);
    $("#btn_edit").prop("disabled", true);
    $("#btn_delete").prop("disabled", true);
    $("#btn_approval").prop("disabled", true);
    $("#btn_history").prop("disabled", true);
    $("#btn_download").prop("disabled", false);

    var gridStore = new DevExpress.data.CustomStore({
        key: "DOCUMENT_TRANSACTION_ID",
        loadMode: "raw",
        load: function () {
            var d = $.Deferred();

            $.ajax({
                type: "POST",
                url: documentMaintenanceConfig.urls.search,
                data: {
                    draw: 1,
                    start: 0,
                    length: 100000,
                    initialMode: false
                }
            }).done(function (result) {
                var rows = result.data == "" ? [] : result.data;
                updateHeaderStats(rows);

                // Dokumen giliran approval user login dinaikkan ke atas; urutan
                // asli dari server tetap dipertahankan di dalam masing-masing kelompok
                var mine = rows.filter(isMyApproval);
                var others = rows.filter(function (r) { return !isMyApproval(r); });
                updateMyApprovalButton(mine.length);
                d.resolve(mine.concat(others));
            }).fail(function () {
                d.reject("Data loading error");
            });

            return d.promise();
        }
    });

    $("#datagrid").dxDataGrid(dmsGridOptions({
        dataSource: gridStore,
        height: computeGridHeight(),
        onContentReady: function () {
            // Delay kecil - onContentReady DevExtreme sendiri kadang nembak
            // sebelum browser selesai reflow parent container (padding
            // .adm-content dkk), jadi scrollHeight yang diukur langsung di
            // sini masih nilai lama/belum settle.
            setTimeout(correctGridHeightOverflow, 50);
        },
        filterRow: { visible: false, applyFilter: "auto" },
        selection: {
            mode: "multiple",
            showCheckBoxesMode: "always",
            allowSelectAll: false
        },
        onRowPrepared: function (e) {
            if (e.rowType === "data" && isMyApproval(e.data)) {
                e.rowElement.addClass("dp-row-my-approval");
            }
        },
        onSelectionChanged: function (e) {
            if (dmsKeepOneSelected(e)) return;
            updateActionButtons();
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
            { dataField: "DOCUMENT_CODE", caption: "Document No", fixed: true, fixedPosition: "left" },
            { dataField: "DOCUMENT_TRANSACTION_NAME", caption: "Document Name" },
            {
                dataField: "STATUS_DISPLAY",
                caption: "Status",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var row = options.data;
                    var pillClass = "dms-pill dms-pill-danger";
                    // Ikon per status (bukan dot generik - kurang terlihat, request
                    // Hendra 2026-08-18) - pola sama seperti kolom Registration Status
                    // di grid ini juga, supaya konsisten.
                    var icon = "fa-times-circle"; // Rejected/Deleted (default)

                    if (row.STATUS == 0) {
                        pillClass = "dms-pill dms-pill-info";
                        icon = "fa-clock-o";
                        // Giliran user login: jam diganti lonceng + pill oranye sebagai
                        // penanda (pengganti tag "Your Turn", request Hendra 2026-11-05)
                        if (isMyApproval(row)) {
                            pillClass = "dms-pill dp-pill-my-approval";
                            icon = "fa-bell";
                        }
                    } else if (row.STATUS == 1) {
                        pillClass = "dms-pill dms-pill-success";
                        icon = "fa-check-circle";
                    } else if (row.STATUS == 3) {
                        icon = "fa-trash-o";
                    } else if (row.STATUS == 4) {
                        pillClass = "dms-pill dms-pill-default";
                        icon = "fa-archive";
                    } else if (row.STATUS == 5) {
                        pillClass = "dms-pill dms-pill-primary";
                        icon = "fa-bullhorn";
                    } else if (row.STATUS == 6) {
                        // Waiting Acknowledgment (Related Division "Mengetahui" -
                        // SPR Level 2, request Hendra 2026-08-20): approval asli
                        // sudah selesai, masih menunggu Div Head terkait.
                        pillClass = "dms-pill dms-pill-warning";
                        icon = "fa-users";
                    }

                    // Tampilan khusus grid ini saja - "Published" tanpa "(Effective)",
                    // master data TB_M_SYSTEM tidak diubah (request Hendra 2026-08-15).
                    var statusText = (row.STATUS_DISPLAY || "").replace(" (Effective)", "");
                    // Giliran user login tampil "My Approval" - sama dengan tombol di toolbar
                    // (request Hendra 2026-11-05); filter/export tetap pakai STATUS_DISPLAY asli
                    if (isMyApproval(row)) {
                        statusText = "My Approval";
                    }
                    var $pill = $("<span>").addClass(pillClass).css("cursor", "pointer");
                    $("<i>").addClass("fa " + icon).css("fontSize", "11px").appendTo($pill);
                    $pill.append(document.createTextNode(" " + statusText));

                    // Posisi approval berjenjang dibuat ringkas di dalam pill ("2/3") +
                    // nama approver via tooltip - sengaja tidak jadi baris tambahan supaya
                    // tinggi baris grid tetap seragam (request Hendra 2026-11-05)
                    if (row.STATUS == 0 && row.CURRENT_APPROVAL_SEQ && row.TOTAL_APPROVAL_SEQ) {
                        $("<span>").addClass("dp-pill-step")
                            .text(row.CURRENT_APPROVAL_SEQ + "/" + row.TOTAL_APPROVAL_SEQ)
                            .appendTo($pill);
                        $pill.attr("title", "Step " + row.CURRENT_APPROVAL_SEQ + " of " + row.TOTAL_APPROVAL_SEQ
                            + " - waiting for " + (isMyApproval(row) ? "you (click to open Approval)" : (row.CURRENT_APPROVER_NAME || "-")));
                    }

                    // Ikon panah kecil menandakan pill ini bisa diklik untuk buka
                    // side panel (request Hendra 2026-08-15).
                    $("<i>").addClass("fa fa-chevron-circle-right").css({ fontSize: "10px", opacity: .6 }).appendTo($pill);

                    // Klik untuk lihat state approval-nya saja (badge + stepper) lewat
                    // side panel - beda dari modal "Approval List" lengkap yang dibuka
                    // lewat menu Actions > Approval (request Hendra 2026-08-15).
                    // Kalau giliran user login, klik langsung buka form Approval.
                    $pill.on("click", function (e) {
                        e.stopPropagation();
                        if (isMyApproval(row)) {
                            openMyApproval(row);
                        } else {
                            dmOpenApprovalState(row);
                        }
                    });

                    $pill.appendTo(container);
                }
            },
            {
                dataField: "P4D_STATUS_VAL",
                caption: "Registration Status",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var row = options.data;
                    var value = row.P4D_STATUS_VAL;
                    var key = (value || "").toUpperCase();

                    if (value == null || value == "") {
                        container.text("-");
                        return;
                    }

                    var pillClass = "dms-pill dms-pill-danger";
                    var icon = "fa-times-circle";

                    if (key == "DRAFT") {
                        pillClass = "dms-pill dms-pill-info";
                        icon = "fa-clock-o";
                    } else if (key == "CHECKING" || key == "PARTIALLY SENT") {
                        pillClass = "dms-pill dms-pill-warning";
                        icon = "fa-hourglass-half";
                    } else if (key == "SENT") {
                        pillClass = "dms-pill dms-pill-primary";
                        icon = "fa-paper-plane";
                    } else if (key == "ACCEPTED") {
                        pillClass = "dms-pill dms-pill-success";
                        icon = "fa-check-circle";
                    } else if (key == "DELETED") {
                        pillClass = "dms-pill dms-pill-default";
                        icon = "fa-archive";
                    }

                    // Klik untuk lihat posisi lengkap di pipeline P4D (+ rincian
                    // penerimaan per department kalau sudah Sent) lewat side panel -
                    // lihat _RegistrationStatusPanel.cshtml (request Hendra 2026-08-15).
                    var $regPill = $("<span>")
                        .addClass(pillClass)
                        .css("cursor", "pointer")
                        .html('<i class="fa ' + icon + '"></i> ' + value);

                    // Ikon panah kecil menandakan pill ini bisa diklik untuk buka
                    // side panel (request Hendra 2026-08-15). Rejected: the reason, who and
                    // the QMS markup instead (2026-12-10), the same card as Document Registration.
                    var rejected = key == "REJECTED";
                    $("<i>").addClass(rejected ? "fa fa-commenting-o" : "fa fa-chevron-circle-right").css({ fontSize: rejected ? "11px" : "10px", opacity: .7, marginLeft: rejected ? "3px" : 0 }).appendTo($regPill);

                    $regPill
                        .attr("title", rejected ? "Why QMS rejected the registration" : null)
                        .on("click", function (e) {
                            e.stopPropagation();
                            if (rejected) dmShowRegistrationRejection(row, $regPill);
                            else dmOpenRegistrationStatus(row);
                        })
                        .appendTo(container);
                }
            },
            {
                // Kategori dokumen QMS (Pedoman/Prosedur/SOP/Instruksi Kerja/dst,
                // dari TB_M_DOCUMENT via DCAT join di sp_DocumentMaintenance_Search)
                // - beda dari kolom "Document Type" (New/Revision) di bawah, yang
                // soal status pengajuan bukan jenis dokumennya (request Hendra
                // 2026-08-14).
                dataField: "CATEGORY_CODE",
                caption: "Category",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var value = options.data.CATEGORY_CODE;
                    if (!value) { container.text("-"); return; }
                    $("<span>")
                        .addClass("dms-pill dms-pill-warning")
                        .attr("title", options.data.DOCUMENT_NAME || "")
                        .text(value)
                        .appendTo(container);
                }
            },
            {
                dataField: "LEVEL_CODE",
                caption: "Document Level",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var value = options.data.LEVEL_CODE;
                    if (value === null || value === undefined || value === "") {
                        container.text("-");
                        return;
                    }
                    container.text("Level " + value);
                }
            },
            {
                dataField: "REVISION",
                caption: "Revision",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var value = options.data.REVISION;
                    if (value === null || value === undefined || value === "") {
                        container.text("-");
                        return;
                    }
                    $("<span>").addClass("dms-pill dms-pill-info").text("Rev. " + value).appendTo(container);
                }
            },
            {
                // Tanggal dokumen dibuat di sistem (bukan Document Date isian form) -
                // tampil default sejak 2026-11-04; dataType date supaya sort/filter per tanggal
                dataField: "CREATED_DT",
                caption: "Created Date",
                dataType: "date",
                alignment: "center",
                width: 150,
                cellTemplate: function (container, options) {
                    var value = options.data.CREATED_DT;
                    container.text(value != null ? moment(value).format("DD MMM YYYY HH:mm") : "-");
                }
            },
            {
                dataField: "DIVISION_NAME",
                caption: "Division",
                width: 220,
                visible: false,
                calculateDisplayValue: function (row) {
                    return row.DIVISION + " - " + row.DIVISION_NAME;
                }
            },
            {
                dataField: "DEPARTMENT_NAME",
                caption: "Department",
                width: 260,
                visible: false,
                calculateDisplayValue: function (row) {
                    return row.DEPARTMENT_CODE + " - " + row.DEPARTMENT_NAME;
                }
            },
            {
                dataField: "DOCUMENT_TYPE",
                caption: "Submission Type",
                alignment: "center",
                visible: false,
                calculateCellValue: function (row) {
                    if (row.DOCUMENT_TYPE == "01") return "New";
                    if (row.DOCUMENT_TYPE == "02") return "Revision";
                    return row.DOCUMENT_TYPE;
                }
            },
            { dataField: "CLASSIFIED_VAL", caption: "Classified", visible: false },
            { dataField: "ITEM_CHANGED", caption: "Item Changed", visible: false },
            { dataField: "REASON", caption: "Reason", visible: false },
            { dataField: "REFERENCE_NO", caption: "Reference No", visible: false },
            { dataField: "SOURCE", caption: "Source", visible: false },
            {
                // Approver yang sedang ditunggu - disembunyikan default, bisa ditampilkan
                // lewat Show/Hide Columns untuk follow-up / filter per approver
                name: "CURRENT_APPROVER_NAME",
                caption: "Current Approver",
                visible: false,
                calculateCellValue: function (row) {
                    return row.STATUS == 0 ? (row.CURRENT_APPROVER_NAME || "") : "";
                },
                cellTemplate: function (container, options) {
                    container.text(options.value || "-");
                }
            },
            {
                // Kolom bantu untuk filter tombol "My Approval" - tidak ditampilkan
                name: "MY_APPROVAL",
                caption: "My Approval",
                visible: false,
                showInColumnChooser: false,
                calculateCellValue: function (row) { return isMyApproval(row) ? "Y" : "N"; }
            },
            { dataField: "CREATED_BY", caption: "Created By", visible: false },
            { dataField: "CHANGED_BY", caption: "Changed By", visible: false },
            {
                dataField: "CHANGED_DT",
                caption: "Changed Date",
                alignment: "right",
                visible: false,
                cellTemplate: function (container, options) {
                    var value = options.data.CHANGED_DT;
                    container.text(value != null ? moment(value).format("DD-MM-YYYY HH:mm:ss") : "");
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

                    container.css("white-space", "nowrap");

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

    bindGridToolbar("columns filters refresh resize");

    // ---------- toggle the docked "Document Status" panel (collapses to the
    // right, grid reflows into the freed width via flex - no manual height
    // animation needed since the panel sits beside the grid, not above it) ----------
    $("#btn_toggleStats").on("click", function () {
        setStatsPanelCollapsed(!$("#dpLayoutRow").hasClass("stats-collapsed"));
    });

    $("#btn_closeStatsPanel").on("click", function () {
        setStatsPanelCollapsed(true);
    });

    $('body').tooltip({ selector: '[data-toggle="tooltip"]' });

    // ---------- toolbar: reset ----------
    $("#btn_resetFilters").on("click", function () {
        var grid = $("#datagrid").dxDataGrid("instance");
        grid.clearFilter();
        grid.clearSelection();
        setMyApprovalOnly(false);
    });

    // ---------- toolbar: My Approval (filter dokumen giliran user login) ----------
    $("#btn_myApproval").on("click", function () {
        setMyApprovalOnly(!dpMyApprovalOnly);
    });

    // ---------- link dari Dashboard / email: ?myApproval=1 atau ?DOCUMENT_CODE=xxx ----------
    var urlParams = new URLSearchParams(window.location.search);
    if (urlParams.get("myApproval") === "1") {
        setMyApprovalOnly(true);
    }
    // ?DOCUMENT_CODE=... (search result, e-mail): exact filter + "Showing ... / Show all" chip
    dmsApplyDeepLink($("#datagrid").dxDataGrid("instance"), { param: "DOCUMENT_CODE", column: "DOCUMENT_CODE" });

});

// ---------- header stats (Waiting Approval / Approved / Published / Rejected) ----------
function updateHeaderStats(rows) {
    rows = rows || [];
    var waitingApproval = 0, approved = 0, published = 0, rejected = 0;

    rows.forEach(function (r) {
        if (r.STATUS == 0 || r.STATUS == 6) waitingApproval++;
        else if (r.STATUS == 1) approved++;
        else if (r.STATUS == 5) published++;
        else if (r.STATUS == 2) rejected++;
    });

    $("#dpWaitingApproval").text(waitingApproval);
    $("#dpApproved").text(approved);
    $("#dpPublished").text(published);
    $("#dpRejected").text(rejected);

    // surfaces the pending count on the collapsed toggle too, so it
    // stays useful (not just a bare arrow) even when the panel is closed
    dpLastWaitingApproval = waitingApproval;
    refreshToggleBadge();
}

function openRowActionMenu($btn, row) {
    var $menu = buildRowActionMenu();
    $menu.empty();

    $menu.append(menuItem("dp-menu-preview", "fa-file-pdf-o", "Preview PDF", function () {
        onViewAttachment(row.FILE_PATH, row.DOCUMENT_TRANSACTION_ID, row);
    }));

    $menu.append(menuItem("dp-menu-preview", "fa-file-excel-o", "Preview Excel", function () {
        onExcelPreview(row.FILE_PATH);
    }));

    var downloadLabel = "Download File";
    if (row.FILE_PATH && /\.(xlsx|xls)$/i.test(row.FILE_PATH)) downloadLabel = "Download Excel";
    else if (row.FILE_PATH && /\.pdf$/i.test(row.FILE_PATH)) downloadLabel = "Download PDF";

    $menu.append(menuItem("dp-menu-download", "fa-download", downloadLabel, function () {
        onDownloadAttachment(row.FILE_PATH, row.DOCUMENT_TRANSACTION_ID);
    }));

    $menu.append(menuItem("dp-menu-distribution", "fa-share-square-o", "Distribution", function () {
        onclickDistribution(row.DOCUMENT_TRANSACTION_ID);
    }));

    $menu.append(menuItem("dp-menu-history", "fa-history", "Revision History", function () {
        gHistoryDocumentCode = row.DOCUMENT_CODE;
        $("#modal-title-history").text("Document History - " + row.DOCUMENT_CODE);
        $("#datagridHistory").dxDataGrid("instance").refresh();
        $("#modalDocumentHistory").modal();
    }));

    $menu.append(menuItem("dp-menu-history", "fa-list-alt", "Activity Log", function () {
        onclickLog(row.DOCUMENT_TRANSACTION_ID);
    }));

    if (gCanDelete && row.STATUS != 1 && row.STATUS != 5) {
        $menu.append('<li class="divider"></li>');
        $menu.append(menuItem("dp-menu-delete", "fa-trash-o", "Delete", function () {
            var grid = $("#datagrid").dxDataGrid("instance");
            grid.selectRows([row.DOCUMENT_TRANSACTION_ID], false);
            onDeletePrepare();
        }));
    }

    var offset = $btn.offset();
    $menu.css({ top: offset.top + $btn.outerHeight() + 4, left: offset.left - $menu.outerWidth() + $btn.outerWidth() })
        .show();
}

$(document).ready(function () {
    // drag & drop upload
    var $dropzone = $('#addEditDropzone');
    var $fileInput = $('#addEditDocumentUpload');

    $dropzone.on('click', function () {
        if (!$fileInput.prop('disabled')) {
            $fileInput.trigger('click');
        }
    });

    $dropzone.on('dragover', function (e) {
        e.preventDefault();
        e.stopPropagation();
        if (!$fileInput.prop('disabled')) {
            $dropzone.addClass('dragover');
        }
    });

    $dropzone.on('dragleave drop', function (e) {
        e.preventDefault();
        e.stopPropagation();
        $dropzone.removeClass('dragover');
    });

    $dropzone.on('drop', function (e) {
        if ($fileInput.prop('disabled')) return;
        var files = e.originalEvent.dataTransfer.files;
        if (files && files.length) {
            $fileInput[0].files = files;
            $fileInput.trigger('change');
        }
    });

    $fileInput.on('change', function () {
        var fileName = this.files && this.files.length ? this.files[0].name : '';
        if (fileName) {
            $('#addEditDropzoneText').html('<span class="dz-filename"><i class="fa fa-file-excel-o"></i> ' + fileName + '</span>');
        } else {
            $('#addEditDropzoneText').html('Drag &amp; drop file here <br>or <span class="dz-browse">Browse File</span>');
        }
    });

    // keep dropzone visually in sync with the (hidden) input's disabled state
    var fileInputEl = document.getElementById('addEditDocumentUpload');
    new MutationObserver(function () {
        $dropzone.toggleClass('disabled', fileInputEl.disabled);
    }).observe(fileInputEl, { attributes: true, attributeFilter: ['disabled'] });
});

function clearDocumentUpload() {
    $('#addEditDocumentUpload').val('');
    $('#addEditDropzoneText').html('Drag &amp; drop file here <br>or <span class="dz-browse">Browse File</span>');
}

$(document).ready(function () {
    $('#approvalHistoryToggle').on('click', function () {
        $(this).toggleClass('collapsed');
        $('#approvalHistoryBody').slideToggle(180, function () {
            if ($(this).is(':visible')) {
                $("#historyGrid").DataTable().columns.adjust();
            }
        });
    });
});

$(document).ready(function () {
    var $editDropzone = $('#editDropzone');
    var $editFileInput = $('#editDocumentUpload');

    $editDropzone.on('click', function () {
        $editFileInput.trigger('click');
    });

    $editDropzone.on('dragover', function (e) {
        e.preventDefault();
        e.stopPropagation();
        $editDropzone.addClass('dragover');
    });

    $editDropzone.on('dragleave drop', function (e) {
        e.preventDefault();
        e.stopPropagation();
        $editDropzone.removeClass('dragover');
    });

    $editDropzone.on('drop', function (e) {
        var files = e.originalEvent.dataTransfer.files;
        if (files && files.length) {
            $editFileInput[0].files = files;
            $editFileInput.trigger('change');
        }
    });

    $editFileInput.on('change', function () {
        var fileName = this.files && this.files.length ? this.files[0].name : '';
        if (fileName) {
            $('#editDropzoneText').html('<i class="fa fa-file-excel-o"></i> ' + fileName);
        } else {
            $('#editDropzoneText').html('Drop file or <span class="dz-browse">browse</span>');
        }
    });

    $('#btn_preview_filepath').on('click', function (e) {
        e.preventDefault();
        if (gFilePath) {
            onViewAttachment(gFilePath, gDocumentId, { DOCUMENT_NAME: $("#addEditDocumentName").val() });
        }
    });

    $('#btn_download_filepath').on('click', function (e) {
        e.preventDefault();
        if (gFilePath) {
            onDownloadAttachment(gFilePath, gDocumentId);
        }
    });

    $('#btn_view_history_edit').on('click', function () {
        onHistoryPrepare();
    });
});

function updateEditCurrentFileDisplay(filePath) {
    var hasFile = filePath !== null && filePath !== undefined && filePath !== "";

    $('#editCurrentFileIcon, #editCurrentFileName, #btn_preview_filepath, #btn_download_filepath').toggle(hasFile);
    $('#editCurrentFileEmpty').toggle(!hasFile);

    if (hasFile) {
        var parts = filePath.split("/");
        $('#editCurrentFileName').text(parts[parts.length - 1]);
    }
}

// Same color coding as the grid's STATUS pill (_GridView.cshtml), applied
// to the "Document Status" panel next to Document Information.
function updateEditStatusPanel(data) {
    var status = data.STATUS;
    var cls = "adf-status-danger";
    var icon = "fa-times-circle";
    var hint = "This document was rejected. Update and resubmit for approval.";

    if (status == 0) {
        cls = "adf-status-info";
        icon = "fa-clock-o";
        hint = "Draft, not yet submitted for approval.";
    } else if (status == 4) {
        cls = "adf-status-default";
        icon = "fa-archive";
        hint = "";
    }

    $('#editStatusPanel')
        .removeClass("adf-status-info adf-status-success adf-status-warning adf-status-primary adf-status-default adf-status-danger")
        .addClass(cls);
    $('#editStatusIcon').attr("class", "fa " + icon);
    $('#editStatusText').text(data.STATUS_DISPLAY || "-");
    $('#editStatusHint').text(hint);
}

//$(document).ready(function () {
//    if ($.fn.DataTable.isDataTable('#datagridDistribution')) {
//        $('#datagridDistribution').DataTable().destroy();
//    }
//    $('#datagridDistribution').dataTable({
//        "bSort": false,
//        "bDestroy": true
//    });
//});

var gDetailRow = null;

function onViewDetail(row) {
    gDetailRow = row;

    function setVal(id, v) {
        var el = $("#" + id);
        var isEmpty = (v === null || v === undefined || v === "");
        el.text(isEmpty ? "-" : v);
        el.toggleClass("dd-empty", isEmpty);
    }

    function dateVal(v) { return v ? moment(v).format("DD-MM-YYYY") : null; }

    function auditVal(by, dt) {
        var user = (by === null || by === undefined || by === "") ? "-" : by;
        var when = dt ? moment(dt).format("DD-MM-YYYY HH:mm:ss") : "-";
        return "<em>" + user + "</em> &middot; " + when;
    }

    function typeLabel(v) {
        if (v == "01") return "New";
        if (v == "02") return "Revision";
        return (v === null || v === undefined || v === "") ? null : v;
    }

    $("#modalViewDetail-subtitle").text(row.DOCUMENT_CODE ? row.DOCUMENT_CODE : "-");
    $("#vdCode").text(row.DOCUMENT_CODE ? row.DOCUMENT_CODE : "-");
    $("#vdCategoryHero").text(row.DOCUMENT_NAME ? row.DOCUMENT_NAME : "-");

    setVal("vdCategory", row.DOCUMENT_NAME);
    setVal("vdLevel", row.LEVEL_CODE);
    setVal("vdClassified", row.CLASSIFIED_VAL);
    setVal("vdProcessCode", row.PROCESS_CODE);
    setVal("vdCompanyCode", row.COMPANY_CODE);
    setVal("vdSection", row.SECTION_NAME);
    setVal("vdItemChanged", row.ITEM_CHANGED);
    setVal("vdReason", row.REASON);
    setVal("vdReferenceNo", row.REFERENCE_NO);
    setVal("vdSource", row.SOURCE);
    setVal("vdDocumentDate", dateVal(row.DOCUMENT_DATE));
    setVal("vdFirstRevisionDate", dateVal(row.DOCUMENT_REVISION_0_DATE));
    setVal("vdNextReviewDate", dateVal(row.NEXT_REVIEW_DATE));
    setVal("vdCreator", row.DOCUMENT_CREATOR);

    var type = typeLabel(row.DOCUMENT_TYPE);
    $("#vdType").html(type === null ? '<span class="dd-empty">-</span>' : type);

    $("#vdCreated").html(auditVal(row.CREATED_BY, row.CREATED_DT));
    $("#vdChanged").html(auditVal(row.CHANGED_BY, row.CHANGED_DT));

    // hero badges
    var $status = $("#vdStatusBadge");
    if (row.STATUS_DISPLAY) {
        var statusClass = "dd-badge-status-def";
        var statusIcon = "fa-times-circle";
        if (row.STATUS == 0) { statusClass = "dd-badge-status-0"; statusIcon = "fa-clock-o"; }
        else if (row.STATUS == 1) { statusClass = "dd-badge-status-1"; statusIcon = "fa-check-circle"; }
        else if (row.STATUS == 4) { statusClass = "dd-badge-status-4"; statusIcon = "fa-archive"; }
        else if (row.STATUS == 5) { statusClass = "dd-badge-status-5"; statusIcon = "fa-flag-checkered"; }
        $status.attr("class", "dd-badge " + statusClass)
            .html('<i class="fa ' + statusIcon + '"></i> ' + row.STATUS_DISPLAY)
            .show();
    } else {
        $status.hide();
    }

    var $type = $("#vdTypeBadge");
    if (type !== null) {
        $type.text(type).show();
    } else {
        $type.hide();
    }

    var $level = $("#vdLevelBadge");
    if (row.LEVEL_CODE) {
        $level.html('<i class="fa fa-star"></i> Level ' + row.LEVEL_CODE).show();
    } else {
        $level.hide();
    }

    var $classified = $("#vdClassifiedBadge");
    if (row.CLASSIFIED_VAL) {
        $classified.html('<i class="fa fa-shield"></i> ' + row.CLASSIFIED_VAL).show();
    } else {
        $classified.hide();
    }

    $("#modalViewDetail").modal();
}

$(document).ready(function () {
    $("#btnDdPreview").on("click", function () {
        if (!gDetailRow) return;
        onViewAttachment(gDetailRow.FILE_PATH, gDetailRow.DOCUMENT_TRANSACTION_ID, gDetailRow);
    });

    $("#btnDdDownload").on("click", function () {
        if (!gDetailRow) return;
        onDownloadAttachment(gDetailRow.FILE_PATH, gDetailRow.DOCUMENT_TRANSACTION_ID);
    });

    $("#btnDdHistory").on("click", function () {
        if (!gDetailRow) return;
        gHistoryDocumentCode = gDetailRow.DOCUMENT_CODE;
        $("#modal-title-history").text("Document History - " + gDetailRow.DOCUMENT_CODE);
        $("#datagridHistory").dxDataGrid("instance").refresh();
        $("#modalViewDetail").modal("hide");
        $("#modalDocumentHistory").modal();
    });

    $("#btnDdPrint").on("click", function () {
        if (!gDetailRow || !gDetailRow.FILE_PATH) {
            showErrorMesgGrowl("This data does not have an attachment");
            return;
        }
        var link = documentMaintenanceConfig.urls.viewAttachment;
        link = link.replace("-1", gDetailRow.FILE_PATH);
        link = link.replace("-2", gDetailRow.DOCUMENT_TRANSACTION_ID);
        link = link.replace("-3", "1");
        var printWin = window.open(link, '_blank');
        if (printWin) {
            printWin.addEventListener('load', function () {
                printWin.print();
            });
        }
    });
});

var aspHeaderData = null;
var aspDetailData = null;
var aspAckData = null;
var aspRow = null;

function dmOpenApprovalState(row) {
    aspRow = row;
    $("#aspDocumentCode").text(row.DOCUMENT_CODE || "-");
    $("#approvalStatePanel").addClass("open");

    aspAckData = null;
    $("#aspAckSection").hide();
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getRelatedDivisionAckStatus,
        data: { documentTransactionId: row.DOCUMENT_TRANSACTION_ID },
        success: function (result) {
            if (result.status && result.data && result.data.length > 0) {
                aspAckData = result.data;
                renderAspAckList();
                renderAspStatusPanel();
            }
        }
    });

    if (!row.APPROVAL_ID) {
        $("#aspStepper").html('<div style="color:#98A2B3; font-size:12.5px;">No approval workflow has been started for this document yet.</div>');
        $("#aspStatusPanel").attr("class", "asp-status-panel asp-status-info");
        $("#aspStatusIcon").attr("class", "fa fa-info-circle");
        $("#aspStatusPre").text("Status");
        $("#aspStatusText").text("Not Started");
        $("#aspStatusHint").text("");
        return;
    }

    aspHeaderData = null;
    aspDetailData = null;

    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getApprovalHeader,
        data: { approvalId: row.APPROVAL_ID },
        success: function (result) {
            if (result.status) {
                aspHeaderData = result.data;
                renderAspStatusPanel();
                renderAspStepper(row);
            }
        }
    });

    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getApprovalDetail,
        data: { approvalId: row.APPROVAL_ID },
        success: function (result) {
            if (result.status) {
                aspDetailData = result.data;
                renderAspStatusPanel();
                renderAspStepper(row);
            }
        }
    });
}

// Sama persis logikanya dengan getApprovalStepState() di modal "Approval List"
// (_Javascript.cshtml) supaya warna/state konsisten di kedua tempat.
function aspStepState(row) {
    if (row["STATUS"] == 1) return "done";

    if (row["STATUS"] == 0) {
        if (aspHeaderData != null &&
            aspHeaderData["CURRENT_SEQ"] == row["WORKFLOW_SEQ"] &&
            aspHeaderData["APPROVAL_STATUS"] == 0) {
            return "current";
        }
        return "upcoming";
    }

    return "rejected";
}

function renderAspStatusPanel() {
    if (aspHeaderData == null) return;

    var $panel = $("#aspStatusPanel");
    $panel.removeClass("asp-status-info asp-status-success asp-status-warning asp-status-danger");

    var status = aspHeaderData["APPROVAL_STATUS"];

    // Related Division "Mengetahui" (SPR/SIPOCOR Level 2, request Hendra
    // 2026-08-21) - approval berjenjang biasa (TB_R_APPROVAL_H) bisa saja
    // sudah APPROVAL_STATUS=1 (selesai), tapi dokumennya sendiri
    // (TB_R_DOCUMENT.STATUS) masih 6 "Waiting Acknowledgment" selama ada
    // Related Division ber-role RELATED yang belum klik Acknowledge. Tanpa
    // cabang ini, panel salah bilang "APPROVED"/"completed" padahal masih
    // menggantung menunggu Div Head divisi terkait.
    var waitingAck = aspRow && aspRow["STATUS"] == 6;

    if (status == 1 && waitingAck) {
        $panel.addClass("asp-status-warning");
        $("#aspStatusIcon").attr("class", "fa fa-users");
        $("#aspStatusPre").text("Status");
        $("#aspStatusText").text("Waiting Acknowledgment");
        $("#aspStatusPosition").text("");
        $("#aspStatusHint").text("Approval is complete - waiting for related division(s) to acknowledge (\"Mengetahui\") before this document is fully approved. See Related Division Acknowledgment below.");
    } else if (status == 1) {
        $panel.addClass("asp-status-success");
        $("#aspStatusIcon").attr("class", "fa fa-check");
        $("#aspStatusPre").text("Status");
        $("#aspStatusText").text("Approved");
        $("#aspStatusPosition").text("");
        $("#aspStatusHint").text("This document has completed the approval process.");
    } else if (status == 0) {
        var currentRow = (aspDetailData || []).filter(function (r) {
            return r["WORKFLOW_SEQ"] == aspHeaderData["CURRENT_SEQ"];
        })[0];

        $panel.addClass("asp-status-warning");
        $("#aspStatusIcon").attr("class", "fa fa-clock-o");
        $("#aspStatusPre").text("Waiting For");
        $("#aspStatusText").text(currentRow ? (currentRow["APPROVER_NAME"] || "").toUpperCase() : "-");
        $("#aspStatusPosition").text(currentRow ? (currentRow["APPROVER_POSITION"] || "") : "");
        $("#aspStatusHint").text("Please review and take action.");
    } else {
        $panel.addClass("asp-status-danger");
        $("#aspStatusIcon").attr("class", "fa fa-times");
        $("#aspStatusPre").text("Status");
        $("#aspStatusText").text("Rejected");
        $("#aspStatusPosition").text("");
        $("#aspStatusHint").text("This document was rejected.");
    }
}

// Informasional saja - tombol Acknowledge SENGAJA tidak ada di sini
// (panel ini "ringkas", aksinya tetap lewat modal "Approval List" lengkap
// via menu Actions > Approval, sama seperti sebelumnya).
function renderAspAckList() {
    if (!aspAckData || aspAckData.length === 0) {
        $("#aspAckSection").hide();
        return;
    }

    var html = "";
    aspAckData.forEach(function (d) {
        var done = d["ACKNOWLEDGED_FLAG"] == 1;
        var headName = d["HEAD_FULL_NAME"] || "(Div. Head not assigned)";

        html += '<div class="asp-ack-item">' +
                    '<div>' +
                        '<div class="asp-ack-division">' + d["DIVISION_CODE"] + (d["DIVISION_NAME"] ? " - " + d["DIVISION_NAME"] : "") + '</div>' +
                        '<div class="asp-ack-head">' + headName + '</div>' +
                    '</div>' +
                    '<span class="asp-ack-pill ' + (done ? "done" : "pending") + '">' +
                        (done ? '<i class="fa fa-check"></i> ACKNOWLEDGED' : '<i class="fa fa-clock-o"></i> PENDING') +
                    '</span>' +
                '</div>';
    });

    $("#aspAckList").html(html);
    $("#aspAckSection").show();
}

// The first approval step is usually the creator, approved automatically on submit. The
// "Created" step already shows that person, so that step is not listed again as "Approved"
// (request Hendra 2026-11-10).
function isCreatorSelfApproval(detailRow, sortedDetail, header) {
    return header != null && sortedDetail.length > 0 && detailRow === sortedDetail[0]
        && detailRow["STATUS"] == 1 && detailRow["APPROVER"] != null
        && detailRow["APPROVER"] === header["CREATOR"];
}

function renderAspStepper(row) {
    if (aspHeaderData == null || aspDetailData == null) return;

    var steps = [];
    steps.push({
        title: "Created",
        sub: aspHeaderData["CREATOR_NAME"] || "",
        position: aspHeaderData["CREATOR_POSITION"] || "",
        date: row.CREATED_DT,
        state: "done"
    });

    var sortedDetail = aspDetailData.slice().sort(function (a, b) {
        return a["WORKFLOW_SEQ"] - b["WORKFLOW_SEQ"];
    });

    sortedDetail.forEach(function (d) {
        if (isCreatorSelfApproval(d, sortedDetail, aspHeaderData)) return;
        var state = aspStepState(d);
        var title = state === "done" ? "Approved"
            : state === "current" ? "Waiting"
            : state === "rejected" ? "Rejected"
            : "Pending";

        steps.push({ title: title, sub: d["APPROVER_NAME"], position: d["APPROVER_POSITION"] || "", date: d["CHANGED_DT"], state: state });
    });

    var iconByState = { done: "fa-check", current: "fa-clock-o", rejected: "fa-times", upcoming: "" };

    var html = "";
    steps.forEach(function (step, idx) {
        var dateHtml = step.date ? '<div class="stepper-date">' + moment(step.date).format("DD-MM-YYYY HH:mm") + "</div>" : "";
        var positionHtml = step.position ? '<div class="stepper-position">' + step.position + "</div>" : "";
        var iconHtml = iconByState[step.state] ? '<i class="fa ' + iconByState[step.state] + '"></i>' : "";
        var badgeHtml = step.state === "current" ? '<div class="stepper-current-badge">Current Step</div>' : "";
        var connectorState = (step.state == "done" || step.state == "rejected") ? step.state : "upcoming";

        html += '<div class="stepper-step stepper-' + step.state + '">' +
                    '<div>' +
                        '<div class="stepper-icon">' + iconHtml + '</div>' +
                        (idx < steps.length - 1 ? '<div class="stepper-connector-v ' + connectorState + '"></div>' : '') +
                    '</div>' +
                    '<div class="stepper-body">' +
                        '<div class="stepper-title">' + (idx + 1) + ". " + step.title + "</div>" +
                        '<div class="stepper-sub">' + (step.sub || "") + "</div>" +
                        positionHtml +
                        dateHtml +
                        badgeHtml +
                    "</div>" +
                "</div>";
    });

    $("#aspStepper").html(html);
}

$(document).ready(function () {
    $("#btn_closeApprovalStatePanel").on("click", function () {
        $("#approvalStatePanel").removeClass("open");
    });

    $(document).on("click", function (e) {
        if ($("#approvalStatePanel").hasClass("open") && !$(e.target).closest("#approvalStatePanel").length) {
            $("#approvalStatePanel").removeClass("open");
        }
    });
});

// Urutan tahap normal P4D (lihat DOC_CTRL_STATUS di TB_M_SYSTEM):
// Draft(0) -> Checking(1) -> Accepted(2) -> Sent(5)/Partially Sent(6).
// Rejected(3) dan belum-terdaftar ditangani terpisah di bawah.
// Cuma tampilkan alur proses saja, tanpa rincian distribusi per department -
// sudah cukup untuk kebutuhan grid ini (request Hendra 2026-08-15).
var RSP_STAGES = ["DRAFT", "CHECKING", "ACCEPTED", "SENT"];
var RSP_STAGE_LABELS = { "DRAFT": "Draft", "CHECKING": "Checking", "ACCEPTED": "Accepted", "SENT": "Sent" };

function dmOpenRegistrationStatus(row) {
    $("#rspDocumentCode").text(row.DOCUMENT_CODE || "-");
    $("#registrationStatusPanel").addClass("open");

    var value = (row.P4D_STATUS_VAL || "").toUpperCase();
    renderRspStages(value);
}

// The registration of this revision was rejected by QMS (2026-12-10): reason, who, when and the
// markup on the document (wwwroot/js/rejection-card.js, loaded with the history popup).
function dmShowRegistrationRejection(row, $anchor) {
    dmsRejectionCard({
        anchor: $anchor,
        code: row.DOCUMENT_CODE + (row.REVISION != null ? " · Rev. " + row.REVISION : ""),
        next: "Fix the document, then submit it again as a revision. The revision number stays the same.",
        load: function (done) {
            $.ajax({ type: "POST", url: documentMaintenanceConfig.urls.p4dRegistrationInfo, data: { documentTransactionId: row.DOCUMENT_TRANSACTION_ID } })
                .done(function (info) {
                    if (!info || !info.status) { done({ reason: (info && info.message) || "-" }); return; }
                    row._p4dCtrlId = info.ctrlId;
                    done({ reason: info.rejectReason, by: info.rejectedBy, at: info.rejectedAt, markupCount: info.markupCount });
                })
                .fail(function () { done({}); });
        },
        onViewMarkup: row.FILE_PATH ? function () {
            dmsViewDocument(documentMaintenanceConfig.urls.viewAttachment + "&markup=" + encodeURIComponent(row._p4dCtrlId),
                row.FILE_PATH, row.DOCUMENT_TRANSACTION_ID, "1", row);
        } : null
    });
}

function renderRspStages(value) {
    var $wrap = $("#rspStages").empty();

    if (!value) {
        $wrap.append('<div class="rsp-empty">This document has not been registered to P4D yet.</div>');
        return;
    }

    if (value == "DELETED") {
        $wrap.append('<div class="rsp-empty">This registration entry has been deleted.</div>');
        return;
    }

    if (value == "REJECTED") {
        $wrap.append(
            '<div class="rsp-stage rsp-rejected" style="flex:none; width:100%;">' +
                '<div class="rsp-stage-icon"><i class="fa fa-times"></i></div>' +
                '<div class="rsp-stage-label">Rejected by QMS</div>' +
            '</div>'
        );
        return;
    }

    // "PARTIALLY SENT" secara tahapan sama dengan "SENT" (distribusi sudah
    // mulai jalan), bedanya cuma rincian per-department di bawah.
    var normalized = value == "PARTIALLY SENT" ? "SENT" : value;
    var currentIdx = RSP_STAGES.indexOf(normalized);
    if (currentIdx < 0) currentIdx = 0;

    RSP_STAGES.forEach(function (stage, idx) {
        var state = idx < currentIdx ? "done" : (idx == currentIdx ? "current" : "upcoming");
        var icon = state == "done" ? "fa-check" : (state == "current" ? "fa-hourglass-half" : "");

        $wrap.append(
            '<div class="rsp-stage rsp-' + state + '">' +
                '<div class="rsp-stage-icon">' + (icon ? '<i class="fa ' + icon + '"></i>' : (idx + 1)) + '</div>' +
                '<div class="rsp-stage-label">' + RSP_STAGE_LABELS[stage] + '</div>' +
            '</div>'
        );

        if (idx < RSP_STAGES.length - 1) {
            var connectorDone = idx < currentIdx ? "done" : "";
            $wrap.append('<div class="rsp-connector-wrap"><div class="rsp-connector ' + connectorDone + '"></div></div>');
        }
    });

    if (value == "PARTIALLY SENT") {
        $wrap.append('<div class="rsp-empty" style="flex-basis:100%; padding-top:12px;">Partially Sent - not all target departments have been sent yet.</div>');
    }
}

$(document).ready(function () {
    $("#btn_closeRegistrationStatusPanel").on("click", function () {
        $("#registrationStatusPanel").removeClass("open");
    });

    $(document).on("click", function (e) {
        if ($("#registrationStatusPanel").hasClass("open") && !$(e.target).closest("#registrationStatusPanel").length) {
            $("#registrationStatusPanel").removeClass("open");
        }
    });
});

//RECOMMIT DINA
//RECOMMIT DINA 2
var gScreenMode = null;
var gId = null;
var gDocumentId = null;
var gDocumentTypeId = null;
var gDocumentNo = null;
var gIsApproved = null;
var gFilePath = null;
var gApprovalId = null;
var approvalSeq = null;
var approver = null;
var gDocumentName = null;
var gDocumentDepartment = null;
var gDocumentClassified = null;
var gDocumentCreatedDate = null;
var gApprovalMode = null;
var gDocumentLevel = null;
var gDocumentRevision = null;

// Level 4 (Checksheet / Form): approval without signatures; the server applies the same rule.
function isUnsignedLevel(level) {
    return String(level) === "4";
}
var gImpactOther = null;
var gReffNo = null;
var gSourceNo = null;
var documentLevel = null;
var gAttachmentPath = null;
var approvalDetailData = null;
var gTemplateCodes = documentMaintenanceConfig.templateCodes;
var SESSION_POSITION_ID = documentMaintenanceConfig.sessionPositionId;
var SESSION_DIVISION = documentMaintenanceConfig.sessionDivision;
var SESSION_DIVISION_NAME = documentMaintenanceConfig.sessionDivisionName;
var SESSION_DEPARTMENT_ID = documentMaintenanceConfig.sessionDepartmentId;
var SESSION_DEPARTMENT_CODE = documentMaintenanceConfig.sessionDepartmentCode;
var SESSION_DEPARTMENT_NAME = documentMaintenanceConfig.sessionDepartmentName;
var SESSION_SECTION_ID = documentMaintenanceConfig.sessionSectionId;
var SESSION_SECTION_CODE = documentMaintenanceConfig.sessionSectionCode;
var SESSION_SECTION_NAME = documentMaintenanceConfig.sessionSectionName;
// PIC with Departments Handled (or Div Head): may choose Division / Department (2026-11-17).
var CAN_CHOOSE_DEPARTMENT = Number(documentMaintenanceConfig.documentDepartmentCount || 0) > 1;

$(document).ready(function () {
    //Updated By Arie (2023-08-24)
    initRevisionDocumentLookup();
    $('#addEditDocumentNo2').data('select2').$container.addClass('hide');
    setDataSelect2WithParam("addEditDocumentLevel", documentMaintenanceConfig.urls.mSystemGetSystemCodeBySystemType, "- Choose -", "LEVEL_CODE");

    setDataSelect2WithParam("addEditDocumentType", documentMaintenanceConfig.urls.systemValues, "- Choose -", "DOCUMENT_TYPE");
    setDataSelect2("addEditDocumentCode", documentMaintenanceConfig.urls.getDocumentCodeByLevel, "- Choose -");
    setDataSelect2WithParam("addEditClassified", documentMaintenanceConfig.urls.systemValues, "- Choose -", "CLASSIFIED");
    setDataSelect2WithParam("addEditProcessCode", documentMaintenanceConfig.urls.systemValues, "- Choose -", "PROCESS_CODE");
    setDataSelect2WithParam("addEditCompanyCode", documentMaintenanceConfig.urls.systemValues, "- Choose -", "COMPANY_CODE");
    setDataSelect2WithParam("addEditDivision", documentMaintenanceConfig.urls.systemValues, "- Choose -", "DIVISION");
    setDataSelect2WithParam("addEditDepartment", documentMaintenanceConfig.urls.getDocumentDepartments, "- Choose -", "");
    setDataSelect2WithParam("addEditDocumentCreator", documentMaintenanceConfig.urls.getDocumentCreators, "- Choose -", "");
    setDataSelect2("addEditSection", documentMaintenanceConfig.urls.sectionMasterGetSectionCodeAndName, "- Choose -");

    $("#btn_add").on("click", function () {
        onAddPrepare();
    });

    initDownloadTemplateDropdown();

    $("#btn_templateCenter").on("click", function () {
        openTemplateCenter();
    });

    $("#tplSearchInput").on("keyup", function () {
        renderTemplateList(gTemplateListCache);
    });

    $("#btn_edit").on("click", function () {
        onEditPrepare();
    });

    $("#btn_delete").on("click", function () {
        onDeletePrepare();
    });

    $("#btn_save").on("click", function () {
        confirmAddEditData();
    });

    $("#btn_saveEdit").on("click", function () {
        confirmAddEditData();
    });

    $("#btn_cancel").on("click", function () {
        $('#addEditDocumentType').val("").trigger("change");
        reset();
    });

    //$("#btn_delete").on("click", function () {
    //    onDeletePrepare();
    //});

    //$("#btn_edit").on("click", function () {
    //    onEditPrepare();
    //});

    $("#btn_download").on("click", function () {
        onDownload();
    });

    $("#btn_approval").on("click", function () {
        onApprovalPrepare();
    });

    // Tombol di banner status popup Approval List (hanya tampil saat giliran user login)
    $("#btn_approvalReview").on("click", function () {
        var currentRow = getCurrentApprovalRow();
        if (currentRow != null) {
            // the alternate of an either-of-two step approves as themself (the server swaps the two)
            onApprovalForm(currentRow["WORKFLOW_SEQ"], dmIsStepApprover(currentRow) ? gCurrentUsername : currentRow["APPROVER"]);
        }
    });

    $("#btn_approve").on("click", function () {
        gApprovalMode = "approve";
        onApproveRejectPrepare();
    });

    $("#btn_reject").on("click", function () {
        gApprovalMode = "reject";
        onApproveRejectPrepare();
    });

    $("#btn_download_pengesahan").on("click", function () {
        downloadPengesahan();
    });

    // Manual numbering (Jul 2026): refresh prefix preview kalau salah satu
    // field yang membentuk prefix berubah, sementara mode Manual aktif.
    $('#addEditDocumentLevel, #addEditDocumentCode, #addEditDivision, #addEditDepartment, #addEditSection, #addEditProcessCode, #addEditCompanyCode').on('change', function () {
        refreshManualNoPrefix();
    });

    // Fitur "Divisi Terkait" (awalnya SPR/SIPOCOR Level 2 only, request Hendra
    // 2026-08-20; diperluas ke SEMUA Document Code di Level 2, request Hendra
    // 2026-08-22) - muncul kalau Document Level = 2, apapun Document Code-nya.
    // CATATAN: print/export PDF (WriteRelatedDivisionSection) MASIH khusus
    // DOCUMENT_ID==15/SPR (koordinat sel di-hardcode ke template SPR2.xlsx) -
    // tipe dokumen lain bisa isi Divisi Terkait & tersimpan, tapi belum
    // tercetak di PDF sampai template lain disesuaikan.
    $('#addEditDocumentLevel, #addEditDocumentCode').on('change', function () {
        updateRelatedDivisionVisibility();
    });

    // Pratinjau approval chain (2026-11-06) - ikut berubah saat Level,
    // Document Code (kategori), atau Creator berubah.
    // 2026-11-17: also Department / Section - approvers come from the document's department.
    $('#addEditDocumentLevel, #addEditDocumentCode, #addEditDocumentCreator, #addEditDepartment, #addEditSection').on('change', function () {
        scheduleApprovalPreview();
    });
    $('#addEditDivision').on('change', function () {
        lockCreatorDivisionRole();
    });

    // Tutup dropdown peran Related Division kalau klik di luar tombolnya
    // (request Hendra 2026-08-20 revisi ke dropdown) - dibind sekali di
    // sini, bukan di dalam renderRelatedDivisionCheckboxes(), supaya tidak
    // dobel-bind tiap kali tile di-render ulang.
    $(document).on('click', function () { closeRelatedDivisionMenus(); });
    $('#addEditDate').on('change blur', function () {
        refreshManualNoPrefix();
    });

    // Fokus lebih jelas untuk field wajib (Jul 2026) - select2 menyembunyikan
    // <select> aslinya di balik widget sendiri, jadi CSS :required:focus
    // biasa tidak kena. Tandai manual saat widget-nya dibuka/ditutup.
    $('#modalAddEdit').on('select2:open', function (e) {
        var $select = $(e.target);
        if ($select.prop('required')) {
            $select.data('select2').$container.find('.select2-selection').addClass('required-focus');
        }
    });
    $('#modalAddEdit').on('select2:close', function (e) {
        var $select = $(e.target);
        var instance = $select.data('select2');
        if (instance) {
            instance.$container.find('.select2-selection').removeClass('required-focus');
        }
    });
});

function onclickClose() {
    $('#datagridApproval').DataTable({
        "bDestroy": true
    });
}

//update approval - Hafidz Ezio
function onApprovalPrepare() {
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gId = row.DOCUMENT_TRANSACTION_ID;
    gDocumentNo = row.DOCUMENT_CODE;
    gDocumentName = row.DOCUMENT_TRANSACTION_NAME;
    gDocumentDepartment = row.DEPARTMENT_NAME;
    gDocumentClassified = row.CLASSIFIED_VAL;
    gDocumentCreatedDate = row.CREATED_DT;
    gApprovalId = row.APPROVAL_ID;
    gDocumentLevel = row.LEVEL_CODE;
    gDocumentRevision = row.REVISION;

    getApprovalHeader();
    getApprovalDetail();
    getApprovalHistoryDetail();
    getRelatedDivisionAckStatus();
    $("#modalApproval").modal();
}

function getApprovalHeader() {
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getApprovalHeader,
        async: false,
        data: {
            approvalId: gApprovalId
        },
        success: function (result) {
            if (result.status == true) {
                approvalHeaderData = result.data;

                $('#approvalDocumentNo').html(gDocumentNo);
                $('#approvalDocumentName').html(gDocumentName);
                $('#approvalDocumentDepartment').html(gDocumentDepartment);
                $('#approvalDocumentClassified').html(gDocumentClassified);
                $('#approvalCreator').html(approvalHeaderData["CREATOR_NAME"]);
                $('#approvalCreatedDate').html(gDocumentCreatedDate ? moment(gDocumentCreatedDate).format("DD MMM YYYY HH:mm") : "-");

                $('#btn_download_pengesahan').toggle(approvalHeaderData["APPROVAL_STATUS"] == 1);
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            //popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

// Satu sumber kebenaran untuk status per baris approval detail - dipakai
// stepper, tabel Approval Route, dan panel Approval Status supaya warnanya
// konsisten. "current" = ini langkah aktif (WORKFLOW_SEQ == CURRENT_SEQ,
// header masih berjalan); "upcoming" = STATUS 0 tapi belum giliran.
function getApprovalStepState(row) {
    if (row["STATUS"] == 1) return "done";

    if (row["STATUS"] == 0) {
        if (approvalHeaderData != null &&
            approvalHeaderData["CURRENT_SEQ"] == row["WORKFLOW_SEQ"] &&
            approvalHeaderData["APPROVAL_STATUS"] == 0) {
            return "current";
        }
        return "upcoming";
    }

    return "rejected";
}

function approvalStatusPillHtml(state) {
    var cls = "dms-pill-info", icon = "fa-hourglass-half", text = "Pending";

    if (state === "done") { cls = "dms-pill-success"; icon = "fa-check"; text = "Approved"; }
    else if (state === "current") { cls = "dms-pill-warning"; icon = "fa-clock-o"; text = "Waiting"; }
    else if (state === "rejected") { cls = "dms-pill-danger"; icon = "fa-times"; text = "Rejected"; }

    return '<span class="dms-pill ' + cls + '"><i class="fa ' + icon + '"></i> ' + text + '</span>';
}

// Baris approval yang sedang aktif (null kalau approval sudah selesai/ditolak)
function getCurrentApprovalRow() {
    if (approvalHeaderData == null || approvalHeaderData["APPROVAL_STATUS"] != 0) return null;
    return (approvalDetailData || []).filter(function (r) {
        return r["WORKFLOW_SEQ"] == approvalHeaderData["CURRENT_SEQ"];
    })[0] || null;
}

function isMyApprovalTurn() {
    var currentRow = getCurrentApprovalRow();
    return dmIsStepApprover(currentRow);
}

function escapeApprovalHtml(value) {
    return $("<div>").text(value == null ? "" : value).html();
}

// Banner status di atas popup Approval List - dipanggil setelah
// approvalHeaderData & approvalDetailData dua-duanya siap. Tombol
// Approve/Reject hanya muncul kalau sekarang giliran user login.
function updateApprovalStatusPanel() {
    if (approvalHeaderData == null) return;

    var $panel = $('#approvalStatusPanel');
    $panel.removeClass('adf-status-info adf-status-success adf-status-mine adf-status-danger');
    $('#btn_approvalReview').hide();

    var status = approvalHeaderData["APPROVAL_STATUS"];
    var total = (approvalDetailData || []).length;

    if (status == 1) {
        $panel.addClass('adf-status-success');
        $('#approvalStatusIcon').attr('class', 'fa fa-check');
        $('#approvalStatusText').text('Approved');
        $('#approvalStatusHint').text('All ' + total + ' approval steps have been completed.');
    } else if (status == 0) {
        var currentRow = getCurrentApprovalRow();
        var stepText = 'Step ' + approvalHeaderData["CURRENT_SEQ"] + ' of ' + total;

        if (isMyApprovalTurn()) {
            $panel.addClass('adf-status-mine');
            $('#approvalStatusIcon').attr('class', 'fa fa-bell');
            $('#approvalStatusText').text('Waiting for your approval');
            $('#approvalStatusHint').text(stepText + ' - please review this document and approve or reject it.');
            $('#btn_approvalReview').show();
        } else {
            $panel.addClass('adf-status-info');
            $('#approvalStatusIcon').attr('class', 'fa fa-clock-o');
            $('#approvalStatusText').text('Waiting for ' + (currentRow ? currentRow["APPROVER_NAME"] : '-'));
            $('#approvalStatusHint').text(stepText + (currentRow && currentRow["LABEL"] ? ' - ' + currentRow["LABEL"] : ''));
        }
    } else {
        $panel.addClass('adf-status-danger');
        $('#approvalStatusIcon').attr('class', 'fa fa-times');
        $('#approvalStatusText').text('Rejected');
        $('#approvalStatusHint').text('This document was rejected. See the remark in the approval flow below.');
    }
}

function getApprovalDetail() {
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getApprovalDetail,
        async: false,
        data: {
            approvalId: gApprovalId
        },
        success: function (result) {
            if (result.status == true) {
                var data = result.data;
                approvalDetailData = data;
                renderApprovalStepper();
                updateApprovalStatusPanel();
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            //popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function getApprovalHistoryDetail() {
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getApprovalHistoryDetail,
        async: false,
        data: {
            MENU_ID: "M00006-01",
            TRANSACTION_ID: gId
        },
        success: function (result) {
            if (result.status == true) {
                var data = result.data;
                $("#approvalHistoryCount").text(data && data.length ? "(" + data.length + ")" : "");

                $("#historyGrid").dataTable().fnDestroy();
                $('#historyGrid').DataTable({
                    "ordering": false,
                    "oLanguage": { "sEmptyTable": "Data not found." },
                    "scrollCollapse": false,
                    "paging": false,
                    "info": false,
                    "searching": false,
                    "data": data,
                    "columns": [
                        {
                            render: function (data, type, row) {
                                var approved = row["STATUS"] == 1;
                                return '<div class="history-approver">' +
                                    '<div class="history-icon' + (approved ? '' : ' rejected') + '"><i class="fa ' + (approved ? 'fa-check' : 'fa-times') + '"></i></div>' +
                                    '<div><div class="history-name">' + row["APPROVER_NAME"] + '</div>' +
                                    '<div class="history-role">' + (row["LABEL"] || "") + '</div></div>' +
                                    '</div>';
                            }
                        },
                        {
                            render: function (data, type, row) {
                                var approved = row["STATUS"] == 1;
                                var cls = approved ? "dms-pill-success" : "dms-pill-danger";
                                var icon = approved ? "fa-check" : "fa-times";
                                return '<span class="dms-pill ' + cls + '"><i class="fa ' + icon + '"></i> ' + (approved ? "Approved" : "Rejected") + '</span>';
                            }
                        },
                        {
                            render: function (data, type, row) {
                                return row["CHANGED_DT"]
                                    ? moment(row["CHANGED_DT"]).format("DD-MM-YYYY HH:mm:ss")
                                    : '<span class="cell-muted">&ndash;</span>';
                            }
                        },
                        {
                            render: function (data, type, row) {
                                return row["REMARK"] ? row["REMARK"] : '<span class="cell-muted">&ndash;</span>';
                            }
                        },
                    ],
                    "columnDefs": [
                        { "targets": [1], "className": "text-center" },
                        { "width": "150px", "targets": 2 },
                    ]
                });

                $('#modalApproval').on('shown.bs.modal', function () {
                    $("#historyGrid").DataTable().columns.adjust().draw();
                });
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            //popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

// Related Division Acknowledgment (SPR/SIPOCOR Level 2 only, request Hendra
// 2026-08-20) - TERPISAH dari Approval Route/History di atas: Div Head cuma
// konfirmasi "Mengetahui", bukan approval berjenjang (tidak ada opsi reject,
// tidak menyentuh TB_R_APPROVAL_D/H sama sekali). Section disembunyikan
// kalau dokumen ini tidak punya Related Division (data kosong).
var gCurrentUsername = documentMaintenanceConfig.sessionUsername;

function getRelatedDivisionAckStatus() {
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getRelatedDivisionAckStatus,
        data: { documentTransactionId: gId },
        success: function (result) {
            if (result.status == true && result.data && result.data.length > 0) {
                $("#relatedDivisionAckSection").show();
                renderRelatedDivisionAckGrid(result.data);
            } else {
                $("#relatedDivisionAckSection").hide();
            }
        }
    });
}

function renderRelatedDivisionAckGrid(data) {
    $("#relatedDivisionAckGrid").dataTable().fnDestroy();
    $("#relatedDivisionAckGrid").DataTable({
        "ordering": false,
        "oLanguage": { "sEmptyTable": "Data not found." },
        "scrollCollapse": false,
        "paging": false,
        "info": false,
        "searching": false,
        "data": data,
        "columns": [
            {
                render: function (data, type, row) {
                    return '<span class="approver-name">' + row["DIVISION_CODE"] + (row["DIVISION_NAME"] ? " - " + row["DIVISION_NAME"] : "") + '</span>';
                }
            },
            {
                render: function (data, type, row) {
                    return row["HEAD_FULL_NAME"] || '<span class="cell-muted">(Div. Head not assigned)</span>';
                }
            },
            {
                render: function (data, type, row) {
                    return row["ACKNOWLEDGED_FLAG"] == 1
                        ? '<span class="dms-pill dms-pill-success"><i class="fa fa-check"></i> Acknowledged</span>'
                        : '<span class="dms-pill dms-pill-warning"><i class="fa fa-clock-o"></i> Pending</span>';
                }
            },
            {
                render: function (data, type, row) {
                    return row["ACKNOWLEDGED_DT"]
                        ? moment(row["ACKNOWLEDGED_DT"]).format("DD-MM-YYYY HH:mm:ss")
                        : '<span class="cell-muted">&ndash;</span>';
                }
            },
            {
                render: function (data, type, row) {
                    if (row["ACKNOWLEDGED_FLAG"] != 1 && row["HEAD_USERNAME"] === gCurrentUsername) {
                        return '<button class="btn-review" onClick="onAcknowledgeRelatedDivisionPrepare(\'' + row["DIVISION_CODE"] + '\')"><i class="fa fa-check"></i> Acknowledge</button>';
                    }
                    return '<span class="cell-muted">&ndash;</span>';
                }
            }
        ],
        "columnDefs": [
            { "targets": [2], "className": "text-center" },
            { "width": "150px", "targets": 3 },
            { "width": "130px", "targets": 4, "className": "text-center" }
        ]
    });

    $('#modalApproval').on('shown.bs.modal', function () {
        $("#relatedDivisionAckGrid").DataTable().columns.adjust().draw();
    });
}

// "Mengetahui" wajib tanda tangan elektronik (2026-11-06)
function onAcknowledgeRelatedDivisionPrepare(divisionCode) {
    if (isUnsignedLevel(gDocumentLevel)) {
        showConfirmMesg("Acknowledge this document on behalf of division " + divisionCode + "?", function () { onAcknowledgeRelatedDivision(divisionCode, null); }, "Confirmation", "Acknowledge", "Cancel");
        return;
    }
    openSignaturePad({
        title: "Sign to acknowledge",
        document: { code: gDocumentNo, revision: gDocumentRevision, name: gDocumentName },
        role: "Acknowledged · Division " + divisionCode,
        subtitle: "Acknowledge this document on behalf of division " + divisionCode + ".",
        confirmText: "Sign & Acknowledge",
        onSigned: function (sig) { onAcknowledgeRelatedDivision(divisionCode, sig); }
    });
}

function onAcknowledgeRelatedDivision(divisionCode, signature) {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.acknowledgeRelatedDivision,
        data: {
            documentTransactionId: gId,
            divisionCode: divisionCode,
            remark: "",
            SIGN_METHOD: signature ? signature.SIGN_METHOD : "",
            SIGN_DATA: signature ? signature.SIGN_DATA : "",
            SIGN_FONT: signature ? (signature.SIGN_FONT || "") : ""
        },
        success: function (result) {
            popUpProgressHide();
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
                getRelatedDivisionAckStatus();
                getApprovalHeader();
                getApprovalDetail();
                getApprovalHistoryDetail();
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

// Timeline vertikal "Approval Flow" (request Hendra 2026-11-05) - gabungan
// stepper + tabel Approval Route yang dulu terpisah: satu baris per langkah
// (Created + tiap approver) berisi posisi, nama, status, tanggal & remark.
// State per langkah dari getApprovalStepState() supaya sama dengan side panel.
function renderApprovalStepper() {
    if (approvalHeaderData == null || approvalDetailData == null) {
        return;
    }

    var steps = [];
    steps.push({
        stepLabel: "Created",
        name: approvalHeaderData["CREATOR_NAME"] || "-",
        date: gDocumentCreatedDate,
        state: "done",
        pill: '<span class="dms-pill dms-pill-default"><i class="fa fa-pencil"></i> Submitted</span>'
    });

    var sortedDetail = approvalDetailData.slice().sort(function (a, b) {
        return a["WORKFLOW_SEQ"] - b["WORKFLOW_SEQ"];
    });

    sortedDetail.forEach(function (row) {
        if (isCreatorSelfApproval(row, sortedDetail, approvalHeaderData)) return;
        var state = getApprovalStepState(row);
        var mine = state === "current" && dmIsStepApprover(row);
        // a pending either-of-two step names both; once done, the one who acted
        var stepName = row["APPROVER_NAME"] + (row["STATUS"] == "0" && row["ALT_APPROVER_NAME"] ? " / " + row["ALT_APPROVER_NAME"] : "");

        steps.push({
            stepLabel: "Step " + row["WORKFLOW_SEQ"] + (row["LABEL"] ? " · " + row["LABEL"] : ""),
            name: stepName + (mine ? " (You)" : ""),
            date: state === "done" || state === "rejected" ? row["CHANGED_DT"] : null,
            remark: row["REMARK"],
            state: state,
            mine: mine,
            seq: row["WORKFLOW_SEQ"],
            pill: mine
                ? '<span class="dms-pill dp-pill-my-approval"><i class="fa fa-bell"></i> My Approval</span>'
                : approvalStatusPillHtml(state)
        });
    });

    var iconByState = {
        done: '<i class="fa fa-check"></i>',
        current: '<i class="fa fa-clock-o"></i>',
        rejected: '<i class="fa fa-times"></i>'
    };

    var html = "";
    steps.forEach(function (step, idx) {
        var dot = step.mine ? '<i class="fa fa-bell"></i>'
            : (iconByState[step.state] || idx);
        var dateHtml = step.date ? '<div class="adf-flow-date">' + moment(step.date).format("DD MMM YYYY HH:mm") + '</div>' : '';
        var remarkHtml = step.remark
            ? '<div class="adf-flow-remark"><i class="fa fa-comment-o"></i>' + escapeApprovalHtml(step.remark) + '</div>'
            : '';

        html += '<div class="adf-flow-item ' + step.state + (step.mine ? ' mine' : '') + '">' +
                    '<div class="adf-flow-dot">' + dot + '</div>' +
                    '<div class="adf-flow-main">' +
                        '<div class="adf-flow-head">' +
                            '<div class="adf-flow-who">' +
                                '<div class="adf-flow-step">' + escapeApprovalHtml(step.stepLabel) + '</div>' +
                                '<div class="adf-flow-name">' + escapeApprovalHtml(step.name) + '</div>' +
                            '</div>' +
                            '<div class="adf-flow-right">' + step.pill + dateHtml + '</div>' +
                        '</div>' +
                        remarkHtml +
                    '</div>' +
                '</div>';
    });

    $("#approvalFlow").html(html);
}

function onApprovalForm(approval_seq, approver_name) {
    approvalSeq = approval_seq;
    approver = approver_name;
    $("#approvalRemark").val("");
    $("#modalApprovalForm").modal();
}

function maxLengthCheck(object) {
    if (object.value.length > object.maxLength)
        object.value = object.value.slice(0, object.maxLength)
}

function onDownload() {
    download();
}

function download() {
    var link = documentMaintenanceConfig.urls.downloadReportRaw;
    var param = '?DOCUMENT_CODE=null&DOCUMENT_TRANSACTION_NAME=null&DOCUMENT_YEAR=null';

    window.location.href = link + param;
}

var gTemplateListCache = null;

function initDownloadTemplateDropdown() {
    if (!gTemplateCodes || gTemplateCodes.length === 0) return;
    $('#btn_templateCenter').css('display', 'inline-block');
}

// Template Center (2026-11-27): loaded fresh each time it opens (a template uploaded meanwhile
// shows at once), every active category grouped by management system, and the categories
// without a template shown as such instead of left out.
function openTemplateCenter() {
    $('#tplSearchInput').val('');
    $('#tplTableBody').empty();
    $('#tplEmptyState').hide();
    $('#tplLoading').show();
    $('#tplCount').text('');
    $('#modalTemplateCenter').modal('show');

    $.ajax({
        url: documentMaintenanceConfig.urls.getTemplateList,
        type: 'GET',
        cache: false,
        success: function (result) {
            $('#tplLoading').hide();
            if (result.status) {
                gTemplateListCache = result.data || [];
                var available = gTemplateListCache.filter(function (r) { return r.hasFile; }).length;
                $('#tplCount').text(available + ' of ' + gTemplateListCache.length + ' templates available');
                renderTemplateList(gTemplateListCache);
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function () { $('#tplLoading').hide(); }
    });
}

function tplLabel(row) {
    return row.system && row.system !== 'QMS' ? row.system + ' · ' + row.code : row.code;
}

function renderTemplateList(data) {
    var $tbody = $('#tplTableBody');
    $tbody.empty();

    var keyword = ($('#tplSearchInput').val() || '').toLowerCase();
    var filtered = (data || []).filter(function (row) {
        return !keyword
            || tplLabel(row).toLowerCase().indexOf(keyword) !== -1
            || (row.name || '').toLowerCase().indexOf(keyword) !== -1;
    });

    $('#tplEmptyState').toggle(filtered.length === 0);
    if (filtered.length === 0) return;

    var systems = [];
    filtered.forEach(function (r) { if (systems.indexOf(r.system) === -1) systems.push(r.system); });

    systems.forEach(function (system) {
        var rows = filtered.filter(function (r) { return r.system === system; });
        if (systems.length > 1 || system !== 'QMS') {
            $tbody.append($('<tr class="tpl-group"></tr>').append(
                $('<td colspan="5"></td>').text(system + ' · ' + rows.filter(function (r) { return r.hasFile; }).length + ' of ' + rows.length)));
        }
        rows.forEach(function (row) {
            var $tr = $('<tr></tr>').toggleClass('tpl-missing', !row.hasFile);
            $tr.append($('<td></td>').append(
                $('<span class="tpl-doc-code"></span>')
                    .append(row.hasFile ? '<i class="fa fa-file-excel-o"></i>' : '<i class="fa fa-file-o"></i>')
                    .append($('<span></span>').text(tplLabel(row)))
            ));
            $tr.append($('<td></td>').text(row.name));
            if (row.hasFile) {
                $tr.append($('<td class="tpl-format"></td>').text(row.format));
                $tr.append($('<td class="tpl-size"></td>').text(row.sizeKb + ' KB'));
                var $btn = $('<button type="button" class="tpl-btn-download"><i class="fa fa-download"></i> Download</button>');
                $btn.on('click', function () { onDownloadTemplate(row.key); });
                $tr.append($('<td></td>').append($btn));
            } else {
                $tr.append($('<td colspan="3" class="tpl-none"></td>').text('No template yet. Contact Document Control.'));
            }
            $tbody.append($tr);
        });
    });
}

function onDownloadTemplate(code) {
    var link = documentMaintenanceConfig.urls.documentMasterDownloadTemplate;
    window.location.href = link.replace("-1", code);
}

// New opens the New Document page (2026-11-19; it was a popup here).
function onAddPrepare() {
    window.location.href = documentMaintenanceConfig.urls.create;
}

// Empty form in ADD mode; on the New Document page at load.
function initAddForm() {
    gScreenMode = 'ADD';
    $('#addEditDocumentType').val("").trigger("change");

    reset();
    $('#addEditApprovalPreview').hide().empty();
    $('#addEditImpactPanel, #addEditFileCheck').hide().empty();

    gFilePath = null;
}

function generateDocumentNo() {

    //Updated By Arie (2023-08-24)
    $("#addEditDocumentNo").val("AUTOMATIC");
}

// Manual numbering (Jul 2026): toggle antara nomor otomatis ("Generated",
// behavior lama) dan nomor manual - user cuma isi 3 digit terakhir,
// prefix (mis. "ITD/SOP-APP-02/") tetap dibentuk dari master seperti biasa.
function onChangeNumberingMode() {
    var isManual = $('#addEditNumberingModeManual').is(':checked');

    if (isManual) {
        $('#addEditDocumentNo').addClass('hide');
        $('#addEditManualNoGroup').removeClass('hide');
        refreshManualNoPrefix();
    } else {
        $('#addEditDocumentNo').removeClass('hide');
        $('#addEditManualNoGroup').addClass('hide');
        $('#addEditManualSeqNo').val('');
    }
}

// ---------- "Related Division" (awalnya SPR/SIPOCOR Level 2 only, request
// Hendra 2026-08-20; diperluas ke semua Document Code di Level 2, request
// Hendra 2026-08-22) - creator pilih divisi lain yang harus "Mengetahui"
// dokumen ini. Daftar divisinya diambil dari Division Master (bukan dropdown
// Division biasa di form ini - dua sumber itu tidak sinkron), divisi milik
// dokumen sendiri (Main PIC) ditandai & tidak bisa dipilih. ----------
var gRelatedDivisionOptions = null;
var gRelatedDivisionExpanded = false;
// Tile sekarang cuma kode (tanpa nama), jadi 1 baris muat 6 - limit
// dinaikkan ke 18 supaya 17 divisi saat ini muat semua tanpa "Show more"
// (request Hendra 2026-08-20); mekanismenya tetap ada utk jaga-jaga kalau
// daftar divisi bertambah banyak nanti.
var RELATED_DIVISION_VISIBLE_LIMIT = 100;   // 2026-11-19: no search and no "Show more", every division is shown

function updateRelatedDivisionVisibility() {
    var level = $('#addEditDocumentLevel').val();

    var isLevel2 = (level == '2');

    if (isLevel2) {
        $('#adfSectionRelatedDivision').show();
        loadRelatedDivisionCheckboxes();
    } else {
        $('#adfSectionRelatedDivision').hide();
        $('#relatedDivisionCheckboxes').empty();
    }
}

function loadRelatedDivisionCheckboxes() {
    if (gRelatedDivisionOptions !== null) {
        renderRelatedDivisionCheckboxes();
        return;
    }

    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getRelatedDivisionOptions,
        success: function (result) {
            if (result.status) {
                gRelatedDivisionOptions = result.data;
                renderRelatedDivisionCheckboxes();
            }
        }
    });
}

// Label & ikon peran per tile (request Hendra 2026-08-20, revisi jadi
// dropdown) - MAIN_PIC boleh lebih dari satu divisi, RELATED wajib
// Acknowledge ("Mengetahui"). NOTE_RELATED (peran ke-3, cuma informasi)
// SENGAJA DIHAPUS lagi (request Hendra 2026-08-20 revisi ke-3) - karena
// sudah ada peran default "Not Related (-)" sendiri, NOTE_RELATED jadi
// ganda/membingungkan (ejaannya terlalu mirip). Ikon (◎/○/-) SENGAJA
// disamakan dengan marker di export Excel (DocumentMaintenanceController.
// WriteRelatedDivisionSection) supaya konsisten antar tampilan. Satu tile
// cuma bisa punya SATU peran (atau tidak sama sekali, direpresentasikan
// sebagai peran semu "Not Related" - BUKAN nilai yang dikirim ke server,
// cuma dipetakan ke roleCode kosong lewat RD_NOT_RELATED_ICON di bawah).
var RD_ROLES = [
    { code: 'MAIN_PIC', label: 'Main PIC', icon: '◎' },
    { code: 'RELATED', label: 'Related', icon: '○' }
];
var RD_NOT_RELATED_ICON = '-';

function renderRelatedDivisionCheckboxes() {
    var $container = $('#relatedDivisionCheckboxes');
    $container.empty();
    gRelatedDivisionExpanded = false;
    $('#relatedDivisionSearch').val('');

    if (!gRelatedDivisionOptions) return;

    gRelatedDivisionOptions.forEach(function (div, idx) {
        // Cuma tampilkan kode (bukan nama lengkap divisi) - request Hendra
        // 2026-08-20 supaya lebih hemat ruang; nama lengkap tetap ada di
        // atribut title (tooltip hover) & tetap ikut dicocokkan saat search.
        var $col = $('<div class="col-md-2 rd-col"></div>')
            .attr('data-search', (div.code + ' ' + div.name).toLowerCase())
            .attr('data-index', idx);
        var $tile = $('<div class="rd-tile"></div>')
            .attr('title', div.name)
            .attr('data-name', div.name)
            .attr('data-code', div.code)
            .attr('data-role', '');

        // Satu tombol bulat, ICON SAJA (tanpa label teks) yang menampilkan
        // peran terpilih - diklik untuk membuka dropdown pilihan peran
        // (request Hendra 2026-08-20 revisi ke-2, supaya lebih hemat ruang).
        var $btn = $('<button type="button" class="rd-role-btn"></button>')
            .append($('<span class="rd-role-icon"></span>').text(RD_NOT_RELATED_ICON));

        var $menu = $('<div class="rd-role-menu"></div>');
        RD_ROLES.forEach(function (role) {
            $menu.append(
                $('<div class="rd-role-menu-item"></div>')
                    .attr('data-role', role.code)
                    .append($('<span class="rd-role-icon"></span>').text(role.icon))
                    .append($('<span></span>').text(role.label))
                    .on('click', function (e) {
                        e.stopPropagation();
                        setRelatedDivisionRole($tile, role.code);
                        closeRelatedDivisionMenus();
                    })
            );
        });
        // "Not Related" - peran semu (roleCode kosong), diberi ikon yang
        // sama seperti marker "-" di export Excel supaya keempat pilihan
        // konsisten (bukan lagi "Clear selection" polos tanpa ikon).
        $menu.append(
            $('<div class="rd-role-menu-item rd-role-menu-clear"></div>')
                .attr('data-role', '')
                .append($('<span class="rd-role-icon"></span>').text(RD_NOT_RELATED_ICON))
                .append($('<span></span>').text('Not Related'))
                .on('click', function (e) {
                    e.stopPropagation();
                    setRelatedDivisionRole($tile, '');
                    closeRelatedDivisionMenus();
                })
        );

        $btn.on('click', function (e) {
            e.stopPropagation();
            var wasOpen = $menu.hasClass('open');
            closeRelatedDivisionMenus();
            if (!wasOpen) $menu.addClass('open');
        });

        var $select = $('<div class="rd-role-select"></div>').append($btn).append($menu);
        var $info = $('<div class="rd-tile-info"></div>')
            .append($('<b></b>').text(div.code))
            .append($('<span class="rd-lock-label"></span>'));
        $tile.append($info).append($select);
        $col.append($tile);
        $container.append($col);
    });

    applyRelatedDivisionVisibility();
    gLockedCreatorTileCode = null;
    lockCreatorDivisionRole();
}

function closeRelatedDivisionMenus() {
    $('#relatedDivisionCheckboxes .rd-role-menu').removeClass('open');
}

// Set/ubah peran satu tile - dipanggil dari klik item dropdown ("Not
// Related" mengirim roleCode kosong untuk membatalkan pilihan/kembali ke
// default).
function setRelatedDivisionRole($tile, roleCode) {
    $tile.attr('data-role', roleCode || '');
    $tile.removeClass('role-main_pic role-related');
    $tile.find('.rd-role-menu-item').removeClass('active');

    var $btn = $tile.find('.rd-role-btn');
    var role = roleCode ? RD_ROLES.find(function (r) { return r.code === roleCode; }) : null;

    $btn.toggleClass('set', !!role).attr('data-role', roleCode || '');
    $btn.find('.rd-role-icon').text(role ? role.icon : RD_NOT_RELATED_ICON);

    // Item "Not Related" (data-role="") ikut di-highlight saat memang
    // sedang jadi peran aktif tile ini, sama seperti 3 peran lainnya.
    $tile.find('.rd-role-menu-item[data-role="' + (roleCode || '') + '"]').addClass('active');

    if (role) {
        $tile.addClass('role-' + roleCode.toLowerCase());
    }
}

// Tile divisi PEMBUAT dokumen sendiri dikunci selalu Main PIC & read-only
// (request Hendra 2026-08-20 revisi ke-2) - beda dari revisi sebelumnya
// yang cuma menyarankan Main PIC tapi tetap bisa diubah bebas. Divisi lain
// tetap bebas dipilih manual (termasuk boleh ikut jadi Main PIC juga) &
// default-nya tetap kosong/Not Related (-). gLockedCreatorTileCode
// melacak tile mana yang sedang terkunci supaya bisa dibuka lagi (reset ke
// kosong) begitu Division di step Organization diganti ke divisi lain.
var gLockedCreatorTileCode = null;

function lockCreatorDivisionRole() {
    if (gLockedCreatorTileCode) {
        var $prevTile = $('#relatedDivisionCheckboxes .rd-tile[data-code="' + gLockedCreatorTileCode + '"]');
        if ($prevTile.length) {
            $prevTile.removeClass('rd-locked');
            $prevTile.find('.rd-role-btn').prop('disabled', false);
            $prevTile.find('.rd-lock-label').text('');
            setRelatedDivisionRole($prevTile, '');
        }
    }

    var division = $('#addEditDivision').val();
    gLockedCreatorTileCode = division || null;
    if (!division) return;

    var $tile = $('#relatedDivisionCheckboxes .rd-tile[data-code="' + division + '"]');
    if (!$tile.length) return;

    setRelatedDivisionRole($tile, 'MAIN_PIC');
    $tile.addClass('rd-locked');
    $tile.find('.rd-role-btn').prop('disabled', true);
    $tile.find('.rd-lock-label').text('Creator');
    $tile.attr('title', $tile.attr('data-name') + ' - document creator, locked as Main PIC');
}

// Search box & "Show more" (mockup 2026-08-20) - daftar 17 divisi
// ditampilkan max RELATED_DIVISION_VISIBLE_LIMIT dulu; saat user mengetik
// pencarian, batasan itu diabaikan & semua yang cocok ditampilkan.
function applyRelatedDivisionVisibility() {
    var query = $.trim($('#relatedDivisionSearch').val() || '').toLowerCase();
    var $cols = $('#relatedDivisionCheckboxes .rd-col');
    var $showMoreWrap = $('#relatedDivisionShowMore');

    if (query) {
        $cols.each(function () {
            var $c = $(this);
            $c.toggle($c.data('search').indexOf(query) !== -1);
        });
        $showMoreWrap.hide();
        return;
    }

    $cols.each(function () {
        var idx = $(this).data('index');
        $(this).toggle(gRelatedDivisionExpanded || idx < RELATED_DIVISION_VISIBLE_LIMIT);
    });

    if ($cols.length > RELATED_DIVISION_VISIBLE_LIMIT) {
        $showMoreWrap.show();
        $('#relatedDivisionShowMoreText').text(gRelatedDivisionExpanded ? 'Show less' : 'Show more');
        $showMoreWrap.find('i').attr('class', gRelatedDivisionExpanded ? 'fa fa-chevron-up' : 'fa fa-chevron-down');
    } else {
        $showMoreWrap.hide();
    }
}

function filterRelatedDivisionCheckboxes() {
    applyRelatedDivisionVisibility();
}

function toggleRelatedDivisionShowMore() {
    gRelatedDivisionExpanded = !gRelatedDivisionExpanded;
    applyRelatedDivisionVisibility();
}

function getSelectedRelatedDivisions() {
    if (!$('#adfSectionRelatedDivision').is(':visible')) return '';

    var pairs = [];
    $('#relatedDivisionCheckboxes .rd-tile').each(function () {
        var $tile = $(this);
        var role = $tile.attr('data-role');
        if (role) pairs.push($tile.attr('data-code') + ':' + role);
    });
    return pairs.join(',');
}

function resetRelatedDivision() {
    $('#adfSectionRelatedDivision').hide();
    $('#relatedDivisionCheckboxes').empty();
    $('#relatedDivisionSearch').val('');
    gRelatedDivisionExpanded = false;
    gLockedCreatorTileCode = null;
}

var gManualNoPrefixRequestSeq = 0;

// ---------- OCR tahap 2 (2026-11-06): dampak revisi & cek file upload ----------
function insightEsc(s) { return $('<div>').text(s == null ? "" : s).html(); }

// Dokumen lain (termasuk dokumen scan yang dibaca OCR) yang menyebut nomor
// dokumen yang sedang direvisi - bahan pertimbangan dokumen mana yang ikut ditinjau.
function loadDocumentReferences(documentCode) {
    var $panel = $('#addEditImpactPanel').removeClass('has-refs').hide().empty();
    if (!documentCode) return;
    $.ajax({
        type: "GET",
        url: documentMaintenanceConfig.urls.getDocumentReferences,
        data: { documentCode: documentCode },
        success: function (result) {
            if (result.status !== true) return;
            var refs = result.data || [];
            var $title = $('<div class="adf-insight-title"><i class="fa fa-link"></i> Documents that refer to ' + insightEsc(documentCode) + '</div>');
            $panel.append($title);
            if (refs.length === 0) {
                $panel.append('<div class="adf-insight-sub">No other approved document mentions this document number. Revising it should not affect other documents.</div>');
                $panel.show();
                return;
            }
            $panel.addClass('has-refs');
            $title.append('<span class="adf-tag" style="background:#FEF0C7;color:#93370D;">' + refs.length + '</span>');
            $panel.append('<div class="adf-insight-sub">These documents mention this number in their title or content. Check whether they need to be revised together with this document.</div>');
            var codeRe = new RegExp(documentCode.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi');
            refs.forEach(function (r) {
                var open = r.SourceType === "EXTERNAL"
                    ? documentMaintenanceConfig.urls.externalDocumentDownloadAttachment + '?path=' + encodeURIComponent(r.FilePath || "")
                    : documentMaintenanceConfig.urls.viewAttachmentRaw + '?FILE_PATH=' + encodeURIComponent(r.FilePath || "") + '&DOCUMENT_TRANSACTION_ID=' + r.SourceId + '&type=1';
                var name = (r.DocumentCode ? r.DocumentCode + ' - ' : '') + (r.Title || '');
                var meta = [r.SourceType === "EXTERNAL" ? "External" : (r.Revision != null ? "Rev. " + r.Revision : null), r.StatusName, r.DepartmentName].filter(Boolean).join(' · ');
                var snippet = r.Snippet ? '<div class="adf-ref-snip">… ' + insightEsc(r.Snippet).replace(codeRe, function (m) { return '<mark>' + m + '</mark>'; }) + ' …</div>' : '';
                var $ref = $('<div class="adf-ref"><div class="adf-ref-main"><a href="#">' + insightEsc(name) + '</a> <span>' + insightEsc(meta) + '</span>' +
                    (r.ByOcr ? ' <span class="adf-tag">OCR</span>' : '') + snippet + '</div></div>');
                // internal documents open in the in-page viewer (2026-11-18); an external document is a file download
                $ref.find("a").on("click", function (e) {
                    e.preventDefault();
                    if (r.SourceType === "EXTERNAL") window.open(open, "_blank");
                    else dmsOpenDocViewer({ url: open, title: r.DocumentCode || "Document", subtitle: [r.Title, r.Revision != null ? "Rev. " + r.Revision : null].filter(Boolean).join("  ·  ") });
                });
                $panel.append($ref);
            });
            $panel.show();
        }
    });
}

// Cek isi file sebelum disimpan: identik dengan revisi sebelumnya, memuat nomor
// dokumen lain, atau tidak memuat judul. Hanya peringatan, Save tetap bisa.
// 2026-11-27: plus cells too narrow for their value (##### on the approval sheet), shown as
// one card per field with the label from the file, how to fix it, a preview and the template.
var gFileCheckSeq = 0;
var gFileCheckTemplateKey = null;
$(document).on('change', '#addEditDocumentUpload', function () {
    var $box = $('#addEditFileCheck').hide().empty();
    var files = this.files;
    // EDIT too (2026-11-27): a re-uploaded file is checked for cells too narrow (#####)
    if ((gScreenMode !== "ADD" && gScreenMode !== "EDIT") || !files || files.length === 0) return;
    var ext = (files[0].name.split('.').pop() || "").toLowerCase();
    if (ext !== "xls" && ext !== "xlsx") return;

    var data = new FormData();
    data.append("file", files[0]);
    data.append("revisedDocumentCode", $('#addEditDocumentType').val() == "02" ? ($('#addEditDocumentNo').val() || "") : "");
    data.append("title", $('#addEditDocumentName').val() || "");
    data.append("documentId", (($('#addEditDocumentCode').val() || "").split('|')[0]) || "");
    $box.html('<div class="note"><i class="fa fa-spinner fa-spin"></i> Checking file content...</div>').show();

    var seq = ++gFileCheckSeq;
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.checkUploadFile,
        data: data, contentType: false, processData: false,
        success: function (r) {
            if (seq !== gFileCheckSeq) return;
            $box.empty();
            if (r.status !== true) { $box.hide().empty(); return; }
            gFileCheckTemplateKey = r.templateKey || null;
            if (r.autoMark) $box.append(fcAutoMarkCard(r.autoMark));
            var issues = r.widthIssues || [];
            issues.forEach(function (x) { $box.append(fcWidthCard(x)); });
            if (issues.length) {
                $box.append('<p class="fc-foot">You can still save; the approval sheet just looks like the preview until the file is fixed.</p>');
            }
            (r.warnings || []).forEach(function (w) { $box.append('<div class="warn"><i class="fa fa-exclamation-triangle"></i><span>' + insightEsc(w) + '</span></div>'); });
            (r.notes || []).forEach(function (n) { $box.append('<div class="note"><i class="fa fa-info-circle"></i><span>' + insightEsc(n) + '</span></div>'); });
            if (!r.autoMark && issues.length === 0 && (r.warnings || []).length === 0 && (r.notes || []).length === 0) {
                $box.append('<div class="ok"><i class="fa fa-check-circle"></i><span>File content checked - no issues found.</span></div>');
            }
            $box.show();
        },
        error: function () { if (seq === gFileCheckSeq) $box.hide().empty(); }
    });
});

// An old Excel file without DCS_ markers (2026-12-10): Save adds them from the category
// template when every label is found (green card), otherwise Save refuses it (red card).
function fcAutoMarkCard(a) {
    function sheetList(sheets) {
        sheets = sheets || [];
        if (!sheets.length) return '';
        return ' <span class="fc-sheets">' + (sheets.length > 1 ? 'Sheets' : 'Sheet') + ': '
            + insightEsc(sheets.slice(0, 3).join(', ') + (sheets.length > 3 ? ' (+' + (sheets.length - 3) + ')' : '')) + '</span>';
    }
    var template = insightEsc(a.template || 'category');
    var $card;

    if (a.ok) {
        var found = a.found || [];
        $card = $('<section class="fc-card fc-ok"></section>');
        $card.append('<p class="fc-title"><i class="fa fa-magic"></i><span><b>DCS markers will be added automatically</b></span></p>');
        $card.append('<p class="fc-sub">This file has no DCS_ markers. When you save, DCS adds them from the <b>' + template
            + '</b> template, so the document data and signatures print in the right place. The file content is not changed.'
            + (a.moved ? ' Some labels sit in a different row or column than in the template; the markers follow them.' : '') + '</p>');
        var items = found.map(function (x) {
            // label comes quoted from the server ("No. Dokumen" / next to "PROSEDUR")
            return '<li><b>' + insightEsc(x.field) + '</b>: ' + insightEsc(x.label) + sheetList(x.sheets) + '</li>';
        }).join('');
        $card.append('<details class="fc-fix"><summary>What was found (' + found.length + ')</summary><ul>' + items + '</ul></details>');
        $card.append('<p class="fc-actions"><button type="button" class="fc-btn fc-preview"><i class="fa fa-eye"></i> Preview approval sheet</button></p>');
        return $card;
    }

    $card = $('<section class="fc-card fc-bad"></section>');
    $card.append('<p class="fc-title"><i class="fa fa-times-circle"></i><span><b>This file cannot be saved yet</b></span></p>');
    if (!a.attempted) {
        $card.append('<p class="fc-sub">It has no DCS_ markers, and this category has no template to take them from. Ask Document Control to upload the category template.</p>');
        return $card;
    }
    var missing = (a.missing || []).map(function (x) {
        return '<li>' + insightEsc(x.label) + sheetList(x.sheets) + '</li>';
    }).join('');
    $card.append('<p class="fc-sub">It has no DCS_ markers, and DCS could not find these parts of the <b>' + template + '</b> template in it:</p>');
    $card.append('<ul class="fc-missing">' + missing + '</ul>');
    $card.append('<details class="fc-fix"><summary>How to fix</summary><ul>'
        + '<li>Make the labels and signature boxes in the file the same as in the template, or</li>'
        + '<li>download the latest template, copy the content of your document into it, and select it here again.</li></ul></details>');
    if (gFileCheckTemplateKey) {
        $card.append('<p class="fc-actions"><button type="button" class="fc-btn fc-template"><i class="fa fa-download"></i> Latest template</button></p>');
    }
    return $card;
}

function fcWidthCard(x) {
    var sheets = x.sheets || [];
    var sheetText = sheets.slice(0, 3).join(', ') + (sheets.length > 3 ? ' (+' + (sheets.length - 3) + ')' : '');
    var isDate = /DATE/i.test(x.field || '');
    // dates are always printed dd-mm-yyyy and shrunk to fit (2026-11-27): a date card means
    // the cell is so narrow the date would be tiny
    var fix = isDate
        ? '<li>Make the column wider. Dates are always printed as dd-mm-yyyy (e.g. 27-11-2026).</li>'
        : '<li>Make the column wider, or</li><li>use a smaller font in that cell.</li>';
    if (sheets.length > 1) fix += '<li>Do it on every sheet listed: ' + insightEsc(sheets.join(', ')) + '.</li>';
    fix += '<li>Save the file in Excel and select it here again.</li>';

    var $card = $('<section class="fc-card"></section>');
    $card.append('<p class="fc-title"><i class="fa fa-exclamation-triangle"></i><span><b>' + insightEsc(x.label) + '</b> '
        + (isDate ? 'will print very small' : x.isNumber ? 'will print as #####' : 'will be cut off') + '</span></p>');
    $card.append($('<p class="fc-sub"></p>').attr('title', x.detail || '')
        .html('&ldquo;' + insightEsc(x.sample) + '&rdquo; ' + (isDate ? 'only fits its cell in a tiny font.' : 'is too wide for its cell.') + ' <span class="fc-sheets">'
            + (sheets.length > 1 ? 'Sheets' : 'Sheet') + ': ' + insightEsc(sheetText) + '</span>'));
    $card.append('<details class="fc-fix"><summary>How to fix</summary><ul>' + fix + '</ul></details>');

    var $actions = $('<p class="fc-actions"></p>');
    $actions.append('<button type="button" class="fc-btn fc-preview"><i class="fa fa-eye"></i> Preview approval sheet</button>');
    if (gFileCheckTemplateKey) {
        $actions.append('<button type="button" class="fc-btn fc-template"><i class="fa fa-download"></i> Latest template</button>');
    }
    $card.append($actions);
    return $card;
}

// the approval sheet printed from the file just selected (sample data), in a new tab
$(document).on('click', '#addEditFileCheck .fc-preview', function () {
    var input = $('#addEditDocumentUpload')[0];
    if (!input || !input.files || !input.files.length) return;
    var previewWindow = window.open("", "_blank"); // opened first so the popup blocker lets it through
    var $btn = $(this).prop('disabled', true);
    var data = new FormData();
    data.append("file0", input.files[0]);
    // a file without markers is previewed with the ones Save adds from the category template
    data.append("documentId", (($('#addEditDocumentCode').val() || "").split('|')[0]) || "");

    var xhr = new XMLHttpRequest();
    xhr.open("POST", documentMaintenanceConfig.urls.documentMasterPreviewTemplate);
    xhr.responseType = "blob";
    xhr.onload = function () {
        $btn.prop('disabled', false);
        if (xhr.status === 200) {
            previewWindow.location.href = URL.createObjectURL(xhr.response);
        } else {
            previewWindow.close();
            xhr.response.text().then(function (msg) { showErrorMesgGrowl(msg || "Failed to generate preview."); });
        }
    };
    xhr.onerror = function () {
        $btn.prop('disabled', false);
        previewWindow.close();
        showErrorMesgGrowl("Failed to generate preview.");
    };
    xhr.send(data);
});

$(document).on('click', '#addEditFileCheck .fc-template', function () {
    if (gFileCheckTemplateKey) onDownloadTemplate(gFileCheckTemplateKey);
});

// ---------- Pratinjau approval chain (2026-11-06) ----------
var gApprovalPreviewTimer = null;
var gApprovalPreviewSeq = 0;

function scheduleApprovalPreview() {
    clearTimeout(gApprovalPreviewTimer);
    gApprovalPreviewTimer = setTimeout(refreshApprovalPreview, 250);
}

function refreshApprovalPreview() {
    var $box = $('#addEditApprovalPreview');
    var level = $('#addEditDocumentLevel').val();
    var documentId = (($('#addEditDocumentCode').val() || "").split('|')[0]) || "";
    var creator = $('#addEditDocumentCreator').val();

    if (!level || !creator || level == "null" || creator == "null") {
        $box.hide().empty();
        return;
    }

    var requestSeq = ++gApprovalPreviewSeq;
    $.ajax({
        type: "GET",
        url: documentMaintenanceConfig.urls.getApprovalPreview,
        data: {
            levelCode: level, documentId: documentId, creator: creator,
            division: $('#addEditDivision').val() || "",
            departmentId: $('#addEditDepartment').val() || "",
            sectionCode: $('#addEditSection').val() || ""
        },
        success: function (result) {
            if (requestSeq !== gApprovalPreviewSeq) return;
            if (result.status != true || result.ready != true) { $box.hide().empty(); return; }
            renderApprovalPreview(result.steps || []);
        },
        error: function () {
            if (requestSeq !== gApprovalPreviewSeq) return;
            $box.hide().empty();
        }
    });
}

// Approval flow as a timeline (2026-11-19): numbered steps joined by a line, each with its role,
// the approver's name and position; the colour of the circle tells the status.
function renderApprovalPreview(steps) {
    var $box = $('#addEditApprovalPreview').removeClass('has-error').empty();
    var esc = function (s) { return $('<div>').text(s == null ? "" : s).html(); };
    var first = steps[0] || {};

    var $title = $('<div class="adf-ap-title"><i class="fa fa-sitemap"></i> Approval Flow</div>');
    if (first.STATUS == "NO_CREATOR") {
        $box.addClass('has-error').append($title)
            .append('<div class="adf-ap-msg"><i class="fa fa-times-circle"></i> The creator has no position in User Position, so the document cannot be submitted.</div>')
            .show();
        return;
    }
    if (first.STATUS == "NO_WORKFLOW") {
        $box.addClass('has-error').append($title)
            .append('<div class="adf-ap-msg"><i class="fa fa-times-circle"></i> No approval workflow for this level and position (' + esc(first.CREATOR_POSITION) + '). Ask the admin to add it in Approval Workflow Setup.</div>')
            .show();
        return;
    }

    var approvers = steps.filter(function (s) { return s.STATUS != "SKIP" && s.STATUS != "SAME"; }).length;
    $title.append('<span class="adf-ap-count">' + approvers + ' step' + (approvers != 1 ? 's' : '') + '</span>')
        .append('<span class="adf-ap-kind">' + (first.IS_CATEGORY_WORKFLOW ? 'Category workflow' : 'Default workflow') + '</span>');
    $box.append($title);

    var $flow = $('<div class="adf-ap-flow"></div>');
    var missing = [], skipped = [];

    steps.forEach(function (s, i) {
        var state = s.STATUS == "AUTO" ? "done" : s.STATUS == "MISSING" ? "missing"
            : (s.STATUS == "SKIP" || s.STATUS == "SAME") ? "skip" : "next";
        var mark = state == "done" ? '<i class="fa fa-check"></i>' : state == "missing" ? '!' : String(i + 1);
        var name = s.APPROVER ? esc(s.APPROVER_NAME || s.APPROVER)
            : s.STATUS == "MISSING" ? 'Not found' : s.STATUS == "SAME" ? 'Same person' : 'Skipped';
        // One role line (2026-11-27): the step label, plus the position only when the label does
        // not already say it ("Section Head" / "Section Head" was shown twice).
        var label = s.LABEL || s.POSITION_NAME || "";
        var role = label;
        if (s.POSITION_NAME && label.toLowerCase().indexOf(String(s.POSITION_NAME).toLowerCase()) < 0) role += " · " + s.POSITION_NAME;
        if (state == "done") role = "Creator · " + role;
        // most steps are required, so only the exception is marked
        var optional = !s.IS_MANDATORY && state == "next" ? ' <span class="adf-ap-opt">Optional</span>' : '';

        $flow.append(
            '<div class="adf-ap-node ' + state + '">' +
                '<div class="adf-ap-dot">' + mark + '</div>' +
                '<div class="adf-ap-name" title="' + name + '">' + name + '</div>' +
                '<div class="adf-ap-role" title="' + esc(role) + '">' + esc(role) + optional + '</div>' +
            '</div>');
        if (s.STATUS == "MISSING") missing.push(s.POSITION_NAME);
        if (s.STATUS == "SKIP") skipped.push(s.POSITION_NAME);
    });
    $box.append($flow);

    if (missing.length > 0) {
        $box.addClass('has-error').append('<div class="adf-ap-msg"><i class="fa fa-times-circle"></i> Required approver not found: ' + esc(missing.join(", ")) +
            '. Complete User Position before saving.</div>');
    } else if (skipped.length > 0) {
        $box.append('<div class="adf-ap-note"><i class="fa fa-info-circle"></i> Skipped: ' + esc(skipped.join(", ")) + ' (no one holds this position).</div>');
    }
    $box.show();
}

// The text around the manual running number (P9, 2026-11-26). The server returns the counter key:
// "HMMI/PRO/K3L" (number after a '/', 3 digits) or "HMMI/PDM/{#4}/2026" (the number where {#n} is,
// n digits).
function dmShowManualNoParts(key) {
    var $pre = $('#addEditManualNoPrefix'), $suf = $('#addEditManualNoSuffix'), $no = $('#addEditManualSeqNo');
    var m = key ? /^(.*)\{#(\d)\}(.*)$/.exec(key) : null;
    var digits = m ? parseInt(m[2], 10) : 3;
    $pre.text(!key ? '-' : (m ? m[1] : key + '/'));
    $suf.text(m ? m[3] : '').toggleClass('hide', !(m && m[3]));
    $no.attr({ maxlength: Math.max(digits, 3) + 2, placeholder: new Array(digits + 1).join('X') });
}

function refreshManualNoPrefix() {
    if (!$('#addEditNumberingModeManual').is(':checked')) return;

    var documentCodeArray = ($('#addEditDocumentCode').val() || "").split('|');
    var documentId = documentCodeArray[0];

    // Beberapa field pemicu bisa berubah hampir bersamaan (mis. Level lalu
    // Document Code), masing-masing menembak AJAX sendiri - tanpa penanda
    // urutan ini, response yang datang belakangan bisa jadi punya nilai
    // lebih lama (request lebih awal tapi baru selesai duluan), sehingga
    // menimpa prefix yang seharusnya sudah lebih baru & benar.
    var requestSeq = ++gManualNoPrefixRequestSeq;

    $.ajax({
        type: "GET",
        url: documentMaintenanceConfig.urls.getManualNoPrefix,
        data: {
            levelCode: $('#addEditDocumentLevel').val(),
            division: $('#addEditDivision').val(),
            departmentId: $('#addEditDepartment').val(),
            sectionCode: $('#addEditSection').val(),
            documentId: documentId,
            processCode: $('#addEditProcessCode').val(),
            companyCode: $('#addEditCompanyCode').val(),
            documentDate: $('#addEditDate').val(),
            mgmtSystem: $('#addEditMgmtSystem').val() || "",
            parentDocumentCode: dmUsesParent() ? ($('#addEditParentDocument').val() || "") : ""
        },
        success: function (result) {
            if (requestSeq !== gManualNoPrefixRequestSeq) return;
            dmShowManualNoParts(result.status == true ? result.prefix : null);
        },
        error: function () {
            if (requestSeq !== gManualNoPrefixRequestSeq) return;
            dmShowManualNoParts(null);
        }
    });
}

function onChangeDocumentType() {
    reset();
    $('#addEditRenumber').prop('checked', false);
    $('#addEditRenumberGroup').addClass('hide');
    $('#addEditImpactPanel, #addEditFileCheck').hide().empty();  // OCR tahap 2

    if ($('#addEditDocumentType').val() == "01") //NEW
    {
        $('#addEditDocumentType').prop('disabled', false);
        $('#addEditClassified').prop('disabled', true);
        $('#addEditProcessCode').prop('disabled', true);
        $('#addEditCompanyCode').prop('disabled', true);
        // Date sekarang aktif begitu Document Type dipilih (bukan menunggu
        // Document Level) - satu baris dengan Document Type & Document No
        // di step Basic Information, jadi wajar semuanya aktif bersamaan
        // (request Hendra 2026-08-20).
        $('#addEditDate').prop('disabled', false);
        $('#addEditItemChanged').prop('disabled', true);
        $('#addEditExternal').prop('disabled', false);

        $('#addEditDocumentNo').prop('disabled', true);
        $('#addEditDocumentNo2').prop('disabled', true);
        $('#addEditDocumentCode').prop('disabled', true);
        $('#addEditDocumentName').prop('disabled', true);
        $('#addEditDocumentUpload').prop('disabled', true);
        $('#addEditReason').prop('disabled', true);
        $('#addEditSection').prop('disabled', true);
        $('#addEditDocumentCreator').prop('disabled', true);

        $('#addEditReferenceNo').prop('disabled', true);
        $('#addEditImpactToOtherDocument').prop('disabled', true);
        $('#addEditSource').prop('disabled', true);

        generateDocumentNo();

        //Updated By Arie (2023-08-24)
        $('#addEditDocumentNo').removeClass('hide');
        $('#addEditDocumentNo2').data('select2').$container.addClass('hide');
        $('#addEditDocumentLevel').prop('disabled', false);
        $('#addEditNumberingModeGroup').removeClass('hide');
    }

    if ($('#addEditDocumentType').val() == "02") //REVISION
    {
        $('#addEditDocumentType').prop('disabled', false);
        $('#addEditClassified').prop('disabled', true);
        $('#addEditProcessCode').prop('disabled', true);
        $('#addEditCompanyCode').prop('disabled', true);
        $('#addEditDate').prop('disabled', true);
        $('#addEditItemChanged').prop('disabled', false);
        $('#addEditExternal').prop('disabled', false);

        $('#addEditDocumentNo').prop('disabled', false);
        $('#addEditDocumentNo2').prop('disabled', false);
        $('#addEditDocumentCode').prop('disabled', true);
        $('#addEditDocumentName').prop('disabled', true);
        $('#addEditDocumentUpload').prop('disabled', true);
        $('#addEditReason').prop('disabled', false);
        $('#addEditSection').prop('disabled', true);
        $('#addEditDocumentCreator').prop('disabled', true);

        $('#addEditReferenceNo').prop('disabled', true);
        $('#addEditImpactToOtherDocument').prop('disabled', true);
        $('#addEditSource').prop('disabled', true);

        //Updated By Arie (2023-08-24)
        $('#addEditDocumentNo').addClass('hide');
        $('#addEditDocumentNo2').data('select2').$container.removeClass('hide');
        $('#addEditDocumentNo2').val("").trigger("change");
        $('#addEditDocumentLevel').prop('disabled', true);
        $('#addEditNumberingModeGroup').addClass('hide');
    }
}

function onChangeDocumentLevel() {
    if ($('#addEditDocumentType').val() == "01") //NEW
    {
        onChangeDocumentCode();
    }

    dmInitCategoryCombo();
}

// Document Code (category) list: the chosen level, and the categories of the chosen management system
// only (P3, 2026-11-20) - QMS, K3L and ENV each have their own, even with the same code
function dmInitCategoryCombo() {
    var sys = ($('#addEditMgmtSystem').length && $('#addEditMgmtSystem').val()) || "QMS";
    setDataSelect2WithParam("addEditDocumentCode",
        documentMaintenanceConfig.urls.getDocumentCodeByLevel + "?mgmtSystem=" + encodeURIComponent(sys),
        "- Choose -", $('#addEditDocumentLevel').val());
}

// Document No lookup for a revision. Searches the server by number or name
// (debounced), loads 20 rows a page as the list scrolls, and shows the name
// and current revision under each number. The field keeps the number only.
function initRevisionDocumentLookup() {
    var pageSize = 20;
    $("#addEditDocumentNo2").select2({
        ajax: {
            url: documentMaintenanceConfig.urls.getDocumentNoAllowedRevision,
            dataType: 'json',
            delay: 300,
            data: function (params) {
                return { q: params.term, pageLimit: pageSize, page: params.page || 1 };
            },
            processResults: function (data) {
                return {
                    results: data.items || [],
                    pagination: { more: !!data.more }
                };
            }
        },
        allowClear: true,
        placeholder: "Search document number or name",
        width: '100%',
        language: {
            noResults: function () { return "No document available for revision"; },
            searching: function () { return "Searching..."; },
            loadingMore: function () { return "Loading more..."; }
        },
        templateResult: function (item) {
            if (item.loading || !item.id) return item.text;
            var $row = $('<div class="revision-lookup-item"></div>');
            $('<div class="revision-lookup-code"></div>').text(item.text).appendTo($row);
            var meta = (item.name || "") + (item.revision != null ? "  ·  Rev " + item.revision : "");
            if (meta) $('<div class="revision-lookup-name"></div>').text(meta).appendTo($row);
            return $row;
        },
        templateSelection: function (item) { return item.text; }
    }).on('select2:open', function () {
        $('.select2-container--open .select2-search__field').attr('placeholder', 'Type a document number or name...');
    });
}

// Sets an ajax Select2 to exactly one option. select2("trigger", "select") reuses an
// existing <option> with the same value and keeps its old text, so options left by
// earlier fills (login defaults, the previous document) are removed first.
function setSelect2Option(selector, id, text) {
    var $el = $(selector);
    $el.find('option').remove();
    if (id != null && id !== "") {
        $el.append(new Option(text || id, id, true, true));
    }
    $el.trigger('change');
}

function onChangeDocumentNo() {
    gImpactOther = null;
    gReffNo = null;
    gSourceNo = null;

    //Updated By Arie (2023-08-24)
    $("#addEditDocumentNo").val($("#addEditDocumentNo2").val());

    if ($('#addEditDocumentType').val() == "02" && $("#addEditDocumentNo").val() != null && $("#addEditDocumentNo").val() != "" && $("#addEditDocumentNo").val() != "null") //REVISION
    {
        $.ajax({
            type: "POST",
            url: documentMaintenanceConfig.urls.getDataByDocumentNo,
            async: false,
            data: {
                DOCUMENT_CODE: $("#addEditDocumentNo").val()
            },
            success: function (result) {
                if (result.status == true) {
                    var data = result.data;

                    gImpactOther = data.IMPACT_OTHER_FLAG;
                    gReffNo = data.REFERENCE_NO;
                    gSourceNo = data.SOURCE;

                    $("#addEditDocumentLevel").select2("trigger", "select", { data: { id: data.LEVEL_CODE, text: data.LEVEL_CODE } });//.val(data.CLASSIFIED);
                    $("#addEditClassified").select2("trigger", "select", { data: { id: data.CLASSIFIED, text: data.CLASSIFIED + ' - ' + data.CLASSIFIED_VAL } });//.val(data.CLASSIFIED);
                    // Document Code is the category (SOP, IK, ...), stored as "DOCUMENT_ID|LEVEL"
                    // like the list in GetDocumentCodeByLevel - not the document number.
                    setSelect2Option("#addEditDocumentCode", data.DOCUMENT_ID != null ? data.DOCUMENT_ID + "|" + data.LEVEL_CODE : "", data.CATEGORY_CODE);
                    $("#addEditDocumentName").val(data.DOCUMENT_TRANSACTION_NAME);
                    // A revision takes three kinds of fields (2026-11-13):
                    //  1. Identity, copied and locked: level, code, organisation, process,
                    //     classified. These form the document number, so they cannot change.
                    //  2. Copied but editable: document name, external / reference.
                    //  3. New for this revision: date (today), item changed, reason, file,
                    //     creator (the login user, who prepares and signs "Dibuat Oleh").
                    //     Copying them from the previous revision gave its old date and
                    //     reason, and for migrated documents the importer as creator.
                    $("#addEditDivision").select2("trigger", "select", { data: { id: data.DIVISION, text: data.DIVISION + " - " + data.DIVISION_NAME } });
                    // Department change reloads Section and Creator, so it goes before them.
                    $("#addEditDepartment").select2("trigger", "select", { data: { id: data.DEPARTMENT_ID, text: data.DEPARTMENT_CODE + " - " + data.DEPARTMENT_NAME } });

                    // Section of the document being revised, not the login user's section.
                    setSelect2Option("#addEditSection", data.SECTION_CODE, data.SECTION_NAME);
                    setSelect2Option("#addEditProcessCode", data.PROCESS_CODE, data.PROCESS_CODE);

                    // Migrated documents have no Company Code; let the user pick one then.
                    setSelect2Option("#addEditCompanyCode", data.COMPANY_CODE, data.COMPANY_CODE);
                    $('#addEditCompanyCode').prop('disabled', !!data.COMPANY_CODE);

                    var me = result.creator || { id: gCurrentUsername, text: gCurrentUsername };
                    setSelect2Option("#addEditDocumentCreator", me.id, me.text);
                    $('#addEditDocumentCreator').prop('disabled', false);

                    $("#addEditDate").val(moment().format('YYYY-MM-DD'));
                    $('#addEditItemChanged').val("");
                    $('#addEditReason').val("");
                    $('#addEditDocumentUpload').val("");

                    // Required marks follow the level, as for a new document.
                    var revLevel = String(data.LEVEL_CODE);
                    $('#mandatoryMarkProcessCode').toggle(revLevel == "2");
                    $('#mandatoryMarkSection').toggle(revLevel == "3" || revLevel == "4");
                    $('#addEditSection').prop('disabled', true);
                    $('#addEditProcessCode').prop('disabled', true);

                    $('#addEditDocumentName').prop('disabled', false);
                    $('#addEditDate').prop('disabled', false);
                    $('#addEditDocumentUpload').prop('disabled', false);
                    $('#addEditExternal').prop('disabled', false);
                    $('#addEditReferenceNo').prop('disabled', true);

                    if (data.EXTERNAL_FLAG == "1") {
                        $('#addEditImpactToOtherDocument').prop('disabled', false);
                        $("#addEditExternal").prop("checked", true);
                    } else {
                        $('#addEditImpactToOtherDocument').prop('disabled', true);
                        $("#addEditExternal").prop("checked", false);
                    }

                    if (data.IMPACT_OTHER_FLAG == "1") {
                        $("#addEditImpactToOtherDocument").prop("checked", true);
                    } else {
                        $("#addEditImpactToOtherDocument").prop("checked", false);
                    }

                    $('#addEditReferenceNo').val(data.REFERENCE_NO);
                    $('#addEditSource').val(data.SOURCE === "MIGRATION" ? "" : data.SOURCE);  // import marker, not a real source

                    showRenumberOption(data);

                    // Analisis dampak revisi (OCR tahap 2, 2026-11-06)
                    loadDocumentReferences(data.DOCUMENT_CODE);
                } else {
                    showErrorMesgGrowl(result.message);
                }
            },
            error: function (result) {
                //popUpProgressHide();
                showErrorMesgGrowl(result);
            }
        });
    }
}

function onChangeDocumentCode() {
    // Date is NOT level-dependent - it used to be cleared here too, but this
    // function fires on every Document Level change (see onChangeDocumentLevel
    // below), wiping out a date the user already typed just because they
    // picked/changed the level (bug reported by Hendra 2026-08-29).
    $("#addEditDocumentUpload").val('');
    $('#addEditDocumentCode').val("").trigger("change");

    $('#addEditDocumentCode').prop('disabled', false);
    //$('#addEditDivision').prop('disabled', true);
    $('#addEditClassified').prop('disabled', false);

    documentLevel = $("#addEditDocumentLevel").val();

    //showErrorMesgGrowl(selectedDocumentCode);
    //showErrorMesgGrowl(myArray[0]);
    //showErrorMesgGrowl(myArray[1]);

    /*
    -	IF Level = 1
-	Enable :					-	Company Code
                        -	Document Name
                        -	Date
                        -	Document Upload

     -	IF Level = 2
-	Enable :					-	Company Code
                        -	Process Code
                        -	Document Name
                        -	Date
                        -	Document Upload

-	IF Level = 3 or 4
-	Enable :					-	Department
                        -	Section
                        -	Document Name
                        -	Date
                        -	Document Upload

    */

    if (documentLevel == "1") {
        //showErrorMesgGrowl(documentLevel);

        $('#addEditCompanyCode').prop('disabled', false);
        $('#addEditDocumentName').prop('disabled', false);
        $('#addEditDate').prop('disabled', false);
        $('#addEditDocumentUpload').prop('disabled', false);
        // Section stays open at every level (Hendra 2026-11-26): it defaults to the user's section but may differ
        $('#addEditSection').prop('disabled', !$('#addEditDepartment').val());

        $('#addEditProcessCode').prop('disabled', true);
        $('#addEditProcessCode').val("").trigger("change");

        $('#mandatoryMarkProcessCode').hide();
        $('#mandatoryMarkSection').hide();

        //Updated By Arie (2023-08-24)
        //$('#addEditSection').prop('disabled', true);
        //$('#addEditSection').val("").trigger("change");
        //$('#addEditDepartment').prop('disabled', true);
        //$('#addEditSection').prop('disabled', true);
        setPositionState(documentLevel)
    }

    else if (documentLevel == "2") {
        //showErrorMesgGrowl(documentLevel);

        $('#addEditCompanyCode').prop('disabled', false);
        $('#addEditProcessCode').prop('disabled', false);
        $('#addEditDocumentName').prop('disabled', false);
        $('#addEditDate').prop('disabled', false);
        $('#addEditDocumentUpload').prop('disabled', false);
        // Section stays open at every level (Hendra 2026-11-26): it defaults to the user's section but may differ
        $('#addEditSection').prop('disabled', !$('#addEditDepartment').val());

        $('#mandatoryMarkProcessCode').show();
        $('#mandatoryMarkSection').hide();

        //Updated By Arie (2023-08-24)
        //$('#addEditSection').prop('disabled', true);
        //$('#addEditSection').val("").trigger("change");
        //$('#addEditDepartment').prop('disabled', true);
        //$('#addEditSection').prop('disabled', true);
        setPositionState(documentLevel)
    }

    else if (documentLevel == "3" || documentLevel == "4") {
        //showErrorMesgGrowl(documentLevel);

        //Updated By Arie (2023-08-24)
        //$('#addEditDepartment').prop('disabled', false);
        //$('#addEditSection').prop('disabled', false);
        $('#addEditCompanyCode').prop('disabled', false);
        $('#addEditDocumentName').prop('disabled', false);
        $('#addEditDate').prop('disabled', false);
        $('#addEditDocumentUpload').prop('disabled', false);

        //$('#addEditCompanyCode').prop('disabled', true);
        $('#addEditProcessCode').prop('disabled', true);
        $('#addEditProcessCode').val("").trigger("change");

        $('#mandatoryMarkProcessCode').hide();
        $('#mandatoryMarkSection').show();
        setPositionState(documentLevel)
    }
}

function setPositionState(documentLevel) {
    if (documentLevel == 1 || documentLevel == 2)
    {
        // not locked at Level 1-2 any more (Hendra 2026-11-26): default = the user's section, may be changed
        $('#addEditSection').prop('disabled', !$('#addEditDepartment').val());

        if ((documentLevel == 1 || documentLevel == 2) && (SESSION_SECTION_ID == null || SESSION_SECTION_ID == "" || SESSION_SECTION_ID == 0)) {
            $('#addEditSection').val("").trigger("change");
        }

        var departmentId = $('#addEditDepartment').val();

        if (departmentId != null && departmentId != "") {
            $('#addEditDocumentCreator').prop('disabled', false);
        }
    }

    if (documentLevel == 3 || documentLevel == 4) {
        var departmentId = $('#addEditDepartment').val();

        if (departmentId != null && departmentId != "") {
            $('#addEditSection').prop('disabled', false);
            $('#addEditDocumentCreator').prop('disabled', false);
        }
    }

    if (SESSION_DEPARTMENT_ID == null || SESSION_DEPARTMENT_ID == "" || SESSION_DEPARTMENT_ID == 0 || CAN_CHOOSE_DEPARTMENT) {
        var division = $('#addEditDivision').val();

        if (division != null && division != "") {
            $('#addEditDepartment').prop('disabled', false);
        }
    }

    if (SESSION_DIVISION == null || SESSION_DIVISION == "" || SESSION_DIVISION == 0 || SESSION_POSITION_ID == "5" || CAN_CHOOSE_DEPARTMENT) {
        $('#addEditDivision').prop('disabled', false);
    }
}

function setDepartment(val) {
    var division = val;

    if (division != null && division != "") {
        if (SESSION_DIVISION == null || SESSION_DIVISION == "" || SESSION_DIVISION == 0 || SESSION_POSITION_ID == "5" || CAN_CHOOSE_DEPARTMENT) {
            $('#addEditDepartment').prop('disabled', false);
        }

        $('#addEditDepartment').val("").trigger("change");
        setDataSelect2WithParam("addEditDepartment", documentMaintenanceConfig.urls.getDocumentDepartments, "- Choose -", division);
    }
}

function setSection(val) {
    var departmentId = val;

    // any level (2026-11-26): only a department is needed to choose its section
    if (departmentId == null || departmentId == "") {
        $('#addEditSection').prop('disabled', true);
    } else {
        $('#addEditSection').prop('disabled', false);
    }

    $('#addEditSection').val("").trigger("change");
    setDataSelect2WithParam("addEditSection", documentMaintenanceConfig.urls.sectionMasterGetSectionCodeAndNameByDepartment, "- Choose -", departmentId);

    setDocumentCreator(val)
}

function setDocumentCreator(val) {
    var departmentId = val;

    if (departmentId == null || departmentId == "" || documentLevel == null || documentLevel == "") {
        $('#addEditDocumentCreator').prop('disabled', true);
    } else {
        $('#addEditDocumentCreator').prop('disabled', false);
    }

    $('#addEditDocumentCreator').val("").trigger("change");
    setDataSelect2WithParam("addEditDocumentCreator", documentMaintenanceConfig.urls.getDocumentCreators, "- Choose -", val);
}

// ---------- Penanda field wajib yang kosong (2026-11-10) ----------
// Dulu validasi cuma dari SP (sp_DocumentMaintenance_Insert) yang berhenti
// di error PERTAMA dan hanya tampil sebagai growl - user tidak tahu field
// mana yang dimaksud. Sekarang semua field wajib dicek di browser sebelum
// simpan & ditandai merah sekaligus; pesan error server tetap dipetakan ke
// field-nya sebagai cadangan (aturan di sini meniru urutan cek di SP).
function isBlankValue(v) {
    return v == null || v === "null" || String(v).trim() === "";
}

function markFieldInvalid(selector, message) {
    var $el = $(selector);
    if (!$el.length) return;
    var $group = $el.closest('.form-group');
    if (!$group.length) return;
    $group.addClass('adf-invalid');
    // short and on one line (2026-11-19): "Required" fits the narrow fields too; a longer
    // message is cut with an ellipsis and shown whole as the tooltip
    if (!$group.children('.adf-err-msg').length) {
        var text = message || 'Required';
        $('<div class="adf-err-msg">').attr('title', text)
            .append('<i class="fa fa-exclamation-circle"></i> ').append(document.createTextNode(text))
            .appendTo($group);
    }
}

function clearFieldInvalid($group) {
    $group.removeClass('adf-invalid').children('.adf-err-msg').remove();
    dmUpdateErrSummary();
}

// "3 fields need attention" next to Save; it counts down as the user fills them in
function dmUpdateErrSummary() {
    var n = $('#modalAddEdit .form-group.adf-invalid').length;
    $('#adfErrSummary').toggle(n > 0)
        .html('<i class="fa fa-exclamation-triangle"></i> ' + n + (n === 1 ? ' field needs' : ' fields need') + ' attention');
}

// modalSelector: '#modalAddEdit' (New) atau '#modalEdit' (Edit)
function clearAllFieldInvalid(modalSelector) {
    $((modalSelector || '#modalAddEdit') + ' .form-group.adf-invalid').each(function () { clearFieldInvalid($(this)); });
}

function scrollToFirstInvalid(modalSelector) {
    var $first = $((modalSelector || '#modalAddEdit') + ' .form-group.adf-invalid').first();
    if (!$first.length) return;
    $first.get(0).scrollIntoView({ block: 'center', behavior: 'smooth' });
}

// Form Edit (2026-11-10): yang bisa diubah user cuma Document Name, Date &
// panel External. Document No/Revision terkunci, file pengganti opsional.
function validateEditForm() {
    clearAllFieldInvalid('#modalEdit');
    var invalid = 0;
    function req(selector) {
        if (isBlankValue($(selector).val())) { markFieldInvalid(selector); invalid++; }
    }
    req('#editDocumentName');
    req('#editDate');
    if ($('#editExternal').is(':checked')) {
        req('#editReferenceNo');
        req('#editSource');
    }
    if (invalid) scrollToFirstInvalid('#modalEdit');
    return invalid;
}

function validateAddForm() {
    clearAllFieldInvalid();
    var invalid = 0;
    function req(selector, message) {
        if (isBlankValue($(selector).val())) { markFieldInvalid(selector, message); invalid++; }
    }
    function markVisible(selector) {
        return $(selector).length && $(selector).css('display') !== 'none';
    }

    var type = $('#addEditDocumentType').val();
    if (isBlankValue(type)) {
        markFieldInvalid('#addEditDocumentType');
        scrollToFirstInvalid();
        return 1;
    }

    if (type == "02") {
        req('#addEditDocumentNo2', 'Select the document to revise');
        if (invalid) { scrollToFirstInvalid(); return invalid; }
    } else if ($('#addEditNumberingModeManual').is(':checked')) {
        // Manual numbering (Jul 2026): nomor manual kosong = server diam-diam
        // pakai nomor otomatis, jadi tetap ditolak di sini.
        req('#addEditManualSeqNo', 'Enter the manual number, or switch back to Automatic');
    }

    // Management System of a new document (a revision keeps its own, filled in and locked)
    if ($('#addEditDocumentType').val() == "01") req('#addEditMgmtSystem');
    req('#addEditDate');
    req('#addEditDocumentLevel');
    req('#addEditDocumentCode');
    // the process code is asked only where the system's pattern for this level uses it (QMS Level 2),
    // whatever the mark shows (the revision data and the system arrive in two requests, in either order)
    var usesProcess = dmFormatUses($('#addEditDocumentLevel').val(), "PROCESS");
    if (markVisible('#mandatoryMarkProcessCode') && usesProcess) req('#addEditProcessCode');
    req('#addEditClassified');
    req('#addEditDocumentName');
    if ($('#addEditExternal').is(':checked')) {
        req('#addEditReferenceNo');
        req('#addEditSource');
    }
    req('#addEditDivision');
    req('#addEditDepartment');
    if (markVisible('#mandatoryMarkSection')) req('#addEditSection');
    req('#addEditCompanyCode');
    req('#addEditDocumentCreator');
    req('#addEditDocumentUpload', 'Upload the document file');

    dmUpdateErrSummary();
    if (invalid) scrollToFirstInvalid();
    return invalid;
}

// Cadangan: pesan "ERROR: X should not be null" dari SP -> tandai field X.
function markInvalidFromServerMessage(message) {
    if (!message) return;
    var map = [
        ['Document Type', '#addEditDocumentType'],
        ['Document No', $('#addEditDocumentType').val() == "02" ? '#addEditDocumentNo2' : '#addEditDocumentNo'],
        ['Document Level', '#addEditDocumentLevel'],
        ['Document Code', '#addEditDocumentCode'],
        ['Document Name', '#addEditDocumentName'],
        ['Classified', '#addEditClassified'],
        ['Company Code', '#addEditCompanyCode'],
        ['Process Code', '#addEditProcessCode'],
        ['Division Code', '#addEditDivision'],
        ['Department Code', '#addEditDepartment'],
        ['Section', '#addEditSection'],
        ['Date', '#addEditDate'],
        ['Document Creator', '#addEditDocumentCreator'],
        ['Document Upload', '#addEditDocumentUpload']
    ];
    for (var i = 0; i < map.length; i++) {
        if (String(message).indexOf(map[i][0] + ' should not be null') >= 0) {
            markFieldInvalid(map[i][1]);
            scrollToFirstInvalid();
            return;
        }
    }
}

// Tanda merah hilang begitu field-nya diisi/diubah.
$(document).on('input change', '#modalAddEdit .form-group.adf-invalid :input, #modalEdit .form-group.adf-invalid :input', function () {
    var $group = $(this).closest('.form-group');
    if (!isBlankValue($(this).val())) clearFieldInvalid($group);
});
$(document).on('show.bs.modal', '#modalAddEdit, #modalEdit', function (e) {
    if (e.target === this) clearAllFieldInvalid('#' + this.id);
});
// External dimatikan -> Reference No/Source tidak wajib lagi, buang tandanya.
$(document).on('change click', '#addEditExternal, #editExternal', function () {
    if (!$(this).is(':checked')) {
        var prefix = this.id === 'editExternal' ? '#edit' : '#addEdit';
        $(prefix + 'ReferenceNo, ' + prefix + 'Source').each(function () {
            clearFieldInvalid($(this).closest('.form-group'));
        });
    }
});

function confirmAddEditData() {
    if (gScreenMode == "ADD" || gScreenMode == "EDIT") {
        var invalidCount = gScreenMode == "ADD" ? validateAddForm() : validateEditForm();
        if (invalidCount) {
            showErrorMesgGrowl(invalidCount == 1
                ? "Please complete the highlighted field."
                : "Please complete the " + invalidCount + " highlighted fields.");
            return;
        }
    }

    // Dokumen baru yang disimpan oleh pembuatnya sendiri wajib ditandatangani
    // (Draw/Type, 2026-11-06) - dialog tanda tangan sekaligus jadi konfirmasi.
    // Kalau dibuatkan orang lain, kotak pembuat dibiarkan kosong (tidak diwakilkan).
    gCreatorSignature = null;
    var creator = $('#addEditDocumentCreator').val();
    // Level 4 (Checksheet / Form) is approved without signatures (2026-11-09).
    if (gScreenMode == "ADD" && creator && String(creator).toLowerCase() == String(gCurrentUsername).toLowerCase()
        && !isUnsignedLevel($("#addEditDocumentLevel").val())) {
        openSignaturePad({
            title: "Sign as document creator",
            // not numbered yet: the title only
            document: { name: $("#addEditDocumentName").val() },
            role: "Prepared by",
            subtitle: "Your signature will appear in the creator box of the approval sheet.",
            confirmText: "Sign & Save",
            onSigned: function (sig) { gCreatorSignature = sig; addEditData(); }
        });
        return;
    }

    showConfirmMesg("Are you sure you want to continue process?", addEditData, "Confirmation");
}

var gCreatorSignature = null;

function addEditData() {
    popUpProgressShow();
    var data = new FormData();
    data.append("screenMode", gScreenMode);
    if (gScreenMode == "ADD" && gCreatorSignature) {
        appendSignature(data, gCreatorSignature);
    }

    if (gScreenMode == "ADD") {
        var documentId = $('#addEditDocumentId').val();
        var documentType = $('#addEditDocumentType').val();
        var documentNo = $('#addEditDocumentNo').val();
        var classified = $('#addEditClassified').val();
        var documentCode = $('#addEditDocumentCode').val();
        var processCode = $('#addEditProcessCode').val();
        var documentName = $('#addEditDocumentName').val();
        var companyCode = $('#addEditCompanyCode').val();
        var division = $('#addEditDivision').val();
        var department = $('#addEditDepartment').val();
        var section = $('#addEditSection').val();
        var date = $('#addEditDate').val();
        var documentUpload = $('#addEditDocumentUpload').val();
        var itemChanged = $('#addEditItemChanged').val();
        var reason = $('#addEditReason').val();
        var external = $('#addEditExternal').val();
        var referenceNo = $('#addEditReferenceNo').val();
        var source = $('#addEditSource').val();
        var impactToOtherDocument = $('#addEditImpactToOtherDocument').val();
        var levelCode = $('#addEditDocumentLevel').val();
        // Document Code belum dipilih -> val() null; jangan sampai .split() error
        // setelah loading tampil (popup progress jadi tertahan). Biarkan SP yang
        // mengembalikan pesan validasi field kosong.
        var documentCategoryArray = ($('#addEditDocumentCode').val() || '').split('|');
        var documentCreator = $('#addEditDocumentCreator').val();

        if ($('#addEditExternal').is(":checked")) {
            data.append("EXTERNAL_FLAG", '1');
        } else {
            data.append("EXTERNAL_FLAG", '0');
        }

        if ($('#addEditImpactToOtherDocument').is(":checked")) {
            data.append("IMPACT_OTHER_FLAG", '1');
        } else {
            data.append("IMPACT_OTHER_FLAG", '0');
        }

        if (gDocumentId != null && gDocumentId != "null" && gDocumentId != "") {
            data.append("DOCUMENT_TRANSACTION_ID", gDocumentId);
        }

        if (documentType != null && documentType != "null" && documentType != "") {
            data.append("DOCUMENT_TYPE", $('#addEditDocumentType').val());
        }

        if ($('#addEditDocumentType').val() == "02" && $('#addEditRenumber').is(':checked')) {
            data.append("RENUMBER", "true");   // new number at this revision (2026-11-19)
        }

        // Management System of a new document (2026-11-19); a revision keeps its own on the server
        if ($('#addEditDocumentType').val() == "01") {
            data.append("MGMT_SYSTEM", $('#addEditMgmtSystem').val());
            // its parent document, where the level is numbered from one (P2, 2026-11-20; optional)
            if (dmUsesParent() && $('#addEditParentDocument').val()) {
                data.append("PARENT_DOCUMENT_CODE", $('#addEditParentDocument').val());
            }
        }

        if (documentNo != null && documentNo != "null" && documentNo != "") {
            data.append("DOCUMENT_CODE", $('#addEditDocumentNo').val());
        }

        if (classified != null && classified != "null" && classified != "") {
            data.append("CLASSIFIED", $('#addEditClassified').val());
        }

        if (documentCode != null && documentCode != "null" && documentCode != "") {
            data.append("DOCUMENT_CODE", $('#addEditDocumentCode').val());
        }

        if (processCode != null && processCode != "null" && processCode != "") {
            data.append("PROCESS_CODE", $('#addEditProcessCode').val());
        }

        if (documentName != null && documentName != "null" && documentName != "") {
            data.append("DOCUMENT_TRANSACTION_NAME", $('#addEditDocumentName').val());
        }

        if (companyCode != null && companyCode != "null") {
            data.append("COMPANY_CODE", $('#addEditCompanyCode').val());
        }

        if (division != null && division != "null" && division != "") {
            data.append("DIVISION", $('#addEditDivision').val());
        }

        data.append("RELATED_DIVISIONS", getSelectedRelatedDivisions());

        if (department != null && department != "null" && department != "") {
            data.append("DEPARTMENT_ID", $('#addEditDepartment').val());
        }

        if (section != null && section != "null" && section != "") {
            data.append("SECTION_CODE", $('#addEditSection').val());
        }

        if (date != null && date != "null" && date != "") {
            data.append("DOCUMENT_DATE", $('#addEditDate').val());
        }

        if (itemChanged != null && itemChanged != "null" && itemChanged != "") {
            data.append("ITEM_CHANGED", $('#addEditItemChanged').val());
        }

        if (reason != null && reason != "null" && reason != "") {
            data.append("REASON", $('#addEditReason').val());
        }

        if (referenceNo != null && referenceNo != "null" && referenceNo != "") {
            data.append("REFERENCE_NO", $('#addEditReferenceNo').val());
        }

        if (source != null && source != "null" && source != "") {
            data.append("SOURCE", $('#addEditSource').val());
        }

        if (levelCode != null && levelCode != "null" && levelCode != "") {
            data.append("LEVEL_CODE", $('#addEditDocumentLevel').val());
        }

        if (documentCreator != null && documentCreator != "null" && documentCreator != "") {
            data.append("DOCUMENT_CREATOR", $('#addEditDocumentCreator').val());
        }

        if (documentCategoryArray != null && documentCategoryArray != "null" && documentCategoryArray != "") {
            data.append("DOCUMENT_ID", documentCategoryArray[0]);
        }

        if ($('#addEditNumberingModeManual').is(':checked')) {
            data.append("MANUAL_SEQ_NO", $('#addEditManualSeqNo').val());
        }

        if ($('#addEditDocumentUpload').val() != '') {
            //data.append("FILE_PATH", $('#addEditDocumentUpload').val());

            e = ex;
            var files = e.target.files;
            if (files.length > 0) {
                if (window.FormData !== undefined)
                    for (var x = 0; x < files.length; x++) {
                        data.append("FILE_PATH", files[x]);
                    }
            }
        }
    } else if (gScreenMode == "EDIT") {
        var documentId = $('#editDocumentId').val();
        var documentNo = $('#editDocumentNo').val();
        var documentName = $('#editDocumentName').val();
        var date = $('#editDate').val();
        var documentUpload = $('#editDocumentUpload').val();
        var itemChanged = $('#editItemChanged').val();
        var reason = $('#editReason').val();
        var external = $('#editExternal').val();
        var referenceNo = $('#editReferenceNo').val();
        var source = $('#editSource').val();
        var impactToOtherDocument = $('#editImpactToOtherDocument').val();
        var remark = $('#editRemark').val();

        // data.append("DOCUMENT_TRANSACTION_ID", $('#editDocumentId').val());
        // data.append("DOCUMENT_CODE", $('#editDocumentNo').val());
        // data.append("DOCUMENT_TRANSACTION_NAME", $('#editDocumentName').val());
        // data.append("DOCUMENT_DATE", $('#editDate').val());
        // data.append("DOCUMENT_UPLOAD", $('#editDocumentUpload').val());
        // // data.append("ITEM_CHANGED", $('#editItemChanged').val());
        // // data.append("REASON", $('#editReason').val());
        // data.append("REFERENCE_NO", $('#editReferenceNo').val());
        // data.append("SOURCE", $('#editSource').val());

        if ($('#editExternal').is(":checked")) {
            data.append("EXTERNAL_FLAG", '1');
        } else {
            data.append("EXTERNAL_FLAG", '0');
        }

        if ($('#editImpactToOtherDocument').is(":checked")) {
            data.append("IMPACT_OTHER_FLAG", '1');
        } else {
            data.append("IMPACT_OTHER_FLAG", '0');
        }

        if (gDocumentId != null && gDocumentId != "null" && gDocumentId != "") {
            data.append("DOCUMENT_TRANSACTION_ID", gDocumentId);
        }

        if (documentNo != null && documentNo != "null" && documentNo != "") {
            data.append("DOCUMENT_CODE", $('#editDocumentNo').val());
        }

        if (documentName != null && documentName != "null" && documentName != "") {
            data.append("DOCUMENT_TRANSACTION_NAME", $('#editDocumentName').val());
        }

        if (date != null && date != "null" && date != "") {
            data.append("DOCUMENT_DATE", $('#editDate').val());
        }

        // if (itemChanged != null && itemChanged != "null" && itemChanged != "") {
        //     data.append("ITEM_CHANGED", $('#editItemChanged').val());
        // }

        // if (reason != null && reason != "null" && reason != "") {
        //     data.append("REASON", $('#editReason').val());
        // }

        if (referenceNo != null && referenceNo != "null" && referenceNo != "") {
            data.append("REFERENCE_NO", $('#editReferenceNo').val());
        }

        if (source != null && source != "null" && source != "") {
            data.append("SOURCE", $('#editSource').val());
        }

        if (remark != null && remark != "null" && remark != "") {
            data.append("REMARK", $('#editRemark').val());
        }

        if (gFilePath !== null) {
            data.append("FILE_PATH", gFilePath);
        }

        if (gDocumentTypeId != null) {
            data.append("DOCUMENT_ID", gDocumentTypeId);
        }

        if ($('#editDocumentUpload').val() != '') {
            //data.append("FILE_PATH", $('#editDocumentUpload').val());

            e = ex;
            var files = e.target.files;
            if (files.length > 0) {
                if (window.FormData !== undefined)
                    for (var x = 0; x < files.length; x++) {
                        data.append("file", files[x]);
                    }
            }
        }
    }

    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.addEdit,
        contentType: false,
        processData: false,
        data: data,
        success: function (result) {
            //popUpProgressHide();
            if (result.status == true) {
                if (gDmPageMode && gScreenMode == "ADD") {
                    // back to the list, which shows the message (New Document page, 2026-11-19)
                    gDmLeaving = true;
                    try { sessionStorage.setItem("dms.documentMaintenance.flash", result.message || "Document saved."); } catch (e) { }
                    window.location.href = documentMaintenanceConfig.urls.index;
                    return;
                }
                showSuccessMesgGrowl(result.message);
                onSearch();
                popUpProgressHide();
                if (gScreenMode == "ADD") {
                    $("#modalAddEdit").modal('hide');
                } else if (gScreenMode == "EDIT") { $("#modalEdit").modal('hide'); }
            } else {
                showErrorMesgGrowl(result.message);
                if (gScreenMode == "ADD") markInvalidFromServerMessage(result.message);
                popUpProgressHide();
            }
        },
        error: function (result) {
            showErrorMesgGrowl(result);
            popUpProgressHide();
        }
    });

    //reset();
}

$(document).on('change', '#addEditDocumentUpload', function (e) {
    ex = e;

    validateExtension($('#addEditDocumentUpload').val(), ["xlsx", "xls"]);
});

$(document).on('change', '#editDocumentUpload', function (e) {
    ex = e;

    validateExtension($('#editDocumentUpload').val(), ["xlsx", "xls"]);
});

function reset() {
    $('#addEditClassified').val("").trigger("change");
    $('#addEditProcessCode').val("").trigger("change");
    $('#addEditCompanyCode').val("").trigger("change");
    $('#addEditDepartment').val("").trigger("change");
    $('#addEditDivision').val("").trigger("change");
    $('#addEditSection').val("").trigger("change");
    $('#addEditDocumentNo2').val("").trigger("change");
    $('#addEditDocumentLevel').val("").trigger("change");
    $('#addEditDocumentCode').val("").trigger("change");

    setValueFromLogin();

    $('#addEditDate').val(moment().format('YYYY-MM-DD'));
    $('#addEditItemChanged').val("");
    $('#addEditDocumentLevel').val("");
    $('#addEditDocumentNo').val("");
    $('#addEditDocumentName').val("");
    //$('#addEditDocumentUpload').val("");
    $('#addEditReason').val("");
    $('#addEditReferenceNo').val("");
    $('#addEditImpactToOtherDocument').val("");
    $('#addEditSource').val("");

    $("#addEditExternal").prop("checked", false);
    $("#addEditImpactToOtherDocument").prop("checked", false);

    clearDocumentUpload();

    $('#addEditDocumentType').prop('disabled', false);
    $('#addEditClassified').prop('disabled', true);
    $('#addEditProcessCode').prop('disabled', true);
    $('#addEditCompanyCode').prop('disabled', true);
    $('#addEditDate').prop('disabled', true);
    $('#addEditItemChanged').prop('disabled', true);
    $('#addEditExternal').prop('disabled', false);
    $('#addEditDocumentLevel').prop('disabled', true);

    $('#addEditDocumentNo').prop('disabled', true);
    $('#addEditDocumentNo2').prop('disabled', true);
    $('#addEditDocumentCode').prop('disabled', true);
    $('#addEditDocumentName').prop('disabled', true);
    $('#addEditDocumentUpload').prop('disabled', true);
    $('#addEditReason').prop('disabled', true);
    $('#addEditDocumentLevel').prop('disabled', true);

    $('#addEditReferenceNo').prop('disabled', true);
    $('#addEditImpactToOtherDocument').prop('disabled', true);
    $('#addEditSource').prop('disabled', true);

    gFilePath = null;
    documentLevel = null;

    $('#addEditNumberingModeAuto').prop('checked', true);
    $('#addEditNumberingModeGroup').addClass('hide');
    $('#addEditRenumber').prop('checked', false);
    $('#addEditRenumberGroup').addClass('hide');
    $('#addEditDocumentNo').removeClass('hide');
    $('#addEditManualNoGroup').addClass('hide');
    $('#addEditManualSeqNo').val('');
    $('#addEditManualNoPrefix').text('-');
    if (typeof dmClearParentDocument === "function") dmClearParentDocument();
}

function setValueFromLogin() {
    // Divisions a PIC may choose: those of own + handled departments (2026-11-17).
    if (CAN_CHOOSE_DEPARTMENT && SESSION_POSITION_ID != "5") {
        setDataSelect2("addEditDivision", documentMaintenanceConfig.urls.getDocumentDivisions, "- Choose -");
    }
    $('#addEditDivision').prop('disabled', true);
    $('#addEditDepartment').prop('disabled', true);
    $('#addEditSection').prop('disabled', true);
    $('#addEditDocumentCreator').prop('disabled', true);

    if (SESSION_DIVISION != "" && SESSION_DIVISION != null) {
        if (SESSION_POSITION_ID == "5") //if user login position is eo
        {
            setDataSelect2("addEditDivision", documentMaintenanceConfig.urls.departmentMasterGetDivisionByUsername, "- Choose -");
        } else 
        {
            $("#addEditDivision").select2("trigger", "select", {
                data: {
                    id: SESSION_DIVISION,
                    text: SESSION_DIVISION + " - " + SESSION_DIVISION_NAME
                }
            });
        }
    }

    if (SESSION_DEPARTMENT_ID != "" && SESSION_DEPARTMENT_ID != 0) {
        $("#addEditDepartment").select2("trigger", "select", {
            data: {
                id: SESSION_DEPARTMENT_ID,
                text: SESSION_DEPARTMENT_CODE + " - " + SESSION_DEPARTMENT_NAME
            }
        });
    }

    if (SESSION_SECTION_ID != "" && SESSION_SECTION_ID != 0) {
        $("#addEditSection").select2("trigger", "select", {
            data: {
                id: SESSION_SECTION_CODE,
                text: SESSION_SECTION_NAME
            }
        });
    }

    //if (SESSION_DIVISION != "" && SESSION_DIVISION != 0) {
    //    $('#addEditDivision').prop('disabled', true);

    //    if (SESSION_DEPARTMENT_ID != "" && SESSION_DEPARTMENT_ID != 0) {
    //        $('#addEditDepartment').prop('disabled', true);

    //        if (SESSION_SECTION_CODE != "" && SESSION_SECTION_CODE != 0) {
    //            $('#addEditSection').prop('disabled', true);
    //        } else {
    //            $('#addEditSection').prop('disabled', false);
    //        }
    //    } else {
    //        $('#addEditDepartment').prop('disabled', false);
    //    }
    //} else {
    //    $('#addEditDivision').prop('disabled', false);
    //    $('#addEditDepartment').prop('disabled', true);
    //    $('#addEditSection').prop('disabled', true);
    //}
}

$('#addEditExternal').click(function () {
    if ($(this).is(':checked')) {
        $('#addEditReferenceNo').val(gReffNo);
        if (gImpactOther == "1") {
            $("#addEditImpactToOtherDocument").prop("checked", true);
        } else {
            $("#addEditImpactToOtherDocument").prop("checked", false);
        }
        $('#addEditSource').val(gSourceNo);

        $('#mandatoryMarkReferenceNo').show();
        $('#mandatoryMarkSource').show();

        $('#addEditReferenceNo').prop('disabled', false);
        $('#addEditImpactToOtherDocument').prop('disabled', false);
        $('#addEditSource').prop('disabled', false);
    } else {
        $('#addEditReferenceNo').val("");
        $('#addEditImpactToOtherDocument').val("");
        $('#addEditSource').val("");

        $('#mandatoryMarkReferenceNo').hide();
        $('#mandatoryMarkSource').hide();

        $('#addEditReferenceNo').prop('disabled', true);
        $('#addEditImpactToOtherDocument').prop('disabled', true);
        $('#addEditSource').prop('disabled', true);

    }
});

$('#editExternal').click(function () {
    if ($(this).is(':checked')) {
        $('#editReferenceNo').val(gReffNo);
        if (gImpactOther == "1") {
            $("#editImpactToOtherDocument").prop("checked", true);
        } else {
            $("#editImpactToOtherDocument").prop("checked", false);
        }
        $('#editSource').val(gSourceNo);

        $('#mandatoryMarkEditReferenceNo').show();
        $('#mandatoryMarkEditSource').show();

        $('#editReferenceNo').prop('disabled', false);
        $('#editImpactToOtherDocument').prop('disabled', false);
        $('#editSource').prop('disabled', false);
    } else {
        $('#editReferenceNo').val("");
        $("#editImpactToOtherDocument").prop("checked", false);
        $('#editSource').val("");

        $('#mandatoryMarkEditReferenceNo').hide();
        $('#mandatoryMarkEditSource').hide();

        $('#editReferenceNo').prop('disabled', true);
        $('#editImpactToOtherDocument').prop('disabled', true);
        $('#editSource').prop('disabled', true);

    }
});

function onDeletePrepare() {

    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentId = row.DOCUMENT_TRANSACTION_ID;
    gFilePath = row.FILE_PATH;

    showDangerConfirm(deleteMessage("Document", row.DOCUMENT_CODE || row.DOCUMENT_TRANSACTION_NAME), deleteData, "Delete");

}

function deleteData() {
    popUpProgressShow();

    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.deleteData,
        dataType: 'json',
        traditional: true,
        data: {
            DOCUMENT_TRANSACTION_ID: gDocumentId,
            FILE_PATH: gFilePath
        },
        success: function (result) {
            //popUpProgressHide();
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
                popUpProgressHide();
            } else {
                showErrorMesgGrowl(result.message);
                popUpProgressHide();
            }
        },
        error: function (result) {
            //popUpProgressHide();
            showErrorMesgGrowl(result);
            popUpProgressHide();
        }
    });
}

function onEditPrepare() {
    gImpactOther = null;
    gSourceNo = null;
    gReffNo = null;

    $('#editRemark').val("");

    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentId = row.DOCUMENT_TRANSACTION_ID;

    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.getByKey,
        async: false,
        data: {
            DOCUMENT_TRANSACTION_ID: gDocumentId
        },
        success: function (result) {
            if (result.status == true) {
                var data = result.data;
                //showErrorMesgGrowl(data.STATUS);
                if (data.STATUS == "1" || data.STATUS == "5") {
                    showErrorMesgGrowl("Edit is not allowed");
                } else {
                    gScreenMode = 'EDIT';
                    gImpactOther = data.IMPACT_OTHER_FLAG;
                    gReffNo = data.REFERENCE_NO;
                    gSourceNo = data.SOURCE;

                    $('#editDocumentNo').prop('disabled', true);
                    $('#editRevision').prop('disabled', true);

                    $('#modalEdit-title').html("Edit Document");
                    $('#modalEdit-subtitle').text(data.DOCUMENT_CODE + " • Rev. " + data.REVISION);
                    updateEditStatusPanel(data);
                    $('#editDocumentId').val(data.DOCUMENT_TRANSACTION_ID);
                    $('#editDocumentNo').val(data.DOCUMENT_CODE);
                    $('#editRevision').val(data.REVISION);
                    $('#editDocumentName').val(data.DOCUMENT_TRANSACTION_NAME);
                    $('#editDate').val(data.DOCUMENT_DATE.substring(0, 10));
                    $('#editItemChanged').val(data.ITEM_CHANGED);
                    $('#editReason').val(data.REASON);

                    gFilePath = data.FILE_PATH;
                    gDocumentTypeId = data.DOCUMENT_ID;

                    updateEditCurrentFileDisplay(data.FILE_PATH);
                    if (data.FILE_PATH != null && documentMaintenanceConfig.deleteFilePathFlag != "False") {
                        $('#btn_delete_filepath').show();
                    } else {
                        $('#btn_delete_filepath').hide();
                    }

                    if (data.EXTERNAL_FLAG == "1") {
                        $("#editExternal").prop("checked", true);
                        $('#editReferenceNo').prop('disabled', false);
                        $('#editSource').prop('disabled', false);
                        $('#editImpactToOtherDocument').prop('disabled', false);

                        $('#mandatoryMarkEditReferenceNo').show();
                        $('#mandatoryMarkEditSource').show();
                    } else {
                        $("#editExternal").prop("checked", false);
                        $('#editReferenceNo').prop('disabled', true);
                        $('#editSource').prop('disabled', true);
                        $('#editImpactToOtherDocument').prop('disabled', true);

                        $('#mandatoryMarkEditReferenceNo').hide();
                        $('#mandatoryMarkEditSource').hide();
                    }

                    if (data.IMPACT_OTHER_FLAG == "1") {
                        $("#editImpactToOtherDocument").prop("checked", true);
                    } else {
                        $("#editImpactToOtherDocument").prop("checked", false);
                    }

                    $('#editReferenceNo').val(data.REFERENCE_NO);
                    $('#editSource').val(data.SOURCE);

                    $("#modalEdit").modal();
                    $('#modalEdit').on('shown.bs.modal', function () {
                        $('#editDocumentName').focus();
                    });
                }
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            //popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function onclickDistribution(documentTransactionId) {
    $('#modalDistribution-title').html("Document Master Distribution");

    $("#datagridDistribution").dataTable().fnDestroy();
    $('#datagridDistribution').DataTable({
        "ordering": false,
        "oLanguage": { "sEmptyTable": "Data not found." },
        "dom": "<t><r><'row mt-10'<'col-lg-2'i><'col-lg-1'><'col-lg-5'l><'col-lg-4'p>>",
        "processing": true,
        "serverSide": true,
        "ajax": {
            "url": documentMaintenanceConfig.urls.p4DMaintenanceSearchDocumentApproval,
            "type": "POST",
            "datatype": "json",
            "data": function (d) {
                d.DOCUMENT_TRANSACTION_ID = documentTransactionId
            },
        },
        "columnDefs": [
            {
                "targets": [0],
                "className": "text-center",
            },
            {
                "targets": [1],
                "className": "text-left",
            },
            {
                "targets": [2],
                "className": "text-left",
            },
            {
                "targets": [3],
                "className": "text-right",
            }
            ,
            {
                "targets": [4],
                "className": "text-center",
            }
        ],
        "columns": [
            {
                render: function (data, type, row, meta) {
                    return meta.row + meta.settings._iDisplayStart + 1;
                }
            },
            {
                render: function (data, type, row) {
                    return row["DIVISION"] + " - " + row["DIVISION_NAME"];
                }
            },
            {
                render: function (data, type, row) {
                    return row["DEPARTMENT_CODE"] + " - " + row["DEPARTMENT_NAME"];
                }
            },
            { "data": "DATE", "name": "DATE" },
            {
                render: function (data, type, row) {
                    if (row["STATUS"] == 1) {
                        return '<span class="label label-success">' + row["STATUS_DISPLAY"] + '</span>';
                    } else {
                        return '<span class="label label-danger">' + row["STATUS_DISPLAY"] + '</span>';
                    }
                }
            },
        ],
        "fnDrawCallback": function (oSettings) {
            $('#datagridDistribution tbody > tr').removeClass('selected');
            $('.grid-checkbox').not(this).prop('checked', false);

            $("th").removeClass('sorting_asc');
        }
    });

    $("#datagridDistribution").on("click", "tbody tr", function (e) {
        if (event.target.type !== 'checkbox') {
            $(':checkbox', this).trigger('click');
        }
    });

    $("#datagridDistribution").on('change', "input[type='checkbox']", function (e) {
        $('#datagridDistribution tbody > tr').removeClass('selected');
        $('.grid-checkbox').not(this).prop('checked', false);
    });

    $("#modalDistribution").modal();
}

// "Step 2 of 3 · Checked" for the signature dialog - numbered like the approval stepper
// (Step = WORKFLOW_SEQ), out of the last step of the flow.
function dmApprovalStepRole(seq) {
    if (!approvalDetailData || !approvalDetailData.length) return "Approver";
    var last = Math.max.apply(null, approvalDetailData.map(function (r) { return Number(r["WORKFLOW_SEQ"]) || 0; }));
    var row = approvalDetailData.filter(function (r) { return String(r["WORKFLOW_SEQ"]) === String(seq); })[0];
    var label = row && row["LABEL"] ? " · " + row["LABEL"] : "";
    return row ? "Step " + row["WORKFLOW_SEQ"] + " of " + last + label : "Approver" + label;
}

// Approve wajib tanda tangan elektronik (Draw/Type, 2026-11-06) - dialognya
// sekaligus jadi konfirmasi; Reject tetap pakai konfirmasi biasa.
function onApproveRejectPrepare() {
    if (gApprovalMode == "approve" && isUnsignedLevel(gDocumentLevel)) {
        showConfirmMesg("Approve Document \"" + confirmText(gDocumentNo) + "\"?", function () { onApproveReject(null); }, "Confirmation", "Approve", "Cancel");
        return;
    }
    if (gApprovalMode == "approve") {
        openSignaturePad({
            title: "Sign to approve",
            document: { code: gDocumentNo, revision: gDocumentRevision, name: gDocumentName },
            role: dmApprovalStepRole(approvalSeq),
            subtitle: "Your signature will appear on the approval sheet of this document.",
            confirmText: "Sign & Approve",
            onSigned: function (sig) { onApproveReject(sig); }
        });
        return;
    }
    showWarningConfirm("Reject Document \"" + confirmText(gDocumentNo) + "\"?", function () { onApproveReject(null); }, "Reject");
}

function onApproveReject(signature) {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: documentMaintenanceConfig.urls.approveReject,
        async: false,
        data: {
            approvalId: gApprovalId,
            workflowSeq: approvalSeq,
            approver: approver,
            remark: $('#approvalRemark').val(),
            mode: gApprovalMode,
            DOCUMENT_TRANSACTION_ID: gId,
            SIGN_METHOD: signature ? signature.SIGN_METHOD : "",
            SIGN_DATA: signature ? signature.SIGN_DATA : "",
            SIGN_FONT: signature ? (signature.SIGN_FONT || "") : "",
        },
        success: function (result) {
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
                getApprovalHeader();
                getApprovalDetail();
                getApprovalHistoryDetail();
                popUpProgressHide();
                $("#modalApprovalForm").modal('hide');
            } else {
                popUpProgressHide();
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function onDownloadAttachment(attachment, documentId) {
    gAttachmentPath = attachment;
    gDocumentId = documentId;
    downloadAttachment();
}

function downloadAttachment() {
    if (gAttachmentPath !== "null" && gAttachmentPath !== null) {
        var link = documentMaintenanceConfig.urls.downloadAttachment;
        link = link.replace("-1", gAttachmentPath);
        link = link.replace("-2", gDocumentId);
        window.location.href = link;
    } else {
        showErrorMesgGrowl("This data does not have an attachment");
    }
}

function onViewAttachment(attachment, documentId, row) {
    gAttachmentPath = attachment;
    gDocumentId = documentId;
    // in-page book viewer, the same in every menu (2026-11-18)
    dmsViewDocument(documentMaintenanceConfig.urls.viewAttachment, attachment, documentId, "1", row);
}

function onExcelPreview(filePath) {
    if (filePath !== "null" && filePath !== null) {
        var link = documentMaintenanceConfig.urls.excelViewerPreview;
        link = link.replace("-1", encodeURIComponent(filePath));
        window.open(link, '_blank');
    } else {
        showErrorMesgGrowl("This data does not have an attachment");
    }
}

function downloadPengesahan() {
    var link = documentMaintenanceConfig.urls.downloadPengesahan;
    link = link.replace("-1", gId);
    link = link.replace("-2", gApprovalId);
    window.location.href = link;
}

// Document Log: onclickLog() lives in document-log-popup.js (Views/Shared/_DocumentLogPopup.cshtml).

// ---------- Revision with a new document number (Organization Change tahap 3, 2026-11-19) ----------
// QMS: after a reorganisation the number may stay; it may change at a revision, with the old
// number as the reference. The new number is made from the current owner (division, department,
// section, category) when the revision is saved; the revision number continues.
var gRenumberData = null;

function showRenumberOption(data) {
    gRenumberData = data;
    $('#addEditRenumber').prop('checked', false);
    $('#addEditRenumberGroup').removeClass('hide');
    updateRenumberHint();
}

// the number still carries a code that is not the owner's department any more
function renumberSuggested(data) {
    var code = (data.DOCUMENT_CODE || "").toUpperCase(), dept = (data.DEPARTMENT_CODE || "").toUpperCase();
    return dept && code.indexOf(dept) < 0;
}

function updateRenumberHint() {
    var data = gRenumberData || {}, on = $('#addEditRenumber').is(':checked');
    var $h = $('#addEditRenumberHint').empty().removeClass('adf-renumber-warn');
    if (on) {
        $h.text("New " + (data.DIVISION || "") + "/" + (data.DEPARTMENT_CODE || "") + " number on save. Reference: " + data.DOCUMENT_CODE + "."
            + (String(data.LEVEL_CODE) == "3" || String(data.LEVEL_CODE) == "4" ? " Check the Section." : ""));
    } else if (renumberSuggested(data)) {
        $h.addClass('adf-renumber-warn').text("Number uses an old department code (now " + data.DEPARTMENT_CODE + "). Optional.");
    } else {
        $h.text("Optional.");
    }
}

function onChangeRenumber() {
    var level = String((gRenumberData || {}).LEVEL_CODE);
    // the section is part of the new number of a level 3 / 4 document: allow choosing the current one
    $('#addEditSection').prop('disabled', !($('#addEditRenumber').is(':checked') && (level == "3" || level == "4")));
    updateRenumberHint();
}

// ---------- New Document page (DocumentMaintenance/Create, 2026-11-19) ----------
// The form used to be a popup on the list. On its own page it has a URL (also ?revise=CODE),
// survives a refresh warning, and returns to the list after saving.
var gDmDirty = false;     // the user changed something since the page opened
var gDmLeaving = false;   // leaving on purpose (saved, or confirmed discard)

function dmBackToList() {
    if (!gDmDirty) {
        gDmLeaving = true;
        window.location.href = documentMaintenanceConfig.urls.index;
        return;
    }
    showConfirmMesg("The document is not saved. Leave this page and discard what you entered?", function () {
        gDmLeaving = true;
        window.location.href = documentMaintenanceConfig.urls.index;
    }, "Discard Changes", "Leave", "Stay", null, "msg-danger");
}

$(document).ready(function () {
    // list page: the message of a document saved on the New Document page
    if (!gDmPageMode) {
        try {
            var flash = sessionStorage.getItem("dms.documentMaintenance.flash");
            if (flash) {
                sessionStorage.removeItem("dms.documentMaintenance.flash");
                showSuccessMesgGrowl(flash);
            }
        } catch (e) { }
        return;
    }

    initAddForm();
    initDownloadTemplateDropdown();
    $("#btn_templateCenter").off("click").on("click", function () { openTemplateCenter(); });

    // ?revise=CODE: open as a revision of that document
    var revise = documentMaintenancePage.revise;
    if (revise) {
        $("#addEditDocumentType").select2("trigger", "select", { data: { id: "02", text: "Revision" } });
        setSelect2Option("#addEditDocumentNo2", revise, revise);
    } else {
        $("#addEditDocumentType").focus();
    }

    // what the user types, ticks or picks counts as unsaved input; defaults the form fills in
    // by itself while loading do not (select2 passes the mouse/key event only for a user pick)
    $("#modalAddEdit").on("input change", ":input", function (e) {
        if (e.originalEvent) gDmDirty = true;
    });
    $("#modalAddEdit").on("select2:select select2:unselect", function (e) {
        if (e.params && e.params.originalEvent) gDmDirty = true;
    });
    $("#addEditDropzone").on("drop", function () { gDmDirty = true; });
    $("#btn_cancel, #btn_backToList").on("click", dmBackToList);


    window.addEventListener("beforeunload", function (e) {
        if (gDmDirty && !gDmLeaving) {
            e.preventDefault();
            e.returnValue = "";
        }
    });
});


// New Document page: the card fills the screen down to the same bottom gap as the grid card of
// the list page (computeGridHeight leaves 40px under the grid, the pager sits inside the card).
function dmSizePageCard() {
    if (!gDmPageMode) return;
    var $card = $("#modalAddEdit.adf-page > .modal-content");
    if (!$card.length || dmsIsPhone()) { $card.css("min-height", ""); return; }
    var footer = $("#divFooter").outerHeight(true) || 0;
    var h = Math.max(420, $(window).height() - $card.offset().top - footer - 16);
    $card.css("min-height", h);
    // never a page scroll bar: take off whatever still sticks out (page padding below the card)
    var over = document.documentElement.scrollHeight - window.innerHeight;
    if (over > 0) $card.css("min-height", Math.max(420, h - over));
}
$(document).ready(function () {
    if (!gDmPageMode) return;
    dmSizePageCard();
    $(window).on("resize", dmSizePageCard);
    $(window).on("load", dmSizePageCard);   // fonts and dropdowns can change the height a little
});

// ---------- Management System in the form (2026-11-19) ----------
// QMS / K3L / ...: the systems the user may create in. A system with its own number code (K3L)
// puts that code where a QMS Level 2 number has the process code, so Process Code is not asked.
// A revision shows the system of its document, locked: it keeps it.
var gMgmtSystems = [];
var gMgmtRevisionSystem = null;   // the system of the document being revised

function dmMgmtSystemOf(code) {
    if (gMgmtRevisionSystem && gMgmtRevisionSystem.Code === code) return gMgmtRevisionSystem;
    return gMgmtSystems.filter(function (s) { return s.Code === code; })[0] || null;
}

function loadMgmtSystemOptions() {
    $.getJSON(documentMaintenanceConfig.urls.getMgmtSystemOptions).done(function (result) {
        gMgmtSystems = (result && result.status === true && result.items) || [];
        fillMgmtSystemSelect(null);
    });
}

// selected = a code to show (a revision's system); null = the default for a new document.
// keepCode = the system the user already picked, kept when it is still in the list.
function fillMgmtSystemSelect(selected, keepCode) {
    var $sel = $('#addEditMgmtSystem');
    if (!$sel.length) return;
    var list = gMgmtSystems.slice();
    if (selected && !list.some(function (s) { return s.Code === selected.Code; })) list.push(selected);
    $sel.empty();
    // empty option = the "- Choose -" placeholder, like the other fields; code only (name = tooltip)
    $('<option>').val('').appendTo($sel);
    list.forEach(function (s) { $('<option>').val(s.Code).text(s.Code).attr('title', s.Name).appendTo($sel); });
    // a revision shows its own system; a user with one system gets it; otherwise the user chooses
    var kept = keepCode && list.some(function (s) { return s.Code === keepCode; }) ? keepCode : '';
    var value = selected ? selected.Code : (list.length === 1 ? list[0].Code : kept);
    $sel.val(value);
    // a revision keeps its system; a single choice needs no picking
    $sel.prop('disabled', !!selected || list.length <= 1);
    dmInitMgmtSystemSelect2();
    $sel.trigger('change.select2');
    applyMgmtSystemRules();
}

// select2 like the other fields: "- Choose -" until picked, codes only. No search box: there are only a few systems.
function dmInitMgmtSystemSelect2() {
    var $sel = $('#addEditMgmtSystem');
    if ($sel.data('select2')) return;
    // code only, in the field and in the list (the name is the tooltip)
    var $modal = $sel.closest('.modal');
    $sel.select2({
        width: '100%',
        placeholder: '- Choose -',
        allowClear: true,   // the "x" like the other combos (not shown while a revision locks it)
        minimumResultsForSearch: Infinity,
        dropdownParent: $modal.length ? $modal : $(document.body)
    });
}

// The number format of a level in the chosen system (P9, 2026-11-26): its template, e.g.
// {COMPANY}/{CATEGORY}/{PROCESS}/{SEQ:3}. The form asks the parts the template uses ({PROCESS},
// {PARENT}) instead of testing pattern codes. No system yet = the QMS formats.
var DM_QMS_TEMPLATES = ["{COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}", "{COMPANY}/{CATEGORY}/{PROCESS}/{SEQ:3}",
    "{DIVISION}/{CATEGORY}-{DEPARTMENT}-{SECTION}/{SEQ:3}", "{DIVISION}/{CATEGORY}-{DEPARTMENT}-{SECTION}/{SEQ:3}"];
function dmNumberTemplate(level) {
    var i = parseInt(level, 10) - 1;
    if (!(i >= 0 && i < 4)) return null;
    var sys = dmMgmtSystemOf($('#addEditMgmtSystem').val());
    return (sys && sys.Templates && sys.Templates[i]) || DM_QMS_TEMPLATES[i];
}
// whether the format of a level holds a part, e.g. dmFormatUses(2, "PROCESS")
function dmFormatUses(level, token) {
    return (dmNumberTemplate(level) || "").indexOf("{" + token + "}") >= 0;
}

// a new document (not a revision, not the Edit of a draft) whose level is numbered from a parent
function dmUsesParent() {
    return $('#addEditDocumentType').val() == "01" && gScreenMode !== 'EDIT'
        && dmFormatUses($('#addEditDocumentLevel').val(), "PARENT");
}

function applyMgmtSystemRules() {
    var level = String($('#addEditDocumentLevel').val());
    // Process Code is asked where the level's format holds {PROCESS} (QMS Level 2 by default, P9: any level)
    if ($('#addEditDocumentType').val() == "01" && gScreenMode !== 'EDIT' && /^[1-4]$/.test(level)) {
        if (dmFormatUses(level, "PROCESS")) {
            $('#mandatoryMarkProcessCode').show();
            $('#addEditProcessCode').prop('disabled', false);
        } else {
            $('#mandatoryMarkProcessCode').hide();
            $('#addEditProcessCode').val(null).trigger('change.select2').prop('disabled', true);
        }
    } else if (level == "2" && !dmFormatUses(level, "PROCESS")) {
        $('#mandatoryMarkProcessCode').hide();
    }
    // a form numbered from its parent shows the parent where Process Code would be (never used at that level)
    var usesParent = dmUsesParent();
    $('#adfProcessCodeGroup').toggle(!usesParent);
    $('#adfParentDocumentGroup').toggle(usesParent);
    if (!usesParent) dmClearParentDocument();
    refreshManualNoPrefix();
}

function dmClearParentDocument() {
    var $p = $('#addEditParentDocument');
    if ($p.find('option').length) $p.find('option').remove().end().trigger('change.select2');
}

// Parent Document lookup: Level 2-3 documents of the chosen system, by number or name (optional)
function dmInitParentDocumentLookup() {
    var $p = $('#addEditParentDocument');
    if (!$p.length || $p.data('select2')) return;
    var $modal = $p.closest('.modal');
    $p.select2({
        ajax: {
            url: documentMaintenanceConfig.urls.getParentDocuments,
            dataType: 'json',
            delay: 300,
            data: function (params) { return { mgmtSystem: $('#addEditMgmtSystem').val() || "", q: params.term || "" }; },
            processResults: function (data) { return { results: (data && data.items) || [] }; }
        },
        allowClear: true,
        placeholder: "- No parent -",
        width: '100%',
        dropdownParent: $modal.length ? $modal : $(document.body),
        language: {
            noResults: function () { return "No Level 2-3 document in this system"; },
            searching: function () { return "Searching..."; }
        },
        templateResult: function (item) {
            if (item.loading || !item.id) return item.text;
            var $row = $('<div class="parent-lookup-item"></div>');
            var $code = $('<div class="parent-lookup-code"></div>').text(item.text).appendTo($row);
            if (item.pending) $('<span class="parent-lookup-pending"></span>').text('awaiting approval').appendTo($code);
            $('<div class="parent-lookup-name"></div>').text('Level ' + item.level + (item.name ? '  ·  ' + item.name : '')).appendTo($row);
            return $row;
        },
        templateSelection: function (item) { return item.text; }
    }).on('change', refreshManualNoPrefix);
}

$(document).ready(function () {
    if (!$('#addEditMgmtSystem').length) return;
    loadMgmtSystemOptions();
    dmInitParentDocumentLookup();
    $('#addEditMgmtSystem').on('change', function () {
        dmClearParentDocument();   // a parent belongs to one system
        // a category belongs to one system too (P3): a new document picks it again from this system's list
        if ($('#addEditDocumentType').val() == "01" && gScreenMode !== 'EDIT') {
            $('#addEditDocumentCode').find('option').remove().end().val(null).trigger('change');   // dependants (approval preview, related division) follow
            dmInitCategoryCombo();
        }
        // back to a QMS-type system: Level 2 asks the process code again
        if (String($('#addEditDocumentLevel').val()) == "2" && $('#addEditDocumentType').val() == "01") {
            $('#addEditProcessCode').prop('disabled', false);
            $('#mandatoryMarkProcessCode').show();
        }
        applyMgmtSystemRules();
    });
    // the level / type handlers set Process Code first; the system rule goes after them
    $('#addEditDocumentLevel').on('change', function () { setTimeout(applyMgmtSystemRules, 0); });
    $('#addEditDocumentType').on('change', function () {
        // Picking "New" after the system keeps the system (it was reset to "- Choose -", Hendra
        // 2026-11-25). A system shown for a revision is the revised document's, not a choice: not kept.
        var keep = ($(this).val() == "01" && !gMgmtRevisionSystem) ? $('#addEditMgmtSystem').val() : '';
        gMgmtRevisionSystem = null;
        fillMgmtSystemSelect(null, keep);
        if ($(this).val() == "02") $('#addEditMgmtSystem').prop('disabled', true);
    });
    // a revision: show the system of the chosen document
    $('#addEditDocumentNo2').on('change', function () {
        var code = $(this).val();
        if (!code || $('#addEditDocumentType').val() != "02") return;
        $.getJSON(documentMaintenanceConfig.urls.getDocumentMgmtSystem, { documentCode: code }).done(function (result) {
            gMgmtRevisionSystem = result && result.system ? result.system : null;
            fillMgmtSystemSelect(gMgmtRevisionSystem || { Code: 'QMS', Name: 'Quality Management System', NumberCode: null });
        });
    });
});
