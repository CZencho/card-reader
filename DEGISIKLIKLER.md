# Değişiklikler

## Sürüm 6: Yöneticiler, elle kayıt, izinler, devamsızlık, Excel ve e-posta, kalıcı çevrimdışı kuyruk

**Giriş değişti:** Panel artık kullanıcı adı da soruyor. Mevcut şifre korunur ve **admin** kullanıcısına taşınır; ilk girişte kullanıcı adı `admin`, şifre eskisiyle aynı.

**Birden fazla yönetici**
- *Ayarlar → Yöneticiler:* yönetici ekleme, rol değiştirme, pasife alma, şifre sıfırlama, silme.
- Roller: *Admin* (her şey) ve *Viewer* (yalnızca görüntüleme; ör. muhasebe). Viewer için panelde düzenleme düğmeleri gizlenir, sunucu da yazma isteklerini 403 ile reddeder.
- Şifresi, rolü veya durumu değişen yöneticinin açık oturumları hemen kapanır. Son aktif Admin silinemez veya pasife alınamaz.
- İşlem geçmişinde *Kim* sütunu var.

**Elle kayıt**
- Kişi penceresinden unutulan giriş/çıkış eklenir; yanlış kayıt düzeltilir veya silinir. Not yazılabilir.
- Elle kayıtlar listede "elle" etiketiyle görünür, kimin eklediği saklanır ve işlem geçmişine düşer.

**İzinler ve devamsızlık**
- Yeni *İzinler* sayfası: yıllık izin, rapor, mazeret izni, ücretsiz izin, görevli, diğer.
- Puantaj artık gelmeyenleri, izinlileri ve çıkışı eksik olanları da gösteriyor. Özet tabloda *Geç, İzinli, Gelmedi, Eksik Çıkış* sütunları var.
- Puantaj sayfasında *Bugün* paneli. Eksik çıkışa *Çıkış ekle* ile tek tıkla elle çıkış kaydı girilir.
- Grubu olmayanların çalışma günleri: `Attendance:WorkDays` (varsayılan Pazartesi–Cuma).

**Excel ve e-posta**
- Puantaj Excel olarak indiriliyor: *Özet* ve *Günlük* sayfaları, renkli durumlar.
- İsteğe bağlı aylık e-posta: geçen ayın Excel raporu her ayın belirlenen gününde gönderilir. Ayarlar `Email` bölümünde; şifreyi ortam değişkeniyle ver (`Email__Password`).

**Firmware (yeniden yüklenmeli)**
- Çevrimdışı kuyruk kalıcı belleğe yazılıyor; elektrik kesilince kaybolmuyor (en fazla 100 kayıt).
- Cihaz saatini sunucudan alıyor; çevrimdışı kayıtlar gerçek okutma saatiyle gönderiliyor. Saat hiç alınamadan yeniden başlatılmış bir cihazın kaydı "saat belirsiz" notuyla yazılıyor.
- Eski firmware çalışmaya devam eder; sunucu eski `ageSeconds` biçimini de kabul ediyor.

## Sürüm 5: Cihazlar, gruplar, canlı panel, çevrimdışı mod

Bu sürümde hem sunucu hem firmware değişiyor. Firmware'in yeni yeri: `cardReader/ESP-32/KartOkuyucu/KartOkuyucu.ino`.

**Güvenlik ve cihazlar**
- Her okuyucu panelden (*Cihazlar*) eklenir ve kendi anahtarını alır. Anahtar cihazın kurulum sayfasına girilir, her istekte `X-Device-Key` başlığıyla gönderilir. Sunucuda yalnızca özeti tutulur.
- Geçiş dönemi için anahtarsız istekler varsayılan olarak hâlâ kabul edilir. Tüm cihazlara anahtar girdikten sonra `Devices:RequireKey = true` yap.
- Yanlış anahtarla gelen istek her zaman reddedilir (401) ve loga yazılmaz.

**Kapılar, yönler, gruplar**
- Cihazlara kapı adı ve yön (giriş / çıkış / ikisi) verilir. Loglarda hangi cihazdan okutulduğu görünür.
- *Gruplar* sayfası: gruba özel mesai saatleri, çalışma günleri ve girilebilecek kapılar. Kullanıcının grubu *Denetim* sayfasından seçilir.
- Yeni kurallar: *Kapı Yetkisi Yok* ve anti-passback (*Zaten İçeride / Zaten Dışarıda*). Anti-passback varsayılan olarak kapalı (`Access:AntiPassback`).
- Puantaj, ayrı giriş-çıkış okuyucusu varsa giriş için ilk giriş, çıkış için son çıkış okutmasını kullanır. Grubu olanlarda grubun saatleri esas alınır. Puantaj sayfasında *Şu An İçeride* listesi var.

**Panel**
- Loglar sunucu tarafında sayfalanıyor ve filtreleniyor. Panel artık 3 saniyede bir tüm tabloyu çekmiyor.
- Canlı akış: yeni geçişler *Kayıtlar* sayfasına anında düşüyor, kayıtsız kartlar *Denetim* formuna anında geliyor. Menüde "● Canlı" göstergesi var. Bağlantı koparsa panel 30 saniyede bir yenilemeye geçiyor.
- Fotoğraflar sunucuda (veritabanında) saklanıyor; her bilgisayardan görünüyor ve yedeklere giriyor. Yüklenirken 512 piksele küçültülüyor. Tarayıcıda kalmış eski fotoğraflar, kişi açıldığında otomatik olarak sunucuya taşınıyor.
- *Ayarlar* sayfası: elle yedek alma, yedek indirme, yedekten geri yükleme ve işlem geçmişi. Geri yüklemede önce mevcut durumun yedeği alınıyor; yönetici şifresi değişmiyor.

**Firmware**
- Firmware tek dosyadan modüllere ayrıldı (`Ayarlar.h`, `Geribildirim.h`, `KurulumPortali.h`, `SunucuIstemcisi.h`, `CevrimdisiMod.h`).
- Kurulum sayfasına *Cihaz anahtarı* alanı eklendi.
- Buzzer: onayda bir kısa bip, retde üç bip (GPIO 25, aktif buzzer). İsteğe bağlı 16x2 I2C LCD: kişinin adı veya ret nedeni (`EKRAN_VAR 1`).
- Çevrimdışı mod: sunucuya ulaşılamazsa son indirilen yetkili kart listesine göre karar verilir; kararlar bağlantı gelince gönderilir.
- Sunucu 3 saniyede cevap vermezse çevrimdışı karar verilir (önceden süre sınırı yoktu).

**Veritabanı:** `Devices`, `Groups`, `UserPhotos`, `AuditLogs` tabloları ile `Users.GroupId`, `AccessLogs.DeviceId`, `AccessLogs.Direction` sütunları ilk açılışta otomatik ekleniyor.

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
