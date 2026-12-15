// Kayıtlar sayfası (index.html): özet kartlar, filtreler, sunucu tarafında sayfalanan log tablosu.
// Yeni geçişler canlı akıştan gelir; bağlantı yoksa 30 saniyede bir yenilenir.
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { escapeHtml, formatDateTime, parseTurkishDate } from '../format.js';
import { downloadLogsCsv } from '../csv.js';
import { createUserModal } from '../userModal.js';
import { renderShell, setLiveStatus } from '../shell.js';
import { subscribeLive } from '../live.js';

renderShell('index.html');

const $ = (id) => document.getElementById(id);
const ROWS_PER_PAGE = 15;
const FALLBACK_REFRESH_MS = 30000;
const DIRECTION_LABELS = { In: 'Giriş', Out: 'Çıkış' };

let currentPage = 1;
let totalRows = 0;
let pageRows = [];
let started = false;
let liveConnected = false;
let refreshTimer = null;

const userModal = createUserModal({
    onRegistered: () => refresh(),
    onLogsChanged: () => refresh(),
    noLogsText: 'Kayıt bulunamadı.',
});

// Filtre alanlarından sunucu sorgusu
function currentFilters() {
    const showGranted = $('chkOnay').checked;
    const showDenied = $('chkRet').checked;
    return {
        search: $('uidSearch').value.trim(),
        status: showGranted === showDenied ? '' : (showGranted ? 'granted' : 'denied'),
        from: parseTurkishDate($('startDate').value),
        to: parseTurkishDate($('endDate').value),
    };
}

async function loadStats() {
    try {
        const stats = await api.getLogStats();
        $('dashTotal').textContent = stats.total;
        $('dashGranted').textContent = stats.todayGranted;
        $('dashDenied').textContent = stats.todayDenied;
    } catch (err) {
        if (err.status !== 401) console.error('Özet yüklenemedi:', err);
    }
}

async function loadPage() {
    try {
        const result = await api.queryLogs({ ...currentFilters(), page: currentPage, pageSize: ROWS_PER_PAGE });
        totalRows = result.total;
        pageRows = result.items;

        // Sayfa sayısı azaldıysa (ör. kayıt silindi) son sayfaya dön
        if (pageRows.length === 0 && currentPage > 1 && totalRows > 0) {
            currentPage = totalPages();
            return loadPage();
        }
        renderTable();
    } catch (err) {
        if (err.status !== 401) console.error('Loglar yüklenemedi:', err);
    }
}

function refresh() {
    loadStats();
    loadPage();
}

// Canlı olaylar art arda gelirse tek yenileme yapılır
let refreshScheduled = false;
function scheduleRefresh() {
    if (refreshScheduled) return;
    refreshScheduled = true;
    setTimeout(() => {
        refreshScheduled = false;
        refresh();
    }, 300);
}

function totalPages() {
    return Math.ceil(totalRows / ROWS_PER_PAGE) || 1;
}

function renderTable() {
    $('pageInfo').textContent = `${currentPage} / ${totalPages()}`;
    $('btnPrev').disabled = currentPage <= 1;
    $('btnNext').disabled = currentPage >= totalPages();

    $('logsBody').innerHTML = pageRows.length === 0
        ? '<tr><td colspan="4" style="text-align:center; color:#777;">Kayıt yok.</td></tr>'
        : pageRows.map((l) => {
            const device = l.deviceName
                ? `${escapeHtml(l.deviceName)}${DIRECTION_LABELS[l.direction] ? ` <span style="color:#888;">(${DIRECTION_LABELS[l.direction]})</span>` : ''}`
                : '<span style="color:#aaa;">-</span>';
            return `<tr>
                <td><a href="#" class="user-link" data-uid="${escapeHtml(l.cardUid)}" data-name="${escapeHtml(l.userName)}">${escapeHtml(l.userName)}</a> (${escapeHtml(l.cardUid)})</td>
                <td>${escapeHtml(formatDateTime(l.accessTime))}</td>
                <td>${device}</td>
                <td class="${l.isGranted ? 'status-granted' : 'status-denied'}">${escapeHtml(l.reason)}</td>
            </tr>`;
        }).join('');
}

function applyFilters() {
    currentPage = 1;
    loadPage();
}

function initDatePickers() {
    // Takvim kütüphanesi internetten yüklenir; yüklenemezse tarih elle GG/AA/YYYY yazılabilir
    if (window.flatpickr) {
        for (const id of ['#startDate', '#endDate']) {
            window.flatpickr(id, { dateFormat: 'd/m/Y', locale: 'tr', allowInput: false, onChange: applyFilters });
        }
    } else {
        for (const id of ['startDate', 'endDate']) {
            $(id).addEventListener('input', () => {
                const value = $(id).value;
                if (value === '' || parseTurkishDate(value)) applyFilters();
            });
        }
    }
}

async function exportCsv(filters, fileName) {
    try {
        const result = await api.queryLogs({ ...filters, all: true });
        if (result.items.length === 0) return alert('İndirilecek veri yok!');
        downloadLogsCsv(result.items, fileName);
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

function bindEvents() {
    let searchTimer = null;
    $('uidSearch').addEventListener('input', () => {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(applyFilters, 250);
    });
    $('chkOnay').addEventListener('change', applyFilters);
    $('chkRet').addEventListener('change', applyFilters);

    $('btnPrev').addEventListener('click', () => {
        if (currentPage > 1) { currentPage--; loadPage(); }
    });
    $('btnNext').addEventListener('click', () => {
        if (currentPage < totalPages()) { currentPage++; loadPage(); }
    });

    $('logsBody').addEventListener('click', (e) => {
        const link = e.target.closest('.user-link');
        if (!link) return;
        e.preventDefault();
        userModal.open(link.dataset.uid, link.dataset.name);
    });

    $('btnExportFiltered').addEventListener('click', () => exportCsv(currentFilters(), 'Filtreli-Gecis-Kayitlari.csv'));
    $('btnExportAll').addEventListener('click', () => exportCsv({}, 'Tum-Gecis-Kayitlari.csv'));

    $('btnClearLogs').addEventListener('click', async () => {
        if (!confirm('Tüm geçiş kayıtlarını kalıcı olarak silmek istediğine emin misin?')) return;
        try {
            await api.clearLogs();
        } catch (err) {
            if (err.status !== 401) alert(err.message);
        }
        refresh();
    });
}

function startLive() {
    subscribeLive(
        () => scheduleRefresh(),
        (connected) => {
            liveConnected = connected;
            setLiveStatus(connected);
        },
    );

    // Canlı bağlantı yoksa yedek olarak düzenli yenileme
    refreshTimer = setInterval(() => {
        if (!liveConnected) refresh();
    }, FALLBACK_REFRESH_MS);
}

bindEvents();
initDatePickers();
initAuth({
    onAuthenticated: () => {
        refresh();
        if (!started) {
            started = true;
            startLive();
        }
    },
});
