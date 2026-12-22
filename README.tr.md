# SesameDPI

**Sağlayıcının trafiğini okuyarak engellediği siteleri açar. Gerçek bir arayüzü var, sürücü ve yönetici izni istemez.**

[English](README.md) · [İndir](https://github.com/z00mggwp/sesame-dpi/releases/latest/download/SesameDPI.exe) (tek dosya, yaklaşık 130 KB, Windows 10 ve 11)

![Kapı açık: altın ışıklı taş bir kapı ve her bağlantının uygulaması ile yöntemi](docs/tr-open.png)

GoodbyeDPI ve zapret çok iyi, ama sürücü, siyah pencere ve deneyerek bulman gereken ayarlar ister. SesameDPI denemeyi senin yerine yapar.

- **Yöntemi kendi bulur.** Bağlantı kesilirse hemen yeni bir bağlantıda sıradaki yöntemi dener, tarayıcın bunu fark etmez. Çalışanı her site için hatırlar.
- **Her şey ya da yalnızca seçtiklerin.** Site seç, uygulama seç, ikisini de seç. Discord, YouTube, Roblox, Wattpad ve başkaları için hazır listeler var. İstisnalara hiç dokunulmaz.
- **Hangi uygulamanın neyi açtığını** ve hangi yöntemin kullanıldığını gösterir.
- **Şifreli DNS** içinde gelir (Cloudflare, Google veya DNS.SB).
- **Bir siteyi her yöntemle dener** ve sorunu tek cümleyle söyler.
- **Arkasında iz bırakmaz.** Kapıyı kapatınca, hatta program zorla kapatılınca bile Windows vekil ayarı eski hâline döner.

## Kullanım

1. [`SesameDPI.exe`](https://github.com/z00mggwp/sesame-dpi/releases/latest/download/SesameDPI.exe) dosyasını indir ve aç. Dosya imzalı değil, Windows sorabilir: *Ek bilgi*, sonra *Yine de çalıştır*.
2. Kapıya tıkla.

Pencereyi kapatınca saatin yanında çalışmaya devam eder. Windows vekil ayarına bakmayan uygulamaları *Siteler ve uygulamalar* sayfasındaki düğmeyle başlatabilir ya da uygulamada `127.0.0.1:8881` (HTTP veya SOCKS5) ayarlayabilirsin.

## Neyi yapamaz

- **VPN değildir.** Adresin görünür kalır.
- **Adresinden** engellenen siteleri ve bütün parçaları yeniden birleştiren sağlayıcıları açamaz. Sonsuza dek yüklemek yerine bunu söyler.
- **UDP buradan geçmez.** Discord sesli sohbeti ve çoğu oyun UDP kullanır. Onlar için GoodbyeDPI veya zapret gibi sürücülü bir program gerekir.

Taklit engelleyicilere karşı test edildi, senin sağlayıcında denenmedi. Çalışmazsa [test sayfasının sonucunu yaz](https://github.com/z00mggwp/sesame-dpi/issues/new/choose).

Neyi açabileceğini yaşadığın yerin kanunları belirler.
