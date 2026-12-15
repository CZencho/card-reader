// Canlı akış: sunucudaki /api/live (Server-Sent Events) uç noktasını dinler.
// EventSource başlık gönderemediği için akış fetch ile okunur; böylece token URL'de görünmez.
// Bağlantı koparsa birkaç saniye sonra yeniden bağlanır.
import { tokenStore, notifyUnauthorized } from './api.js';

const RETRY_MS = 3000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// onEvent: her geçişte { cardUid, userName, granted, reason, time, deviceName } ile çağrılır
// onStatus: bağlantı durumu değişince true/false ile çağrılır
export function subscribeLive(onEvent, onStatus = () => {}) {
    let stopped = false;
    let controller = null;

    async function run() {
        while (!stopped) {
            const token = tokenStore.get();
            if (!token) {
                await sleep(RETRY_MS);
                continue;
            }

            try {
                controller = new AbortController();
                const response = await fetch('/api/live', {
                    headers: { Authorization: `Bearer ${token}` },
                    signal: controller.signal,
                });

                if (response.status === 401) {
                    notifyUnauthorized();
                } else if (response.ok && response.body) {
                    onStatus(true);
                    await readStream(response.body, onEvent);
                }
            } catch {
                // Bağlantı hatası: aşağıda yeniden denenir
            }

            onStatus(false);
            if (!stopped) await sleep(RETRY_MS);
        }
    }

    run();
    return () => {
        stopped = true;
        if (controller) controller.abort();
    };
}

async function readStream(body, onEvent) {
    const reader = body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';

    for (;;) {
        const { value, done } = await reader.read();
        if (done) return;
        buffer += decoder.decode(value, { stream: true });

        let separator;
        while ((separator = buffer.indexOf('\n\n')) >= 0) {
            const block = buffer.slice(0, separator);
            buffer = buffer.slice(separator + 2);

            const data = block
                .split('\n')
                .filter((line) => line.startsWith('data:'))
                .map((line) => line.slice(5).trim())
                .join('\n');

            if (data) {
                try { onEvent(JSON.parse(data)); } catch { /* bozuk satır */ }
            }
        }
    }
}
