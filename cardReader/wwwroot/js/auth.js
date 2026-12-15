// Giriş ekranı, çıkış ve şifre değiştirme (her iki sayfada aynı HTML kimlikleri kullanılır)
import { api, tokenStore, onUnauthorized } from './api.js';
import { setCurrentUser } from './shell.js';

const $ = (id) => document.getElementById(id);
const LAST_USER_KEY = 'cardReaderUser';

let currentUser = null;

// Giriş yapan yönetici: { username, displayName, role } (giriş yapılmadıysa null)
export function getCurrentUser() {
    return currentUser;
}

export function isViewer() {
    return currentUser?.role === 'Viewer';
}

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
    const usernameInput = $('usernameInput');
    const pinInput = $('pinInput');
    const pinError = $('pinError');
    try { usernameInput.value = localStorage.getItem(LAST_USER_KEY) || 'admin'; } catch { usernameInput.value = 'admin'; }

    const showLogin = () => {
        // Arka plandaki yenileme tekrar tekrar çağırabilir; yazılan şifre silinmesin
        if (overlay.style.display === 'flex') return;
        overlay.style.display = 'flex';
        pinInput.value = '';
        pinInput.focus();
    };

    const enter = async () => {
        overlay.style.display = 'none';
        pinError.style.display = 'none';
        try {
            currentUser = await api.me();
            setCurrentUser(currentUser);
        } catch {
            return; // token geçersizse giriş ekranı açılır
        }
        onAuthenticated();
    };

    onUnauthorized(showLogin);

    async function submitLogin() {
        pinError.style.display = 'none';
        try {
            const username = usernameInput.value.trim() || 'admin';
            const result = await api.login(username, pinInput.value);
            tokenStore.set(result.token);
            try { localStorage.setItem(LAST_USER_KEY, username); } catch { /* yok say */ }
            enter();
        } catch (err) {
            pinError.textContent = err.status === 429 ? err.message : 'Hatalı kullanıcı adı veya şifre!';
            pinError.style.display = 'block';
        }
    }

    $('loginButton').addEventListener('click', submitLogin);
    pinInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') submitLogin(); });
    usernameInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') pinInput.focus(); });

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
