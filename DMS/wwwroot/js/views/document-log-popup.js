// Document Log popup (2026-12-09). Server values come from documentLogPopupConfig in
// Views/Shared/_DocumentLogPopup.cshtml. Used by Document Preparation and Document Registration.
var DLP_TYPES = {
    "1": { key: "view", label: "View" },
    "3": { key: "download", label: "Download" },
    "2": { key: "print", label: "Print" },
    "4": { key: "ack", label: "Acknowledged" }
};

function dlpEsc(value) {
    return $("<div>").text(value == null ? "" : String(value)).html();
}

function dlpGrid() {
    var $grid = $("#datagridDocumentLog");
    if ($grid.data("dxDataGrid")) return $grid.dxDataGrid("instance");

    return $grid.dxDataGrid(dmsGridOptions({
        dataSource: [],
        headerFilter: { visible: false },
        columnChooser: { enabled: false },
        columnAutoWidth: false,
        wordWrapEnabled: true,
        height: 380,
        noDataText: "No one has opened this document yet.",
        columns: [
            {
                caption: "No", width: 52, alignment: "center",
                cellTemplate: function (c, o) { c.text(o.component.pageIndex() * o.component.pageSize() + o.row.rowIndex + 1); }
            },
            {
                dataField: "LOG_TYPE", caption: "Action", width: 130, alignment: "center",
                cellTemplate: function (c, o) {
                    var t = DLP_TYPES[o.value] || { key: "view", label: o.value || "-" };
                    c.html('<span class="dlp-pill ' + t.key + '">' + dlpEsc(t.label) + '</span>');
                }
            },
            {
                dataField: "CREATED_BY", caption: "User",
                cellTemplate: function (c, o) {
                    var name = o.data.FULL_NAME || o.data.CREATED_BY;
                    c.html('<div class="dlp-user"><b>' + dlpEsc(name) + '</b>' +
                        (o.data.FULL_NAME ? '<span>' + dlpEsc(o.data.CREATED_BY) + '</span>' : '') + '</div>');
                }
            },
            {
                dataField: "CREATED_DT", caption: "Date", width: 170,
                cellTemplate: function (c, o) { c.text(o.value ? moment(o.value).format("DD MMM YYYY HH:mm:ss") : "-"); }
            }
        ]
    })).dxDataGrid("instance");
}

function onclickLog(documentId) {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: documentLogPopupConfig.urls.getDocumentLog,
        data: { documentTransactionId: documentId }
    }).done(function (result) {
        popUpProgressHide();
        if (!result || result.status !== true) {
            showErrorMesgGrowl((result && result.message) || "The document log could not be loaded.");
            return;
        }
        var rows = result.data || [];
        var count = function (type) { return rows.filter(function (r) { return r.LOG_TYPE == type; }).length; };
        $("#dlpView").text(count("1"));
        $("#dlpDownload").text(count("3"));
        $("#dlpPrint").text(count("2"));
        $("#dlpAck").text(count("4"));

        $("#modalDocumentLog").one("shown.bs.modal", function () {
            var grid = dlpGrid();
            grid.option("dataSource", rows);
            grid.pageIndex(0);
            grid.updateDimensions();
        }).modal("show");
    }).fail(function () {
        popUpProgressHide();
        showErrorMesgGrowl("The document log could not be loaded. Please try again.");
    });
}
