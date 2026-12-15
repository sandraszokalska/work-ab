# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Wyznacz granice tygodnia jako lokalny poniedziałek 06:00 i następny poniedziałek 06:00 w strefie biura, a potem przelicz je na UTC (źródło: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`). Porównuj `starts_at_utc` z tymi granicami: początek włącznie, koniec wyłącznie. Nie zakładaj, że `FinanceWeek.LocalDay` zwraca chwilę w UTC, dopóki nie sprawdzisz jej sygnatury. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia (poniedziałek 06:00 czasu lokalnego, włącznie/wyłącznie), anulowane rezerwacje, liczniki zerowe i oba filtry sal.
