# <img src="assets/logo.svg" width="40" alt=""> MicBoost

Kısık mikrofonu yükselten ve arka plan gürültüsünü engelleyen küçük bir Windows uygulaması. Ses uygulamanın içinde, bilgisayarında işlenir.

Kendi ihtiyacım için yaptım: Razer Barracuda X kulaklığımın sesi Discord'da çok kısık gidiyordu.

![MicBoost ana penceresi](assets/screenshot.png)

- **Gürültü engelleme:** Kapalı, Standart veya Güçlü (konuşmazken tam sessiz)
- **Kazanç:** 0 ile +30 dB arası, patlamayı önleyen limiter ile
- Sürücü destekliyorsa Windows ve üretici ses efektlerini atlar
- Gizli simgelerde çalışır, istersen Windows ile başlar

## Kurulum

Gerekenler: Windows 10/11 x64, [VB-CABLE](https://vb-audio.com/Cable/), [.NET 10 SDK](https://dotnet.microsoft.com/download) ve [Rust](https://rustup.rs/).

```powershell
dotnet publish -c Release -o "$env:LOCALAPPDATA\Programs\MicBoost"
& "$env:LOCALAPPDATA\Programs\MicBoost\MicBoost.exe"
```

## Discord ayarı

1. MicBoost'ta mikrofonunu ve çıkış olarak `CABLE Input`'u seç.
2. Discord'da giriş aygıtını `CABLE Output` yap.
3. Discord'un otomatik kazancını kapat. Gürültü engellemeyi yalnızca bir yerde aç: ya MicBoost'ta ya da Discord'da (Krisp).
4. Konuşurken "Giden" göstergesi -12 ile -6 dB arasına gelecek şekilde kazancı ayarla.

VB-CABLE kurulumu Windows'un varsayılan ses çıkışını değiştirebilir. Değiştirdiyse kulaklığını yeniden varsayılan yap, yoksa bilgisayarın sesi de Discord'a gider.

## Teşekkür

Gürültü engelleme, Xiph'in [RNNoise](https://gitlab.xiph.org/xiph/rnnoise) modelinin Rust sürümü olan [nnnoiseless](https://github.com/jneem/nnnoiseless) (BSD-3-Clause) ile yapılır.
