# REZ-101: Mapa wpływu zmiany początku tygodnia

Zakres: skutki przyjęcia w `GET /rooms` reguły z planu (`.plans/REZ-101.md`): tydzień finansowy od poniedziałku 06:00 do następnego poniedziałku 06:00 (bez końca), osobno w strefie każdego biura.
Punkt odniesienia w kodzie: dziś wszystkie istniejące definicje tygodnia zaczynają tydzień w poniedziałek o 00:00 (lub w poniedziałek jako datę, bez godziny).
Kod nie był zmieniany. Testy nie były uruchamiane. Ustalenia wynikają z przeczytanego kodu, a skutki dla testów zostały wyliczone ręcznie.

Legenda:
- **Ustalenie**: wynika wprost z kodu lub dokumentów w repozytorium.
- **Przypuszczenie**: wniosek, którego nie da się potwierdzić bez dodatkowych danych (OpenWiki, sygnatura DLL, decyzja biznesowa, przyszłe zadania).

## Wniosek przekrojowy

- **Ustalenie:** `BookingService` (`api/src/Rezerwo.Api/Bookings/BookingService.cs:41-42`, `:119-120`) odrzuca rezerwacje spoza godzin pracy biura (seed: 08:00–20:00). Rezerwacje utworzone przez API nie mogą więc zaczynać się między poniedziałkiem 00:00 a 06:00 czasu lokalnego. Seed tworzy rezerwacje między 09:00 a 15:00 UTC, czyli też w godzinach pracy.
- **Ustalenie:** różnica między tygodniem od 00:00 a tygodniem od 06:00 ujawnia się głównie w tym, **który tydzień jest „bieżący”**, gdy zapytanie przychodzi między poniedziałkiem 00:00 a 06:00 czasu lokalnego. Według reguły z planu API pokaże wtedy poprzedni tydzień, a raport z `rezerwo-reports` już nowy.
- **Przypuszczenie:** rezerwacje dodane z pominięciem `BookingService` (bezpośredni zapis do bazy, import, narzędzie `api/tools/DbAdmin`) albo przyszła zmiana godzin pracy mogą trafić w okno pon. 00:00–06:00. Wtedy liczniki różniłyby się także dla tego samego tygodnia.

---

## rezerwo-app

### Bezpośrednio zmieniane przez plan

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14-44` | `RoomsController.List` | Miejsce nowej logiki. Kontroler nie ma dziś `TimeProvider` w konstruktorze (`RoomsController(Db db)`), a zapytanie nie łączy tabeli `offices`, więc nie zna strefy biura. Trzeba dodać JOIN albo osobne zapytanie i wstrzyknąć `TimeProvider`. | Ustalenie |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:78-86` | `RoomRow` (rekord `file`) | Brakuje `time_zone`. Projekcja musi się zmienić. | Ustalenie |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Nowe pole zmienia kontrakt JSON `GET /rooms`. `Room` jest używany tylko w `RoomsController.List`; `AdminRoomsController` go nie zwraca. Zmiana nie wycieknie do innych tras. | Ustalenie |
| `api/src/Rezerwo.Api/Program.cs:10` | rejestracja `TimeProvider` | `TimeProvider.System` jest już zarejestrowany jako singleton, więc wstrzyknięcie nie wymaga zmian w DI. | Ustalenie |

### Istniejące definicje tygodnia (kolizja z regułą 06:00)

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `OccupancyWindow.ForOffice` | Liczy tydzień od poniedziałku **00:00** w strefie biura. Nie ma wywołań w kodzie produkcyjnym, tylko w teście. Użycie go do REZ-101 dałoby granicę 00:00 zamiast 06:00. | Ustalenie |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10-17` | `Office_local_midnight_rotates_the_bucket` | Oczekuje początku tygodnia w `2026-12-13T23:00:00Z` (pon. 00:00 w Warszawie). Jeśli ktoś „ujednolici” `OccupancyWindow` do 06:00, test przestanie przechodzić (oczekiwany początek: `2026-12-14T05:00:00Z`). Bez zmiany `OccupancyWindow` test pozostaje zielony. | Ustalenie |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-12` | `OccupancyCacheKey.ForOffice` | Kubełki 7-dniowe od epoki `2025-01-06` (poniedziałek), liczone **po dacie lokalnej**, bez godziny. Nie da się nimi wyrazić granicy 06:00. Brak wywołań w kodzie. | Ustalenie |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `BookingExportKey.Build` | Klucz według **tygodnia ISO** (pon. 00:00 lokalnie). Brak wywołań w kodzie. Jeśli eksporty zaczną grupować dane tym kluczem obok licznika z REZ-101, okno pon. 00:00–06:00 trafi do innego tygodnia. | Ustalenie (kod) / Przypuszczenie (przyszłe użycie) |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:46-75` | `RoomsController.Availability` + `FinanceWeek.LocalDay`, `FinanceWeek.FollowingMidnightUtc` | Jedyne użycie `Rezerwo.Finance.Weeks`. Wyznacza granice **dnia**, nie tygodnia. Plan nie zmienia tej trasy. Wynik `LocalDay` trafia do `FollowingMidnightUtc(day, zone)`. | Ustalenie |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek` | Nie wiadomo, czy biblioteka ma metodę dla granic tygodnia finansowego (06:00) i czy `LocalDay` zwraca dzień lokalny, czy chwilę UTC. Sygnatury nie były sprawdzane (LSP nie był uruchamiany). | Przypuszczenie |

### Niezależne od początku tygodnia

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `RecurrenceSlot.NextWeeklyOccurrence` | Dodaje 7 dni, nie zależy od początku tygodnia. Brak wpływu. | Ustalenie |
| `api/src/Rezerwo.Api/Billing/BillingService.cs:72,102` | zapytania `strftime('%Y-%m', …)` | Rozliczenie miesięczne. Brak wpływu. | Ustalenie |

### Testy i CI

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `ApiFactory.Clock` | Domyślnie `2026-12-01T09:00:00Z` (wtorek). Tydzień finansowy Warszawy: `2026-11-30T05:00Z`–`2026-12-07T05:00Z`, Lizbony: `2026-11-30T06:00Z`–`2026-12-07T06:00Z`. | Ustalenie (wyliczenie) |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:8`, pętla `upcomingBookings` | `SeedAsync` | Seed tworzy 20 rezerwacji od „jutra” względem zegara (sale 1–5, 4 dziennie). Przy domyślnym zegarze wpadają w bieżący tydzień, więc test z dokładnymi licznikami musi izolować dane albo przestawić zegar przed seedem. Plan to przewiduje. | Ustalenie |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:16,36-37` | testy `/rooms` | Odczytują `name` i `id` jako `JsonElement`. Nowe pole ich nie zepsuje. | Ustalenie |
| `.github/workflows/rooms-ci.yml` | joby `Unit`, `E2E` | Rooms CI uruchamia tylko `vitest` w `web` i Playwright w `rezerwo-e2e`. **Testy .NET (w tym planowane `WeeklyRoomCountTests`) nie są uruchamiane w CI**. Sprawdza je tylko `./check.sh api` lokalnie. | Ustalenie |

### Frontend (poza zakresem REZ-101)

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `web/packages/api-client/src/index.ts:48-53` | `ApiRoom`, `mapRoom` | Mapowanie wybiera konkretne pola, więc nowe pole jest pomijane. Brak awarii. | Ustalenie |
| `web/apps/admin/components/occupancy-caption.ts:7-13` | `occupancyCaption` | Podpis „pon.–niedz.” liczony po datach. Nie jest nigdzie importowany. Jeśli panel (osobne zadanie) pokaże licznik z tym podpisem, podpis nie będzie zgodny z oknem pon. 06:00–pon. 06:00. | Ustalenie (brak użycia) / Przypuszczenie (przyszłe zadanie) |

---

## rezerwo-e2e

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `tests/api-rooms.spec.ts:3-24` | `GET /rooms zwraca uzgodniony zestaw pól sali` | Sprawdza **dokładny** zestaw kluczy sali. Po dodaniu `weekly_booking_count` test **nie przejdzie**, jeśli zostanie uruchomiony z `REZERWO_API_URL`. | Ustalenie |
| `playwright.config.ts:22-24` | projekt `api` | Projekt `api` istnieje tylko przy ustawionym `REZERWO_API_URL`. W Rooms CI ta zmienna nie jest ustawiona, więc kontrakt API **nie jest sprawdzany w CI** i regresja nie będzie widoczna na karcie Checks. | Ustalenie |
| `tests/fixtures/occupancy-response.ts:1-10` | `occupancyAt`, `occupancyResponse` | Zakłada tydzień od pon. 00:00: o `2026-12-13T23:00:00Z` (pon. 00:00 Warszawa) liczy 1 z 2 rezerwacji. Według reguły 06:00 bieżący jest wtedy jeszcze tydzień `2026-12-07T05:00Z`–`2026-12-14T05:00Z`, więc obie rezerwacje się liczą (2). Pole nazywa się `bookings_in_week`, a nie `weekly_booking_count`. Fixture nie jest importowany w żadnym teście, więc dziś niczego nie psuje. | Ustalenie (kod, wyliczenie) |
| `tests/fixtures/admin-kpi.json` | `summaryGroups`, `nextGroupAt` | Grupy według tygodnia ISO (`2026-P53`, `2027-P01`), zmiana grupy o `2027-01-04T00:00:00+01:00`. Według reguły 06:00 zmiana nastąpiłaby o 06:00. Nie jest używany. | Ustalenie |
| `tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek: 1` | Poniedziałek jako pierwszy dzień tygodnia, bez godziny. Zgodne z obiema regułami. Nie jest używany. | Ustalenie |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Grupowanie po dacie poniedziałku (`2026-12-07` dla `2026-12-10`). Granicy 06:00 nie da się wyrazić datą. Nie jest używany. | Ustalenie |
| `tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Poniedziałek tygodnia po dacie. Nie jest używany. | Ustalenie |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | Powtarzanie co 7 dni. Brak wpływu. | Ustalenie |
| `tests/admin-rooms.spec.ts:11-16` | nagłówki tabeli „Sale biura” | Sprawdza dokładne nagłówki kolumn. REZ-101 nie zmienia UI. Przyszłe zadanie z licznikiem w panelu musi zaktualizować ten test. | Ustalenie / Przypuszczenie (przyszłe zadanie) |
| `tests/booking.spec.ts` | scenariusze rezerwacji | Brak związku z tygodniem. Brak wpływu. | Ustalenie |

---

## rezerwo-reports

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `definicje.md:5-11` | „Week”, „Bookings in a week” | Tydzień definiuje jako **pon. 00:00 – koniec niedzieli** w strefie biura i wymaga, aby inne systemy pokazujące tę metrykę dawały te same wyniki. Reguła 06:00 z planu jest z tym sprzeczna. Między pon. 00:00 a 06:00 API i raport pokażą różne tygodnie. | Ustalenie |
| `definicje.md:21-23` | „Field name in other systems” | Wymaga nazwy pola `bookings_in_week` w API i eksportach. Plan używa `weekly_booking_count`. To sprzeczność nazewnicza niezależna od początku tygodnia. | Ustalenie |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Granice od pon. 00:00 do następnego pon. 00:00 (lokalnie, przeliczone na UTC). REZ-101 tego nie zmienia, więc raport i API będą się różnić w oknie opisanym wyżej. | Ustalenie |
| `raport_tygodniowy.py:37-67` | `rows_for_report` | Liczy tylko `status = 'confirmed'` według `starts_at_utc`, z początkiem włącznie i końcem wyłącznie. Zgodne z planem poza godziną startu tygodnia. | Ustalenie |
| `raport_tygodniowy.py:70-72` | `rows_as_json` | Klucz `bookings_in_week`. Zobacz sprzeczność nazw. | Ustalenie |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Wymaga nowego tygodnia o pon. 00:30. Przy przeniesieniu reguły 06:00 do raportu test przestanie przechodzić. Bez zmiany raportu pozostaje zielony, ale jest sprzeczny z zachowaniem API. | Ustalenie |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | Granice o północy (także przy zmianie czasu 2026-03-29). Przy regule 06:00 te same rezerwacje (niedziela 23:59:59 i poniedziałek 00:00) obie należałyby do tego samego tygodnia, więc asercje `== 1` by nie przeszły. | Ustalenie (wyliczenie) |
| `exports/finance_partition.py:4-9` | `partition_key` | Kubełki 7-dniowe od epoki `2025-01-06`, liczone po dacie. Nazwa „finance” sugeruje tydzień finansowy, ale granica jest w poniedziałek o północy (datą). Nie da się nim wyrazić granicy 06:00. | Ustalenie (kod) / Przypuszczenie (że ma się zgadzać z tygodniem finansowym) |
| `tests/test_export_contract.py:6-8` | `test_first_batch_after_holiday_rotates_partition` | Rotacja partycji w dniu `2025-01-13` (poniedziałek). Bez zmiany `partition_key` brak wpływu. | Ustalenie |
| `sql/manager_digest.sql` | CTE `cutoff` | Poniedziałek po dacie lokalnej (`booking_day_local`). Rezerwacja z pon. 00:00–06:00 trafiłaby do nowego tygodnia, a według reguły 06:00 do poprzedniego. Tabela `room_occupancy_day` nie występuje w schemacie aplikacji. | Ustalenie (kod) / Przypuszczenie (źródło tabeli) |
| `sql/office_utilization.sql` | `date_trunc('week', …)` | Składnia PostgreSQL (tydzień ISO od pon. 00:00), tabela `booking_fact`. Nie pasuje do zasady „tylko schemat SQLite”. Nie jest uruchamiany przez testy. | Ustalenie |
| `sql/room_history.sql` | `strftime('%Y-P%W', …)` | Numer tygodnia SQLite `%W` (poniedziałek, tydzień 00 przed pierwszym poniedziałkiem roku). Różni się od tygodnia ISO i od tygodnia finansowego, szczególnie na przełomie roku. | Ustalenie |
| `sql/data_freshness.sql`, `exports/rolling_activity.py` | `seen_last_week`, `last_week_activity` | Okno kroczące 7 dni. Brak wpływu. | Ustalenie |

---

## Otwarte kwestie do decyzji

1. Która definicja tygodnia obowiązuje dla „liczby rezerwacji w tygodniu”: tydzień finansowy z OpenWiki (pon. 06:00) czy `definicje.md` (pon. 00:00)? Bilet REZ-101 nie podaje godziny. **Przypuszczenie:** jeśli wygrywa OpenWiki, `definicje.md` i `raport_tygodniowy.py` (z testami) wymagają osobnej zmiany. Jeśli wygrywa `definicje.md`, trzeba poprawić plan.
2. Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, fixture e2e)?
3. Kontrakt `GET /rooms` w `rezerwo-e2e/tests/api-rooms.spec.ts` trzeba zaktualizować razem z API, bo inaczej projekt `api` przestanie przechodzić lokalnie. W CI to się nie ujawni.
4. Statusy rezerwacji: bilet wyklucza tylko anulowane, a plan i raport liczą tylko `confirmed`. Przy innych wartościach `bookings.status` wyniki się rozejdą. **Przypuszczenie:** dziś seed używa tylko `confirmed` i `cancelled`, więc skutek jest teoretyczny.
5. Sygnatury `FinanceWeek` w `api/lib/Rezerwo.Finance.Weeks.dll`: nie były sprawdzane.
