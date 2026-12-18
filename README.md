# CordPlus 0.5.14

Wersja robocza dla Discord Phoenix **2.0.101321** i **2.0.101652** na Windows x64. W obu profilach karty **CordPlus → Plugins** i **Settings** znajdują się w ustawieniach Discorda po Games & Apps. Osiem wtyczek jest początkowo wyłączonych. Obie opcje odznak są domyślnie włączone. Zapisane wybory mają pierwszeństwo.

Wzorem interfejsu i zachowania wtyczek jest 0.5.7. W poprawionej kompilacji 0.5.12 na Phoenix 2.0.101652 sprawdzono w działającym Discordzie obie karty CordPlus, okno opcji PlatformIndicators i przejścia do stron „Język i czas” oraz „Phoenix”.

## Aktualizacje Discorda

Instalator odczytuje wersję wybraną przez launcher z pola `next` w pliku `Discord\install-state\phoenix.toml`. Gdy brakuje poprawnego wpisu, wybiera najwyższy numer folderu `phoenix-*` z plikiem `Discord.exe`. Dla nierozpoznanego wydania dostępne jest tylko **Close**. Po zakończeniu aktualizacji otwórz instalator ponownie.

Automatyczne przenoszenie jest włączone przy integracji natywnej. CordPlus sprawdza klienta co 15 sekund, przy wyjściu i przez osiem kolejnych prób w odstępach sekundowych. Jeśli rozpozna nowy plik i nowy klient jeszcze nie działa, tworzy osobną kopię oryginału i zachowuje ustawienia oraz tło. Nie dodaje usługi ani wpisu autostartu. Po aktualizacji wykonanej przy wyłączonym CordPlusie lub po uruchomieniu nowego klienta przed zakończeniem przenoszenia ponownie otwórz instalator.

Znane obrazy identyfikuje SHA-256. Dla nowego obrazu [PhoenixLayout.cs](src/phoenix/PhoenixLayout.cs) szuka przeniesionych fragmentów na podstawie [mapy 101321](src/phoenix/phoenix.map) lub [mapy 101652](src/phoenix/phoenix_101652.map). Instalacja wymaga jednoznacznego dopasowania wszystkich punktów, spójnych celów wywołań, zgodnych sekcji i danych oraz podpisu wydawcy oryginału. Zmiana rejestrów lub układu obiektów może wymagać nowego profilu. Raport porównawczy wymaga tylko nowego pliku i .NET Framework 4.8.

```powershell
.\tools\Compare-Phoenix.ps1 -Phoenix "$env:LOCALAPPDATA\Discord\phoenix-2.0.101652\Discord.exe"
```

Wtyczki są domyślnie wyłączone. Obie opcje odznak są domyślnie włączone. Przy widocznym statusie i włączonym udostępnianiu klient wysyła do cord.plus tymczasowy skrót identyfikatora konta. Ustawienia są wspólne dla profilu Windows i trafiają do `%LOCALAPPDATA%\CordPlus\settings.ini`.

Zębatka po lewej stronie gwiazdki otwiera ustawienia wtyczki, również gdy wtyczka jest wyłączona. W oknach z przyciskiem **Done** każda zmiana zapisuje się od razu w sekcji `[PluginOptions]`. Wszystkie przełączniki w tych oknach są domyślnie włączone. W edytorze **ImageBackground** zmiany zapisuje przycisk **Apply**.

| Wtyczka | Co można ustawić |
| --- | --- |
| PlatformIndicators | Ikony urządzeń na liście DM, w profilach, na listach członków serwerów i grup oraz na czacie. Osobna opcja steruje widocznością własnego wskaźnika. |
| ImageBackground | Położenie i rozmiar do 10 obrazów, kolejność warstw oraz krycie wspólne lub osobne dla każdego obrazu. |
| SilentTyping | Ukrywanie pisania osobno w DM-ach, grupach i na serwerach. |
| NoReplyMention | Domyślne wyłączenie wzmianki osobno przy odpowiedzi znajomemu i osobie spoza listy znajomych. |

## EditHistory

W **CordPlus → Plugins** włącz **EditHistory** z pomarańczowym dymkiem. Gdy Phoenix odbierze zmianę treści Twojej lub cudzej wiadomości dostępnej w pamięci, nad bieżącym tekstem pojawi się jej wcześniejsza wersja zapisana szarą kursywą, np. *Spotkanie o ósmej - edited 19:42*. Godzina edycji jest podana w lokalnym czasie systemowym. Kolejne wersje są uporządkowane od najstarszej. Poprzedni tekst jest wyświetlany dosłownie, bez aktywnych wzmianek i formatowania Markdown.

Historia działa niezależnie od **MessageLogger**. CordPlus przechowuje treść tylko w pamięci procesu, osobno dla każdego konta. Wyłączenie wtyczki ukrywa historię i zatrzymuje rejestrowanie kolejnych zmian. Pełne zamknięcie Discorda usuwa historię. Po zapełnieniu bufora 8 MiB klient pomija nowe wpisy do restartu. Wtyczka nie odtwarza edycji sprzed jej włączenia ani poprzednich wersji plików.

## ImageBackground

Edytor pozostaje na środku przyciemnionego okna Discorda. Można przesuwać obrazy i miniatury w podglądzie. Zamknięcie ustawień lub opuszczenie karty **Plugins** zamyka edytor i odrzuca niezastosowane zmiany.

Obrazy w głównym oknie Discorda są nakładane na kolor lub gradient motywu. Ustawienia i wyskakujące okna zasłaniają tło tam, gdzie się pojawiają. Pasek nowych wiadomości, przyciski i pole wpisywania zachowują kolory Discorda. Osobne okna zachowują własne tło.

1. W **CordPlus → Plugins** włącz **ImageBackground** i kliknij zębatkę. Edytor skaluje schemat do wielkości okna Discorda. Granice listy serwerów, kanałów, czatu i listy członków odczytuje z paneli rysowanych przez klienta. Gdy nie może rozpoznać układu, wyświetla **Approximate panel sizes**. Po zmianie rozmiaru okna lub szerokości paneli podgląd odświeża się automatycznie.
2. Kliknij **Choose images** lub przeciągnij pliki na pole pod podglądem. Edytor przyjmuje pliki PNG, JPG/JPEG i BMP do 5 MB i 64 megapikseli każdy. Każdy obraz trafia na środek w największym rozmiarze, który mieści się w całości.
3. Przesuń obraz, aby wyrównać go do krawędzi okna lub do środka. Turkusowe linie pojawiają się tylko podczas przyciągania do osi. Granice paneli służą wyłącznie jako wskazówki. Przeciągnij prawy dolny róg, by swobodnie zmieniać szerokość i wysokość, również do szerokości paska serwerów. Przytrzymaj **Shift** podczas przeciągania, aby wrócić do oryginalnych proporcji. Krzyżyk w lewym górnym rogu usuwa obraz.
4. Kliknij miniaturę, aby zaznaczyć warstwę. Przeciągnij miniaturę w lewo lub w prawo, aby zmienić kolejność. Warstwa skrajnie po prawej znajduje się na wierzchu.
5. Suwak **Opacity** działa od 5% do 100% co 5 punktów. Pozycje 5%, 50% i 100% odpowiadają dawnym 5%, 30% i 60%, czyli rzeczywistemu kryciu 2,5%, 15% i 30%. Starsze ustawienia są dopasowywane do najbliższego dostępnego kroku.
6. Domyślnie **Sync** jest włączony. Wyłącz go, żeby suwakiem zmieniać krycie zaznaczonego obrazu. Po włączeniu **Sync** wszystkie obrazy przyjmą krycie zaznaczonego. Kolejne wyłączenie przywróci indywidualne wartości, również po zapisaniu i ponownym otwarciu układu.
7. **Clear** usuwa wszystkie obrazy z podglądu, włącza **Sync** i przywraca suwak do 50%. **Apply** zapisuje układ. **Cancel**, Escape i zamknięcie okna odrzucają zmiany. Możesz przygotować tło przy wyłączonej wtyczce i włączyć je później.

Przy otwieraniu starszych układów edytor pomija pliki powyżej 5 MB i obrazy w nieobsługiwanych formatach. Wyświetla wtedy ostrzeżenie. Dopiero kliknięcie **Apply** usuwa pominięte warstwy z zapisanego układu.

Kopie obrazów i układ są w `%LOCALAPPDATA%\CordPlus\ImageBackground.cpb`. Przeniesienie oryginałów nie zmienia tła. Wyłączenie wtyczki zachowuje plik, a odinstalowanie CordPlusa go usuwa.

## Gdzie szukać kodu

| Obszar | Punkt wejścia | Co tam jest |
| --- | --- | --- |
| Instalator | [Program.cs](src/installer/Program.cs) | Obsługa parametrów i otwieranie okna WPF |
| Okno | [Installer.cs](src/installer/Installer.cs) | Stany przycisków i komunikaty. Pliki `.View.cs` i `.Motion.cs` odpowiadają za widok i animacje |
| Instalacja | [Installer.Setup.cs](src/installer/Installer.Setup.cs) | Zmiana plików, restart i odzyskiwanie po błędzie |
| Phoenix | [Phoenix.cs](src/phoenix/Phoenix.cs) | Sprawdzanie wydania i kopii. Pliki `.Processes.cs` i `.SupportFiles.cs` obsługują procesy i pliki pomocnicze |
| Aktualizacje | [Updates.cs](src/updates/Updates.cs) | Metadane, porównanie wersji. `UpdateMonitor` odświeża stan, `UpdateNotice` pokazuje okno, `ReleasePackage` sprawdza podpis |
| Tło | [BackgroundSession.cs](src/background/BackgroundSession.cs) i [render.hpp](src/native/background/render.hpp) | Edytor WPF, zapis układu i przekazanie obrazu do Direct3D przez pamięć współdzieloną |
| Odznaki | [Badges.cs](src/badges/Badges.cs) | Sesja i odświeżanie. `BadgeProtocol` obsługuje komunikację, `BadgeView` opisuje pamięć współdzieloną |
| Karty ustawień | [plugins.cpp](src/native/plugins.cpp) | Budowa widoków z modułów `settings/`, `gpui/` i `badges/` |
| Nawigacja | [settings.asm](src/native/settings.asm) | Punkt wejścia dla modułów `asm/*.inc` |
| Wtyczki | [catalog.json](plugins/catalog.json) | Kolejność i wartości domyślne. Implementacje są obok, a [manager.hpp](src/native/runtime/manager.hpp) steruje startem, zapisem i zatrzymaniem |
| Budowanie | [build.ps1](build.ps1) | Kolejność kroków. W `tools/build/` są konfiguracja, kompilacja, testy i publikacja lokalna |

Przy zmianach wyglądu zacznij od [siatki kafelków](src/native/settings/grid.hpp), [karty Settings](src/native/settings/general.hpp) albo [widoku odznak](src/native/badges/widgets.hpp). Wspólne pola stylu GPUI mają nazwy w [style.hpp](src/native/gpui/style.hpp). Układ pamięci po stronie C++ w [presence.hpp](src/native/badges/presence.hpp) musi odpowiadać [BadgeView.cs](src/badges/BadgeView.cs).

Kompilator tworzy po jednym obiekcie dla C++ i ASM. Kolejność nagłówków w `plugins.cpp` i plików `.inc` w `settings.asm` wpływa na wynik. Pliki w `build/` powstają automatycznie. Wersję ustala [app.manifest](src/app.manifest), a [releases.txt](src/releases.txt) przechowuje sumy zainstalowanych obrazów potrzebne do aktualizacji starszych wydań.

## Budowanie i testy

Wymagane są Windows x64, .NET Framework 4.8, PowerShell, Python 3.11 lub nowszy, MSVC x64 z `cl.exe` i `ml64.exe`, Windows SDK z `fxc.exe` oraz oryginalny obraz obsługiwanej wersji Phoenix. Pełny proces, także z opcją `-Test`, podpisuje wydanie i sprawdza podpis. Wymaga istniejącego klucza wydawniczego na profilu autora. Repozytorium zawiera wyłącznie klucze publiczne.

W katalogu głównym projektu uruchom w PowerShellu

```powershell
python -m pip install --target .work\lib -r requirements-test.txt
$env:PYTHONPATH = (Resolve-Path .work\lib).Path
.\build.ps1 -Test
```

Budowanie wymaga obu wzorców. Opcja -Phoenix101652 wskazuje nowszą wersję, domyślnie .work\phoenix-2.0.101652.original albo plik lokalnej instalacji. Dla 101321 parametr -Phoenix pozwala wskazać oryginalny obraz lub kopię `.cordplus-original`. Domyślnie kompilacja korzysta z lokalnej kopii `.work\phoenix-2.0.101321.original`, a przy jej braku szuka klienta referencyjnego w profilu Windows. Skrypt `.\tools\Get-PhoenixReference.ps1` w PowerShell 7.3+ pozwala odtworzyć tę kopię z archiwum Discorda i sprawdza sumy obu plików. Tryb `-Test` odtwarza i porównuje mapę, a następnie wykonuje testy. Poprawnie zbudowany instalator trafia obok `build.ps1`. Samo budowanie nie instaluje rozszerzenia.

- `tests/FileTests.cs` sprawdza instalację, ponowną instalację i odtworzenie oryginału na kopii roboczej.
- `tests/InstallerTests.cs` sprawdza okno WPF, ikony, animacje i powiadomienia. Zrzuty trafiają do `build/installer-*.png`.
- `tests/BackgroundTests.cs` sprawdza edytor i zapis tła. Zrzuty trafiają do `build/background-*.png`. Test `tests/background.cpp` sprawdza rysowanie paneli na programowym urządzeniu Direct3D 11 WARP.
- `tests/UpdateTests.cs` i `tests/BadgeTests.cs` sprawdzają podpis, metadane, odznaki i zmiany konta na danych testowych.
- `tests/manager.cpp` i `tests/catalog_test.py` sprawdzają cykl życia oraz zawartość katalogu. `tests/fixture/` zawiera osobną wtyczkę testową.
- `tests/verify_ui.py`, `tests/native_test.py` i `tests/features.py` uruchamiają scenariusze natywne. W `tests/emulation/` znajdują się środowiska Unicorn i scenariusze konkretnych funkcji.
- `tests/UpgradePair.cs` jest dodatkowym testem przejścia między dwoma lokalnymi wydaniami.
- `tests/current_test.py` sprawdza w profilu 101652 obsługę kliknięcia, wybór widoku i zawartość obu kart. Porównuje też obsługę stron „Język i czas” i „Phoenix” z oryginalnym klientem.
- `tests/emulation/edit_history.py` sprawdza w obu profilach częściowe aktualizacje tekstu i wymianę całych wiadomości w Phoenix, kolejność wersji, czas lokalny, duplikaty, zmianę konta, limit pamięci oraz restart.

Testy emulują część wywołań Windows i GPUI. Wygląd kart w działającym Discordzie i odznaki pomiędzy dwoma kontami wymagają oddzielnej weryfikacji.

## Pliki w repozytorium

Git powinien śledzić źródła, testy, zasoby, `tools/build/`, manifest, historię wydań i oba publiczne pliki `src/*Key.txt`. [Reguły ignorowania](.gitignore) wykluczają lokalne kompilacje, archiwa wydań, ustawienia, kopie Discorda oraz materiały prywatne, w tym `tools/CordPlus-key.enc` i pliki DPAPI. Przed pierwszym commitem sprawdź listę za pomocą `git status --short --untracked-files=all`. Instalatory można dołączać do wydań GitHub Releases.
