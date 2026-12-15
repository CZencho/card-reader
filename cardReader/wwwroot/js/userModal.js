// Kullanıcı detay penceresi (profil, fotoğraf, geçiş geçmişi, CSV).
// Kayıt bölümü (registerSection) sayfada varsa kayıtsız kartlar için gösterilir.
import { api } from './api.js';
import { escapeHtml, formatDateTime, toAsciiFileName, toLocalInputValue } from './format.js';
import { downloadLogsCsv } from './csv.js';

const $ = (id) => document.getElementById(id);
const UNKNOWN_USER = 'Tanımsız';
const DIRECTION_LABELS = { In: 'Giriş', Out: 'Çıkış' };

// Elle kayıt formu; tüm sayfalarda aynı olduğu için buradan eklenir
const MANUAL_FORM_HTML = `
    <div id="manualRecordPanel" class="admin-only" style="background:#f8f9fa; border:1px solid #ddd; border-radius:8px; padding:12px; margin-top:15px;">
        <strong id="manualRecordTitle" style="display:block; margin-bottom:8px; color:#333;">Elle kayıt ekle</strong>
        <div style="display:flex; flex-wrap:wrap; gap:8px; align-items:center;">
            <input type="datetime-local" id="manualTime" style="padding:6px; border:1px solid #ccc; border-radius:4px;">
            <select id="manualDirection" style="padding:6px; border:1px solid #ccc; border-radius:4px;">
                <option value="">Yön yok</option>
                <option value="In">Giriş</option>
                <option value="Out">Çıkış</option>
            </select>
            <input type="text" id="manualNote" placeholder="Not (ör. kartını unuttu)" style="flex:1; min-width:150px; width:auto; padding:6px; border:1px solid #ccc; border-radius:4px;">
            <button id="manualSaveBtn" style="background:#28a745; color:#fff; border:none; border-radius:4px; padding:7px 14px; font-weight:bold; cursor:pointer;">Ekle</button>
            <button id="manualCancelBtn" hidden style="background:#6c757d; color:#fff; border:none; border-radius:4px; padding:7px 14px; font-weight:bold; cursor:pointer;">Vazgeç</button>
        </div>
    </div>`;
const PHOTO_MAX_SIZE = 512;

const DEFAULT_AVATAR = "data:image/svg+xml;charset=UTF-8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='%23cccccc'%3E%3Cpath d='M12 12c2.21 0 4-1.79 4-4s-1.79-4-4-4-4 1.79-4 4 1.79 4 4 4zm0 2c-2.67 0-8 1.34-8 4v2h16v-2c0-2.66-5.33-4-8-4z'/%3E%3C/svg%3E";

// Eski sürümde fotoğraflar tarayıcıda (localStorage) tutuluyordu
const legacyPhotos = {
    get(uid) {
        try { return localStorage.getItem('photo_' + uid); } catch { return null; }
    },
    remove(uid) {
        try { localStorage.removeItem('photo_' + uid); } catch { /* yok say */ }
    },
};

// Resmi en fazla 512 piksel kenarlı JPEG'e küçültür (sunucuya küçük dosya gider)
function resizeImage(source) {
    return new Promise((resolve, reject) => {
        const img = new Image();
        img.onload = () => {
            const scale = Math.min(1, PHOTO_MAX_SIZE / Math.max(img.width, img.height));
            const canvas = document.createElement('canvas');
            canvas.width = Math.round(img.width * scale);
            canvas.height = Math.round(img.height * scale);
            canvas.getContext('2d').drawImage(img, 0, 0, canvas.width, canvas.height);
            canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('Resim işlenemedi'))), 'image/jpeg', 0.85);
        };
        img.onerror = () => reject(new Error('Resim okunamadı'));
        img.src = source;
    });
}

// onRegistered: kayıtsız kart kaydedildikten sonra çağrılır
// noLogsText: kayıt yoksa tabloda gösterilecek metin
// onLogsChanged: elle kayıt eklenince/düzeltilince/silinince çağrılır
export function createUserModal({ onRegistered = () => {}, onPhotoChanged = () => {}, onLogsChanged = () => {}, noLogsText = 'Kayıt bulunamadı.' } = {}) {
    const modal = $('userModal');
    const registerSection = $('registerSection');
    const profileSection = modal.querySelector('.user-profile-section');
    const photoInput = $('photoUploadInput');
    const photoImg = $('modalUserPhoto');

    let current = { uid: '', userName: '', logs: [] };
    let photoUrl = null;
    let editingLogId = null;

    // Elle kayıt formu kayıt tablosunun hemen üstüne eklenir
    $('modalLogsBody').closest('table').insertAdjacentHTML('beforebegin', MANUAL_FORM_HTML);
    const manualPanel = $('manualRecordPanel');

    function resetManualForm() {
        editingLogId = null;
        $('manualTime').value = toLocalInputValue(new Date());
        $('manualDirection').value = '';
        $('manualNote').value = '';
        $('manualRecordTitle').textContent = 'Elle kayıt ekle';
        $('manualSaveBtn').textContent = 'Ekle';
        $('manualCancelBtn').hidden = true;
    }

    async function reloadLogs() {
        const uid = current.uid;
        const result = await api.queryLogs({ cardUid: uid, all: true });
        if (current.uid !== uid) return;
        current.logs = result.items;
        renderLogs();
        onLogsChanged();
    }

    $('manualSaveBtn').addEventListener('click', async () => {
        const record = {
            cardUid: current.uid,
            time: $('manualTime').value,
            direction: $('manualDirection').value,
            note: $('manualNote').value.trim(),
        };
        if (!record.time) return alert('Lütfen tarih ve saat seçin.');
        try {
            if (editingLogId) await api.updateLog(editingLogId, record);
            else await api.addManualLog(record);
            resetManualForm();
            await reloadLogs();
        } catch (err) {
            if (err.status !== 401) alert(err.message);
        }
    });
    $('manualCancelBtn').addEventListener('click', resetManualForm);

    $('modalLogsBody').addEventListener('click', async (e) => {
        const btn = e.target.closest('button[data-log]');
        if (!btn) return;
        const log = current.logs.find((l) => String(l.logId) === btn.dataset.log);
        if (!log) return;

        if (btn.dataset.action === 'edit') {
            editingLogId = log.logId;
            $('manualTime').value = toLocalInputValue(log.accessTime);
            $('manualDirection').value = log.direction === 'In' || log.direction === 'Out' ? log.direction : '';
            $('manualNote').value = log.note || '';
            $('manualRecordTitle').textContent = `Kaydı düzelt (${formatDateTime(log.accessTime)})`;
            $('manualSaveBtn').textContent = 'Kaydet';
            $('manualCancelBtn').hidden = false;
            $('manualTime').focus();
        } else if (btn.dataset.action === 'delete') {
            if (!confirm(`${formatDateTime(log.accessTime)} kaydı silinsin mi?`)) return;
            try {
                await api.deleteLog(log.logId);
                await reloadLogs();
            } catch (err) {
                if (err.status !== 401) alert(err.message);
            }
        }
    });

    function showPhoto(blob) {
        if (photoUrl) URL.revokeObjectURL(photoUrl);
        photoUrl = blob ? URL.createObjectURL(blob) : null;
        photoImg.src = photoUrl || DEFAULT_AVATAR;
    }

    async function uploadPhoto(uid, dataUrl) {
        const blob = await resizeImage(dataUrl);
        await api.uploadPhoto(uid, blob);
        return blob;
    }

    async function loadPhoto(uid) {
        showPhoto(null);
        try {
            const blob = await api.getPhoto(uid);
            if (current.uid === uid) showPhoto(blob);
        } catch (err) {
            if (err.status !== 404) return;

            // Tarayıcıda kalmış eski fotoğraf varsa sunucuya taşınır
            const legacy = legacyPhotos.get(uid);
            if (!legacy) return;
            try {
                const blob = await uploadPhoto(uid, legacy);
                legacyPhotos.remove(uid);
                if (current.uid === uid) showPhoto(blob);
                onPhotoChanged();
            } catch { /* taşınamazsa sonra tekrar denenir */ }
        }
    }

    $('closeUserModalBtn').addEventListener('click', () => { modal.style.display = 'none'; });
    $('photoUploadBtn').addEventListener('click', () => photoInput.click());

    photoInput.addEventListener('change', (event) => {
        const file = event.target.files[0];
        photoInput.value = '';
        if (!file) return;

        const uid = current.uid;
        const reader = new FileReader();
        reader.onload = async (e) => {
            try {
                const blob = await uploadPhoto(uid, e.target.result);
                legacyPhotos.remove(uid);
                if (current.uid === uid) showPhoto(blob);
                onPhotoChanged();
            } catch (err) {
                if (err.status !== 401) alert('Fotoğraf yüklenemedi: ' + err.message);
            }
        };
        reader.readAsDataURL(file);
    });

    $('exportUserCsvBtn').addEventListener('click', () => {
        if (!current.uid) return;
        if (current.logs.length === 0) {
            alert('İndirilecek veri yok!');
            return;
        }
        const fileName = current.userName && current.userName !== UNKNOWN_USER
            ? `${toAsciiFileName(current.userName)}_${current.uid}_Kayitlari.csv`
            : `${current.uid}-Gecis-Kayitlari.csv`;
        downloadLogsCsv(current.logs, fileName);
    });

    if (registerSection) {
        $('registerUserBtn').addEventListener('click', async () => {
            const fn = $('newRegFn').value.trim();
            const ln = $('newRegLn').value.trim();
            if (!fn || !ln) {
                alert('Lütfen ad ve soyad alanlarını doldurunuz.');
                return;
            }
            try {
                await api.createUser({ FirstName: fn, LastName: ln, CardUid: current.uid });
                alert('Kullanıcı başarıyla kaydedildi!');
                $('newRegFn').value = '';
                $('newRegLn').value = '';
                modal.style.display = 'none';
                onRegistered();
            } catch (err) {
                if (err.status !== 401) alert('Kayıt işlemi sırasında hata oluştu: ' + err.message);
            }
        });
    }

    function renderLogs() {
        $('modalTotalPasses').textContent = 'Toplam Sistem Hareketi: ' + current.logs.length;
        $('modalLogsBody').innerHTML = current.logs.length === 0
            ? `<tr><td colspan="2" style="text-align:center; padding: 10px;">${escapeHtml(noLogsText)}</td></tr>`
            : current.logs.map((l) => `<tr>
                    <td>${escapeHtml(formatDateTime(l.accessTime))}${DIRECTION_LABELS[l.direction] ? ` <span style="color:#888;">(${DIRECTION_LABELS[l.direction]})</span>` : ''}
                        ${l.isManual ? '<span class="badge-manual" title="Elle eklendi veya düzeltildi">elle</span>' : ''}
                        ${l.note ? `<div style="color:#777; font-size:12px;">${escapeHtml(l.note)}</div>` : ''}</td>
                    <td class="${l.isGranted ? 'status-granted' : 'status-denied'}">${escapeHtml(l.reason)}</td>
                    <td class="admin-only" style="white-space:nowrap; text-align:right;">
                        <button data-log="${l.logId}" data-action="edit" title="Düzelt" style="background:#17a2b8; color:#fff; border:none; border-radius:4px; padding:3px 8px; cursor:pointer;">Düzelt</button>
                        <button data-log="${l.logId}" data-action="delete" title="Sil" style="background:#dc3545; color:#fff; border:none; border-radius:4px; padding:3px 8px; cursor:pointer;">Sil</button>
                    </td>
                </tr>`).join('');
    }

    async function open(uid, userName) {
        current = { uid, userName, logs: [] };

        const isUnknown = registerSection && userName === UNKNOWN_USER;
        resetManualForm();
        // Kayıtsız karta elle kayıt eklenemez
        manualPanel.style.display = userName === UNKNOWN_USER ? 'none' : '';
        if (isUnknown) {
            registerSection.style.display = 'flex';
            profileSection.style.display = 'none';
            $('modalTitle').textContent = `Kayıtsız Kart Detayları (${uid})`;
        } else {
            if (registerSection) registerSection.style.display = 'none';
            profileSection.style.display = 'flex';
            $('modalTitle').textContent = 'Kullanıcı Detayları';
            $('modalUserName').textContent = userName;
            $('modalUserUid').textContent = 'KART UID: ' + uid;
            loadPhoto(uid);
        }

        $('modalTotalPasses').textContent = 'Yükleniyor...';
        $('modalLogsBody').innerHTML = '';
        modal.style.display = 'flex';

        try {
            const result = await api.queryLogs({ cardUid: uid, all: true });
            if (current.uid !== uid) return;
            current.logs = result.items;
            renderLogs();
        } catch (err) {
            if (err.status !== 401) $('modalTotalPasses').textContent = 'Kayıtlar yüklenemedi: ' + err.message;
        }
    }

    return { open };
}
