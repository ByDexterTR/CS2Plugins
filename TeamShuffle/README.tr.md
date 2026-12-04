# TeamShuffle

*Bu dosyanın [İngilizcesi / English](README.md).*

Oyuncuları gücüne göre T ve CT arasında dağıtan takım dengeleme eklentisi. Güç skor tablosundan okunmaz. Her kill, rauntu kazanma şansını ne kadar değiştirdiğine göre değerlenir (HLTV, Leetify ve FACEIT rating'lerinin kullandığı fikir) ve sonuç güven aralığı olan bir puana çevrilir. Takım değişimi ölüm eventi tetiklemez, kimse rank puanı kaybetmez.

## Özellikler

- Takımları oyuncu sayısına ve **raunt etkisine** göre dengeler: her kill, bomba kurma ve imhanın kazanma şansına kattığı değer
- Kill'ler ekonomiye (iki oyuncunun silah ve bomba değeri), can farkına, hasar payına, flash asistine, trade'e, multi-kill ve clutch'a göre ağırlıklanır
- Puanların güven aralığı vardır: yeni ve geri dönen oyuncunun puanı hızlı, düzenli oyuncununki yavaş değişir; uzun aradan sonra aralık yeniden açılır
- Kazanma şansı modeli sunucunun kendi rauntlarından öğrenir ve her harita için ayrı taraf avantajı tutar
- İstatistikler anlık toplanıp diske yazılır, skor tablosu kullanılmaz; kaydı olmayan oyuncu sunucu ortalaması sayılır
- Takım değişimi `SwitchTeam` ile yapılır, oyuncu ölmez; taşıma yeni raunt başlamadan hemen önce uygulanır
- Otomatik karıştırma: üst üste galibiyet (`streak`), her X raunt (`interval`) veya takım gücü farkı (`points`); pistol rauntları tetiklemez
- Takımlar arası oyuncu farkı `shuffle_limitteams`'e ulaşınca sayılar her raunt başında eşitlenir
- Oyuncuların takım değiştirmesi ve izleyiciye geçmesi kapatılabilir, izleyici için muafiyet flagi vardır
- Valve'ın kendi takım dengelemesini kapatabilir
- Türkçe / İngilizce dil desteği (`lang/`)

## Gereksinimler

- [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp)

## Kurulum

1. Derlenmiş `TeamShuffle` klasörünü sunucuya kopyalayın:
   ```
   csgo/addons/counterstrikesharp/plugins/TeamShuffle/
   ```
2. Sunucuyu yeniden başlatın veya `css_plugins load TeamShuffle` komutunu çalıştırın.

## Komutlar

| Komut | Açıklama | Yetki |
| --- | --- | --- |
| `css_shuffle` | Takımları karıştırır; dağıtım raunt sonunda hesaplanır, yeni raunt başında uygulanır | `@css/generic` **veya** `@css/ban` |
| `css_debugshuffle` | Takım güçlerini ve oyuncu dökümünü konsola yazar | `@css/root` |

Varsayılan olarak `css_karistir` komutu da tanımlıdır.

## Yapılandırma

```
csgo/addons/counterstrikesharp/configs/plugins/TeamShuffle/TeamShuffle.json
```

| Ayar | Tip | Varsayılan | Açıklama |
| --- | --- | --- | --- |
| `shuffle_mode` | string | `"points"` | `off`, `streak`, `interval` veya `points` |
| `shuffle_streak_round` | int | `3` | `streak`: bir taraf üst üste bu kadar raunt kazanınca karıştırır |
| `shuffle_interval_round` | int | `5` | `interval`: son karıştırmadan bu kadar raunt sonra karıştırır |
| `shuffle_points_ratio` | float | `0.3` | `points`: güçlü takım zayıf takımdan bu oranda öndeyse karıştırır (`0.3` = %30) |
| `shuffle_points_min_round` | int | `3` | `points`: son karıştırmadan beri geçmesi gereken en az raunt |
| `shuffle_cmd` | string | `"css_shuffle,css_karistir"` | Karıştırma komutları, virgülle ayrılır |
| `shuffle_cmd_flag` | string | `"@css/generic,@css/ban"` | Karıştırma komutunun flagleri |
| `shuffle_debug_cmd` | string | `"css_debugshuffle"` | Döküm komutları, virgülle ayrılır |
| `shuffle_debug_flag` | string | `"@css/root"` | Döküm komutunun flagleri |
| `disable_valve_balance` | bool | `true` | `mp_autoteambalance 0` ve `mp_limitteams 0` yapar |
| `disable_changeteam` | bool | `true` | Oyuncular kendi takımını değiştiremez, katılan oyuncu uygun takıma alınır |
| `disable_select_spec` | bool | `true` | Oyuncular izleyiciye geçemez |
| `shuffle_spec_immune_flag` | string | `"@css/ban"` | Bu flaglere sahip oyuncular izleyiciye geçebilir; boş bırakılırsa herkes geçebilir |
| `shuffle_min_players` | int | `4` | Altındayken eklenti hiçbir şeye karışmaz (en az 2) |
| `shuffle_priority` | int | `1` | Tek sayıda oyuncu varken +1 üstünlüğün verileceği taraf: `0` kapalı, `1` skorda geride olan takım, `2` T, `3` CT. Karıştırmada, otomatik eşitlemede ve sunucuya katılan oyuncuyu yerleştirirken kullanılır |
| `shuffle_limitteams` | int | `2` | Takımlar arası oyuncu farkı bu sayıya ulaşınca eşitlenir (en az 2) |
| `rating_prior_rounds` | int | `30` | Yeni oyuncunun kendi oyununun sunucu ortalamasını geçmesi için gereken raunt sayısı |
| `rating_memory_rounds` | int | `500` | Puanın yaklaşık kaç yakın raundu hatırladığı; eski rauntların etkisi azalır |
| `rating_inactive_days` | int | `30` | Bu kadar gün oynamayan oyuncunun puanı yeni oyuncu kadar belirsiz hale gelir |
| `rating_economy_weight` | float | `0.35` | Ekipman değeri farkının kill'e etkisi (pistole tüfekle kill az, tüfeğe pistolle kill çok sayılır), `0` = kapalı |
| `rating_health_weight` | float | `0.3` | Can farkının kill'e etkisi (22 canla 100 canlıyı öldürmek çok sayılır), `0` = kapalı |
| `rating_style_weight` | float | `1` | Kafa, duvar arkası, noscope, smoke içi, kör ve havada kill bonuslarının çarpanı, `0` = kapalı |
| `rating_damage_share` | float | `0.35` | Kill değerinin, ölen oyuncuya hasar veren herkese bölünen kısmı |
| `rating_flash_share` | float | `0.15` | Kill değerinin flash asistine verilen kısmı |
| `rating_trade_window` | float | `4` | Ölümün trade sayılacağı süre (saniye) |
| `rating_trade_refund` | float | `0.5` | Ölüm trade edilince ceza puanından geri verilen kısım |
| `rating_multikill_bonus` | float | `0.03` | Tek canda ilkinden sonraki her kill için ek değer |
| `rating_clutch_bonus` | float | `0.04` | Kazanılan clutch'ta ilkinden sonraki her rakip için ek değer (1v3 = 2 ×) |
| `rating_round_end_share` | float | `0.5` | Raunt bittiğinde kalan kazanma şansından hayattaki oyunculara bölünen kısım |
| `rating_learn` | bool | `true` | Kazanma şansı modelinin sunucu rauntlarından öğrenmesi |
| `shuffle_tolerance_ratio` | float | `0.15` | Bu orana kadar güç farkı dengeli sayılır (`0.15` = %15) |
| `shuffle_announce` | bool | `true` | Karıştırmayı sohbetten herkese duyurur |

Mesajlar `lang/tr.json` / `lang/en.json` üzerinden düzenlenebilir.

## Puanlama

Rauntun her anında yaşayan oyuncu sayısına, bombanın kurulu olup olmadığına ve iki tarafın ekipmanına göre bir T kazanma şansı vardır. Bir kill bu şansı değiştirdiğinde değişim kill'in değeridir:

```
kill değeri = kazanma şansı değişimi
öldüren     = değer × (1 - hasar payı - flash payı) × ekonomi × can × stil
hasar       = değer × hasar payı, ölene verilen hasara göre bölünür
flash       = değer × flash payı, flash asistine
ölen        = -değer × ekonomi (trade edilirse yarısı geri gelir)
```

5v5 açılış kill'i yaklaşık 0.23, 5v1'in son kill'i neredeyse 0, 1v2'deki kill yaklaşık 0.32 değerindedir. Kalan şanstan bomba kuran, imha eden ve raunt sonunda hayatta olanlar pay alır.

Raunt toplamı güven aralığı olan bir puanı besler (Kalman filtresi, Glicko ve TrueSkill'in temel fikri). Puan `1.00` = sunucu ortalaması olacak şekilde gösterilir. Kaydı olmayan oyuncu `1.00` sayılır.

Oyuncular güçlüden zayıfa sıralanır ve teker teker o an puanı düşük olan takıma verilir, oyuncu sayıları eşit tutulur. Ardından iki takım arasında oyuncu takaslanarak fark daha da küçültülür. Zayıf takıma göre fark `shuffle_tolerance_ratio` altındaysa kimse oynatılmaz. Oyuncu sayısı tekse fazla oyuncu `shuffle_priority` ile seçilen tarafa verilir.

## Kullanım Örneği

```
!shuffle
```

> `Takımlar raunt sonunda karıştırılacak.`
> Raunt sonunda: `Takımlar karıştırıldı (manuel), 4 oyuncu yeni raunt başında yer değiştirecek.`

## Notlar

- İstatistikler `players/<steamid>.json` dosyalarında kalıcı tutulur; oyuncu sunucuya her döndüğünde geçmişiyle gelir. Kazanma şansı modeli `model.json` dosyasında tutulur.
- Eski sürümden güncelleme: config yeni düzende yeniden yazılır (eski dosya `TeamShuffle.v1.json` olarak saklanır) ve her oyuncunun puanı, sunucuya ilk girişinde eski kill/ölüm kaydından başlatılır.
- Eklenti warmup sırasında ve oyuncu sayısı `shuffle_min_players` altındayken hiç çalışmaz; oyuncular istediği takıma serbestçe geçer.
- Engeller sadece oyuncunun kendi `jointeam` komutuna uygulanır; admin ve diğer eklentilerin takım değişimleri engellenmez.
- Botlar karıştırmaya ve puanlamaya dahil edilmez.
