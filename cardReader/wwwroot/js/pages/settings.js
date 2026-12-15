// Ayarlar sayfası (settings.html): tatil günleri ve Telegram bildirim durumu
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { renderShell } from '../shell.js';
import { escapeHtml, formatIsoDate } from '../format.js';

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
                    <td><button style="background: #dc3545;" data-date="${escapeHtml(h.date)}">Sil</button></td>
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
    },
});
