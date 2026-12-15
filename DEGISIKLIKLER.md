# Değişiklikler

## Sürüm 4: Wi-Fi kurulum sayfası (firmware)

Bu sürümde ESP32 firmware'i değişiyor; cihaza bir kez yeniden yüklenmesi gerekiyor. Sunucu tarafında değişiklik yok, cihaz API sözleşmesi aynı.

- Wi-Fi adı, şifresi ve sunucu adresi koddan çıkarıldı. Artık cihazın kendi kurulum sayfasından giriliyor ve kalıcı hafızada saklanıyor.
- Cihaz kayıtlı ağa bağlanamazsa **KartOkuyucu-Kurulum** ağını açıyor; iki LED birlikte yanıyor. Kurulum adımları README'de.
- BOOT butonu 3 saniye basılı tutulunca kurulum sayfası her zaman açılabiliyor.
- Kurulum ağı şifresi kurulum sayfasından değiştirilebiliyor (varsayılan `kartokuyucu`).
- Kurulum sayfasındaki kablosuz firmware yükleme (OTA) menüsü güvenlik için kapatıldı.
- Yeni kütüphane: `WiFiManager` (tzapu).
- **İlk yüklemeden sonra** cihaz eski hotspot bilgilerini bilmediği için kurulum ağını açacak; ağı bir kez seçmen gerekiyor.

## Sürüm 3: Yeni özellikler

ESP32 firmware'i yine değişmedi. Yeni ret nedenleri cihaza `message` alanında gider; cihaz yalnızca `granted` alanına baktığı için kırmızı LED yanar.

- **Pasif kart:** Denetim sayfasındaki *Aktif* kutusu kaldırılınca kart *Pasif Kart* nedeniyle reddedilir. Kişi silinmediği için geçmiş kayıtları korunur. Kayıp kartlar için kullanılır.
- **Son geçerlilik günü:** Misafir ve stajyer kartları için. Belirtilen gün dahil geçerlidir, ertesi gün *Süresi Dolmuş* olarak reddedilir.
- **Tatil günleri:** *Ayarlar* sayfasından eklenir. O gün kayıtlı kartlar *Tatil Günü* olarak reddedilir. Kural, Holidays modülüyle birlikte gelir.
- **Puantaj raporu:** *Puantaj* sayfasında kişi başına günlük ilk giriş, son okutma, süre ve geç kalma gösterilir; kişi bazında özet ve CSV de var. Gece yarısını aşan mesailerde gece okutmaları önceki güne yazılır. Geç kalma toleransı `Attendance:LateToleranceMinutes` (varsayılan 15 dk).
- **Telegram bildirimi:** Reddedilen geçişlerde mesaj gönderir. Varsayılan olarak kapalıdır; kurulum README'de anlatılıyor. Aynı kart aynı nedenle 5 dakika içinde tekrar okutulursa tek mesaj atılır. Telegram'a ulaşılamazsa cihazın cevabı etkilenmez.
- **Olay altyapısı:** Her karar `AccessDecidedEvent` olarak arka planda dağıtılır. Yeni tepkiler (e-posta, webhook vb.) `IAccessEventHandler` yazılarak eklenir.
- **Ortak panel iskeleti:** Menü, giriş ekranı ve şifre penceresi artık tek yerden (`js/shell.js`, `css/common.css`) geliyor. Menüye Puantaj ve Ayarlar eklendi.
- **Veritabanı:** `Users` tablosuna `IsActive` ve `ValidUntil` sütunları, ayrıca `Holidays` tablosu ilk açılışta otomatik ekleniyor. Mevcut kullanıcılar aktif ve süresiz kalıyor.

## Sürüm 2: Modüler yapı ve temel düzeltmeler

Bu güncelleme sunucu ve paneli kapsar. **ESP32 firmware'i değişmedi.** Cihazın kullandığı `POST /api/access` adresi, `{ "CardUID": "..." }` isteği, `{ "granted": ..., "message": ... }` cevabı ve 5000 portu aynı.

### İlk çalıştırmadan önce bilmen gerekenler

1. **Panel şifresi artık sunucuda tutuluyor.** Eski şifre tarayıcıda (`localStorage`) durduğu için taşınamadı. İlk girişte varsayılan **1234** ile gir, ardından "Şifre Değiştir"den yenisini belirle.
2. **Tarayıcıda Ctrl+F5 yap.** Eski sayfa önbellekte kaldıysa saatler 3 saat kaymış görünebilir.
3. **`bin/`, `obj/` ve `publish/` klasörleri arşive eklenmedi.** Eski `publish` klasöründe eski panel vardı. Yeniden yayınlamak için: `dotnet publish cardReader -c Release -o publish`
4. **Yedek klasöründe en yeni 30 yedek tutulur**, daha eskileri silinir. Bu sayıyı `Backup:RetentionCount` ile değiştirebilirsin (`0` = hiçbirini silme).

### Ne değişti

**Davranışı değiştirmeyenler**
- `Program.cs` özellik modüllerine bölündü. SQL sorguları aynı; sadece repository sınıflarına taşındı.
- Geçiş kararı bir kural zinciri olarak çalışıyor: önce `CardRegisteredRule` ("Yetkisiz Kart"), sonra `WorkingHoursRule` ("Mesai Dışı"). Mesajlar ve sıralama eskisiyle aynı.
- Mesai saatleri `appsettings.json` → `Access` bölümüne taşındı. Varsayılanlar eskisiyle aynı: 10:00–04:00.
- Panelin iki sayfasında tekrar eden kod (giriş, şifre, kullanıcı penceresi, CSV, tarih biçimi) ortak modüllere alındı. Görünüm değişmedi.

**Bilerek değiştirilenler (hata düzeltmeleri)**
- **Yönetim API'si kilitlendi.** `/api/users` ve `/api/logs` uç noktaları giriş yapılmadan kullanılamıyor (401). `/api/access` cihaz için açık kaldı.
- **Şifre sunucuda tuzlu PBKDF2 özeti olarak saklanıyor.** Giriş denemeleri IP başına dakikada 10 ile sınırlı. Şifre değişince diğer tarayıcılardaki oturumlar kapanıyor.
- **Log nedeni karar anında kaydediliyor.** Kullanıcı sonradan silinse de bir "Mesai Dışı" kaydı "Yetkisiz Kart"a dönüşmüyor. Kart başka birine verilirse eski kayıtlar yeni sahibin adıyla görünmüyor. Bunun için `AccessLogs` tablosuna `Reason` ve `UserId` sütunları ekleniyor; mevcut kayıtlar silinmiyor, eski satırlar önceki hesaplamayla gösterilmeye devam ediyor.
- **Saatler UTC olarak gönderiliyor**, panel tarayıcının saat dilimine çeviriyor. Elle eklenen `+3` kaldırıldı.
- **XSS açığı kapatıldı.** İsimler artık HTML olarak çalıştırılmıyor, düz metin olarak gösteriliyor.
- **Yedekleme `VACUUM INTO` ile yapılıyor.** Açık veritabanında bile tutarlı bir kopya alınıyor.
- **`appsettings.json` gerçekten okunuyor.** Dosya `Web-API/` klasöründe durduğu için önceden okunmuyor olabilirdi; artık açıkça yükleniyor. Okunamazsa da yine `CardReaderDb.sqlite` kullanılıyor.
- **Kart UID'si boş olan istekler 400 alıyor** ve loga yazılmıyor.
- **`DELETE /api/users/{uid}` eklendi.** Eski `POST /api/users/delete` de çalışmaya devam ediyor.
- **Takvim kütüphanesi yüklenemezse sayfa çökmüyor.** İnternet yokken tarih alanına GG/AA/YYYY elle yazılabiliyor.
- **Panelde sunucu hataları artık kullanıcıya gösteriliyor.** Örneğin "Güncellendi!" mesajı yalnızca güncelleme gerçekten başarılı olunca çıkıyor.

### Şifreyi unutursan

Veritabanındaki `Settings` tablosundan `AdminPinHash` satırını sil ve uygulamayı yeniden başlat. Şifre `InitialPin` değerine (1234) döner.
