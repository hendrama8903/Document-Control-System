// QR scan from the top bar search box (2026-11-27). The webcam reads the QR printed on a document
// page (jsQR, loaded on first use): the document QR opens the document check (/Verify/Doc), a
// signature QR its verification, any other text is searched. Only the query part of a DCS link is
// kept, so a QR printed with another server address still opens on this DCS.
(function () {
    var btn = document.getElementById("admQrScan");
    if (!btn || !window.qrScanConfig) return;

    var DOC = /Verify\/Doc\?([^\s#]+)/i;
    var SIGN = /Verify\/Signature\/([0-9a-fA-F]{32})(?![0-9a-fA-F])/i;

    var overlay = null, video, canvas, ctx, status, stream = null, lastScan = 0;

    function loadJsQr(done) {
        if (window.jsQR) { done(); return; }
        var s = document.createElement("script");
        s.src = qrScanConfig.jsqr;
        s.onload = done;
        s.onerror = function () { setStatus("bad", "The QR reader could not be loaded."); };
        document.head.appendChild(s);
    }

    function build() {
        overlay = document.createElement("div");
        overlay.className = "qrs-overlay";
        overlay.setAttribute("role", "dialog");
        overlay.setAttribute("aria-modal", "true");
        overlay.setAttribute("aria-labelledby", "qrsTitle");
        overlay.innerHTML =
            '<div class="qrs-box">' +
              '<div class="qrs-head">' +
                '<div class="qrs-head-icon"><i class="fa fa-qrcode"></i></div>' +
                '<div class="qrs-head-text"><div class="qrs-title" id="qrsTitle">Scan Document QR Code</div>' +
                  '<div class="qrs-sub">Hold the QR code printed on the document in front of the camera.</div></div>' +
                '<button type="button" class="qrs-close" aria-label="Close"><i class="fa fa-times"></i></button>' +
              '</div>' +
              '<div class="qrs-camera"><video playsinline muted></video><div class="qrs-frame"></div></div>' +
              '<div class="qrs-status"></div>' +
              '<div class="qrs-foot">A USB QR scanner needs no camera: click the search box and scan.</div>' +
            '</div>';
        document.body.appendChild(overlay);
        video = overlay.querySelector("video");
        status = overlay.querySelector(".qrs-status");
        canvas = document.createElement("canvas");
        ctx = canvas.getContext("2d", { willReadFrequently: true });
        overlay.querySelector(".qrs-close").addEventListener("click", close);
        overlay.addEventListener("mousedown", function (e) { if (e.target === overlay) close(); });
    }

    function setStatus(kind, text) {
        status.className = "qrs-status" + (kind ? " qrs-" + kind : "");
        status.textContent = text || "";
    }

    function open() {
        if (!overlay) build();
        overlay.classList.add("open");
        document.addEventListener("keydown", onKey);
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
            setStatus("bad", "This browser cannot use the camera here. Open DCS over HTTPS, or use Verify Document to upload a photo.");
            return;
        }
        setStatus("", "Starting the camera...");
        loadJsQr(function () {
            navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment", width: { ideal: 1280 } } })
                .then(function (s) {
                    if (!overlay.classList.contains("open")) { s.getTracks().forEach(function (t) { t.stop(); }); return; }
                    stream = s;
                    video.srcObject = s;
                    video.play();
                    setStatus("", "Looking for a QR code...");
                    requestAnimationFrame(tick);
                })
                .catch(function () {
                    setStatus("bad", "The camera could not be started. Allow camera access for this site.");
                });
        });
    }

    function stop() {
        if (stream) stream.getTracks().forEach(function (t) { t.stop(); });
        stream = null;
        if (video) video.srcObject = null;
    }

    function close() {
        stop();
        if (overlay) overlay.classList.remove("open");
        document.removeEventListener("keydown", onKey);
    }

    function onKey(e) { if (e.key === "Escape") close(); }

    function tick(time) {
        if (!stream) return;
        if (time - lastScan > 200 && video.readyState === video.HAVE_ENOUGH_DATA) {
            lastScan = time;
            var scale = Math.min(1, 960 / Math.max(video.videoWidth, video.videoHeight));
            canvas.width = Math.round(video.videoWidth * scale);
            canvas.height = Math.round(video.videoHeight * scale);
            ctx.drawImage(video, 0, 0, canvas.width, canvas.height);
            var code = jsQR(ctx.getImageData(0, 0, canvas.width, canvas.height).data, canvas.width, canvas.height, { inversionAttempts: "dontInvert" });
            if (code && code.data) { go(code.data); return; }
        }
        requestAnimationFrame(tick);
    }

    function go(text) {
        stop();
        setStatus("ok", "QR code read. Opening...");
        var doc = DOC.exec(text), sign = SIGN.exec(text);
        if (doc) window.location.href = qrScanConfig.docUrl + "?" + doc[1];
        else if (sign) window.location.href = qrScanConfig.signatureUrl + sign[1].toLowerCase();
        else window.location.href = qrScanConfig.searchUrl + "?q=" + encodeURIComponent(text.substring(0, 200));
    }

    btn.addEventListener("click", function (e) { e.preventDefault(); open(); });
    window.addEventListener("beforeunload", stop);
})();
