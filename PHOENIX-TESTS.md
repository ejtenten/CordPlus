# CordPlus 0.6.3 po aktualizacji Phoenix

W 100 symulacjach zmian układu Phoenix 102170 **82 warianty zachowały wszystkie wtyczki**, a w **18** CordPlus wyłączył tylko PlatformIndicators. W ostatnim rzeczywistym przejściu 101989 → 102170 zadziałała pełna migracja bez gotowego profilu 102170. Przy dwóch wcześniejszych zmianach poprzednia mapa nie wystarczała.

Testy lokalne z 27 grudnia 2026 na Windows x64. Punktem odniesienia był CordPlus 0.6.2 z commitu `9a600a2`. Oryginały w `.work`, instalator 0.6.2 i aktywna instalacja pozostały bez zmian.

## Kiedy CordPlus może przejść sam

Jeśli Phoenix przenosi kod i zachowuje zgodne struktury, CordPlus może wyliczyć nowe adresy. W rodzinie 101989 [lista powiązań](src/phoenix/PhoenixPlugins.cs) pozwala również odłączyć pojedynczą wtyczkę. Muszą wtedy pasować wszystkie pozostałe wymagane elementy. Brak wspólnej zależności, niejednoznaczność, niespójny cel wywołania, braki w dwóch wtyczkach lub błąd podpisu wydawcy oryginału zatrzymują migrację.

Wyłączona wtyczka ma szarą ikonę, nieaktywny przełącznik i dopisek „Disabled after a Discord update. Back in a future CordPlus release.” Zębatka znika, a wyszukiwanie i gwiazdka pozostają dostępne. CordPlus nie przepisuje zapisanego wyboru. Po powrocie zgodności stosuje go przy starcie. Mechanizm działa podczas rozpoznawania aktualizacji. Nie wyłapuje dowolnych awarii wtyczki w trakcie działania Discorda.

Automatyczna migracja wymaga działającego monitora CordPlus i czasu na przygotowanie pliku przed startem nowego klienta. Po aktualizacji przy wyłączonym CordPlus lub gdy nowy Discord już działa, może być potrzebne ponowne otwarcie instalatora. To osobny problem od niezgodności mapy.

## Oryginalne wydania

Test History uruchamia skaner z poprzednią mapą na nowszym oryginale. Liczy jednoznaczne dopasowania kodu i sprawdza spójność wywołań. W normalnej instalacji wszystkie cztery wersje mają już swoje profile.

| Przejście | Miejsca integracji | Zależności | Czy poprzednia mapa wystarcza |
| --- | ---: | ---: | --- |
| 101321 → 101652 | 9/62 | 28/133 | Nie |
| 101652 → 101989 | 7/62 | 22/136 | Nie |
| 101989 → 102170 | 62/62 | 154/154 | Tak |

Test Discovery przeszedł na kopiach przez wszystkie cztery wydania. Przed ostatnim przejściem usunął z listy rozpoznawanych obrazów w procesie testowym profil 102170. Użył podpisanego oryginału, rzeczywistej kontroli wydawcy, mapy 101989, zapisu na kopii roboczej i automatycznej migracji. Sprawdził ustawienia, niezależne kopie i przywrócenie oryginałów po pojawieniu się nieobsługiwanego klienta. Obraz 102170 z CordPlus 0.6.3 miał identyczny SHA-256 jak obraz zbudowany osobno dla tego profilu.

`ee4b91af2a0eafc25b83dfe31e9fcb1e3179284be41111a8c70b7027fc9fdf2a`

## Symulacje na kopii 102170

| Wynik skanera | 0.6.2 | 0.6.3 |
| --- | ---: | ---: |
| Wszystkie 216 punktów zgodne po przesunięciach | 17/100 | 82/100 |
| Zgodność częściowa w tej samej serii | 0/100 | 18/100 |
| Odmowa w tej samej serii | 83/100 | 0/100 |
| Rozpoznane warianty z wyrównaniem kodu lub przesunięciem przez granicę odczytu | 1/20 | 20/20 |
| Prawidłowo odrzucone uszkodzenia i niejednoznaczności | 18/27 | 27/27 |

Pierwsza seria przenosi od 9 do 172 punktów na próbę. Test grupuje nakładające się fragmenty i przelicza odwołania względne. Oczekiwane adresy pochodzą z gotowych profili i 20 dodatkowych punktów kontrolnych porównanych na oryginałach. Test sprawdza każdą pozycję, również oczekiwane braki i identyfikator odłączonej wtyczki. Scenariusze używają mapy do wyboru przenoszonych fragmentów. Ostatnie 20 wariantów zachowuje układ wnętrza obu funkcji czatu.

W 18 przypadkach zmieniły się zarówno bajty przed funkcją czatu, jak i położenie fragmentu w jej wnętrzu. CordPlus nie potwierdził wtedy układu wymaganego przez PlatformIndicators. W próbach 23 i 75 wystarczyło sprawdzenie, czy przeniesiony cel wywołania jest nadal prawidłowy. Pozwoliło to zachować wtyczkę.

Druga seria obejmuje 17 pojedynczych zmian wyrównania, ich połączenie, przeniesienie przez granicę 4 MiB i kombinację obu zmian. Próby negatywne obejmują m.in. duplikaty, uszkodzone granice funkcji, błędny cel wywołania, strukturę renderera, importy i Guard CF. W 0.6.2 skaner przyjmował dziewięć wariantów z uszkodzonym nagłówkiem. Instalator osobno sprawdza podpis Discorda.

Symulacje sprawdzają rozpoznawanie na podstawie znanych okien kodu. Nie są prognozą skuteczności dla przyszłych wydań. Zmodyfikowane pliki nie mają ważnego podpisu Discorda. Testy nie uruchamiają ich i nie instalują. Pełne przejście bez gotowego profilu zweryfikowano na jednym rzeczywistym wydaniu 102170.

## Jak często można wyłączyć tylko jedną wtyczkę

Test [Release](tests/ReleaseLayout.cs) weryfikuje podpis CordPlus i odczytuje skaner oraz mapy bezpośrednio z instalatora. Powtórzył te same 147 prób z identycznym wynikiem. Następnie dla każdego z 62 miejsc integracji zmienił pierwszy bajt na osobnej kopii testowej. **W 22 próbach wystarczyło odłączyć jedną wtyczkę.** Pozostałe 40 zmian zatrzymało migrację. Wśród nich 29 dotyczyło wspólnego kodu lub punktów poza listą wtyczek. W kolejnych 11 przypadkach zmiana naruszyła równocześnie wymaganą zależność.

| Wtyczka | Próby z odłączeniem wyłącznie tej wtyczki | Próby z utratą wymaganej zależności |
| --- | ---: | ---: |
| MessageLogger | 5 | 9 |
| EditHistory | 4 | 0 |
| PlatformIndicators | 3 | 0 |
| ImageBackground | 4 | 0 |
| SilentTyping | 2 | 0 |
| NoReplyMention | 0 | 1 |
| ImageZoom | 1 | 1 |
| BetterTimestamps | 3 | 0 |

Przykładowo pierwszy bajt punktu NoReplyMention jest częścią wzorca potrzebnego do sprawdzenia dalszego przebiegu funkcji. Po jego zmianie CordPlus zatrzymał migrację. Oddzielny test `Plugins` zmienia fragment poza tym wspólnym zakresem. Wówczas CordPlus odłącza wyłącznie NoReplyMention.

We wszystkich **209 próbach** podpisanego wydania uzyskano oczekiwaną decyzję. Były to 102 pełne dopasowania, 40 częściowych i 67 odmów. Testy celowo obejmują uszkodzenia. Proporcji tych wyników nie można przenosić na przyszłe aktualizacje.

Seria [Plugins](tests/PluginIsolation.cs) wykonała dodatkowe 24 próby na kopiach 101989 i 102170. W 18 przypadkach potwierdziła właściwą wyłączoną wtyczkę oraz sprawdziła pierwsze pięć bajtów każdego z 62 miejsc integracji po zapisie na kopii. W sześciu przypadkach potwierdziła odmowę. Emulator osobno sprawdził nieaktywną kartę każdej z ośmiu wtyczek w obu profilach. Nie sprawdzano wyglądu w działającym Discordzie.

## Instalator i aktualizacje

Lokalny instalator `CordPlus-0_6_3.exe` ma 3 036 544 bajty. Jego SHA-256 wynosi `061e05b3cfe7ac3f8da33ec69ed750675e4b8396c3c1109fc0f02da783353ed7`. Kontrole `--verify-release` i `--check` powiodły się dla obu wersji. Na komputerze pozostał CordPlus 0.6.2 z Phoenix 102170. Instalator 0.6.3 rozpoznał ten profil jako obsługiwany.

| Początkowa wersja CordPlus | Bezpośrednie przejścia na 0.6.3 | Po zmianie Phoenix 101652 → 102170 |
| --- | --- | --- |
| 0.5.12 | 101321 i 101652 | OK |
| 0.5.14 | 101321 i 101652 | OK |
| 0.6.2 | 101321, 101652, 101989 i 102170 | OK |

Próby wykonano na kopiach. Wszystkie osiem bezpośrednich aktualizacji zachowało preferencje i plik tła. Sprawdzono wymianę programu aktualizującego oraz odtworzenie oryginału. W dodatkowym teście przenosin do nowego folderu trzy równoległe próby nie przeszły. Po uruchomieniu osobno wszystkie trzy się powiodły. Test korzysta ze wspólnej blokady instalatora.

## Wydajność i zgodność

- Generator odczytuje granice instrukcji z wykorzystaniem tabeli funkcji x64. Wcześniej potrafił uznać fragment przesunięcia pola obiektu za instrukcję wywołania. Sprawdza teraz zgodność masek w nakładających się oknach. W poprzedniej mapie rozbieżności dotyczyły par Highlight i DrawRow, MatchRow i RowMatchResult oraz RowClick i SelectView.
- Dla 40 zależności z mapy 101989 dostępny jest dodatkowy skrót całej funkcji. Przy braku zwykłego dopasowania wymagane są jednoznaczny wynik, te same granice w tabeli funkcji i zgodne lokalne odwołania. Zasada nie dotyczy 62 miejsc zapisu. Wzorce są sprawdzane w tym samym przebiegu skanera.
- Skaner pomija pozycje, które nie mogą rozpoczynać żadnego wzorca, i porównuje drugi fragment przed liczeniem skrótu. Na oryginale 102170 mediana czasu raportu spadła z 5,106 s do 1,285 s. Porównano po trzy lokalne uruchomienia wersji roboczej przed i po optymalizacji. Pomiar nie obejmuje migracji ani startu Discorda.
- Ostatnia próba po zamknięciu klienta uwzględnia pobranie z zachowaniem długości pliku i daty modyfikacji. Jeśli zmieniła się treść odrzuconego pliku, monitor ponawia weryfikację. Liczba prób i odstępy czasowe pozostały takie same.

## Powtórzenie prób

W katalogu Client2 pierwsze polecenie uruchamia testy kodu źródłowego. Drugie wykonuje 209 prób na podpisanej paczce z tego samego wydania. Można je uruchomić niezależnie.

```powershell
.\tools\Test-PhoenixUpdates.ps1
.\tools\Test-PhoenixUpdates.ps1 -Suite Release
```

Parametr `-Suite` wybiera pojedynczą serię. `Rebuilds`, `Edges` i `Release` wymagają oryginału 102170 oraz Pythona 3.11+. `History` używa oryginałów 101652, 101989 i 102170. `Plugins` używa 101989 i 102170. `Discovery` wymaga wszystkich czterech oryginałów. Serie `Plugins`, `Discovery` i `Release` wymagają również aktualnych plików wygenerowanych podczas budowania Client2. Skrypt szuka obrazów w `.work` i w lokalnych folderach Phoenix. Kompiluje testy w `build` przy użyciu .NET Framework 4.8. Nie podpisuje ani nie publikuje wydania.
