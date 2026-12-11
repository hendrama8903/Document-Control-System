// SignaturePad.
(function () {
    var FONTS = ["Segoe Script", "Segoe Print", "Ink Free", "Gabriola"];   // = SignatureService.TypeFonts
    var W = 600, H = 200;
    var overlay = document.getElementById('esignOverlay');
    var canvas = document.getElementById('esignCanvas');
    var ctx = canvas.getContext('2d');
    var hint = document.getElementById('esignHint');
    var textInput = document.getElementById('esignText');
    var fontsBox = document.getElementById('esignFonts');
    var confirmBtn = document.getElementById('esignConfirm');
    var errorBox = document.getElementById('esignError');
    var strokes = [], current = null, mode = 'DRAW', font = FONTS[0], options = {};
    // Signing method from Administration > Signature Settings: TULIS (draw/type), QR or UPLOAD.
    var setting = 'TULIS', hasProfileImage = false, loading = false;
    var tabsBox = document.getElementById('esignTabs');
    var loadingBox = document.getElementById('esignLoading');
    var consentCheck = document.getElementById('esignConsentCheck');
    var signer = { name: '', position: '' }, profileImage = null;
    var MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    function $id(id) { return document.getElementById(id); }

    // Kanvas tajam di layar high-DPI; koordinat yang disimpan tetap skala logis 600x200
    function setupCanvas() {
        var ratio = window.devicePixelRatio || 1;
        canvas.width = W * ratio; canvas.height = H * ratio;
        ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
        redraw();
    }

    function redraw() {
        ctx.clearRect(0, 0, W, H);
        ctx.strokeStyle = '#142878'; ctx.fillStyle = '#142878';
        ctx.lineWidth = 2.6; ctx.lineCap = 'round'; ctx.lineJoin = 'round';
        strokes.forEach(function (s) {
            if (s.length === 1) { ctx.beginPath(); ctx.arc(s[0][0], s[0][1], 1.4, 0, Math.PI * 2); ctx.fill(); return; }
            ctx.beginPath(); ctx.moveTo(s[0][0], s[0][1]);
            for (var i = 1; i < s.length - 1; i++) {
                var mx = (s[i][0] + s[i + 1][0]) / 2, my = (s[i][1] + s[i + 1][1]) / 2;
                ctx.quadraticCurveTo(s[i][0], s[i][1], mx, my);
            }
            ctx.lineTo(s[s.length - 1][0], s[s.length - 1][1]);
            ctx.stroke();
        });
        hint.style.display = strokes.length ? 'none' : '';
        renderPreview();
    }

    function point(e) {
        var r = canvas.getBoundingClientRect();
        return [Math.round((e.clientX - r.left) * W / r.width * 10) / 10, Math.round((e.clientY - r.top) * H / r.height * 10) / 10];
    }

    canvas.addEventListener('pointerdown', function (e) {
        e.preventDefault();
        canvas.setPointerCapture(e.pointerId);
        current = [point(e)]; strokes.push(current); redraw(); refresh();
    });
    canvas.addEventListener('pointermove', function (e) {
        if (!current) return;
        var p = point(e), last = current[current.length - 1];
        if (Math.abs(p[0] - last[0]) + Math.abs(p[1] - last[1]) < 1.5) return;   // buang titik yang terlalu rapat
        current.push(p); redraw();
    });
    ['pointerup', 'pointercancel', 'pointerleave'].forEach(function (ev) {
        canvas.addEventListener(ev, function () { current = null; refresh(); });
    });

    function pointCount() { return strokes.reduce(function (n, s) { return n + s.length; }, 0); }

    function refresh() {
        var ok = loading ? false
            : setting === 'QR' ? true
            : setting === 'UPLOAD' ? hasProfileImage
            : mode === 'DRAW' ? pointCount() >= 10 : textInput.value.trim().length >= 2;
        confirmBtn.disabled = !ok || !consentCheck.checked;
        errorBox.textContent = '';
        if (mode === 'TYPE') renderFonts();
        renderPreview();
    }

    function renderFonts() {
        var text = textInput.value.trim() || 'Your Name';
        fontsBox.innerHTML = '';
        FONTS.forEach(function (f) {
            var b = document.createElement('button');
            b.type = 'button'; b.className = 'esign-font' + (f === font ? ' active' : '');
            b.style.fontFamily = '"' + f + '", cursive'; b.textContent = text; b.title = f;
            b.onclick = function () { font = f; renderFonts(); renderPreview(); };
            fontsBox.appendChild(b);
        });
    }

    function setMode(m) {
        mode = m;
        document.querySelectorAll('.esign-tab').forEach(function (t) { t.classList.toggle('active', t.getAttribute('data-tab') === m); });
        document.getElementById('esignDrawPanel').style.display = m === 'DRAW' ? '' : 'none';
        document.getElementById('esignTypePanel').style.display = m === 'TYPE' ? '' : 'none';
        if (m === 'DRAW') setupCanvas(); else setTimeout(function () { textInput.focus(); }, 0);
        refresh();
    }

    document.querySelectorAll('.esign-tab').forEach(function (t) {
        t.addEventListener('click', function () { setMode(t.getAttribute('data-tab')); });
    });
    document.getElementById('esignClear').onclick = function () { strokes = []; redraw(); refresh(); };
    textInput.addEventListener('input', refresh);
    consentCheck.addEventListener('change', refresh);

    function close() { overlay.classList.remove('open'); options = {}; }
    document.getElementById('esignCancel').onclick = close;
    document.getElementById('esignClose').onclick = close;
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && overlay.classList.contains('open')) close(); });

    confirmBtn.onclick = function () {
        // QR token and the uploaded image are filled in by the server (SignatureService.Prepare).
        var sig = setting === 'QR' ? { SIGN_METHOD: 'QR', SIGN_DATA: 'CONFIRM', SIGN_FONT: '' }
            : setting === 'UPLOAD' ? { SIGN_METHOD: 'UPLOAD', SIGN_DATA: 'CONFIRM', SIGN_FONT: '' }
            : mode === 'DRAW'
            ? { SIGN_METHOD: 'DRAW', SIGN_DATA: JSON.stringify({ w: W, h: H, strokes: strokes }), SIGN_FONT: '' }
            : { SIGN_METHOD: 'TYPE', SIGN_DATA: textInput.value.trim(), SIGN_FONT: font };
        var callback = options.onSigned;
        close();
        if (callback) callback(sig);
    };

    window.openSignaturePad = function (opts) {
        options = opts || {};
        $id('esignTitle').textContent = options.title || 'Sign document';

        // the document being signed; without one (e.g. not numbered yet) the subtitle
        var doc = options.document || {};
        var hasDoc = !!(doc.code || doc.name);
        $id('esignDoc').style.display = doc.code ? '' : 'none';
        $id('esignDocCode').textContent = doc.code || '';
        $id('esignDocRev').textContent = doc.revision !== undefined && doc.revision !== null && doc.revision !== '' ? 'Rev. ' + doc.revision : '';
        $id('esignDocRev').style.display = $id('esignDocRev').textContent ? '' : 'none';
        $id('esignSub').textContent = hasDoc && doc.name ? doc.name : (options.subtitle || '');

        $id('esignRole').textContent = options.role || '';
        $id('esignRole').style.display = options.role ? '' : 'none';
        $id('esignConsent').textContent = options.consent ||
            'I have reviewed this document and this electronic signature is mine.';
        consentCheck.checked = false;
        confirmBtn.textContent = options.confirmText || 'Sign';
        strokes = []; textInput.value = options.defaultName || ''; font = FONTS[0];
        signer = { name: '', position: '' };
        showSigner();
        overlay.classList.add('open');
        setting = null;
        showPanels(null);
        loading = true; refresh();

        fetch('/SignatureSetting/Current', { credentials: 'same-origin', cache: 'no-store' })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (!res || res.status !== true) throw new Error((res && res.message) || 'Signature settings could not be loaded.');
                setting = res.method || 'TULIS';
                profileImage = res.profileImage || null;
                hasProfileImage = !!profileImage;
                signer = res.signer || signer;
                if (!textInput.value && signer.name) textInput.value = signer.name;
                showSigner();
                loading = false;
                showPanels(setting);
            })
            .catch(function (err) {
                loading = false;
                showPanels(null);
                refresh();
                errorBox.textContent = err.message || 'Signature settings could not be loaded. Please try again.';
            });
    };

    function showSigner() {
        var name = signer.name || '';
        var position = options.position || signer.position || '';
        $id('esignSignerName').textContent = name || '...';
        $id('esignSignerPos').textContent = position ? ' · ' + position : '';
        var initials = name.split(/\s+/).filter(Boolean).slice(0, 2).map(function (w) { return w.charAt(0); }).join('').toUpperCase();
        $id('esignAvatar').textContent = initials || '?';
        $id('esignPreviewName').textContent = name || 'Your name';
        $id('esignPreviewPos').textContent = position;
        var d = new Date();
        $id('esignPreviewDate').textContent = d.getDate() + ' ' + MONTHS[d.getMonth()] + ' ' + d.getFullYear();
    }

    // The signature part of the preview box, following the signing method.
    function renderPreview() {
        var box = $id('esignPreviewSign');
        if (!box) return;
        box.innerHTML = '';
        box.className = 'esign-preview-sign';
        if (setting === 'QR') {
            box.innerHTML = '<i class="fa fa-qrcode"></i>';
            box.classList.add('is-qr');
        } else if (setting === 'UPLOAD') {
            if (hasProfileImage) {
                var img = document.createElement('img'); img.src = profileImage; img.alt = 'Your signature';
                box.appendChild(img);
            } else {
                box.innerHTML = '<span class="esign-preview-empty">No image</span>';
            }
        } else if (setting === 'TULIS' && mode === 'DRAW') {
            if (!strokes.length) { box.innerHTML = '<span class="esign-preview-empty">Your signature</span>'; return; }
            var c = document.createElement('canvas');
            var ratio = window.devicePixelRatio || 1, pw = 150, ph = 50;
            c.width = pw * ratio; c.height = ph * ratio; c.style.width = pw + 'px'; c.style.height = ph + 'px';
            var p = c.getContext('2d');
            p.setTransform(ratio * pw / W, 0, 0, ratio * ph / H, 0, 0);
            p.strokeStyle = '#142878'; p.fillStyle = '#142878'; p.lineWidth = 3.2; p.lineCap = 'round'; p.lineJoin = 'round';
            strokes.forEach(function (s) {
                p.beginPath(); p.moveTo(s[0][0], s[0][1]);
                if (s.length === 1) { p.arc(s[0][0], s[0][1], 1.6, 0, Math.PI * 2); p.fill(); return; }
                for (var i = 1; i < s.length; i++) p.lineTo(s[i][0], s[i][1]);
                p.stroke();
            });
            box.appendChild(c);
        } else if (setting === 'TULIS') {
            var t = document.createElement('span');
            t.className = 'esign-preview-typed';
            t.style.fontFamily = '"' + font + '", cursive';
            t.textContent = textInput.value.trim() || 'Your Name';
            box.appendChild(t);
        }
    }

    var METHOD_TEXT = {
        QR: 'A QR code. Scanning it opens a verification page in DCS that shows who signed and when.',
        UPLOAD: 'The signature image from your Profile.',
        TULIS: 'Your drawn or typed signature, with your name and position.'
    };
    var METHOD_ICON = { QR: 'fa-qrcode', UPLOAD: 'fa-picture-o', TULIS: 'fa-pencil' };

    // null = only the loading text; otherwise the panels for that signing method.
    function showPanels(method) {
        loadingBox.style.display = method === null && loading ? '' : 'none';
        tabsBox.style.display = method === 'TULIS' ? '' : 'none';
        $id('esignPrint').style.display = method ? '' : 'none';
        $id('esignHeadIcon').innerHTML = '<i class="fa ' + (METHOD_ICON[method] || 'fa-pencil') + '"></i>';

        var desc = $id('esignPrintDesc');
        if (method === 'UPLOAD' && !hasProfileImage) {
            desc.innerHTML = '<span class="esign-warn">No signature image yet.</span> Upload it in ' +
                '<a href="/User/Profile" target="_blank">Profile</a> first, then sign again.';
        } else {
            desc.textContent = METHOD_TEXT[method] || '';
        }

        if (method === 'TULIS') {
            setMode('DRAW');
        } else {
            $id('esignDrawPanel').style.display = 'none';
            $id('esignTypePanel').style.display = 'none';
            refresh();
        }
    }

    window.appendSignature = function (target, sig) {
        if (!sig) return target;
        if (typeof FormData !== 'undefined' && target instanceof FormData) {
            target.append('SIGN_METHOD', sig.SIGN_METHOD); target.append('SIGN_DATA', sig.SIGN_DATA); target.append('SIGN_FONT', sig.SIGN_FONT || '');
        } else {
            target.SIGN_METHOD = sig.SIGN_METHOD; target.SIGN_DATA = sig.SIGN_DATA; target.SIGN_FONT = sig.SIGN_FONT || '';
        }
        return target;
    };

    window.addEventListener('resize', function () { if (overlay.classList.contains('open') && mode === 'DRAW') setupCanvas(); });
})();
