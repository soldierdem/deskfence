# DeskFence – Faz 6 Test Senaryoları

Hazırlık:

- Testten önce `%AppData%\DeskFence\layout.json` ve `snapshots.json` dosyalarını yedekleyin.
- Günlüğü canlı izleyin:

```powershell
Get-Content "$env:APPDATA\DeskFence\deskfence.log" -Wait -Tail 5
```

- Tepsi simgesi ilk çalıştırmada Windows 11'de taşma alanında (görev çubuğundaki **^** okunun altında) olabilir. Sürekli görünsün istiyorsanız: Ayarlar ▸ Kişiselleştirme ▸ Görev çubuğu ▸ Diğer sistem tepsisi simgeleri ▸ **DeskFence** açık.

---

## 1. Sistem tepsisi

| # | Adım | Beklenen |
|---|------|----------|
| T1 | Uygulamayı başlatın | Bildirim alanında mavi kutulu DeskFence simgesi görünür. Üstünde durunca `DeskFence — 1 kutu` ipucu çıkar |
| T2 | Simgeye sağ tıklayın | Sırasıyla şu öğeler gelir: Yeni Kutu Oluştur · Yeni Klasör Portalı… · Tümünü Gizle (Çift tık) · Kutuları Kilitle · Ayarlar… · Windows ile Başlat · Çıkış |
| T3 | Menünün dışına tıklayın veya Esc'ye basın | Menü kapanır. Bir sonraki sağ tıkta yine açılır (takılı kalmaz) |
| T4 | **Yeni Kutu Oluştur** | Yeni boş kutu açılır |
| T5 | **Yeni Klasör Portalı…** | Klasör seçme penceresi önde açılır. Seçilen klasör portal olur |
| T6 | Simgeye **çift tıklayın** | Tüm kutular solarak gizlenir. İpucu `(gizli)` der. Menüde öğe **Tümünü Göster** olur |
| T7 | Tekrar çift tıklayın | Kutular geri gelir |
| T8 | **Çıkış** | Uygulama kapanır, tepsi simgesi hemen kaybolur (fare üstünden geçince değil) |
| T9 | Explorer'ı yeniden başlatın (`taskkill /f /im explorer.exe`, sonra `start explorer`) | Görev çubuğu gelince tepsi simgesi kendiliğinden geri eklenir |
| T10 | Ekran ölçeğini değiştirin (%100 ↔ %150) | Tepsi simgesi bulanıklaşmaz; yeni ölçeğe uygun boyutla yeniden yüklenir |

## 2. Kutuları kilitleme

| # | Adım | Beklenen |
|---|------|----------|
| L1 | Tepsi ▸ **Kutuları Kilitle** | Menüde onay işareti çıkar. Her kutunun başlığının sağında küçük kilit simgesi görünür. Günlükte `Kutular kilitlendi.` |
| L2 | Bir kutuyu başlığından sürüklemeyi deneyin | Kutu yerinden oynamaz |
| L3 | Kenarlardan/köşelerden boyutlandırmayı deneyin | İmleç boyutlandırma okuna dönüşmez; boyut değişmez |
| L4 | Kilitliyken simgeleri açın, kutular arasında sürükleyip bırakın, sırayı değiştirin | Hepsi normal çalışır (yalnızca kutunun yeri/boyutu kilitli) |
| L5 | Kutu menüsünde (başlığa sağ tık) **Kutuları Kilitle** | Tepsideki ve Ayarlar'daki işaretle aynı durumu gösterir. Biri değişince diğerleri de güncellenir |
| L6 | Uygulamayı kapatıp açın | Kilit korunur |
| L7 | Kilidi kaldırın | Sürükleme ve boyutlandırma geri gelir, kilit simgesi kaybolur |

## 3. Grid Snap ve hizalama

| # | Adım | Beklenen |
|---|------|----------|
| S1 | Bir kutuyu sol ekran kenarına ~10 px yaklaştırıp bırakın | Kenara **yapışır** (Left = çalışma alanının solu) |
| S2 | Kutunun alt kenarını görev çubuğuna yaklaştırın | Görev çubuğunun **üst** kenarına yapışır, altına girmez |
| S3 | İki kutu yan yana: birini diğerinin sağ kenarına yaklaştırın | Aralıksız yan yana yapışır |
| S4 | S3'te üst kenarları birkaç piksel farkla getirin | Üst kenarlar da hizalanır |
| S5 | Kutuyu ekranın başka ucundaki, dikeyde örtüşmeyen bir kutunun hizasına getirin | Yapışmaz (yalnızca komşu kutulara yapışılır) |
| S6 | Kenarlardan boyutlandırırken başka kutunun kenarına yaklaşın | Yalnızca sürüklenen kenar yapışır |
| S7 | Sürüklerken **Alt**'ı basılı tutun ve kenara 5 px kala bırakın | Yapışmaz; tam bırakılan yerde kalır |
| S8 | İki monitörlüyse kutuyu ikinci monitörün kenarına götürün | O monitörün çalışma alanına yapışır |
| S9 | Ayarlar ▸ **Yapışma mesafesi**'ni 24 px yapın | Daha uzaktan yapışır. 4 px'te neredeyse hiç yapışmaz |
| S10 | Kutu menüsü ▸ Ayarlar ▸ **Kenarlara ve kutulara yapış** işaretini kaldırın | Hiçbir yere yapışmaz |
| S11 | %150 ölçekli monitörde S1'i tekrarlayın | Yapışma mesafesi ölçekle büyür (10 DIP = 15 px) |

## 4. Çoklu monitör, DPI ve yerleşim yedekleri

| # | Adım | Beklenen |
|---|------|----------|
| D1 | Bir kutuyu ikinci monitöre taşıyın, sonra o monitörün kablosunu çıkarın (veya Görüntü ayarlarında monitörü devre dışı bırakın) | ~1,5 sn sonra kutu ana monitörün görünür alanına çekilir. Günlükte `'…' görünür alana çekildi` |
| D2 | Monitörü geri takın | Kutular o düzende en son durdukları yere (ikinci monitöre) döner. Günlükte `Ekran düzeni değişti: … → …` ve `Bu ekran düzeninin yerleşimi geri yüklendi (N kutu).` |
| D3 | Çözünürlüğü veya ölçeği değiştirip geri alın | Her düzenin yerleşimi ayrı saklanır. Geri dönünce eski yerleşim gelir |
| D4 | Ayarlar ▸ **Ekran düzeni değişince … geri yükle** işaretini kaldırıp D1–D2'yi tekrarlayın | Kutular yalnızca görünür alana çekilir; eski yerleşime otomatik dönülmez |
| D5 | Uygulama kapalıyken `layout.json`'da bir kutunun `Left` değerini `-5000` yapın, uygulamayı açın | Kutu ekranın içinde açılır, yeni konum kaydedilir |
| D6 | Ayarlar ▸ **Şimdi yedek al** | Listeye `2 monitör: 2560×1440 (%100), … — tarih` adlı yedek eklenir. `snapshots.json` güncellenir |
| D7 | Kutuları dağıtın, yedeği seçip **Geri yükle** (veya çift tık) | Kutular yedekteki konum/boyuta döner. Durum satırında `N kutunun konumu geri yüklendi.` |
| D8 | Başka ekran düzeninde alınmış bir yedeği seçin | Uyarı: `farklı bir ekran düzeninde alındı…` Geri yüklenirse ekran dışına düşen kutular görünür alana çekilir |
| D9 | Yedeği seçip **Sil** ▸ **Evet** | Yedek listeden ve dosyadan kalkar. **Hayır** derseniz kalır |
| D10 | Silinmiş bir kutunun bulunduğu yedeği geri yükleyin | Var olan kutular yerleşir; silinmiş kutu yeniden oluşturulmaz |
| D11 | Görev Yöneticisi ▸ Ayrıntılar ▸ sütun ekle ▸ **DPI Farkındalığı** | DeskFence için `Monitör başına (v2)` yazar |

## 5. Ayarlar penceresi ve Windows ile başlat

| # | Adım | Beklenen |
|---|------|----------|
| A1 | Tepsi ▸ **Ayarlar…** (veya kutu menüsü ▸ Ayarlar ▸ Tüm Ayarlar…) | Ayarlar penceresi açılır. Tekrar seçince ikinci pencere açılmaz; açık olan öne gelir |
| A2 | **Windows ile başlat**'ı işaretleyin | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` altında `DeskFence = "…\DeskFence.exe"` oluşur. Tepsi menüsünde de işaretli görünür |
| A3 | Oturumu kapatıp açın | DeskFence otomatik başlar |
| A4 | İşareti kaldırın | Kayıt silinir |
| A5 | EXE'yi başka klasöre taşıyıp oradan çalıştırın, Ayarlar'ı açın | `Başlangıç kaydı başka bir DeskFence.exe konumunu gösteriyor…` uyarısı. İşaretlerseniz yeni konum yazılır |
| A6 | Ayarlar'da herhangi bir seçeneği değiştirin | Hemen uygulanır ve kaydedilir (Kaydet düğmesi yok) |
| A7 | **Çizimde GPU kullan**'ı açın | Not: `yeniden başlatınca uygulanır`. Yeniden başlatınca bellek ~80 MB artar (bkz. bölüm 6) |
| A8 | **Veri klasörünü aç** | `%AppData%\DeskFence` Explorer'da açılır |

Kayıt defterini elle kontrol etmek için:

```powershell
Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DeskFence -ErrorAction SilentlyContinue
```

## 6. Bellek / CPU

Ölçüm (PowerShell, uygulama açılıp ~15 sn bekledikten sonra):

```powershell
$p = Get-Process DeskFence; $c0 = $p.TotalProcessorTime; Start-Sleep 60; $p.Refresh()
"CPU: {0:N0} ms / 60 sn" -f ($p.TotalProcessorTime - $c0).TotalMilliseconds
"Çalışma kümesi: {0:N1} MB, Özel: {1:N1} MB, Tutamaç: {2}" -f ($p.WorkingSet64/1MB), ($p.PrivateMemorySize64/1MB), $p.HandleCount
```

| # | Adım | Beklenen |
|---|------|----------|
| B1 | Fareye dokunmadan 60 sn ölçün | CPU zamanı **0 ms** (sürekli çalışan zamanlayıcı/animasyon yok) |
| B2 | Açılıştan ~8 sn sonra günlüğe bakın | `Bellek kırpıldı: çalışma kümesinden ~110 MB boşaltıldı, yönetilen yığın 4 MB.` |
| B3 | Ölçümdeki bellek değerleri | Çalışma kümesi ~12 MB, özel bellek ~45 MB, tutamaç ~650 |
| B4 | Ayarlar'ı 10 kez açıp kapatın, ölçümü tekrarlayın | Tutamaç sayısı sabit kalır (sızıntı yok). Pencere kapandıktan 3 sn sonra çalışma kümesi yeniden kırpılır |

Bu makinede ölçülen değerler (2 monitör, 65 simgelik tek kutu, AMD GPU):

| Yapı | Dosya | Boşta CPU | Çalışma kümesi | Özel bellek | Tutamaç |
|------|-------|-----------|----------------|-------------|---------|
| Framework-dependent tek EXE | 386 KB | 0 ms / 60 sn | 12 MB | 44 MB | 645 |
| Self-contained tek EXE | 156 MB | 0 ms / 60 sn | 12 MB | 49 MB | 695 |
| Self-contained + sıkıştırma (önerilmez) | 67 MB | 0 ms / 60 sn | 14 MB | 152 MB | 645 |
| GPU çizimi açık (karşılaştırma) | – | 0 ms / 60 sn | 12 MB | 124 MB | 2198 |

## 7. Tek dosya yayınlama

Proje kökünden (`deskfence` klasörü):

```powershell
dotnet publish src\DeskFence\DeskFence.csproj -p:PublishProfile=FrameworkDependent
```

```powershell
dotnet publish src\DeskFence\DeskFence.csproj -p:PublishProfile=SelfContained
```

| # | Adım | Beklenen |
|---|------|----------|
| Y1 | Birinci komut | `publish\framework-dependent\DeskFence.exe` (~400 KB). Çalışması için **.NET 8 Desktop Runtime (x64)** gerekir |
| Y2 | İkinci komut | `publish\self-contained\DeskFence.exe` (~156 MB). Hiçbir kurulum gerektirmez |
| Y3 | Çalışan DeskFence'i kapatıp yayınlanan EXE'yi çalıştırın | EXE simgesi DeskFence simgesi. Tepsi, kutular ve ayarlar Debug sürümüyle aynı çalışır. Ayarlar aynı `%AppData%\DeskFence` klasöründen okunur |
| Y4 | Runtime kurulu olmayan bir makinede framework-dependent EXE'yi açın | Windows, .NET Desktop Runtime indirme sayfasını öneren bir iletişim kutusu gösterir |
| Y5 | İki kopyayı aynı anda başlatın | İkincisi sessizce kapanır (tek örnek) |
