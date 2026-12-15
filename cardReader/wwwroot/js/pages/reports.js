// Puantaj sayfası (reports.html): kişi bazında özet ve günlük giriş/çıkış dökümü
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { renderShell } from '../shell.js';
import { escapeHtml, formatDuration, formatIsoDate, formatTime, localDateKey } from '../format.js';
import { downloadCsv } from '../csv.js';

renderShell('reports.html');

const $ = (id) => document.getElementById(id);
let report = null;

function setDefaultRange() {
    const today = new Date();
    $('fromDate').value = localDateKey(new Date(today.getFullYear(), today.getMonth(), 1));
    $('toDate').value = localDateKey(today);
}

function showError(message) {
    $('reportError').textContent = message;
    $('reportError').style.display = message ? 'block' : 'none';
}

async function loadReport() {
    showError('');
    try {
        report = await api.getAttendance($('fromDate').value, $('toDate').value);
        render();
    } catch (err) {
        if (err.status !== 401) showError(err.message);
    }
}

function matchesSearch(item) {
    const text = $('reportSearch').value.toLowerCase();
    return !text || item.name.toLowerCase().includes(text) || item.cardUid.toLowerCase().includes(text);
}

function render() {
    if (!report) return;

    const summary = report.summary.filter(matchesSearch);
    $('summaryBody').innerHTML = summary.length === 0
        ? '<tr><td colspan="5" class="empty">Bu aralıkta onaylı geçiş yok.</td></tr>'
        : summary.map((s) => `<tr>
                <td>${escapeHtml(s.name)}</td>
                <td>${escapeHtml(s.cardUid)}</td>
                <td>${s.daysPresent}</td>
                <td>${formatDuration(s.totalMinutes)}</td>
                <td class="${s.lateDays > 0 ? 'late' : ''}">${s.lateDays}</td>
            </tr>`).join('');

    const rows = report.rows.filter(matchesSearch);
    $('rowsBody').innerHTML = rows.length === 0
        ? '<tr><td colspan="7" class="empty">Kayıt yok.</td></tr>'
        : rows.map((r) => `<tr>
                <td>${formatIsoDate(r.date)}</td>
                <td>${escapeHtml(r.name)} <span style="color:#888;">(${escapeHtml(r.cardUid)})</span></td>
                <td>${formatTime(r.firstAccess)}</td>
                <td>${r.readCount > 1 ? formatTime(r.lastAccess) : '-'}</td>
                <td>${r.readCount > 1 ? formatDuration(r.durationMinutes) : '-'}</td>
                <td>${r.readCount}</td>
                <td class="${r.isLate ? 'late' : 'on-time'}">${r.isLate ? `Geç (${formatDuration(r.lateMinutes)})` : 'Zamanında'}</td>
            </tr>`).join('');
}

// Yalnızca yönü Giriş/Çıkış olan cihazlar varsa anlamlı; kimse yoksa bölüm gizlenir
async function loadPresent() {
    try {
        const people = await api.getPresent();
        $('presentSection').hidden = people.length === 0;
        $('presentCount').textContent = people.length;
        $('presentBody').innerHTML = people.map((p) => `<tr>
                <td>${escapeHtml(p.name)}</td>
                <td>${escapeHtml(p.cardUid)}</td>
                <td>${formatTime(p.sinceUtc)}</td>
                <td>${escapeHtml(p.deviceName || '-')}</td>
            </tr>`).join('');
    } catch (err) {
        if (err.status !== 401) console.error(err);
    }
}

function exportCsv() {
    if (!report || report.rows.length === 0) {
        alert('İndirilecek veri yok!');
        return;
    }
    const rows = report.rows.filter(matchesSearch).map((r) => [
        formatIsoDate(r.date),
        r.name,
        r.cardUid,
        formatTime(r.firstAccess),
        r.readCount > 1 ? formatTime(r.lastAccess) : '',
        r.readCount > 1 ? r.durationMinutes : '',
        r.readCount,
        r.isLate ? r.lateMinutes : 0,
    ]);
    downloadCsv(
        ['Tarih', 'Kisi', 'UID', 'Giris', 'Cikis', 'Sure (dk)', 'Okutma', 'Gecikme (dk)'],
        rows,
        `Puantaj_${$('fromDate').value}_${$('toDate').value}.csv`,
    );
}

setDefaultRange();
$('loadReportBtn').addEventListener('click', loadReport);
$('exportReportBtn').addEventListener('click', exportCsv);
$('reportSearch').addEventListener('input', render);

initAuth({
    onAuthenticated: () => {
        loadReport();
        loadPresent();
    },
});
