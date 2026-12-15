# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem i LSP)

Status: plan oryginalny (`.plans/REZ-101.md`, `.plans/REZ-101-changes.md`) sprawdzony z kodem aplikacji. Symbole C# zweryfikowane przez `csharp-definition` (csharp-ls 0.28.0 w kontenerze `dotnet`). Oryginał bez zmian.

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy.
Zachowaj aktywne sale bez pasujących rezerwacji i zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Źródło: OpenWiki (wiki `workshop`), strona `openwiki/week-policy.md`, sekcja `finance-week`.

- Tydzień zaczyna się w poniedziałek o 06:00 czasu lokalnego biura.
- Kończy się przed 06:00 czasu lokalnego w następny poniedziałek (koniec wyłącznie).
- Każde biuro używa własnej strefy (`offices.time_zone`; seed: `Europe/Warsaw`, `Europe/Lisbon`).
- Liczone są rezerwacje `status='confirmed'` według `starts_at_utc`.

## Symbole sprawdzone przez LSP

- `Room`: `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3`, `public sealed record Room(...)`. Jedyne użycia to `RoomsController.List` (`RoomsController.cs:14`, `:35`). `AdminRoomsController` zwraca `{ id }`, a `Availability` zwraca surowe wiersze. Pole dodane do `Room` trafi więc tylko do `GET /rooms`.
- `RoomRow`: `api/src/Rezerwo.Api/Rooms/RoomsController.cs:78`, `file sealed record RoomRow(...)`. Rekord pozycyjny lokalny dla pliku, bez kolumny strefy czasowej.
- `Db`: `api/src/Rezerwo.Api/Infrastructure/Db.cs:7`, `Open()` zwraca `SqliteConnection`. W konstruktorze statycznym `Db` rejestruje handlery Dappera:
  - `SqliteDateTimeOffsetHandler.SetValue` zapisuje parametr `DateTimeOffset` jako `value.UtcDateTime`;
  - `SqliteInt32Handler` konwertuje wartości na `int` (dotyczy też `COUNT(*)`, który SQLite zwraca jako `long`).
- `FinanceWeek` (`Rezerwo.Finance.Weeks`, kod zdekompilowany z `api/lib/Rezerwo.Finance.Weeks.dll`):
  - `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`;
  - `public static DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)`;
  - `Bounds(DateOnly date, TimeZoneInfo zone)`: typ zwracany niepotwierdzony, bo metoda nie ma użycia w kodzie.
  - Używane tylko w `RoomsController.Availability` (`:61-62`) do wyznaczania końca doby.
- `ApiFactory.Clock`: `FakeTimeProvider` (`Microsoft.Extensions.Time.Testing`). Ma `SetUtcNow`, `Advance` i `AdjustTime`. `AdjustTime` pozwala cofnąć zegar, a `SetUtcNow` nie.
- `TimeProvider`: zarejestrowany w `Program.cs:10`. `ApiFactory` podmienia go na `Clock`.

## Weryfikacja kroków oryginalnego planu

1. „Pobierz bieżący czas z `TimeProvider`”: **poprawne**. `RoomsController(Db db)` nie ma jeszcze `TimeProvider`, więc trzeba go dodać do konstruktora głównego.
2. „`FinanceWeek.LocalDay(now, zone)` zwraca chwilę w UTC typu `DateTime`”: **błędne** (LSP). Metoda zwraca `DateOnly`, czyli dzień kalendarzowy w strefie biura. Taki kod się nie skompiluje, a po dopasowaniu typu liczyłby od północy, nie od poniedziałku 06:00.
3. „Użyj tych granic bez dodatkowego przeliczania strefy”: **błędne**. Granice są zdefiniowane w czasie lokalnym (poniedziałek 06:00), więc trzeba je przeliczyć ze strefy biura na UTC.
4. „Zlicz po `starts_at_utc` i granicach tygodnia”: **poprawne**. `starts_at_utc` to `TEXT` porównywany tekstowo. Dzięki handlerowi w `Db` zarówno `DateTime` UTC, jak i `DateTimeOffset` trafiają do SQL jako `UtcDateTime`, w tym samym formacie co w seedzie i `BookingService`. Nie formatuj granic ręcznie do tekstu.
5. „Pobierz strefę przez projekcję `RoomRow`” (z `-changes.md`): **niepełne**. Zapytanie w `List` czyta tylko z `rooms`. Trzeba dodać `JOIN offices o ON o.id=r.office_id`, wybrać `o.time_zone` i dodać parametr `time_zone` do `RoomRow` w tej samej kolejności co w `SELECT` (Dapper mapuje rekord pozycyjny przez konstruktor). Kolumny w `WHERE` trzeba doprecyzować aliasem `r.`.
6. „Zachowaj sale bez rezerwacji z zerem” i „zmapuj na `Room` w `List`”: **poprawne**.

## Kroki implementacji

1. Zmień konstruktor na `RoomsController(Db db, TimeProvider time)`.
2. W `List` rozszerz zapytanie o `JOIN offices` i `o.time_zone`. Dodaj `string time_zone` do `RoomRow` zgodnie z kolejnością kolumn.
3. Dla każdej odrębnej strefy w wynikach (`TimeZoneInfo.FindSystemTimeZoneById`, jak w `Availability`) wyznacz granice:
   - `local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone)`;
   - `localStart` to poniedziałek 06:00 bieżącego tygodnia. Jeśli `local` przypada w poniedziałek przed 06:00, weź poprzedni poniedziałek;
   - `localEnd = localStart.AddDays(7)` (w czasie lokalnym);
   - przelicz obie granice osobno przez `TimeZoneInfo.ConvertTimeToUtc`. Nie licz końca jako `startUtc + 7 dni`, bo tydzień ze zmianą czasu ma 167 lub 169 godzin. Zmiany czasu w obu strefach są w niedzielę, więc poniedziałek 06:00 jest zawsze jednoznaczny.
   - `FinanceWeek` nie jest potrzebny: żadna ze sprawdzonych metod nie wyznacza poniedziałku 06:00.
4. Zlicz jednym zapytaniem na strefę: `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id`.
5. Brak wyniku dla sali oznacza `0`.
6. Dodaj `int weekly_booking_count` na końcu `Room` i uzupełnij `new Room(...)` w `List`. Nazwa jest w snake_case i małymi literami, więc w JSON pozostanie `weekly_booking_count`.

## Kryteria akceptacji i testy (`api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`)

- Każdy test tworzy własny `ApiFactory`, czyli osobny plik SQLite.
- **Seed wpływa na liczniki.** `SeedAsync` działa przy pierwszym `CreateClient()` i dodaje 20 potwierdzonych rezerwacji od `now.Date + 1` dla sal 1–5 (Warszawa). Przy domyślnym zegarze `2026-12-01T09:00Z` (wtorek) wpadają w bieżący tydzień. Albo ustaw zegar przed `CreateClient()`, albo cofnij go po seedzie przez `Clock.AdjustTime` na chwilę spoza tygodnia z rezerwacjami seeda. W obu wariantach oczekiwane liczniki wyznacz jawnie.
- Sprawdzaj JSON (`JsonDocument`), bez nowego typu odpowiedzi w C#.
- Warszawa i Lizbona przy tym samym zegarze: zimą początek tygodnia to poniedziałek 05:00Z dla Warszawy i 06:00Z dla Lizbony. Rezerwacja o 05:30Z liczy się w Warszawie, a w Lizbonie wypada przed początkiem tygodnia.
- Rezerwacja dokładnie na początku tygodnia jest liczona, dokładnie na końcu nie.
- Rezerwacja, która zaczęła się przed tygodniem i na niego nachodzi, nie jest liczona.
- Rezerwacja anulowana nie jest liczona. Sala bez pasujących rezerwacji ma `0`.
- Nieaktywna sala 6 (Bzura) nie pojawia się na liście.
- Filtry `officeId` i `equipment` działają dalej, `equipment` bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole. Sprawdzaj dokładne identyfikatory sal i liczniki.

## Pliki

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: `TimeProvider`, `JOIN offices`, `time_zone` w `RoomRow`, granice tygodnia, zliczanie.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: `int weekly_booking_count` w `Room`.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowe testy.

## Otwarte kwestie

- Typ zwracany i semantyka `FinanceWeek.Bounds`: niepotwierdzone przez LSP z powodu braku użycia. Plan ich nie wymaga.
- Bilet mówi „nie licz anulowanych”, a OpenWiki „licz potwierdzone”. W kodzie występują tylko statusy `confirmed` i `cancelled`, więc wynik jest dziś taki sam. Plan przyjmuje regułę z OpenWiki.
