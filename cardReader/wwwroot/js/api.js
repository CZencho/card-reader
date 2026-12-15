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

export class ApiError extends Error {
    constructor(status, message) {
        super(message);
        this.status = status;
    }
}

async function request(path, { method = 'GET', body, auth = true } = {}) {
    const headers = {};
    if (body !== undefined) headers['Content-Type'] = 'application/json';

    const token = tokenStore.get();
    if (auth) {
        // Giriş yapılmamışsa sunucuya hiç gitmeden giriş ekranı gösterilir
        if (!token) {
            unauthorizedHandler();
            throw new ApiError(401, 'Giriş yapılmamış.');
        }
        headers['Authorization'] = `Bearer ${token}`;
    }

    const response = await fetch(path, {
        method,
        headers,
        body: body !== undefined ? JSON.stringify(body) : undefined,
    });

    if (auth && response.status === 401) {
        tokenStore.clear();
        unauthorizedHandler();
        throw new ApiError(401, 'Oturum süresi doldu, lütfen tekrar giriş yapın.');
    }

    const text = await response.text();
    let data = null;
    if (text) {
        try { data = JSON.parse(text); } catch { data = text; }
    }

    if (!response.ok) {
        const message = response.status === 429
            ? 'Çok fazla deneme yapıldı. Lütfen bir dakika sonra tekrar deneyin.'
            : (data && data.message) || (typeof data === 'string' && data) || `Sunucu hatası (${response.status})`;
        throw new ApiError(response.status, message);
    }

    return data;
}

// Sunucu alan adlarını camelCase gönderir; eski PascalCase yanıtlar da desteklenir
function normalizeUser(u) {
    return {
        FirstName: u.FirstName || u.firstName || '',
        LastName: u.LastName || u.lastName || '',
        CardUid: u.CardUid || u.cardUid || '',
        IsActive: (u.IsActive ?? u.isActive) !== false,
        ValidUntil: u.ValidUntil || u.validUntil || null,
    };
}

export const api = {
    login: (pin) => request('/api/auth/login', { method: 'POST', body: { pin }, auth: false }),
    changePin: (currentPin, newPin) => request('/api/auth/change-pin', { method: 'POST', body: { currentPin, newPin } }),

    getLogs: () => request('/api/logs'),
    clearLogs: () => request('/api/logs/clear', { method: 'POST' }),

    getUsers: async () => (await request('/api/users'))
        .map(normalizeUser)
        .filter((u) => u.CardUid.trim().length > 0),
    createUser: (user) => request('/api/users', { method: 'POST', body: user }),
    updateUser: (oldUid, user) => request(`/api/users/${encodeURIComponent(oldUid)}`, { method: 'PUT', body: user }),
    deleteUser: (uid) => request(`/api/users/${encodeURIComponent(uid)}`, { method: 'DELETE' }),

    getHolidays: () => request('/api/holidays'),
    saveHoliday: (date, name) => request('/api/holidays', { method: 'POST', body: { date, name } }),
    deleteHoliday: (date) => request(`/api/holidays/${encodeURIComponent(date)}`, { method: 'DELETE' }),

    getNotificationStatus: () => request('/api/notifications/status'),
    sendTestNotification: () => request('/api/notifications/test', { method: 'POST' }),

    // from/to: "YYYY-MM-DD"
    getAttendance: (from, to) => request(`/api/reports/attendance?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
};
