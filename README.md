# DeskFence

Masaüstü simgelerini yarı saydam kutularda (fence) düzenleyen, hafif ve bağımsız bir Windows uygulaması. C# / .NET 8 / WPF.

> DeskFence **Explorer'a DLL enjekte etmez ve kabuğa kanca atmaz.** Tamamen kendi işleminde çalışır; yalnızca Windows'un genel API'lerini kullanır. Explorer çökse ya da yeniden başlasa bile DeskFence etkilenmez, toparlanır.

## Özellikler

**Kutular ve sekmeler**
- Birden çok kutu, sürükle-bırak ile simge taşıma ve sıralama, kutular arası taşıma
- **Sekmeli kutular:** aynı kutuya birden fazla normal sekme veya Klasör Portalı sekmesi ekleme (`+`), kutuyu başka kutunun başlığına sürükleyip birleştirme, sekmeleri sıralama veya dışarı sürükleyip ayrı kutu olarak çıkarma
- **Görünüm düzeni & arama:** Izgara (32/48/64 px simge boyutu) veya kompakt **Liste görünümü**; kutu/portal içi anlık arama ve filtreleme (**`Ctrl + F`**)
- Akrilik / bulanık / saydam koyu arka plan, köşe biçimi (Yuvarlak / Hafif / Keskin), başlık çubuğu görünürlüğü ve hizalaması, **duvar kağıdından renk örnekleme** ve özel `#Hex` renk
- Görünürlük modları: Normal, **Üzerine gelince göster** ve **Bukalemun** (duvar kağıdına karışma)
- **Gizlilik Modu:** ekran paylaşımı/yayın sırasında tüm kutuları veya seçili kutuyu bulanıklaştırma
- Başlığa çift tıkla katla (roll-up), üstüne gelince geçici aç, isteğe bağlı ekran üst kenarında otomatik katlama
- Kilitleme ve Grid snap: ekran kenarlarına ve diğer kutulara manyetik yapışma (**Alt** basılıyken kapalı)

**Masaüstü ve sayfalar**
- Boş masaüstüne çift tıkla tüm kutuları gizle / göster (Quick-Hide) + kutu bazlı **Hızlı Gizlemeden Hariç Tut**
- **Peek:** kısayol (varsayılan `` Alt+` ``) veya tepsi simgesine tek tıkla tüm kutuları açık pencerelerin üstüne anlık getir
- **Çizerek kutu oluşturma:** boş masaüstünde sağ tıkla (veya Alt+sol tıkla) dikdörtgen sürükleyip yeni kutu ya da klasör portalı aç
- **Masaüstü sayfaları:** birden fazla sayfa oluşturma, `Alt + Sol/Sağ Ok` veya `Alt + Fare Tekerleği` ile kaydırmalı geçiş ve alt ortada sayfa göstergesi (`● ○ ○`)
- İsteğe bağlı: Windows'un kendi masaüstü simgelerini gizle
- Masaüstüne eklenen yeni dosyalar otomatik olarak bir kutuya yerleşir

**Klasör portalları**
- Herhangi bir klasörü canlı bir kutu olarak göster (FileSystemWatcher)
- Alt klasörlere kutunun içinde gir, **Geri** düğmesi / Backspace / Alt+Sol ile dön

**Sıralama kuralları**
- Uzantıya (`.pdf, .docx`), türe (Klasörler, Kısayollar, Görseller…) veya ad içindeki kelimeye göre
- Yeni dosyalar kurallara göre doğru kutuya gider; "Kuralları Şimdi Uygula" ile toplu düzenleme

**Dosya menüsü**
- Aç, Klasörde Göster, Kopyala, satır içi Yeniden Adlandır (F2), Geri Dönüşüm Kutusu'na Taşı, Özellikler

**Sistem tepsisi**
- Yeni Kutu, Yeni Klasör Portalı, Sayfalar (geçiş / ekle / yeniden adlandır / sil), Tümünü Gizle/Göster, Peek, Kutuları Kilitle, Ayarlar, Windows ile Başlat, Çıkış

**Çoklu monitör, yedekleme ve taşıma**
- Per-Monitor V2 DPI farkındalığı; ekran dışında kalan kutular otomatik görünür alana çekilir
- Her ekran düzeni için yerleşim otomatik saklanır; elle yerleşim yedeği alınıp geri yüklenebilir
- Tüm ayarları başka bilgisayara taşımak için **JSON Dışa/İçe Aktar** ve **Varsayılanlara Sıfırla** (gerçek masaüstü dosyalarına dokunmaz)

**Kaynak kullanımı**
- Boşta **%0 CPU** (sürekli çalışan zamanlayıcı veya animasyon yok)
- Boşta ~12 MB çalışma kümesi, ~45 MB özel bellek

## İndirme

[Releases](../../releases) sayfasından:

| Dosya | Açıklama |
|---|---|
| `DeskFence-<sürüm>-Setup-x64.exe` *(Önerilen)* | Türkçe kurulum sihirbazı (~55 MB). Başlat Menüsü, *Uygulamalar ve Özellikler* kaldırma kaydı ve otomatik başlatma dahil; ekstra .NET kurulumu gerektirmez |
| `DeskFence-<sürüm>-win-x64.exe` | Taşınabilir küçük (~500 KB) tek EXE. **[.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0)** kurulu olmalı |

Kurulum varsayılan olarak `%LocalAppData%\Programs\DeskFence` konumuna yapılır (yönetici izni gerekmez; isterseniz kurulumda tüm kullanıcılar için `Program Files` seçebilirsiniz). Yeni sürüm kurulumu mevcut ayarlarınızı (`%AppData%\DeskFence`) koruyarak üzerine günceller.

> EXE imzalı olmadığı için Windows SmartScreen ilk açılışta uyarı gösterebilir: **Ek bilgi ▸ Yine de çalıştır**.

Gereksinim: Windows 10 veya Windows 11, x64.

## Veriler

Tüm ayarlar `%AppData%\DeskFence` klasöründedir:

- `layout.json`: kutular, simge yerleşimi, ayarlar
- `snapshots.json`: yerleşim yedekleri
- `deskfence.log`: günlük (1 MB'ı geçince döner)

Kaldırmak için uygulamadan çıkın, EXE'yi ve bu klasörü silin. **Windows ile Başlat** açıksa önce kapatın.

## Derleme

.NET 8 SDK gerekir.

```powershell
dotnet build src\DeskFence\DeskFence.csproj -c Release
```

Tek dosya yayınlama:

```powershell
# Framework-dependent (küçük, .NET 8 Desktop Runtime gerekir) -> publish\framework-dependent\
dotnet publish src\DeskFence\DeskFence.csproj -p:PublishProfile=FrameworkDependent

# Self-contained (kurulum gerektirmez) -> publish\self-contained\
dotnet publish src\DeskFence\DeskFence.csproj -p:PublishProfile=SelfContained
```

Elle test adımları için [docs](docs) klasörüne bakın.

## Proje yapısı

```
src/DeskFence/
  Models/      layout.json modeli (kutular, kurallar, ayarlar)
  Native/      Win32 / kabuk P/Invoke: masaüstüne iğneleme, tepsi simgesi, monitörler
  Services/    FenceManager, masaüstü izleme, simgeler, kurallar, portallar, yapışma, yedekler
  ViewModels/  Simge görünüm modelleri
  Views/       Kutu penceresi, Ayarlar, Kurallar
docs/          Faz faz test senaryoları
```

## Lisans

[MIT](LICENSE)
