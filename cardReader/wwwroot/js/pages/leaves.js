// İzinler sayfası (leaves.html): yıllık izin, rapor ve diğer izin kayıtları
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { renderShell } from '../shell.js';
import { escapeHtml, formatIsoDate, localDateKey } from '../format.js';

renderShell('leaves.html');

const $ = (id) => document.getElementById(id);
let leaves = [];
let editingId = null;

function dayCount(start, end) {
    return Math.round((new Date(`${end}T00:00`) - new Date(`${start}T00:00`)) / 86400000) + 1;
}

function render() {
    const text = $('filterText').value.toLowerCase();
    const rows = leaves.filter((l) => !text || l.name.toLowerCase().includes(text) || l.cardUid.toLowerCase().includes(text));
    $('leavesBody').innerHTML = rows.length === 0
        ? '<tr><td colspan="7" class="empty">Bu aralıkta izin yok.</td></tr>'
        : rows.map((l) => `<tr>
                <td>${escapeHtml(l.name)} <span style="color:#888;">(${escapeHtml(l.cardUid)})</span></td>
                <td><span class="status-leave">${escapeHtml(l.type)}</span></td>
                <td>${formatIsoDate(l.startDate)}</td>
                <td>${formatIsoDate(l.endDate)}</td>
                <td>${dayCount(l.startDate, l.endDate)}</td>
                <td>${escapeHtml(l.note || '')}</td>
                <td class="admin-only">
                    <button class="btn btn-sm btn-teal" data-action="edit" data-id="${l.leaveId}">Düzenle</button>
                    <button class="btn btn-sm btn-red" data-action="delete" data-id="${l.leaveId}">Sil</button>
                </td>
            </tr>`).join('');
}

async function loadLeaves() {
    try {
        leaves = await api.getLeaves({ from: $('filterFrom').value, to: $('filterTo').value });
        render();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

function resetForm() {
    editingId = null;
    const today = localDateKey(new Date());
    $('leaveStart').value = today;
    $('leaveEnd').value = today;
    $('leaveNote').value = '';
    $('leaveUser').disabled = false;
    $('saveLeaveBtn').textContent = 'İzin Ekle';
    $('cancelLeaveBtn').hidden = true;
}

function startEdit(id) {
    const leave = leaves.find((l) => l.leaveId === id);
    if (!leave) return;
    editingId = id;
    $('leaveUser').value = leave.cardUid;
    $('leaveUser').disabled = true;
    $('leaveType').value = leave.type;
    $('leaveStart').value = leave.startDate;
    $('leaveEnd').value = leave.endDate;
    $('leaveNote').value = leave.note || '';
    $('saveLeaveBtn').textContent = 'Değişiklikleri Kaydet';
    $('cancelLeaveBtn').hidden = false;
}

async function save() {
    const leave = {
        cardUid: $('leaveUser').value,
        type: $('leaveType').value,
        startDate: $('leaveStart').value,
        endDate: $('leaveEnd').value,
        note: $('leaveNote').value.trim(),
    };
    if (!leave.cardUid) return alert('Lütfen kişi seçin.');
    if (!leave.startDate || !leave.endDate) return alert('Lütfen tarihleri seçin.');

    try {
        if (editingId) await api.updateLeave(editingId, leave);
        else await api.createLeave(leave);
        resetForm();
        loadLeaves();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function remove(id) {
    const leave = leaves.find((l) => l.leaveId === id);
    if (!confirm(`${leave ? leave.name : ''} için ${leave ? formatIsoDate(leave.startDate) : ''} izni silinsin mi?`)) return;
    try {
        await api.deleteLeave(id);
        if (editingId === id) resetForm();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
    loadLeaves();
}

async function loadFormOptions() {
    try {
        const [users, types] = await Promise.all([api.getUsers(), api.getLeaveTypes()]);
        $('leaveUser').innerHTML = '<option value="">Seçin...</option>' + users
            .filter((u) => u.IsActive)
            .sort((a, b) => `${a.FirstName} ${a.LastName}`.localeCompare(`${b.FirstName} ${b.LastName}`, 'tr'))
            .map((u) => `<option value="${escapeHtml(u.CardUid)}">${escapeHtml(`${u.FirstName} ${u.LastName}`)} (${escapeHtml(u.CardUid)})</option>`)
            .join('');
        $('leaveType').innerHTML = types.map((t) => `<option value="${escapeHtml(t)}">${escapeHtml(t)}</option>`).join('');
    } catch (err) {
        if (err.status !== 401) console.error(err);
    }
}

const year = new Date().getFullYear();
$('filterFrom').value = `${year}-01-01`;
$('filterTo').value = `${year}-12-31`;
resetForm();

$('saveLeaveBtn').addEventListener('click', save);
$('cancelLeaveBtn').addEventListener('click', resetForm);
$('filterFrom').addEventListener('change', loadLeaves);
$('filterTo').addEventListener('change', loadLeaves);
$('filterText').addEventListener('input', render);
$('leavesBody').addEventListener('click', (e) => {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;
    const id = Number(btn.dataset.id);
    if (btn.dataset.action === 'edit') startEdit(id);
    if (btn.dataset.action === 'delete') remove(id);
});

initAuth({
    onAuthenticated: () => {
        loadFormOptions();
        loadLeaves();
    },
});
