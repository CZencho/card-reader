// Giriş ekranı, çıkış ve şifre değiştirme (her iki sayfada aynı HTML kimlikleri kullanılır)
import { api, tokenStore, onUnauthorized } from './api.js';

const $ = (id) => document.getElementById(id);

// Eski sürümün tarayıcıda bıraktığı anahtarlar (şifre artık sunucuda tutuluyor)
function removeLegacyKeys() {
    try {
        localStorage.removeItem('adminGirisYapildi');
        localStorage.removeItem('adminPin');
    } catch { /* yok say */ }
}

// onAuthenticated: her başarılı girişte çağrılır (sayfa verilerini yükler)
export function initAuth({ onAuthenticated }) {
    removeLegacyKeys();

    const overlay = $('loginOverlay');
    const pinInput = $('pinInput');
    const pinError = $('pinError');

    const showLogin = () => {
        // Arka plandaki yenileme tekrar tekrar çağırabilir; yazılan şifre silinmesin
        if (overlay.style.display === 'flex') return;
        overlay.style.display = 'flex';
        pinInput.value = '';
        pinInput.focus();
    };

    const enter = () => {
        overlay.style.display = 'none';
        pinError.style.display = 'none';
        onAuthenticated();
    };

    onUnauthorized(showLogin);

    async function submitLogin() {
        pinError.style.display = 'none';
        try {
            const result = await api.login(pinInput.value);
            tokenStore.set(result.token);
            enter();
        } catch (err) {
            pinError.textContent = err.status === 429 ? err.message : 'Hatalı şifre!';
            pinError.style.display = 'block';
        }
    }

    $('loginButton').addEventListener('click', submitLogin);
    pinInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') submitLogin(); });

    $('logoutLink').addEventListener('click', (e) => {
        e.preventDefault();
        if (confirm('Sistemden çıkış yapmak istiyor musun?')) {
            tokenStore.clear();
            location.reload();
        }
    });

    initPinChange();

    if (tokenStore.get()) enter(); else showLogin();
}

function initPinChange() {
    const modal = $('pinChangeModal');
    const oldInput = $('oldPinInput');
    const newInput = $('newPinInput');
    const confirmInput = $('newPinConfirmInput');

    $('changePinLink').addEventListener('click', (e) => {
        e.preventDefault();
        oldInput.value = '';
        newInput.value = '';
        confirmInput.value = '';
        modal.style.display = 'flex';
    });

    $('closePinModalBtn').addEventListener('click', () => { modal.style.display = 'none'; });

    $('savePinBtn').addEventListener('click', async () => {
        const newPin = newInput.value;

        if (!newPin || newPin.trim().length < 4) {
            alert('Hata: Yeni şifre en az 4 karakter olmalıdır!');
            return;
        }
        if (newPin !== confirmInput.value) {
            alert('Hata: Yeni şifreler birbiriyle uyuşmuyor!');
            return;
        }

        try {
            const result = await api.changePin(oldInput.value, newPin);
            tokenStore.set(result.token);
            alert('Başarılı: Yönetici şifreniz başarıyla güncellendi!');
            modal.style.display = 'none';
        } catch (err) {
            if (err.status !== 401) alert(err.message);
        }
    });
}
