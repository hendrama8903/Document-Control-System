// User. Server values come from userConfig in the view.
var gCanEdit = userConfig.canEdit;
var gCanDelete = userConfig.canDelete;
var gCanPosition = userConfig.canPosition;
var gCanRestore = userConfig.canRestore;

var UM_ROLE_COLORS = [
    { bg: "#E7F1FB", fg: "#1C3FA6" },
    { bg: "#F1EAFB", fg: "#6C3FB5" },
    { bg: "#E4F7EC", fg: "#1E9E63" },
    { bg: "#FFF4DC", fg: "#B36B00" },
    { bg: "#FDECEC", fg: "#C62828" },
    { bg: "#E6F7F5", fg: "#0E8074" }
];

function umRoleColor(roleId) {
    var id = roleId || "";
    var hash = 0;
    for (var i = 0; i < id.length; i++) { hash = (hash * 31 + id.charCodeAt(i)) >>> 0; }
    return UM_ROLE_COLORS[hash % UM_ROLE_COLORS.length];
}

$(document).ready(function () {
    var gridStore = new DevExpress.data.CustomStore({
        key: "USERNAME",
        loadMode: "raw",
        load: function () {
            var d = $.Deferred();

            $.ajax({
                type: "POST",
                url: userConfig.urls.searchAll,
                data: {
                    draw: 1,
                    start: 0,
                    length: 100000
                }
            }).done(function (result) {
                var data = result.data == "" ? [] : result.data;
                renderUserStats(data);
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
        selection: {
            mode: "multiple",
            showCheckBoxesMode: "always",
            allowSelectAll: false
        },
        onSelectionChanged: dmsKeepOneSelected,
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
            { dataField: "USERNAME", caption: "Username", fixed: true, fixedPosition: "left" },
            { dataField: "REG_NO", caption: "Employee ID" },
            {
                caption: "Full Name",
                dataField: "FULL_NAME",
                cellTemplate: function (container, options) {
                    var row = options.data;
                    var $cell = $("<div>").addClass("um-avatar-cell");
                    $("<img>").attr("src", row.FILE_PATH ? row.FILE_PATH : userConfig.urls.userImage)
                        .attr("onerror", "this.onerror=null;this.src='" + userConfig.urls.userImage + "';")
                        .appendTo($cell);
                    $("<span>").text(row.FULL_NAME || "").appendTo($cell);
                    $cell.appendTo(container);
                }
            },
            { dataField: "EMAIL", caption: "Email" },
            {
                name: "EMAIL_ENABLED",
                caption: "Email Notification",
                alignment: "center",
                width: 150,
                calculateCellValue: function (row) { return row.EMAIL_ENABLED ? "On" : "Off"; },
                cellTemplate: function (container, options) {
                    umAppendEmailToggle(container, options.data);
                }
            },
            { dataField: "PHONE", caption: "Phone" },
            {
                dataField: "DEPARTMENT_NAME",
                caption: "Department",
                calculateDisplayValue: function (row) {
                    return row.DEPARTMENT_CODE != null ? row.DEPARTMENT_CODE + " - " + row.DEPARTMENT_NAME : "";
                }
            },
            { dataField: "POSITION_NAME", caption: "Position" },
            {
                caption: "Role",
                dataField: "ROLE_NAME",
                cellTemplate: function (container, options) {
                    var row = options.data;
                    if (!row.ROLE_NAME) { return; }
                    var c = umRoleColor(row.ROLE_ID);
                    $("<span>").addClass("um-role-pill").css({ background: c.bg, color: c.fg }).text(row.ROLE_NAME).appendTo(container);
                }
            },
            {
                caption: "Login Type",
                alignment: "center",
                calculateCellValue: function (row) {
                    return row.AD_USER == "1" ? "AD" : "Local";
                }
            },
            {
                caption: "Status",
                calculateCellValue: function (row) {
                    return row.DELETE_FLAG == "1" ? "Inactive" : "Active";
                },
                cellTemplate: function (container, options) {
                    var inactive = options.data.DELETE_FLAG == "1";
                    var $cell = $("<div>").addClass("um-status-cell");
                    $("<span>").addClass("um-status-dot").toggleClass("inactive", inactive).appendTo($cell);
                    $("<span>").text(inactive ? "Inactive" : "Active").appendTo($cell);
                    $cell.appendTo(container);
                }
            },
            { dataField: "POSITION_NAME", caption: "Position", visible: false },
            {
                caption: "Division",
                visible: false,
                calculateCellValue: function (row) {
                    return row.DIVISION != null ? row.DIVISION + " - " + row.DIVISION_NAME : "";
                }
            },
            {
                caption: "Section",
                visible: false,
                calculateCellValue: function (row) {
                    return row.SECTION_CODE != null ? row.SECTION_CODE + " - " + row.SECTION_NAME : "";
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
                    umAppendActionKebab(container, options.data);
                }
            }
        ]
    }));

    bindGridToolbar("columns filters reset refresh resize");

});

function renderUserStats(data) {
    var total = data.length;
    var inactive = data.filter(function (r) { return r.DELETE_FLAG == "1"; }).length;
    var active = total - inactive;
    var pct = total > 0 ? ((active / total) * 100).toFixed(1) : "0.0";

    $("#userStatTotal").text(total);
    $("#userStatActive").text(active);
    $("#userStatActivePct").text(pct + "% of total users");
    $("#userStatInactive").text(inactive);
}

// Email notification per user (2026-12-08). Off: no email from DMS, in-app notifications stay.
function umAppendEmailToggle(container, row) {
    var $checkbox = $("<input>").attr({ type: "checkbox", "aria-label": "Email notification for " + row.USERNAME })
        .prop("checked", !!row.EMAIL_ENABLED)
        .prop("disabled", !gCanEdit || row.DELETE_FLAG == "1")
        .on("change", function () { umSetEmailEnabled(row, this.checked, $checkbox); });

    $("<label>").addClass("dms-toggle").attr("title", "In-app notifications are always sent")
        .append($checkbox, $("<span>").addClass("dms-toggle-slider"))
        .appendTo(container);
}

function umSetEmailEnabled(row, enabled, $checkbox) {
    $checkbox.prop("disabled", true);
    $.ajax({
        type: "POST",
        url: userConfig.urls.setEmailEnabled,
        dataType: "json",
        data: { username: row.USERNAME, enabled: enabled }
    }).done(function (result) {
        if (result.status) {
            showSuccessMesgGrowl(result.message);
            $("#datagrid").dxDataGrid("instance").refresh();
        } else {
            $checkbox.prop("checked", !enabled);
            showErrorMesgGrowl(result.message);
        }
    }).fail(function () {
        $checkbox.prop("checked", !enabled);
        showErrorMesgGrowl("The email setting could not be saved. Please try again.");
    }).always(function () {
        $checkbox.prop("disabled", false);
    });
}

function umCloseActionMenu() {
    $(".um-dropdown-menu").remove();
}

// Apakah baris ini punya minimal satu aksi untuk user login - harus sejalan
// dengan isi umOpenActionMenu. Role yang punya akses menu User tapi tanpa
// fungsi USER-EDIT/POSITION/DELETE/RESTORE dulu melihat dropdown kosong.
function umHasAnyAction(row) {
    if (row.DELETE_FLAG == "1") return gCanRestore;
    return gCanEdit || gCanPosition || gCanDelete;
}

function umAppendActionKebab(container, row) {
    container.css("white-space", "nowrap");

    if (!umHasAnyAction(row)) {
        container.append($("<span>").addClass("text-muted").text("-"));
        return;
    }

    var $btn = $("<button>").attr({ type: "button", title: "Actions" }).addClass("dp-act-kebab")
        .html('<i class="fa fa-ellipsis-v"></i>')
        .on("click", function (e) {
            e.stopPropagation();
            var alreadyOpenForThisButton = $btn.data("menu-open");
            umCloseActionMenu();
            if (alreadyOpenForThisButton) {
                $btn.data("menu-open", false);
                return;
            }
            umOpenActionMenu($btn, row);
            $btn.data("menu-open", true);
        });

    container.append($btn);
}

function umOpenActionMenu($btn, row) {
    var $menu = $("<ul>").addClass("dropdown-menu dp-dropdown-menu um-dropdown-menu")
        .css({ position: "fixed", "z-index": 2000, "min-width": "160px", background: "#fff", margin: 0, "list-style": "none" });

    var inactive = row.DELETE_FLAG == "1";

    if (!inactive) {
        if (gCanEdit) {
            $("<li>").append($("<button>").attr("type", "button").addClass("dp-menu-edit").html('<i class="fa fa-pencil"></i> Edit').on("click", function (e) {
                e.stopPropagation(); umCloseActionMenu(); onEditPrepare(row);
            })).appendTo($menu);
        }
        if (gCanDelete) {
            if ($menu.children().length > 0) {
                $menu.append('<li class="divider"></li>');
            }
            $("<li>").append($("<button>").attr("type", "button").addClass("dp-menu-delete").html('<i class="fa fa-trash-o"></i> Delete').on("click", function (e) {
                e.stopPropagation(); umCloseActionMenu(); onDeletePrepare(row);
            })).appendTo($menu);
        }
    } else if (gCanRestore) {
        $("<li>").append($("<button>").attr("type", "button").addClass("dp-menu-restore").html('<i class="fa fa-undo"></i> Restore').on("click", function (e) {
            e.stopPropagation(); umCloseActionMenu(); onRestorePrepare(row);
        })).appendTo($menu);
    }

    $menu.appendTo("body").show();

    var btnRect = $btn[0].getBoundingClientRect();
    var menuWidth = $menu.outerWidth();
    var menuHeight = $menu.outerHeight();
    var left = Math.min(btnRect.right - menuWidth, window.innerWidth - menuWidth - 8);
    var top = btnRect.bottom + 4;
    if (top + menuHeight > window.innerHeight) {
        top = btnRect.top - menuHeight - 4;
    }
    $menu.css({ left: Math.max(8, left) + "px", top: top + "px" });
}

$(document).on("click", function () {
    $(".dp-act-kebab").data("menu-open", false);
    umCloseActionMenu();
});

$(window).on("resize", function () {
    umCloseActionMenu();
});

$(document).on("scroll", ".dx-datagrid-rowsview, .dx-scrollable-container", function () {
    umCloseActionMenu();
});

// ---------- Add/Edit User popup: photo preview, password toggle, dropzone triggers ----------
// FILE_PATH (profile photo) and SIGNATURE_PATH are separate columns/uploads, same
// separation as the redesigned Profile page (UploadSignature/DeleteSignature +
// sp_User_UpdateSignature) - the signature file is staged client-side and only
// actually uploaded once the user record itself has been saved (needed for ADD mode,
// where the row doesn't exist yet to attach a signature to).
var gSignatureFile = null;
var gSignaturePath = null;

$(document).on('click', '#modalAddEdit .uf-toggle-pw', function () {
    var $input = $($(this).data('target'));
    var isPassword = $input.attr('type') === 'password';
    $input.attr('type', isPassword ? 'text' : 'password');
    $(this).toggleClass('fa-eye fa-eye-slash');
});

$(document).on('click', '#ufAvatarCam, #ufUploadPhotoBtn', function () {
    $('#filePath').trigger('click');
});

$(document).on('change', '#filePath', function (e) {
    var files = e.target.files;
    if (files && files.length > 0) {
        var reader = new FileReader();
        reader.onload = function (ev) {
            $('#ufAvatarImg').attr('src', ev.target.result).show();
            $('#ufAvatarPlaceholder').hide();
        };
        reader.readAsDataURL(files[0]);
    }
});

$(document).on('click', '#ufChooseFileBtn, #ufBrowseSignature', function () {
    $('#ufSignatureFile').trigger('click');
});

$(document).on('change', '#ufSignatureFile', function (e) {
    var file = e.target.files && e.target.files.length ? e.target.files[0] : null;
    if (!file) return;

    var ext = file.name.split('.').pop().toLowerCase();
    if (['jpg', 'jpeg', 'png'].indexOf(ext) === -1) {
        showErrorMesgGrowl('Only JPG and PNG files are allowed.');
        $(this).val('');
        return;
    }
    if (file.size > 2 * 1024 * 1024) {
        showErrorMesgGrowl('Signature file must be 2 MB or smaller.');
        $(this).val('');
        return;
    }

    gSignatureFile = file;
    $('#ufSignatureFileName').text(file.name + ' (will be saved with the user)');
    $('#btn_delete_signature').show();

    var reader = new FileReader();
    reader.onload = function (ev) {
        $('#ufSignaturePreview').attr('src', ev.target.result).show();
        $('#ufSignatureIcon').hide();
    };
    reader.readAsDataURL(file);
});

$(document).on('click', '#btn_delete_signature', function () {
    if (gSignaturePath) {
        // an already-saved signature exists server-side - remove it for real
        showDangerConfirm('Are you sure you want to remove this signature?', function () {
            popUpProgressShow();
            $.ajax({
                type: 'POST',
                url: userConfig.urls.deleteSignature,
                data: { USERNAME: $('#addEditUsername').val(), SIGNATURE_PATH: gSignaturePath },
                success: function (result) {
                    popUpProgressHide();
                    if (result.status == true) {
                        gSignaturePath = null;
                        resetSignatureWidget();
                        showSuccessMesgGrowl(result.message);
                    } else {
                        showErrorMesgGrowl(result.message);
                    }
                },
                error: function (result) {
                    popUpProgressHide();
                    showErrorMesgGrowl(result);
                }
            });
        }, "Remove");
    } else {
        // only a staged, not-yet-saved file - just clear it client-side
        gSignatureFile = null;
        resetSignatureWidget();
    }
});

function resetSignatureWidget() {
    gSignatureFile = null;
    $('#ufSignatureFile').val('');
    $('#ufSignatureFileName').text('');
    $('#ufSignaturePreview').attr('src', '').hide();
    $('#ufSignatureIcon').show();
    $('#btn_delete_signature').hide();
}

function updateSignaturePreview(signaturePath) {
    gSignaturePath = signaturePath || null;
    if (signaturePath) {
        $('#ufSignaturePreview').attr('src', signaturePath).show();
        $('#ufSignatureIcon').hide();
        $('#ufSignatureFileName').text('');
        $('#btn_delete_signature').show();
    } else {
        resetSignatureWidget();
    }
}

// called after the user record itself has been successfully saved (ADD or EDIT) -
// uploads the staged signature file, if any, then invokes done() regardless of outcome
// so the main save flow (refresh grid, close modal) isn't blocked by this side-effect.
function uploadStagedSignatureIfAny(username, done) {
    if (!gSignatureFile) {
        done();
        return;
    }

    var data = new FormData();
    data.append('USERNAME', username);
    data.append('file0', gSignatureFile);

    $.ajax({
        type: 'POST',
        url: userConfig.urls.uploadSignature,
        contentType: false,
        processData: false,
        data: data,
        success: function (result) {
            if (result.status != true) {
                showErrorMesgGrowl(result.message);
            }
            done();
        },
        error: function (result) {
            showErrorMesgGrowl(result);
            done();
        }
    });
}

var gScreenMode = null;
var gId = null;
var url = $("#txtUrl").val();
var gAttachmentPath = null;
var gHasLocalPassword = true;

$(document).ready(function () {
    setDataSelect2("addEditRoleId", userConfig.urls.roleGetRoleIdName, "- Choose -");

    loadPositionScopes();

    $("#btn_add").on("click", function () {
        onAddPrepare();
    });

    $("#btn_save").on("click", function () {
        confirmAddEditData();
    });

    $("#btn_cancel_profile").on("click", function () {
        window.history.back();
    });

    if (url === "/User/Profile") {
        getProfileData();
    }

    $("#btn_delete_attachment").on("click", function () {
        confirmDeleteAttachment()
    });

    $("#addEditAdUser").on("change", function () {
        toggleAdUserFields();
    });

    $("#btn_export").on("click", function () {
        window.location.href = userConfig.urls.downloadExcel;
    });

    bindGridToolbar("stats");

});

// ---------- New / Edit User (redesign 2026-11-26) ----------
// Login type as two buttons, the password part by situation (new user / own account /
// another user's reset), validation in the form, Username and Reg No checked while typing,
// and the Organization part saved together with a new user.
var gEditSelf = false;
var gUnique = { username: null, regno: null };

function ufPwMode() {
    if ($('#addEditAdUser').is(':checked')) return 'ad';
    if (gScreenMode === 'ADD') return 'add';
    return gEditSelf ? 'self' : 'reset';
}

function toggleAdUserFields() {
    var isAd = $('#addEditAdUser').is(':checked');
    $('#modalAddEdit .uf-seg button').removeClass('active').attr('aria-checked', 'false')
        .filter('[data-login="' + (isAd ? 'ad' : 'local') + '"]').addClass('active').attr('aria-checked', 'true');

    var mode = ufPwMode();
    var resetOn = $('#ufResetToggle').is(':checked');
    var showPw = mode === 'add' || mode === 'self' || (mode === 'reset' && resetOn);

    $('#ufAdNote').toggle(mode === 'ad');
    $('#ufResetWrap').toggle(mode === 'reset');
    $('#ufSelfHint').toggle(mode === 'self');
    $('#rowOldPassword').toggle(mode === 'self' && gHasLocalPassword);
    $('#ufPwRow, #ufPwRule').toggle(showPw);
    $('#ufPwTools').toggle(mode === 'add' || (mode === 'reset' && resetOn));
    $('#labelNewPassword').html((mode === 'add' ? 'Password' : 'New Password') + ' <span class="text-red">*</span>');
    ['oldpw', 'pw', 'pw2'].forEach(ufClearError);
}

$(document).on('click', '#modalAddEdit .uf-seg button', function () {
    $('#addEditAdUser').prop('checked', $(this).data('login') === 'ad').trigger('change');
});

$(document).on('change', '#ufResetToggle', function () {
    if (!this.checked) ufResetPasswordInputs();
    toggleAdUserFields();
    if (this.checked) $('#addEditPassword').focus();
});

// ----- inline errors -----
function ufField(name) { return $('#modalAddEdit .uf-field[data-field="' + name + '"]'); }
function ufSetError(name, message) {
    ufField(name).removeClass('is-valid').addClass('is-invalid').find('.uf-error').first().text(message);
}
function ufClearError(name) { ufField(name).removeClass('is-invalid is-valid'); }

$(document).on('input change', '#modalAddEdit .uf-field input, #modalAddEdit .uf-field select', function () {
    $(this).closest('.uf-field').removeClass('is-invalid');
});

// ----- Name on Documents preview, role description -----
function ufDocNamePreview() {
    var name = $.trim($('#addEditDocumentName').val()) || $.trim($('#addEditFullname').val());
    $('#ufDocNamePreview b').text(name);
    $('#ufDocNamePreview').toggleClass('is-empty', !name);
}
$(document).on('input', '#addEditDocumentName, #addEditFullname', ufDocNamePreview);

$(document).on('change', '#addEditRoleId', function () {
    var id = $(this).val();
    var map = userConfig.roleDescriptions || {};
    $('#ufRoleDesc').text(id ? (map[id] || '') : '');
});

// ----- Username / Reg No already in use -----
function ufCheckUnique(field, name, $input) {
    var value = $.trim($input.val());
    if (!value) return;
    $.getJSON(userConfig.urls.checkUnique, { field: field, value: value, username: gScreenMode === 'EDIT' ? gId : '' }, function (r) {
        if ($.trim($input.val()) !== value) return;
        gUnique[name] = (r && r.status && r.message) ? r.message : null;
        if (gUnique[name]) ufSetError(name, gUnique[name]);
        else ufField(name).removeClass('is-invalid').addClass('is-valid');
    });
}
$(document).on('blur', '#addEditUsername', function () {
    if (gScreenMode === 'ADD') ufCheckUnique('USERNAME', 'username', $(this));
});
$(document).on('blur', '#addEditRegNo', function () { ufCheckUnique('REG_NO', 'regno', $(this)); });
$(document).on('input', '#addEditUsername', function () { gUnique.username = null; ufField('username').removeClass('is-valid'); });
$(document).on('input', '#addEditRegNo', function () { gUnique.regno = null; ufField('regno').removeClass('is-valid'); });

// ----- password: rule, strength, temporary password -----
function ufPwProblem(pw) {
    if (!pw) return 'Enter a password.';
    if (pw.length < 8 || !/[A-Za-z]/.test(pw) || !/[0-9]/.test(pw)) return 'At least 8 characters, with letters and numbers.';
    return null;
}

$(document).on('input', '#addEditPassword', function () {
    var pw = $(this).val();
    var score = 0;
    if (pw.length >= 8) score++;
    if (/[A-Za-z]/.test(pw) && /[0-9]/.test(pw)) score++;
    if (/[a-z]/.test(pw) && /[A-Z]/.test(pw)) score++;
    if (pw.length >= 12 || /[^A-Za-z0-9]/.test(pw)) score++;
    var $m = $('#ufPwMeter').removeClass('is-ok is-good');
    $m.find('span').css('width', (pw ? Math.max(score, 1) * 25 : 0) + '%');
    if (!ufPwProblem(pw)) $m.addClass(score >= 3 ? 'is-good' : 'is-ok');
});

function ufRandomChar(chars) {
    var a = new Uint32Array(1);
    window.crypto.getRandomValues(a);
    return chars.charAt(a[0] % chars.length);
}

function ufGeneratePassword() {
    var upper = 'ABCDEFGHJKLMNPQRSTUVWXYZ', lower = 'abcdefghijkmnpqrstuvwxyz', digits = '23456789';
    var all = upper + lower + digits;
    var out = [ufRandomChar(upper), ufRandomChar(lower), ufRandomChar(digits), ufRandomChar(digits)];
    while (out.length < 10) out.push(ufRandomChar(all));
    for (var i = out.length - 1; i > 0; i--) {
        var a = new Uint32Array(1);
        window.crypto.getRandomValues(a);
        var j = a[0] % (i + 1);
        var t = out[i]; out[i] = out[j]; out[j] = t;
    }
    return out.join('');
}

function ufShowPasswords(show) {
    $('#addEditPassword, #addEditConfirmPassword').attr('type', show ? 'text' : 'password');
    $('#modalAddEdit .uf-toggle-pw').toggleClass('fa-eye-slash', show).toggleClass('fa-eye', !show);
}

function ufResetPasswordInputs() {
    $('#addEditOldPassword, #addEditPassword, #addEditConfirmPassword').val('');
    ufShowPasswords(false);
    $('#ufPwMeter').removeClass('is-ok is-good').find('span').css('width', 0);
    $('#ufCopyPw').hide();
}

$(document).on('click', '#ufGeneratePw', function () {
    var pw = ufGeneratePassword();
    $('#addEditPassword, #addEditConfirmPassword').val(pw);
    ufShowPasswords(true);
    $('#addEditPassword').trigger('input');
    ufClearError('pw'); ufClearError('pw2');
    $('#ufCopyPw').show();
});

$(document).on('click', '#ufCopyPw', function () {
    var text = 'DMS login\nUsername: ' + $.trim($('#addEditUsername').val()) + '\nPassword: ' + $('#addEditPassword').val()
        + ($('#ufMustChange').is(':checked') ? '\nYou will be asked to set your own password at first login.' : '');
    var done = function () { showSuccessMesgGrowl('Login details copied. Send them to the user privately.'); };
    if (navigator.clipboard && window.isSecureContext) {
        navigator.clipboard.writeText(text).then(done, function () { ufCopyFallback(text); done(); });
    } else {
        ufCopyFallback(text);
        done();
    }
});

function ufCopyFallback(text) {
    var $t = $('<textarea>').val(text).css({ position: 'fixed', top: '-1000px' }).appendTo('#modalAddEdit');
    $t[0].select();
    try { document.execCommand('copy'); } catch (e) { /* ignore */ }
    $t.remove();
}

// ----- Organization (New User only) -----
function ufSelect2(id, url, param, options) {
    options = options || {};
    $('#' + id).select2({
        width: '100%',
        multiple: !!options.multiple,
        allowClear: !options.multiple,
        placeholder: options.placeholder || '- Choose -',
        dropdownParent: $('#modalAddEdit'),
        ajax: {
            url: url,
            dataType: 'json',
            delay: 200,
            data: function (params) {
                return { q: params.term || '', pageLimit: 20, page: params.page || 1, param: typeof param === 'function' ? param() : param };
            },
            processResults: function (data) {
                var items = (data && data.items) || [];
                var shown = options.filter ? items.filter(options.filter) : items;
                return { results: shown.map(function (x) { return { id: x.id, text: x.text }; }), pagination: { more: items.length >= 20 } };
            }
        }
    });
}

var gOrgReady = false;
function ufInitOrg() {
    if (gOrgReady) return;
    gOrgReady = true;
    ufSelect2('ufPosition', userConfig.urls.getPositionNameAndPositionID, '', {
        // appointed roles (Appointment master) are not given here
        filter: function (x) { return (x.scope || '').toUpperCase() !== 'APPOINTMENT'; }
    });
    ufSelect2('ufDivision', userConfig.urls.systemValues, 'DIVISION');
    ufSelect2('ufDivisionMulti', userConfig.urls.systemValues, 'DIVISION', { multiple: true, placeholder: 'Choose one or more divisions' });
    ufSelect2('ufDepartment', userConfig.urls.departmentMasterGetDepartmentIdAndNameByDivision, function () { return $('#ufDivision').val() || ''; });
    ufSelect2('ufSection', userConfig.urls.sectionMasterGetSectionNameAndSectionIDByDepartment, function () { return $('#ufDepartment').val() || ''; });
    ufSelect2('ufHandled', userConfig.urls.departmentMasterGetDepartmentIdAndNameByDivision, '', { multiple: true, placeholder: '- None -' });

    $('#ufPosition').on('change', function () { ufClearSelect('#ufDivisionMulti'); ufOrgApply(); });
    $('#ufDivision').on('change', function () { ufClearSelect('#ufDepartment'); ufOrgApply(); });
    $('#ufDepartment').on('change', function () { ufClearSelect('#ufSection'); ufOrgApply(); });
}

function ufClearSelect(selector) {
    var v = $(selector).val();
    if (v && (!$.isArray(v) || v.length)) $(selector).val(null).trigger('change');
}

function ufOrgNeeds() {
    var pos = $('#ufPosition').val();
    var scope = positionScope(pos);
    var multi = pos == '5';
    return {
        position: pos,
        multi: multi,
        division: !!pos && !multi && (scope === 'DIVISION' || scope === 'DEPARTMENT' || scope === 'SECTION'),
        department: !!pos && !multi && (scope === 'DEPARTMENT' || scope === 'SECTION'),
        section: !!pos && !multi && scope === 'SECTION'
    };
}

function ufOrgApply() {
    var n = ufOrgNeeds();
    $('#ufDivisionWrap').toggle(!n.multi);
    $('#ufDivisionMultiWrap').toggle(n.multi);
    if (!n.division) ufClearSelect('#ufDivision');
    if (!n.department) ufClearSelect('#ufDepartment');
    if (!n.section) ufClearSelect('#ufSection');
    $('#ufDivision').prop('disabled', !n.division);
    $('#ufDepartment').prop('disabled', !n.department || !$('#ufDivision').val());
    $('#ufSection').prop('disabled', !n.section || !$('#ufDepartment').val());
    ufField('division').find('.uf-req').toggle(n.division);
    ufField('department').find('.uf-req').toggle(n.department);
    ufField('section').find('.uf-req').toggle(n.section);
}

function ufOrgReset() {
    ufInitOrg();
    ['#ufPosition', '#ufDivision', '#ufDivisionMulti', '#ufDepartment', '#ufSection', '#ufHandled'].forEach(function (s) {
        $(s).empty().val(null).trigger('change.select2');
    });
    ufOrgApply();
}

// Organization in New and Edit User alike (2026-11-27; the separate Position dialog is gone)
function ufOrgVisible() { return !!gCanPosition; }

// ----- tabs (2026-11-27): Account (with the password) / Access & Organization / Signature -----
// New User walks through them with Next / Back (each step is checked first); Edit User can
// open any tab and save at once. A tab shows a check when complete and a red mark on errors.
var UF_TAB_OF = {
    username: 0, regno: 0, fullname: 0, docname: 0, email: 0, phone: 0,
    role: 1, position: 1, division: 1, divisions: 1, department: 1, section: 1,
    oldpw: 0, pw: 0, pw2: 0
};
var UF_LAST_TAB = 2;

// the Signature tab only while Signature Settings uses uploaded images
function ufSetSignatureTab() {
    var upload = userConfig.signatureMethod === 'UPLOAD';
    $('#ufTabSignature').toggle(upload);
    UF_LAST_TAB = upload ? 2 : 1;
}
var gUfTab = 0;

function ufGoTab(n) {
    gUfTab = n;
    $('#ufTabs .uf-tab').removeClass('active').attr('aria-selected', 'false')
        .filter('[data-tab="' + n + '"]').addClass('active').attr('aria-selected', 'true');
    $('#modalAddEdit .uf-pane').removeClass('active').filter('[data-pane="' + n + '"]').addClass('active');
    $('#modalAddEdit .modal-body').scrollTop(0);
    ufUpdateFooter();
}

function ufUpdateFooter() {
    var isAdd = gScreenMode === 'ADD';
    $('#ufBack').toggle(isAdd && gUfTab > 0);
    $('#ufNext').toggle(isAdd && gUfTab < UF_LAST_TAB);
    $('#btn_save').toggle(!isAdd || gUfTab === UF_LAST_TAB);
}

function ufMarkTab(n, state) {
    var $t = $('#ufTabs .uf-tab[data-tab="' + n + '"]').removeClass('is-done is-error');
    var $m = $t.find('.uf-tab-mark').empty();
    if (state === 'done') { $t.addClass('is-done'); $m.html('<i class="fa fa-check-circle"></i>'); }
    if (state === 'error') { $t.addClass('is-error'); $m.html('<i class="fa fa-exclamation-circle"></i>'); }
}

function ufResetTabs() {
    for (var i = 0; i <= UF_LAST_TAB; i++) ufMarkTab(i, null);
    ufGoTab(0);
}

$(document).on('click', '#ufTabs .uf-tab', function () { ufGoTab(+$(this).data('tab')); });

$(document).on('click', '#ufNext', function () {
    if (!ufValidate(gUfTab)) return;
    ufGoTab(gUfTab + 1);
    var $first = $('#modalAddEdit .uf-pane.active').find('input:visible:not([type=checkbox]), select').first();
    if ($first.is('select.select2-hidden-accessible')) $first.select2('open'); else $first.focus();
});

$(document).on('click', '#ufBack', function () { ufGoTab(Math.max(0, gUfTab - 1)); });

// Edit User: the current position, Departments Handled included
function ufOrgSet(selector, id, text) {
    if (id === null || id === undefined || id === '') return;
    $(selector).append(new Option(text || id, id, true, true)).trigger('change.select2');
}

function ufOrgLoad(username) {
    ufOrgReset();
    $.ajax({
        type: 'POST',
        url: userConfig.urls.positionGetByKey,
        async: false,
        data: { USERNAME: username },
        success: function (result) {
            if (!result || result.status != true) return;
            (result.handled || []).forEach(function (d) {
                ufOrgSet('#ufHandled', d.DEPARTMENT_ID, d.DEPARTMENT_CODE + ' - ' + d.DEPARTMENT_NAME);
            });
            var data = result.data;
            if (!data) { ufOrgApply(); return; }
            if (result.mode == 'multiple') {
                var rows = $.isArray(data) ? data : [data];
                if (rows.length) ufOrgSet('#ufPosition', rows[0].POSITION_ID, rows[0].POSITION_NAME);
                rows.forEach(function (r) { ufOrgSet('#ufDivisionMulti', r.DIVISION, r.DIVISION + ' - ' + r.DIVISION_NAME); });
            } else {
                ufOrgSet('#ufPosition', data.POSITION_ID, data.POSITION_NAME);
                ufOrgSet('#ufDivision', data.DIVISION, data.DIVISION + ' - ' + data.DIVISION_NAME);
                ufOrgSet('#ufDepartment', data.DEPARTMENT_ID, data.DEPARTMENT_NAME);
                ufOrgSet('#ufSection', data.SECTION_ID, data.SECTION_NAME);
            }
            ufOrgApply();
        }
    });
}

// ----- validation (onlyTab: just that tab, for Next) -----
function ufValidate(onlyTab) {
    var all = onlyTab === undefined || onlyTab === null;
    var errors = {};
    function bad(name, message) {
        var tab = UF_TAB_OF[name];
        if (!all && tab !== onlyTab) return;
        ufSetError(name, message);
        if (!errors[tab]) errors[tab] = name;
    }
    $('#modalAddEdit .uf-field').each(function () {
        var tab = UF_TAB_OF[$(this).data('field')];
        if (all || tab === onlyTab) $(this).removeClass('is-invalid');
    });

    var username = $.trim($('#addEditUsername').val());
    if (gScreenMode === 'ADD') {
        if (!username) bad('username', 'Enter a username.');
        else if (gUnique.username) bad('username', gUnique.username);
    }
    if (!$.trim($('#addEditRegNo').val())) bad('regno', 'Enter the employee registration number.');
    else if (gUnique.regno) bad('regno', gUnique.regno);
    if (!$.trim($('#addEditFullname').val())) bad('fullname', 'Enter the full name.');

    var email = $.trim($('#addEditEmail').val());
    if (!email) bad('email', 'Enter an email address.');
    else if (!/^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(email)) bad('email', 'Enter a valid email address, e.g. name@company.co.id.');

    var phone = $.trim($('#addEditPhone').val());
    if (phone && !/^[0-9+\-\s().]{6,20}$/.test(phone)) bad('phone', 'Use numbers, spaces, + or - only.');

    if (!$('#addEditRoleId').val()) bad('role', 'Choose a role.');

    if (ufOrgVisible()) {
        var n = ufOrgNeeds();
        if (!n.position) { if (gScreenMode === 'ADD') bad('position', 'Choose a position.'); }
        else if (n.multi && !($('#ufDivisionMulti').val() || []).length) bad('divisions', 'Choose at least one division.');
        else {
            if (n.division && !$('#ufDivision').val()) bad('division', 'Choose a division.');
            if (n.department && !$('#ufDepartment').val()) bad('department', 'Choose a department.');
            if (n.section && !$('#ufSection').val()) bad('section', 'Choose a section.');
        }
    }

    var mode = ufPwMode();
    var pw = $('#addEditPassword').val(), pw2 = $('#addEditConfirmPassword').val(), oldPw = $('#addEditOldPassword').val();
    var checkPw = mode === 'add' || (mode === 'reset' && $('#ufResetToggle').is(':checked'))
        || (mode === 'self' && (pw || pw2 || oldPw));
    if (checkPw) {
        if (mode === 'self' && gHasLocalPassword && !oldPw) bad('oldpw', 'Enter the current password.');
        var problem = ufPwProblem(pw);
        if (problem) bad('pw', problem);
        else if (pw !== pw2) bad('pw2', 'The passwords do not match.');
    }

    // tab marks: only for tabs that were checked
    for (var t = 0; t <= UF_LAST_TAB; t++) {
        if (all || t === onlyTab) ufMarkTab(t, errors[t] ? 'error' : 'done');
    }

    var firstTab = null;
    for (var k = 0; k <= UF_LAST_TAB; k++) { if (errors[k]) { firstTab = k; break; } }
    if (firstTab !== null) {
        if (gUfTab !== firstTab) ufGoTab(firstTab);
        ufField(errors[firstTab]).find('input:visible, select').first().focus();
        return false;
    }
    return true;
}

// a server message back onto its field
function ufShowServerError(message) {
    var m = message || '';
    var name = /Reg No/i.test(m) ? 'regno'
        : /Username/i.test(m) ? 'username'
        : /Email/i.test(m) ? 'email'
        : /Old Password/i.test(m) ? 'oldpw'
        : /Password/i.test(m) ? 'pw'
        : /^Position|Division|Department|Section/i.test(m) && ufOrgVisible() ? 'position'
        : null;
    if (name) {
        ufSetError(name, m.replace(/^ERROR\s*:\s*/i, ''));
        ufMarkTab(UF_TAB_OF[name], 'error');
        ufGoTab(UF_TAB_OF[name]);
    }
    showErrorMesgGrowl(m);
}

function onAddPrepare() {
    gScreenMode = 'ADD';
    gEditSelf = false;
    gId = null;
    gUnique = { username: null, regno: null };
    $('#modal-title').text('New User');
    $('#ufHeaderSub').text('Create an account, give it a role and a position.');
    $('#ufHeaderIcon').attr('class', 'fa fa-user-plus');
    $('#ufSaveText').text('Create User');

    $('#addEditUsername').prop('disabled', false);
    $('#addEditUsername, #addEditRegNo, #addEditFullname, #addEditDocumentName, #addEditEmail, #addEditPhone').val('');
    $('#addEditRoleId').val('').trigger('change');
    $('#addEditAdUser').prop('checked', false);
    $('#modalAddEdit .uf-seg button').prop('disabled', false);
    $('#ufResetToggle').prop('checked', false);
    $('#ufMustChange').prop('checked', true);
    ufResetPasswordInputs();
    $('#fileNameContainer :input[type="text"]').val('');
    $('#filePath').val('');

    $('#btn_download_attachment').hide();
    $('#btn_delete_attachment').hide();
    $('#ufAvatarImg').attr('src', '').hide();
    $('#ufAvatarPlaceholder').show();
    resetSignatureWidget();

    gAttachmentPath = null;
    gHasLocalPassword = true;

    $('#ufOrgSection').toggle(ufOrgVisible());
    if (ufOrgVisible()) ufOrgReset();
    ufSetSignatureTab();

    $('#modalAddEdit .uf-field').removeClass('is-invalid is-valid');
    ufDocNamePreview();
    toggleAdUserFields();
    $('#ufTab1Label').text(ufOrgVisible() ? 'Access & Organization' : 'Access');
    ufResetTabs();

    $('#modalAddEdit').one('shown.bs.modal', function () {
        $('#modalAddEdit .modal-body').scrollTop(0);
        $('#addEditUsername').focus();
    });
    $('#modalAddEdit').modal();
}

function onEditPrepare(row) {
    gId = row.USERNAME;

    $.ajax({
        type: "POST",
        url: userConfig.urls.getByKey,
        async: false,
        data: {
            USERNAME: gId
        },
        success: function (result) {
            if (result.status == true) {
                var data = result.data;

                gScreenMode = 'EDIT';
                gEditSelf = (data.USERNAME || '').toLowerCase() === (userConfig.loginUsername || '').toLowerCase();
                gUnique = { username: null, regno: null };
                $('#modal-title').text("Edit User");
                $('#ufHeaderSub').text(gEditSelf ? 'Your own account.' : 'Update account details, access or password.');
                $('#ufHeaderIcon').attr('class', 'fa fa-user');
                $('#ufSaveText').text('Save Changes');
                $("#addEditRoleId").empty().trigger('change');
                $('#ufResetToggle').prop('checked', false);
                $('#ufMustChange').prop('checked', true);
                ufResetPasswordInputs();
                $('#ufOrgSection').toggle(ufOrgVisible());
                if (ufOrgVisible()) ufOrgLoad(data.USERNAME);
                ufSetSignatureTab();
                $('#modalAddEdit .uf-field').removeClass('is-invalid is-valid');
                // the login type of your own account is changed by another administrator
                $('#modalAddEdit .uf-seg button').prop('disabled', gEditSelf);

                $('#addEditUsername').val(data.USERNAME);
                $('#addEditRegNo').val(data.REG_NO);
                $('#addEditFullname').val(data.FULL_NAME);
                $("#addEditDocumentName").val(data.DOCUMENT_NAME || "");
                $('#addEditOldPassword').val("");
                $('#addEditPassword').val("");
                $('#addEditConfirmPassword').val("");
                $('#addEditEmail').val(data.EMAIL);
                $('#addEditPhone').val(data.PHONE);
                $('#addEditRoleId').select2("trigger", "select", { data: { id: data.ROLE_ID, text: data.ROLE_NAME } });
                $('#addEditAdUser').prop('checked', data.AD_USER == "1");
                gHasLocalPassword = (data.HAS_LOCAL_PASSWORD === true);
                toggleAdUserFields();
                $('#inputContainer :input[type="text"]').val(data.FILE_PATH);

                gAttachmentPath = data.FILE_PATH;
                if (data.FILE_PATH == null) {
                    $('#btn_delete_attachment').hide();
                    $('#ufAvatarImg').attr('src', '').hide();
                    $('#ufAvatarPlaceholder').show();
                } else {
                    $('#ufAvatarImg').attr('src', data.FILE_PATH).show();
                    $('#ufAvatarPlaceholder').hide();

                    if (userConfig.deleteAttachmentFlag == "False") {
                        $('#btn_delete_attachment').hide();
                    } else {
                        $('#btn_delete_attachment').show();
                    }
                }

                // SIGNATURE_PATH lives in a separate column from FILE_PATH (profile photo)
                // and isn't returned by GetByKey (kept untouched for the admin grid) -
                // fetch it via the same GetProfileDetail endpoint the Profile page uses.
                resetSignatureWidget();
                $.ajax({
                    type: "POST",
                    url: userConfig.urls.getProfileDetail,
                    async: false,
                    data: { USERNAME: gId },
                    success: function (profileResult) {
                        if (profileResult.status == true) {
                            updateSignaturePreview(profileResult.data.SIGNATURE_PATH);
                        }
                    }
                });

                //if (data.DIVISION != null) {
                //    $('#addEditDivision').select2("trigger", "select", { data: { id: data.DIVISION, text: data.DIVISION + " - " + data.DIVISION_NAME } });
                //}

                //if (data.DEPARTMENT_NAME != null) {
                //    $('#addEditDepartment').select2("trigger", "select", { data: { id: data.DEPARTMENT_ID, text: data.DEPARTMENT_NAME } });
                //}

                //$('#addEditDepartment').prop('disabled', false);
                $('#addEditUsername').prop('disabled', true);
                ufDocNamePreview();
                toggleAdUserFields();
                $('#ufTab1Label').text(ufOrgVisible() ? 'Access & Organization' : 'Access');
                ufResetTabs();

                $('#modalAddEdit').one('shown.bs.modal', function () {
                    $('#modalAddEdit .modal-body').scrollTop(0);
                    $('#addEditFullname').focus();
                });
                $("#modalAddEdit").modal();
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function(result){
            //popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

// Organisation fields a position needs follow its Approver Scope in Position Master
// (COMPANY / DIVISION / DEPARTMENT / SECTION), not a fixed list of position ids, so new
// positions such as Supervisor or Coordinator work too (2026-11-17).
var gPositionScopes = {};

function loadPositionScopes() {
    $.getJSON(userConfig.urls.getPositionNameAndPositionID, { pageLimit: 1000, page: 1 }, function (result) {
        $.each((result && result.items) || [], function (i, item) {
            gPositionScopes[item.id] = item.scope;
        });
    });
}

function positionScope(position) {
    if (position == null || position === "") return "";
    if (gPositionScopes[position]) return gPositionScopes[position];
    if (position == '6' || position == '7') return "COMPANY";
    if (position == '4' || position == '5') return "DIVISION";
    if (position == '3') return "DEPARTMENT";
    return "SECTION";
}

function confirmAddEditData() {
    if (!ufValidate()) return;
    addEditData();
}

$(document).on('change', '#filePath', function (e) {
    ex = e;

    validateExtension($('#filePath').val(), ["jpg", "png", "jpeg"]);
});

function addEditData() {
    popUpProgressShow();
    var data = new FormData();
    var mode = ufPwMode();
    var isAdUser = mode === 'ad';

    data.append("screenMode", gScreenMode);
    data.append("USERNAME", $.trim($('#addEditUsername').val()));
    data.append("REG_NO", $.trim($('#addEditRegNo').val()));
    data.append("FULL_NAME", $.trim($('#addEditFullname').val()));
    data.append("DOCUMENT_NAME", $.trim($("#addEditDocumentName").val() || ""));
    data.append("EMAIL", $.trim($('#addEditEmail').val()));
    data.append("PHONE", $.trim($('#addEditPhone').val()));
    data.append("ROLE_ID", $('#addEditRoleId').val());
    data.append("AD_USER", isAdUser ? "1" : "0");

    if (mode === 'add') {
        data.append("PASSWORD", $('#addEditPassword').val());
        data.append("CONFIRM_PASSWORD", $('#addEditConfirmPassword').val());
        data.append("MUST_CHANGE_PASSWORD", $('#ufMustChange').is(':checked') ? "1" : "0");
    } else if (mode === 'self' && $('#addEditPassword').val()) {
        data.append("OLD_PASSWORD", $('#addEditOldPassword').val());
        data.append("PASSWORD", $('#addEditPassword').val());
        data.append("CONFIRM_PASSWORD", $('#addEditConfirmPassword').val());
    } else if (mode === 'reset' && $('#ufResetToggle').is(':checked')) {
        data.append("RESET_PASSWORD", $('#addEditPassword').val());
        data.append("MUST_CHANGE_PASSWORD", $('#ufMustChange').is(':checked') ? "1" : "0");
    }

    if (ufOrgVisible() && ufOrgNeeds().position) {
        var n = ufOrgNeeds();
        data.append("POSITION_ID", n.position || "");
        data.append("DIVISION", n.division ? ($('#ufDivision').val() || "") : "");
        data.append("DEPARTMENT_ID", n.department ? ($('#ufDepartment').val() || "") : "");
        data.append("SECTION_ID", n.section ? ($('#ufSection').val() || "") : "");
        if (n.multi) ($('#ufDivisionMulti').val() || []).forEach(function (d) { data.append("arrDivision", d); });
        ($('#ufHandled').val() || []).forEach(function (d) { data.append("arrHandledDepartment", d); });
    }

    if (gAttachmentPath !== null) {
        data.append("FILE_PATH", gAttachmentPath);
    }

    var photo = $('#filePath')[0];
    if (photo && photo.files && photo.files.length > 0) {
        data.append("file0", photo.files[0]);
    }

    $.ajax({
        type: "POST",
        url: userConfig.urls.addEdit,
        contentType: false,
        processData: false,
        data: data,
        success: function (result) {
            if (result.status == true) {
                uploadStagedSignatureIfAny($.trim($('#addEditUsername').val()), function () {
                    showSuccessMesgGrowl(result.message);
                    onSearch();
                    $("#modalAddEdit").modal('hide');
                    popUpProgressHide();
                });
            } else {
                popUpProgressHide();
                ufShowServerError(result.message);
            }
        },
        error: function (result) {
            popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function getProfileData() {
  $.ajax({
        type: "POST",
        url: userConfig.urls.getByKey,
        async: false,
        data: {
            USERNAME: $("#txtUserNameLayout").text()
        },
        success: function (result) {
            if (result.status == true) {
                var data = result.data;

                gScreenMode = 'EDIT';
                $("#txtUserName").text(data.USERNAME);
                $("#txtFullName").text(data.FULL_NAME);
                $('#addEditUsername').val(data.USERNAME);
                $('#addEditRegNo').val(data.REG_NO);
                $('#addEditFullname').val(data.FULL_NAME);
                $("#addEditDocumentName").val(data.DOCUMENT_NAME || "");
                $('#addEditOldPassword').val("");
                $('#addEditPassword').val("");
                $('#addEditConfirmPassword').val("");
                $('#addEditEmail').val(data.EMAIL);
                $('#addEditPhone').val(data.PHONE);
                $('#addEditRoleIdProfile').val(data.ROLE_ID);
                $('#addEditRoleName').val(data.ROLE_NAME);

                if (data.FILE_PATH != null) {
                    $('#imgSignature').attr('src', data.FILE_PATH).show();
                    $('#noSignatureText').hide();
                } else {
                    $('#imgSignature').attr('src', '').hide();
                    $('#noSignatureText').show();
                }

                $('#addEditRoleId').prop('disabled', true);
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function(result){
            //popUpProgressHide();
            showErrorMesgGrowl(result);
        }
    });
}

function onDeletePrepare(row) {
    gId = row.USERNAME;

    showDangerConfirm("Delete user \"" + confirmText(gId) + "\"? You can restore this user later.", deleteData, "Delete");
}

function deleteData() {
    $.ajax({
        type: "POST",
        url: userConfig.urls.deleteData,
        dataType: 'json',
        traditional: true,
        data: {
            USERNAME: gId
        },
        success: function (result) {
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            showErrorMesgGrowl(result);
        }
    });
}

function onRestorePrepare(row) {
    gId = row.USERNAME;

    showConfirmMesg("Are you sure you want to restore user " + gId + "?", restoreData, "Confirmation");
}

function restoreData() {
    $.ajax({
        type: "POST",
        url: userConfig.urls.restore,
        dataType: 'json',
        traditional: true,
        data: {
            USERNAME: gId
        },
        success: function (result) {
            if (result.status == true) {
                showSuccessMesgGrowl(result.message);
                onSearch();
            } else {
                showErrorMesgGrowl(result.message);
            }
        },
        error: function (result) {
            showErrorMesgGrowl(result);
        }
    });
}

function onDonload(id) {
    gAttachmentPath = id;
    downloadAttachment();
}

function downloadAttachment() {
    if (gAttachmentPath !== "null" && gAttachmentPath !== null) {
        var link = userConfig.urls.downloadAttachment;
        link = link.replace("-1", gAttachmentPath);
        window.location.href = link;
    } else {
        showErrorMesgGrowl("This data does not have an attachment");
    }
}

function confirmDeleteAttachment() {
    showDangerConfirm("Delete this attachment? The file will be removed from the record. This cannot be undone.", deleteAttachment, "Delete");
}

function deleteAttachment() {
    popUpProgressShow();
    $.ajax({
        type: "POST",
        url: userConfig.urls.deleteAttachment,
        dataType: 'json',
        data: {
            USERNAME    : gId,
            FILE_PATH   : gAttachmentPath
        },
        success: function (result) {
            if (result.status != false) {
                $('#inputContainer :input[type="text"]').val("");
                $('#btn_download_attachment').hide();
                $('#btn_delete_attachment').hide();
                $('#ufAvatarImg').attr('src', '').hide();
                $('#ufAvatarPlaceholder').show();
                $('#ufSignatureFileName').text('');

                gAttachmentPath = null;
                $(":file").filestyle('clear');

                onSearch();
                showSuccessMesgGrowl(result.message);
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
