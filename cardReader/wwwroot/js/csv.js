// Excel uyumlu CSV indirme (noktalı virgül ayraçlı, UTF-8 BOM'lu)
import { formatDateTime } from './format.js';

const BOM = String.fromCharCode(0xFEFF);

function csvCell(value) {
    let text = String(value ?? '');
    // Excel'in hücreyi formül olarak çalıştırmasını engeller
    if (/^[=+\-@]/.test(text)) text = `'${text}`;
    if (/[;"\n\r]/.test(text)) text = `"${text.replace(/"/g, '""')}"`;
    return text;
}

// headers: sütun başlıkları, rows: her biri bir dizi olan satırlar
export function downloadCsv(headers, rows, fileName) {
    let content = BOM + headers.map(csvCell).join(';') + '\n';
    for (const row of rows) {
        content += row.map(csvCell).join(';') + '\n';
    }

    const blob = new Blob([content], { type: 'text/csv;charset=utf-8;' });
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

// Geçiş kayıtları
export function downloadLogsCsv(logs, fileName) {
    downloadCsv(
        ['UID', 'Kullanici', 'Tarih', 'Durum'],
        logs.map((l) => [l.cardUid, l.userName, formatDateTime(l.accessTime), l.reason]),
        fileName,
    );
}
