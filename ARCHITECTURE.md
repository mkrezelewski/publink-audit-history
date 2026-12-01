# Architektura i modelowanie domenowe — Ewolucja za +6 miesięcy (Slajd 4)

> Wersja wizualna do prezentacji na spotkaniu (offline HTML z diagramami i symulatorem): [_artifacts/architecture-slajd4.html](./_artifacts/architecture-slajd4.html)

## 1. Kontekst (+6 miesięcy)

Za 6 miesięcy Publink rozszerza się o moduły **Podatki** i **Dotacje**, działające na **osobnych bazach SQL** (niezależne wdrożenia i schematy). Skarbnik JST podczas kontroli RIO nadal potrzebuje jednak **jednego, wspólnego dziennika zmian** dla całego urzędu — obejmującego Umowy, Podatki i Dotacje.

---

## 2. Ewolucja architektury: Dziś (MVP) → Docelowo (+6 mies.)

### Dziś (MVP — jedna baza SQL, 8 905 wpisów)
```
[Moduł Umowy] --> [sqldb-umowy (tabele domenowe + dbo.AuditLog)] --> [Publink.Audit.Api] --> [React UI]
```
- **Dlaczego to wystarczy dziś:** jedna baza SQL daje zerowy narzut utrzymaniowy i szybkie dostarczenie wartości Skarbnikowi.
- **Dlaczego nie zadziała przy 3 bazach:** nie da się wydajnie łączyć (`JOIN`), filtrować i stronicować danych w czasie rzeczywistym po trzech niezależnych bazach SQL bez spowolnienia aplikacji i ścisłego powiązania zespołów.

### Docelowo (+6 mies. — Outbox + Kolejka + Dedykowany serwis Audytu)
```
[Moduł Umowy (SQL + Outbox)]   \
[Moduł Podatki (SQL + Outbox)]  --> [Kolejka wiadomości: Service Bus / Kafka] --> [Serwis Audytu] --> [API + React UI]
[Moduł Dotacje (SQL + Outbox)] /     (osobne kanały per moduł)                     ├─ 1. Niezmienna historia zdarzeń
                                                                                   └─ 2. Widoki odczytowe pod UI
```

### 4 kluczowe zasady tego podejścia

1. **Outbox w każdej bazie domenowej (brak utraconych zdarzeń):**
   Gdy moduł zapisuje zmianę biznesową (np. aneks, decyzję podatkową, dotację), w tej samej lokalnej transakcji SQL zapisuje też zdarzenie do tabeli `Outbox`. Osobny proces wysyła je na kolejkę. Dzięki temu zmiana w bazie nigdy nie „zgubi” wpisu w audycie.
2. **Zdarzenia samowystarczalne (bez `JOIN`-ów między bazami):**
   Każdy moduł wysyła gotowy kontekst z chwili zmiany (numer dokumentu, nazwę kontrahenta, etykiety pól po polsku, wartości *Było → Po zmianie*). Serwis Audytu nie musi odpytywać baz Podatków czy Dotacji podczas wyświetlania listy, a dodatkowym zyskiem jest wierność historyczna (widzimy nazwę kontrahenta dokładnie z dnia zmiany).
3. **Rozdzielenie niezmiennej historii od widoków odczytowych:**
   - **Niezmienna historia zdarzeń (tylko dopisywanie):** raz zapisanego wpisu nikt nie nadpisuje ani nie usuwa — to gwarancja wiarygodności dla kontroli RIO.
   - **Widoki odczytowe (projekcje):** osobne tabele przygotowane pod ekran (np. lista operacji ze statusem kompletności oraz podsumowanie dokumentów). Można je aktualizować i w każdej chwili odbudować na nowo z głównej historii.
4. **Odporność na duplikaty, kolejność i skoki ruchu:**
   - Każda wiadomość ma unikalny `EventId` — przed zapisem serwis sprawdza, czy nie była już przetworzona (ochrona przed powtórzeniami z kolejki).
   - Zdarzenia z różnych modułów mogą dotrzeć w różnej kolejności, dlatego są łączone po wspólnym `CorrelationId`.
   - Osobne kanały per moduł sprawiają, że masowy wymiar podatków (dziesiątki tysięcy decyzji w styczniu) nie zablokuje wyświetlania audytu Umów w tym samym urzędzie.

### Wspólny format zdarzenia (przykład)
```json
{
  "schemaVersion": 1,
  "eventId": "0195f1b2-7a40-7b12-9a31-8b2f10a4c901",
  "correlationId": "c7a12e40-31d2-4d91-8e1a-55c12b90a112",
  "organizationId": "cc568fae-78c2-4a8b-a6c6-b491dacf3840",
  "sourceModule": "contracts",
  "rootAggregateId": "d4b732aa-1102-4a99-90c1-2231a9f0c812",
  "subject": {
    "type": "Contract",
    "number": "UM/2026/042",
    "title": "Remont drogi gminnej · Budimex S.A."
  },
  "actor": { "displayName": "a.kowalska@gmina.pl", "isSystem": false },
  "occurredAtUtc": "2026-11-18T13:22:10Z",
  "action": "Modified",
  "categories": ["financial", "annex"],
  "changes": [
    { "field": "ContractGrossValue", "fieldLabel": "Wartość brutto", "before": "120 000,00 zł", "after": "145 000,00 zł" }
  ]
}
```
*(Koperta zdarzenia z pojedynczego modułu nie zawiera globalnego statusu spójności — wylicza go dopiero widok odczytowy w Serwisie Audytu po zebraniu wszystkich kroków pod wspólnym `CorrelationId`.)*

---

## 3. Spójność bez ACID: „Aneks zapisany, harmonogram płatności nie”

### Kiedy wystarczy zwykła transakcja, a kiedy wchodzi Saga?
- **W obrębie jednej bazy SQL** (np. obecnie w `sqldb-umowy`, gdzie Umowy i Harmonogram leżą razem) nie potrzebujemy Sagi — wystarczy zwykła lokalna transakcja SQL.
- **Między osobnymi modułami/bazami** (np. aneks w module Umowy + rezerwacja środków w module Dotacje / Finanse) nie stosujemy rozproszonych transakcji blokujących obie bazy (2PC), bo obniżają dostępność i spowalniają system. Zamiast tego stosujemy **wzorzec Saga**:

1. **Krok 1 (Umowy):** zapisuje aneks w stanie roboczym (*oczekuje na potwierdzenie*) i blokuje równoległe aneksowanie tej samej umowy do czasu zakończenia operacji.
2. **Krok 2 (Finanse / Dotacje):** zapisuje nowe raty / zaangażowanie budżetowe.
3. **Co się dzieje dalej (wszystkie kroki łączy ten sam `CorrelationId`):**
   - **Sukces:** aneks zostaje potwierdzony, a widok w audycie pokazuje status **Kompletna**.
   - **Chwilowa niedostępność (retry):** system ponawia krok 2 w tle, a dziennik od razu uczciwie pokazuje status **Częściowa** (*trwa synchronizacja harmonogramu*).
   - **Trwały błąd lub przekroczony czas (timeout):** Saga uruchamia **krok wycofujący (kompensację)** — anuluje roboczy aneks w Umowach i dopisuje nowe zdarzenie ze statusem **Wycofana**.
   - **Awaria samego wycofania:** operacja trafia do kolejki błędów (DLQ) z alertem do ręcznej weryfikacji, żeby żaden aneks nie został po cichu „zawieszony”.

**Najważniejsza zasada dla audytu RIO:** po wycofaniu **nigdy nie kasujemy** pierwotnego wpisu z dziennika. Historia pokazuje pełną prawdę — że próba zmiany zaszła i została wycofana.

---

## 4. RODO a wieloletnia historia dla RIO

Po wejściu **Podatków** i **Dotacji** w zdarzeniach pojawią się dane osobowe mieszkańców (np. nazwisko, PESEL, adres). Ponieważ głównej historii audytowej nie wolno nadpisywać:
- dane niezbędne dla kontroli RIO przechowujemy na podstawie obowiązku prawnego (u.f.p.),
- nadmiarowe pola osobowe minimalizujemy już na wejściu (tak jak w MVP dla wyłączeń jawności `Disclosure`),
- wrażliwe dane podatników w historii mogą być szyfrowane osobnymi kluczami per podmiot/rok — usunięcie klucza czyni dane nieczytelnymi (realizacja RODO) bez modyfikowania i psucia samego archiwum audytowego.

---

## 5. KIEDY migrować (konkretne sygnały, nie „na zapas”)

| Moment (Trigger) | Kiedy dokładnie reagujemy | Co uruchamiamy |
|---|---|---|
| **1. Drugi moduł z własną bazą** | Start prac nad Podatkami lub Dotacjami | Wdrażamy Outbox, kolejkę i Serwis Audytu + jednorazowo migrujemy historyczne wpisy z `dbo.AuditLog` (z weryfikacją zgodności liczb przed przełączeniem odczytu). |
| **2. Obciążenie bazy operacyjnej** | Tabela `AuditLog` przekracza ~1–2 mln wierszy (lub > 200 tys. w jednym dużym urzędzie), zapytania zwalniają (`p95 > 1.5 s`) lub obciążają OLTP | Wydzielamy osobną bazę odczytową z podziałem na lata budżetowe i dedykowanymi indeksami pod wyszukiwanie. |
| **3. Wieloletnia archiwizacja** | Formalny wymóg przechowywania audytu 5–10 lat niezależnie od bazy roboczej | Przeniesienie zamkniętych lat budżetowych do osobnego, niezmiennego archiwum. |

---

## 6. Czego świadomie NIE robimy dziś

Nie stawiamy dziś kolejki (Service Bus/Kafka), Outboxa, Sagi ani osobnego mikroserwisu dla 8 905 wpisów w jednej bazie — byłoby to niepotrzebne skomplikowanie projektu na starcie.

Jednocześnie obecne MVP **ułatwia przyszłą migrację**:
- kontrakt API już dziś ukrywa techniczne szczegóły tabeli `dbo.AuditLog` i zwraca czytelny model operacji oraz pole statusu spójności (`consistencyStatus`),
- dodanie Podatków i Dotacji nie będzie wymagało przepisywania aplikacji od zera, a jedynie **przyrostowego rozszerzenia** (dodanie filtra modułu, dynamicznych kategorii per moduł, obsługi statusu *Wycofana* oraz wyświetlenia ostrzeżeń spójności w tabeli).
