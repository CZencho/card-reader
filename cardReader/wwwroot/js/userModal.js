// Kullanıcı detay penceresi (profil, fotoğraf, geçiş geçmişi, CSV).
// Kayıt bölümü (registerSection) sayfada varsa kayıtsız kartlar için gösterilir.
import { api } from './api.js';
import { escapeHtml, formatDateTime, toAsciiFileName } from './format.js';
import { downloadLogsCsv } from './csv.js';

const $ = (id) => document.getElementById(id);
const UNKNOWN_USER = 'Tanımsız';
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
export function createUserModal({ onRegistered = () => {}, onPhotoChanged = () => {}, noLogsText = 'Kayıt bulunamadı.' } = {}) {
    const modal = $('userModal');
    const registerSection = $('registerSection');
    const profileSection = modal.querySelector('.user-profile-section');
    const photoInput = $('photoUploadInput');
    const photoImg = $('modalUserPhoto');

    let current = { uid: '', userName: '', logs: [] };
    let photoUrl = null;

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
                    <td>${escapeHtml(formatDateTime(l.accessTime))}</td>
                    <td class="${l.isGranted ? 'status-granted' : 'status-denied'}">${escapeHtml(l.reason)}</td>
                </tr>`).join('');
    }

    async function open(uid, userName) {
        current = { uid, userName, logs: [] };

        const isUnknown = registerSection && userName === UNKNOWN_USER;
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
