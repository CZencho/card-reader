// Geçiş kayıtlarını Excel uyumlu CSV olarak indirir (noktalı virgül ayraçlı, UTF-8 BOM'lu)
import { formatDateTime } from './format.js';

function csvCell(value) {
    let text = String(value ?? '');
    // Excel'in hücreyi formül olarak çalıştırmasını engeller
    if (/^[=+\-@]/.test(text)) text = `'${text}`;
    if (/[;"\n\r]/.test(text)) text = `"${text.replace(/"/g, '""')}"`;
    return text;
}

export function downloadLogsCsv(logs, fileName) {
    let content = '﻿UID;Kullanici;Tarih;Durum\n';
    for (const l of logs) {
        content += [l.cardUid, l.userName, formatDateTime(l.accessTime), l.reason].map(csvCell).join(';') + '\n';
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
