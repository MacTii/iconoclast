<div align="center">

# ⚡ Iconoclast

**Darmowy, otwarty menedżer i debloater Androida sterowany przez ADB.**
Odzyskaj kontrolę nad urządzeniem, które producent traktuje jak swoje.

[![.NET](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/UI-Avalonia%2011-884DFF)](https://avaloniaui.net/)
[![Platform](https://img.shields.io/badge/platforma-Windows%20%7C%20Linux%20%7C%20macOS-informational)](#)
[![License: MIT](https://img.shields.io/badge/licencja-MIT-green.svg)](LICENSE)
[![PRs welcome](https://img.shields.io/badge/PR-mile%20widziane-brightgreen.svg)](#-wsp%C3%B3%C5%82praca)

> **Każda zmiana jest odwracalna.** Odinstalowanie, wyłączenie i przywrócenie aplikacji trafia do trwałego dziennika (SQLite) i da się cofnąć — także po ponownym uruchomieniu programu. Żaden pakiet nie znika bezpowrotnie bez Twojej decyzji.

![Zrzut ekranu Iconoclast w trybie demo](docs/screenshot-demo.png)

</div>

---

## Spis treści

- [Dlaczego Iconoclast](#dlaczego-iconoclast)
- [Funkcje](#funkcje)
- [Wymagania](#wymagania)
- [Szybki start](#szybki-start)
- [Architektura](#architektura)
- [Plan rozwoju](#plan-rozwoju)
- [Bezpieczeństwo](#bezpieczeństwo)
- [Współpraca](#-współpraca)
- [Licencja](#licencja)

## Dlaczego Iconoclast

Istniejące narzędzia albo są zamknięte i tylko na Windows (ADB AppControl — lepsze funkcje za paywallem), albo skupiają się wyłącznie na debloacie (UAD-ng, Canta). Iconoclast łączy jedno i drugie i stawia na **uczciwość**: diagnoza, rekomendacja, ocena ryzyka i **pełne cofanie zmian** — zamiast „magicznego czyszczenia", które aplikacje i tak odbudują.

|                              | Iconoclast | ADB AppControl | UAD-ng |
| ---------------------------- | :--------: | :------------: | :----: |
| Darmowe i open source        |     ✅      |    częściowo    |   ✅    |
| Debloat z oceną ryzyka       |     ✅      |       ✅        |   ✅    |
| Pełny dziennik + cofanie     |     ✅      |       ⚠️        |   ⚠️    |
| Diagnostyka baterii/pamięci  |     ✅      |       ✅        |   ❌    |
| Cross-platform (Win/Lin/Mac) |  ✅ (plan)  |       ❌        |   ✅    |
| Moduł iOS                    |  ✅ (plan)  |       ❌        |   ❌    |

## Funkcje

- 📱 **Wykrywanie urządzeń** ADB + odczyt producenta, modelu i wersji Androida.
- 📦 **Lista pakietów** z podziałem na systemowe / użytkownika i stanem (włączona, wyłączona, odinstalowana-do-przywrócenia).
- 🗑️ **Odinstalowanie dla użytkownika** (`pm uninstall -k --user 0`) oraz **przywracanie** (`cmd package install-existing`) — bez resetu telefonu.
- 🔌 **Wyłączanie / włączanie** aplikacji, których nie chcesz usuwać.
- 🎚️ **Ocena ryzyka** przy każdej aplikacji (skala UAD-ng): `Można usunąć` · `Zaawansowane` · `Tylko dla ekspertów` · `Nie usuwać`.
- 🧹 **Bezpieczne przycięcie cache** (`pm trim-caches`) — nie kasuje danych aplikacji.
- 🔋 **Raport baterii** (`dumpsys battery`) i **pamięci** (`df /data`).
- ↩️ **Dziennik i cofanie** każdej zmiany, trwale w SQLite.
- 🧪 **Tryb demo** (`--demo`) — obejrzyj interfejs bez podłączonego telefonu.

## Wymagania

- **.NET 11 SDK**
- **adb** — program szuka go w kolejności:
  1. `tools/adb/adb.exe` obok aplikacji (zalecane — dołączona, znana wersja),
  2. zmienna środowiskowa `ICONOCLAST_ADB`,
  3. `adb` w `PATH`.
- Na telefonie: **Opcje programisty → Debugowanie USB** i zaakceptowany komputer.
  Xiaomi dodatkowo: *Debugowanie USB (ustawienia zabezpieczeń)*.

## Szybki start

```bash
git clone https://github.com/MacTii/iconoclast.git
cd iconoclast
dotnet build

# tryb demo — bez telefonu, dane przykładowe
dotnet run --project src/Iconoclast.App -- --demo

# normalnie — podłącz telefon i uruchom
dotnet run --project src/Iconoclast.App
```

## Architektura

Clean Architecture — zależności wskazują do wewnątrz, biblioteka ADB jest schowana za własnym interfejsem.

```
src/
  Iconoclast.Domain          encje i enumy — zero zależności
  Iconoclast.Application      kontrakty (IDeviceService, IChangeLog, IPackageCatalog)
                             + DeviceManager  (akcja → dziennik → cofanie)
  Iconoclast.Infrastructure   AdvancedSharpAdbClient za IAdb, AndroidDeviceService,
                             SQLite (dziennik), katalog ryzyka, DemoDeviceService
  Iconoclast.App              UI: Avalonia + MVVM (CommunityToolkit.Mvvm)
tests/
  Iconoclast.Infrastructure.Tests   testy parsera wyjścia pm/dumpsys/df
```

Niezmienniki:

- **UI nigdy nie woła `IDeviceService` wprost** — wszystko idzie przez `DeviceManager`, więc każda zmiana jest zapisana i odwracalna.
- **Biblioteka ADB jest schowana za `IAdb`** — parsery `pm`/`dumpsys` testujemy bez urządzenia.
- **`IDeviceService` to jeden kontrakt na platformę** — implementację iOS (`pymobiledevice3`) dołożymy bez przebudowy.

## Plan rozwoju

- [x] MVP: wykrywanie urządzeń, lista aplikacji, odinstaluj/wyłącz/przywróć, dziennik + cofanie
- [x] Diagnostyka baterii i pamięci
- [x] Tryb demo
- [ ] Import bazy pakietów UAD-ng do SQLite (per producent) + profile *Bezpieczny / Zalecany / Agresywny*
- [ ] Rozmiary APK/dane/cache, etykiety i ikony (aplikacja-pomocnik na telefonie)
- [ ] Cofanie aktualizacji aplikacji systemowych, kopie APK, instalacja wsadowa
- [ ] Moduł iOS (diagnostyka) przez `pymobiledevice3`
- [ ] Wbudowany scrcpy, Logcat, konsola ADB, łączenie przez Wi-Fi

## Bezpieczeństwo

Debloating może zepsuć funkcje telefonu, jeśli usuniesz zły pakiet (np. SMS-y, bootloop). Dlatego:

- każda zmiana jest **odwracalna** i zapisana w dzienniku,
- pakiety mają **ocenę ryzyka**, a systemowe krytyczne są oznaczone jako `Niebezpieczne`,
- odinstalowanie dotyczy **tylko użytkownika 0** (`-k`), więc da się je cofnąć bez resetu.

Używasz na własną odpowiedzialność. Przed większymi zmianami zrób kopię zapasową.

## 🤝 Współpraca

Pull requesty mile widziane. Szczególnie przydają się wpisy do katalogu ryzyka dla konkretnych producentów (Samsung One UI, Xiaomi HyperOS, …).

## Licencja

[MIT](LICENSE). Uwaga: jeśli zaimportujesz listę pakietów z UAD-ng (GPL-3.0), rozważ zgodność licencyjną.

---

<sub>Nazwa `Iconoclast` jest wolna na GitHub/NuGet/Flathub/winget, ale istnieje żywy unijny znak towarowy „ICONOCLAST" (EUIPO 010052306) — przy komercjalizacji zweryfikuj klasy w EUIPO eSearch / USPTO TSDR. „Android" to znak towarowy Google; ten projekt nie jest powiązany z Google ani z Android Open Source Project.</sub>
