<p align="center"><img src="assets/logo.svg" width="88" alt=""></p>

# DeskOps

Windows masanızı bir kez kurun: bir iş için gereken programları birlikte açın, pencerelerini yerine koyun, klasörleri düzenli tutun. Hepsi tuşla ya da saatle çalışsın.

[English](README.md) | [Kullanım kılavuzu (İngilizce)](docs/USER_GUIDE.md) | [Mimari (İngilizce)](docs/ARCHITECTURE.md)

![Etkin kısayollar, profiller ve sıradaki işlerle masa ekranı](docs/screenshots/desk-light-tr.png)

## Neler yapar

- **Profiller** programları, dosyaları, klasörleri ve web sayfalarını sırayla, istenirse bekleyerek açar; ardından pencereleri yerleştirebilir.
- **Kısayollar** her programda geçerlidir. Profil, dosya kuralı ve düzen başlatır ya da etkin pencereyi taşır. Tuşlar başka bir programdaysa veya birleşim klavyenizdeki `@` gibi bir karakteri (AltGr) engelleyecekse DeskOps uyarır.
- **Dosya kuralları** dosyaları ada, türe, yaşa ve boyuta göre taşır, kopyalar, yeniden adlandırır ya da Geri Dönüşüm Kutusu'na atar. Önce bütün dosyaları gösteren bir önizleme gelir. Hiçbir dosyanın üzerine yazılmaz, çalıştırma geri alınabilir.
- **Zamanlamalar** her gün, belirli günlerde, birkaç dakikada bir, bir kez ya da DeskOps açılınca çalışır. Bilgisayar kapalıyken kaçan iş, seçiminize göre sonradan çalışır ya da kaçtı olarak yazılır.
- **Pencere düzenleri** yerleri ekranın oranı olarak saklar, bu yüzden başka çözünürlüğe de uyar. Çizim üzerinde fareyle ya da klavyeyle düzenlenir.

![Dosya kuralı önizlemesi, koyu tema](docs/screenshots/rule-dark-tr.png)

Türkçe ve İngilizce, açık ve koyu tema. Hesap yok, internet erişimi yok, veri toplama yok. Uygulama İngilizce açılır; dil **Settings > Language** bölümünden değişir.

## Kurulum

64 bit Windows 10 veya 11 ve [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) gerekir (Windows 11'de hazır gelir).

1. `DeskOps-1.0.0-win-x64.zip` dosyasını [sürümler sayfasından](https://github.com/zaferaltun05/desk-ops/releases) indirip açın ve `DeskOps.exe` programını başlatın. .NET paketin içindedir.
2. **Add examples** ile örnekleri ekleyin ya da kendi profilinizle başlayın.

Program imzalı değildir; Windows SmartScreen ilk açılışta sorabilir. Dosyayı `SHA256SUMS.txt` ile karşılaştırın. Verilerin programın yanında kalması için `DeskOps.exe` yanına `data` adlı bir klasör açın; yoksa veriler `%LOCALAPPDATA%\DeskOps` içindedir.

## Derleme

.NET 10 SDK gerekir.

```powershell
dotnet test
dotnet run --project src/DeskOps.App
node tests/window/smoke.mjs
./build.ps1
```

## Sınırlar

- Zamanlamalar ve kısayollar yalnızca DeskOps açıkken çalışır; bildirim alanında olması yeterlidir.
- Yönetici olarak çalışan programların pencereleri, DeskOps da yönetici olarak çalışmıyorsa taşınamaz.
- Geri Dönüşüm Kutusu'na atılan dosyalar DeskOps'tan değil, Windows'un kutusundan geri yüklenir.
- Birden çok ekran hesap testleriyle denendi, gerçek çok ekranlı donanımda denenmedi.

## Nasıl geliştirildi?

DeskOps, insan yönlendirmesiyle yapay zekâ kodlama ajanları (Claude Code ve Antigravity) kullanılarak geliştirildi. Kodu, yazmayan bir ajan ayrıca denetledi; bkz. [docs/REVIEW.md](docs/REVIEW.md).

## Lisans

[MIT](LICENSE). Başkalarına ait bileşenler: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
