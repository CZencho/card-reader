// Gruplar sayfası (groups.html): grup saatleri, çalışma günleri ve kapı izinleri
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { renderShell } from '../shell.js';
import { escapeHtml } from '../format.js';

renderShell('groups.html');

const $ = (id) => document.getElementById(id);
const DAY_NAMES = ['Pzt', 'Sal', 'Çar', 'Per', 'Cum', 'Cmt', 'Paz'];

let groups = [];
let doors = [];
let editingId = null;

function renderDayCheckboxes(selected = [1, 2, 3, 4, 5]) {
    $('groupDays').innerHTML = DAY_NAMES.map((name, i) =>
        `<label><input type="checkbox" value="${i + 1}"${selected.includes(i + 1) ? ' checked' : ''}> ${name}</label>`).join('');
}

function renderDoorCheckboxes(selected = []) {
    const all = [...new Set([...doors, ...selected])];
    $('groupDoors').innerHTML = all.length === 0
        ? '<span class="hint">Henüz kapı tanımlı değil. Kapılar <strong>Cihazlar</strong> sayfasında cihazlara kapı adı verilerek oluşur.</span>'
        : all.map((door) =>
            `<label><input type="checkbox" value="${escapeHtml(door)}"${selected.includes(door) ? ' checked' : ''}> ${escapeHtml(door)}</label>`).join('');
}

const timeOf = (value) => String(value || '').slice(0, 5);
const daysText = (days) => (days.length === 7 ? 'Her gün' : days.map((d) => DAY_NAMES[d - 1]).join(', '));

function renderTable() {
    $('groupsBody').innerHTML = groups.length === 0
        ? '<tr><td colspan="5" class="empty">Henüz grup yok.</td></tr>'
        : groups.map((g) => `<tr>
                <td><strong>${escapeHtml(g.name)}</strong></td>
                <td>${timeOf(g.workStart)} - ${timeOf(g.workEnd)}</td>
                <td>${daysText(g.days)}</td>
                <td>${g.doors.length === 0 ? '<span class="pill pill-gray">Tüm kapılar</span>' : g.doors.map(escapeHtml).join(', ')}</td>
                <td>
                    <button class="btn btn-sm btn-teal" data-action="edit" data-id="${g.groupId}">Düzenle</button>
                    <button class="btn btn-sm btn-red" data-action="delete" data-id="${g.groupId}">Sil</button>
                </td>
            </tr>`).join('');
}

function resetForm() {
    editingId = null;
    $('groupName').value = '';
    $('groupStart').value = '09:00';
    $('groupEnd').value = '18:00';
    renderDayCheckboxes();
    renderDoorCheckboxes();
    $('saveGroupBtn').textContent = 'Grubu Ekle';
    $('cancelEditBtn').hidden = true;
}

function startEdit(id) {
    const group = groups.find((g) => g.groupId === id);
    if (!group) return;
    editingId = id;
    $('groupName').value = group.name;
    $('groupStart').value = timeOf(group.workStart);
    $('groupEnd').value = timeOf(group.workEnd);
    renderDayCheckboxes(group.days);
    renderDoorCheckboxes(group.doors);
    $('saveGroupBtn').textContent = 'Değişiklikleri Kaydet';
    $('cancelEditBtn').hidden = false;
    $('groupName').focus();
}

function formValue() {
    const checked = (id) => Array.from(document.querySelectorAll(`#${id} input:checked`)).map((el) => el.value);
    return {
        name: $('groupName').value.trim(),
        workStart: $('groupStart').value,
        workEnd: $('groupEnd').value,
        days: checked('groupDays').map(Number),
        doors: checked('groupDoors'),
    };
}

async function save() {
    const group = formValue();
    if (!group.name) return alert('Lütfen grup adı girin.');
    if (group.days.length === 0) return alert('En az bir çalışma günü seçin.');

    try {
        if (editingId) await api.updateGroup(editingId, group);
        else await api.createGroup(group);
        resetForm();
        load();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function remove(id) {
    const group = groups.find((g) => g.groupId === id);
    if (!confirm(`"${group ? group.name : ''}" grubu silinsin mi? Gruptaki kullanıcılar genel mesai saatlerine döner.`)) return;
    try {
        await api.deleteGroup(id);
        if (editingId === id) resetForm();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
    load();
}

async function load() {
    try {
        const [groupList, deviceInfo] = await Promise.all([api.getGroups(), api.getDevices()]);
        groups = groupList;
        doors = deviceInfo.doors;
        if (!editingId) renderDoorCheckboxes();
        renderTable();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

$('saveGroupBtn').addEventListener('click', save);
$('cancelEditBtn').addEventListener('click', resetForm);
$('groupsBody').addEventListener('click', (e) => {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;
    const id = Number(btn.dataset.id);
    if (btn.dataset.action === 'edit') startEdit(id);
    if (btn.dataset.action === 'delete') remove(id);
});

renderDayCheckboxes();
renderDoorCheckboxes();
initAuth({ onAuthenticated: load });
