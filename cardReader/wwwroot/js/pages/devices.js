// Cihazlar sayfası (devices.html): kart okuyucular, kapı adları, yönler ve cihaz anahtarları
import { api } from '../api.js';
import { initAuth } from '../auth.js';
import { renderShell } from '../shell.js';
import { escapeHtml, formatDateTime } from '../format.js';

renderShell('devices.html');

const $ = (id) => document.getElementById(id);
const ONLINE_MINUTES = 10;
const DIRECTIONS = { Both: 'Giriş ve çıkış', In: 'Yalnızca giriş', Out: 'Yalnızca çıkış' };

let devices = [];

function directionSelect(value) {
    return `<select class="dev-direction">${Object.entries(DIRECTIONS)
        .map(([key, label]) => `<option value="${key}"${key === value ? ' selected' : ''}>${label}</option>`).join('')}</select>`;
}

function lastSeenHtml(lastSeen) {
    if (!lastSeen) return '<span class="pill pill-gray">Hiç bağlanmadı</span>';
    const minutes = (Date.now() - new Date(lastSeen).getTime()) / 60000;
    const pill = minutes <= ONLINE_MINUTES ? '<span class="pill pill-on">Çevrimiçi</span>' : '<span class="pill pill-off">Çevrimdışı</span>';
    return `${pill} <span style="color:#777; font-size: 13px;">${escapeHtml(formatDateTime(lastSeen))}</span>`;
}

function render() {
    $('devicesBody').innerHTML = devices.length === 0
        ? '<tr><td colspan="5" class="empty">Henüz cihaz yok.</td></tr>'
        : devices.map((d) => `<tr data-id="${d.deviceId}">
                <td><input type="text" class="dev-name" value="${escapeHtml(d.name)}" style="width: 170px;"></td>
                <td><input type="text" class="dev-door" value="${escapeHtml(d.doorName || '')}" list="doorNames" style="width: 140px;"></td>
                <td>${directionSelect(d.direction)}</td>
                <td>${lastSeenHtml(d.lastSeenUtc)}</td>
                <td>
                    <button class="btn btn-sm btn-green" data-action="save">Kaydet</button>
                    <button class="btn btn-sm btn-teal" data-action="key">Yeni Anahtar</button>
                    <button class="btn btn-sm btn-red" data-action="delete">Sil</button>
                </td>
            </tr>`).join('');
}

function showKey(title, key) {
    $('keyTitle').textContent = title;
    $('keyValue').textContent = key;
    $('keyBox').hidden = false;
    $('keyBox').scrollIntoView({ behavior: 'smooth', block: 'center' });
}

async function load() {
    try {
        const info = await api.getDevices();
        devices = info.devices;
        $('doorNames').innerHTML = info.doors.map((d) => `<option value="${escapeHtml(d)}">`).join('');

        const requireKey = $('requireKeyStatus');
        requireKey.textContent = info.requireKey ? 'Reddediliyor' : 'Kabul ediliyor (eski firmware)';
        requireKey.className = `pill ${info.requireKey ? 'pill-on' : 'pill-off'}`;
        requireKey.title = info.requireKey ? '' : 'Tüm cihazlara anahtar girildikten sonra appsettings.json içinde Devices:RequireKey = true yapın.';

        const offline = $('offlineStatus');
        offline.textContent = info.offlineWhitelist ? 'Açık' : 'Kapalı';
        offline.className = `pill ${info.offlineWhitelist ? 'pill-on' : 'pill-gray'}`;

        render();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function addDevice() {
    const device = {
        name: $('deviceName').value.trim(),
        doorName: $('deviceDoor').value.trim(),
        direction: $('deviceDirection').value,
    };
    if (!device.name) return alert('Lütfen cihaz adı girin.');

    try {
        const result = await api.createDevice(device);
        $('deviceName').value = '';
        $('deviceDoor').value = '';
        showKey(`"${device.name}" için cihaz anahtarı`, result.key);
        load();
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

async function onTableClick(e) {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;
    const row = btn.closest('tr');
    const id = Number(row.dataset.id);
    const device = devices.find((d) => d.deviceId === id);

    try {
        if (btn.dataset.action === 'save') {
            await api.updateDevice(id, {
                name: row.querySelector('.dev-name').value.trim(),
                doorName: row.querySelector('.dev-door').value.trim(),
                direction: row.querySelector('.dev-direction').value,
            });
            load();
        } else if (btn.dataset.action === 'key') {
            if (!confirm(`"${device.name}" için yeni anahtar üretilsin mi? Eski anahtar hemen geçersiz olur ve cihaza yenisini girmeniz gerekir.`)) return;
            const result = await api.regenerateDeviceKey(id);
            showKey(`"${device.name}" için yeni cihaz anahtarı`, result.key);
        } else if (btn.dataset.action === 'delete') {
            if (!confirm(`"${device.name}" silinsin mi? Cihaz bu anahtarla artık bağlanamaz.`)) return;
            await api.deleteDevice(id);
            load();
        }
    } catch (err) {
        if (err.status !== 401) alert(err.message);
    }
}

$('addDeviceBtn').addEventListener('click', addDevice);
$('devicesBody').addEventListener('click', onTableClick);
$('hideKeyBtn').addEventListener('click', () => { $('keyBox').hidden = true; });
$('copyKeyBtn').addEventListener('click', async () => {
    try {
        await navigator.clipboard.writeText($('keyValue').textContent);
        $('copyKeyBtn').textContent = 'Kopyalandı';
    } catch {
        alert('Kopyalanamadı; anahtarı seçip elle kopyalayın.');
    }
});

initAuth({ onAuthenticated: load });
