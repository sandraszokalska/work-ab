# REZ-101: analiza wpływu (praca w jednym wątku)

Podstawa: `.plans/REZ-101-with-lsp.md`, bilet `tickets/REZ-101.md` oraz kod w `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports` (stan gałęzi `rez-101`). Analiza nie zmienia kodu. Analiza nie korzystała z LSP ani z OpenWiki. Reguła tygodnia pochodzi z planu, gdzie jej źródłem jest OpenWiki `finance-week`.

## Podsumowanie

- Zmiana w API jest mała: `RoomsController.List` i rekord `Room`. Nowe pole trafia tylko do `GET /rooms`, co plan potwierdza przez LSP, a kod przez wyszukiwanie.
- **Wpływ blokujący 1:** `rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny zestaw kluczy `GET /rooms`. Nowe pole złamie ten test kontraktowy.
- **Wpływ blokujący 2 (sprzeczność definicji):** `rezerwo-reports/definicje.md` definiuje tę samą metrykę inaczej. Tydzień zaczyna się w poniedziałek o 00:00, nie o 06:00, a pole nazywa się `bookings_in_week`, nie `weekly_booking_count`. Dokument wymaga, by inne systemy dawały te same wyniki.
- Rooms CI nie uruchamia testów .NET ani projektu `api` w Playwright. Ani nowe testy API, ani złamany test kontraktowy nie zmienią statusu CI.

## 1. rezerwo-app

### Miejsca wymagające zmian

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`
  - Konstruktor `RoomsController(Db db)` → `(Db db, TimeProvider time)`. `TimeProvider` jest zarejestrowany w `Program.cs` jako singleton, a `ApiFactory` go podmienia, więc DI nie wymaga zmian.
  - `List`: zapytanie `SELECT ... FROM rooms WHERE (@officeId IS NULL OR office_id=@officeId) AND is_active=1` → `JOIN offices o` i dodatkowa kolumna `o.time_zone`. Kolumny w `SELECT` i `WHERE` trzeba poprzedzić aliasem `r.`, bo `id` i `name` są w obu tabelach.
  - `file sealed record RoomRow(...)` (wiersz 78): dodaj `string time_zone` w kolejności zgodnej z `SELECT`. Dapper mapuje rekord pozycyjny przez konstruktor.
  - Wyznaczanie granic tygodnia dla każdej strefy i zapytanie `COUNT(*) ... GROUP BY room_id` z `room_id IN @ids`.
  - `using Rezerwo.Finance.Weeks` pozostaje dla `Availability`. Plan nie używa `FinanceWeek` w `List`.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: `int weekly_booking_count` na końcu rekordu `Room`.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowy plik.

### Zależności

- `Db` i jego handlery Dappera: `DateTimeOffset` jako parametr zapisuje się jako `UtcDateTime`, a `SqliteInt32Handler` konwertuje wynik `COUNT(*)` (typ `long`) na `int`. Liczenie opiera się na porównaniu tekstowym `starts_at_utc`, więc granice muszą trafić do SQL jako `DateTime`/`DateTimeOffset`, nie jako ręcznie sformatowany tekst. Seed (`SqliteExtensions.InsertBooking`) i `BookingService` zapisują daty tą samą drogą.
- Schemat: `offices.time_zone` (`NOT NULL`), `bookings.status`, `bookings.starts_at_utc` (`TEXT`). Indeks `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` pasuje do zapytania. Migracja nie jest potrzebna.
- `TimeZoneInfo.FindSystemTimeZoneById` z identyfikatorami IANA działa już w `Availability`, więc to samo założenie co do środowiska obowiązuje i tu.
- Inne użycia `Room`: brak (`AdminRoomsController` zwraca `{ id }`, `Availability` zwraca surowe wiersze, `OfficesController` używa `Office`).

### Ryzyka implementacyjne

- `TimeZoneInfo.ConvertTimeToUtc(DateTime, TimeZoneInfo)` wymaga `DateTimeKind.Unspecified`. Jeśli lokalny poniedziałek 06:00 zostanie zbudowany z `DateTimeOffset.DateTime` albo z `DateTime` typu `Utc`/`Local`, metoda rzuci wyjątek albo przeliczy czas źle. Buduj go jawnie jako `new DateTime(y, m, d, 6, 0, 0, DateTimeKind.Unspecified)`.
- Wyznaczenie poniedziałku: `DayOfWeek.Sunday == 0`, więc odejmowanie `(int)DayOfWeek` bez `(x + 6) % 7` cofa niedzielę o 0 dni zamiast o 6.
- `room_id IN @ids` z pustą listą: Dapper generuje poprawne zapytanie, ale lepiej pominąć zapytanie, gdy po filtrach nie ma sal.
- Kolejność operacji: filtr `equipment` działa w pamięci po zapytaniu SQL. Zliczanie można zrobić przed nim albo po nim. Wynik będzie taki sam, ale liczenie po filtrze nie odpytuje sal, które i tak nie trafią do odpowiedzi.
- Seed z `HttpSmokeTests` i innych testów działa przy domyślnym zegarze `2026-12-01T09:00Z`. Nowe pole nie zmienia ich asercji, bo dotychczasowe testy nie sprawdzają zestawu pól `/rooms`.

### Frontend (`web/`)

- `packages/api-client/src/index.ts`: `ApiRoom` i `mapRoom` jawnie wybierają pola, więc dodatkowe pole jest ignorowane. Bez zmian, zgodnie z zakresem („interfejs użytkownika poza zakresem”).
- `packages/api-client/src/index.test.ts`: mock `/rooms` nie zawiera nowego pola. Test przechodzi, ale nie dokumentuje nowego kontraktu. Zmiana jest opcjonalna i wychodzi poza zakres biletu.
- Ta analiza nie ocenia poprawności istniejącego mapowania w kliencie (W5).

## 2. rezerwo-e2e

- `tests/api-rooms.spec.ts`: `expect(Object.keys(room).sort()).toEqual([...7 pól])`. Po zmianie test nie przejdzie. Trzeba dopisać nowy klucz w porządku alfabetycznym. Przy nazwie `weekly_booking_count` trafi na koniec listy. Test nazywa się „uzgodniony zestaw pól”, więc zmiana kontraktu wymaga decyzji, a nie tylko poprawki testu.
  - Test działa tylko z `REZERWO_API_URL`. Rooms CI tej zmiennej nie ustawia, więc w CI test jest pomijany i błąd będzie widoczny tylko lokalnie.
  - `AGENTS.md` w e2e zabrania zmian domenowych w tym repozytorium. Aktualizacja testu kontraktu nie jest zmianą domenową, ale wychodzi poza `rezerwo-app`. Warto ją uzgodnić, bo instrukcje warsztatu w W5 każą zmieniać wyłącznie kod aplikacji.
- `tests/fixtures/occupancy-response.ts`: nieużywana fikstura z polem `bookings_in_week` i granicą `2026-12-13T23:00:00Z`, czyli poniedziałek 00:00 w Warszawie. Opisuje tę samą metrykę według definicji z raportów, nie według `finance-week`. Nie wymaga zmian, ale potwierdza sprzeczność opisaną w sekcji 3.
- `booking.spec.ts` i `admin-rooms.spec.ts` działają na danych przykładowych (`apiMode` = `mock`), więc nie zależą od zmiany w API.

## 3. rezerwo-reports

Raport nie zależy od kodu API (czyta SQLite bezpośrednio), więc zmiana w API niczego w nim nie zepsuje. Wpływ dotyczy spójności metryki.

| Aspekt | `definicje.md` / `raport_tygodniowy.py` | Plan REZ-101 |
|---|---|---|
| Początek tygodnia | poniedziałek 00:00, strefa biura | poniedziałek 06:00, strefa biura |
| Koniec | następny poniedziałek 00:00 (wyłącznie) | następny poniedziałek 06:00 (wyłącznie) |
| Status | `confirmed` | `confirmed` |
| Kryterium czasu | `starts_at_utc` | `starts_at_utc` |
| Aktywne sale, 0 dla pustych | tak | tak |
| Nazwa pola | `bookings_in_week` | `weekly_booking_count` |

- `definicje.md` mówi: „Other systems that show these same figures should give the same results” oraz że API i eksporty nazywają pole `bookings_in_week`. Plan jest z tym sprzeczny w dwóch punktach.
- Skutek: rezerwacje z poniedziałku między 00:00 a 06:00 czasu lokalnego trafią w API do poprzedniego tygodnia, a w raporcie do bieżącego. Office manager zobaczy różne liczby w API i w raporcie.
- Testy raportu (`tests/test_raport.py`) sprawdzają granicę o północy (`test_report_shows_new_week_at_0030_on_monday_office_time`, `test_boundary_and_dst_week_end_are_local_boundaries`) i nazwę pola (`test_json_export_uses_bookings_in_week`). Zmiana API ich nie dotyka. Zmiana definicji w raportach wymagałaby zmiany tych testów, a to wychodzi poza zakres biletu.
- `exports/finance_partition.py` (tygodnie od `2025-01-06`, bez godziny 06:00), `sql/manager_digest.sql` i `sql/room_history.sql` (`%W`) to kolejne definicje tygodnia. Żadna z nich nie stosuje reguły 06:00, więc `finance-week` nie ma odpowiednika w raportach.

**Decyzja do podjęcia przez uczestnika lub właściciela produktu, przed implementacją:**
1. Którą definicję tygodnia ma stosować API: `finance-week` (OpenWiki) czy definicję z `definicje.md`? Polityka projektu wskazuje OpenWiki jako jedyne źródło reguły tygodnia, ale definicje raportów wymagają zgodności między systemami.
2. Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, fikstura e2e)?

Ta analiza nie rozstrzyga żadnej z tych kwestii.

## 4. Luki w testach

### Plan testów z `REZ-101-with-lsp.md`: co jest dobrze pokryte

Granica początku i końca tygodnia, różnica Warszawa/Lizbona, rezerwacje anulowane, rezerwacje nachodzące na tydzień, sala bez rezerwacji, sala nieaktywna, filtry, ograniczenie zmiany do `GET /rooms`, wpływ seeda.

### Luki

1. **Zmiana czasu (DST).** Plan uzasadnia osobne przeliczanie granic tym, że tydzień ze zmianą czasu ma 167 lub 169 godzin, ale nie przewiduje testu na taki tydzień. Brakuje przypadku z zegarem w tygodniu 2026-03-23 (Warszawa: start 05:00Z, koniec 2026-03-30 04:00Z) lub 2026-10-26 i rezerwacji tuż przed i tuż po końcu. Bez tego wersja `startUtc + 7 dni` przejdzie wszystkie testy.
2. **Zegar w poniedziałek przed 06:00.** Plan opisuje tę gałąź („weź poprzedni poniedziałek”), ale kryteria akceptacji nie mają na nią testu. Przykład: zegar `2026-12-07T04:30Z` (Warszawa 05:30) ma liczyć tydzień od `2026-11-30`. Przydatny jest też test z zegarem w niedzielę wieczorem, który wykryje błąd `DayOfWeek.Sunday == 0`.
3. **Ta sama chwila, różne tygodnie w zależności od strefy.** Test 05:30Z sprawdza granicę początku. Warto dodać symetryczny test końca, np. rezerwację o 05:30Z w następny poniedziałek: w Warszawie poza tygodniem, w Lizbonie w tygodniu.
4. **Rezerwacje po filtrze `officeId=2`.** Należy sprawdzić, że liczniki Lizbony są wyznaczane według strefy Lizbony także wtedy, gdy w wyniku jest tylko jedna strefa.
5. **Format daty w bazie.** Wszystkie testy zapisują rezerwacje przez seed albo przez API, czyli przez ten sam handler. Nie ma testu, który wykryłby niezgodność, gdyby rezerwacja trafiła do bazy w formacie ISO z `T`/`Z` (porównanie tekstowe `'2026-12-07 05:00:00' < '2026-12-07T05:00:00Z'` daje inny wynik). Dziś w kodzie nie ma takiej ścieżki zapisu, więc to ryzyko na przyszłość, nie błąd. Warto zostawić komentarz albo dodać test.
6. **Typ pola w JSON.** Kryterium „liczba całkowita” warto sprawdzić przez `JsonValueKind.Number` i `GetInt32()`, a nie przez porównanie tekstu.
7. **Wydajność / N+1.** Plan zakłada jedno zapytanie na strefę. Test tego nie wymusza. To raczej punkt do code review niż do testu.
8. **Kontrakt e2e i CI.**
   - `api-rooms.spec.ts` trzeba zaktualizować (patrz sekcja 2), a i tak nie działa w Rooms CI.
   - Rooms CI (`.github/workflows/rooms-ci.yml`) uruchamia tylko `vitest` w `web` i Playwright bez projektu `api`. Testy .NET (`./check.sh api`) nie są uruchamiane, więc zielone CI nie potwierdza zmiany w API. Trzeba je uruchomić lokalnie i podać wynik w opisie PR.
9. **Spójność z raportem.** Nie ma testu, który porównuje wynik API z `raport_tygodniowy.py` dla tych samych danych. Jeśli definicje mają być zgodne (sekcja 3), brak takiego testu pozwoli im się rozjechać. Repozytorium raportów nie może zależeć od aplikacji, więc taki test musiałby być ręczny albo na poziomie e2e.

### Oczekiwane liczniki przy domyślnym zegarze (do weryfikacji w testach)

Zegar `2026-12-01T09:00Z` (wtorek). Tydzień Warszawy: `2026-11-30T05:00Z`–`2026-12-07T05:00Z`. Seed dodaje 20 potwierdzonych rezerwacji w dniach 2–6 grudnia (09:00–15:00Z), po 4 dla sal 1–5 (`roomId = i % 5 + 1`). Historyczne rezerwacje z listopada (1–14 i 17–20) są poza tygodniem. Oczekiwane wartości: sale 1–5 → `4`, sale 7–9 → `0`, sala 6 nie występuje. Wartości wyliczono z kodu seeda; nie potwierdzono ich uruchomieniem testów.

## 5. Kolejność działań (propozycja)

1. Rozstrzygnąć definicję tygodnia i nazwę pola (sekcja 3).
2. Zaimplementować zmianę w `rezerwo-app` zgodnie z planem i decyzją z punktu 1, razem z testami z luk 1–4 i 6.
3. Uzgodnić i zaktualizować `rezerwo-e2e/tests/api-rooms.spec.ts`. Uruchomić go lokalnie z `REZERWO_API_URL`.
4. Uruchomić `./check.sh api` lokalnie, bo Rooms CI tego nie robi, i podać wynik w PR.
