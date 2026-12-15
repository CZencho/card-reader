// Puantaj sayfası (reports.html): bugünün özeti, kişi bazında özet, günlük döküm, Excel/CSV/e-posta
import { api, saveBlob } from '../api.js';
import { initAuth, isViewer } from '../auth.js';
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

function statusHtml(r) {
    let html;
    if (r.status === 'Gelmedi') html = '<span class="status-absent">Gelmedi</span>';
    else if (r.status === 'İzinli') html = `<span class="status-leave">İzinli (${escapeHtml(r.leaveType || '')})</span>`;
    else if (r.isLate) html = `<span class="late">Geç (${formatDuration(r.lateMinutes)})</span>`;
    else html = '<span class="on-time">Zamanında</span>';

    if (r.leaveType && r.status !== 'İzinli') html += ` <span class="status-leave">· ${escapeHtml(r.leaveType)}</span>`;
    if (r.missingExit) {
        html += ' <span class="status-missing">· Eksik çıkış</span>';
        if (!isViewer()) html += `<button class="add-exit-btn" data-uid="${escapeHtml(r.cardUid)}" data-date="${r.date}" data-name="${escapeHtml(r.name)}">Çıkış ekle</button>`;
    }
    return html;
}

function render() {
    if (!report) return;

    const summary = report.summary.filter(matchesSearch);
    $('summaryBody').innerHTML = summary.length === 0
        ? '<tr><td colspan="8" class="empty">Bu aralıkta kayıt yok.</td></tr>'
        : summary.map((s) => `<tr>
                <td>${escapeHtml(s.name)}</td>
                <td>${escapeHtml(s.cardUid)}</td>
                <td>${s.daysPresent}</td>
                <td>${formatDuration(s.totalMinutes)}</td>
                <td class="${s.lateDays > 0 ? 'late' : ''}">${s.lateDays}</td>
                <td>${s.leaveDays}</td>
                <td class="${s.absentDays > 0 ? 'status-absent' : ''}">${s.absentDays}</td>
                <td class="${s.missingExitDays > 0 ? 'status-missing' : ''}">${s.missingExitDays}</td>
            </tr>`).join('');

    const rows = report.rows.filter(matchesSearch);
    $('rowsBody').innerHTML = rows.length === 0
        ? '<tr><td colspan="7" class="empty">Kayıt yok.</td></tr>'
        : rows.map((r) => {
            const present = r.readCount > 0;
            return `<tr>
                <td>${formatIsoDate(r.date)}</td>
                <td>${escapeHtml(r.name)} <span style="color:#888;">(${escapeHtml(r.cardUid)})</span></td>
                <td>${present ? formatTime(r.firstAccess) : '-'}</td>
                <td>${present && r.readCount > 1 ? formatTime(r.lastAccess) : '-'}</td>
                <td>${present && r.readCount > 1 ? formatDuration(r.durationMinutes) : '-'}</td>
                <td>${present ? r.readCount : '-'}</td>
                <td>${statusHtml(r)}</td>
            </tr>`;
        }).join('');
}

function listItems(items, format) {
    return items.length === 0 ? '<li class="empty-item">Yok</li>' : items.map(format).join('');
}

async function loadToday() {
    try {
        const today = await api.getToday();
        $('todayAbsentCount').textContent = today.absent.length;
        $('todayLeaveCount').textContent = today.onLeave.length;
        $('todayMissingCount').textContent = today.missingExit.length;
        $('todayAbsent').innerHTML = listItems(today.absent, (r) => `<li>${escapeHtml(r.name)}</li>`);
        $('todayLeave').innerHTML = listItems(today.onLeave, (r) => `<li>${escapeHtml(r.name)} <span style="color:#888;">(${escapeHtml(r.leaveType || '')})</span></li>`);
        $('todayMissing').innerHTML = listItems(today.missingExit, (r) => `<li>${escapeHtml(r.name)} <span style="color:#888;">${formatIsoDate(r.date)}, giriş ${formatTime(r.firstAccess)}</span>
            ${isViewer() ? '' : `<button class="add-exit-btn" data-uid="${escapeHtml(r.cardUid)}" data-date="${r.date}" data-name="${escapeHtml(r.name)}">Çıkış ekle</button>`}</li>`);
    } catch (err) {
        if (err.status !== 401) console.error(err);
    }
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

// Eksik çıkış için elle çıkış kaydı
async function addExit(btn) {
    const time = prompt(`${btn.dataset.name} için ${formatIsoDate(btn.dataset.date)} çıkış saati (SS:DD):`, '18:00');
    if (time === null) return;
    if (!/^\d{1,2}:\d{2}$/.test(time.trim())) return alert('Saat SS:DD biçiminde olmalı (ör. 18:00).');

    const [h, m] = time.trim().split(':');
    // Gece yarısından sonraki bir saat girildiyse ertesi güne yazılır (gece vardiyası)
    const day = new Date(`${btn.dataset.date}T00:00`);
    const firstHour = 6;
    if (Number(h) < firstHour) day.setDate(day.getDate() + 1);
    const timeValue = `${localDateKey(day)}T${h.padStart(2, '0')}:${m}`;

    try {
        await api.addManualLog({ cardUid: btn.dataset.uid, time: timeValue, direction: 'Out', note: 'Eksik çıkış elle eklendi' });
        loadReport();
        loadToday();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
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
        r.status,
        r.readCount > 0 ? formatTime(r.firstAccess) : '',
        r.readCount > 1 ? formatTime(r.lastAccess) : '',
        r.readCount > 1 ? r.durationMinutes : '',
        r.isLate ? r.lateMinutes : 0,
        [r.leaveType, r.missingExit ? 'Eksik çıkış' : ''].filter(Boolean).join(', '),
    ]);
    downloadCsv(
        ['Tarih', 'Kisi', 'UID', 'Durum', 'Giris', 'Cikis', 'Sure (dk)', 'Gecikme (dk)', 'Not'],
        rows,
        `Puantaj_${$('fromDate').value}_${$('toDate').value}.csv`,
    );
}

async function downloadExcel() {
    try {
        const blob = await api.downloadAttendanceExcel($('fromDate').value, $('toDate').value);
        saveBlob(blob, `Puantaj_${$('fromDate').value}_${$('toDate').value}.xlsx`);
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function emailReport() {
    if (!confirm('Seçili tarih aralığının raporu e-postayla gönderilsin mi?')) return;
    try {
        await api.sendReportEmail($('fromDate').value, $('toDate').value);
        alert('Rapor e-postayla gönderildi.');
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function loadEmailStatus() {
    try {
        const status = await api.getEmailStatus();
        $('emailReportBtn').hidden = !status.enabled;
    } catch { /* e-posta düğmesi gizli kalır */ }
}

function onAddExitClick(e) {
    const btn = e.target.closest('.add-exit-btn');
    if (btn) addExit(btn);
}

setDefaultRange();
$('loadReportBtn').addEventListener('click', loadReport);
$('exportReportBtn').addEventListener('click', exportCsv);
$('excelReportBtn').addEventListener('click', downloadExcel);
$('emailReportBtn').addEventListener('click', emailReport);
$('reportSearch').addEventListener('input', render);
$('rowsBody').addEventListener('click', onAddExitClick);
$('todaySection').addEventListener('click', onAddExitClick);

initAuth({
    onAuthenticated: () => {
        loadReport();
        loadToday();
        loadPresent();
        loadEmailStatus();
    },
});
