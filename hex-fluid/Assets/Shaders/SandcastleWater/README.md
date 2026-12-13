# Sandcastle Water (HexFluid)

Sakin, stilize ve Sandcastle tarzı bir su. Eski su (`FlowingWater.shader`) **olduğu gibi duruyor**;
bu ikinci bir görünüm. İkisi de aynı taşkını oynatıyor.

Su **hex'lerin içinde duruyor**: her duvardan biraz içeride biter, suyun bir sonraki tile'a
devam ettiği kenarda ise boşluk yoktur. Beyaz köpük/kenar çizgisi yok. Yüzeyi gerçek bir
**dalga simülasyonu** oynatır: dalgalar duvarlara çarpar ve geri döner.

## Nasıl açılır / kapanır

`HexBoard` üzerindeki **WaterSimulation** → **Water Style**:

| Style | Shader | Materyal |
|---|---|---|
| Classic | `HexFluid/FlowingWater` | `Resources/FlowingWater.mat` (veya `flowMaterial`) |
| Sandcastle | `HexFluid/SandcastleWater` | `Resources/SandcastleWater.mat` (veya `sandcastleMaterial`) |

Play modda değiştirilebilir: su yüzeyi aynı taşkınla yeni stilde hemen yeniden kurulur.
`Sandcastle Verts Per Hex` (varsayılan 12) mesh sıklığı; Classic hep 8 kullanır.

Eski halin dondurulmuş kopyası: `Assets/Shaders/Backup/FlowingWater_Backup_2026-12-13.shader`
(`HexFluid/Backup/FlowingWater 2026-12-13`) ve `.mat`'ı. Oyun bunları kullanmaz; sadece geri dönmek için.

## URP şartları (zorunlu)

Shader sahnenin derinliğini ve rengini okur. Bunlar kapalıysa derinlik rengi ve kırılma çalışmaz:

- **Depth Texture**: URP Asset (`Assets/Settings/PC_RPAsset`) → Rendering → *Depth Texture* = On
- **Opaque Texture**: aynı yerde → *Opaque Texture* = On

İkisi de `PC_RPAsset`'te açık. Başka bir URP Asset'e geçersen orada da aç. Kamerada
"Depth/Opaque Texture" ayarı *Use Pipeline Settings* olmalı.

Shader Transparent kuyruğunda, ZWrite kapalı.

## Neden Shader Graph değil de HLSL?

`.shadergraph` dosyaları elle güvenilir şekilde yazılamıyor (Unity'nin iç JSON formatı).
Aynı katmanlı yapı, her katman ayrı bir include'da olacak şekilde elle yazılmış URP HLSL ile
kuruldu. İstenirse her `.hlsl` fonksiyonu bir Shader Graph *Custom Function* node'una bağlanabilir.

## Dosyalar ve katmanlar

| Dosya | İçerik |
|---|---|
| `SandcastleWater.shader` | Properties (gruplu), vertex/fragment; katmanları birleştirir |
| `SandcastleWaterInput.hlsl` | Tüm property'ler (`UnityPerMaterial`, SRP Batcher uyumlu) ve texture'lar |
| `SandcastleWaterCore.hlsl` | Noise, akış noise, taşkın haritası, **hex SDF + kenar maskesi**, debi, **simülasyon okuma** |
| `SandcastleWaves.hlsl` | Hafif Gerstner şişmesi, detay dalgacıkları (2 katman) |
| `SandcastleSurface.hlsl` | Derinlik rengi (Beer-Lambert), eğim ışığı, fresnel/yansıma/highlight, kırılma, parıltı |
| `Scripts/Logic/WaterSurfaceSim.cs` | **Dalga simülasyonu** (C#, height field + dalga denklemi) |

## Dalga simülasyonu (WaterSurfaceSim)

Taşkının üstüne kare hücrelerden bir yükseklik alanı kurulur (`Cells Per Hex`, varsayılan 11)
ve her karede 2B **dalga denklemi** çözülür:

- **Duvarlar yansıtır**: su olmayan hücreler (duvarın ötesi, duvar boşluğu, henüz su gelmemiş
  yer) katıdır. Dalga oraya çarpınca geri döner; hex'in içinde ileri geri çalkalanır.
  Suyun devam ettiği kenardan ise dalga bir sonraki tile'a geçer.
- **Enerji kaynakları**:
  - küçük rastgele dokunuşlar: her biri halka gibi yayılıp duvarlardan seker;
  - akıntı yönünde itilen hafif bir **şişme** (slosh): duvara vurup geri döner, debi
    arttıkça güçlenir;
  - **taşkın cephesi**: su bir yere ulaştığında küçük bir kabarma ile gelir.
- Sonuç her kare `_SimMap` texture'ı olarak shader'a gider; **vertex'leri yukarı aşağı oynatır**
  ve normal/ışığı üretir (yukarıdan bakınca hareketi okutan şey eğim ışığı ve tepe/çukur tonu).
- Oyun duraklayınca (hit-stop, `deltaTime = 0`) su da durur.

Ayarlar: **WaterSimulation → Sandcastle Surface** (play modda canlı değiştirilebilir):

| Ayar | Etkisi |
|---|---|
| `Wave Speed` | Dalganın hızı (hex/sn) |
| `Damping` | Ne kadar çabuk sönsün; düşük = daha uzun seker |
| `Drops Per Tile Per Second`, `Drop Height`, `Drop Radius` | Rastgele dokunuşlar |
| `Slosh Force`, `Slosh Period`, `Slosh Wavelength` | Akıntı yönündeki çalkalanma |
| `Front Surge` | Cephe gelirken kabarma |
| `Max Height` | Yükseklik sınırı |

## Shader katmanları

1. **Derinlik rengi**: `transmittance = exp(-depth * _Absorption)`; sığda zemin turkuaz tonla,
   derinde `_DeepColor`. `_DepthCap` tile aralarındaki koyu çizgileri sınırlar.
2. **Havuz (Basin)**: `_WallInset` suyun duvarlardan ne kadar içeride biteceği (hex boyutu
   cinsinden), `_EdgeSoftness` kenarın yumuşaklığı, `_EdgeDarken` duvar dibinde hafif
   koyulaşma (su hex'e "oturmuş" görünür). Sadece kalıcı duvarlarda; suyun devam ettiği
   kenarda boşluk olmaz.
3. **Simüle dalgalar**: `_SimHeightScale` (vertex yüksekliği), `_SimNormalStrength`,
   `_SimCrestShade` (tepe açık / çukur koyu), `_SlopeShade` (ışığa bakan yamaç açık).
4. **Hafif şişme**: 3 Gerstner dalgası, çok düşük genlik (`_WaveAmplitude`).
5. **Detay**: akışla kayan iki noise katmanı.
6. **Yansıma**: fresnel + sky/reflection probe + stilize highlight (`_LightDir`).
7. **Kırılma**: tek Scene Color sample, normal ile kaydırma (zemin dalgayla oynar).
8. **Parıltı**: iki kayan noise çarpılıp eşiklenir; debi ile artar.

## Veri akışı (C# → shader)

Su, taşkın başına **tek bir mesh** (`WaterBody`). Tüm desenler board uzayında hesaplanır,
hex sınırında kırılma olmaz; tek draw call.

`WaterSimulation` taşkını planlar → `WaterBody.Build(..., edgeBlocked, surfaceSim)` şunları
bake eder ve **MaterialPropertyBlock** ile verir:

- `_FloodMap` (Classic ile ortak): R = varış zamanı, G = kuruya işaretli mesafe, BA = akıntı yönü.
- `_HexData`: hex başına bir texel (`q - qMin`, `r - rMin`), point sample:
  - **R = `_EdgeMask`**: bit `d` = `d` yönündeki kenar kalıcı duvar (0 NE, 1 SE, 2 S, 3 SW,
    4 NW, 5 N). Duvar = bariyer/harita duvarı/blocklayan eşya, ya da komşu hiç su almıyor / board dışı.
  - **G = debi**: kaynak 1; bölünce zayıf, birleşince güçlü.
  - **B = varış adımı**, **A = 1** tile su alıyorsa.
- `_HexRect`, `_HexSize`.
- `_SimMap`, `_SimRect`, `_SimTexel`: `WaterSurfaceSim` her kare günceller.

### Debi / akış parametreleri

| Property | Anlamı |
|---|---|
| `_FlowRate` (0..1) | Global çarpan. Yerel canlılık = `saturate(_FlowRate * debi)`; şişme, detay, parıltı ve simülasyondaki çalkalanma/dokunuş gücü bununla ölçeklenir |
| `_FlowDirection` (dünya xz) | Ek akış yönü. `_FlowDirectionBias` = 0 iken su taşkının kendi akıntısını izler |

```csharp
var body = FindFirstObjectByType<HexFluid.WaterBody>();
body.SetFlowRate(0.9f);                        // daha çalkantılı
body.SetFlowDirection(new Vector2(1f, -0.5f)); // _FlowDirection (Bias > 0 iken etkili)
```

## Ayar ipuçları

- Daha hareketli: `Drop Height` ↑, `Slosh Force` ↑, `Damping` ↓; görünürlük için `_SlopeShade` ↑.
- Daha sakin: tersi; ya da `_SimHeightScale` / `_SimCrestShade` ↓.
- Su hex'te daha küçük/büyük: `_WallInset`.
- Tile aralarındaki koyu çizgiler: `_DepthCap` ↓ veya `_Absorption` ↓.
- Parıltı istemiyorsan: `_GlintIntensity` = 0.

## Performans

- Simülasyon CPU'da; hücre sayısı taşkın alanına bağlı (test seviyesinde ~94×104, yalnızca
  ıslak hücreler hesaplanır). Grid en fazla 256×256. Ağır gelirse `Cells Per Hex` ↓.
- Shader: 3 Gerstner, 2 detay noise × 3 sample, 5 `_SimMap` sample, 1 Scene Color + 2 Scene
  Depth sample, 6 küçük `Load`.
