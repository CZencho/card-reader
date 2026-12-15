// Sayfa iskeleti: üst menü, giriş ekranı ve şifre değiştirme penceresi.
// Tüm sayfalar aynı iskeleti buradan alır; yeni sayfa eklemek için PAGES listesine bir satır eklenir.

const PAGES = [
    { href: 'index.html', title: 'Kayıtlar' },
    { href: 'users.html', title: 'Denetim' },
    { href: 'reports.html', title: 'Puantaj' },
    { href: 'groups.html', title: 'Gruplar' },
    { href: 'devices.html', title: 'Cihazlar' },
    { href: 'settings.html', title: 'Ayarlar' },
];

const LOGIN_HTML = `
    <div id="loginOverlay">
        <div class="login-box">
            <h2 style="margin-top:0; color:#333;">Sistem Girişi</h2>
            <p style="color:#666; font-size:14px;">Panele erişmek için şifreyi giriniz.</p>
            <input type="password" id="pinInput" placeholder="****">
            <button id="loginButton">Giriş Yap</button>
            <p id="pinError" style="color:red; font-size:14px; display:none;">Hatalı şifre!</p>
        </div>
    </div>`;

const PIN_MODAL_HTML = `
    <div id="pinChangeModal" class="modal-overlay">
        <div class="modal-content" style="max-width: 400px; text-align: center;">
            <div class="modal-header">
                <h3>Yönetici Şifresini Değiştir</h3>
                <button class="close-modal" id="closePinModalBtn">X</button>
            </div>
            <div style="display: flex; flex-direction: column; gap: 10px; margin-top: 15px;">
                <input type="password" id="oldPinInput" placeholder="Mevcut Şifre" style="width: auto; padding: 10px; text-align: center; font-size: 16px; border: 1px solid #ccc; border-radius: 4px;">
                <input type="password" id="newPinInput" placeholder="Yeni Şifre" style="width: auto; padding: 10px; text-align: center; font-size: 16px; border: 1px solid #ccc; border-radius: 4px;">
                <input type="password" id="newPinConfirmInput" placeholder="Yeni Şifre (Tekrar)" style="width: auto; padding: 10px; text-align: center; font-size: 16px; border: 1px solid #ccc; border-radius: 4px;">
                <button id="savePinBtn" style="background: #28a745; color: white; padding: 10px; font-size: 16px; margin-top: 5px; border: none; border-radius: 4px; cursor: pointer; font-weight: bold;">Şifreyi Güncelle</button>
            </div>
        </div>
    </div>`;

function navHtml(activeHref) {
    const links = PAGES
        .map((p) => `<a href="${p.href}"${p.href === activeHref ? ' class="active"' : ''}>${p.title}</a>`)
        .join('\n        ');
    return `
    <nav>
        ${links}
        <a href="#" id="logoutLink" class="nav-action nav-logout">Çıkış Yap</a>
        <a href="#" id="changePinLink" class="nav-action nav-pin">Şifre Değiştir</a>
        <span id="liveStatus" class="live-status" title="Canlı akış bağlantısı" hidden>● Canlı</span>
    </nav>`;
}

// activeHref: menüde vurgulanacak sayfa (ör. 'index.html')
export function renderShell(activeHref) {
    document.body.insertAdjacentHTML('afterbegin', LOGIN_HTML + navHtml(activeHref));
    document.body.insertAdjacentHTML('beforeend', PIN_MODAL_HTML);
}

// Menüdeki canlı akış göstergesi (yalnızca canlı akış kullanan sayfalarda görünür)
export function setLiveStatus(connected) {
    const badge = document.getElementById('liveStatus');
    if (!badge) return;
    badge.hidden = false;
    badge.classList.toggle('connected', connected);
    badge.textContent = connected ? '● Canlı' : '○ Bağlanıyor';
}
