# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem, bez LSP)

Status: plan sprawdzony z kodem aplikacji bez użycia LSP. Oryginał (`.plans/REZ-101.md`) pozostaje bez zmian.

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy. `Room` jest używany wyłącznie w `RoomsController.List`, więc nowe pole nie trafi do innych tras. `AdminRoomsController` zwraca `{ id }`, a `Availability` zwraca surowe wiersze.
Zachowaj aktywne sale bez pasujących rezerwacji i zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter, bo oba już działają w `List`.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Źródło: OpenWiki (wiki `workshop`), strona `openwiki/week-policy.md`, sekcja `finance-week` („Finance week”).

- Tydzień zaczyna się w poniedziałek o 06:00 czasu lokalnego biura.
- Kończy się przed 06:00 czasu lokalnego w następny poniedziałek (koniec wyłącznie).
- Każde biuro używa własnej strefy czasowej (`offices.time_zone`: `Europe/Warsaw`, `Europe/Lisbon`).
- Liczone są rezerwacje potwierdzone (`status='confirmed'`) według `starts_at_utc`.

## Wyniki weryfikacji oryginalnych kroków

1. Krok 1 („`TimeProvider`”) jest poprawny. `TimeProvider` jest zarejestrowany w `Program.cs:10`, a `ApiFactory` podmienia go na `FakeTimeProvider` (`ApiFactory.Clock`). `RoomsController` ma dziś tylko `Db` w konstruktorze głównym, więc trzeba dopisać `TimeProvider time`.
2. Kroki 2–3 („`FinanceWeek.LocalDay` zwraca chwilę UTC typu `DateTime`, bez przeliczania strefy”) są **niepotwierdzone i prawdopodobnie błędne**.
   - Jedyne użycie znajduje się w `RoomsController.Availability` (`RoomsController.cs:61-62`). Wynik `LocalDay(DateTimeOffset, TimeZoneInfo)` jest tam przekazywany do `FollowingMidnightUtc(day, zone)`, a dopiero ten zwraca wartość z `.UtcDateTime`. Nazwy i przepływ wskazują, że `LocalDay` zwraca dzień lokalny, a nie chwilę w UTC.
   - Biblioteka jest dostępna tylko jako `api/lib/Rezerwo.Finance.Weeks.dll`, bez źródeł. Bez LSP nie da się potwierdzić sygnatury ani semantyki.
   - Żadna z dwóch znanych metod nie wyznacza poniedziałku 06:00. Poprawka: nie używaj `FinanceWeek`. Wyznacz granice samodzielnie przez `TimeZoneInfo` (krok 3 poniżej).
3. Krok 4 („zlicz po `starts_at_utc`”) jest poprawny, z jednym zastrzeżeniem. `starts_at_utc` to `TEXT`, a porównania w SQLite są tekstowe. Cały kod (seed, `BookingService`, `Availability`) zapisuje i porównuje wartości jako parametry `DateTime` w UTC. Granice przekazuj więc też jako `DateTime` z `Kind=Utc` (`.UtcDateTime`), nie jako `DateTimeOffset` ani sformatowany tekst.
4. Krok „pobierz strefę przez projekcję `RoomRow`” jest niepełny. Obecne zapytanie czyta tylko z `rooms`. Trzeba dodać `JOIN offices o ON o.id=r.office_id` i kolumnę `o.time_zone`. `RoomRow` to rekord pozycyjny mapowany przez Dapper po konstruktorze, więc kolejność i nazwy kolumn w `SELECT` muszą odpowiadać parametrom rekordu.
5. Kroki 5–6 są poprawne. Ze względu na `JOIN` doprecyzuj nazwy kolumn w `WHERE` (`r.office_id`, `r.is_active`).

## Kroki implementacji

1. Dodaj `TimeProvider time` do konstruktora `RoomsController(Db db, TimeProvider time)`.
2. Rozszerz zapytanie w `List` o `JOIN offices` i `o.time_zone`. Dodaj `string time_zone` do `RoomRow` w kolejności zgodnej z `SELECT`.
3. Dla każdej odrębnej strefy z wyników wyznacz granice tygodnia:
   - `now = time.GetUtcNow()`, `local = TimeZoneInfo.ConvertTime(now, zone)`;
   - `start` to poniedziałek 06:00 lokalnie, w tym samym lub poprzednim tygodniu. Jeśli `local` to poniedziałek przed 06:00, cofnij się o 7 dni;
   - `end` to `start` + 7 dni w czasie lokalnym (następny poniedziałek 06:00);
   - obie granice przelicz na UTC osobno przez `TimeZoneInfo.ConvertTimeToUtc(localStart, zone)`. Nie licz `end` jako `startUtc + 7 dni`, bo w tygodniu ze zmianą czasu tydzień trwa 167 lub 169 godzin. Poniedziałek 06:00 nigdy nie wypada w chwili zmiany czasu (zmiany są w niedzielę), więc nie ma niejednoznacznych godzin.
4. Zlicz rezerwacje jednym zapytaniem na strefę: `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id`. Parametry `start` i `end` przekaż jako `DateTime` UTC.
5. Sala bez wyniku dostaje `0` (np. przez `GetValueOrDefault`).
6. Dodaj `int weekly_booking_count` na końcu rekordu `Room` w `RoomModels.cs` i uzupełnij `new Room(...)` w `List`. Wszystkie pola są w snake_case, więc nazwa w JSON pozostanie `weekly_booking_count`.

## Kryteria akceptacji i testy

- Każdy test tworzy własny `ApiFactory` z osobnym plikiem SQLite, co zapewnia odizolowane dane.
- **Uwaga na seed:** `SeedAsync` uruchamia się przy pierwszym `CreateClient()` i tworzy 20 potwierdzonych „nadchodzących” rezerwacji od `now.Date + 1` (sale 1–5, Warszawa). Przy domyślnym zegarze `2026-12-01T09:00Z` (wtorek) wpadają one w bieżący tydzień Warszawy. Testy z dokładnymi licznikami muszą to uwzględnić:
  - albo ustaw zegar przez `Clock.AdjustTime` **przed** `CreateClient()`, wtedy seed liczy się od nowej daty;
  - albo ustaw go **po** seedzie na chwilę wcześniejszą niż domyślna (np. tydzień wcześniej), tak by rezerwacje z seeda były poza tygodniem. `AdjustTime` pozwala cofać czas, `SetUtcNow` nie;
  - w obu wariantach licz oczekiwane wartości jawnie albo usuń rezerwacje z seeda w teście.
- Sprawdzaj odpowiedź HTTP jako JSON (`JsonDocument`), bez nowego typu odpowiedzi w C#.
- Warszawa i Lizbona: dla tej samej chwili granice różnią się o godzinę (zimą WAW 05:00Z, LIS 06:00Z w poniedziałek). Przykładowo rezerwacja w poniedziałek o 05:30Z jest w tygodniu Warszawy, a dla Lizbony przypada jeszcze przed początkiem tygodnia.
- Rezerwacja potwierdzona dokładnie na początku tygodnia (poniedziałek 06:00 lokalnie) jest liczona. Rezerwacja dokładnie na końcu (następny poniedziałek 06:00 lokalnie) nie jest.
- Rezerwacja, która zaczęła się przed tygodniem i tylko na niego nachodzi, nie jest liczona.
- Rezerwacja anulowana nie jest liczona. Sala bez pasujących rezerwacji jest na liście z `0`.
- Nieaktywna sala 6 (Bzura) nie pojawia się na liście.
- Filtry `officeId` i `equipment` działają dalej, `equipment` bez rozróżniania wielkości liter (np. `TABLICA`).
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdzaj dokładne identyfikatory sal i ich liczniki.

## Pliki

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: konstruktor z `TimeProvider`, `JOIN offices`, `time_zone` w `RoomRow`, granice tygodnia, zliczanie.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: `int weekly_booking_count` w `Room`.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowe testy według kryteriów powyżej.

## Otwarte kwestie

- Sygnatura i semantyka `FinanceWeek.LocalDay` / `FollowingMidnightUtc` pozostają niepotwierdzone bez LSP. Plan ich nie wymaga.
- Bilet mówi „nie licz anulowanych”, a OpenWiki „licz potwierdzone”. `bookings.status` to wolny tekst. W kodzie występują tylko `confirmed` i `cancelled`, więc dziś obie reguły dają ten sam wynik. Plan przyjmuje regułę z OpenWiki.
