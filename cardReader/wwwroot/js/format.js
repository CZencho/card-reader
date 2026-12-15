// Tarih, metin ve dosya adı yardımcıları (tüm sayfalarda ortak)

const pad = (n) => String(n).padStart(2, '0');

// Sunucu saatleri UTC gönderir; tarayıcının saat dilimine göre gösterilir.
export function formatDateTime(value) {
    const d = new Date(value);
    return `${pad(d.getDate())}/${pad(d.getMonth() + 1)}/${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
}

// "YYYY-MM-DD" biçiminde yerel tarih anahtarı (gün karşılaştırmaları için)
export function localDateKey(value) {
    const d = value instanceof Date ? value : new Date(value);
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

// "GG/AA/YYYY" -> "YYYY-MM-DD"
export function parseTurkishDate(dateStr) {
    if (!dateStr || dateStr.length !== 10) return '';
    const parts = dateStr.split('/');
    if (parts.length === 3) return `${parts[2]}-${parts[1]}-${parts[0]}`;
    return '';
}

// HTML içine yazılan her kullanıcı verisi bundan geçer (XSS koruması)
export function escapeHtml(value) {
    return String(value ?? '').replace(/[&<>"']/g, (c) => ({
        '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
    }[c]));
}

const TR_MAP = { 'ı': 'i', 'ğ': 'g', 'ü': 'u', 'ş': 's', 'ö': 'o', 'ç': 'c', 'İ': 'I', 'Ğ': 'G', 'Ü': 'U', 'Ş': 'S', 'Ö': 'O', 'Ç': 'C' };

// "Ayşe Yılmaz" -> "Ayse_Yilmaz" (dosya adları için)
export function toAsciiFileName(text) {
    return String(text)
        .replace(/[ıİğĞüÜşŞöÖçÇ]/g, (c) => TR_MAP[c])
        .replace(/ /g, '_')
        .replace(/[^A-Za-z0-9_.-]/g, '');
}

// Sunucu saatini (UTC) yerel "SS:DD" olarak gösterir
export function formatTime(value) {
    const d = new Date(value);
    return `${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

// <input type="datetime-local"> değeri: yerel "YYYY-MM-DDTHH:mm"
export function toLocalInputValue(value) {
    const d = value instanceof Date ? value : new Date(value);
    return `${localDateKey(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

// "YYYY-MM-DD" -> "GG/AA/YYYY"
export function formatIsoDate(isoDate) {
    if (!isoDate) return '';
    const [y, m, d] = isoDate.split('-');
    return `${d}/${m}/${y}`;
}

// 510 -> "8 sa 30 dk"
export function formatDuration(totalMinutes) {
    const hours = Math.floor(totalMinutes / 60);
    const minutes = totalMinutes % 60;
    if (hours === 0) return `${minutes} dk`;
    return minutes === 0 ? `${hours} sa` : `${hours} sa ${minutes} dk`;
}
