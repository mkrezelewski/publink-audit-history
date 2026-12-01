# Publink Dokumenty — Historia zmian (MVP dla kontroli RIO)

Narzędzie dla **Skarbnika JST** i zespołu finansowo-księgowego pozwalające w kilkadziesiąt sekund przygotować czytelny materiał dowodowy do kontroli **Regionalnej Izby Obrachunkowej (RIO)**: kto, kiedy i co zmienił na umowach, aneksach, harmonogramach płatności oraz powiązanych dokumentach.

- **Architektura docelowa (+6 miesięcy: Podatki i Dotacje, Slajd 4):** [ARCHITECTURE.md](./ARCHITECTURE.md) oraz interaktywna prezentacja [_artifacts/architecture-slajd4.html](./_artifacts/architecture-slajd4.html) *(pliki `.html` w `_artifacts/` są samowystarczalne offline — najlepiej otworzyć je lokalnie w przeglądarce po sklonowaniu repo, ponieważ GitHub wyświetla ich kod źródłowy)*
- **Live Demo (GCP Cloud Run, `europe-central2`):** `https://publink-audit-demo-464473743143.europe-central2.run.app`
  *(dostęp zabezpieczony HTTP Basic Auth — login i hasło przekazane osobno w wiadomości rekrutacyjnej, aby dane deweloperskie z bazy nie były otwarte publicznie dla botów i indeksowania)*

---

## Proces mojej pracy nad zadaniem

### Etap 1 – rozpoznanie środowiska

Połączyłem się ze wskazaną bazą danych (`sqldb-umowy-dev`) i ręcznie przejrzałem jej podstawowe struktury. Następnie przekazałem temat agentowi, aby wygenerował pełny schemat bazy i przeanalizował dane, a kluczowe liczby zweryfikowałem bezpośrednio na zapytaniach SQL (raport: [_artifacts/database-structure-analysis.html](./_artifacts/database-structure-analysis.html)).

Analiza rzeczywistych danych pokazała istotne różnice względem skróconego opisu w treści zadania:
- W bazie istnieją **42 tabele** i **8 905 wpisów** w `dbo.AuditLog` dla **58 organizacji** (tylko jedna — *Urząd Gminy Łabowa* — ma uzupełnione `BuyerName` w `OrganizationSettings`).
- Oprócz wymienionych `EntityType 0..7` występują typy `8..22` (m.in. `Obligations=14`, `CruPublications=15`, `ContractChange=16`, `Disclosure=17`, `DocumentBudgetPosition=18`, `DocumentApprovalEvent=19`) oraz 195 technicznych wpisów `Type=0`.
- **Hierarchia 2-poziomowa:** zmiany z aneksów (`AnnexChange`), część harmonogramów płatności i załączników mają `ParentId = AnnexId`, a nie `ContractId`.
- **Ukryte soft-delety:** 490 usunięć umów, aneksów, faktur i plików zapisano jako `Type=3 (Modified)` z kolumną `DeletedDate`, podczas gdy `PaymentSchedule` i `ContractFunding` używają fizycznego `Type=2 (Deleted)`.
- **11% rekordów (981 wierszy)** ma ucięty JSON w kolumnie `PrimaryKey` (limit 40 znaków), natomiast `OldValues`, `NewValues` i `AffectedColumns` mają 100% poprawnego JSON-a.
- **Samodzielne dokumenty:** ponad połowa wpisów dla faktur i załączników nie jest powiązana z żadną umową (`ParentId IS NULL`).
- `AuditLog.CreatedDate` jest zapisywane w **UTC**, mimo polskich danych JST (konieczna konwersja do `Europe/Warsaw`).

### Etap 2 – discovery produktowe

1. Przegląd przepisów dotyczących kontroli RIO oraz wymagań dla JST, w tym zmian wchodzących w 2026–2027 roku (Centralny Rejestr Umów — art. 34a–34b u.f.p., KSeF, wymogi dowodowe i czas polski CET/CEST; raport: [_artifacts/rio-audit-research.html](./_artifacts/rio-audit-research.html)).
2. Ustalenie docelowej persony MVP: **Skarbnik JST** — osoba często nietechniczna, pracująca pod presją czasu podczas kontroli, potrzebująca czytelnej odpowiedzi po polsku i pliku gotowego dla kontrolera, a nie surowego zrzutu JSON-ów.
3. Analiza spójności wizualnej z ekosystemem **Publink Dokumenty** (`Manrope`, granat `#1A2569`, spokojny interfejs bez alarmistycznych etykiet typu „FRAUD / RED FLAG”), prototypowanie i dopracowanie makiety w Claude Design.
4. Na bazie tego discovery podjąłem 3 kluczowe decyzje produktowo-biznesowe opisane w kolejnej sekcji.

### Etap 3 – specyfikacja, implementacja i weryfikacja

1. Spisanie twardego kontraktu API i reguł domenowych ([_artifacts/spec-01-api-and-domain.md](./_artifacts/spec-01-api-and-domain.md)) oraz przegląd specyfikacji z 4 perspektyw (**AppSec**, **architektury SQL**, **UX/WCAG 2.1 AA** i **QA**) przed napisaniem kodu.
2. Implementacja warstwy odczytu w **.NET 10 + EF Core 10 (`NoTracking`)** z izolacją najemców (`OrganizationId` wymuszane przez EF Core Global Query Filters na wszystkich tabelach domenowych) oraz frontendu w **React 19 + TypeScript + Vite**.
3. **Testy automatyczne:** **86 testów xUnit** (reguły domenowe, strefa `Europe/Warsaw`, ochrona przed CSV Formula Injection, walidacja i testy negatywne API, Basic Auth) oraz scenariusze E2E i eksploracyjne w Playwright.
4. **Weryfikacja na realnych danych i narzędziach odbiorcy** (Excel / Apple Numbers) doprowadziła do dopracowania kluczowych detali użyteczności (opisanych poniżej w decyzjach #1–#3) oraz wdrożenia kontenera (non-root `Dockerfile`) na **GCP Cloud Run** z sekretami w **GCP Secret Manager**.

---

## 3 kluczowe decyzje produktowo-biznesowe (niewymuszone treścią zadania)

### 1. Dwa punkty wejścia („Dziennik zmian” + „Umowy ze zmianami”) oraz jawne rozróżnienie dokumentów poza umowami

- **Problem biznesowy:** Surowy, chronologiczny log zmian nie pokrywa obu scenariuszy pracy podczas kontroli RIO — raz trzeba przejrzeć wszystkie zdarzenia z zadanego okresu, a raz odpowiedzieć na pytanie o konkretną umowę z próby kontrolnej (wraz ze skutkami finansowymi jej aneksów podpiętymi w bazie 2-poziomowo pod `AnnexId`). Jednocześnie ponad połowa zmian na fakturach i załącznikach nie dotyczy żadnej umowy — traktowanie umowy jako jedynego bytu w UI wprowadzałoby Skarbnika w błąd komunikatem „Bez przypisanej umowy”.
- **Rozwiązanie:** Zaprojektowałem dwa uzupełniające się widoki nad wspólnymi filtrami (**Dziennik zmian** oraz **Umowy ze zmianami**) połączone wspólną **Kartą historii umowy** (z pełnym drzewem `Umowa → Aneks → Harmonogramy / Załączniki` oraz przełącznikiem sortowania od najnowszych/najstarszych). W Dzienniku zmian samodzielne dokumenty są jawnie rozróżnione etykietą typu i numerem (np. `Faktura #476e06c6 · Faktura niepowiązana z umową`).
- **Wartość dla Skarbnika:** Skarbnik od razu wybiera widok dopasowany do pytania kontrolera (okres vs konkretna umowa), nie traci zmian finansowych ukrytych za aneksami i jasno odróżnia zmiany na umowach od samodzielnych faktur lub załączników.

### 2. Uczciwość danych dowodowych i czytelność dla nietechnicznego odbiorcy (Plain Polish zamiast logu technicznego)

- **Problem biznesowy:** Surowe rekordy `AuditLog` są nieczytelne dla Skarbnika: jedno działanie użytkownika rozbija się na kilka wierszy technicznych, 490 soft-deletów wygląda w bazie jak zwykła „Modyfikacja” (`Type=3 + DeletedDate`), umowy robocze nie mają numerów, a brak informacji o zakresie dat w bazie sugeruje „brak danych” przy wyborze pustego roku. Z kolei zgadywanie nazw nieudokumentowanych kodów statusu byłoby w narzędziu dowodowym ryzykowne.
- **Rozwiązanie:**
  - Grupowanie technicznych wpisów po `(CorrelationId, RootDocumentId)` w jedną czytelną **operację biznesową** po polsku z tabelą *Było → Po zmianie* oraz jawne wyodrębnienie ukrytych usunięć (`DeletedDate` → **Usunięto** / **Przywrócono**).
  - Unikalne etykiety umów roboczych (`Umowa #d4b732aa (bez numeru)` zamiast powtarzalnego „Umowa bez numeru”), widoczny w podtytule **zakres dostępnych danych wybranego urzędu** (`dane w bazie: DD.MM.RRRR–DD.MM.RRRR`), czytelny stan ładowania przy zmianie filtrów oraz świadome pozostawienie nieudokumentowanych kodów statusu bez zgadywania etykiet.
- **Wartość dla Skarbnika:** Nietechniczny użytkownik rozumie historię bez pomocy działu IT, usunięcia nie giną w szumie edycji, a aplikacja nie wprowadza w błąd fałszywymi etykietami ani niezrozumiałym brakiem wyników.

### 3. Materiał dowodowy dopasowany do realnych narzędzi odbiorcy (CSV dla Excela/Numbers + druk Karty umowy)

- **Problem biznesowy:** Sama tabela w przeglądarce nie kończy pracy Skarbnika — materiał trzeba przekazać kontrolerowi RIO w arkuszu kalkulacyjnym (Excel / Apple Numbers / Calc) lub jako wydruk/PDF dla konkretnej umowy. Niestandardowe wiersze preambuły na początku CSV (o innej liczbie kolumn niż tabela) psuły w praktyce import kolumn i autofiltr w arkuszach kalkulacyjnych.
- **Rozwiązanie:**
  - **Eksport CSV o spójnej strukturze tabelarycznej** (wiersz 1 = nagłówki, stałe 12 kolumn w całym pliku, cytowanie pól wg RFC 4180, końce linii `CRLF`) z separatorem `;` i UTF-8 BOM pod polski Excel i Apple Numbers. Kolumny `Urząd` oraz `Wygenerowano (czas polski)` są obecne w każdym wierszu, a wszystkie komórki przechodzą przez **ochronę przed wstrzyknięciem formuł w arkuszu kalkulacyjnym** (*CSV Formula Injection* — neutralizacja znaków sterujących i wieloliniowych wartości).
  - **Karta historii umowy** z dedykowanym arkuszem `@media print` — przycisk **„Drukuj”** generuje czysty wydruk / PDF z nagłówkiem dowodowym, bez elementów nawigacji aplikacji.
- **Wartość dla Skarbnika:** Plik otwiera się poprawnie w Excelu i Numbers bez ręcznego czyszczenia kolumn, każdy skopiowany wiersz zachowuje kontekst urzędu i czasu polskiego, a przygotowanie odpowiedzi dla RIO zajmuje kilka kliknięć.

---

## Co świadomie pominąłem w MVP i dlaczego

| Obszar | Decyzja w MVP | Uzasadnienie |
|---|---|---|
| **Logowanie SSO / RBAC i rola zewnętrznego kontrolera RIO** | Zastąpione przełącznikiem urzędu (**Tryb MVP**, kontrolowany flagą `Features:AllowOrgDiscovery`) + Basic Auth na instancji demo. | Kontekst tożsamości pochodzi z głównego systemu Publink; w MVP kluczowe jest wymuszenie izolacji `OrganizationId` w każdej kwerendzie (Global Query Filter), bez duplikowania systemu IAM. |
| **Rekonstrukcja stanu umowy „na dzień X” (Point-in-Time Snapshot)** | Świadomie pominięte. | 11% rekordów `AuditLog` ma ucięty `PrimaryKey`, a nie wszystkie historyczne zmiany są kompletne — budowanie „stanu na dzień” na niepełnych danych wprowadzałoby w błąd podczas kontroli. |
| **Komentarze / wyjaśnienia Skarbnika do wpisów audytowych** | Świadomie pominięte. | Baza rekrutacyjna jest `read-only`, a notatki wymagają osobnej tabeli z własnym audytem i uprawnieniami — naturalny kandydat na etap 2. |
| **Zgadywanie nazw nieudokumentowanych enumów z bazy** | Pozostawione jako wartości liczbowe (np. `Status: 0 → 2` na fakturze). | W bazie brak tabel słownikowych dla `InvoiceStatus`, `ContractFlags`, `ApprovalStatus`. W narzędziu dowodowym dla RIO błędna, zgadnięta etykieta jest groźniejsza niż surowy kod — w produkcji słownik pochodzi ze współdzielonego kontraktu domeny Publink. |
| **Eksport natywny `.xlsx` (wiele arkuszy z podsumowaniem)** | Zastosowano CSV (12 kolumn, `;`, BOM) + druk/PDF. | CSV pokrywa podstawowy scenariusz przekazania danych do arkusza bez dodatkowych zależności; wieloarkuszowy `.xlsx` z arkuszem podsumowania ma sens po potwierdzeniu adopcji. |
| **Dedykowany Audit Service / Outbox / Kafka** | Zastosowano bezpośredni Read Side na `dbo.AuditLog`. | Dla 8 905 rekordów w jednej bazie SQL byłaby to przedwczesna złożoność (YAGNI). Kontrakt API już dziś oddziela model operacji od struktury tabeli i sygnalizuje kompletność danych (`consistencyStatus`) — szczegóły w [ARCHITECTURE.md](./ARCHITECTURE.md). |
| **Live SDK analityki produktowej i pełny audyt WCAG z czytnikiem ekranu** | Wdrożono fundamenty WCAG 2.1 AA (kontrast, focus trap, semantyczna tabela, klawiatura) oraz zaprojektowano plan metryk poniżej. | Brak infrastruktury telemetrycznej w zadaniu; pełna deklaracja dostępności i testy NVDA/VoiceOver wymagają osobnego cyklu QA przed wdrożeniem w sektorze publicznym. |

---

## Analityka produktowa — jak mierzyć sukces po wdrożeniu

*Uwaga: w MVP nie podpinano zewnętrznego SDK telemetrycznego — poniższa tabela definiuje gotowy, minimalny plan pomiaru do wdrożenia przy integracji z produkcyjną analityką Publink.*

W środowisku JST obowiązuje ścisła higiena danych (RODO, tajemnica przedsiębiorstwa): **żaden event analityczny nie może zawierać treści wpisywanych w wyszukiwarkę, kwot umów, nazw kontrahentów ani adresów e-mail** (wyłącznie zanonimizowane ID, kategorie i przedziały liczbowe).

| Metryka | Cel (Hipoteza sukcesu) | Jak mierzymy (eventy bez PII) | Co nam mówi |
|---|---|---|---|
| **Time-to-Evidence (mediana)** | `< 60 s` od wejścia w widok do pobrania CSV lub wydruku Karty umowy | `audit_view_opened` → `audit_export_csv` / `audit_print_card` (czas aktywnej sesji, z odcięciem bezczynności `> 15 min`) | Czy Skarbnik realnie znajduje dowód szybciej niż dotychczas (telefon do IT / ręczne szukanie). |
| **Adopcja eksportu i karty umowy** | `≥ 40%` aktywnych sesji kończy się otwarciem Karty umowy lub eksportem | Stosunek sesji z `audit_timeline_opened` / `audit_export_csv` / `audit_print_card` do wszystkich sesji | Czy funkcja rozwiązuje realne zadanie „przekaż dowód RIO”, a nie służy wyłącznie jako podgląd. |
| **Skuteczność filtrów i Zero-Results Rate** | `< 15%` zapytań zwracających 0 wyników | `audit_filter_applied` (`preset`, `category`, `tab`, `has_search: bool`, `result_bucket: 0 / 1-10 / 10+`) | Czy domyślne presety (np. Rok budżetowy) i kategorie RIO trafiają w realne pytania kontrolerów. |
| **Podział użycia zakładek** | Monitorowanie proporcji `Dziennik zmian` vs `Umowy ze zmianami` | `audit_tab_switched` (`target_tab`) | Który punkt wejścia częściej wybiera Skarbnik i który powinien być domyślny w kolejnej iteracji. |
| **Niezawodność i wydajność** | `p95 < 800 ms`, `error_rate < 0.5%`, `truncated_exports < 2%` | Metryki serwerowe HTTP + licznik nagłówka `X-Export-Truncated` (ustawianego po przekroczeniu limitu `5 000` operacji / `25 000` wierszy CSV) | Czy skala danych wymaga już optymalizacji indeksów lub migracji do osobnego Read Store (trigger T2 w `ARCHITECTURE.md`). |

---

## Uruchomienie lokalne (bez sekretów w repozytorium)

Connection string do Azure SQL **nie jest przechowywany w repozytorium** (w `appsettings.json` jest pusta wartość, a wzór znajduje się w [backend/src/Publink.Audit.Api/appsettings.Example.json](./backend/src/Publink.Audit.Api/appsettings.Example.json)).

### Opcja A: Docker (1 kontener — API + zbudowany React SPA)

```bash
docker build -t publink-audit .
docker run --rm -p 8080:8080 \
  -e ConnectionStrings__RekrutacjaDb="<CONNECTION_STRING>" \
  -e Features__AllowOrgDiscovery=true \
  publink-audit
```
Aplikacja dostępna pod `http://localhost:8080`.
*(Opcjonalnie można włączyć Basic Auth ustawiając `-e DemoAuth__Password="..."` — domyślny login to `publink`, można go zmienić przez `-e DemoAuth__Username="..."`.)*

### Opcja B: Lokalnie (.NET 10 SDK + Node 22)

1. **Backend:**
   ```bash
   cd backend/src/Publink.Audit.Api
   dotnet user-secrets set "ConnectionStrings:RekrutacjaDb" "<CONNECTION_STRING>"
   dotnet run --urls http://127.0.0.1:5055
   ```
   *(Uwaga: `dotnet run` startuje w profilu `Development`, w którym przełącznik urzędów `AllowOrgDiscovery` jest automatycznie włączony — w przeciwieństwie do kontenera `Production`.)*

2. **Frontend (w osobnym terminalu):**
   ```bash
   cd frontend
   npm ci
   npm run dev
   ```
   Aplikacja dostępna pod `http://localhost:5173` (Vite proxy kieruje `/api` na `http://127.0.0.1:5055`).

3. **Testy automatyczne (86 testów, bez dostępu do sieci — z katalogu głównego repozytorium):**
   ```bash
   dotnet test backend/Publink.Audit.slnx
   ```
