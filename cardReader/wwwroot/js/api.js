// Sunucu ile tüm iletişim bu modülden geçer.
// Yönetim istekleri giriş token'ını otomatik ekler; token geçersizse giriş ekranı açılır.

const TOKEN_KEY = 'cardReaderToken';

let unauthorizedHandler = () => {};

export const tokenStore = {
    get() {
        try { return localStorage.getItem(TOKEN_KEY); } catch { return null; }
    },
    set(token) {
        try { localStorage.setItem(TOKEN_KEY, token); } catch { /* depolama kapalıysa oturum yalnızca sayfa açıkken sürer */ }
    },
    clear() {
        try { localStorage.removeItem(TOKEN_KEY); } catch { /* yok say */ }
    },
};

// Oturum düştüğünde ne yapılacağını auth.js belirler
export function onUnauthorized(handler) {
    unauthorizedHandler = handler;
}

export function notifyUnauthorized() {
    tokenStore.clear();
    unauthorizedHandler();
}

export class ApiError extends Error {
    constructor(status, message) {
        super(message);
        this.status = status;
    }
}

function authHeaders() {
    const token = tokenStore.get();
    // Giriş yapılmamışsa sunucuya hiç gitmeden giriş ekranı gösterilir
    if (!token) {
        unauthorizedHandler();
        throw new ApiError(401, 'Giriş yapılmamış.');
    }
    return { Authorization: `Bearer ${token}` };
}

async function errorFrom(response) {
    const text = await response.text();
    let data = null;
    if (text) {
        try { data = JSON.parse(text); } catch { data = text; }
    }
    const message = response.status === 429
        ? 'Çok fazla deneme yapıldı. Lütfen bir dakika sonra tekrar deneyin.'
        : (data && data.message) || (typeof data === 'string' && data) || `Sunucu hatası (${response.status})`;
    return new ApiError(response.status, message);
}

// rawBody: JSON yerine olduğu gibi gönderilecek gövde (ör. resim). responseType: 'json' | 'blob'
async function request(path, { method = 'GET', body, rawBody, contentType, auth = true, responseType = 'json' } = {}) {
    const headers = auth ? authHeaders() : {};
    let payload;
    if (rawBody !== undefined) {
        payload = rawBody;
        if (contentType) headers['Content-Type'] = contentType;
    } else if (body !== undefined) {
        payload = JSON.stringify(body);
        headers['Content-Type'] = 'application/json';
    }

    const response = await fetch(path, { method, headers, body: payload });

    if (auth && response.status === 401) {
        notifyUnauthorized();
        throw new ApiError(401, 'Oturum süresi doldu, lütfen tekrar giriş yapın.');
    }
    if (!response.ok) throw await errorFrom(response);

    if (responseType === 'blob') return response.blob();

    const text = await response.text();
    if (!text) return null;
    try { return JSON.parse(text); } catch { return text; }
}

function queryString(params) {
    const search = new URLSearchParams();
    for (const [key, value] of Object.entries(params)) {
        if (value !== undefined && value !== null && value !== '') search.set(key, value);
    }
    const text = search.toString();
    return text ? `?${text}` : '';
}

// Sunucu alan adlarını camelCase gönderir; eski PascalCase yanıtlar da desteklenir
function normalizeUser(u) {
    return {
        FirstName: u.FirstName || u.firstName || '',
        LastName: u.LastName || u.lastName || '',
        CardUid: u.CardUid || u.cardUid || '',
        IsActive: (u.IsActive ?? u.isActive) !== false,
        ValidUntil: u.ValidUntil || u.validUntil || null,
        GroupId: u.GroupId ?? u.groupId ?? null,
        HasPhoto: (u.HasPhoto ?? u.hasPhoto) === true,
    };
}

const enc = encodeURIComponent;

export const api = {
    login: (username, pin) => request('/api/auth/login', { method: 'POST', body: { username, pin }, auth: false }),
    me: () => request('/api/auth/me'),
    changePin: (currentPin, newPin) => request('/api/auth/change-pin', { method: 'POST', body: { currentPin, newPin } }),

    // Loglar: { page, pageSize, search, status: 'granted'|'denied', from, to, cardUid, all }
    queryLogs: (params = {}) => request(`/api/logs/query${queryString(params)}`),
    getLogStats: () => request('/api/logs/stats'),
    clearLogs: () => request('/api/logs/clear', { method: 'POST' }),
    // Elle kayıt: { cardUid, time: "YYYY-MM-DDTHH:mm" (yerel), direction: 'In'|'Out'|'', note }
    addManualLog: (record) => request('/api/logs/manual', { method: 'POST', body: record }),
    updateLog: (logId, record) => request(`/api/logs/${enc(logId)}`, { method: 'PUT', body: record }),
    deleteLog: (logId) => request(`/api/logs/${enc(logId)}`, { method: 'DELETE' }),

    getUsers: async () => (await request('/api/users'))
        .map(normalizeUser)
        .filter((u) => u.CardUid.trim().length > 0),
    createUser: (user) => request('/api/users', { method: 'POST', body: user }),
    updateUser: (oldUid, user) => request(`/api/users/${enc(oldUid)}`, { method: 'PUT', body: user }),
    deleteUser: (uid) => request(`/api/users/${enc(uid)}`, { method: 'DELETE' }),

    getPhoto: (uid) => request(`/api/users/${enc(uid)}/photo`, { responseType: 'blob' }),
    uploadPhoto: (uid, blob) => request(`/api/users/${enc(uid)}/photo`, { method: 'PUT', rawBody: blob, contentType: blob.type || 'image/jpeg' }),
    deletePhoto: (uid) => request(`/api/users/${enc(uid)}/photo`, { method: 'DELETE' }),

    getGroups: () => request('/api/groups'),
    createGroup: (group) => request('/api/groups', { method: 'POST', body: group }),
    updateGroup: (id, group) => request(`/api/groups/${enc(id)}`, { method: 'PUT', body: group }),
    deleteGroup: (id) => request(`/api/groups/${enc(id)}`, { method: 'DELETE' }),

    getDevices: () => request('/api/devices'),
    createDevice: (device) => request('/api/devices', { method: 'POST', body: device }),
    updateDevice: (id, device) => request(`/api/devices/${enc(id)}`, { method: 'PUT', body: device }),
    regenerateDeviceKey: (id) => request(`/api/devices/${enc(id)}/regenerate-key`, { method: 'POST' }),
    deleteDevice: (id) => request(`/api/devices/${enc(id)}`, { method: 'DELETE' }),

    getHolidays: () => request('/api/holidays'),
    saveHoliday: (date, name) => request('/api/holidays', { method: 'POST', body: { date, name } }),
    deleteHoliday: (date) => request(`/api/holidays/${enc(date)}`, { method: 'DELETE' }),

    getNotificationStatus: () => request('/api/notifications/status'),
    sendTestNotification: () => request('/api/notifications/test', { method: 'POST' }),

    // from/to: "YYYY-MM-DD"
    getAttendance: (from, to) => request(`/api/reports/attendance${queryString({ from, to })}`),
    getPresent: () => request('/api/reports/present'),
    getToday: () => request('/api/reports/today'),
    downloadAttendanceExcel: (from, to) => request(`/api/reports/attendance.xlsx${queryString({ from, to })}`, { responseType: 'blob' }),
    getEmailStatus: () => request('/api/reports/email/status'),
    sendReportEmail: (from, to) => request('/api/reports/email', { method: 'POST', body: { from: from || null, to: to || null } }),

    getLeaveTypes: () => request('/api/leaves/types'),
    getLeaves: (params = {}) => request(`/api/leaves${queryString(params)}`),
    createLeave: (leave) => request('/api/leaves', { method: 'POST', body: leave }),
    updateLeave: (id, leave) => request(`/api/leaves/${enc(id)}`, { method: 'PUT', body: leave }),
    deleteLeave: (id) => request(`/api/leaves/${enc(id)}`, { method: 'DELETE' }),

    getAdmins: () => request('/api/admins'),
    createAdmin: (admin) => request('/api/admins', { method: 'POST', body: admin }),
    updateAdmin: (id, admin) => request(`/api/admins/${enc(id)}`, { method: 'PUT', body: admin }),
    deleteAdmin: (id) => request(`/api/admins/${enc(id)}`, { method: 'DELETE' }),

    getBackups: () => request('/api/backups'),
    createBackup: () => request('/api/backups', { method: 'POST' }),
    downloadBackup: (name) => request(`/api/backups/${enc(name)}`, { responseType: 'blob' }),
    restoreBackup: (name) => request(`/api/backups/${enc(name)}/restore`, { method: 'POST' }),

    getAudit: (page = 1, pageSize = 25) => request(`/api/audit${queryString({ page, pageSize })}`),
};

// Blob'u dosya olarak indirir
export function saveBlob(blob, fileName) {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}
