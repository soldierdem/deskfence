# DeskFence – Faz 4 Test Senaryoları

Günlük dosyası: `%AppData%\DeskFence\deskfence.log`. Quick-Hide'ın gördüğü her sol çift tık
buraya `Çift tık (x,y): boş masaüstü = True/False` olarak yazılır. Yanlış tetiklenmeyi test ederken
bu dosyayı canlı izleyin:

```powershell
Get-Content "$env:APPDATA\DeskFence\deskfence.log" -Wait -Tail 5
```

Açılışta `Quick-Hide fare kancası kuruldu.` satırı görünmelidir. Görünmüyorsa kanca kurulamamıştır
ve özellik kapalıdır.

## 1. Roll-up (Katla)

| # | Adım | Beklenen |
|---|------|----------|
| R1 | Kutunun başlığına çift tıklayın | Kutu ~180 ms'de 32 px'e katlanır, yalnızca başlık kalır |
| R2 | `layout.json` dosyasını açın | Bu kutuda `"IsRolledUp": true` |
| R3 | Fareyi katlı başlığın üstüne getirip bekleyin | ~150 ms sonra kutu geçici olarak tam boyuta açılır |
| R4 | Fareyi açılan kutunun içinde gezdirin, bir simgeye çift tıklayın | Kutu açık kalır, simge açılır |
| R5 | Fareyi kutudan çıkarın | ~300 ms sonra kutu yeniden 32 px'e katlanır |
| R6 | Fareyi başlığın üstünden hızla geçirin (durmadan) | Kutu açılmaz |
| R7 | Katlıyken başlığa yeniden çift tıklayın | Kutu kalıcı olarak açılır, `IsRolledUp: false` |
| R8 | Sağ tık menüsünden **Katla (Roll-up)** seçeneğini kullanın | R1 ve R7 ile aynı davranış; seçenek işaretli/işaretsiz görünür |
| R9 | Kutuyu katlayıp uygulamayı kapatın ve yeniden açın | Kutu katlı olarak açılır |
| R10 | Katlı kutunun başlığından sürükleyin | Kutu taşınır, katlı kalır |

> Not: Başlığa çift tık artık katlama yapar. Yeniden adlandırma yalnızca menüdeki **Yeniden Adlandır** seçeneğiyle yapılır.

## 2. Quick-Hide: doğru tetiklenme

| # | Adım | Beklenen |
|---|------|----------|
| Q1 | Win+D ile masaüstüne inin. Simge ve kutu olmayan boş bir duvar kâğıdı noktasına çift tıklayın | Tüm kutular ~200 ms'de solar ve kaybolur. Günlükte `boş masaüstü = True` |
| Q2 | Aynı yere yeniden çift tıklayın | Kutular yeniden belirir |
| Q3 | Kutular gizliyken menüden ya da başka bir yoldan **Yeni Kutu Ekle** komutunu kullanın | Önce gizli kutular geri gelir, sonra yeni kutu açılır |
| Q4 | **Ayarlar ▸ Boş masaüstüne çift tıkla** seçeneğinin işaretini kaldırın, sonra Q1'i tekrarlayın | Hiçbir şey olmaz. Günlükte yeni bir "Çift tık" satırı da çıkmaz, çünkü kanca kaldırılmıştır |

## 3. Quick-Hide: YANLIŞ tetiklenmemeli (asıl test)

Her satırda kutuların **görünür kalması** ve günlükte ya hiç satır olmaması ya da
`boş masaüstü = False` yazması gerekir.

| # | Nereye çift tık? | Neden önemli |
|---|------------------|--------------|
| F1 | Masaüstündeki bir **Windows simgesinin** üstüne | Simge açılmalı, kutular gizlenmemeli (UI Automation simge denetimi) |
| F2 | Simgenin hemen kenarına, etiket yazısının üstüne | Etiket de simgenin parçasıdır |
| F3 | Bir **kutunun içine**, boş alana ve bir simgenin üstüne | Kutu, masaüstü değildir |
| F4 | Bir kutunun **başlığına** | Yalnızca o kutu katlanmalı, Quick-Hide çalışmamalı |
| F5 | Masaüstünün önündeki herhangi bir **uygulama penceresine** (Not Defteri metni, Explorer boş alanı, tarayıcı) | Pencere masaüstünü örtüyorsa masaüstü değildir |
| F6 | Bir pencerenin **başlık çubuğuna** (pencere büyür/küçülür) | Quick-Hide tetiklenmemeli |
| F7 | **Görev çubuğuna** ve Başlat/sistem tepsisine | Görev çubuğu masaüstü değildir |
| F8 | Masaüstünde bir simgeyi F2 ile yeniden adlandırırken **düzenleme kutusuna** | Metin seçilmeli, kutular gizlenmemeli |
| F9 | Masaüstünde sağ tık menüsü açıkken menü öğesine | Menü bir penceredir |
| F10 | Boş masaüstüne **iki ayrı, yavaş tık** (aralarında 1 sn'den fazla) | Çift tık sayılmaz (Windows çift tık süresi) |
| F11 | Boş masaüstünde birinci tık bir noktada, ikinci tık 20–30 px uzakta | Çift tık sayılmaz (SM_CXDOUBLECLK alanı) |
| F12 | Boş masaüstünde **sürükleyerek seçim dikdörtgeni** çizin | Tetiklenmemeli |
| F13 | Bir uygulamada metin seçmek için **çift tıklayıp** hemen masaüstüne tıklayın | İki tık farklı yerdedir, tetiklenmemeli |
| F14 | İkinci ekran varsa: o ekrandaki pencereye ve boş masaüstüne | Pencerede tetiklenmemeli, boş masaüstünde tetiklenmeli |

Ek kontroller:

- **Üçlü tık** (boş masaüstü): kutular yalnızca **bir kez** gizlenir. İlk iki tık çift tık
  sayılır, üçüncü tık yeni bir çiftin ilk tıkıdır.
- **Takılma olmamalı:** Quick-Hide açıkken herhangi bir uygulamada hızlıca çok sayıda tık
  yapın ya da oyunlarda sürükleme yapın. Fare gecikmemeli. Kanca geri çağrısı yalnızca zaman ve
  konum karşılaştırması yapar. Pencere sorgusu ve UI Automation iş parçacığı havuzunda çalışır.
- **Explorer yeniden başlatma:** Görev Yöneticisi'nden Explorer'ı yeniden başlatın, ardından
  Q1 ve F1'i tekrarlayın. İkisi de doğru çalışmalı.

## 4. Windows masaüstü simgelerini gizleme

| # | Adım | Beklenen |
|---|------|----------|
| D1 | **Ayarlar ▸ Windows'un kendi masaüstü simgelerini gizle** seçeneğini işaretleyin | Masaüstündeki Windows simgeleri kaybolur. Kutulardaki simgeler kalır |
| D2 | Masaüstüne sağ tıklayıp **Görünüm** menüsüne bakın | "Masaüstü simgelerini göster" işaretsizdir; aynı Windows ayarıdır |
| D3 | Seçeneğin işaretini kaldırın | Simgeler geri gelir |
| D4 | Seçenek işaretliyken menüden **Çıkış** yapın (**Çıkışta Windows simgelerini geri göster** açık) | Simgeler geri gelir |
| D5 | D4'ü **Çıkışta geri göster** kapalıyken tekrarlayın | Simgeler gizli kalır. Uygulama yeniden açıldığında ayar korunur |
| D6 | Simgeleri Windows'tan elle gizleyin (masaüstünde sağ tık ▸ Görünüm) ve DeskFence'ten çıkın | DeskFence simgeleri **açmaz**, çünkü gizleyen kendisi değildir |
| D7 | Uygulamayı Görev Yöneticisi'nden zorla kapatın | Geri yükleme çalışamaz. Simgeleri D3 veya Windows menüsüyle geri getirin |
