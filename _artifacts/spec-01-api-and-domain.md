# SPEC-01 (v2): Kontrakt API, Model Domenowy Odczytu, Bezpieczeństwo i WCAG 2.1 AA

**Status:** Utwardzona po 4-agentowym review (AppSec, Architecture/SQL, UX/WCAG, QA) — gotowa do akceptacji przed Etapem 2  
**Tryb pracy:** Spec-Driven Development  
**Baza źródłowa:** `sqldb-umowy-dev` (Azure SQL, read-only `app-umowy-dev-ro`, `MultipleActiveResultSets=False`)  
**Zweryfikowane fakty z Gate 0:** `AuditLog.Id` = `int`; `AuditLog.CreatedDate` = `datetime2` w **UTC** (potwierdzone 0 min różnicy względem `CruPublications.PublishedAt` `+00:00`, szczyt 6–14 UTC = 7–15 CET / 8–16 CEST).

---

## 1. Decyzje architektoniczne i bezpieczeństwa (ADR)

| Obszar | Decyzja | Uzasadnienie |
|---|---|---|
| **Backend** | ASP.NET Core Minimal API (`.NET 10`) | Czyste endpointy read-only, RFC 7807 `ProblemDetails`, natywne OpenAPI. |
| **Dostęp do danych** | **EF Core 10 (`QueryTrackingBehavior.NoTracking`)** + **Global Query Filter** po `OrganizationId` | Spójność ze stosem Publinka, pełne bezpieczeństwo typów, brak ciężkich agregatów DDD (czysty CQRS Read Side). Przy `MultipleActiveResultSets=False` wszystkie zapytania na jednym `DbContext` wykonujemy **sekwencyjnie** (nigdy `Task.WhenAll` na tym samym kontekście). |
| **Strategia odczytu (Etap 1 + Etap 2)** | **Etap 1:** lekka projekcja dla 1 organizacji (SQL filtruje `OrganizationId`, `CreatedDate`, szum `Type=0`/słowniki; bez `OldValues`/`NewValues`, z wyjątkiem pobrania pola `DeletedDate` dla wierszy z `AffectedColumns LIKE '%DeletedDate%'`) → klasyfikacja, agregacja KPI/`categoryCounts` i paginacja w pamięci C#. **Etap 2:** dociągnięcie ciężkich JSON-ów tylko dla N operacji strony (`WHERE OrganizationId = @orgId AND CorrelationId IN (@ids)`). | Single Source of Truth dla reguł biznesowych bez kruchego SQL-JSON; max 5 475 wierszy/org = ~1–2 MB RAM i ~20–40 ms. **Jawny próg skalowania MVP:** do ~50 tys. wierszy/org; powyżej przejście na zmaterializowany Read Store (Slajd 4). |
| **Przyszłościowość (+6 mies. Podatki i Dotacje)** | `sourceModule: "Contracts"` + `sourceModuleLabel: "Umowy"`; enum `ConsistencyStatus` (`Complete \| Partial \| Pending \| Compensated`) + `consistencyIssue: string \| null`; uniwersalny `subject` i ścieżka `/api/audit/documents/{documentId}/timeline` z nullable polami umownymi. | Zero over-engineeringu dziś (brak Outboxa/Sagi w MVP), zero breaking changes po dodaniu `Taxes` i `Grants`. |
| **Bezpieczeństwo i Sekrety** | Connection string wyłącznie przez `dotnet user-secrets` / env `ConnectionStrings__RekrutacjaDb` (`Encrypt=True;TrustServerCertificate=False`). **Zakaz** `EnableSensitiveDataLogging()`, `EnableDetailedErrors()` i logowania query stringu `?search=` / PII. Globalny exception handler bez stack trace (`traceId` dla `500`). Nagłówki `Cache-Control: no-store, private` i `X-Content-Type-Options: nosniff` na `/api/audit/*`. Jawna allowlista CORS z konfiguracji. | Ochrona danych 58 JST i RODO. W trybie MVP brak AuthN/AuthZ jest jawnym ograniczeniem demo (w produkcji `organizationId` pochodzi z JWT/ACL, a `/api/organizations` jest wyłączony flagą `Features:AllowOrgDiscovery`). |

---

## 2. Reguły domenowe (Read Model)

### 2.1. Izolacja najemców (Multi-tenancy — wymóg bezpieczeństwa)
- Parametr `organizationId` (GUID, `!= Guid.Empty`) jest **wymagany** w każdym `/api/audit/*` (brak/błąd → `400 Bad Request`).
- **Każde zapytanie** — Etap 1, Etap 2 (`CorrelationId IN`), oba kroki 2-hop w `timeline` oraz batch-lookup do `DocumentHeader` i `Contractor` — filtruje `OrganizationId == @organizationId`.
- Dla obcego lub nieistniejącego `documentId` zawsze zwracamy **`404 Not Found`** (nigdy `403`, brak wyroczni istnienia).

### 2.2. Zamknięty słownik akcji (Plain Polish / ASD-STE100)
Wewnątrz C# `enum AuditAction` serializowany jako string (`JsonStringEnumConverter`):

| Wartość API (`action`) | Etykieta PL (`actionLabel`) | Reguła |
|---|---|---|
| `Added` | `Dodano` | `Type == 1` (poza CRU/Approval) |
| `Modified` | `Zmieniono` | `Type == 3` bez przejścia `DeletedDate` `null↔data` |
| `Deleted` | `Usunięto` | `Type == 2` (hard-delete) **LUB** `Type == 3` gdy `DeletedDate`: `null`/brak → data |
| `Restored` | `Przywrócono` | `Type == 3` gdy `DeletedDate`: data → `null` |
| `CruPublished` | `Opublikowano w CRU` | `EntityType == 15` przy `Type == 1` lub zmianie `PublishedAt`/`CruSystemNumber` |
| `CruWithdrawn` | `Wycofano z CRU` | `EntityType == 15` gdy `IsWithdrawn`: `false` → `true` |
| `Approved` | `Zaakceptowano` | `EntityType == 19` (`DocumentApprovalEvent`) |

### 2.3. Klucz grupowania, zakres encji i oczyszczanie szumu
- **Klucz grupowania operacji:** **`(CorrelationId, RootDocumentId)`** — rozwiązuje problem transakcji masowych (do 100 wierszy / wiele umów w jednym `CorrelationId`) i zapobiega mieszaniu obcych umów przy `search`.
- **Odfiltrowane jako szum techniczny:** `Type == 0` oraz encje słownikowe bez kontekstu umowy (`Tag=11`, `TagAssignment=12`, `TagRelation=13`, `ApprovalFlow=20`, `DocumentTemplate=22`, `Unknown=0` z `ParentId == null`).
- **Mapowanie `objectType` (English PascalCase) → `objectLabel` (Plain Polish):**
  - `1` → `Contract` (`Umowa`)
  - `2` → `Annex` (`Aneks`)
  - `3` → `AnnexChange` (`Zmiana z aneksu`)
  - `4` → `File` (`Załącznik`)
  - `5` → `Invoice` (`Faktura`)
  - `6` → `PaymentSchedule` (`Harmonogram płatności`)
  - `7` → `ContractFunding` (`Finansowanie umowy`)
  - `14` → `Obligation` (`Zaangażowanie budżetowe`)
  - `15` → `CruPublication` (`Publikacja CRU`)
  - `16` → `ContractChange` (`Zmiana warunków umowy`)
  - `17` → `Disclosure` (`Wyłączenie jawności`)
  - `18` → `BudgetPosition` (`Klasyfikacja budżetowa`)
  - `19` → `ApprovalEvent` (`Akceptacja`)
  - Inne → `Other` (`Inny dokument`).
- **Allowlista pól w `changes[]` i bezpieczeństwo parsowania JSON:**
  - `PrimaryKey` nigdy nie jest parsowany jako wymagany JSON.
  - `OldValues`/`NewValues`/`AffectedColumns` parsowane przez `JsonDocument` z `MaxDepth = 16`, limitem 64 KB i `try/catch (JsonException)`.
  - `SentPayload` / `CruDetailsPayload` zamieniane na `"Zaktualizowano dane wysłane do CRU"`.
  - Dla `Disclosure (17)` wyświetlamy tylko metadane wyłączenia (`Zakres`, `Podstawa`, `Organ wyłączający`), bez potencjalnych wrażliwych komentarzy/PII.
  - Rozwiązywanie ID: `ContractorId` → nazwa z `Contractor` (z filtrem `OrganizationId`); zewnętrzne ID bez słownika (`OrdererId`, `SubUnitId`) → `"Podmiot zewnętrzny (ref. xxxxxxxx)"`.
- **Rozpoznawanie akcji systemowych (null-safe):** jawna lista znanych prefiksów/identyfikatorów systemowych (`"System —"`, `"System"`, pusty/`null`), z bezpiecznym domyślnym `isSystem = false` (nie `!Contains('@')`, żeby login bez `@` nie zniknął przy `hideSystem=true`). Etykieta UI: `"System (automatycznie)"`.

### 2.4. Kategorie merytoryczne (multi-label)
- `financial`: `EntityType IN (6, 7, 14, 18)` lub zmiana pól kwotowych (`ContractGrossValue`, `ContractNetValue`, `GrossValue`, `NetValue`, `PaymentValue`, `Value`, `Amount`, `FundsSecured`).
- `deleted`: dowolny wiersz w operacji ma `action == Deleted` (NIE `Restored`).
- `annex`: `EntityType IN (2, 3)` lub wiersz podpięty pod aneks (2-hop).
- `dates`: zmiana pól datowych (`ConclusionDate`, `EffectiveDate`, `ExecutionDate`, `TerminationDate`, `PaymentDueDate`, `PaymentDate`, `ChangeDate`).
- `cru`: `EntityType IN (15, 17)`.

### 2.5. Hierarchia 2-hop (Umowa → Aneks → Dzieci) i `search`
- Dla umowy `@contractId`: pobieramy jej aneksy (`DocumentHeader WHERE OrganizationId = @orgId AND ParentId = @contractId`). Wpisy na samej umowie mają `indentLevel = 0`, wpisy na aneksach i ich dzieciach (`AnnexChange`, `PaymentSchedule`, `File`) mają `indentLevel = 1` + `isViaAnnex = true`.
- Jeśli `documentId` w `/timeline` wskazuje na **Aneks** (`DocumentType == 2` z `ParentId != null`), endpoint rozwiązuje i zwraca pełną historię nadrzędnej umowy.
- `search` obejmuje: numer umowy, przedmiot umowy (**włącznie z `DeletedDate IS NOT NULL`**), nazwę kontrahenta (`Contractor.Name`) oraz `UserEmail`, z rozwinięciem 2-hop na aneksy dopasowanych umów.
- Dla niepowiązanych `File`/`Invoice` (`ParentId == null`): próbujemy fallbacku do bieżącej tabeli `File`/`Invoice`; jeśli nadal brak umowy → `subject = null`, `canOpenTimeline = false` (UI wyświetla `"Bez przypisanej umowy"`, bez klikalnego linku).

### 2.6. Strefa czasowa i formatowanie wartości (Plain Polish)
- `AuditLog.CreatedDate` w EF Core mapowane z jawnym `ValueConverter` (`DateTimeKind.Utc`) → konwersja do `Europe/Warsaw` (CET `+01:00` / CEST `+02:00`).
- Granice `from`/`to` (`YYYY-MM-DD`) przeliczane z pełnych dni w `Europe/Warsaw` na UTC (`[fromStartUtc, toNextDayStartUtc)`).
- **Formatowanie wartości:**
  - Kwoty: `120\u00A0000,00\u00A0zł` (spacja nierozdzielająca, 2 miejsca po przecinku).
  - Daty: `DD.MM.RRRR`, znaczniki czasu: `DD.MM.RRRR, HH:mm` (nagłówek kolumny: `"Data i godzina (czas polski)"`).
  - Boolean: `true` → `"Tak"`, `false` → `"Nie"`.
  - `null` / pusty: `"—"` (pauza `U+2014`).
  - Spójna terminologia UI: **`Operacja`** (wiersz tabeli), **`Zmienione pole`** (wiersz diffa), **`Umowy ze zmianami`** (KPI), **`Było` / `Po zmianie`** (nagłówki diffa).

---

## 3. Kontrakt API (4 endpointy + walidacja)

### 3.1. `GET /api/organizations`
Zwraca listę organizacji posortowaną malejąco po `auditEventCount`, wraz z zakresem dat (`earliestEventAt`, `latestEventAt` w `Europe/Warsaw`), żeby UI mógł dobrać sensowny domyślny okres. W produkcji zamykany flagą `Features:AllowOrgDiscovery`.

### 3.2. `GET /api/audit/operations`
**Walidacja wejścia (`400 Bad Request` `ProblemDetails`):**
- `organizationId`: wymagany poprawny GUID `!= Guid.Empty`.
- `from`, `to`: poprawny format `YYYY-MM-DD`, `from <= to`, maks. rozpiętość `1096` dni (~3 lata budżetowe RIO).
- `category`: wyłącznie `all | financial | deleted | annex | dates | cru`.
- `search`: max `200` znaków, `Trim()`, bez znaków kontrolnych; znaki `%`, `_`, `[` traktowane jako literały.
- `page`: `1..10_000`; `pageSize`: `1..100` (domyślnie `20`).

**Zasada liczenia KPI i `categoryCounts`:**
- `kpi` i `categoryCounts` liczone są po filtrach `organizationId`, `from`, `to`, `hideSystem`, `search`, ale **PRZED** filtrem `category` (dzięki temu pille kategorii pokazują realne liczności do przełączania).
- `totalCount` odzwierciedla wynik **PO** filtrze `category` (do paginacji).

**Struktura `items[]`:** zawiera `correlationId`, `sourceModule: "Contracts"`, `sourceModuleLabel: "Umowy"`, `consistencyStatus`, `consistencyIssue`, `occurredAt` (ISO z offsetem PL), `actor: { displayName, isSystem }`, `subject: { id, type, number, title, isDeleted, canOpenTimeline } | null`, `action`, `actionLabel`, `summary`, `preview`, `hasDetails`, `categories[]`, `changeGroups[]`.

### 3.3. `GET /api/audit/documents/{documentId}/timeline`
- Wymaga `organizationId` (`400` przy braku lub `documentId == Guid.Empty`). Zwraca `404` jeśli dokument nie istnieje w podanej organizacji.
- Sortowanie `events`: deterministycznie **rosnąco** (`occurredAt ASC, correlationId ASC` — chronologiczna historia od utworzenia umowy do ostatniej zmiany).
- Limit bezpieczeństwa: max `1 000` zdarzeń + flaga `truncated: bool`.
- Zwraca top-level: `organizationId`, `timezone`, `generatedAt`, `consistencyStatus`, `truncated`, `categoryCounts`, `document` (z `statusCode`: `Active | Inactive | Deleted | Draft | Other`, `statusLabel`, nullable `contractorName`, `grossValue`, `grossValueFormatted`, `currency: "PLN"`, `totalOperations`, `annexCount`), `events[]` (z `indentLevel`, `isViaAnnex`, `objectType`, `objectLabel`, `objectDisplayName`, `action`, `actionLabel`, `summary`, `categories[]`, `changes[]`).

### 3.4. `GET /api/audit/export/csv`
- Te same parametry i walidacja co `/operations` + opcjonalny `documentId`.
- **Nagłówki HTTP:** `Content-Type: text/csv; charset=utf-8`, `Content-Disposition: attachment; filename="historia-zmian-rio-<orgPrefix>-<yyyyMMdd-HHmm>.csv"` (wyłącznie ASCII `[a-zA-Z0-9_-]`), `X-Content-Type-Options: nosniff`, `Cache-Control: no-store, private`, opcjonalnie `X-Export-Truncated: true`.
- **Format:** UTF-8 BOM (`\uFEFF`), separator `;`, 1 wiersz = 1 zmienione pole (kolumny: `Data i godzina (czas polski);Użytkownik;Numer umowy;Przedmiot umowy;Akcja;Opis operacji;Obiekt;Pole;Było;Po zmianie`).
- **CSV Formula Injection Guard (dla WSZYSTKICH komórek, łącznie z 3 wierszami metadanych!):** sanityzacja **przed** cytowaniem RFC 4180 — sprawdzany pierwszy znak ORAZ pierwszy znak po `TrimStart()` pod kątem `=`, `+`, `-`, `@`, `\t`, `\r`, `\n`, `|`; znaki nowej linii wewnątrz komórki zamieniane na spację; każda komórka obowiązkowo w cudzysłowie `"` z escapowaniem `"` → `""`.
- **Limity:** max 5 000 operacji / 25 000 wierszy, chunkowanie SQL `IN` (max 500 GUID-ów), `ConcurrencyLimiter` (max 3 równoległe eksporty), streaming z `CancellationToken`.

---

## 4. Wymagania WCAG 2.1 AA i `@media print` (dla Etapu 3 — Frontend React)
1. **Kontrast (WCAG 1.4.3 & 1.4.11):** teksty pomocnicze `#475569` (≥ 6.9:1, zastępuje `#64748B`), brak `opacity: 0.75` na licznikach; obramowania kontrolek min. `#94A3B8` (≥ 3:1); akcent linków/fokusu `#0284C7` / `#1A2569`.
2. **Semantyka i klawiatura:** natywna `<table>` (z `<caption class="sr-only">`, `<th scope="col">`) dla dziennika i diffa; dedykowany `<button aria-expanded aria-controls>` do rozwijania wiersza (bez zagnieżdżania `<a>` w klikalnym `<div>`); powiązane `<label>` dla inputów; `aria-pressed` na pillach; `aria-current="page"` w `<nav aria-label="Stronicowanie">`; `aria-hidden="true"` na dekoracyjnych SVG.
3. **Drawer:** `role="dialog" aria-modal="true" aria-labelledby`, `inert` na głównym widoku, focus trap, przeniesienie fokusu przy otwarciu, zamknięcie przez `Escape` + **zwrot fokusu** na przycisk/link wywołujący; widoczny `:focus-visible` (`2px solid #1A2569`, `outline-offset: 2px`).
4. **Komunikaty dynamiczne:** `aria-live="polite"` dla liczby wyników i ładowania, `role="alert"` dla błędów (z przyjaznymi komunikatami Plain Polish).
5. **Zoom 200% i `@media print`:** `min-height: 64px` + `flex-wrap: wrap` w headerze; responsywne wcięcie rozwinięcia wiersza; w `@media print` ukrywamy główny dziennik **tylko** gdy otwarty jest drawer (`body.drawer-open`), nagłówek wydruku zawiera nazwę urzędu, `break-inside: avoid` na węzłach osi czasu, `border: 1px solid currentColor` na pigułkach dla druku czarno-białego.

---

## 5. Kryteria akceptacji (Definition of Done)
Pełna macierz testów jednostkowych (`UT-01..UT-35`), testów API happy path + adversarial (`API-01..API-24`), sztywnych testów E2E Playwright (`E2E-01..E2E-08`) oraz 5 misji testów agentowych znajduje się w osobnym planie testów: `_artifacts/test-plan-comprehensive.md`.
