# REZ-101: Wspólna mapa wpływu (analiza równoległa)

Podstawa: plan `.plans/REZ-101-with-lsp.md` i bilet `tickets/REZ-101.md`.
Mapa powstała z raportów trzech podagentów, po jednym na projekt: `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`. Podagenci pracowali tylko w trybie odczytu i nie czytali poprzedniej analizy.
Nie uruchomiono buildu ani testów. `pytest` nie jest zainstalowany, więc skutki dla testów wyliczono ręcznie z danych w kodzie.
Nie zweryfikowano `api/lib/Rezerwo.Finance.Weeks.dll`, więc sygnatury i semantyka `FinanceWeek` pochodzą tylko z planu.

Oznaczenia: **[U]** to ustalenie wynikające wprost z kodu, **[P]** to przypuszczenie.

## Najważniejsze wnioski

1. **[U]** **Konflikt definicji tygodnia.** Plan liczy tydzień od poniedziałku 06:00 (OpenWiki `finance-week`). `rezerwo-reports/definicje.md:5-11` mówi o poniedziałku 00:00 i (`:3`) wymaga, żeby inne systemy dawały te same wyniki. Pozostałe definicje tygodnia w kodzie też zaczynają się o 00:00.
2. **[U]** **Konflikt nazwy pola.** Plan używa `weekly_booking_count`, a `definicje.md:21-23`, `raport_tygodniowy.py` i fixture e2e używają `bookings_in_week`.
3. **[U]** **Realna różnica wyników zależy od chwili zapytania.** API odrzuca rezerwacje spoza godzin 08:00–20:00 (`BookingService.cs:40-44`, `:118-122`), więc w oknie od poniedziałku 00:00 do 06:00 nie ma rezerwacji utworzonych przez API. Różnica dotyczy więc wyboru bieżącego tygodnia, gdy zapytanie przychodzi w poniedziałek między 00:00 a 06:00 czasu lokalnego. Przykład: o `2026-12-13T23:30Z` (poniedziałek 00:30 w Warszawie) raport liczy okno `[12-13T23:00Z, 12-20T23:00Z)`, a API okno `[12-07T05:00Z, 12-14T05:00Z)`.
4. **[U]** **Rooms CI nie sprawdza tej zmiany.** Job `unit` uruchamia tylko `vitest` w `web`, a job `e2e` tylko Playwright bez `REZERWO_API_URL`. Testy .NET i test kontraktu `api-rooms.spec.ts` się nie wykonują. Jedyną bramką dla API jest lokalne `./check.sh api`.
5. **[U]** **Test kontraktu się złamie.** `rezerwo-e2e/tests/api-rooms.spec.ts:13-22` porównuje dokładny zbiór kluczy, więc nowe pole go złamie. Stanie się to tylko lokalnie, z ustawionym `REZERWO_API_URL`.

## rezerwo-app

### Zależności
- **[U]** `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3` (`Room`) jest używany tylko w `RoomsController.List` (`RoomsController.cs:14`, `:35`), więc nowe pole trafi wyłącznie do `GET /rooms`.
- **[U]** Konstruktor `RoomsController(Db db)` (`RoomsController.cs:11`) nie przyjmuje `TimeProvider`. Ten jest zarejestrowany w `Program.cs:10`, a w testach podmieniany w `ApiFactory.cs:26-27` (domyślnie `2026-12-01T09:00Z`, wtorek).
- **[U]** Zapytanie w `List` (`RoomsController.cs:20-23`) czyta tylko tabelę `rooms`, a strefa biura jest w `offices.time_zone` (`api/db/migrations/001_init.up.sql:1`). Po dołączeniu `offices` kolumny `id` i `name` w `SELECT` staną się niejednoznaczne. Plan każe dodać alias tylko w `WHERE`.
- **[U]** `RoomRow` (`RoomsController.cs:78`) to rekord pozycyjny, więc nowa kolumna musi się zgadzać nazwą i pozycją z `SELECT`.
- **[U]** `FinanceWeek.LocalDay` i `FinanceWeek.FollowingMidnightUtc` są używane tylko w `Availability` (`:61-62`), do granic doby.
- **[U]** Inne definicje tygodnia zaczynają się w poniedziałek o 00:00 i nie nadają się do ponownego użycia:
  - `Rooms/OccupancyWindow.cs:5-11`, utrwalone testem `OccupancyWindowTests.cs:11-17`;
  - `Maintenance/OccupancyCacheKey.cs:5-11`;
  - `Billing/BookingExportKey.cs:9-10` (ISO).
  Poza testem `OccupancyWindow` nie znaleziono ich użyć.
- **[U]** Brak kolizji z regułą tygodnia: `RecurrenceSlot.cs:5`, `AuditRetention.cs:5` i miesięczny billing (`BillingService.cs:72,102`).
- **[U]** Seed (`Infrastructure/SqliteExtensions.cs:122-148`) tworzy 20 potwierdzonych rezerwacji od następnego dnia po dacie zegara. Przy domyślnym zegarze sale 1–5 mają po 4 rezerwacje w bieżącym tygodniu, a sale lizbońskie 7–9 mają 0.
- **[U]** Frontend: `api-client/src/index.ts:48-53` (`mapRoom`) pomija nowe pole. `web/apps/admin/components/occupancy-caption.ts:7-12` ma tydzień od poniedziałku 00:00 i nie jest nigdzie używany.

### Miejsca wymagające zmian
- **[U]** W `RoomsController.cs`:
  - dodać `TimeProvider` do konstruktora;
  - w `List` dodać `JOIN offices` i `o.time_zone`, z aliasami w `SELECT` i `WHERE`;
  - wyznaczać granice tygodnia osobno dla każdej strefy (w poniedziałek przed 06:00 obowiązuje poprzedni poniedziałek; obie granice przeliczyć na UTC osobno);
  - liczyć tylko `status='confirmed'` po `starts_at_utc`, przekazując granice jako `.UtcDateTime`;
  - sala bez rezerwacji dostaje 0;
  - do `RoomRow` dodać `time_zone`.
- **[U]** W `RoomModels.cs` dodać `int weekly_booking_count` na końcu `Room`.
- **[U]** Dodać nowy plik testów `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`. Projekt używa NUnit.
- **[U]** Nie zmieniać i nie używać `OccupancyWindow`, bo zmiana złamałaby `OccupancyWindowTests`.
- **[P]** Bez jawnego `.UtcDateTime` parametry `DateTimeOffset` mogą trafić do zapytania w innym formacie tekstowym niż `starts_at_utc`. Porównanie tekstowe na granicy dałoby wtedy błędny wynik.

### Luki w testach
- **[U]** Rezerwacji na granicach (poniedziałek 06:00 lokalnie, rezerwacje sprzed tygodnia) nie da się utworzyć przez `POST /bookings`, bo blokują je godziny pracy i 30-minutowe wyprzedzenie (`BookingService.cs:32-44`). Trzeba je wstawić bezpośrednio przez `Db`, a w testach nie ma na to helpera.
- **[U]** Plan nie testuje:
  - tygodnia ze zmianą czasu;
  - granicy zegara (`now` w poniedziałek o 05:59 i o 06:00 lokalnie).
- **[U]** Istniejące testy nie wykryją regresji pola: `HttpSmokeTests.cs:16,36-37` sprawdza tylko status i `name`, a `api-client/src/index.test.ts` mockuje odpowiedź.
- **[U]** Seed przesuwa się razem z zegarem testowym, więc oczekiwane liczniki zależą od chwili, w której ustawiono zegar.
- **[P]** Nie są pokryte: nieznana strefa (`FindSystemTimeZoneById` skończy się błędem 500) ani identyfikatory IANA na Windows bez ICU.

## rezerwo-e2e

### Zależności
- **[U]** `tests/api-rooms.spec.ts:14-22` sprawdza dokładną listę 7 kluczy, więc nowe pole złamie test. Należy on do projektu `api` (`playwright.config.ts:23-25`), który powstaje tylko przy ustawionym `REZERWO_API_URL`.
- **[U]** `tests/admin-rooms.spec.ts` i `tests/booking.spec.ts` działają w trybie mock (`webServer` nie ustawia `NEXT_PUBLIC_API_MODE`, a `getRooms()` zwraca `sampleRooms`), więc zmiana ich nie dotyczy.
- **[U]** Żaden plik z `tests/fixtures/` ani `tests/support/` nie jest importowany, a `testMatch` każdego projektu obejmuje jeden spec. Te pliki zawierają jednak reguły sprzeczne z planem:
  - `fixtures/occupancy-response.ts`: według planu o `2026-12-13T23:00Z` liczą się obie rezerwacje (**2**), a fixture oczekuje `bookings_in_week: 1`. Ma też inną nazwę pola i inny kształt odpowiedzi.
  - `fixtures/admin-kpi.json`: `nextGroupAt` wypada o północy, a według planu o 06:00 lokalnie. **[P]** Etykiety `P52/P53` to prawdopodobnie numeracja ISO.
  - `fixtures/dashboard-calendar.ts`: `endDateInclusive: true`, a plan ma koniec wyłączny.
  - `support/booking-summary.ts` (`ledgerBucket`): tydzień liczony po dacie, bez godziny 06:00.
  - `fixtures/finance-csv.ts`, `fixtures/recurring-booking.ts`: na poziomie daty bez konfliktu.

### Miejsca wymagające zmian
- **[U]** `tests/api-rooms.spec.ts:14-22`: dopisać `"weekly_booking_count"` po `office_id`.
- **[P]** Warto też sprawdzać typ pola (nieujemna liczba całkowita).
- **[P]** Nieużywane fixtures niezgodne z planem trzeba poprawić albo usunąć, zanim zostaną użyte. `rezerwo-e2e/AGENTS.md` zabrania zmian domenowych w tym repozytorium, a zasady warsztatu każą zmieniać tylko kod aplikacji, więc decyzja należy do uczestnika.

### Luki w testach
- **[U]** CI cicho pomija `api-rooms.spec.ts`, więc może być zielone mimo złamanego kontraktu.
- **[U]** W e2e nie ma testów wartości licznika, granic tygodnia, stref Warszawa/Lizbona, zmiany czasu ani anulowanych rezerwacji.
- **[U]** `api-rooms.spec.ts` sprawdza tylko klucze. Nie sprawdza typów, filtrów `officeId`/`equipment` ani ukrycia nieaktywnej sali 6.
- **[P]** Lokalnie `reuseExistingServer` może użyć serwera uruchomionego w innym trybie API niż w CI.

## rezerwo-reports

### Zależności
- **[U]** `definicje.md:5-11` definiuje tydzień od poniedziałku 00:00, a `:3` wymaga zgodności wyników z innymi systemami. `:21-23` wymaga nazwy pola `bookings_in_week`.
- **[U]** `raport_tygodniowy.py:20-25` (`_week_bounds`) liczy granice od 00:00, a `:59-64` (`rows_for_report`) wybiera tydzień po dacie lokalnej albo z parametru `--tydzien`.
- **[U]** Zgodne z planem: `raport_tygodniowy.py:53` liczy `status = 'confirmed'`, a `:48` bierze aktywne sale i daje 0 sali bez rezerwacji.
- **[U]** `raport_tygodniowy.py:72` (`rows_as_json`) używa klucza `bookings_in_week`.
- **[U]** `bookings.status` to `TEXT NOT NULL` bez `CHECK` (`001_init.up.sql:5`). Przy nowym statusie reguła z biletu („nie anulowane”) i reguła `confirmed` dadzą różne wyniki.
- **[U]** Skrypty i eksporty:
  - `exports/finance_partition.py:4-9` (`partition_key`) liczy od daty (epoka `2025-01-06`), więc nie da się nim wyrazić granicy 06:00.
  - `sql/manager_digest.sql` liczy po `booking_day_local` z granicą o 00:00 i nazywa miarę `confirmed_bookings`.
  - `sql/office_utilization.sql` ma składnię PostgreSQL i tydzień ISO.
  - `sql/room_history.sql` (`%W`) nie jest zgodny z ISO i rozbija tydzień na przełomie roku.
  - `sql/data_freshness.sql` i `exports/rolling_activity.py` używają kroczących 7 dni, więc nie zależą od reguły tygodnia.
- **[U]** Tabele `room_occupancy_day`, `booking_fact` i `room_source` nie występują w migracjach aplikacji.
- **[P]** Nazwa `finance_partition` sugeruje tydzień finansowy, ale implementacja jest z nim niezgodna.

### Miejsca wymagające zmian (lub decyzji)
- **[U]** Decyzja: która reguła tygodnia obowiązuje, 00:00 czy 06:00? Jeśli zostaną obie, trzeba dopisać jawny wyjątek do `definicje.md`.
- **[U]** Decyzja o nazwie pola. Najmniej zmian wymaga `bookings_in_week` w API. Zostawienie nazwy z planu wymaga zmiany `definicje.md:21-23`.
- **[U]** Jeśli obowiązuje 06:00, do zmiany są:
  - `_week_bounds`;
  - wybór tygodnia po chwili, a nie po dacie;
  - semantyka `--tydzien`;
  - `definicje.md:7,11`;
  - `finance_partition.py`;
  - skrypty SQL oparte na danych dziennych.
- **[U]** Zapisać w `definicje.md`, czy liczy się `confirmed`, czy wszystkie oprócz `cancelled`.

### Luki w testach
- **[U]** Przy przejściu na 06:00 nie przeszłyby:
  - `tests/test_raport.py:54` (`test_report_shows_new_week_at_0030_on_monday_office_time`): wynik 1 zamiast 2;
  - `:70` i `:75` (`test_boundary_and_dst_week_end_are_local_boundaries`): wynik 2 zamiast 1;
  - `:91-98` przy zmianie nazwy pola.
  `tests/test_export_contract.py:6-8` koduje granicę o północy na poziomie daty.
- **[U]** Brakuje testów:
  - biura `Europe/Lisbon`;
  - poniedziałku między 00:00 a 06:00;
  - rezerwacji nachodzącej na tydzień;
  - statusów innych niż `confirmed`/`cancelled`;
  - skryptów SQL, `rolling_activity` i parametru `--tydzien`;
  - porównania raportu z API na tych samych danych.

## Decyzje dla uczestnika
1. Reguła tygodnia: OpenWiki (poniedziałek 06:00) czy `definicje.md` (poniedziałek 00:00)?
2. Nazwa pola: `weekly_booking_count` czy `bookings_in_week`?
3. Status: tylko `confirmed` czy wszystkie oprócz `cancelled`?
4. Czy aktualizować `rezerwo-e2e/tests/api-rooms.spec.ts` (inny projekt niż aplikacja) i jak sprawdzać kontrakt, skoro Rooms CI go nie uruchamia?
5. Weryfikacja `FinanceWeek` w DLL (wymaga LSP, na prośbę uczestnika).
