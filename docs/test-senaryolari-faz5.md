# DeskFence – Faz 5 Test Senaryoları

Hazırlık:

- Testten önce `%AppData%\DeskFence\layout.json` dosyasını yedekleyin. İstediğiniz zaman geri dönebilirsiniz.
- Günlüğü canlı izleyin. Kural eşleşmeleri ve dosya işlemleri buraya yazılır:

```powershell
Get-Content "$env:APPDATA\DeskFence\deskfence.log" -Wait -Tail 5
```

- Deneme için bir klasör hazırlayın:

```powershell
New-Item -ItemType Directory "$env:USERPROFILE\DeskFenceDeneme\Alt\Derin" -Force
```

---

## 1. Klasör Portalı

| # | Adım | Beklenen |
|---|------|----------|
| P1 | Bir kutunun başlığına sağ tıklayın ▸ **Klasör Portalı Oluştur…** | Windows'un klasör seçme penceresi kutunun yanında, önde açılır. İlk konum İndirilenler'dir |
| P2 | Pencerede **İptal**'e basın | Hiçbir kutu eklenmez |
| P3 | P1'i tekrarlayıp `DeskFenceDeneme` klasörünü seçin | Yeni kutu açılır. Başlıkta klasör simgesi ve klasör adı görünür. İçerik klasörle aynıdır |
| P4 | İndirilenler'i portal yapın | Başlık "Downloads" değil **İndirilenler** olur (Windows'un yerelleştirilmiş adı) |
| P5 | Explorer'da klasöre bir dosya kopyalayın, birini silin, birini yeniden adlandırın | Portal ~0,3 sn içinde güncellenir. Yeniden adlandırılan dosyanın seçimi ve ikonu korunur |
| P6 | Portalda **Alt** klasörüne çift tıklayın | Klasör Explorer'da **açılmaz**; aynı kutunun içinde açılır. Başlık `DeskFenceDeneme › Alt` olur ve solda **Geri** (←) düğmesi çıkar |
| P7 | **Derin**'e çift tıklayın | Başlık `DeskFenceDeneme › … › Derin` olur. Başlığın üstünde durunca tam yol ipucu olarak görünür |
| P8 | **Geri** düğmesine tıklayın | Bir üst klasöre (`Alt`) döner |
| P9 | Bir simgeyi seçip **Backspace**'e basın. Ayrıca **Alt+Sol** ve farenin geri tuşunu deneyin | Her biri bir üst klasöre döner. Kökte Geri düğmesi kaybolur, kökün üstüne çıkılmaz |
| P10 | Bir klasörü seçip **Enter**'a basın | Klasörün içine girer (çift tıkla aynı) |
| P11 | Alt klasördeyken o klasörü Explorer'dan silin | Portal var olan en yakın üst klasöre çıkar |
| P12 | Portalın kök klasörünü başka bir yere taşıyın, sonra geri getirin | Önce "Klasör bulunamadı: …" yazar. Geri gelince ~3 sn içinde içerik döner ve canlı izleme yeniden başlar |
| P13 | Portal menüsü ▸ **Sırala ▸ Tarihe göre** | İçerik en yeni önce sıralanır. Seçim işaretli görünür ve yeniden başlatınca korunur |
| P14 | Portal menüsü ▸ **Klasörü Explorer'da Aç** / **Yenile (F5)** / **Portal Klasörünü Değiştir…** | Geçerli klasör Explorer'da açılır / içerik yeniden taranır / yeni klasör seçilir. Başlık eski klasörün adıysa yeni adla değişir |
| P15 | Bir masaüstü simgesini normal kutudan portala sürükleyin | Dosya o klasöre **taşınır** (aynı sürücü). Masaüstünden ve kutudan kalkar. Ctrl ile sürüklerseniz kopyalanır, Alt ile kısayol oluşturulur |
| P16 | Explorer'dan portala dosya sürükleyin | Explorer kurallarıyla portalın **geçerli** klasörüne aktarılır (alt klasördeyseniz oraya) |
| P17 | Portaldaki bir dosyayı aynı portalın içine bırakın | İmleç "yasak" olur ve hiçbir şey olmaz. Portalda sıra klasörden gelir, elle sıralanmaz |
| P18 | Portaldan bir dosyayı normal bir kutuya sürükleyin | Dosya masaüstüne taşınır ve o kutuda görünür |
| P19 | Portal menüsü ▸ **Portalı Kaldır (klasöre dokunulmaz)** | Kutu kapanır. Klasör ve dosyalar yerinde kalır |
| P20 | Son **normal** kutuyu silmeye çalışın (yanında yalnızca portallar varken) | **Kutuyu Sil** pasiftir. Masaüstü öğelerinin bir yeri olmalı |
| P21 | Uygulamayı kapatıp açın | Portallar aynı klasörle açılır. Gezinilen alt klasör hatırlanmaz; portal kökten başlar |

> Sınır: 2000'den fazla öğesi olan klasörlerde ilk 2000 öğe gösterilir. Başlık ipucunda bu yazar.

---

## 2. Kural bazlı otomatik sıralama

Hazırlık: "Belgeler" ve "Görseller" adında iki normal kutu oluşturun.

| # | Adım | Beklenen |
|---|------|----------|
| K1 | "Belgeler" kutusu menüsü ▸ **Sıralama Kuralları…** | Kural penceresi açılır. Liste boştur: "Henüz kural yok" |
| K2 | Tür **Uzantı**, değer `pdf docx` girip **Ekle**'ye basın | Liste: `1. Uzantı: .pdf, .docx`. Nokta ve ayırıcılar kendiliğinden düzeltilir |
| K3 | Tür **Adında geçen**, değer `fatura, makbuz` girip Enter'a basın | `2. Adında geçen: "fatura", "makbuz"`. Enter pencereyi kapatmaz, kuralı ekler |
| K4 | **Kaydet** | Kutuda "2 kural kaydedildi" bilgisi görünür. Menüde **Sıralama Kuralları… (2)** yazar |
| K5 | "Görseller" kutusuna **Dosya türü ▸ Görseller** kuralı ekleyip kaydedin | — |
| K6 | Masaüstüne yeni bir `deneme.pdf` kaydedin | Doğrudan **Belgeler**'de belirir. Günlükte `Kural: 'deneme.pdf' → 'Belgeler'` yazar |
| K7 | Masaüstüne `Ocak FATURA.txt` kaydedin | Belgeler'e gider. Büyük/küçük harf ve Türkçe İ/ı fark etmez |
| K8 | Masaüstüne bir `.png` kaydedin (ör. ekran görüntüsü) | Görseller'e gider |
| K9 | Masaüstüne `.txt` gibi kurala uymayan bir dosya kaydedin | Varsayılan kutuya gider |
| K10 | Tarayıcıdan masaüstüne bir PDF indirin | İndirme sürerken `.crdownload` dosyası varsayılan kutudadır. İndirme bitince **Belgeler**'e geçer. Günlükte "(uzantı değişti)" yazar |
| K11 | Explorer'dan bir PDF'yi doğrudan **Görseller** kutusuna sürükleyin | Görseller'de kalır. Açıkça bırakılan öğeyi kurallar ezmez |
| K12 | Masaüstündeki bir PDF'yi elle Genel kutusuna sürükleyin, sonra **Kuralları Şimdi Uygula** | PDF Belgeler'e taşınır. Kutuda "1 öğe kurala göre taşındı" bilgisi görünür |
| K13 | **Kuralları Şimdi Uygula**'ya hemen tekrar basın | "Taşınacak öğe yok: hepsi kurallara uygun" |
| K14 | Hem Belgeler'de hem başka bir kutuda `.pdf` kuralı olsun. Bir PDF'yi ikinci kutuya koyup **Kuralları Şimdi Uygula** | PDF yerinde kalır. Bulunduğu kutunun bir kuralına uyan öğe taşınmaz |
| K15 | Kural penceresinde **Yukarı/Aşağı/Sil** ve **Del** tuşunu deneyin, sonra **İptal** | Liste değişir ama İptal edince hiçbir değişiklik kaydedilmez |
| K16 | Kural penceresinde **Kaydet ve Şimdi Uygula** | Kurallar kaydedilir ve hemen tüm masaüstüne uygulanır |
| K17 | Uygulamayı yeniden başlatın | Kurallar korunur (`layout.json` ▸ `Rules`). Uygulama kapalıyken masaüstüne eklenen dosyalar açılışta kurallara göre dağıtılır |

Öncelik kuralı: kutular `layout.json`'daki sırayla (oluşturulma sırası), her kutunun kuralları da
listedeki sırayla denenir. İlk eşleşen kazanır. Portal kutularında kural yoktur.

---

## 3. Simge sağ tık menüsü

Hem normal bir kutuda hem bir portalda deneyin. Denemek için önce masaüstünde `deneme.txt` oluşturun.

| # | Adım | Beklenen |
|---|------|----------|
| M1 | Bir simgeye sağ tıklayın | Simge seçilir ve menü açılır: **Aç** (kalın), Klasörde Göster, Kopyala, Yeniden Adlandır, Geri Dönüşüm Kutusu'na Taşı, Özellikler. Kutunun kendi menüsü açılmaz |
| M2 | Kutunun boş alanına veya başlığına sağ tıklayın | Kutu menüsü açılır (eskisi gibi) |
| M3 | **Aç** | Çift tıkla aynıdır. Portalda klasörler kutunun içinde açılır |
| M4 | **Klasörde Göster** | Explorer, öğenin klasöründe ve öğe **seçili** olarak açılır. Çoklu seçimde hepsi seçili gelir |
| M5 | **Kopyala** (veya Ctrl+C), sonra Explorer'da başka bir klasöre **Yapıştır** | Dosya kopyalanır |
| M6 | **Yeniden Adlandır** (veya F2) | Etiket yerinde düzenleme kutusuna döner. Uzantı görünüyorsa yalnızca ad kısmı seçilidir; uzantılar gizliyse uzantı korunur |
| M7 | Yeni adı yazıp **Enter** | Dosya yeniden adlandırılır. Simge yerinde kalır, kutusu değişmez. Explorer'da **Ctrl+Z** ile geri alınabilir |
| M8 | F2, bir şey yazın, **Esc** | Hiçbir şey değişmez |
| M9 | F2, sonra başka bir yere tıklayın | Explorer gibi yazılan ad kaydedilir |
| M10 | F2 ile `a:b` veya `CON` yazın. Ya da var olan bir dosyanın adını yazın | Açıklayıcı bir uyarı çıkar, dosyaya dokunulmaz |
| M11 | F2, adı tamamen silip Enter | Sessizce eski ada döner |
| M12 | **Geri Dönüşüm Kutusu'na Taşı** (veya Del) | Dosya Geri Dönüşüm Kutusu'na gider; **kalıcı silinmez**. Windows'ta silme onayı açıksa Windows'un kendi onay penceresi çıkar. Geri Dönüşüm Kutusu'ndan geri yüklenebilir |
| M13 | Ağ sürücüsündeki bir portal dosyasında M12 | Geri Dönüşüm Kutusu kullanılamıyorsa Windows kalıcı silmeden **önce sorar** |
| M14 | **Özellikler** (veya Alt+Enter) | Windows'un "… Özellikleri" penceresi açılır |
| M15 | Aynı klasörden birden çok simge seçip **Özellikler** | Tek ortak özellikler penceresi açılır ("x dosya, y klasör") |
| M16 | Birden çok seçimde menüyü açın | **Yeniden Adlandır** pasiftir. Diğer komutlar seçimin tamamına uygulanır |
| M17 | Ortak masaüstündeki (Public) bir kısayolu yeniden adlandırın/silin | Windows yönetici izni ister. İptal ederseniz hiçbir şey değişmez |
| M18 | Katlı bir kutuyu hover ile açıp simge menüsünü kullanın | Menü açıkken ve ad düzenlenirken kutu kendiliğinden kapanmaz |

Genişletme: `Services/ItemCommands.cs` içindeki `IItemCommandProvider` arayüzü, menüyü kuran
sağlayıcıları tanımlar (`FenceManager.ItemCommandProviders`). Windows'un gerçek kabuk menüsü
(IContextMenu: "Birlikte aç", "Gönder", 7-Zip vb.) yeni bir sağlayıcı olarak eklenebilir. Bunun nasıl
yapılacağı arayüzün belge yorumunda adım adım yazılıdır. Bu da DeskFence'in kendi işleminde çalışır;
Explorer'a enjeksiyon gerekmez.
