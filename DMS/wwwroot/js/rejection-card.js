// Rejection card (2026-12-09, shared since 2026-12-10): why QMS rejected a P4D registration, who
// rejected it and when, what to do next, and the markups QMS made on the document. Used by the
// Document Registration grid and the revision history popup.
//   dmsRejectionCard({
//       anchor: $element | null,      // shown next to it; centred when null
//       code: "QLT/IK/QSY/002",
//       reason: "...", by: "Name", at: date, markupCount: 3,
//       load: function (done) { done({ reason, by, at, markupCount }) },   // optional: fills in later
//       next: "Fix the document, then register it again.",                 // optional
//       onViewMarkup: function () {},  // optional, shown when there are markups
//       onDelete: function () {}       // optional
//   })
(function () {
    function close() {
        $(".rc-card").remove();
        $(document).off(".rcCard");
        $(window).off(".rcCard");
    }

    function when(at) { return at ? moment(at).format("DD MMM YYYY HH:mm") : ""; }

    window.dmsCloseRejectionCard = close;

    window.dmsRejectionCard = function (opts) {
        close();
        var $foot = $('<div class="rc-foot">');
        var $card = $('<div class="rc-card" role="dialog" aria-label="Rejection reason">').append(
            $('<div class="rc-head">').append(
                '<i class="fa fa-ban"></i>',
                $("<div>").append($("<b>").text("Rejected by QMS"), $("<span>").text(opts.code || "")),
                $('<button type="button" class="rc-close" aria-label="Close">&times;</button>').on("click", close)),
            $('<div class="rc-label">').text("Reason"),
            $('<div class="rc-text">').text(opts.reason || "-"),
            $('<div class="rc-by">').html('<i class="fa fa-user-o"></i> <span></span>'),
            opts.next ? $('<div class="rc-next">').append('<i class="fa fa-lightbulb-o"></i> ', document.createTextNode(opts.next)) : null,
            $foot
        ).appendTo("body");

        var markupButton = null;
        function fill(info) {
            if (info.reason) $card.find(".rc-text").text(info.reason);
            var by = info.by ? "Rejected by " + info.by : "Rejected by Document Control";
            if (info.at) by += " · " + when(info.at);
            $card.find(".rc-by span").text(by);
            if (opts.onViewMarkup && info.markupCount > 0 && !markupButton) {
                markupButton = $('<button type="button" class="dp-btn dp-btn-outline"><i class="fa fa-pencil-square-o"></i> View Markup (' + info.markupCount + ')</button>')
                    .on("click", function () { close(); opts.onViewMarkup(); })
                    .prependTo($foot);
            }
        }

        if (opts.onDelete) {
            $('<button type="button" class="dp-btn dp-btn-outline-danger"><i class="fa fa-trash-o"></i> Delete Registration</button>')
                .on("click", function () { close(); opts.onDelete(); }).appendTo($foot);
        }
        $('<button type="button" class="dp-btn dp-btn-outline">Close</button>').on("click", close).appendTo($foot);

        fill({ reason: opts.reason, by: opts.by, at: opts.at, markupCount: opts.markupCount });
        if (opts.load) {
            if (!opts.by) $card.find(".rc-by span").text("Loading...");
            opts.load(function (info) { if (info) fill(info); });
        }

        // next to the anchor (below it, or above when there is no room); centred without one
        var w = $card.outerWidth(), h = $card.outerHeight(), left, top;
        var $a = opts.anchor;
        if ($a && $a.length) {
            var r = $a[0].getBoundingClientRect();
            left = r.left + r.width / 2 - w / 2;
            top = r.bottom + 8 + h > window.innerHeight ? r.top - h - 8 : r.bottom + 8;
        } else {
            left = (window.innerWidth - w) / 2; top = (window.innerHeight - h) / 3;
        }
        $card.css({ left: Math.max(8, Math.min(left, window.innerWidth - w - 8)) + "px", top: Math.max(8, top) + "px" });
        $card.find(".rc-close").trigger("focus");

        setTimeout(function () {
            $(document).on("mousedown.rcCard", function (e) { if (!$(e.target).closest(".rc-card").length) close(); })
                .on("keydown.rcCard", function (e) { if (e.key === "Escape") { e.stopPropagation(); close(); } });
            $(window).on("resize.rcCard", close);
            $(".dx-scrollable-container").one("scroll.rcCard", close);
        }, 0);
    };
})();
