// Kayıtlar sayfası (index.html): özet kartlar, filtreler, sayfalı log tablosu
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { escapeHtml, formatDateTime, localDateKey, parseTurkishDate } from '../format.js';
import { downloadLogsCsv } from '../csv.js';
import { createUserModal } from '../userModal.js';
import { renderShell } from '../shell.js';

renderShell('index.html');

const $ = (id) => document.getElementById(id);
const ROWS_PER_PAGE = 15;
const REFRESH_MS = 3000;

let allLogs = [];
let filteredLogs = [];
let currentPage = 1;
let refreshTimer = null;

const userModal = createUserModal({
    getLogs: () => allLogs,
    onRegistered: () => loadLogs(),
    noLogsText: 'Kayıt bulunamadı.',
});

async function loadLogs() {
    try {
        allLogs = await api.getLogs();
        updateDashboard();
        applyFilters(true);
    } catch (err) {
        if (err.status !== 401) console.error('Loglar yüklenemedi:', err);
    }
}

function updateDashboard() {
    $('dashTotal').textContent = allLogs.length;

    const today = localDateKey(new Date());
    let granted = 0;
    let denied = 0;
    for (const l of allLogs) {
        if (localDateKey(l.accessTime) !== today) continue;
        if (l.isGranted) granted++; else denied++;
    }
    $('dashGranted').textContent = granted;
    $('dashDenied').textContent = denied;
}

function applyFilters(isBackgroundUpdate = false) {
    const text = $('uidSearch').value.toLowerCase();
    const showGranted = $('chkOnay').checked;
    const showDenied = $('chkRet').checked;
    const startDate = parseTurkishDate($('startDate').value);
    const endDate = parseTurkishDate($('endDate').value);

    filteredLogs = allLogs.filter((l) => {
        const passText = l.cardUid.toLowerCase().includes(text)
            || (l.userName && l.userName.toLowerCase().includes(text));

        let passStatus = true;
        if (showGranted || showDenied) {
            passStatus = (l.isGranted && showGranted) || (!l.isGranted && showDenied);
        }

        let passDate = true;
        if (startDate || endDate) {
            const day = localDateKey(l.accessTime);
            if (startDate && day < startDate) passDate = false;
            if (endDate && day > endDate) passDate = false;
        }

        return passText && passStatus && passDate;
    });

    if (!isBackgroundUpdate) currentPage = 1;
    renderTable();
}

function totalPages() {
    return Math.ceil(filteredLogs.length / ROWS_PER_PAGE) || 1;
}

function renderTable() {
    if (currentPage > totalPages()) currentPage = totalPages();
    $('pageInfo').textContent = `${currentPage} / ${totalPages()}`;

    const pageRows = filteredLogs.slice((currentPage - 1) * ROWS_PER_PAGE, currentPage * ROWS_PER_PAGE);
    $('logsBody').innerHTML = pageRows.map((l) => `<tr>
            <td><a href="#" class="user-link" data-uid="${escapeHtml(l.cardUid)}" data-name="${escapeHtml(l.userName)}">${escapeHtml(l.userName)}</a> (${escapeHtml(l.cardUid)})</td>
            <td>${escapeHtml(formatDateTime(l.accessTime))}</td>
            <td class="${l.isGranted ? 'status-granted' : 'status-denied'}">${escapeHtml(l.reason)}</td>
        </tr>`).join('');
}

function initDatePickers() {
    const onChange = () => applyFilters();

    // Takvim kütüphanesi internetten yüklenir; yüklenemezse tarih elle GG/AA/YYYY yazılabilir
    if (window.flatpickr) {
        for (const id of ['#startDate', '#endDate']) {
            window.flatpickr(id, { dateFormat: 'd/m/Y', locale: 'tr', allowInput: false, onChange });
        }
    } else {
        for (const id of ['startDate', 'endDate']) {
            $(id).addEventListener('input', onChange);
        }
    }
}

function bindEvents() {
    $('uidSearch').addEventListener('input', () => applyFilters());
    $('chkOnay').addEventListener('change', () => applyFilters());
    $('chkRet').addEventListener('change', () => applyFilters());

    $('btnPrev').addEventListener('click', () => {
        if (currentPage > 1) { currentPage--; renderTable(); }
    });
    $('btnNext').addEventListener('click', () => {
        if (currentPage < totalPages()) { currentPage++; renderTable(); }
    });

    $('logsBody').addEventListener('click', (e) => {
        const link = e.target.closest('.user-link');
        if (!link) return;
        e.preventDefault();
        userModal.open(link.dataset.uid, link.dataset.name);
    });

    $('btnExportFiltered').addEventListener('click', () => {
        if (filteredLogs.length === 0) return alert('İndirilecek veri yok!');
        downloadLogsCsv(filteredLogs, 'Filtreli-Gecis-Kayitlari.csv');
    });

    $('btnExportAll').addEventListener('click', () => {
        if (allLogs.length === 0) return alert('İndirilecek veri yok!');
        downloadLogsCsv(allLogs, 'Tum-Gecis-Kayitlari.csv');
    });

    $('btnClearLogs').addEventListener('click', async () => {
        if (!confirm('Tüm geçiş kayıtlarını kalıcı olarak silmek istediğine emin misin?')) return;
        try {
            await api.clearLogs();
        } catch (err) {
            if (err.status !== 401) alert(err.message);
        }
        loadLogs();
    });
}

bindEvents();
initDatePickers();
initAuth({
    onAuthenticated: () => {
        loadLogs();
        if (!refreshTimer) refreshTimer = setInterval(loadLogs, REFRESH_MS);
    },
});
