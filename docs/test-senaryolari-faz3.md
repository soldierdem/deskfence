# DeskFence – Faz 3 Test Senaryoları

Yerleşim dosyası: `%AppData%\DeskFence\layout.json` · Günlük: `%AppData%\DeskFence\deskfence.log`

> İpucu: Kutular normal pencerelerin arkasında durur. Testlerde **Win+D** ile masaüstünü gösterin.

## 1. Çoklu kutu ve kalıcılık

| # | Adım | Beklenen |
|---|------|----------|
| 1.1 | `layout.json` yokken uygulamayı ilk kez başlatın | Tek bir **"Masaüstü"** kutusu oluşur, tüm masaüstü öğeleri içindedir |
| 1.2 | Başlığa sağ tık → **Yeni Kutu Ekle** | Yeni kutu mevcut kutunun sağında (sığmazsa kaydırılmış) açılır, başlığı düzenleme modundadır |
| 1.3 | Yeni başlığı yazıp **Enter** | Başlık değişir. **Esc** ile aynı denemede eski ad geri gelir |
| 1.4 | Bir kutunun başlığına **çift tıklayın** | Satır içi düzenleme açılır; başka yere tıklayınca da kaydedilir |
| 1.5 | Kutuları taşıyın, boyutlandırın, renk/opaklık/yazı boyutu değiştirin, ~1 sn bekleyin | `layout.json` güncellenir (`.tmp` dosyası kalmaz) |
| 1.6 | Uygulamayı kapatıp (sağ tık → Çıkış) yeniden açın | Tüm kutular aynı konum, boyut, renk, opaklık, yazı boyutu ve simge sırasıyla gelir |
| 1.7 | İçinde simge olan bir kutuyu **Kutuyu Sil** ile silin | Simgeler kaybolmaz, varsayılan kutunun sonuna eklenir |
| 1.8 | Varsayılan kutuyu silin | Başka bir kutu varsayılan olur, simgeler ona taşınır |
| 1.9 | Tek kutu kaldığında menüyü açın | **Kutuyu Sil** devre dışıdır |
| 1.10 | Bir kutuyu **Varsayılan kutu** yapın, masaüstüne yeni dosya kaydedin | Yeni dosya bu kutunun sonunda görünür |
| 1.11 | Bir kutuyu ikinci monitöre taşıyın, monitörü çıkarıp uygulamayı yeniden açın | Kutu birincil ekrana çekilir (kaybolmaz) |

## 2. Sürükle-bırak

| # | Adım | Beklenen |
|---|------|----------|
| 2.1 | Bir simgeyi A kutusundan B kutusuna sürükleyin | Mavi ekleme çizgisi görünür; bırakınca simge B'de çizginin yerinde, A'dan kalkmış olur. Dosya diskte yer değiştirmez |
| 2.2 | Aynı kutuda bir simgeyi iki simgenin arasına sürükleyin | Sıra değişir ve yeniden başlatmada korunur |
| 2.3 | Ctrl/Shift ile 3 simge seçip birini sürükleyin | Üçü birlikte, kendi sıralarıyla taşınır |
| 2.4 | Simgeyi kutunun boş alt kısmına bırakın | Kutunun sonuna eklenir |
| 2.5 | Uzun bir kutuda sürüklerken alt/üst kenara yaklaşın | Liste otomatik kayar |
| 2.6 | Gerçek masaüstündeki bir ikonu bir kutuya bırakın | Dosya kopyalanmaz; yalnızca o kutuya atanır |
| 2.7 | Explorer'dan **aynı sürücüdeki** bir dosyayı bırakın | İmleç "Taşı" gösterir; dosya masaüstüne taşınır ve bu kutuda görünür |
| 2.8 | Explorer'dan **başka sürücüdeki** (USB vb.) dosyayı bırakın | "Kopyala": dosya masaüstüne kopyalanır, kaynak durur |
| 2.9 | Bırakırken **Ctrl** / **Shift** / **Alt** basılı tutun | Sırasıyla Kopyala / Taşı / Kısayol (`ad - Kısayol.lnk`) |
| 2.10 | Masaüstünde zaten var olan adla bir dosya bırakın | Üzerine yazılmaz; `ad (2).uzantı` olarak eklenir |
| 2.11 | Büyük bir klasörü (birkaç GB) bırakın | Windows ilerleme penceresi çıkar; arayüz donmaz; iptal edilirse kutuda hayalet öğe kalmaz |
| 2.12 | Explorer'da kopyalama/taşıma sonrası **Ctrl+Z** | İşlem geri alınır, simge kutudan kalkar |
| 2.13 | Bir simgeyi kutudan Explorer klasörüne veya Geri Dönüşüm Kutusu'na sürükleyin | Explorer'ın normal davranışı (taşı/sil); simge kutudan kalkar |
| 2.14 | Masaüstünde bir dosyayı yeniden adlandırın | Simge bulunduğu kutuda ve sırada kalır |

## 3. Hızlı görsel ayarlar (başlıkta sağ tık)

| # | Adım | Beklenen |
|---|------|----------|
| 3.1 | Görünüm → Renk → bir renk seçin | Yalnızca o kutunun rengi anında değişir, seçili renk işaretlidir |
| 3.2 | Görünüm → Opaklık kaydırıcısı | Anlık değişir; menü kapanmaz |
| 3.3 | Görünüm → Yazı boyutu → Küçük/Normal/Büyük/Çok büyük | Etiketler ve simge genişliği ölçeklenir; uzun adlar yine en fazla 2 satır |
| 3.4 | Sırala → Ada / Tarihe / Türe göre | Kutu bir kez sıralanır (klasörler önce; tarihte en yeni önce); sonra elle yeniden düzenlenebilir |
| 3.5 | Bir simgeye sağ tıklayın | Kutu menüsü açılmaz (öğe menüsü sonraki fazda) |

## 4. Dayanıklılık

| # | Adım | Beklenen |
|---|------|----------|
| 4.1 | `layout.json`'ı bozun (ör. son `}`'yi silin), uygulamayı açın | Dosya `layout.json.corrupt-…` olarak yedeklenir, varsayılan kutuyla açılır |
| 4.2 | Uygulama açıkken Görev Yöneticisi'nden sonlandırın, yeniden açın | Son kaydedilen (≤0,5 sn önceki) yerleşim gelir; dosya asla yarım değildir |
| 4.3 | Eski sürümün `config.json`'ı varken açın | `layout.json`'a taşınır, eski dosya `config.json.migrated` olur |
