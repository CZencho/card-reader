// Ayarlar sayfası (settings.html): tatil günleri ve Telegram bildirim durumu
import { api, saveBlob } from '../api.js';
import { initAuth, getCurrentUser, isViewer } from '../auth.js';
import { renderShell } from '../shell.js';
import { escapeHtml, formatDateTime, formatIsoDate } from '../format.js';

renderShell('settings.html');

const $ = (id) => document.getElementById(id);

async function loadHolidays() {
    try {
        const holidays = await api.getHolidays();
        $('holidaysBody').innerHTML = holidays.length === 0
            ? '<tr><td colspan="3" class="empty">Tanımlı tatil günü yok.</td></tr>'
            : holidays.map((h) => `<tr>
                    <td>${formatIsoDate(h.date)}</td>
                    <td>${escapeHtml(h.name)}</td>
                    <td><button class="admin-only" style="background: #dc3545;" data-date="${escapeHtml(h.date)}">Sil</button></td>
                </tr>`).join('');
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function addHoliday() {
    const date = $('holidayDate').value;
    const name = $('holidayName').value.trim();
    if (!date || !name) {
        alert('Lütfen tarih ve açıklama girin.');
        return;
    }
    try {
        await api.saveHoliday(date, name);
        $('holidayDate').value = '';
        $('holidayName').value = '';
        loadHolidays();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function deleteHoliday(date) {
    if (!confirm(`${formatIsoDate(date)} tatil listesinden silinsin mi?`)) return;
    try {
        await api.deleteHoliday(date);
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
    loadHolidays();
}

async function loadTelegramStatus() {
    try {
        const status = await api.getNotificationStatus();
        const badge = $('telegramStatus');
        badge.textContent = status.telegramEnabled ? 'Açık' : 'Kapalı';
        badge.className = `status-pill ${status.telegramEnabled ? 'status-on' : 'status-off'}`;
    } catch (err) {
        if (err.status !== 401) console.error(err);
    }
}

async function sendTestMessage() {
    try {
        await api.sendTestNotification();
        alert('Deneme mesajı gönderildi. Telegram\'ı kontrol edin.');
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

// ---- Yedekler ----

function formatSize(bytes) {
    if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

async function loadBackups() {
    try {
        const backups = await api.getBackups();
        $('backupsBody').innerHTML = backups.length === 0
            ? '<tr><td colspan="3" class="empty">Henüz yedek yok.</td></tr>'
            : backups.map((b) => `<tr>
                    <td>${escapeHtml(b.name)}</td>
                    <td>${formatSize(b.sizeBytes)}</td>
                    <td>
                        <button style="background: #17a2b8;" data-action="download" data-name="${escapeHtml(b.name)}">İndir</button>
                        <button class="admin-only" style="background: #dc3545;" data-action="restore" data-name="${escapeHtml(b.name)}">Geri Yükle</button>
                    </td>
                </tr>`).join('');
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function createBackup() {
    const btn = $('createBackupBtn');
    btn.disabled = true;
    try {
        const result = await api.createBackup();
        alert(`Yedek alındı: ${result.name}`);
        loadBackups();
        loadAudit();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    } finally {
        btn.disabled = false;
    }
}

async function onBackupClick(e) {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;
    const name = btn.dataset.name;

    try {
        if (btn.dataset.action === 'download') {
            saveBlob(await api.downloadBackup(name), name);
        } else if (btn.dataset.action === 'restore') {
            if (!confirm(`"${name}" geri yüklensin mi?\n\nBu yedekten sonraki tüm değişiklikler (kullanıcılar, kayıtlar) geri alınır. Mevcut durumun yedeği önce otomatik olarak alınır.`)) return;
            const result = await api.restoreBackup(name);
            alert(`Geri yükleme tamamlandı. Önceki durumun yedeği: ${result.safetyBackup}`);
            loadBackups();
            loadHolidays();
            loadAudit();
        }
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

// ---- İşlem geçmişi ----

const AUDIT_PAGE_SIZE = 20;
let auditPage = 1;
let auditTotal = 0;

async function loadAudit() {
    try {
        const result = await api.getAudit(auditPage, AUDIT_PAGE_SIZE);
        auditTotal = result.total;
        const pages = Math.ceil(auditTotal / AUDIT_PAGE_SIZE) || 1;
        $('auditPageInfo').textContent = `${auditPage} / ${pages}`;
        $('auditPrevBtn').disabled = auditPage <= 1;
        $('auditNextBtn').disabled = auditPage >= pages;
        $('auditBody').innerHTML = result.items.length === 0
            ? '<tr><td colspan="5" class="empty">Kayıt yok.</td></tr>'
            : result.items.map((a) => `<tr>
                    <td>${escapeHtml(formatDateTime(a.timeUtc))}</td>
                    <td>${escapeHtml(a.adminName || '-')}</td>
                    <td><strong>${escapeHtml(a.action)}</strong></td>
                    <td class="audit-details">${escapeHtml(a.details || '')}</td>
                    <td>${escapeHtml(a.ip || '')}</td>
                </tr>`).join('');
    } catch (err) {
        if (err.status !== 401) console.error(err);
    }
}

// ---- Yöneticiler ----

const ROLE_LABELS = { Admin: 'Admin', Viewer: 'Viewer (izleyici)' };
let admins = [];

async function loadAdmins() {
    if (isViewer()) return;
    try {
        admins = await api.getAdmins();
        const me = getCurrentUser();
        $('adminsBody').innerHTML = admins.map((a) => `<tr data-id="${a.adminId}">
                <td><strong>${escapeHtml(a.username)}</strong>${me && me.username === a.username ? ' <span class="hint">(siz)</span>' : ''}</td>
                <td><input type="text" class="admin-name" value="${escapeHtml(a.displayName)}" style="width: 160px; padding: 5px; border: 1px solid #ccc; border-radius: 4px;"></td>
                <td><select class="admin-role" style="padding: 5px;">${Object.entries(ROLE_LABELS)
                    .map(([key, label]) => `<option value="${key}"${key === a.role ? ' selected' : ''}>${label}</option>`).join('')}</select></td>
                <td><label style="cursor: pointer;"><input type="checkbox" class="admin-active"${a.isActive ? ' checked' : ''}> Aktif</label></td>
                <td>
                    <button style="background: #28a745;" data-action="save">Kaydet</button>
                    <button style="background: #17a2b8;" data-action="pin">Şifre Sıfırla</button>
                    <button style="background: #dc3545;" data-action="delete">Sil</button>
                </td>
            </tr>`).join('');
    } catch (err) {
        if (err.status !== 401 && err.status !== 403) alert(err.message);
    }
}

async function addAdmin() {
    const admin = {
        username: $('adminUsername').value.trim(),
        displayName: $('adminDisplayName').value.trim(),
        role: $('adminRole').value,
        pin: $('adminPin').value,
    };
    if (!admin.username || !admin.pin) return alert('Kullanıcı adı ve şifre gereklidir.');
    try {
        await api.createAdmin(admin);
        $('adminUsername').value = '';
        $('adminDisplayName').value = '';
        $('adminPin').value = '';
        loadAdmins();
        loadAudit();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function onAdminClick(e) {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;
    const row = btn.closest('tr');
    const id = Number(row.dataset.id);
    const admin = admins.find((a) => a.adminId === id);

    try {
        if (btn.dataset.action === 'save') {
            await api.updateAdmin(id, {
                displayName: row.querySelector('.admin-name').value.trim(),
                role: row.querySelector('.admin-role').value,
                isActive: row.querySelector('.admin-active').checked,
            });
            alert('Kaydedildi. Rolü veya durumu değişen yöneticinin açık oturumları kapatıldı.');
        } else if (btn.dataset.action === 'pin') {
            const pin = prompt(`${admin.username} için yeni şifre:`);
            if (!pin) return;
            await api.updateAdmin(id, { pin });
            alert('Şifre değiştirildi. Bu yöneticinin açık oturumları kapatıldı.');
        } else if (btn.dataset.action === 'delete') {
            if (!confirm(`${admin.username} silinsin mi?`)) return;
            await api.deleteAdmin(id);
        }
        loadAdmins();
        loadAudit();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

// ---- E-posta ----

async function loadEmailStatus() {
    try {
        const status = await api.getEmailStatus();
        const badge = $('emailStatus');
        badge.textContent = status.enabled ? 'Açık' : 'Kapalı';
        badge.className = `status-pill ${status.enabled ? 'status-on' : 'status-off'}`;
        $('emailInfo').textContent = status.enabled
            ? `Alıcılar: ${status.recipients.join(', ')}${status.monthlyReport ? ` · Her ayın ${status.monthlyReportDay}. günü otomatik` : ''}`
            : '';
        $('sendEmailBtn').disabled = !status.enabled;
    } catch (err) {
        if (err.status !== 401) console.error(err);
    }
}

async function sendEmailNow() {
    if (!confirm('Geçen ayın puantaj raporu şimdi e-postayla gönderilsin mi?')) return;
    try {
        const result = await api.sendReportEmail();
        alert(`Rapor gönderildi (${formatIsoDate(result.from)} - ${formatIsoDate(result.to)}).`);
        loadAudit();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

$('addAdminBtn').addEventListener('click', addAdmin);
$('adminsBody').addEventListener('click', onAdminClick);
$('sendEmailBtn').addEventListener('click', sendEmailNow);
$('createBackupBtn').addEventListener('click', createBackup);
$('backupsBody').addEventListener('click', onBackupClick);
$('auditPrevBtn').addEventListener('click', () => { if (auditPage > 1) { auditPage--; loadAudit(); } });
$('auditNextBtn').addEventListener('click', () => { auditPage++; loadAudit(); });

$('addHolidayBtn').addEventListener('click', addHoliday);
$('holidayName').addEventListener('keydown', (e) => { if (e.key === 'Enter') addHoliday(); });
$('holidaysBody').addEventListener('click', (e) => {
    const btn = e.target.closest('button[data-date]');
    if (btn) deleteHoliday(btn.dataset.date);
});
$('testTelegramBtn').addEventListener('click', sendTestMessage);

initAuth({
    onAuthenticated: () => {
        loadHolidays();
        loadTelegramStatus();
        loadBackups();
        loadAudit();
        loadAdmins();
        loadEmailStatus();
    },
});
