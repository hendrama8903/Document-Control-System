// P4DMaintenance. Server values come from p4dMaintenanceConfig in the view.
var SESSION_DEPARTMENT_ID_LOGIN = p4dMaintenanceConfig.sessionDepartmentId;

var gCanReceive = p4dMaintenanceConfig.canReceive;
var gCanUnReceive = p4dMaintenanceConfig.canUnReceive;
var gCanEdit = p4dMaintenanceConfig.canEdit;
var gCanSend = p4dMaintenanceConfig.canSend;
var gCanDistribution = p4dMaintenanceConfig.canDistribution;
var gCanReject = p4dMaintenanceConfig.canReject;
var gCanDelete = p4dMaintenanceConfig.canDelete;
// QMS/document-control staff vs regular user, terlepas dari izin aksi spesifik
// (Receive/Send/dst) - dipakai untuk sembunyikan rincian teknis distribusi
// (rasio accept, jumlah department/divisi) dari user biasa yang cuma lihat
// dokumen departemennya sendiri (request Hendra 2026-08-14).
var gIsQms = p4dMaintenanceConfig.canDocumentControlAccess;

// ---------- "My Action": dokumen yang menunggu tindakan QMS user login, ditandai
// seperti "My Approval" di Document Preparation (request Hendra 2026-11-05).
// P4D tidak punya approver per orang - siapa pun di tim QMS boleh memproses,
// jadi "milik saya" = status yang bisa ditindaklanjuti dengan izin user ini. ----------
var dpMyApprovalOnly = false;

function getMyAction(row) {
    if (row == null) return null;
    if (gCanReceive && row.STATUS == 0) {
        return { label: "To Receive", hint: "Waiting to be received", run: onReceivePrepare };
    }
    if (gCanReceive && row.STATUS == 1) {
        return { label: "To Accept", hint: "Received, waiting to be accepted", run: onAcceptPrepare };
    }
    if (gCanSend && (row.STATUS == 2 || row.STATUS == 6) && (row.PENDING_DISTRIBUTION_COUNT || 0) > 0) {
        return { label: "To Send", hint: row.PENDING_DISTRIBUTION_COUNT + " department(s) not sent yet", run: onSendDistributionAllPrepare };
    }
    if (gCanDistribution && row.STATUS == 2) {
        return { label: "To Distribute", hint: "Accepted, distribution targets not set yet", run: onDistributionPrepare };
    }
    return null;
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

// ---------- docked "Document Status" panel toggle - top-level (not inside
// $(document).ready) so updateHeaderStats() below can reach dpLastPending too ----------
var dpLastPending = 0;

function refreshToggleBadge() {
    var collapsed = $("#dpLayoutRow").hasClass("stats-collapsed");
    $("#dpToggleBadge").text(dpLastPending).toggle(collapsed && dpLastPending > 0);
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
    $("#btn_add").prop("disabled", false);

    var gridStore = new DevExpress.data.CustomStore({
        key: "DOCUMENT_CTRL_ID",
        loadMode: "raw",
        load: function () {
            var d = $.Deferred();

            $.ajax({
                type: "POST",
                url: p4dMaintenanceConfig.urls.search,
                data: {
                    draw: 1,
                    start: 0,
                    length: 100000,
                    initialMode: false
                }
            }).done(function (result) {
                var rows = result.data == "" ? [] : result.data;
                updateHeaderStats(rows);
                // dokumen yang menunggu tindakan user login ditaruh paling atas
                var mine = rows.filter(function (r) { return getMyAction(r) != null; });
                var others = rows.filter(function (r) { return getMyAction(r) == null; });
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
        filterRow: { visible: false, applyFilter: "auto" },
        // No checkbox column: every per-document action is in the row menu, which selects its
        // own row (selectRowThen) so the *Prepare functions can read it via getSelectedRowData.
        selection: { mode: "single" },
        onRowPrepared: function (e) {
            if (e.rowType === "data" && getMyAction(e.data) != null) {
                e.rowElement.addClass("dp-row-my-approval");
            }
        },
        columns: [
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
            {
                dataField: "DOCUMENT_CODE",
                caption: "Document No",
                fixed: true,
                fixedPosition: "left",
                cellTemplate: function (container, options) {
                    $("<span>").addClass("dms-link").text(options.data.DOCUMENT_CODE).appendTo(container);
                }
            },
            { dataField: "DOCUMENT_NAME", caption: "Document Name" },
            { dataField: "REVISION", caption: "Revision", alignment: "center" },
            {
                dataField: "STATUS_VAL",
                caption: "Status",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var row = options.data;
                    var pillClass = "dms-pill dms-pill-danger";
                    var icon = "fa-times-circle";

                    if (row.STATUS == 0) {
                        pillClass = "dms-pill dms-pill-info";
                        icon = "fa-clock-o";
                    } else if (row.STATUS == 1) {
                        pillClass = "dms-pill dms-pill-warning";
                        icon = "fa-hourglass-half";
                    } else if (row.STATUS == 6) {
                        // Partially Sent - beda visual dari Checking (1) meski dulu
                        // sama-sama amber, supaya jelas ini soal distribusi bukan
                        // registrasi (request Hendra 2026-08-14: user tidak bisa
                        // bedakan status "sudah didistribusi" dari tampilan grid).
                        pillClass = "dms-pill dms-pill-primary";
                        icon = "fa-share-alt";
                    } else if (row.STATUS == 5) {
                        pillClass = "dms-pill dms-pill-primary";
                        icon = "fa-paper-plane";
                    } else if (row.STATUS == 2) {
                        pillClass = "dms-pill dms-pill-success";
                        icon = "fa-check-circle";
                    }

                    // Menunggu tindakan user login: pill oranye + lonceng berisi aksi
                    // yang dibutuhkan, klik langsung buka aksinya (request Hendra 2026-11-05)
                    var myAction = getMyAction(row);
                    if (myAction != null) {
                        $("<span>").addClass("dms-pill dp-pill-my-approval")
                            .attr("title", row.STATUS_VAL + " - " + myAction.hint + " (click to process)")
                            .html('<i class="fa fa-bell"></i> ' + myAction.label)
                            .on("click", function (e) {
                                e.stopPropagation();
                                selectRowThen(row, myAction.run);
                            })
                            .appendTo(container);
                        return;
                    }

                    var $pill = $("<span>").addClass(pillClass).html('<i class="fa ' + icon + '"></i> ' + row.STATUS_VAL).appendTo(container);

                    // Rejected with a reason: the pill opens the rejection card (2026-12-09)
                    if (row.STATUS == 3 && $.trim(row.REMARKS || "")) {
                        $pill.addClass("p4d-pill-reason").attr({ title: "Reason: " + row.REMARKS, role: "button", tabindex: 0 })
                            .append(' <i class="fa fa-commenting-o"></i>')
                            .on("click keydown", function (e) {
                                if (e.type === "keydown" && e.key !== "Enter" && e.key !== " ") return;
                                e.preventDefault(); e.stopPropagation();
                                p4dShowRejection(row, $pill);
                            });
                    }
                }
            },
            {
                dataField: "ACK_DONE",
                caption: "Acceptance",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var row = options.data;

                    // Only meaningful once the document has actually been sent
                    // (STATUS 5 = Sent, 6 = Partially Sent) - before that there is
                    // nothing to accept yet (request Hendra 2026-08-13: P4D should
                    // show "Waiting" until every target department clicks Accepted
                    // in UserDashboard, then "Accepted" once all of them have).
                    // Shown as "Not Distributed" (not just "-") so it directly
                    // answers "has this document been sent out yet or not" at a
                    // glance (request Hendra 2026-08-14).
                    var total = row.ACK_TOTAL || 0;
                    var done = row.ACK_DONE || 0;
                    var pending = row.PENDING_DISTRIBUTION_COUNT || 0;

                    if ((row.STATUS != 5 && row.STATUS != 6) || total === 0) {
                        // Beda antara "belum ada target sama sekali" vs "sudah ada
                        // department yang dicentang di popup Distribution tapi belum
                        // di-Send" - supaya QMS tidak perlu buka popup satu-satu untuk
                        // tahu mana yang kelupaan di-Send (request Hendra 2026-08-14).
                        // Badge "Not Sent Yet" cuma untuk yang punya akses Send (gCanSend)
                        // - user tanpa akses itu tidak bisa menindaklanjuti, jadi cuma bikin
                        // bingung/kesan sistem nyangkut kalau ditampilkan ke mereka.
                        if (pending > 0 && gCanSend) {
                            $("<span>")
                                .css({ color: "#B36B00", fontWeight: 600 })
                                .html('<i class="fa fa-exclamation-circle"></i> ' + pending + ' Not Sent Yet')
                                .appendTo(container);
                        } else {
                            $("<span>").css({ color: "#98A2B3", fontWeight: 600 }).text("Not Distributed").appendTo(container);
                        }
                        return;
                    }

                    var accepted = done >= total;
                    var divCount = row.DIVISION_COUNT || 0;

                    // User biasa (bukan QMS/document-control staff) cuma lihat label polos
                    // Accepted/Waiting, sama seperti UserDashboard - rincian teknis (rasio,
                    // jumlah department/divisi, hint "belum di-Send") disembunyikan karena
                    // itu urusan operasional QMS, bukan info yang relevan/bisa ditindak
                    // lanjuti oleh user biasa (request Hendra 2026-08-15).
                    if (!gIsQms) {
                        $("<span>")
                            .css({ color: accepted ? "#1E9E63" : "#C62828", fontWeight: 600 })
                            .html('<i class="fa ' + (accepted ? "fa-check-circle" : "fa-hourglass-half") + '"></i> ' + (accepted ? "Accepted" : "Waiting"))
                            .appendTo(container);
                        return;
                    }

                    // Ikon panah kecil di kanan sel menandakan sel ini bisa diklik
                    // untuk membuka panel detail Acceptance (sidebar) - samakan
                    // dengan DocumentControlDashboard (request Hendra 2026-08-15).
                    container.css({ display: "flex", alignItems: "center", justifyContent: "center", gap: "6px", cursor: "pointer" });

                    var $wrap = $("<div>").css({ lineHeight: 1.3 });

                    // Label "Waiting" polos menyesatkan kalau SEBAGIAN department sudah
                    // Accepted (mis. 1 dari 2) - kelihatan seolah belum ada satupun yang
                    // accept. Tambahkan rasio done/total di sini khusus saat belum lengkap,
                    // supaya progres separuh jalan tetap kelihatan (request Hendra
                    // 2026-08-14). "Accepted" sendiri dibiarkan polos (sudah jelas 100%).
                    var waitingLabel = "Waiting" + (total > 0 ? " (" + done + "/" + total + ")" : "");
                    $("<span>")
                        .css({ color: accepted ? "#1E9E63" : "#C62828", fontWeight: 600 })
                        .html('<i class="fa ' + (accepted ? "fa-check-circle" : "fa-hourglass-half") + '"></i> ' + (accepted ? "Accepted" : waitingLabel))
                        .appendTo($wrap);

                    // Target distribusi: berapa department (dan divisi) yang dipilih
                    // saat Send Distribution (request Hendra 2026-08-14).
                    $("<span>")
                        .css({ display: "block", fontSize: "10.5px", color: "#98A2B3", marginTop: "2px" })
                        .text(total + " Department" + (total !== 1 ? "s" : "") + " / " + divCount + " Division" + (divCount !== 1 ? "s" : ""))
                        .appendTo($wrap);

                    // Ada department yang ditambahkan BELAKANGAN (setelah Send pertama,
                    // makanya status sudah Partially Sent) tapi belum di-Send lagi - jangan
                    // sampai hilang dari pandangan cuma karena statusnya sudah "ada yang
                    // terkirim" (request Hendra 2026-08-14, kasus "nambah 1 department lagi
                    // lalu lupa Send").
                    if (pending > 0 && gCanSend) {
                        $("<span>")
                            .css({ display: "block", fontSize: "10.5px", color: "#B36B00", fontWeight: 600, marginTop: "2px" })
                            .html('<i class="fa fa-exclamation-circle"></i> ' + pending + ' Not Sent Yet')
                            .appendTo($wrap);
                    }

                    // Klik untuk lihat rincian per department (QMS-only) - samakan
                    // format dengan DocumentControlDashboard, lihat
                    // _AcceptanceDetailPopup.cshtml (request Hendra 2026-08-15).
                    container.on("click", function (e) {
                        e.stopPropagation();
                        dcdOpenAcceptanceDetail(row);
                    });

                    $wrap.appendTo(container);
                    $("<i>").addClass("fa fa-chevron-circle-right")
                        .css({ flex: "none", fontSize: "11px", color: "#B0B8C4" })
                        .attr("title", "Click for detail")
                        .appendTo(container);
                }
            },
            {
                dataField: "DIVISION_NAME",
                caption: "Division",
                width: 220,
                cellTemplate: function (container, options) {
                    container.text(options.data.DIVISION + " - " + options.data.DIVISION_NAME);
                }
            },
            {
                dataField: "DEPARTMENT_NAME",
                caption: "Department",
                width: 260,
                cellTemplate: function (container, options) {
                    container.text(options.data.DEPARTMENT_CODE + " - " + options.data.DEPARTMENT_NAME);
                }
            },
            { dataField: "DOCUMENT_TYPE", caption: "Document Type" },
            {
                dataField: "DOCUMENT_DATE",
                caption: "Date",
                alignment: "center",
                cellTemplate: function (container, options) {
                    var value = options.data.DOCUMENT_DATE;
                    container.text(value != null ? moment(value).format("DD-MM-YYYY") : "");
                }
            },
            { dataField: "LOCATION", caption: "Location" },
            { dataField: "ITEM_CHANGED", caption: "Item Changed", visible: false },
            { dataField: "REASON", caption: "Reason", visible: false },
            { dataField: "CREATED_BY", caption: "Created By", visible: false },
            {
                dataField: "CREATED_DT",
                caption: "Created Date",
                alignment: "right",
                visible: false,
                cellTemplate: function (container, options) {
                    var value = options.data.CREATED_DT;
                    container.text(value != null ? moment(value).format("DD-MM-YYYY hh:mm:ss") : "");
                }
            },
            { dataField: "CHANGED_BY", caption: "Changed By", visible: false },
            {
                // kolom bantu filter tombol "My Action" - tidak ditampilkan
                name: "MY_APPROVAL",
                visible: false,
                showInColumnChooser: false,
                calculateCellValue: function (row) {
                    return getMyAction(row) != null ? "Y" : "N";
                }
            },
            {
                dataField: "CHANGED_DT",
                caption: "Changed Date",
                alignment: "right",
                visible: false,
                cellTemplate: function (container, options) {
                    var value = options.data.CHANGED_DT;
                    container.text(value != null ? moment(value).format("DD-MM-YYYY hh:mm:ss") : "");
                }
            },
            {
                caption: "Action",
                alignment: "center",
                width: 100,
                allowHiding: false,
                allowFiltering: false,
                fixed: true,
                fixedPosition: "right",
                cellTemplate: function (container, options) {
                    var row = options.data;

                    container.css("white-space", "nowrap");

                    // Tombol mata (Preview) dihapus - fungsinya sudah ada di dalam
                    // kebab menu ("Preview"), jadi ini duplikat (request Hendra
                    // 2026-08-15).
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

    // ---------- toolbar: My Action (tampilkan hanya dokumen yang menunggu tindakan saya) ----------
    $("#btn_myApproval").on("click", function () {
        setMyApprovalOnly(!dpMyApprovalOnly);
    });

    // link dari Dashboard: ?myAction=1
    if (new URLSearchParams(window.location.search).get("myAction") === "1") {
        setMyApprovalOnly(true);
    }

});

// ---------- header stats (Pending / Registered / Rejected / Today) ----------
function updateHeaderStats(rows) {
    rows = rows || [];
    var pending = 0, registered = 0, rejected = 0, todayRegistered = 0;
    var today = moment().format("YYYY-MM-DD");

    rows.forEach(function (r) {
        if (r.STATUS == 0 || r.STATUS == 1) pending++;
        if (r.STATUS == 2) {
            registered++;
            if (r.CHANGED_DT && moment(r.CHANGED_DT).format("YYYY-MM-DD") == today) {
                todayRegistered++;
            }
        }
        if (r.STATUS == 3) rejected++;
    });

    $("#dpPending").text(pending);
    $("#dpRegistered").text(registered);
    $("#dpRejected").text(rejected);
    $("#dpTodayRegistered").text(todayRegistered);

    // surfaces the pending count on the collapsed toggle too, so it
    // stays useful (not just a bare arrow) even when the panel is closed
    dpLastPending = pending;
    refreshToggleBadge();
}

// ---------- per-row "more actions" kebab menu ----------
var $dpRowMenu = null;

function buildRowActionMenu() {
    if ($dpRowMenu) return $dpRowMenu;

    $dpRowMenu = $('<ul class="dropdown-menu dp-dropdown-menu" role="menu"></ul>')
        .css({ position: "absolute", display: "none", "z-index": 2000, "min-width": "190px" })
        .appendTo("body");

    $(document).on("click", function () {
        $dpRowMenu.hide();
    });

    return $dpRowMenu;
}

// One menu item. An item that never applies to the document's status is not added at all
// (the caller skips it). An item that applies but cannot run yet is shown disabled, with the
// reason written under the label so it is readable without hovering (Hendra 2026-11-13).
function p4dMenuItem(cssClass, icon, label, onClick, disabledReason) {
    var $btn = $('<button type="button"></button>').addClass(cssClass)
        .append($('<i class="fa"></i>').addClass(icon))
        .append($('<span class="dp-menu-text"></span>').append($("<span></span>").text(label)));

    if (disabledReason) {
        $btn.prop("disabled", true).attr("title", disabledReason);
        $btn.find(".dp-menu-text").append($('<small class="dp-menu-hint"></small>').text(disabledReason));
    } else {
        $btn.on("click", function (e) {
            e.preventDefault();
            $dpRowMenu.hide();
            onClick();
        });
    }
    return $("<li></li>").append($btn);
}

function selectRowThen(row, action) {
    var grid = $("#datagrid").dxDataGrid("instance");
    grid.selectRows([row.DOCUMENT_CTRL_ID], false);
    action();
}

// Groups, top to bottom: View, Process, Manage, then Delete on its own. A divider only goes
// between groups that have items.
function openRowActionMenu($btn, row) {
    var $menu = buildRowActionMenu();
    $menu.empty();

    var status = row.STATUS;
    var pending = row.PENDING_DISTRIBUTION_COUNT || 0;
    var view = [], process = [], manage = [], danger = [];

    // ---- View ----
    view.push(p4dMenuItem("dp-menu-preview", "fa-eye", "Preview", function () {
        onViewAttachment(row.FILE_PATH, row.DOCUMENT_TRANSACTION_ID, row);
    }));
    view.push(p4dMenuItem("dp-menu-history", "fa-history", "Revision History", function () {
        onclickHistory(row.DOCUMENT_CODE);
    }));
    view.push(p4dMenuItem("dp-menu-history", "fa-file-text", "Activity Log", function () {
        onclickLog(row.DOCUMENT_TRANSACTION_ID);
    }));
    if (status == 3) {
        view.push(p4dMenuItem("dp-menu-reject", "fa-commenting-o", "Rejection Reason", function () {
            p4dShowRejection(row, null);
        }));
    }

    // ---- Process (status flow: Draft 0 -> Checking 1 -> Accepted 2 -> Sent 5 / Partially Sent 6) ----
    if (gCanReceive && status == 0) {
        process.push(p4dMenuItem("dp-menu-approve", "fa-check-circle", "Receive", function () {
            selectRowThen(row, onReceivePrepare);
        }));
    }
    if (gCanReceive && status == 1) {
        process.push(p4dMenuItem("dp-menu-accept", "fa-check-square-o", "Accept", function () {
            selectRowThen(row, onAcceptPrepare);
        }));
    }
    if (gCanReject && status == 0) {
        process.push(p4dMenuItem("dp-menu-reject", "fa-ban", "Reject", function () {
            selectRowThen(row, onRejectPrepare);
        }));
    }
    if (gCanSend && (status == 2 || status == 6)) {
        process.push(p4dMenuItem("dp-menu-send", "fa-paper-plane-o", "Send", function () {
            selectRowThen(row, onSendDistributionAllPrepare);
        }, pending > 0 ? null : (status == 2 ? "Set the Distribution first" : "No department waiting to be sent")));
    }
    // sp_P4DMaintenance_UnReceive refuses while any distribution row exists; at Accepted (2)
    // nothing is sent yet, so every distribution row is still pending.
    if (gCanUnReceive && status == 2) {
        process.push(p4dMenuItem("dp-menu-unreceive", "fa-undo", "Un-Receive", function () {
            selectRowThen(row, onUnReceivePrepare);
        }, pending > 0 ? "Remove the Distribution first" : null));
    }

    // ---- Manage ----
    if (gCanDistribution && (status == 1 || status == 2 || status == 5 || status == 6)) {
        manage.push(p4dMenuItem("dp-menu-distribution", "fa-share-alt", "Distribution", function () {
            selectRowThen(row, onDistributionPrepare);
        }));
    }
    // Stamp Layout stage 3: change the fixed stamp positions after Accept (reason required).
    if (p4dMaintenanceConfig.canAdjustStamp && typeof spOpen === "function" && (status == 2 || status == 5 || status == 6)) {
        manage.push(p4dMenuItem("dp-menu-stamp", "fa-certificate", "Stamp Position", function () {
            selectRowThen(row, function () { spOpen(row.DOCUMENT_CTRL_ID, row.DOCUMENT_CODE); });
        }));
    }
    if (gCanEdit && status != 4) {
        manage.push(p4dMenuItem("dp-menu-location", "fa-map-marker", "Update Location", function () {
            selectRowThen(row, onEditPrepare);
        }));
    }

    // ---- Delete: Draft/Rejected only. Checking (1) is deliberately excluded - QMS has started
    // the review, so the department must Un-Receive first and the activity log is kept
    // (Hendra 2026-08-14). Only the registering department may delete. ----
    if (gCanDelete && (status == 0 || status == 3)) {
        danger.push(p4dMenuItem("dp-menu-delete", "fa-trash-o", "Delete", function () {
            selectRowThen(row, onDeletePrepare);
        }, row.DEPARTMENT_ID == SESSION_DEPARTMENT_ID_LOGIN ? null : "Only the registering department can delete"));
    }

    [view, process, manage, danger].filter(function (g) { return g.length > 0; })
        .forEach(function (group, i) {
            if (i > 0) $menu.append('<li class="divider"></li>');
            group.forEach(function ($li) { $menu.append($li); });
        });

    // Open below the button, or above it when there is no room below.
    var offset = $btn.offset();
    var menuHeight = $menu.outerHeight();
    var top = offset.top + $btn.outerHeight() + 4;
    if (top + menuHeight > $(window).scrollTop() + $(window).height() && offset.top - menuHeight - 4 > $(window).scrollTop()) {
        top = offset.top - menuHeight - 4;
    }
    $menu.css({ top: top, left: offset.left - $menu.outerWidth() + $btn.outerWidth() }).show();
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

var adpGridData = [];

function dcdOpenAcceptanceDetail(row) {
    $("#adpDocumentCode").text(row.DOCUMENT_CODE || "-");
    $("#acceptancePanel").addClass("open");

    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.searchDistributionDetail,
        data: { documentTransactionId: row.DOCUMENT_TRANSACTION_ID },
        success: function (result) {
            adpGridData = (result.status && result.data) ? result.data : [];

            if ($("#acceptanceDetailGrid").data("dxDataGrid")) {
                $("#acceptanceDetailGrid").dxDataGrid("instance").option("dataSource", adpGridData);
            } else {
                buildAcceptanceDetailGrid();
            }
        },
        error: function () {
            showErrorMesgGrowl("Failed to load acceptance detail");
        }
    });
}

function buildAcceptanceDetailGrid() {
    $("#acceptanceDetailGrid").dxDataGrid({
        dataSource: adpGridData,
        showBorders: true,
        columnAutoWidth: true,
        wordWrapEnabled: false,
        height: "calc(100vh - 110px)",
        searchPanel: { visible: true, width: "100%", placeholder: "Search department..." },
        groupPanel: { visible: false },
        grouping: { autoExpandAll: true },
        paging: { pageSize: 25 },
        pager: { visible: true, displayMode: "compact", showPageSizeSelector: true, allowedPageSizes: DMS_PAGE_SIZES, showInfo: true },
        noDataText: "No distribution target for this document yet.",
        columns: [
            {
                dataField: "DIVISION_NAME",
                caption: "Division",
                groupIndex: 0
            },
            {
                caption: "Department",
                calculateDisplayValue: function (d) { return (d.DEPARTMENT_CODE || "") + " - " + (d.DEPARTMENT_NAME || ""); }
            },
            {
                dataField: "STATUS",
                caption: "Status",
                alignment: "center",
                width: 130,
                cellTemplate: function (container, options) {
                    var d = options.data;
                    var pillClass = "adp-pill-default";
                    var pillText = "Not Sent";

                    if (d.STATUS == 1) {
                        if (d.ACCEPTED_FLAG == 1) {
                            pillClass = "adp-pill-success";
                            pillText = "Accepted";
                        } else {
                            pillClass = "adp-pill-warning";
                            pillText = "Waiting";
                        }
                    }

                    $("<span>").addClass("adp-pill " + pillClass).text(pillText).appendTo(container);
                }
            }
        ]
    });
}

$(document).ready(function () {
    $("#btn_closeAcceptancePanel").on("click", function () {
        $("#acceptancePanel").removeClass("open");
    });

    // Klik di luar panel (di area grid utama) menutup panel - klik pada sel
    // Acceptance sendiri sudah stopPropagation() jadi tidak akan langsung
    // menutup ulang panel yang baru dibuka.
    $(document).on("click", function (e) {
        if ($("#acceptancePanel").hasClass("open") && !$(e.target).closest("#acceptancePanel").length) {
            $("#acceptancePanel").removeClass("open");
        }
    });
});

var gScreenMode = null;
var gId = null;
var gDocumentCtrlId = null;
var gDocumentTransactionId = null;
var gStatus = null;
var gDepartmentId = null;
var gDocumentDistributionId = null;
var gDocumentNo = null;
var gIsApproved = null;
var gFilePath = null;
var DepartmentCollection = [];
var selectedDistributionIds = [];

$(document).ready(function () {
    rgInitDocumentPicker();

    $("#btn_add").on("click", function () {
        onAddPrepare();
    });

    $("#btn_save").on("click", function () {
        confirmAddEditData();
    });

    $("#btn_okApproveReject").on("click", function () {
        pdConfirm();
    });

    //$("#btn_saveEdit").on("click", function () {
    //    confirmAddEditData();
    //});

    $("#btn_cancel").on("click", function () {
        reset();
    });

    //$("#btn_edit").on("click", function () {
    //    onEditPrepare();
    //});

    $("#btn_download").on("click", function () {
        onDownload();
    });

});

// close buttons of the history / log popups (the distribution grid it reset is gone, 2026-11-26)
function onclickClose() {
}

function onDownload() {
    download();
}

function download() {
    var link = p4dMaintenanceConfig.urls.downloadRaw;
    window.location.href = link;
}

function setButtonState(id) {
    $(id).prop("disabled",
        ((gStatus != 4 && gStatus != 3)
        )
            ? false : true);
}

function onAddPrepare() {
    gScreenMode = 'ADD';
    $('#modal-title').text("Register Document");
    $('#modal-sub').text("Choose an approved document to register it for hardcopy distribution.");
    $('#btn_save_text').text("Register");
    $('.rg-pick-hint, #rgNext').show();
    rgShowDocument(null);
    $('#addEditDocumentNo').val("").trigger("change");;
    $('#addEditDocumentId').val("");
    $('#addEditDocumentName').val("");
    $('#addEditRevision').val("");
    $('#addEditDivision').val("");
    $('#addEditDepartment').val("");

    $('#addEditDocumentNo').prop('disabled', false);
    $('#addEditDocumentName').prop('disabled', true);
    $('#addEditDivision').prop('disabled', true);
    $('#addEditDepartment').prop('disabled', true);

    gFilePath = null;
    $('#divLocation').hide();
    $('#divRevision').show();

    $("#modalAddEdit").modal();
    $('#modalAddEdit').on('shown.bs.modal', function () {
        $('#addEditDocumentNo').focus();
    });

}

$("#addEditDocumentNo").change(function () {
    // Edit shows the registration it was opened with (onEditPrepare); the value here is a code
    if (gScreenMode == "EDIT") return;
    var id = $("#addEditDocumentNo").val();
    if (!id || id === "null") {
        $('#addEditDocumentId, #addEditDocumentName, #addEditRevision, #addEditDivision, #addEditDepartment').val("");
        rgShowDocument(null);
        return;
    }
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.getDataByDocumentNo,
        async: false,
        data: {
            DOCUMENT_TRANSACTION_ID: id
        },
        success: function (result) {
            if (result.status == true && result.data) {
                var data = result.data;
                $("#addEditDocumentName").val(data.DOCUMENT_TRANSACTION_NAME);
                $("#addEditRevision").val(data.REVISION);
                $("#addEditDivision").val(data.DIVISION + " - " + data.DIVISION_NAME);
                $("#addEditDepartment").val(data.DEPARTMENT_CODE + " - " + data.DEPARTMENT_NAME);
                rgShowDocument(data, result.system);
            } else {
                rgShowDocument(null);
                showErrorMesgGrowl(result.message || "The document could not be loaded.");
            }
        },
        error: function (result) {
            showErrorMesgGrowl(result);
        }
    });
});

// ---------------------------------------------------------------- Register Document (2026-11-26)

function rgEsc(v) {
    return $("<div>").text(v == null ? "" : String(v)).html();
}

// Document picker: search by number or title, two-line results (number + rev, title + department).
function rgInitDocumentPicker() {
    function render(item) {
        if (!item.id || item.loading) return item.text;
        var rev = item.revision != null && item.revision !== "" ? '<span class="rg-opt-rev">Rev. ' + rgEsc(item.revision) + '</span>' : "";
        var sub = [item.name, item.department].filter(Boolean).join(" · ");
        return $('<div class="rg-opt"><div class="rg-opt-code">' + rgEsc(item.text) + rev + '</div>' +
            (sub ? '<div class="rg-opt-name">' + rgEsc(sub) + '</div>' : "") + '</div>');
    }
    $("#addEditDocumentNo").select2({
        ajax: {
            url: p4dMaintenanceConfig.urls.documentMaintenanceGetDocumentCodeLoginBased,
            dataType: "json",
            delay: 250,
            data: function (params) { return { q: params.term, pageLimit: 10, page: params.page }; },
            processResults: function (data) {
                return {
                    results: $.map(data.items || [], function (item) {
                        return { id: item.id, text: item.text, name: item.name, revision: item.revision, department: item.department };
                    }),
                    pagination: { more: !!data.more }
                };
            }
        },
        allowClear: true,
        placeholder: "Search by document number or title...",
        width: "100%",
        templateResult: render,
        templateSelection: function (item) {
            if (!item.id) return item.text;
            return item.revision != null && item.revision !== "" ? item.text + "  ·  Rev. " + item.revision : item.text;
        }
    });
}

// The read-only summary of the chosen document; null = the empty hint.
function rgShowDocument(data, system) {
    if (!data) {
        $("#rgCard").hide();
        $("#rgEmpty").show();
        return;
    }
    $("#rgEmpty").hide();
    $("#rgCode").text(data.DOCUMENT_CODE || "");
    $("#rgRev").text(data.REVISION != null && data.REVISION !== "" ? "Rev. " + data.REVISION : "");
    $("#rgStatus").text(data.STATUS_DISPLAY || "");
    $("#rgName").text(data.DOCUMENT_TRANSACTION_NAME || data.DOCUMENT_NAME || "");

    var category = [data.LEVEL_CODE != null ? "Level " + data.LEVEL_CODE : null, data.DOCUMENT_TYPE].filter(Boolean).join(" · ");
    var facts = [
        ["Division", data.DIVISION ? data.DIVISION + (data.DIVISION_NAME ? " - " + data.DIVISION_NAME : "") : null, true],
        ["Department", data.DEPARTMENT_CODE ? data.DEPARTMENT_CODE + (data.DEPARTMENT_NAME ? " - " + data.DEPARTMENT_NAME : "") : null, true],
        ["Category", category || null],
        ["System", system || null],
        ["Document date", data.DOCUMENT_DATE ? moment(data.DOCUMENT_DATE).format("DD MMM YYYY") : null],
        ["Classification", data.CLASSIFIED_VAL || null]
    ].filter(function (f) { return f[1]; });
    $("#rgFacts").html(facts.map(function (f) {
        return '<dt>' + rgEsc(f[0]) + '</dt><dd' + (f[2] ? ' class="rg-wide"' : "") + '>' + rgEsc(f[1]) + '</dd>';
    }).join("")).toggle(facts.length > 0);

    var canView = !!(data.FILE_PATH && data.DOCUMENT_TRANSACTION_ID);
    $("#rgViewWrap").toggle(canView);
    $("#rgView").off("click").on("click", function () {
        dmsViewDocument(p4dMaintenanceConfig.urls.viewAttachment, data.FILE_PATH, data.DOCUMENT_TRANSACTION_ID, "1", data);
    });
    $("#rgCard").show();
}

function confirmAddEditData() {
    if (gScreenMode == "ADD" && $("#addEditDocumentNo").val()) {
        var code = $("#rgCode").text();
        showConfirmMesg("Register document \"" + code + "\" for hardcopy distribution?", addEditData, "Confirmation", "Register", "Cancel");
        return;
    }
    showConfirmMesg("Are you sure you want to continue process?", addEditData, "Confirmation");
}

function addEditData() {
    popUpProgressShow();

    var documentId = $('#addEditDocumentId').val();
    var documentNo = $('#addEditDocumentNo').val();
    var documentName = $('#addEditDocumentName').val();
    var division = $('#addEditDivision').val();
    var department = $('#addEditDepartment').val();
    //var documentId = $('#addEditDocumentId').val();
    var location = $('#addEditLocation').val();

    var data = new FormData();
    data.append("screenMode", gScreenMode);

    var isValid = "N";

    if (gScreenMode == "ADD") {
        if (documentNo == null || documentNo == "null" || documentNo == "") {
            showErrorMesgGrowl("ERROR: Document No should not be blank");
            dpMarkInvalid('#addEditDocumentNo');
            popUpProgressHide();
            isValid = "N";
        } else {
            isValid = "Y";

            if (gDocumentCtrlId == null || gDocumentCtrlId == "null") {
                data.append("DOCUMENT_CTRL_ID", "");
            } else {
                data.append("DOCUMENT_CTRL_ID", gDocumentCtrlId);
            }

            if (documentNo == null || documentNo == "null") {
                data.append("DOCUMENT_CODE", "");
            } else {
                data.append("DOCUMENT_TRANSACTION_ID", $('#addEditDocumentNo').val());
            }
            if (documentName == null || documentName == "null") {
                data.append("DOCUMENT_NAME", "");
            } else {
                data.append("DOCUMENT_NAME", $('#addEditDocumentName').val());
            }
            if (division == null || division == "null") {
                data.append("DIVISION", "");
            } else {
                data.append("DIVISION", $('#addEditDivision').val());
            }
            if (department == null || department == "null") {
                data.append("DEPARTMENT", "");
            } else {
                data.append("DEPARTMENT", $('#addEditDepartment').val());
            }
        }
    } else if (gScreenMode == "EDIT") {
        if (location == null || location == "null" || location == "") {
            showErrorMesgGrowl("ERROR: Location should not be blank");
            dpMarkInvalid('#addEditLocation');
            popUpProgressHide();
            isValid = "N";
        } else {
            isValid = "Y";

            if (gDocumentCtrlId == null || gDocumentCtrlId == "null") {
                data.append("DOCUMENT_CTRL_ID", "");
            } else {
                data.append("DOCUMENT_CTRL_ID", gDocumentCtrlId);
            }

            if (location == null || location == "null") {
                data.append("LOCATION", "");
            } else {
                data.append("LOCATION", $('#addEditLocation').val());
            }
        }
    }

    if (isValid == "Y") {
        $.ajax({
            type: "POST",
            url: p4dMaintenanceConfig.urls.addEdit,
            contentType: false,
            processData: false,
            data: data,
            success: function (result) {
                //popUpProgressHide();
                if (result.status == true) {
                    showSuccessMesgGrowl(result.message);
                    onSearch();
                    popUpProgressHide();
                    $("#modalAddEdit").modal('hide');

                    //if (gScreenMode == "ADD") {
                    //    $("#modalAddEdit").modal('hide');
                    //} else if (gScreenMode == "EDIT") { $("#modalEdit").modal('hide'); }
                } else {
                    showErrorMesgGrowl(result.message);
                    popUpProgressHide();
                }
            },
            error: function (result) {
                showErrorMesgGrowl(result);
                popUpProgressHide();
            }
        });
    }
}

$(document).on('change', '#addEditDocumentUpload', function (e) {
    ex = e;
});

function reset() {
    $('#addEditDocumentNo').val("");
    $('#addEditDocumentId').val("");
    $('#addEditDocumentName').val("");
    $('#addEditDivision').val("");
    $('#addEditDepartment').val("");
    $('#addEditDocumentNo').text("");
    $('#addEditDocumentId').text("");
    $('#addEditDocumentName').text("");
    $('#addEditDivision').text("");
    $('#addEditDepartment').text("");

    gFilePath = null;
}

function onDeletePrepare() {

    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentCtrlId = row.DOCUMENT_CTRL_ID;

    showDangerConfirm(deleteMessage("Document Registration", row.DOCUMENT_CODE), deleteData, "Delete");
}

function onSendDistributionAllPrepare() {
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentTransactionId = row.DOCUMENT_TRANSACTION_ID;

    showConfirmMesg("Are you sure you want to send the record?", sendDistributionAllData, "Confirmation");
}

function deleteData() {
    popUpProgressHide();
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.deleteData,
        dataType: 'json',
        traditional: true,
        data: {
            DOCUMENT_CTRL_ID: gDocumentCtrlId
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

function sendDistributionAllData() {
    popUpProgressHide();
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.sendDistributionAll,
        dataType: 'json',
        traditional: true,
        data: {
            DOCUMENT_TRANSACTION_ID: gDocumentTransactionId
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

// ---------------------------------------------------------------- Receive / Accept / Reject (2026-11-26)
// One dialog (_ApproveRejectPopupForm): the step in the flow, the document to check the hardcopy
// against, a receive note (optional) or a reject reason (required).

var gPdMode = null, gPdRow = null, gPdFrom = null;

function pdEsc(v) {
    return $("<div>").text(v == null ? "" : String(v)).html();
}

function pdDate(v) {
    return v ? moment(v).format("DD MMM YYYY HH:mm") : "";
}

function pdOpenProcess(mode, row) {
    gPdRow = row;
    gPdFrom = null;
    gDocumentCtrlId = row.DOCUMENT_CTRL_ID;
    gDocumentNo = row.DOCUMENT_CODE;

    $("#pdCode").text(row.DOCUMENT_CODE || "");
    $("#pdRev").text(row.REVISION != null && row.REVISION !== "" ? "Rev. " + row.REVISION : "");
    $("#pdName").text(row.DOCUMENT_NAME || "");
    $("#pdViewWrap").toggle(!!(row.FILE_PATH && row.DOCUMENT_TRANSACTION_ID));
    $("#pdView").off("click").on("click", function () {
        // with the QMS markup layer (2026-12-10): Document Control marks it up while checking
        dmsViewDocument(p4dMarkupUrl(row), row.FILE_PATH, row.DOCUMENT_TRANSACTION_ID, "1", row);
    }).html('<i class="fa fa-eye"></i> View document');
    $("#pdMarkupInfo").hide();
    pdRenderFacts(null);

    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.processInfo,
        data: { id: row.DOCUMENT_CTRL_ID },
        success: function (result) { if (result && result.status) { pdRenderFacts(result); pdRenderMarkup(result); } }
    });

    pdSetMode(mode);
    $("#modalApproveReject").modal();
}

// ---------- Rejection card (2026-12-09) ----------
// Opened from the Rejected pill or Action > Rejection Reason; the card itself is shared with the
// revision history (wwwroot/js/rejection-card.js, 2026-12-10).
function p4dShowRejection(row, $anchor) {
    var canDelete = gCanDelete && row.DEPARTMENT_ID == SESSION_DEPARTMENT_ID_LOGIN;
    dmsRejectionCard({
        anchor: $anchor,
        code: row.DOCUMENT_CODE,
        reason: row.REMARKS,
        next: "Fix the document, then register it again.",
        load: function (done) {
            $.ajax({ type: "POST", url: p4dMaintenanceConfig.urls.processInfo, data: { id: row.DOCUMENT_CTRL_ID } })
                .done(function (info) {
                    if (info && info.status) done({ reason: info.rejectReason, by: info.rejectedBy, at: info.rejectedAt, markupCount: info.markupCount });
                    else done({});
                })
                .fail(function () { done({}); });
        },
        onViewMarkup: row.FILE_PATH ? function () { dmsViewDocument(p4dMarkupUrl(row), row.FILE_PATH, row.DOCUMENT_TRANSACTION_ID, "1", row); } : null,
        onDelete: canDelete ? function () { selectRowThen(row, onDeletePrepare); } : null
    });
}

// ---------- QMS markup on the registration (2026-12-10) ----------
var gPdMarkup = null;

// the viewer URL with the markup layer of this registration
function p4dMarkupUrl(row) {
    return p4dMaintenanceConfig.urls.viewAttachment + "&markup=" + encodeURIComponent(row.DOCUMENT_CTRL_ID);
}

function pdRenderMarkup(info) {
    gPdMarkup = info;
    if (!info) return;
    var n = info.markupCount || 0, pages = info.markupPages || 0;
    $("#pdView").html(info.canMarkup
        ? '<i class="fa fa-pencil-square-o"></i> Review & Markup' + (n ? ' <span class="pd-markup-count">' + n + '</span>' : "")
        : '<i class="fa fa-eye"></i> View document' + (n ? ' <span class="pd-markup-count">' + n + ' markup' + (n === 1 ? "" : "s") + '</span>' : ""));
    var text = n
        ? (gPdMode == "reject"
            ? n + " markup" + (n === 1 ? "" : "s") + " on " + pages + " page" + (pages === 1 ? "" : "s") + " will be sent to the registrant with this rejection."
            : n + " markup" + (n === 1 ? "" : "s") + " on " + pages + " page" + (pages === 1 ? "" : "s") + " so far.")
        : (info.canMarkup && gPdMode == "reject" ? "Tip: mark the wrong parts with Review & Markup; the registrant sees them with your reason." : "");
    $("#pdMarkupInfo").html(text ? '<i class="fa fa-pencil-square-o"></i> ' + text : "").toggle(!!text);
}

// back from the viewer: the number of marks may have changed
$(document).on("dms:docviewer-closed", function () {
    if (!$("#modalApproveReject").hasClass("in") || !gPdRow) return;
    $.ajax({ type: "POST", url: p4dMaintenanceConfig.urls.processInfo, data: { id: gPdRow.DOCUMENT_CTRL_ID } })
        .done(function (result) { if (result && result.status) pdRenderMarkup(result); });
});

function pdRenderFacts(info) {
    var row = gPdRow || {};
    var facts = [];
    var dept = row.DEPARTMENT_CODE ? row.DEPARTMENT_CODE + (row.DEPARTMENT_NAME ? " - " + row.DEPARTMENT_NAME : "") : row.DEPARTMENT_NAME;
    if (dept) facts.push(["Department", pdEsc(dept)]);
    if (info && info.registeredBy) {
        facts.push(["Registered by", pdEsc(info.registeredBy) + (info.registeredAt ? ' <span class="pd-muted">· ' + pdEsc(pdDate(info.registeredAt)) + '</span>' : "")]);
    }
    if (info && info.receivedBy) {
        facts.push(["Received by", pdEsc(info.receivedBy) + (info.receivedAt ? ' <span class="pd-muted">· ' + pdEsc(pdDate(info.receivedAt)) + '</span>' : "")]);
        if (info.receiveNote) facts.push(["Receive note", '<span class="pd-note">' + pdEsc(info.receiveNote) + '</span>']);
    }
    $("#pdFacts").html(facts.map(function (f) { return "<dt>" + pdEsc(f[0]) + "</dt><dd>" + f[1] + "</dd>"; }).join(""));
}

var PD_MODES = {
    receive: {
        title: "Receive Hardcopy", sub: "Check that the hardcopy matches this registration.",
        icon: "fa-inbox", step: 1, ok: "Receive", okIcon: "fa-check",
        note: true, noteLabel: 'Note <span class="pd-optional">(optional)</span>', notePlaceholder: "e.g. received from ..., 2 binders",
        after: "After receiving, the status becomes Checking and QMS accepts it next."
    },
    accept: {
        title: "Accept Document", sub: "The hardcopy has been checked. Accept it so it can be distributed.",
        icon: "fa-check-square-o", step: 2, ok: "Accept", okIcon: "fa-check",
        note: false,
        after: "After accepting, set the departments the copies are distributed to."
    },
    reject: {
        title: "Return to Registrant", sub: "The hardcopy does not match, or the registration is not needed.",
        icon: "fa-undo", step: 1, ok: "Reject", okIcon: "fa-ban", danger: true,
        note: true, noteLabel: 'Reason <span class="text-red">*</span>', notePlaceholder: "Why is it returned? The registrant receives this reason by email.",
        after: "The registration is rejected and the registrant is notified with your reason."
    }
};

function pdSetMode(mode) {
    var m = PD_MODES[mode];
    gPdMode = mode;
    gIsApproved = mode == "reject" ? "N" : "Y";

    var $modal = $("#modalApproveReject");
    $modal.toggleClass("is-reject", !!m.danger);
    $("#modalApproveReject-title").text(m.title);
    $("#pdSub").text(m.sub);
    $("#pdHeadIcon").html('<i class="fa ' + m.icon + '"></i>');
    $("#pdSteps li").each(function () {
        var s = Number($(this).data("step"));
        $(this).toggleClass("done", s < m.step).toggleClass("current", s === m.step);
    });

    $("#divRemarks").toggle(m.note).removeClass("is-invalid");
    $("#pdRemarksLabel").html(m.noteLabel || "");
    $("#addEditRemarks").val("").attr("placeholder", m.notePlaceholder || "");
    $("#pdRemarksError").text("");
    pdCount();
    pdRenderMarkup(gPdMarkup);
    $("#labelConfirmation").text(m.after);

    $("#pdOkText").text(m.ok);
    $("#btn_okApproveReject").toggleClass("is-danger", !!m.danger)
        .find("i").attr("class", "fa " + m.okIcon);

    // Receive -> "Return to registrant..." (when allowed); Reject opened from Receive -> back
    var $switch = $("#pdSwitch").removeClass("is-back").off("click");
    if (mode == "receive" && gCanReject) {
        $switch.html('<i class="fa fa-undo"></i> Return to registrant...').on("click", function () { gPdFrom = "receive"; pdSetMode("reject"); });
    } else if (mode == "reject" && gPdFrom == "receive") {
        $switch.addClass("is-back").html('<i class="fa fa-arrow-left"></i> Back to receive').on("click", function () { gPdFrom = null; pdSetMode("receive"); });
    } else {
        $switch.empty();
    }

    $("#modalApproveReject").off("shown.bs.modal.pd").on("shown.bs.modal.pd", function () {
        if (mode == "reject") $("#addEditRemarks").trigger("focus");
        else $("#btn_okApproveReject").trigger("focus");
    });
    if ($modal.hasClass("in") && mode == "reject") $("#addEditRemarks").trigger("focus");
}

function pdCount() {
    $("#pdRemarksCount").text(($("#addEditRemarks").val() || "").length + " / 200");
}

$(document).on("input", "#addEditRemarks", function () {
    pdCount();
    $("#divRemarks").removeClass("is-invalid");
    $("#pdRemarksError").text("");
});

function pdConfirm() {
    if (gPdMode == "reject" && !$.trim($("#addEditRemarks").val())) {
        $("#divRemarks").addClass("is-invalid");
        $("#pdRemarksError").text("Please write the reason.");
        $("#addEditRemarks").trigger("focus");
        return;
    }
    if (gPdMode == "accept") {
        $("#modalApproveReject").modal("hide");
        acceptData();
        return;
    }
    receiveRejectData();
}

function onReceivePrepare() {
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }
    pdOpenProcess("receive", row);
}

function onAcceptPrepare() {
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentCtrlId = row.DOCUMENT_CTRL_ID;
    gDocumentNo = row.DOCUMENT_CODE;

    // With P4D-STAMPLAYOUT, Accept also asks where the stamps go (p4d-stamp-layout.js).
    if (p4dMaintenanceConfig.canAdjustStamp && typeof spOpen === "function") {
        spOpen(gDocumentCtrlId, gDocumentNo);
        return;
    }

    pdOpenProcess("accept", row);
}

function acceptData() {
    popUpProgressHide();
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.accept,
        dataType: 'json',
        traditional: true,
        data: {
            DOCUMENT_CTRL_ID: gDocumentCtrlId
        },
        success: function (result) {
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
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function onRejectPrepare() {
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }
    pdOpenProcess("reject", row);
}

function onUnReceivePrepare() {

    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentCtrlId = row.DOCUMENT_CTRL_ID;
    gDocumentNo = row.DOCUMENT_CODE;

    showWarningConfirm("Are you sure you want to un-receive Document No " + confirmText(gDocumentNo)
        + "? This will revert the registration back to Draft. Only possible if no distribution has been assigned yet.",
        unReceiveData, "Un-receive");
}

function unReceiveData() {
    popUpProgressHide();
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.unReceive,
        dataType: 'json',
        traditional: true,
        data: {
            DOCUMENT_CTRL_ID: gDocumentCtrlId
        },
        success: function (result) {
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
            showErrorMesgGrowl(result);
            popUpProgressHide();
        }
    });
}

function receiveRejectData() {
    popUpProgressHide();
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.approveReject,
        dataType: 'json',
        traditional: true,
        data: {
            DOCUMENT_CTRL_ID: gDocumentCtrlId,
            DOCUMENT_CODE: gDocumentNo,
            IS_APPROVED: gIsApproved,
            REMARKS: $('#addEditRemarks').val()
        },
        success: function (result) {
            //popUpProgressHide();
            $("#modalApproveReject").modal('hide');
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
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }

    gDocumentCtrlId = row.DOCUMENT_CTRL_ID;

    var status = row.STATUS;

    if (status == "DELETED") {
        showErrorMesgGrowl("ERROR: Edit is not allowed for Document with status DELETED");
    } else {
        $.ajax({
            type: "POST",
            url: p4dMaintenanceConfig.urls.getByKey,
            async: false,
            data: {
                DOCUMENT_CTRL_ID: gDocumentCtrlId
            },
            success: function (result) {
                if (result.status == true) {
                    var data = result.data;
                    //showErrorMesgGrowl(data.STATUS);
                    gScreenMode = 'EDIT';
                    $('#modal-title').text("Edit Registration");
                    $('#modal-sub').text("Update where the hardcopy of this document is kept.");
                    $('#btn_save_text').text("Save");
                    $('.rg-pick-hint, #rgNext').hide();
                    rgShowDocument(data);
                    $('#addEditDocumentId').val(data.DOCUMENT_CTRL_ID);
                    $("#addEditDocumentNo").select2("trigger", "select", { data: { id: data.DOCUMENT_CODE, text: data.DOCUMENT_CODE } });
                    $('#addEditDocumentName').val(data.DOCUMENT_NAME);
                    $('#addEditRevision').val(data.REVISION);

                    $('#divLocation').show();
                    $('#addEditLocation').val(data.LOCATION);

                    $('#divDivision').hide();
                    $('#divDepartment').hide();

                    $('#addEditDocumentId').prop('disabled', true);
                    $('#addEditDocumentNo').prop('disabled', true);
                    $('#addEditDocumentName').prop('disabled', true);
                    $('#addEditLocation').prop('disabled', false);

                    $("#modalAddEdit").modal();
                    $('#modalAddEdit').on('shown.bs.modal', function () {
                        $('#addEditLocation').focus();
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

}

function onDownloadAttachment(attachment, documentId) {
    gAttachmentPath = attachment;
    gDocumentCtrlId = documentId;
    downloadAttachment();
}

function downloadAttachment() {
    if (gAttachmentPath !== "null" && gAttachmentPath !== null) {
        var link = p4dMaintenanceConfig.urls.downloadAttachment;
        link = link.replace("-1", gAttachmentPath);
        link = link.replace("-2", gDocumentCtrlId);
        window.location.href = link;
    } else {
        showErrorMesgGrowl("This data does not have an attachment");
    }
}

function onViewAttachment(attachment, documentId, row) {
    gAttachmentPath = attachment;
    gDocumentCtrlId = documentId;
    viewAttachment(row);
}

// Preview in the Document Viewer pop up (2026-11-12) instead of a new tab; same URL.
function viewAttachment(row) {
    if (gAttachmentPath !== "null" && gAttachmentPath !== null) {
        // the QMS markup layer while it is checked (Document Control) and after a rejection (2026-12-10)
        var withMarkup = row && ((gCanReject && (row.STATUS == 0 || row.STATUS == 1)) || row.STATUS == 3);
        var link = withMarkup ? p4dMarkupUrl(row) : p4dMaintenanceConfig.urls.viewAttachment;
        link = link.replace("-1", gAttachmentPath);
        link = link.replace("-2", gDocumentCtrlId);
        link = link.replace("-3", "2");
        var subtitle = [];
        if (row && row.REVISION != null) subtitle.push("Rev." + ("0" + row.REVISION).slice(-2));
        if (row && row.DOCUMENT_NAME) subtitle.push(row.DOCUMENT_NAME);
        DocViewer.open({ url: link, title: (row && row.DOCUMENT_CODE) || "Preview", subtitle: subtitle.join(" · ") });
    } else {
        showErrorMesgGrowl("This data does not have an attachment");
    }
}

function onPrintAttachment(attachment, documentId, approvalId) {
    gAttachmentPath = attachment;
    gDocumentCtrlId = documentId;
    gApprovalId = approvalId;
    printAttachment();
}

function printAttachment() {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.documentMaintenancePrintAttachment,
        data: {
            FILE_PATH: gAttachmentPath,
            DOCUMENT_TRANSACTION_ID: gDocumentCtrlId,
            type: "2"
        },
        success: function (result) {
            if (result.status == true) {
                popUpProgressHide();
                printJS({ printable: result.data, type: 'pdf', showModal: true });
            } else {
                popUpProgressHide();
                console.log(result);
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

// Document Log: onclickLog() lives in document-log-popup.js (Views/Shared/_DocumentLogPopup.cshtml).

// Revision History: the shared popup of Document Preparation / Document Control
// (Views/DocumentMaintenance/_DocumentHistoryPopup.cshtml), with "Rejected by QMS" (2026-12-10).
function onclickHistory(documentCode) {
    openDocumentHistory(documentCode);
}

// Red outline on a field that failed validation (Hendra 2026-11-25), next to the growl message.
// Cleared as soon as the user edits or picks a value. Works for inputs, textareas and select2.
function dpMarkInvalid(selector) {
    var $el = $(selector);
    if (!$el.length) return;
    $el.addClass('dp-invalid');
    $el.off('.dpInvalid').on('input.dpInvalid change.dpInvalid', function () {
        $(this).removeClass('dp-invalid').off('.dpInvalid');
    });
    if (!$el.data('select2')) $el.trigger('focus');
}

function dpClearInvalid(selector) {
    $(selector).removeClass('dp-invalid').off('.dpInvalid');
}

// ---------------------------------------------------------------- Distribute Copies (2026-11-26)
// One dialog (_DistributionPopupForm) in place of the distribution list + "New Distribution"
// grid + the separate Send. Save syncs the checked departments (AddEditDistribution adds the new
// ones and deletes the unchecked not-sent ones); Save & Send then sends every not-sent one.

var dsState = null;

function onDistributionPrepare() {
    var row = getSelectedRowData();
    if (row == null) {
        return;
    }
    gDocumentCtrlId = row.DOCUMENT_CTRL_ID;
    gDocumentTransactionId = row.DOCUMENT_TRANSACTION_ID;
    gStatus = row.STATUS;
    gDepartmentId = row.DEPARTMENT_ID;
    dsOpen(row, gCanDistribution && gStatus != 3 && gStatus != 4);
}

// read-only view of where a document went
function onclickDistribution(documentTransactionId) {
    gDocumentTransactionId = documentTransactionId;
    var row = getSelectedRowData() || {};
    if (String(row.DOCUMENT_TRANSACTION_ID) !== String(documentTransactionId)) row = { DOCUMENT_TRANSACTION_ID: documentTransactionId };
    dsOpen(row, false);
}

function dsEsc(v) {
    return $("<div>").text(v == null ? "" : String(v)).html();
}

function dsOpen(row, canEdit) {
    dsState = {
        row: row, docId: row.DOCUMENT_TRANSACTION_ID, canEdit: !!canEdit,
        canSend: !!canEdit && gCanSend && (row.STATUS == 2 || row.STATUS == 5 || row.STATUS == 6),
        departments: [], existing: {}, selected: {}, previous: null, view: "all"
    };
    $("#dsCode").text(row.DOCUMENT_CODE || "");
    $("#dsRev").text(row.REVISION != null && row.REVISION !== "" ? "Rev. " + row.REVISION : "");
    $("#dsName").text(row.DOCUMENT_NAME || "");
    $("#modalDistribution-title").text(canEdit ? "Distribute Copies" : "Distribution");
    $("#dsTools, #dsSave, #dsSaveSend").toggle(dsState.canEdit);
    $("#dsSaveSend").toggle(dsState.canSend);
    $("#dsSearch").val("");
    $("#modalDistribution .ds-view button").removeClass("active").filter("[data-view=all]").addClass("active");
    $("#dsList").empty();
    $("#dsTableWrap").hide();
    $("#dsEmptyHint, #dsNoMatch").hide();
    $("#dsLoading").show();
    $("#dsSummary").empty();
    $("#modalDistribution").modal();
    dsLoad();
}

function dsLoad() {
    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.distributionPlan,
        data: { documentTransactionId: dsState.docId },
        success: function (result) {
            $("#dsLoading").hide();
            if (!result || result.status !== true) {
                showErrorMesgGrowl((result && result.message) || "The distribution could not be loaded.");
                return;
            }
            dsState.existing = {};
            dsState.selected = {};
            (result.distributions || []).forEach(function (d) {
                dsState.existing[d.DEPARTMENT_ID] = d;
                dsState.selected[d.DEPARTMENT_ID] = true;
            });
            // a department that was distributed but is no longer active still shows
            var known = {};
            dsState.departments = (result.departments || []).slice();
            dsState.departments.forEach(function (d) { known[d.DEPARTMENT_ID] = true; });
            (result.distributions || []).forEach(function (d) {
                if (!known[d.DEPARTMENT_ID]) dsState.departments.push(d);
            });
            dsState.previous = result.previous;

            var $prev = $("#dsSamePrev");
            if (dsState.canEdit && result.previous && (result.previous.departmentIds || []).length) {
                var label = "Same as " + (result.previous.code && result.previous.code !== dsState.row.DOCUMENT_CODE ? result.previous.code + " " : "") + "Rev. " + result.previous.revision;
                $prev.show().attr("title", result.previous.departmentIds.length + " department(s)").find("span").text(label);
            } else {
                $prev.hide();
            }

            if (!dsState.canEdit) {
                // read-only: only where it went
                dsState.departments = dsState.departments.filter(function (d) { return dsState.existing[d.DEPARTMENT_ID]; });
            }
            dsRender();
        },
        error: function (result) {
            $("#dsLoading").hide();
            showErrorMesgGrowl(result);
        }
    });
}

function dsIsLocked(depId) {
    var e = dsState.existing[depId];
    return !dsState.canEdit || (e && String(e.STATUS) === "1");
}

// rows shown now: the search and the All / Selected tabs applied
function dsVisible() {
    var term = $.trim($("#dsSearch").val() || "").toLowerCase();
    var onlySelected = dsState.view === "selected";
    return dsState.departments.filter(function (d) {
        if (onlySelected && !dsState.selected[d.DEPARTMENT_ID]) return false;
        return !term || ((d.DEPARTMENT_CODE || "") + " " + (d.DEPARTMENT_NAME || "") + " " + (d.DIVISION || "") + " " + (d.DIVISION_NAME || "")).toLowerCase().indexOf(term) >= 0;
    });
}

function dsIsSent(depId) {
    var e = dsState.existing[depId];
    return !!(e && String(e.STATUS) === "1");
}

// Simple table (Hendra 2026-11-26): department, division, and a mark for the ones already sent.
function dsRender() {
    var rows = dsVisible();
    $("#dsList").html(rows.map(function (d) {
        var id = d.DEPARTMENT_ID, on = !!dsState.selected[id], sent = dsIsSent(id);
        return '<tr class="' + (sent ? 'is-sent' : on ? 'is-on' : '') + '" data-id="' + dsEsc(id) + '">' +
            (dsState.canEdit ? '<td class="ds-col-check"><input type="checkbox" class="ds-row-check" ' + (on ? 'checked ' : '') + (sent ? 'disabled ' : '') + 'aria-label="' + dsEsc(d.DEPARTMENT_CODE) + '" /></td>' : '<td class="ds-col-check"></td>') +
            '<td><span class="ds-dept-code">' + dsEsc(d.DEPARTMENT_CODE) + '</span>' + dsEsc(d.DEPARTMENT_NAME || "") + '</td>' +
            '<td class="ds-div-cell">' + dsEsc(d.DIVISION || "") + (d.DIVISION_NAME ? ' - ' + dsEsc(d.DIVISION_NAME) : '') + '</td>' +
            '<td class="ds-col-sent">' + (sent ? '<span class="ds-sent"><i class="fa fa-check-circle"></i> Sent</span>' : '') + '</td>' +
            '</tr>';
    }).join(""));

    // header box: all of the shown rows that can still change
    var free = rows.filter(function (d) { return !dsIsSent(d.DEPARTMENT_ID); });
    var onCount = free.filter(function (d) { return dsState.selected[d.DEPARTMENT_ID]; }).length;
    var all = $("#dsCheckAll")[0];
    all.checked = free.length > 0 && onCount === free.length;
    all.indeterminate = onCount > 0 && onCount < free.length;
    all.disabled = !dsState.canEdit || free.length === 0;
    $("#dsCheckAll").toggle(dsState.canEdit);

    var term = $.trim($("#dsSearch").val() || "");
    var msg = !dsState.canEdit && !term ? "This document has not been distributed yet."
        : dsState.view === "selected" && !term ? "No department chosen yet."
        : "No division or department matches your search.";
    $("#dsNoMatch").text(msg).toggle(rows.length === 0);
    $("#dsTableWrap").toggle(rows.length > 0);
    var n = Object.keys(dsState.selected).length;
    $("#dsSelCount").text(n ? n : "");
    dsSummary();
}

$(document).on("click", "#modalDistribution #dsList tr", function (e) {
    if (!dsState.canEdit) return;
    var id = String($(this).data("id"));
    if (dsIsSent(id)) return;
    var on = $(e.target).is(".ds-row-check") ? e.target.checked : !dsState.selected[id];
    dsSet(id, on);
    dsRender();
});

$(document).on("change", "#dsCheckAll", function () {
    var on = this.checked;
    dsVisible().forEach(function (d) { dsSet(String(d.DEPARTMENT_ID), on); });
    dsRender();
});

$(document).on("click", "#modalDistribution .ds-view button", function () {
    dsState.view = $(this).data("view");
    $("#modalDistribution .ds-view button").removeClass("active");
    $(this).addClass("active");
    dsRender();
});

function dsSummary() {
    var ids = Object.keys(dsState.selected);
    var notSent = ids.filter(function (id) { var e = dsState.existing[id]; return !(e && String(e.STATUS) === "1"); }).length;
    $("#dsEmptyHint").toggle(dsState.canEdit && ids.length === 0);
    $("#dsSummary").html(ids.length
        ? '<b>' + ids.length + '</b> department' + (ids.length > 1 ? 's' : '') + (notSent ? ' · <span class="ds-pending">' + notSent + ' not sent yet</span>' : ' · all sent')
        : 'No department chosen yet');
    $("#dsSave").prop("disabled", !dsDirty());
    $("#dsSaveSend").prop("disabled", notSent === 0);
    $("#dsSaveSendText").text(notSent ? (dsDirty() ? "Save & Send (" + notSent + ")" : "Send (" + notSent + ")") : "Save & Send");
}

function dsDirty() {
    var sel = dsState.selected, ex = dsState.existing;
    return Object.keys(sel).some(function (id) { return !ex[id]; }) || Object.keys(ex).some(function (id) { return !sel[id]; });
}

function dsSet(depId, on) {
    if (dsIsLocked(depId)) return;
    if (on) dsState.selected[depId] = true; else delete dsState.selected[depId];
}

$(document).on("input", "#dsSearch", function () { dsRender(); });

$(document).on("click", "#dsSamePrev", function () {
    var prev = dsState.previous;
    if (!prev) return;
    var known = {};
    dsState.departments.forEach(function (d) { known[String(d.DEPARTMENT_ID)] = d; });
    var missing = 0;
    (prev.departmentIds || []).forEach(function (id) {
        id = String(id);
        if (known[id]) dsSet(id, true); else missing++;
    });
    dsRender();
    showSuccessMesgGrowl("Selected the departments of Rev. " + prev.revision + "."
        + (missing ? " " + missing + " of them no longer exist." : ""));
});

$(document).on("click", "#dsSave", function () { dsSave(false); });
$(document).on("click", "#dsSaveSend", function () {
    var notSent = Object.keys(dsState.selected).filter(function (id) { var e = dsState.existing[id]; return !(e && String(e.STATUS) === "1"); }).length;
    showConfirmMesg("Send document \"" + (dsState.row.DOCUMENT_CODE || "") + "\" to " + notSent + " department(s)? They are notified by email.",
        function () { dsSave(true); }, "Confirmation", "Send", "Cancel");
});

// Saves the checked departments, then (send) sends every not-sent one.
function dsSave(send) {
    var docId = parseInt(dsState.docId, 10);
    var ids = Object.keys(dsState.selected);

    function done(message) {
        if (!send) {
            showSuccessMesgGrowl(message || "Distribution saved.");
            onSearch();
            dsLoad();
            return;
        }
        $.ajax({
            type: "POST",
            url: p4dMaintenanceConfig.urls.sendDistributionAll,
            dataType: "json",
            traditional: true,
            data: { DOCUMENT_TRANSACTION_ID: docId },
            success: function (result) {
                popUpProgressHide();
                if (result.status == true) {
                    showSuccessMesgGrowl(result.message);
                    onSearch();
                    $("#modalDistribution").modal("hide");
                } else {
                    showErrorMesgGrowl(result.message);
                    dsLoad();
                }
            },
            error: function (result) {
                popUpProgressHide();
                showErrorMesgGrowl(result);
            }
        });
    }

    if (!dsDirty()) { popUpProgressShow(); done(); return; }

    popUpProgressShow();
    if (ids.length === 0) {
        // nothing chosen: remove the not-sent ones (AddEditDistribution needs at least one row)
        var drop = Object.keys(dsState.existing).map(function (id) { return dsState.existing[id].DISTRIBUTION_ID; });
        $.ajax({
            type: "POST",
            url: p4dMaintenanceConfig.urls.deleteDistributionMultiple,
            dataType: "json",
            traditional: true,
            data: { distributionIds: drop },
            success: function (result) {
                popUpProgressHide();
                if (result.status == true) done("Distribution saved."); else showErrorMesgGrowl(result.message);
            },
            error: function (result) { popUpProgressHide(); showErrorMesgGrowl(result); }
        });
        return;
    }

    $.ajax({
        type: "POST",
        url: p4dMaintenanceConfig.urls.addEditDistribution,
        contentType: "application/json",
        data: JSON.stringify(ids.map(function (id) { return { DOCUMENT_TRANSACTION_ID: docId, DEPARTMENT_ID: String(id) }; })),
        success: function (result) {
            if (result.status == true) {
                if (!send) popUpProgressHide();
                done(result.message);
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
