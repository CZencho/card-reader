// Kullanıcı detay penceresi (profil, fotoğraf, geçiş geçmişi, CSV).
// Kayıt bölümü (registerSection) sayfada varsa kayıtsız kartlar için gösterilir.
import { api } from './api.js';
import { escapeHtml, formatDateTime, toAsciiFileName } from './format.js';
import { downloadLogsCsv } from './csv.js';

const $ = (id) => document.getElementById(id);
const UNKNOWN_USER = 'Tanımsız';

const DEFAULT_AVATAR = "data:image/svg+xml;charset=UTF-8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='%23cccccc'%3E%3Cpath d='M12 12c2.21 0 4-1.79 4-4s-1.79-4-4-4-4 1.79-4 4 1.79 4 4 4zm0 2c-2.67 0-8 1.34-8 4v2h16v-2c0-2.66-5.33-4-8-4z'/%3E%3C/svg%3E";

// Fotoğraflar şimdilik yalnızca bu tarayıcıda saklanıyor (önceki davranış)
const photos = {
    get(uid) {
        try { return localStorage.getItem('photo_' + uid); } catch { return null; }
    },
    set(uid, dataUrl) {
        try {
            localStorage.setItem('photo_' + uid, dataUrl);
        } catch {
            alert('Fotoğraf kaydedilemedi: tarayıcı depolama alanı dolu olabilir. Daha küçük bir fotoğraf deneyin.');
        }
    },
};

// getLogs: o anki tüm log listesini döndüren fonksiyon
// onRegistered: kayıtsız kart kaydedildikten sonra çağrılır
// noLogsText: kayıt yoksa tabloda gösterilecek metin
export function createUserModal({ getLogs, onRegistered = () => {}, noLogsText = 'Kayıt bulunamadı.' }) {
    const modal = $('userModal');
    const registerSection = $('registerSection');
    const profileSection = modal.querySelector('.user-profile-section');
    const photoInput = $('photoUploadInput');

    let current = { uid: '', userName: '' };

    $('closeUserModalBtn').addEventListener('click', () => { modal.style.display = 'none'; });
    $('photoUploadBtn').addEventListener('click', () => photoInput.click());

    photoInput.addEventListener('change', (event) => {
        const file = event.target.files[0];
        if (!file) return;
        const reader = new FileReader();
        reader.onload = (e) => {
            $('modalUserPhoto').src = e.target.result;
            photos.set(current.uid, e.target.result);
        };
        reader.readAsDataURL(file);
        photoInput.value = '';
    });

    $('exportUserCsvBtn').addEventListener('click', () => {
        if (!current.uid) return;
        const userLogs = getLogs().filter((l) => l.cardUid === current.uid);
        if (userLogs.length === 0) {
            alert('İndirilecek veri yok!');
            return;
        }
        const fileName = current.userName && current.userName !== UNKNOWN_USER
            ? `${toAsciiFileName(current.userName)}_${current.uid}_Kayitlari.csv`
            : `${current.uid}-Gecis-Kayitlari.csv`;
        downloadLogsCsv(userLogs, fileName);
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

    function open(uid, userName) {
        current = { uid, userName };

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
            $('modalUserPhoto').src = photos.get(uid) || DEFAULT_AVATAR;
        }

        const userLogs = getLogs().filter((l) => l.cardUid === uid);
        $('modalTotalPasses').textContent = 'Toplam Sistem Hareketi: ' + userLogs.length;

        const tbody = $('modalLogsBody');
        tbody.innerHTML = userLogs.length === 0
            ? `<tr><td colspan="2" style="text-align:center; padding: 10px;">${escapeHtml(noLogsText)}</td></tr>`
            : userLogs.map((l) => `<tr>
                    <td>${escapeHtml(formatDateTime(l.accessTime))}</td>
                    <td class="${l.isGranted ? 'status-granted' : 'status-denied'}">${escapeHtml(l.reason)}</td>
                </tr>`).join('');

        modal.style.display = 'flex';
    }

    return { open };
}
