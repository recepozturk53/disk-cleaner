---
name: adim
description: DevDiskCleaner yol haritasını faz faz uygular. Kullanıcı "/adim faz1", "/adim faz2" ... veya "/adim durum" yazdığında kullanılır. Her çağrıda tek bir fazı baştan sona bitirir, build+test ile doğrular, PROGRESS.md'yi günceller ve sıradaki adımı söyler.
---

# /adim — DevDiskCleaner faz yürütücüsü

Kullanıcı bu projede fazları tek tek, düzenli ilerletmek istiyor. Bu skill bir faz
komutunu alır, o fazı **tamamen** bitirir, doğrular ve sırayı bildirir.

## Argüman biçimi

| Argüman | Ne yapar |
|---|---|
| `faz1` … `faz6` | O fazı uygular (`faz 1`, `1`, `phase1` da kabul) |
| `durum` / `status` | Hiçbir kod yazmaz; `PROGRESS.md` ve son build/test durumunu özetler, sıradaki adımı söyler |
| (boş) | `PROGRESS.md`'ye bakıp sıradaki tamamlanmamış fazı uygular |

Argüman anlaşılmazsa kod yazmadan sor.

## Kaynak belgeler — her çağrıda okunur

1. `DISK_CLEANER_PLAN.md` — tek doğruluk kaynağı. Fazın kapsamı §11'deki yol
   haritasından, davranış kuralları ilgili bölümlerden (§2 sparse, §3 PathGuard,
   §4 tarama, §5 detector'lar, §8 yürütme) gelir.
2. `PROGRESS.md` — hangi faz bitti, hangi dosyalar üretildi, bilinen açık işler.
   Yoksa ilk çağrıda oluştur.

Fazın kapsamını plandan oku; bu dosyada tekrarlamıyoruz ki plan güncellendiğinde
skill yanlış kalmasın.

## Yürütme sırası

1. **Oku:** plandan fazın maddelerini ve o fazı ilgilendiren tüm kuralları çıkar.
   `PROGRESS.md`'den önceki fazların bıraktığı durumu al.
2. **Sırayı doğrula:** istenen fazdan önceki fazlar bitmemişse uygulama; eksiği
   söyle ve önceki fazı öner. Kullanıcı yine de ısrar ederse yap, ama eksik
   bağımlılığı açıkça yaz.
3. **Plan çıkar:** o faz için dosya listesi (yeni/değişen). Kullanıcıya 5-10
   satırlık madde listesi olarak göster, sonra yazmaya başla.
4. **Yaz:** aşağıdaki kod kurallarına uyarak uygula. Fazın tüm maddelerini
   bitir — yarım bırakıp "devamı sonraki fazda" deme.
5. **Doğrula:** zorunlu, atlanamaz:
   ```
   dotnet build DevDiskCleaner.sln -warnaserror
   dotnet test DevDiskCleaner.sln
   ```
   Kırmızıysa düzelt, tekrar çalıştır. Yeşil olmadan faz bitmiş sayılmaz.
6. **PROGRESS.md güncelle:** fazı ✅ işaretle, üretilen dosyaları, test sayısını,
   bilinçli olarak sonraya bırakılanları yaz.
7. **Rapor ver** (aşağıdaki biçim) ve **sıradaki adımı söyle.**

## Kod kuralları — pazarlıksız

Bu uygulama disk siliyor. Aşağıdakiler plandan türetilmiş, ihlal edilmez:

- **Core UI bilmez.** `DevDiskCleaner.Core` içinde WPF/`System.Windows` referansı
  olmaz. Mevcut `CoreArchitectureTests` bunu zorlar; bozma.
- **Her silme `PathGuard.AssertDeletable`'dan geçer.** Guard çağırmayan silme kodu
  yazılmaz. Guard'ın testleri koddan **önce** yazılır.
- **Boyut her zaman `AllocatedBytes`.** `FileInfo.Length` tek başına kazanç olarak
  raporlanmaz (sparse dosya yalanı — plan §2).
- **Streaming.** Dosya listeleri bellekte biriktirilmez (`IAsyncEnumerable` /
  `IProgress`), aksi halde OOM.
- **Reparse point izlenmez.** `AttributesToSkip = ReparsePoint`, guard'da ayrıca ret.
- **Hata toleransı.** Erişim reddi / kilit taramayı veya yürütmeyi durdurmaz;
  `PartiallyDenied` gibi ayrı durum döner. "0 GB" ile "ölçemedim" asla karışmaz.
- **İptal edilebilirlik.** Uzun süren her işlem `CancellationToken` alır.
- **Araç komutu > elle silme** (`uv cache clean`, `docker builder prune`).
- **Sessiz süreç öldürme yok.** Kilit varsa kullanıcıya seçenek sunulur.
- **Testler gerçek sistem yolunu silmez.** Her zaman geçici ağaç; `IDisposable`
  fixture ile temizlenir.
- Türkçe kullanıcı metinleri, İngilizce kod tanımlayıcıları. Her `CleanupTarget`'ın
  `SafetyRationale` + `Consequence` metni dolu olur.
- Dosya başına tek tip; `namespace DevDiskCleaner.Core.<Klasör>;` file-scoped;
  nullable açık; public API'de XML doc yorumu (neden, ne zaman güvensiz).

## Faz bitiş raporu biçimi

```
## Faz N tamam

**Yazılan:** dosya yolları (kısa açıklamayla)
**Doğrulama:** build ✅ / test ✅ (N test geçti)
**Bilinçli ertelenen:** varsa, hangi faza

### Sıradaki adım: Faz N+1 — <ad>
<2-4 madde: ne yapılacak>
Başlatmak için: `/adim fazN+1`
```

Rapor kısa olsun; kod bloklarını mesaja kopyalama, dosya yolu ver.

## Yapmayacakların

- Faz atlamak, kapsam genişletmek, plan dışı özellik eklemek.
- Kullanıcı sormadan sonraki faza geçmek. Bir çağrı = bir faz.
- Build/test doğrulamasını atlayıp "bitti" demek.
- Planı sessizce değiştirmek. Planda hata görürsen söyle, kararı kullanıcı verir.
