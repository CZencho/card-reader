// Denetim sayfası (users.html): kullanıcı ekleme, düzenleme, silme ve yeni kart yakalama.
// Okutulan kayıtsız kartlar canlı akıştan gelir ve boş bir satıra yerleştirilir.
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { escapeHtml } from '../format.js';
import { createUserModal } from '../userModal.js';
import { renderShell, setLiveStatus } from '../shell.js';
import { subscribeLive } from '../live.js';

renderShell('users.html');

const $ = (id) => document.getElementById(id);
const UNKNOWN_CARD_REASON = 'Yetkisiz Kart';

let allUsers = [];
let groups = [];
let started = false;

const userModal = createUserModal({
    noLogsText: 'Henüz sistem kaydı bulunmuyor.',
    onPhotoChanged: () => loadUsers(),
});

// ---- Kullanıcı listesi ----

async function loadGroups() {
    try {
        groups = await api.getGroups();
    } catch (err) {
        if (err.status !== 401) console.error('Gruplar yüklenemedi:', err);
    }
}

function groupOptions(selectedId) {
    const options = ['<option value="">Genel</option>']
        .concat(groups.map((g) => `<option value="${g.groupId}"${g.groupId === selectedId ? ' selected' : ''}>${escapeHtml(g.name)}</option>`));
    return options.join('');
}

async function loadUsers() {
    try {
        allUsers = await api.getUsers();
        renderUsersTable();
    } catch (err) {
        if (err.status !== 401) console.error('Kullanıcılar yüklenemedi:', err);
    }
}

function renderUsersTable() {
    const search = $('userSearch').value.toLowerCase();
    const filtered = allUsers.filter((u) =>
        u.FirstName.toLowerCase().includes(search)
        || u.LastName.toLowerCase().includes(search)
        || u.CardUid.toLowerCase().includes(search));

    $('usersBody').innerHTML = filtered.map((u) => {
        const uid = escapeHtml(u.CardUid);
        const fullName = escapeHtml(`${u.FirstName} ${u.LastName}`.trim());
        return `<tr data-uid="${uid}" data-name="${fullName}"${u.IsActive ? '' : ' class="inactive"'}>
            <td style="text-align: center;"><input type="checkbox" class="user-chk" value="${uid}"></td>
            <td><input type="text" value="${escapeHtml(u.FirstName)}" class="fn-input"></td>
            <td><input type="text" value="${escapeHtml(u.LastName)}" class="ln-input"></td>
            <td><input type="text" value="${uid}" class="uid-input"></td>
            <td style="text-align: center;"><input type="checkbox" class="active-input"${u.IsActive ? ' checked' : ''}></td>
            <td><input type="date" class="valid-until-input" value="${escapeHtml(u.ValidUntil || '')}"></td>
            <td><select class="group-input">${groupOptions(u.GroupId)}</select></td>
            <td style="white-space: nowrap;">
                <div style="display: flex; gap: 5px;">
                    <button style="background:#17a2b8;" data-action="inspect">İncele</button>
                    <button style="background:#28a745;" data-action="save">Kaydet</button>
                    <button style="background:#dc3545;" data-action="delete">Sil</button>
                </div>
            </td>
        </tr>`;
    }).join('');
}

async function saveRow(row) {
    const oldUid = row.dataset.uid;
    const updated = {
        FirstName: row.querySelector('.fn-input').value,
        LastName: row.querySelector('.ln-input').value,
        CardUid: row.querySelector('.uid-input').value,
        IsActive: row.querySelector('.active-input').checked,
        ValidUntil: row.querySelector('.valid-until-input').value || null,
        GroupId: row.querySelector('.group-input').value ? Number(row.querySelector('.group-input').value) : null,
    };
    try {
        await api.updateUser(oldUid, updated);
        alert('Güncellendi!');
    } catch (err) {
        if (err.status !== 401) alert('Güncellenemedi: ' + err.message);
    }
    loadUsers();
}

async function deleteUser(uid) {
    if (!confirm('Emin misin?')) return;
    try {
        await api.deleteUser(uid);
    } catch (err) {
        if (err.status !== 401) alert('Silinemedi: ' + err.message);
    }
    loadUsers();
}

async function deleteSelectedUsers() {
    const selected = Array.from(document.querySelectorAll('.user-chk:checked'));
    if (selected.length === 0) {
        alert('Lütfen silmek için en az bir kullanıcı seçin.');
        return;
    }
    if (!confirm(`Seçili ${selected.length} kullanıcıyı tamamen silmek istediğinize emin misiniz?`)) return;

    let deleted = 0;
    for (const chk of selected) {
        try {
            await api.deleteUser(chk.value);
            deleted++;
        } catch (err) {
            if (err.status === 401) return;
        }
    }

    alert(`${deleted} kullanıcı başarıyla silindi.`);
    $('selectAll').checked = false;
    loadUsers();
}

// ---- Yeni kullanıcı satırları ----

function createAddRow(uid = '') {
    const row = document.createElement('div');
    row.className = 'add-row';
    row.style.marginBottom = '5px';
    row.innerHTML = `
        <input class="new-fn" type="text" placeholder="Ad" style="width: 25%;">
        <input class="new-ln" type="text" placeholder="Soyad" style="width: 25%;">
        <input class="new-uid" type="text" placeholder="Kart UID" style="width: 25%;">
        <button class="remove-row" style="background: #dc3545; padding: 5px 10px; margin-left: 5px;">X</button>
    `;
    row.querySelector('.new-uid').value = uid;
    $('addRowsContainer').appendChild(row);
    return row;
}

// Okutulan kayıtsız kartı boş bir satıra ya da yeni satıra yerleştirir
function addNewCardRow(uid) {
    const pendingUids = Array.from(document.querySelectorAll('.new-uid')).map((el) => el.value);
    const alreadyRegistered = allUsers.some((u) => u.CardUid === uid);
    if (pendingUids.includes(uid) || alreadyRegistered) return;

    for (const row of document.querySelectorAll('.add-row')) {
        const empty = ['.new-fn', '.new-ln', '.new-uid'].every((sel) => row.querySelector(sel).value === '');
        if (empty) {
            row.querySelector('.new-uid').value = uid;
            row.querySelector('.new-fn').focus();
            return;
        }
    }

    createAddRow(uid).querySelector('.new-fn').focus();
}

async function addMultipleUsers() {
    let added = 0;
    for (const row of Array.from(document.querySelectorAll('.add-row'))) {
        const fn = row.querySelector('.new-fn').value.trim();
        const ln = row.querySelector('.new-ln').value.trim();
        const uid = row.querySelector('.new-uid').value.trim();
        if (!fn || !ln || !uid) continue;

        try {
            await api.createUser({ FirstName: fn, LastName: ln, CardUid: uid });
            row.remove();
            added++;
        } catch (err) {
            if (err.status === 401) return;
            alert(`${fn} ${ln} eklenemedi: ${err.message}`);
        }
    }

    if (added > 0) {
        alert(added + ' kullanıcı başarıyla eklendi!');
        if (document.querySelectorAll('.add-row').length === 0) createAddRow();
        loadUsers();
    } else {
        alert('Lütfen en az bir kişinin tüm bilgilerini eksiksiz girin.');
    }
}

// ---- Yeni kart yakalama (canlı akış) ----

function onLiveEvent(event) {
    if (!event.granted && event.reason === UNKNOWN_CARD_REASON) {
        addNewCardRow(event.cardUid);
    }
}

// ---- Olaylar ----

function bindEvents() {
    $('addRowBtn').addEventListener('click', () => createAddRow());
    $('saveAllBtn').addEventListener('click', addMultipleUsers);
    $('userSearch').addEventListener('input', renderUsersTable);
    $('deleteSelectedBtn').addEventListener('click', deleteSelectedUsers);

    $('selectAll').addEventListener('click', () => {
        const checked = $('selectAll').checked;
        document.querySelectorAll('.user-chk').forEach((chk) => { chk.checked = checked; });
    });

    $('addRowsContainer').addEventListener('click', (e) => {
        const btn = e.target.closest('.remove-row');
        if (btn) btn.parentElement.remove();
    });

    $('usersBody').addEventListener('click', (e) => {
        const btn = e.target.closest('button[data-action]');
        if (!btn) return;
        const row = btn.closest('tr');
        const action = btn.dataset.action;
        if (action === 'inspect') userModal.open(row.dataset.uid, row.dataset.name);
        if (action === 'save') saveRow(row);
        if (action === 'delete') deleteUser(row.dataset.uid);
    });
}

bindEvents();
initAuth({
    onAuthenticated: async () => {
        await loadGroups();
        loadUsers();
        if (!started) {
            started = true;
            subscribeLive(onLiveEvent, setLiveStatus);
        }
    },
});
