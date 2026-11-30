# Hermes – Review-Befunde (Zwischenspeicher)

> Arbeitsdatei für die laufende Projektanalyse. Alle Befunde werden hier gesammelt, bevor sie in die
> HTML-Auswertung übernommen werden. Die Datei wird bei jedem neuen Befund ergänzt.

| | |
|---|---|
| Stand | 2026-11-28 |
| Basis-Commit | `7f04647` (ref(architecture): enforce hexagonal boundaries …) |
| Quellen | 4 Analyse-Agenten (Domain/Application, Infra/Api/Worker, Frontend, Testabdeckung), eigene Verifikation |
| Status | Alle vier Analysen abgeschlossen · HTML-Auswertung: `docs/review-report.html` |

**Verifikationsstatus je Befund**

- `[EMP]` empirisch reproduziert (Container/DB/Build)
- `[CODE]` im Code selbst gegengeprüft
- `[AGENT]` nur Agentenbefund, noch nicht selbst gegengeprüft

**Schweregrade:** Kritisch · Hoch · Mittel · Niedrig

---

## 0. Verifikationsprotokoll

| Prüfung | Ergebnis |
|---|---|
| `dotnet ef migrations has-pending-model-changes` gegen frische MySQL 8.4 | *"Changes have been made to the model since the last migration."* → Modell und Migrationen sind auseinandergelaufen |
| `dotnet ef database update` auf leerer DB | läuft durch (`Done.`) – die Agentenaussage, `PendingModelChangesWarning` breche die Migration ab, ist damit **widerlegt** |
| Schema `notification_logs.SentAt` | `IS_NULLABLE = NO` |
| Insert eines Pending-Logs mit `SentAt = NULL` (so wie `NotificationLog.Create` ihn erzeugt) | `ERROR 1048 (23000): Column 'SentAt' cannot be null` |
| Indizes auf `notification_logs` | nur `PRIMARY`, `IX_notification_logs_dedupe_window`, `IX_notification_logs_pending_retry` – **kein** `UX_notification_logs_slot_reservation` |
| Zwei Inserts für denselben Slot (User, Kanal, `ScheduledSlotUtc`) | beide akzeptiert (`rows_for_same_slot = 2`) |
| Integrationstests (86) | alle grün – keiner führt die Slot-Reservierung gegen MySQL aus, deshalb fällt K1 nicht auf |
| Temporärer Probe-Test gegen MySQL (danach gelöscht): `GET …/newsletter-subscriptions?q=probe` | **500** – `InvalidOperationException: The LINQ expression 'k => k.Contains(__term_1)' could not be translated` → M12 bestätigt |
| Probe: `GET …/newsletter-subscriptions?category=…` | **500** – `Translation of method 'System.Linq.Enumerable.Contains' failed` → M12 bestätigt |
| Probe: `POST …/newsletter-subscriptions` mit Sonntag 02:30 | **500** – `ArgumentException: The supplied DateTime represents an invalid time` → H1 bestätigt |
| Probe: Liste direkt danach | Abo Sonntag 02:30 **ist gespeichert**, obwohl der Client 500 bekam → H1-Folgeschaden (Client-Retry erzeugt Duplikate) bestätigt |
| Docker-Stack (früherer Lauf) | Worker stürzte beim ersten Start ohne Redis ab (Exit 139) → siehe M3 |
| `dotnet list package --vulnerable` | siehe Abschnitt 9 |

---

## 1. Kritisch

### K1 – Newsletter-Versand scheitert auf MySQL: `SentAt` ist NOT NULL `[EMP]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):** Migration `20261129124014_NotificationLogSlotReservation` macht `SentAt` nullable.
> Nachweis: `NotificationLogSlotReservationIntegrationTests.TryReserveSlotAsync_Should_PersistPendingRow_When_SentAtIsNull` (MySQL, grün).

- `src/Hermes.Infrastructure/Adapters/Outbound/Persistence/Migrations/20260329152044_InitialCreate.cs:80` legt `SentAt` als `nullable: false` an; keine spätere Migration ändert das. Snapshot Zeile 104: `Property<DateTime>("SentAt")`.
- `src/Hermes.Domain/Entities/NotificationLog.cs:36` → `DateTime? SentAt`; `Create(...)` (Zeile 83–99) setzt es nicht.
- `NewsletterDigestLoggingDecorator.cs:69` erzeugt den Pending-Log und reserviert den Slot → Insert mit `SentAt = NULL` → MySQL 1048.
- **Folge:** Jeder Digest-Job schlägt bei der Reservierung fehl; auf einer echten Datenbank werden keine Newsletter verschickt. Die Unit-Tests laufen auf dem InMemory-Provider und sehen das nicht.
- **Fix:** Migration, die `SentAt` nullable macht; zusätzlich Integrationstest „Digest-Reservierung auf MySQL“.

### K2 – Unique-Index für die Slot-Reservierung fehlt in den Migrationen `[EMP]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):** Dieselbe Migration bereinigt vorhandene Duplikate (behält Sent, sonst den ältesten Eintrag;
> NULL-Schlüssel bleiben unberührt) und legt `UX_notification_logs_slot_reservation` an. Sie zieht außerdem die restliche
> Modellabweichung nach (`users.Name/Email/PasswordHash` NOT NULL). `Down()` stellt den alten Stand wieder her.
> Nachweis: `Migrations_Should_HaveNoPendingModelChanges`, `Schema_Should_ContainUniqueSlotReservationIndex` (MySQL, grün);
> `dotnet ef migrations has-pending-model-changes` → keine Änderungen; Bereinigung und Rollback manuell gegen MySQL 8.4 geprüft.

- Modell: `HermesDbContext.cs:138-141` `.IsUnique().HasDatabaseName("UX_notification_logs_slot_reservation")`.
- Keine Migration und nicht der Snapshot enthalten den Index (`HermesDbContextModelSnapshot.cs:117-121`).
- **Folge:** Keinerlei Schutz gegen Doppelversand auf DB-Ebene; die gesamte Lease-/Idempotenz-Logik basiert auf einem Index, den es nicht gibt.
- **Fix:** Neue Migration aus dem Modell generieren (vorher Duplikate bereinigen); `has-pending-model-changes` als CI-Schritt.

### K3 – Jede MySQL-Unique-Verletzung wird zu `EmailAlreadyExistsException` `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):** `MySqlDbUpdateExceptionMapper` mappt Fehler 1062 nur noch, wenn die Meldung auf
> `IX_users_Email` endet; alle anderen Unique-Verletzungen werfen den Original-`DbUpdateException` weiter, sodass
> `NotificationLogRepository.TryReserveSlotAsync` seinen AlreadySent/ActiveLease/CAS-Zweig erreicht.
> Nachweis: `TryReserveSlotAsync_Should_ReturnActiveLease_When_SlotAlreadyReservedOnMySql` (MySQL, grün);
> `Register_duplicate_email_returns_Conflict` weiterhin grün (409 bei doppelter E-Mail).

- `HermesDbContext.cs:224-235`: `if (error.Message.Contains("unique constraint")) throw new EmailAlreadyExistsException(...)`; Mapping aus `MySqlDbUpdateExceptionMapper.cs` (1062 → „A unique constraint was violated.“).
- `NotificationLogRepository.cs:101` fängt nur `DbUpdateException when IsUniqueConstraintViolation` → auf MySQL toter Code (AlreadySent/ActiveLease/CAS-Zweige).
- **Folge:** Sobald K2 behoben ist, scheitert jeder zweite Worker/Retry mit „E-Mail existiert bereits“; die API liefert 409 „Email exists“ für fachfremde Unique-Verletzungen.
- **Fix:** Nur bei Index `IX_users_Email` auf `EmailAlreadyExistsException` mappen, sonst eigene `UniqueConstraintViolationException` oder Original weiterwerfen.

### K4 – Ein verpasster Scheduler-Lauf legt ein Abo dauerhaft still `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):**
> - `GetDueNewsScheduleForSlotAsync` liefert alle Abos mit `NextDigestSlotUtc < slotEnd` (ohne Untergrenze) **samt gespeichertem Slot**; Legacy-Zeilen (JSON-Pfad) bekommen den aktuellen Slot. Port, `INewsletterScheduleService` und Repository geben dafür `(NewsId, UserId, SlotUtc)` zurück.
> - `NewsletterSchedulerService` reiht jeden Job mit dem gespeicherten Slot ein → wiederholtes Einreihen ist über die Slot-Reservierung (K2) idempotent.
> - Neue Option `Newsletter:MaxCatchUpMinutes` (Standard 60): Verspätung bis dahin wird nachgeholt, ältere Slots werden ohne Versand auf den nächsten Termin gesetzt.
> - Try/Catch pro Abo; ein Fehler stoppt die übrigen nicht. Neue Logs: Nachholen, Überspringen, Fehler pro Abo.
> - Decorator rechnet nach dem Versand ab `max(Slot-Ende, jetzt)` weiter → mehrere verpasste Termine ergeben eine Nachhol-Mail statt mehrerer.
>
> Nachweis: Unit `RunAsync_Should_EnqueueWithStoredSlot_When_SlotWasMissedWithinCatchUpWindow`, `RunAsync_Should_RescheduleWithoutEnqueue_When_SlotOlderThanCatchUpWindow`, `RunAsync_Should_ContinueWithRemainingItems_When_EnqueueFails`; MySQL `GetDueNewsScheduleForSlotAsync_returns_overdue_rows_with_their_stored_slot` (alle grün).

- `NewsletterSubscriptionRepository.cs:166-169`: Auswahl nur `NextDigestSlotUtc >= slotStart && < slotEnd`; JSON-Fallback (Zeile 186) nur für `NextDigestSlotUtc IS NULL`.
- `NewsletterSchedulerService` berechnet den Slot aus der aktuellen Uhrzeit, nicht aus der Cron-Feuerzeit. Fortgeschrieben wird `NextDigestSlotUtc` nur im `finally` des Digest-Jobs oder bei Bearbeitung.
- **Auslöser:** Worker-Deploy/Neustart, verspäteter Tick (gemeinsame Hangfire-Queue mit Digest-Jobs), Exception mitten in der Enqueue-Schleife (kein Try pro Item), Exception in `TryReserveSlotAsync` (außerhalb try/finally).
- **Folge:** `NextDigestSlotUtc` bleibt in der Vergangenheit, das Abo wird nie wieder ausgewählt, bis der Nutzer es bearbeitet.
- **Fix:** Überfällige Zeilen mitnehmen (`NextDigestSlotUtc < slotEnd`, optional mit max. Verspätung), Slot-Key = gespeicherter Slot, Try/Catch pro Item.

---

## 2. Hoch

### H1 – Zeitumstellung (Frühjahr) wirft bei jeder Terminberechnung `[EMP]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):** `NewsletterNextRunCalculator` scannt nur noch 8 Tage und gibt den ersten Tag mit Treffer zurück
> (lokale Tage bilden aufsteigende UTC-Bereiche, also ist das der früheste Termin). Lokale Zeiten in der Frühjahrs-Lücke
> werden mit dem Offset vor der Umstellung umgerechnet, also um die Lückenlänge nach vorn geschoben (02:30 → 03:30, wie `java.time`);
> mehrdeutige Herbst-Zeiten werden deterministisch als Normalzeit aufgelöst.
> Nachweis: Unit `…_ShiftForwardByGap_When_SendTimeFallsInSpringForwardGap`, `…_NotThrow_When_ScheduleHasGapTimeAndTransitionIsMonthsAway`,
> `…_ResolveToStandardTime_When_LocalTimeIsAmbiguous`, `…_WrapSevenDays_When_OnlyTodayConfiguredAndTimePassed`;
> MySQL/API `Post_news_with_send_time_in_dst_gap_returns_Created` (201, genau ein Abo) – alle grün.

- `src/Hermes.Domain/Services/NewsletterNextRunCalculator.cs:27` – Schleife über **alle** 400 Tage ohne frühen Abbruch; Zeile 38–40 `TimeZoneInfo.ConvertTimeToUtc(...Unspecified...)`.
- Europe/Berlin: Sonntag 02:00–02:59 existiert am letzten Märzsonntag nicht → `ArgumentException`. Da immer 400 Tage gescannt werden, trifft es jedes Abo mit Sonntag + 02:xx.
- **Folge:** Anlegen liefert 500, obwohl die Zeile schon gespeichert ist (Client-Retry → Duplikat); jeder Digest-Job dieses Abos scheitert im `finally`.
- `NewsletterNextRunCalculatorTests` behauptet DST-Abdeckung, testet sie aber nicht.
- **Fix:** `zone.IsInvalidTime(...)` prüfen und um die Lücke verschieben; beim ersten Treffertag abbrechen (max. 7–8 Tage nötig); Tests für beide Umstellungen.

### H2 – Geänderter Zeitplan greift nicht `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):** `NewsletterSubscription.SetSchedule` setzt `NextDigestSlotUtc` zurück, sobald sich Wochentage
> oder Zeiten tatsächlich ändern (Mengenvergleich, Reihenfolge egal); der folgende Advance rechnet vom neuen Zeitplan aus.
> Ein identischer Zeitplan (z. B. reine Filteränderung) behält den Slot. Zusätzlich setzt `Enable()` den Slot beim Reaktivieren
> eines pausierten Abos zurück, damit kein während der Pause verstrichener Termin nachgesendet wird.
> Nachweis: Unit `AssignDigestSchedule_Should_ClearNextDigestSlot_When_ScheduleChanges`, `…_KeepNextDigestSlot_When_ScheduleIsUnchanged`,
> `Enable_Should_ClearNextDigestSlot_When_SubscriptionWasDisabled`; MySQL/API `Put_news_with_changed_schedule_recomputes_next_digest_slot` – alle grün.

- `NewsletterSubscription.SetSchedule` (Entity Zeile 141–145) setzt `NextDigestSlotUtc` nicht zurück.
- `NewsletterSubscriptionRepository.cs:246-247`: `if (NextDigestSlotUtc != null && NextDigestSlotUtc > reference) return;` (gleiche Bedingung Zeile 274).
- **Folge:** Umstellung von Mo 09:00 auf Mi 18:00 → Mail geht trotzdem Mo 09:00 raus; neu hinzugefügte frühere Zeiten werden ignoriert.
- **Fix:** Bei Zeitplanänderung `NextDigestSlotUtc = null` bzw. Force-Recompute.

### H3 – Fehlgeschlagener Digest wird nie erneut gesendet `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):** Nur `Sent` ist final. Ein `Failed`-Log wird bei der nächsten Reservierung (z. B. Hangfire-Retry)
> atomar wieder auf `Pending` gesetzt, solange `RetryCount < NotificationLog.MAX_DELIVERY_ATTEMPTS` (3); danach liefert die
> Reservierung den neuen Status `RetryLimitReached`. Regel in der Domain (`CanRetryDelivery`, `ReopenForRetry`), MySQL-Pfad per
> bedingtem `ExecuteUpdate` (sicher bei zwei Workern). Der Reaper erhöht `RetryCount` jetzt auch auf MySQL, damit ein
> abgestürzter Versuch zählt (behebt nebenbei **L9**).
> Nachweis: Domain `NotificationLogTests` (3 Tests, neue Testklasse), InMemory `…_ReopenFailedLog_When_AttemptsRemain`,
> `…_ReturnRetryLimitReached_When_AttemptsExhausted`; MySQL `TryReserveSlotAsync_Should_ReopenFailedDelivery_UntilRetryLimitOnMySql` – alle grün.

- `NotificationLogRepository.cs:148` (und InMemory Zeile 87): jeder vorhandene Log, der weder Sent noch Pending ist (also auch **Failed**), ergibt `AlreadySent()`.
- Hangfire-Retry nach SMTP-/API-Fehler → „Skipping duplicate“ → Erfolg. Der Reaper (`StaleNotificationReaperService`, 5 min) macht Pending-Logs abgestürzter Worker zu Failed → endgültig verloren.
- Greift in voller Schärfe erst, wenn K2 behoben ist.
- **Fix:** Failed als wiederaufnehmbar behandeln (mit Retry-Limit/Backoff), nur Sent als final; Reaper setzt auf wiederaufnehmbaren Zustand.

### H4 – Rate-Limit per Header umgehbar, kein Fehlversuchszähler für den Code `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):**
> - Rate-Limit-Partition nur noch nach Client-IP (`X-Client-Key` entfernt).
> - `UseForwardedHeaders()` als erste Middleware; `X-Forwarded-For/-Proto` werden nur von vertrauenswürdigen Proxies übernommen (Loopback + `ForwardedHeaders:KnownProxies`/`KnownNetworks` in `appsettings.json`), `ForwardLimit = 1` → IP nicht per Header fälschbar, hinter einem Proxy zählt die echte Client-IP. Nebeneffekt: HTTPS wird hinter dem Proxy erkannt (Grundlage für **L13**/HSTS).
> - Neue Spalte `users.VerificationFailedAttempts` (Migration `20261129135537_UserVerificationAttempts`), max. **5 Versuche pro ausgestelltem Code** (`User.MAX_VERIFICATION_ATTEMPTS`). Der Versuch wird **vor** dem Vergleich atomar per bedingtem `UPDATE` verbraucht, also auch bei parallelen Anfragen nie mehr als 5. Ein neuer Code setzt den Zähler zurück.
> - **Offen:** Login-Drosselung pro Konto (nicht Teil dieser Aufgabe).
>
> Nachweis: Unit `TryRegisterVerificationAttempt_Should_RefuseAttempts_When_LimitReached`, `EnableTwoFactor_Should_ResetVerificationAttempts`, `CheckVerificationCodeAsync_Should_RejectEvenCorrectCode_When_AttemptLimitReached`, `…_ConsumeAttempt_When_CodeIsWrong`; MySQL/API `Post_verify_code_is_locked_after_max_attempts_even_for_parallel_guesses` (12 parallele Fehlversuche → Zähler genau 5, korrekter Code danach abgelehnt), `Login_Should_Return429_When_ClientRotatesXClientKeyHeader` (mit aktivem Rate-Limiting) – alle grün.

- `src/Hermes.Api/Hosting/ApiServiceCollectionExtensions.cs:242-246`: Partition `ip:{ip}|client:{X-Client-Key}` – Header frei wählbar, Frontend sendet ihn nie.
- Betroffen: `AuthLoginPolicy`, `VerifyCodePolicy`, `AuthRegisterPolicy`, `VerifyMailPolicy`.
- `UserVerificationService.cs:64-93` zählt keine Fehlversuche → 6-stelliger Code (15 min gültig) brute-forcebar.
- Kein `UseForwardedHeaders` → hinter Reverse-Proxy teilen sich alle Nutzer einen Bucket.
- **Fix:** Nur IP partitionieren (ForwardedHeaders mit bekannten Proxies), zusätzlich pro Konto drosseln, Code nach ~5 Fehlversuchen invalidieren.

### H5 – Newsletter an unbestätigte Adressen, keine Mengenbegrenzung `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):**
> - **Nur verifizierte Adressen:** Aktive Abos lassen sich nur mit verifizierter Adresse speichern, beim Anlegen wie beim Ändern (sonst 403, `type` `…/email-not-verified`). Pausierte Abos sind immer erlaubt: So kann man ein Abo vor der Verifizierung vorbereiten, und Pausieren scheitert nie. Der Scheduler lässt unverifizierte Nutzer aus (in beiden Abfragen: gespeicherter Slot und Legacy-JSON). `NewsletterDigestService` prüft direkt vor dem Versand noch einmal, und zwar vor dem News-API-Aufruf. Wer sich verifiziert, bekommt einen bis zu `MaxCatchUpMinutes` alten Termin noch nachgeliefert (K4).
> - **Limits:** max. **10 Abos pro Nutzer** inkl. pausierter (`NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER`, sonst 409, `type` `…/subscription-limit-reached`). `TrySetNewsAsync` sperrt die Nutzerzeile (`SELECT … FOR UPDATE`), zählt und speichert in einer Transaktion, das Limit hält also auch bei parallelen Anfragen. Max. **24 Sendezeiten pro Abo** (`ScheduleWindow.MAX_SEND_TIMES`, sonst 400). Sekunden werden abgeschnitten, Zeiten sind damit **eindeutig pro Minute**.
> - **M4 mitbehoben**, weil sich die Verifizierungspflicht sonst umgehen ließe (siehe M4).
> - **Frontend:** deutsche Meldungen für beide `type`-Werte (zentral in `ApiResponseReader`), keine weitere Sendezeit ab 24. Scheitert das Aktivieren in der Abo-Liste, erscheint ein Toast und die Liste bleibt sichtbar (vorher ersetzte der Fehlertext die Liste).
>
> Nachweis: MySQL/API `NewsletterAbuseProtectionIntegrationTests` (6 Tests, u. a. 30 parallele Anfragen → genau 10 Abos), `GetDueNewsScheduleForSlotAsync_excludes_users_with_unverified_email`; MailHog `Newsletter_is_not_delivered_to_unverified_address`; dazu Unit- und bUnit-Tests – alle grün. Gegenprobe: ohne Zeilensperre bzw. ohne einen der beiden Scheduler-Filter schlagen die Tests fehl. Außerdem mit echten API- und Worker-Prozessen durchgespielt.
> **Beim Deployment beachten:** Bestehende Nutzer ohne verifizierte Adresse bekommen keine Newsletter mehr, bis sie sich verifizieren.

- `IsEmailVerified` wird im Versandpfad nirgends geprüft (`NewsletterDigestService.cs:56-62`, `NewsletterSubscriptionService.SetNewsAsync`); `EmailNotVerifiedException` wird nie geworfen.
- Keine Obergrenze für `SendAtTimes` pro Abo oder Abos pro Nutzer.
- **Szenario:** Registrierung mit fremder Adresse, Abo mit vielen Sendezeiten → Mailbombing über Hermes' SMTP-Reputation; zusätzlich verbraucht ein Konto das globale NewsAPI-Tageskontingent für alle.
- **Fix:** Verifizierung für Anlegen/Aktivieren und Versand voraussetzen; Limits (z. B. 10 Abos, 24 Zeiten, eindeutig auf Minute).

### H6 – Zusätzliche Scheduler-Läufe pro Bearbeitung erzeugen Doppelversand `[EMP]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-30), zusammen mit L8, L10, L17 und L18:** Wenn ein Abo angelegt, geändert oder gelöscht wird, startet die API den Scheduler nicht mehr. Er läuft ohnehin jede Minute. Vorher lösten drei Änderungen drei zusätzliche Läufe aus, die jeweils die Abos **aller** Nutzer prüften. Scheitert Hangfire, kann deshalb auch kein Fehler mehr kommen, nachdem die Änderung schon gespeichert ist (L17). Nachweis: `Api_Should_NotStartScheduler_When_SubscriptionChanges` mit echter API, MySQL und Hangfire. Gegenprobe für L8, L10 und L18: 9 von 9 Eingriffen erkannt.
>
> Den Doppelversand hatte schon K2 behoben, siehe unten.

- `NewsletterSchedulerJobWrapper.cs:19` `TriggerJob(...)` bei jedem Create/Update/Delete zusätzlich zum Minuten-Lauf; kein `[DisableConcurrentExecution]`.
- Wegen K2 dedupliziert nichts → alle in dieser Minute fälligen Nutzer bekommen zwei Mails. Jeder Nutzer kann das auslösen.
- **Fix:** Fällige Zeilen atomar claimen und vorrücken, bevor gequeued wird; globalen Trigger bei Nutzeraktionen entfernen.

> **Bei Aufgabe 10 geprüft:** Der Doppelversand entstand durch K2 und ist seitdem behoben. Liegt derselbe Slot dreimal in der Warteschlange und laufen zwei Worker, kommt genau eine Mail an, und die News-API wird nur einmal aufgerufen. Die anderen beiden Jobs werden schon übersprungen, während der erste noch sendet (`Workers_Should_DeliverExactlyOneNewsletter_When_SameSlotIsQueuedThreeTimes`). Übrig bleiben unnötige Jobs. Der Befund ist damit nur noch **niedrig**.

### H7 – Preview-Endpoint kann das NewsAPI-Kontingent für alle aufbrauchen `[EMP]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29):**
> - **Gemeinsamer Zähler:** API und Worker zählen ihre Anfragen jetzt pro Tag (UTC) in der neuen Tabelle `news_api_usage` (neue Migration). Vorher zählte nur der Worker, und zwar in Redis. In Compose hat Redis kein benanntes Volume, deshalb gingen die Zähler nach `docker compose down` verloren.
> - **Reserve für Newsletter:** Pro Tag sind höchstens 10 Live-Suchen pro Nutzer und 30 für alle zusammen möglich, insgesamt höchstens 100 Anfragen. Auch mit mehreren Konten lässt sich die Reserve also nicht verbrauchen. Diese Werte sind einstellbar. Zusätzlich gelten 30 Suchen pro Minute und IP-Adresse.
> - **Zwischenspeicher:** Wer dieselbe Suche innerhalb von 10 Minuten wiederholt, bekommt das gespeicherte Ergebnis. Das zählt nicht und geht auch, wenn das Limit erreicht ist.
> - **Limit erreicht:** Die API antwortet mit 429 und `Retry-After` bis 0 Uhr UTC. Die Feed-Seite zeigt eine deutsche Meldung mit Wartezeit statt Beispielartikeln (M24).
> - **Deadlock vermieden:** Der erste Entwurf löschte alte Zähler in derselben Transaktion, in der gezählt wurde. Musste das `DELETE` dabei auf die erste heutige Zeile warten, behielt es deren Sperre. Zusammen mit der festen Reihenfolge der Zähler gab das Deadlocks (im InnoDB-Bericht und mit zwei Sitzungen nachgewiesen). Jetzt wird vorher in eigenen Anweisungen angelegt und gelöscht, und jedes Update sperrt nachweislich nur seine eigene Zeile.
>
> Nachweis: Vor dem Fix ging auch die 11. Suche durch. `NewsPreviewLimitIntegrationTests` (5 Tests auf MySQL, u. a. 30 parallele Suchen eines Nutzers → genau 10 erlaubt, und 5 Runden mit je 73 gleichzeitigen Anfragen von Suchen und Newslettern ohne Überschreitung und ohne Deadlock). Der Worker-E2E prüft, dass Newsletter im selben Zähler landen. Dazu neue Tests in `ArticleFetchingServiceTests` und `NewsFeedControllerTests`. Gegenprobe: 21 von 21 Eingriffen erkannt, auch der Deadlock. In Edge mit echter API geprüft (7 Prüfungen).
> Grenze: Wiederholt der News-Client eine Anfrage automatisch (z. B. nach einem 5xx), zählt das nur einmal.

- `NewsFeedController.cs:22-32` ohne `[EnableRateLimiting]`; API registriert den Client ohne Limiter und ohne Redis → Tageskontingent-Guard wirkungslos.
- Nur relevant, wenn die API einen `NewsDataIo:Key` hat (Compose setzt ihn nicht).
- **Fix:** Per-User-Limit, gemeinsamer Redis-Zähler, Preview-Cache.

### H8 – Logout meldet alle Geräte ab `[CODE]` ✅ erledigt
> ✅ **Umgesetzt (2026-11-29), zusammen mit F3 und dem Logout-Teil von L20:**
> - **Abmelden:** Der Client sendet sein Refresh-Token mit, dadurch endet nur diese Sitzung. Ohne Token sendet er nichts, weil die API sonst alle Geräte abmelden würde. Im Browser klappt das Abmelden immer, auch ohne Verbindung.
> - **Auf allen Geräten abmelden:** eigene Aktion im Profil. Schlägt sie fehl, bleibt man angemeldet und sieht eine Meldung, statt sich fälschlich überall abgemeldet zu glauben.
> - **Erneuertes Token (L20):** Wurde das Token kurz vorher erneuert (z. B. in einem zweiten Tab), antwortete die API mit 401, und das neue Token blieb gültig. Das fiel nicht auf, solange jeder Logout alle Sitzungen beendete. `TryRevokeSessionAsync` folgt jetzt der Kette bis zum neuesten Token, auch während es gerade erneuert wird. „Alle Geräte“ und der Passwortwechsel erfassen ebenfalls Tokens, die im selben Moment erneuert werden.
> - Schon ausgestellte Access-Tokens gelten bis zu ihrem Ablauf weiter (15 Minuten).
>
> Nachweis: `LogoutIntegrationTests` (6 Testfälle auf MySQL; in den Race-Fällen hält eine offene Transaktion die Erneuerung an), `AuthLogoutServiceTests` (11), `SessionsSectionTests` (2). Außerdem mit echter API in Edge durchgespielt, auch bei abgeschalteter API. Drei In-Memory-Tests für `RefreshTokenRepository` sind durch die MySQL-Tests ersetzt.

- `src/Hermes.WebFrontend.Client/Services/Auth/AuthLogoutService.cs:23` sendet `new { }` an `api/v1/auth/logout`.
- `AuthController` (lt. Agent Zeile 99–103) interpretiert fehlendes Refresh-Token als „alle Sitzungen widerrufen“.
- **Fix:** Refresh-Token beim Logout mitsenden; „Überall abmelden“ als eigene Aktion.

### H9 – Echte Schlüssel in der Git-Historie `[EMP]` (**offen:** Schlüssel austauschen)
**Bei M18 gefunden:** In alten Commits stehen echte Schlüssel für die News-API und zum Signieren der Login-Tokens (JWT). Sie wurden später entfernt, bleiben in der Historie aber lesbar. Mit dem JWT-Schlüssel kann sich jeder als beliebiger Nutzer anmelden, wo er noch verwendet wird. Die Fundstellen stehen hier absichtlich nicht. Verglichen wurden nur Hashes, kein Schlüssel wurde angezeigt oder benutzt.

- ✅ **Erledigt:** Außerhalb der Entwicklungsumgebung starten API und Worker nicht mehr mit einem veröffentlichten Signaturschlüssel (`PublishedSigningKeys`, siehe M18).
- **Offen:** Diese Schritte sind nur über die eigenen Konten und Einstellungen möglich:
  1. In den Konten der News-Anbieter neue Schlüssel erzeugen und die alten deaktivieren.
  2. Den JWT-Schlüssel überall ersetzen, wo er noch verwendet wird, auch lokal.

Die Historie umzuschreiben ersetzt das nicht, weil die Schlüssel schon kopiert worden sein können.

---

## 3. Mittel

| ID | Befund | Ort | Status |
|---|---|---|---|
| M1 | SMTP-Retry fängt `System.Net.Mail.SmtpException`, verschickt wird aber mit MailKit (`SmtpCommandException`, `SmtpProtocolException`, `SocketException`) → transiente Fehler werden kaum wiederholt | `Worker/Hosting/WorkerServiceCollectionExtensions.cs:1,66` | `[CODE]` |
| M2 | Redis-Rate-Limiter ist äußerste Strategie und lehnt ab statt zu warten → Burst > 5 Mails/s lässt Jobs scheitern, nachdem der NewsAPI-Call schon verbraucht ist; gleiches für NewsAPI-Limiter | `WorkerServiceCollectionExtensions.cs:62,74-75` | `[AGENT]` |
| M3 | Worker stürzt ab, wenn Redis beim Start nicht erreichbar ist (`ConnectionMultiplexer.Connect` ohne `abortConnect=false`); kein Restart, kein Redis-Healthcheck; RedisRateLimiter ohne Fail-Open | `WorkerServiceCollectionExtensions.cs:42` | `[EMP]` (Exit 139 im Docker-Lauf; `depends_on` inzwischen ergänzt, Ursache bleibt) |
| M4 | Alter Verifizierungscode bleibt nach E-Mail-Änderung gültig → neue, fremde Adresse kann mit Code der alten bestätigt werden. ✅ **erledigt** mit H5: `ChangePrimaryEmail` verwirft den Code. Zusätzlich gegen parallele Anfragen abgesichert: (1) Der Adresswechsel schreibt „nicht verifiziert“ und den gelöschten Code immer mit; EF ließ unveränderte Spalten bisher weg, sodass eine gleichzeitige Bestätigung die neue Adresse verifiziert hätte. (2) Die Bestätigung gilt nur, solange genau der geprüfte Code noch gespeichert ist (`TryCompleteUserEmailVerificationAsync`). (3) Der Worker speichert einen Code nur, solange der Nutzer die angeschriebene Adresse noch hat (`TrySetUserEmailVerificationChallengeAsync`, exakter Vergleich, da die Spalten-Collation „ss“ und „ß“ gleichsetzt). Nachweis: 5 MySQL-Testfälle (`Update_email_old_code_cannot_verify_new_address` u. a.). Gegenprobe: ohne (1), ohne (2) oder ohne den exakten Vergleich aus (3) schlagen die Tests fehl | `Domain/Entities/User.cs`, `UserRepository.cs`, `UserVerificationService.cs`, `VerificationDigestService.cs` | `[CODE]` ✅ |
| M5 | Leerzeichen am Anfang und Ende wurden nur beim Ändern des Passworts entfernt, nicht bei Registrierung und Login. Wer solche Passwörter nutzt, sperrte sich aus. **Beim Nachstellen zeigte sich mehr:** Wer schon ein solches Passwort hatte, konnte es nicht ändern, weil das aktuelle als falsch galt. Ein neues Passwort nur aus Leerzeichen wurde ohne Hinweis ignoriert, obwohl die API Erfolg meldete. Außerdem waren 128 Zeichen erlaubt, BCrypt wertet aber nur 72 Bytes aus. Bei längeren Passwörtern klappte die Anmeldung mit jedem beliebigen Ende. ✅ **erledigt:** Passwörter gelten überall genau so, wie sie eingegeben werden. Für neue gelten bei Registrierung und Änderung dieselben Regeln: mindestens 8 Zeichen, nicht nur Leerzeichen, höchstens 72 Bytes. Bestehende Passwörter funktionieren weiter. Auch im Frontend gibt es die Regeln nur noch einmal, und die Höchstlänge erscheint, sobald sie überschritten ist. Nachweis: `PasswordIntegrationTests` (echte API mit MySQL), `NewPasswordValidationTests`, `PasswordRuleListTests`. Gegenprobe: 22 von 22 Eingriffen erkannt | `UserAuthenticationService.cs`, `NewPasswordRules.cs`, `PasswordRules.cs` | `[EMP]` ✅ |
| M6 | Refresh-Rotation: paralleler Refresh / mehrere Tabs (Token pro Tab im Speicher) → Replay-Erkennung widerruft die ganze Familie → alle Tabs abgemeldet; Expiry wird vor Revocation geprüft → abgelaufener, widerrufener Token löst keine Familien-Revocation aus | `AuthTokenService.cs:75-101`, `Client/.../AuthTokenStore.cs:28-32` | `[AGENT]` |
| M7 | Partielle Updates: `SendOnWeekdays`/`SendAtTimes` defaulten auf `[]` → Fallback auf bestehende Werte greift nie → 400 beim reinen Pausieren; fehlende Filter werden mit `null` überschrieben → Digests stoppen still | `UpdateNewsletterSubscriptionRequestDto.cs:39,44`, `NewsletterSubscriptionHttpMapper.cs:41,51-53` | `[AGENT]` |
| M8 | Gab es nichts zu senden (keine Artikel, Abo deaktiviert), blieb der Eintrag im Versandprotokoll auf `Pending`. Der Reaper markierte ihn später fälschlich als `Failed` („Worker lease expired“). ✅ **erledigt:** Der neue Status `Skipped` ist endgültig. Ein zweiter Job für denselben Termin versucht es nicht noch einmal, und der Reaper ignoriert den Eintrag. Eine Migration ist nicht nötig, weil der Status als Text gespeichert wird. Nachweis: `NewsletterDigestNextSlotTests`, auf MySQL `SkippedSlot_Should_BeFinalOnMySql` | `NewsletterDigestLoggingDecorator.cs`, `NotificationLogRepository.cs` | `[EMP]` ✅ |
| M9 | Nach dem Versand um 09:00 wurde ein Termin um 09:01 übersprungen. **Beim Nachstellen zeigte sich mehr:** Auch jeder Termin in der laufenden Minute ging verloren, z. B. 08:45, wenn um 08:45:59 eine verspätete Mail fertig wurde. ✅ **erledigt:** Es geht mit dem nächsten Termin weiter, der noch fällig ist, auch in der laufenden Minute. Ältere werden weiterhin übersprungen, sodass mehrere verpasste Termine nur eine Nachhol-Mail ergeben (K4). Nachweis: `NewsletterDigestNextSlotTests` (8 Zeitpunkte, vorher 7 falsch) | `NewsletterDigestLoggingDecorator.cs` | `[EMP]` ✅ |
| M10 | Eine ungültige `TimeZoneId` fiel ohne Meldung auf die Zeitzone des Rechners zurück. API und Worker konnten dadurch verschiedene Zeitzonen nutzen. ✅ **erledigt:** API und Worker prüfen die Zeitzone beim Start und brechen bei unbekannten Namen ab. Standard ist `Europe/Berlin`. Die Hilfsklasse `NewsletterSchedulingProvider` ist entfernt. Nachweis: `NewsletterOptionsTests` | `NewsletterOptions.cs` | `[CODE]` ✅ |
| M11 | Lease 60 s, NewsAPI-Timeout bis 120 s + SMTP → zweiter Job übernimmt die Lease → Doppelversand. ✅ **erledigt:** Lease auf 4 min erhöht (über Sendedauer, unter 5-min-Reaper) – nötig, weil der Scheduler überfällige Slots jetzt minütlich erneut einreiht | `NewsletterDigestLoggingDecorator.cs:20` | `[CODE]` ✅ |
| M12 | Filter `?q=`/`?category=` in der Abo-Liste: `Contains`/`Any` auf JSON-Converter-Spalten war nicht übersetzbar → 500 auf MySQL; `GetNewsListAsync` hatte keine Tests. ✅ **erledigt:** Beide Filter sind Teil einer SQL-Abfrage (`FromSql`); Zählen, Sortieren und Blättern bleiben LINQ. **Suche:** `JSON_SEARCH` auf dem dekodierten, kleingeschriebenen JSON (`LOWER(CAST(… AS JSON))`). So spielt Groß-/Kleinschreibung keine Rolle, auch nicht bei Umlauten, die in der Spalte als `\u00FC` stehen. Der Suchbegriff nutzt die Collation von JSON-Text (`utf8mb4_bin`), weil andere z. B. „ẞ“ anders umwandeln. `%`, `_` und `!` sind maskiert. **Kategorie:** `JSON_CONTAINS`. Leere Altwerte lösen dank `JSON_VALID` keinen Fehler mehr aus. **Zwei MySQL-Fehler vermieden** (auf 8.0.46 und 8.4.11 reproduziert): `JSON_TABLE` in einer Unterabfrage liefert falsche Ergebnisse. `EXISTS` wird zu einem Hash-Join, der `JSON_TABLE` nur einmal statt pro Zeile auswertet. `COUNT(*) > 0` gilt als „Impossible WHERE“, sobald EF die Abfrage zum Blättern einpackt. Beides hätte den Fehler 500 nur durch eine leere Suche ersetzt. Grenze: Akzente zählen („kunst“ findet „Künstliche“ nicht). **Dabei gefunden und behoben:** `?page=2147483647` lieferte 500, weil der berechnete Offset überlief und negativ wurde. Nachweis: `NewsletterListIntegrationTests` (37 Testfälle auf MySQL 8.4; 31 der damals 35 schlugen vorher fehl); die gesamte Integrationssuite ist mit MySQL 8.4 und mit 8.0 (wie in Docker-Compose) grün; in Edge mit MySQL 8.0 geprüft. Die Abo-Endpunkte im API-README und in den Postman-Beispielen sind korrigiert | `NewsletterSubscriptionRepository.cs` | `[EMP]` ✅ |
| M13 | Der Adapter hieß `NewsDataIo`, rief aber **newsapi.org** auf. Abos nur nach Sprache erzeugten ungültige Anfragen, und `q` konnte etwa 2000 Zeichen lang werden (Limit 500). **Mit zwei echten Anfragen geprüft (29.11.2026):** `top-headlines?country=de` findet **0 Artikel**, und laut Doku ist dort nur noch `us` möglich. Suchen und Newsletter für Deutschland fanden also nichts. Ohne Filter kommt `400 parametersMissing`. Das traf jedes Abo, das nur nach Sprache filterte: Jeder Versuch schlug fehl und zählte zum Tageslimit. Außerdem wurden Wortgruppen wie „künstliche Intelligenz“ ohne Anführungszeichen gesucht. Die Live-Suche trennte sie sogar in einzelne Wörter, das gespeicherte Abo dagegen nicht (Teil von F17). Fünf Kategorien (z. B. Kriminalität) kennt NewsAPI nicht, und es wird nur das erste Land und die erste Kategorie genutzt. ✅ **erledigt:** **Umbenannt** in `NewsApi`, auch die Einstellungen. Die alten Namen (`NewsDataIo:*`, `NEWS_DATA_IO_KEY`) gelten weiter. **Passender Endpunkt:** `top-headlines` nur noch für englische Nachrichten nach Kategorie oder aus den USA, sonst `everything` mit Suchbegriff und Sprache. Bei anderen Ländern wird deren Hauptsprache genutzt, bei Deutschland also Deutsch. **Nicht unterstützt:** Fehlt ein nötiger Suchbegriff oder gibt es die Sprache oder das Land bei NewsAPI nicht, erklärt das eine deutsche Meldung, ohne eine Anfrage zu verbrauchen. Das gilt auch beim Speichern **aktiver** Abos. Pausierte lassen sich immer speichern. Ältere Abos, die NewsAPI nicht beantworten kann, überspringt der Worker mit einer Warnung im Log. **Suchbegriffe:** Live-Suche, gespeichertes Abo und Editor trennen jetzt einheitlich bei Komma und Semikolon, und Vorschau und Newsletter nutzen dieselbe Abfrage. Wortgruppen stehen in Anführungszeichen, und das Limit von 500 Zeichen gilt einschließlich kodierter Zeichen. **Mehrfachwerte:** NewsAPI nimmt nur einen Wert pro Filter, Hermes nutzt den ersten unterstützten. Das steht jetzt im API-README („Supported searches“). Nachweis: `NewsFilterIntegrationTests` (4 Tests auf MySQL, vor dem Fix alle rot), `NewsApiUrlBuilderTests` (alle Kombinationen, dazu alle Sprachen, Länder und Kategorien), `NewsArticleQueryMapperTests`. Gegenprobe für M13 und L14: 49 von 49 Eingriffen erkannt | `NewsApiUrlBuilder.cs`, `NewsArticleQueryMapper.cs`, `ArticleFetchingService.cs`, `NewsletterSubscriptionService.cs` | `[EMP]` ✅ |
| M14 | `SecureSocketOptions.Auto` → STARTTLS-Downgrade möglich, Credentials im Klartext; Disconnect-Fehler nach Send → Retry → Doppelmail | `SmtpEmailClient.cs:31-33,42-43` | `[AGENT]` |
| M15 | Abmelden-/Einstellungs-Links im Newsletter sind `#`; kein `List-Unsubscribe`-Header (DSGVO/UWG, Gmail/Yahoo-Bulk-Sender-Regeln). ✅ **erledigt:** Jeder Newsletter enthält einen signierten Link (HMAC-SHA256, `HmacUnsubscribeTokenProvider`; gilt nur für dieses Abo dieses Nutzers, läuft nicht ab) im Footer und in den Headern `List-Unsubscribe` + `List-Unsubscribe-Post` (RFC 8058). Öffnen (`GET`) zeigt nur eine Bestätigungsseite, weil Mail-Scanner Links automatisch aufrufen; erst `POST` pausiert das Abo, per Button oder One-Click, ohne Login. Seiten als reines HTML direkt aus der API (kein JavaScript, unabhängig von F6; strenge CSP mit Nonce, Token nicht im Log). Der Einstellungs-Link zeigt auf `/news-settings`. **Neue Konfiguration:** `Unsubscribe:SigningKey` (Pflicht, ≥ 32 Zeichen, in API und Worker gleich, getrennt vom JWT-Schlüssel) und `HermesSite:ApiBaseUrl` (https außer auf localhost); fehlt sie, starten die Hosts nicht. Nachweis: MailHog-End-to-End `Link_from_delivered_newsletter_unsubscribes_and_stops_further_mails`, `NewsletterUnsubscribeIntegrationTests` (12 Testfälle), `HmacUnsubscribeTokenProviderTests` (Änderung jedes einzelnen Bytes wird abgelehnt); in Edge geprüft (Tastatur, Handy, hell/dunkel). **Offen (Betrieb):** Für One-Click verlangen Mail-Anbieter eine DKIM-Signatur inkl. dieser beiden Header, die der SMTP-Dienst setzen muss | `NewsletterUnsubscribeController.cs`, `NewsletterDigestService.cs`, `SmtpEmailClient.cs` | `[CODE]` ✅ |
| M16 | Outbox-Typauflösung aus DB-Text ohne Allowlist; Scan aller Assemblies; Deserialisierung vor `IDomainEvent`-Prüfung; Umbenennung von Namespaces macht offene Outbox-Zeilen unauflösbar | `JsonDomainEventSerializer.cs:27-50` | `[CODE]` |
| M17 | Links und Bilder aus der News-API wurden nicht geprüft. Links wie `javascript:…` standen so im Live-Feed und im Newsletter, ebenso Bilder mit `data:`. ✅ **erledigt:** `NewsApiClient` lässt Artikel ohne vollständigen `http`- oder `https`-Link weg. Bilder müssen `https` nutzen, sonst erscheint der Artikel ohne Bild. Übernommen wird die Adresse mit maskierten Sonderzeichen, damit Browser und Mailprogramme sie nicht anders lesen. Das gilt für Feed und Newsletter. Nachweis: `NewsApiClientTests` mit 23 Adressen, vorher 20 falsch | `NewsApiClient.cs` | `[EMP]` ✅ |
| M18 | `.env.example` enthielt echte Passwörter und einen gültigen JWT-Schlüssel. Wer die Vorlage übernahm, nutzte öffentlich bekannte Geheimnisse. **Bei der Umsetzung kamen echte Schlüssel in der Git-Historie dazu (H9).** ✅ **erledigt:** In der Vorlage sind alle Geheimnisse leer. Compose startet nicht, wenn eins fehlt, und nennt die Variable. Außerhalb der Entwicklungsumgebung lehnen API und Worker alle im Repository veröffentlichten Signaturschlüssel ab, gespeichert sind nur deren Hashes. Die README erklärt, wie man Geheimnisse erzeugt und in bestehenden Installationen austauscht. Nachweis: `DockerComposeTests`, `PublishedSigningKeyTests` und `Worker_Should_NotStart_When_SigningKeyIsPublished` | `.env.example`, `docker-compose.yml`, `PublishedSigningKeys.cs` | `[EMP]` ✅ |
| M19 | Login per Name mehrdeutig (Name nicht eindeutig, `ai_ci`-Collation), Timing verrät existierende Konten (kein Dummy-BCrypt) | `UserRepository.cs:76-78`, `UserAuthenticationService.cs:101-102` | `[AGENT]` |
| M20 | In Docker erreichte der Browser die API nicht (entspricht F6). ✅ **erledigt mit F6** | siehe F6 | `[EMP]` ✅ |
| M21 | Domain-Events werden vor `base.SaveChangesAsync` geleert → bei fehlgeschlagenem Save gehen sie verloren; Dispatch bei offener äußerer Transaktion | `HermesDbContext.cs:204-207,279-301` | `[AGENT]` |
| M22 | Verifizierungsmails als Spam nutzbar (bei Aufgabe 7 gefunden): Jeder Adresswechsel reihte sofort eine Verifizierungsmail ein; der 60-s-Cooldown galt nur für `POST …/email-verifications`. ✅ **erledigt:** Jede Verifizierungsmail wird direkt vor dem Versand in der neuen Tabelle `verification_mails` vermerkt, in derselben Transaktion wie der Code. Das Limit gilt dadurch für **jeden** Auslöser und auch bei parallelen Jobs, und zwar **pro Nutzer und pro Adresse**: 60 s Abstand, höchstens 10 Mails in 24 h (`VerificationMailLimit`). Nur pro Nutzer hätte nicht gereicht: Konto löschen und mit derselben Adresse neu registrieren hätte das Limit zurückgesetzt. Deshalb hat die Tabelle bewusst keinen Fremdschlüssel auf `users`. Die Adresse steht darin nur als SHA-256-Hash, und ein stündlicher Job löscht Einträge, die älter als 24 h sind. Schlägt der Versand fehl, zählt die Mail nicht, sonst würde die Wartezeit den Hangfire-Retry blockieren. Bei erreichtem Limit antwortet der Endpunkt mit 429 und `Retry-After` (per CORS für den Browser lesbar), und das Frontend zeigt die Wartezeit auf Deutsch. Registrierung und Adresswechsel klappen weiterhin, nur ohne Mail. Nebeneffekt: höchstens 50 Rateversuche pro Konto und Tag (10 Codes × 5 Versuche). Nachweis: `VerificationMailLimitIntegrationTests` (8 Tests auf MySQL, teils mit echten Mails an MailHog), dazu Unit- und bUnit-Tests; Gegenprobe: 8 von 8 ausgebauten Schutzmechanismen erkannt; mit echter API und echtem Worker durchgespielt (6 Adresswechsel: keine Mail; 4× neu registriert: 1 Mail). **Beim Deployment:** Migration `20261129150724_VerificationMails` zuerst ausführen. **Nicht abgedeckt:** einzelne Mails an viele Adressen über immer neue Konten (begrenzt auf 10 Registrierungen/min pro IP); Varianten wie `name+1@…` zählen als eigene Adressen | `VerificationMailLimit.cs`, `UserRepository.cs`, `VerificationDigestService.cs` | `[CODE]` ✅ |
| M23 | Docker-Compose nutzte `mysql:8.0` (bei Aufgabe 9 gefunden). MySQL 8.0 bekommt seit April 2026 keine Updates mehr (letzte Version: 8.0.46). Außerdem liefen Tests und Betrieb auf verschiedenen Versionen. ✅ **erledigt:** Beide Compose-Dateien nutzen `mysql:8.4`. Maßgeblich ist jetzt `PinnedMysql84` im Code: Die Integrationstests leiten ihr Image davon ab, und `DockerComposeTests` schlägt fehl, wenn eine Compose-Datei abweicht. Das README beschreibt Sicherung, Umstieg und Rückweg. Nachweis: Eine Kopie der vorhandenen Entwicklungsdaten ließ sich von 8.0.46 auf 8.4.11 umstellen (etwa 6 s). Danach liefen alle 4 ausstehenden Migrationen durch, und `CHECK TABLE` meldete für alle 19 Tabellen OK. Mit der echten `docker-compose.yml` und den Befehlen aus dem README (16 Prüfungen): Alle 19 Tabellen hatten danach dieselbe Prüfsumme; Anmeldung, Suche, neue Abos und Mailversand funktionierten; aus der Sicherung lief 8.0 wieder mit den alten Daten. Der Umstieg klappte auch nach einem Absturz mitten in einem `INSERT`. Ohne Sicherung gibt es keinen Weg zurück (`Cannot downgrade from 80411 to 80046`) | `docker-compose.yml`, `docker-compose.infra.yml`, `DockerComposeTests.cs`, `MySqlTestImage.cs` | `[EMP]` ✅ |
| M24 | Die Live-Suche zeigte fest eingebaute Beispielartikel unter den Namen echter Medien (z. B. heise, Tagesschau, BBC), ohne Kennzeichnung und mit „Originalartikel lesen“ (bei H7 gefunden). Das passierte ohne `NewsDataIo:Key` (in Docker-Compose immer), bei Fehlern der News-API und wenn eine Suche nichts fand. Antwortete die News-API gar nicht, kamen die Artikel nach 30 s als erfolgreiche Antwort. Im Log stand nichts davon. ✅ **erledigt:** Die Beispielartikel sind entfernt. **Nichts gefunden:** leere Liste. **Fehler, Zeitüberschreitung oder fehlender Schlüssel:** 503 mit deutscher Meldung, der Grund steht im Log. Damit die Meldung auch bei einer News-API ankommt, die nicht antwortet, gibt die API jetzt nach 20 s auf, also vor ihrem eigenen Limit von 30 s. Sonst käme eine leere Antwort (L29). **Weder Suchbegriff noch Kategorie noch Land:** 400 mit eigener Meldung, ohne Anfrage und ohne dass es zum Limit zählt. Solche Suchen lehnt die News-API ab, auch wenn eine Sprache gewählt ist (siehe M13). Bisher haben die Beispielartikel das verdeckt, auch bei „Filter zurücksetzen“. Das startet jetzt keine Suche mehr. **Demo-Modus** (`NewsDataIo:DemoMode`, in Compose `NEWS_DEMO_MODE`, standardmäßig aus): `DemoNewsArticleProvider` erfindet Artikel passend zur Suche, ohne Quelle, Link, Bild oder Tatsachenbehauptung. Das gilt auch für Newsletter. Der Modus braucht weder Schlüssel noch Internet, und nichts zählt zum Tageslimit. Gekennzeichnet wird im Feed (Hinweis und „Demo“ an jedem Artikel) und in Mails (`[Demo]` im Betreff, „Demo“ als Kategorie). API und Worker warnen beim Start. In Mails gibt es jetzt auch keine leeren Bilder oder Links mehr, und Meldungen sind im Dark Mode gut lesbar (siehe A11Y-10). Nachweis: `NewsPreviewResultIntegrationTests` (9 Testfälle auf MySQL, vor dem Fix alle rot), ein Worker-E2E für den Demo-Newsletter ohne Schlüssel, `DemoModeTests` und `LiveFeedPageTests`. Gegenprobe: 59 von 59 Eingriffen erkannt. Mit echter API, echtem Worker, MailHog und Edge geprüft (37 Prüfungen) | `ArticleFetchingService.cs`, `DemoNewsArticleProvider.cs`, `NewsletterDigestService.cs`, `LiveFeedPage.razor`, `docker-compose.yml` | `[EMP]` ✅ |

---

## 4. Niedrig

| ID | Befund | Ort | Status |
|---|---|---|---|
| L1 | Correlation-ID vom Client ungeprüft übernommen (Länge/Inhalt), leerer Header → `""` | `CorrelationIdMiddleware.cs:21-29` | `[AGENT]` |
| L2 | Der Filter für das Hangfire-Dashboard hätte jeden angemeldeten Nutzer zum Admin gemacht. Das Dashboard war aber nirgends eingebunden. README und `dev.ps1` nannten trotzdem eine Adresse dafür, obwohl der Worker keinen Webserver hat. ✅ **erledigt:** Der ungenutzte Filter samt Tests, die Adresse und der Port sind entfernt. Falls ein Dashboard dazukommt: Es braucht eine Admin-Rolle, und die MySQL-Verbindung braucht `AllowUserVariables=True`, sonst schlagen seine Joblisten fehl | `README.md`, `dev.ps1`, `docker-compose.yml` | `[EMP]` ✅ |
| L3 | Nutzer konnten herausfinden, welche fremden E-Mail-Adressen und Abos es gibt, weil dafür 403 statt 404 kam. ✅ **erledigt:** Fremdes sieht jetzt genauso aus wie etwas, das es nicht gibt (404). Abos werden immer zusammen mit ihrem Besitzer gesucht. Die Suche ohne Besitzer (`FindNewsByIdAsync`) ist entfernt. Bei der Registrierung ist weiterhin erkennbar, ob eine Adresse schon verwendet wird (409). Das ist auf 10 Versuche pro Minute und IP-Adresse begrenzt. Nachweis: `Foreign_news_on_own_route_looks_like_missing_news` und `Get_foreign_email_looks_like_unknown_email` | `UsersController.cs`, `NewsletterSubscriptionController.cs` | `[EMP]` ✅ |
| L4 | Nutzer können beliebige Einträge in ihr eigenes Notification-Audit-Log schreiben | `NotificationLogsController.cs:41-53` | `[AGENT]` |
| L5 | Verifizierungsmail-Cooldown: statisches Dictionary wächst unbegrenzt, Race, `AddDistributedMemoryCache`, 400 statt 429. ✅ **erledigt** mit M22: Das Limit liegt in der Datenbank, Dictionary und In-Memory-Cache sind entfernt, und die API antwortet mit 429 | `UsersController.cs` | `[AGENT]` ✅ |
| L6 | Fehlerbehandlung: Der Zweig für `VerificationCodeMismatchException` war unerreichbar, weil `DomainException` schon vorher passte. ✅ **erledigt:** Die Zuordnung ist jetzt eine kurze Tabelle mit den speziellen Typen zuerst, die Antworten sind gleich geblieben. Zwei Punkte des Befunds trafen nicht zu: Vom Client abgebrochene Anfragen fängt ASP.NET Core schon vorher ab, und `DailyQuotaExceededException` tritt nur im Worker auf. Die alten Tests prüften nur den Statuscode, die neuen auch den Inhalt. Sie laufen mit der alten und der neuen Fassung durch. Gegenprobe für L29 und L6: 7 von 7 Eingriffen erkannt | `GlobalExceptionHandler.cs` | `[CODE]` ✅ |
| L7 | `Update()` auf detached Entity ohne Concurrency-Token überschreibt parallele Worker-Änderungen | `NewsletterSubscriptionRepository.cs:58` | `[AGENT]` |
| L8 | Gibt es ein Abo nicht mehr, sollte `null` zurückkommen, tatsächlich kam eine Ausnahme. Wurde ein Abo oder Konto gelöscht, während sein Versand schon eingeplant war, scheiterte der Job deshalb und wurde bis zu dreimal wiederholt. ✅ **erledigt:** Es kommt wie beschrieben `null` zurück. Der Job prüft zuerst, ob es das Abo noch gibt, und endet sonst ohne Mail und ohne Eintrag im Versandprotokoll. Nachweis: `Worker_Should_SkipNewsletter_When_SubscriptionOrUserWasDeleted` mit echtem Worker (Abo und Konto gelöscht) | `NewsletterSubscriptionRepository.cs`, `NewsletterDigestLoggingDecorator.cs` | `[EMP]` ✅ |
| L9 | Reaper erhöht `RetryCount` nur im InMemory-Pfad, nicht relational. ✅ **erledigt** mit H3 (relationaler Pfad zählt jetzt mit; kein eigener MySQL-Test) | `NotificationLogRepository.cs` | `[CODE]` ✅ |
| L10 | Der minütliche Scheduler-Job hieß `newsletter-scheduler-hourly`. Beim Umbenennen wäre der alte Job in bestehenden Datenbanken weitergelaufen. ✅ **erledigt:** Er heißt jetzt `newsletter-scheduler`, und der Worker entfernt den alten beim Start. Nachweis: `RecurringJobs_Should_DoTheirWork_When_Triggered` mit einem Job unter dem alten Namen | `RecurringJobHostExtensions.cs` | `[EMP]` ✅ |
| L11 | Datum und Begrüßung im Newsletter und das Datum im Betreff waren in UTC. Um 00:30 Uhr deutscher Zeit stand dort noch der Vortag. ✅ **erledigt:** Beides nutzt jetzt die Zeitzone der Newsletter. Nachweis: Tests um 23:30 UTC und für alle Grenzen der Begrüßung | `NewsletterDigestService.cs`, `NewsletterHtmlService.cs` | `[CODE]` ✅ |
| L12 | Die API-Beschreibung (OpenAPI) war in „Staging“ und allen anderen Umgebungen außer „Production“ immer offen. In „Production“ war sie ohne Schutz, sobald man sie ohne Schlüssel einschaltete. **Beim Nachstellen zeigte sich mehr:** Wer den Pfad änderte, schaltete auch mit Schlüssel den Schutz ab, weil er an einer zweiten Pfadangabe hing. ✅ **erledigt:** Außerhalb der Entwicklungsumgebung ist sie standardmäßig aus. Wird sie eingeschaltet, braucht sie einen Schlüssel, sonst startet die API nicht. Die Prüfung gehört jetzt fest zum Endpunkt, gilt also unter jedem Pfad, und der Vergleich dauert immer gleich lang. Die README nannte eine Swagger-Oberfläche, die es nicht gibt. Jetzt steht dort die richtige Adresse. Nachweis: `ApiDescriptionIntegrationTests` | `HermesOpenApiServiceExtensions.cs`, `HermesOpenApiOptions.cs` | `[EMP]` ✅ |
| L13 | Hinter einem Proxy, der sich um HTTPS kümmert, hielt die Website alle Anfragen für unverschlüsselt. Browser bekamen deshalb nie den Hinweis, immer HTTPS zu nutzen (HSTS). Die API wertet die Proxy-Angaben schon seit H4 aus. ✅ **erledigt:** Auch die Website nutzt jetzt die Angaben eingetragener Proxys und gibt sie an die API weiter. Allen anderen vertraut sie nicht. Nachweis: `Only_configured_proxies_are_trusted` | `ForwardedHeadersExtensions.cs` | `[EMP]` ✅ |
| L14 | Der API-Key stand in der Adresse **und** im Header, die `HttpResponseMessage` wurde nicht freigegeben, und das Tageslimit in Redis wurde nicht atomar gezählt. ✅ **erledigt:** Der Schlüssel steht nur noch im Header. Das empfiehlt auch die [NewsAPI-Doku](https://newsapi.org/docs/authentication), weil er in der Adresse in Logs landen kann. Die Antwort wird freigegeben. Gezählt wird seit H7 in MySQL. `NewsApiClientTests` läuft jetzt mit der echten Registrierung, also auch mit den automatischen Wiederholungen | `NewsApiClient.cs` | `[CODE]` ✅ |
| L15 | `RedisRateLimiter` ignoriert `permitCount`, kein `RetryAfter`, synchroner Pfad blockiert; Limiter außerhalb Retry | `RedisRateLimiter.cs:52-66`, `Infrastructure/DependencyInjection.cs:121-122` | `[AGENT]` |
| L16 | Verarbeitete Outbox-Zeilen werden nie gelöscht und enthalten E-Mail-Adressen (PII trotz „DSGVO-Löschung“); kein Row-Locking → zwei Worker können dieselbe Nachricht verarbeiten | `EfOutboxStore.cs:16-21` | `[AGENT]` |
| L17 | Scheiterte der zusätzliche Scheduler-Lauf, nachdem das Abo schon gespeichert war, antwortete die API mit 500. Ein zweiter Versuch legte das Abo doppelt an. ✅ **erledigt mit H6:** Beim Speichern eines Abos stellt die API keinen Job mehr in die Warteschlange | `NewsletterSubscriptionService.cs` | `[CODE]` ✅ |
| L18 | Meldete ein Versand einen Fehler als Ergebnis (`Result.Fail`), zeigte Hangfire den Job trotzdem als erfolgreich an, z. B. bei erreichtem Tageslimit der News-API. ✅ **erledigt:** Solche Jobs gelten als fehlgeschlagen, mit Grund, werden aber wie vorgesehen nicht wiederholt (`PermanentJobFailureException`, `ExceptOn`). Nachweis: `Worker_Should_FailJobWithoutRetry_When_DailyLimitIsReached` mit echtem Worker und `NotificationJobServiceTests` | `NotificationJobService.cs`, `WorkerServiceCollectionExtensions.cs` | `[EMP]` ✅ |
| L19 | Falscher Exception-Typ gefangen (`DomainValidationException` statt `InvalidEmailException`) | `UserAuthenticationService.cs:47,147` | `[AGENT]` |
| L20 | Initiales Refresh-Token nicht auf absolute Sitzungsdauer begrenzt (**offen**); Logout mit bereits rotiertem Token → 401, Nachfolger bleibt gültig (✅ **erledigt** mit H8) | `AuthTokenService.cs:40-46` | `[AGENT]`, Logout-Teil `[CODE]` ✅ |
| L21 | Verifizierungscode als ungesalzenes SHA-256 von 6 Ziffern (Rainbow-Table mit 10⁶ Einträgen); neuer Code auch für bereits verifizierte Nutzer; Retry invalidiert den schon verschickten Code | `VerificationDigestService.cs:50-59` | `[AGENT]` |
| L22 | Bei der Terminberechnung galten Zeiten ohne Angabe (`Unspecified`) als Ortszeit des Rechners, obwohl Werte aus der Datenbank immer UTC sind. Außerdem las der Scheduler die Uhr zweimal und konnte so zwei verschiedene Minuten sehen. ✅ **erledigt:** Solche Zeiten gelten als UTC, und die Uhr wird nur einmal gelesen. Die Scheduler-Tests nutzen jetzt eine feste Uhr, die beim zweiten Lesen eine andere Zeit liefert | `NewsletterNextRunCalculator.cs`, `NewsletterSchedulerService.cs` | `[EMP]` ✅ |
| L24 | Platzhalter in Mail-Inhalten wurden nachträglich gefüllt, weil alle nacheinander ersetzt wurden. Ein Artikel mit `{{URL}}` im Titel zeigte dort seinen Link. **Beim Nachstellen zeigte sich:** Das betraf auch die Bestätigungsmail. Mit dem Namen `{{VERIFICATION_CODE}}` stand der Code in der Anrede. ✅ **erledigt:** `HtmlTemplate` füllt alle Platzhalter in einem Durchgang, sodass eingesetzte Texte nicht noch einmal durchsucht werden. Fehlt ein Wert, gibt es einen Fehler statt einer Mail mit `{{…}}`. Gegenprobe für M17 und L24: 15 von 15 Eingriffen erkannt | `HtmlTemplate.cs` | `[EMP]` ✅ |
| L25 | Links in der Verifizierungsmail führten ins Leere (bei Aufgabe 7 gefunden): `/settings` und `/unsubscribe` gibt es im Frontend nicht. ✅ **erledigt:** Der Link führt zu `/user-settings`, und „Abmelden“ ist entfernt (bei einer Transaktionsmail gibt es nichts abzumelden). Auch richtige Links hätten zuerst nur eine leere Seite geöffnet, siehe F20 | `VerificationDigestService.cs`, `Templates/Verification.html` | `[CODE]` ✅ |
| L26 | **Neu (bei Aufgabe 9 gefunden):** Doku zu den Nutzer-Endpunkten ist veraltet, z. B. `PUT /users` statt `PUT /users/{id}`, `GET /users/by-email/{email}` statt `GET /users?email=`, das entfernte `POST /add/user` und `passwordHash` statt `password`. Die Abo-Endpunkte sind seit Aufgabe 9 korrigiert. Fix: Beispiele aus dem OpenAPI-Dokument erzeugen oder Abschnitt für Abschnitt abgleichen | `src/Hermes.Api/README.md`, `docs/api/postman-examples/` | `[CODE]` |
| L27 | Beide Compose-Dateien legten keinen Projektnamen fest, deshalb nahm Compose den Ordnernamen `docker` (bei M23 gefunden). Heißt ein anderes Projekt genauso, hält Compose dessen Container für verwaist und empfiehlt `--remove-orphans`, was sie löscht. ✅ **erledigt:** Die Projekte heißen jetzt `hermes` und `hermes-dev`. Die bisherigen Volume-Namen sind fest eingetragen (`docker_hermes_data` und `hermes_data`), damit vorhandene Daten weiter genutzt werden. Das README erklärt, wie man Container einer älteren Version entfernt. Nachweis mit Wegwerf-Stacks: Die Daten bleiben erhalten, und Compose will das Volume nicht neu anlegen. Läuft bei der Infra-Datei noch der alte Container, bricht der Start ab und lässt ihn unverändert. Ohne festen Volume-Namen startet Compose dagegen mit einem leeren Volume. `ComposeFile_Should_HaveOwnProjectName_AndKeepVolumeName` erkannte in der Gegenprobe alle 4 falschen oder fehlenden Namen | `docker-compose.yml`, `docker-compose.infra.yml`, `DockerComposeTests.cs` | `[EMP]` ✅ |
| L28 | **Neu (bei Aufgabe 10 gefunden):** Der Worker fragt nur alle 15 s nach neuen Jobs (Standardwert von `QueuePollInterval`). Bestätigungsmails kommen deshalb bis zu 15 s später. Fix: `QueuePollInterval` verkürzen, z. B. auf 2 s | `WorkerServiceCollectionExtensions.cs:85-88` | `[EMP]` |
| L29 | Überschritt eine Anfrage das Zeitlimit der API (30 s), kam ein leerer **499** statt des vorgesehenen **504** mit Beschreibung (bei M24 gefunden). `UseExceptionHandler` lag innerhalb von `UseRequestTimeouts` und behandelte die Zeitüberschreitung so, als hätte der Client die Verbindung getrennt. ✅ **erledigt:** Die Reihenfolge ist jetzt Protokollierung → Fehlerbehandlung → Zeitlimit. So kommt der 504 mit Beschreibung, und im Protokoll steht weiterhin der endgültige Status. Nachweis: `RequestTimeoutIntegrationTests` mit der echten Antwort und verkürztem Limit (vorher 499) | `ApiApplicationPipelineExtensions.cs` | `[EMP]` ✅ |
| L30 | **Bei L22 gefunden:** Am Ende der Sommerzeit gibt es die Stunde von 2 bis 3 Uhr zweimal. Der Scheduler rechnete die Uhrzeit in Ortszeit um und wieder zurück nach UTC. In der ersten der beiden Stunden lag er dadurch **60 Minuten in der Zukunft**. Newsletter gingen bis zu eine Stunde zu früh raus, und Termine mit nur einer Minute Verspätung galten als zu alt und wurden übersprungen. ✅ **erledigt:** Der Termin wird direkt in UTC bestimmt. Nachweis: `RunAsync_Should_UseCurrentSlot_When_ClocksChange` mit fünf Zeitpunkten rund um beide Zeitumstellungen. Mit der alten Rechnung schlagen zwei davon fehl. Gegenprobe für M8–M10, L11, L22 und L30: 20 von 20 Eingriffen erkannt | `NewsletterSchedulerService.cs` | `[EMP]` ✅ |
| L31 | **Bei L23 gefunden:** Docker gibt Diensten beim Stoppen nur begrenzt Zeit und bricht sie danach hart ab. Meist sind es 10 s, mit der hier installierten Version von Docker Desktop nur **1 s**. MySQL braucht rund 1,3 s und wurde deshalb bei jedem Stoppen abgebrochen (Exit-Code 137). MySQL repariert seine Daten beim nächsten Start normalerweise, darauf sollte man sich aber nicht verlassen. Beim Worker kann so auch ein Versand abbrechen. ✅ **erledigt:** MySQL bekommt jetzt 1 Minute, auch in der Entwicklungsumgebung. API und Worker bekommen 40 s, weil sie laufende Anfragen und Jobs bis zu 30 s lang beenden. Nachweis: `Services_Should_HaveEnoughTimeToStop`; im Wegwerf-Stack fuhr MySQL vorher nicht sauber herunter, jetzt schon | `docker-compose.yml`, `docker-compose.infra.yml` | `[EMP]` ✅ |
| L32 | **Bei F2 gefunden:** Newsletter und Bestätigungsmail luden die Schrift Noto Sans von Google. Je nach Mailprogramm erfuhr Google so die IP-Adresse und wann die Mail geöffnet wurde. ✅ **erledigt:** Die Mails nutzen Arial und laden nur noch die Artikelbilder. Das Aussehen ist bis auf die Schriftart gleich geblieben, verglichen mit Bildern aus Edge. Nachweis: `RenderNewsletterAsync_Should_OnlyLoadArticleImages` und die Prüfung in `VerificationHtmlServiceTests` | `Rendering/Templates/*.html` | `[EMP]` ✅ |
| L33 | **Bei F2 gefunden:** Das Datum in der Bestätigungsmail war in UTC. Kurz nach Mitternacht stand dort noch der Vortag (derselbe Fehler wie L11 beim Newsletter). ✅ **erledigt:** Das Datum nutzt jetzt die Zeitzone der Newsletter. Nachweis: `SendAsync_Should_UseLocalDate_AndNoEmptyDisplayName` (23:30 Uhr UTC, also 0:30 Uhr deutscher Zeit) | `VerificationDigestService.cs`, `VerificationHtmlService.cs` | `[EMP]` ✅ |
| L34 | **Bei L33 gefunden:** Mit den Standardwerten nutzten Mails echte, fremde Domains. Links und Support-Adresse führten zu `hermes.de`, Absender und Antwortadresse gehörten zu `test.com`. Wer sie nicht änderte, schickte Nutzer auf eine fremde Website, und Antworten gingen an Fremde. ✅ **erledigt:** Links führen standardmäßig zu `https://localhost:7016`, und alle Adressen enden auf `@example.com`. Diese Domain ist laut [RFC 2606](https://www.rfc-editor.org/rfc/rfc2606#section-3) für Beispiele reserviert. Die README beschreibt, welche Werte man für den echten Betrieb setzen muss. Nachweis: `LinksAndAddresses_Should_NotBelongToOthers_ByDefault` | `appsettings.json` (API und Worker) | `[EMP]` ✅ |
| L23 | Docker war nicht gut abgesichert. **Beim Nachstellen zeigte sich mehr:** MySQL, Redis, MailHog und Jaeger waren im ganzen Netzwerk erreichbar, im selben Netz ließen sich in MailHog also auch Bestätigungscodes mitlesen. MySQL bekam alle Geheimnisse aus der `.env`, und das Root-Passwort stand im Befehl für den Gesundheitscheck. ✅ **erledigt:** Nur API und Website sind von außen erreichbar. Redis hat im vollen Stack gar keinen offenen Port und braucht deshalb kein Passwort. Jeder Dienst bekommt nur seine eigenen Geheimnisse, der Worker also keinen JWT-Schlüssel. Alle Dienste starten nach einem Absturz neu, und die Website wartet, bis die API bereit ist. Das Migrations-Image läuft ohne Root und enthält statt SDK und Quellcode nur noch ein fertiges Programm (EF-Bundle). `Mvc.Testing` gehört nicht mehr zur API. Für die Entwicklung sind die Ports an `127.0.0.1` **und** `::1` gebunden, weil Windows bei `localhost` zuerst `::1` versucht und sonst rund 2 s wartet (gemessen). Nachweis: `DockerComposeTests` und 37 Prüfungen mit einem Wegwerf-Stack aus der echten Compose-Datei, z. B. Zugriffe über die Netzwerkadresse, Registrierung mit Mail, Neustart des Workers und Ausfall der Datenbank | `deploy/docker/*`, `Hermes.Api.csproj` | `[EMP]` ✅ |

---

## 5. Verbesserungen (keine Bugs)

- **Fehlermodell vereinheitlichen:** `Result`-Methoden werfen trotzdem Exceptions (`ScheduleWindow.EnsureForDigestScheduling`), Repositories werfen Domain-Exceptions, Job-Results werden verworfen.
- **Uhrzeit:** `TimeProvider` überall statt `DateTime.UtcNow`/`DateTimeOffset.UtcNow` (`OutboxMessageProcessor.cs`, `NotificationLog.cs`, `NotificationLogRepository.cs`; ✅ Scheduler und Newsletter erledigt) – sonst ist Lease-/Scheduler-Logik nicht mit Fake-Clock testbar.
- **Domain-Invarianten:** `SetNextDigestSlot` öffentlich; `NotificationLog` ohne Zustandsübergangs-Guards; `ScheduleWindow` als `record` mit Listen → Referenzgleichheit; `UserId`/`NewsletterId` akzeptieren ≤ 0; minimale E-Mail-Validierung; `UserRegisteredEvent` mit Id 0.
- **Options validieren:** ✅ Mindestlänge von `JwtOptions.SigningKey`; offen: `RefreshTokenDays ≤ MaxSessionDays`, `HttpResilienceOptions` und `NewsDataIoOptions` (API) werden nie validiert, `PaginationOptions` Default ≤ Max.
- **Hangfire:** Eigene Queues für Scheduler/Outbox/Reaper vs. Digests, `[DisableConcurrentExecution]` (✅ Job-ID passend benannt, L10).
- **Performance:** `ServerVersion.AutoDetect` öffnet DB-Verbindung bei Registrierung; kein `EnableRetryOnFailure`; ~6 Queries pro Abo-Update; Templates bei jedem Render neu gelesen; neue SMTP-Verbindung pro Mail; HTML-only-Mails ohne Text-Alternative.
- **Toter Code:** Dapper-Queries registriert, aber ungenutzt (Leak in `MySqlConnectionFactory` bei `OpenAsync`-Fehler); `DeduplicateNotificationLogsAsync` ungenutzt und lädt ganze Tabelle; `ExistsSentNotificationInWindowAsync` ungenutzt; ~~NewsAPI-DTO-Reste~~ (✅ mit M13 entfernt).
- **Sicherheit:** ✅ Passwörter auf 72 Bytes begrenzt (M5); offen: BCrypt Work-Factor explizit ≥ 12 setzen; Verifizierungscode per HMAC mit Server-Secret; Refresh-Tokens aufräumen; E-Mail-Unique-Index mit `ai_ci` behandelt Akzentvarianten als Duplikate.
- **Observability:** Worker ohne HttpClient-Instrumentation; `OpenTelemetry.Instrumentation.EntityFrameworkCore` ist Beta.
- **Namensstabilität persistierter Typen:** Outbox speichert AssemblyQualifiedName, Hangfire speichert `Namespace.Type, Assembly` → Namespace-Umbenennungen brechen offene Outbox-Zeilen und eingereihte Jobs. Stabile Event-Namen (`[EventName("user-registered")]`) einführen; vor Deploys Queues leeren.

---

## 6. Stärken (für die Bewertung)

- Saubere Hexagon-Schnitte, durch NetArchTest und DI-Composition-Tests abgesichert.
- Refresh-Tokens: 64 Byte CSPRNG, nur SHA-256-Hash gespeichert, Rotation per CAS in Transaktion, Replay-Erkennung mit Familien-Revocation, absolute Sitzungsdauer, Revocation bei Passwortwechsel.
- JWT-Validierung streng (HS256 gepinnt, Issuer/Audience/Lifetime, 1 min Skew, Mindestschlüssellänge).
- Verifizierungscodes via `RandomNumberGenerator`, Vergleich in konstanter Zeit.
- IDOR-Schutz per Route-User-Policy plus Controller-Checks.
- Durchgehend parametrisiertes SQL, `Uri.EscapeDataString` für externe Queries, HTML-Encoding aller Mail-Platzhalter.
- Transaktionale Outbox, W3C-Trace-Context und Correlation-ID durch Hangfire propagiert, Source-generated `LoggerMessage`.
- Generische ProblemDetails ohne Stacktraces, Logs enthalten IDs statt E-Mails/Tokens.
- Container laufen als Non-Root.
- Gute Testbasis: 635 Unit-, 86 Integrations-, 104 bUnit-Tests.

---

## 7. Korrigierte bzw. widerlegte Aussagen

| Aussage | Quelle | Korrektur |
|---|---|---|
| „`.github/workflows/ci-cd.yml` existiert nicht“ | Infra-Agent | Falsch – Datei ist vorhanden und getrackt (`git ls-files .github`). |
| „`PendingModelChangesWarning` lässt `MigrateAsync`/`database update` scheitern“ | Infra-Agent | Widerlegt – `dotnet ef database update` lief durch, Integrationstests migrieren erfolgreich. Die Abweichung selbst (`has-pending-model-changes`) ist bestätigt. |
| „README wirbt mit NewsAPI.org, Code hat nur den NewsData.io-Adapter“ | eigene Zwischenmeldung | Falsch herum – der Adapter **heißt** `NewsDataIo`, ruft aber `https://newsapi.org/v2/...` auf. NewsData.io wird gar nicht angebunden; Name und README sind irreführend. |
| „Der Service Worker cacht authentifizierte API-Antworten“ (F1) | Frontend-Agent, fälschlich als `[CODE]` bestätigt | Bei Aufgabe 8 in Edge widerlegt: Der Service Worker lief gar nicht, weil die CSP das Inline-Skript zur Registrierung blockierte. Auch von Hand registriert speicherte er nur die 7 fest eingetragenen Dateien und nie API-Antworten, denn `cache.put` aktualisierte nur vorhandene Einträge. Richtig war: Diese Dateien (samt HTML) wären nach einem Deploy zunächst veraltet gewesen. |

---

## 8. Offene Bereiche (werden ergänzt)

### 8.1 Frontend
Agent abgeschlossen. `Client/` = `src/Hermes.WebFrontend.Client/`, `Server/` = `src/Hermes.WebFrontend/`.

#### Frontend-Bugs
| ID | Schwere | Befund | Ort | Status |
|---|---|---|---|---|
| F1 | Hoch | **Service Worker** (Befund korrigiert, siehe Abschnitt 7): Er wurde nie registriert, weil die CSP das Inline-Skript blockierte. Sonst hätte er 7 statische Dateien samt HTML immer zuerst aus dem Cache geliefert, also nach einem Deploy zunächst veraltet (Cache-Name `hermes-cache-v1` änderte sich nie). API-Antworten speicherte er **nicht**. ✅ **erledigt:** Er bearbeitet nur noch Seitenaufrufe, lädt sie immer aus dem Netz und zeigt ohne Verbindung eine statische Offline-Seite. API-Aufrufe und Dateien laufen nicht über ihn; Dateien mit Hash im Namen speichert der Browser ohnehin (`immutable`). Im Cache liegt nur die öffentliche Offline-Seite, deshalb muss er beim Logout nicht geleert werden. Die App startet bewusst nicht offline, weil sie ohne API nichts anzeigen kann. `hermes-pwa.js` registriert ihn als eigene Datei, die CSP bleibt unverändert. Die Version ist der Hash der Offline-Seite: Ändert sie sich, wird der alte Cache ersetzt; auch `hermes-cache-v1` wird gelöscht. **Damit ist der Service Worker zum ersten Mal aktiv.** Nachweis: 8 JS-Tests (`node --test`, neu in der CI) und `WebHostPageTests`; 22 Prüfungen in Edge mit Release-Builds (Neuinstallation, Ausfall und Rückkehr des Servers, neue Offline-Seite, Upgrade vom alten Service Worker) | `WebFrontend/wwwroot/service-worker.js`, `hermes-pwa.js`, `offline.html` | `[EMP]` ✅ |
| F2 | Hoch (visuell) | Die Schrift Inter lud nie, weil die CSP Google Fonts blockiert. Alle sahen Arial. Der Browser verband sich durch `preconnect` trotzdem mit Google. Eingebunden waren nur 400, 600 und 700, verwendet werden aber auch 500, 800 und 900. ✅ **erledigt:** Inter 5.3.0 liegt jetzt als variable Schrift mit allen Stärken auf der eigenen Website, samt Lizenz (SIL OFL). Deutsche Texte laden 48 KB, erweiterte lateinische Zeichen kommen nur bei Bedarf dazu. Es gibt keine Anfragen an andere Websites mehr. Nachweis: `Page_loads_everything_from_the_website_itself` und in Edge geprüft, welche Schrift wirklich verwendet wird (Entwicklungsmodus und fertig veröffentlichte Version) | `swiss-tokens.css`, `App.razor`, `wwwroot/fonts/inter` | `[EMP]` ✅ |
| F3 | Hoch | Logout widerruft alle Sitzungen (= H8). ✅ **erledigt** mit H8 | `Client/Services/Auth/AuthLogoutService.cs` | `[CODE]` ✅ |
| F4 | Hoch | Zwei Tabs melden sich gegenseitig ab: `AuthTokenStore` lädt Tokens einmal (`_loaded`), kein `storage`-Listener → Tab B rotiert mit veraltetem Refresh-Token → Familien-Revocation (= M6) | `Client/Services/Auth/AuthTokenStore.cs:28-29` | `[AGENT]` |
| F5 | Hoch (Security) | Access- **und** Refresh-Token in `localStorage`, jedes XSS stiehlt langlebige Tokens. ✅ `'unsafe-eval'` ist mit F23 entfernt; `style-src 'unsafe-inline'` bleibt, weil einzelne Komponenten und die Offline-Seite Inline-Styles nutzen | `AuthTokenStore.cs:7,11-13`, `SecurityHeadersMiddleware.cs:13-14` | `[CODE]` (CSP) |
| F6 | Hoch (Deployment) | Der Browser erreichte die API nur mit einer lokalen, nicht im Repository enthaltenen Datei. **Beim Nachstellen zeigte sich, dass es schlimmer war als beschrieben:** Auf einem **frischen Klon** klappte auch lokal nicht einmal die Registrierung, weil der Browser `http://hermes-api:5165/` aufrief. Dieser Name gilt nur innerhalb von Docker, und die CSP blockierte ihn zusätzlich. ✅ **erledigt:** Die Website leitet `/api/…` selbst an die API weiter (YARP von Microsoft). Der Browser braucht deshalb nur noch die Adresse der Website. Das klappt mit einem frischen Klon, in Docker und mit einer eigenen Domain. Die API muss nicht mehr öffentlich erreichbar sein, und die CSP erlaubt nur noch Verbindungen zur Website. CORS braucht die Website nicht mehr, deshalb erlaubt die API standardmäßig keine anderen Websites. Damit die Rate-Limits weiter pro Besucher gelten, bekommt die API die Adresse des Besuchers. Werte, die er selbst mitschickt, werden ersetzt. In Docker startet die Website jetzt gleich mit (`http://localhost:7016`) und ist als einziger Dienst von außen erreichbar. Nachweis: `ApiProxyTests` mit einer echten kleinen API, dazu 38 Prüfungen mit einem frischen Klon und einem Docker-Stack, beides in Edge (z. B. Registrierung, Suche, Abmelde-Link und Rate-Limit). Gegenprobe für F6 und L13: 26 von 26 Eingriffen erkannt | `ApiProxyExtensions.cs`, `ServiceCollectionExtensions.cs`, `docker-compose.yml` | `[EMP]` ✅ |
| F7 | Mittel | Retry nach 401 bringt nichts: `EnsureSessionAsync` refresht nur bei abgelaufenem `exp` → bei serverseitig widerrufenem Token wird mit demselben Token wiederholt; danach kein Logout/Redirect, UI bleibt „eingeloggt“ mit Fehlern | `AuthMessageMiddleware.cs:28-36`, `AuthSessionService.cs:46-50` | `[AGENT]` |
| F8 | Mittel | `HermesAuthenticationStateProvider` prüft `exp` nicht → abgelaufenes Token gilt als angemeldet; Parse ohne try/catch | `HermesAuthenticationStateProvider.cs:35-63` | `[AGENT]` |
| F9 | Mittel | Event-Leak: `Model.StateChanged += …` ohne Abmeldung, ViewModel ist in WASM app-weit (scoped) → jeder Besuch hängt einen Handler an und hält tote Komponenten | `Client/Components/NewsSettingsPanel.razor:101` | `[CODE]` |
| F10 | Mittel | `/not-found` doppelt definiert (Server **und** Client). **Bei Aufgabe 8 bestätigt:** Jede unbekannte Adresse liefert 500 statt 404 (`AmbiguousMatchException` beim Re-Execute auf `/not-found`) | `Server/Components/Pages/NotFound.razor`, `Client/Pages/NotFound.razor` | `[EMP]` |
| F11 | Mittel | Feed-Suche per Enter prüft `IsLoading` nicht, keine Cancellation → überlappende Requests, ältere Antwort überschreibt neuere | `LiveFeedPage.razor:255-261` | `[AGENT]` |
| F12 | Mittel | Abo löschen ohne Bestätigung/Undo; Konto löschen nur „Ja/Nein“ ohne Passwort-Eingabe | `NewsSettingsPanel.razor:50`, `DeleteAccountModal.razor:25-34` | `[AGENT]` |
| F13 | Niedrig/Mittel | Nach Idle-Timeout/fehlgeschlagenem Refresh kein Reload → Listen des vorherigen Nutzers bleiben in app-weiten ViewModels | `AuthSessionService.cs:42,54,61` | `[AGENT]` |
| F14 | Niedrig | Jeder API-Call nimmt das Refresh-Semaphor und schreibt Aktivität per JS-Interop in localStorage → Requests serialisiert; Idle-Timeout nur clientseitig | `AuthMessageMiddleware.cs:19`, `AuthSessionService.cs:28,48` | `[AGENT]` |
| F15 | Niedrig | Doppelte Login-Guards (`GlobalAuthGuard` + `RedirectToLogin`), keine Return-URL, Login navigiert ohne `replace` | `GlobalAuthGuard.razor`, `RedirectToLogin.razor:6`, `LoginViewModel.cs:76` | `[AGENT]` |
| F16 | Niedrig | `HttpResponseMessage` nicht disposed; rohe Exception-Texte in der UI (auch Error-Boundary); drei verschiedene JSON-Optionen; `ValidationErrors` nie angezeigt; Server-Validierung englisch, UI deutsch; Haupt-`HttpClient` per Hand statt `IHttpClientFactory` | diverse Services | `[AGENT]` |
| F17 | Niedrig | Formulare: doppelter „Code erneut senden“-Pfad ohne Disable, keine clientseitigen API-Limits (`maxlength`), ~~Keyword-Split uneinheitlich~~ (✅ mit M13 vereinheitlicht), `TimeOnly.ParseExact` außerhalb try, ungespeicherte Änderungen gehen ohne Rückfrage verloren | `EmailVerificationModal.razor:49`, `NewsSubscriptionCardViewModel.cs:227,245` | `[AGENT]` |
| F18 | Niedrig | Web-Push ist keins: nur lokale `Notification`-API, nirgends aufgerufen, kein `PushManager`/VAPID/Backend → toter Code | `WebPushNotificationService.cs`, `hermes-push.js` | `[AGENT]` |
| F19 | Niedrig | Toter Code: ~~Cookie-Auth im Server~~ (✅ entfernt mit F20), Cookie-Löschen in `hermes-auth.js`, `Invalidate()` leer, `HomeViewModel.IsLoading` nie gerendert, Skeleton passt nicht zum echten Kartenlayout, ungenutzte Dark-Mode-Klassen, dekorative Glocke ohne Funktion | diverse | `[AGENT]` |
| F20 | Hoch | **Neu (bei Aufgabe 8 gefunden):** `/home`, `/feed`, `/news-settings` und `/user-settings` kamen beim direkten Öffnen und beim Neuladen (F5) **leer** an (HTTP 200, 0 Bytes), auch für angemeldete Nutzer und über die Links in den Mails. Der Server wertete `[Authorize]` aus, kennt aber keine Anmeldung (die Tokens liegen nur im Browser); `OnRedirectToLogin` machte daraus eine leere Antwort. ✅ **erledigt:** Der Server liefert die Seite jedem aus (`AllowAnonymous`). Sie enthält keine Nutzerdaten, und die Anmeldung prüfen App und API. Nachweis: `WebHostPageTests` (erste Tests für den Web-Host, finden alle Seiten automatisch), in Edge an- und abgemeldet geprüft | `WebFrontend/Program.cs` | `[EMP]` ✅ |
| F21 | Mittel | **Neu (bei Aufgabe 8 gefunden, vorher durch F20 verdeckt):** Nach dem Neuladen sprang die App für angemeldete Nutzer auf `/home`. `AuthTokenStore` galt schon als geladen, bevor die Tokens gelesen waren. Wer parallel nachfragte, sah keine Tokens und wurde auf `/login` und von dort auf `/home` umgeleitet. Außerdem konnte ein noch laufender Ladevorgang die neuen Tokens eines Logins überschreiben. ✅ **erledigt:** Parallele Aufrufer warten auf denselben Ladevorgang, und neuere Tokens bleiben erhalten. Nachweis: `AuthTokenStoreTests` (4, davon schlugen 2 vor dem Fix fehl), in Edge geprüft | `Client/Services/Auth/AuthTokenStore.cs` | `[EMP]` ✅ |
| F22 | Mittel | Ein vorübergehender Fehler beim Erneuern der Tokens meldete den Nutzer ab (bei Aufgabe 8 gefunden), nicht nur bei fehlender Verbindung: auch bei 503 während eines API-Neustarts, bei einer WLAN-Anmeldeseite (Status 200 mit HTML) und bei **429**. Das Limit gilt pro IP, deshalb konnten sich Nutzer im selben Netz gegenseitig abmelden. ✅ **erledigt:** Nur 401 beendet die Sitzung, denn nur so lehnt die API ein Refresh-Token ab. Nach allen anderen Fehlern bleiben die Tokens erhalten, und die nächste Anfrage versucht es erneut. Bricht die auslösende Anfrage ab, läuft das Erneuern trotzdem zu Ende. Sonst könnte das schon ersetzte Token wie gestohlen wirken und die Sitzung beenden. Die Startseite führt bei einem Ausfall weiter zu `/home` statt zum Login, und `GlobalAuthGuard` löscht die Tokens bei unerwarteten Fehlern nicht mehr. Nachweis: `AuthSessionServiceTests` (20, davon schlugen 10 vorher fehl; die Klasse hatte keine Tests), `SessionRedirectTests` (6) und ein Middleware-Test; in Edge mit abgeschalteter API, mit 429 und mit 401 geprüft | `AuthSessionService.cs`, `GlobalAuthGuard.razor`, `RootRedirect.razor` | `[EMP]` ✅ |
| F23 | Niedrig | Die CSP blockierte auch die Import-Map von Blazor, dadurch lud der Browser `dotnet.js` doppelt. ✅ **erledigt:** Die Import-Map hat eine Nonce, die nur für eine Antwort gilt, und `dotnet.js` lädt nur noch einmal. Das unsichere `'unsafe-eval'` ist entfernt. Seit .NET 8 reicht laut [Microsoft](https://learn.microsoft.com/en-us/aspnet/core/blazor/security/content-security-policy?view=aspnetcore-10.0) `'wasm-unsafe-eval'`, und auch Hot Reload braucht kein `eval`. Auch Fehlerseiten haben jetzt die Sicherheits-Header. Bisher fehlten sie dort, weil ASP.NET die Antwort vorher leert. Nachweis: `Content_security_policy_only_allows_own_scripts_and_the_import_map`, `Error_page_has_security_headers` und 24 Prüfungen in Edge: z. B. blockiert es `eval` und fremde Inline-Skripte, und die Seite kann die Nonce nicht auslesen. Gegenprobe für F2, F23 und L32: 14 von 14 Eingriffen erkannt | `SecurityHeadersMiddleware.cs`, `App.razor` | `[EMP]` ✅ |
| F24 | Niedrig | **Neu (bei Aufgabe 9 gefunden):** Das Web-Manifest gibt für `favicon.png` 512×512 Pixel an, die Datei hat aber nur 32×32. Edge meldet deshalb „Resource size is not correct“ und kann das Symbol nicht verwenden. Fix: echte Symbole mit 192×192 und 512×512 Pixeln ablegen; das `maskable`-Symbol als eigene Datei mit Rand | `wwwroot/manifest.json:12-14` | `[EMP]` |

#### Barrierefreiheit
| # | Problem | Ort | Status |
|---|---|---|---|
| A11Y-1 | `<html lang="en">` bei deutscher UI | `Server/Components/App.razor:3` | `[CODE]` |
| A11Y-2 | Kein einziges `<form>`/`<EditForm>` → Enter sendet Login/Registrierung/Profil nicht ab | Client gesamt | `[CODE]` (0 Treffer) |
| A11Y-3 | `/news-settings` und `/user-settings` ohne h1; Home-h1 nur bei geladenem Namen; Login/Register mit zwei h1 → `FocusOnNavigate Selector="h1"` wirkungslos | `Routes.razor:12` | `[AGENT]` |
| A11Y-4 | Feed-Modal ohne `role="dialog"`, `aria-modal`, Fokusfalle, Escape; Toggle ohne Namen. Andere Modals: kein Initialfokus, keine Fokusfalle, kein Escape | `LiveFeedPage.razor:181-232`, `EmailVerificationModal.razor:5`, `DeleteAccountModal.razor:5` | `[AGENT]` |
| A11Y-5 | Zeit-Inputs ohne Label; Multi-Select-Label nicht mit `<summary>` verknüpft; Icon-Buttons nur per `title` benannt | `TimeSlotPicker.razor:7`, `MultiSelectFilterDropdown.razor:5-7`, `NewsSettingsPanel.razor:43,49,53` | `[AGENT]` |
| A11Y-6 | Toasts: `role="alert"` in `aria-live="polite"` → doppelt/assertiv angesagt; verschwinden nach 4–5 s, nicht pausierbar | `ToastContainer.razor:5,8` | `[AGENT]` |
| A11Y-7 | Kontraste: `#ff0000` auf Weiß ≈ 4,0:1 (fällt AA für Fließtext), `#ff6b00` auf Weiß ≈ 2,9:1 (fällt auch für große Schrift), `#e03616` auf `#f2efe8` ≈ 3,9:1 | `swiss-tokens.css` | `[AGENT]` (berechnet) |
| A11Y-8 | Nur zwei explizite `:focus-visible`-Regeln; Toast-/Skeleton-Animationen ohne `prefers-reduced-motion` | Navigation, ThemeToggle | `[AGENT]` |
| A11Y-9 | Kategorie-Tags im Feed zeigen englische Enum-Namen | `LiveFeedPage.razor:146` | `[AGENT]` |
| A11Y-10 | **Neu (bei Aufgabe 9 gefunden):** Auf der News-Seite sind Texte im Dark Mode kaum lesbar (nötig sind 4,5:1): Werte der Abo-Karten 1,43:1, Seitenangabe 1,96:1, Beschriftungen 2,42:1, „Keine Einträge …“ 3,44:1. **Bei M24 behoben:** Meldungen im Stil `.user-profile-feedback`, z. B. auf der Feed-Seite (bei H7 gefunden), haben jetzt 7,46:1 statt 3,69:1. Im Light Mode liegen alle über 4,5:1. Ursache: feste Grautöne im Komponenten-CSS. Es wird zuletzt geladen und hat bei den Beschriftungen (`dt`) und beim Hinweistext dieselbe Spezifität wie die Dark-Mode-Regeln in `hermes-app-pages.css`, die dadurch nicht greifen. Für die Werte (`dd`) und die Seitenangabe fehlt eine solche Regel. Fix: Farb-Tokens (z. B. `--text-medium`) statt fester Werte | `NewsSettingsPanel.razor.css:75,190,195,284`, `hermes-app-pages.css:830-837` | `[EMP]` (in Edge gemessen) |

#### Design-Inventar (Ist-Zustand, Grundlage für Redesign)
- **Stil:** „Swiss Poster“ – fast überall `border-radius: 0`, kaum Schatten, Schwarz/Weiß + Signalrot `#ff0000` + Orange `#ff6b00`; Poster-Paletten Sonne `#f3a81e`, Stein `#e1e4d8`, Beige `#f2efe8`, Akzent `#e03616`.
- **Dark:** `#16161c` Fläche, `#f4f4f5` Text, `#ff3b30`/`#ff453a` Akzent; Token `--primary-black` wird im Dark Mode zu Weiß (Name ≠ Wert).
- **Typo:** Inter (✅ lädt jetzt, F2), Größen 72/48/32/24 und 18/16/14 px.
- **Raster:** Spacing 8/16/24/48/72/96 px, Nav-Höhe 80 px, max. 1440 px.
- **Technik:** Bootstrap 5 komplett geladen und mit eigenen Tokens vermischt; ~860 Zeilen globales CSS plus Scoped CSS; Dark-Mode-Overrides an drei Stellen dupliziert; `theme-color` `#d90429` außerhalb des Token-Systems.
- **Navigation:** Top-Nav mit Home/Feed/News/Benutzer, ein Breakpoint 768 px, kein Mobile-Menü.
- **Seiten:** `/login`, `/register` (Split mit animiertem Poster), `/home` (statischer Marketing-Text, kein Dashboard), `/feed` (Suche + 3 Multi-Selects + Kartenraster + „Als Abo speichern“-Modal), `/news-settings` (Liste mit Filter, Paging, Editor), `/user-settings` (Profil, Passwort, Verifizierung, Konto löschen).
- **Zustände:** Feed und Liste haben Skeleton/Empty/Error; Home ohne Ladezustand; beim WASM-Download leerer Bildschirm (kein Splash, kein `#blazor-error-ui`).
- **Screenshots:** 14 in `docs/assets/screenshots/`; keiner von `/feed` und keiner im Dark Mode; zwei Tippfehler im Dateinamen (`RestisterPage.png`, `UserSettingsNotVerfiedMail.png`).

#### Funktionsinventar
- **Ende-zu-Ende vorhanden:** Registrierung + Auto-Login, Login, stiller Refresh, Logout, Begrüßung, Profil/E-Mail/Passwort ändern, Verifizierungscode senden/bestätigen, auf allen Geräten abmelden (seit Aufgabe 8), Konto löschen, Abo-Liste (Paging/Suche/Filter/Sortierung), Abo anlegen/ändern/aktivieren/löschen, Live-Feed-Vorschau, Theme Hell/Dunkel/System.
- **API vorhanden, Frontend ungenutzt:** `GET users?email=`, `GET …/newsletter-subscriptions/{id}` (kein Deep-Link), `DELETE …/newsletter-subscriptions` (alle).
- **Fehlt komplett:** Passwort vergessen/zurücksetzen (weder UI noch API), Verifizierungshinweis außerhalb der Einstellungen, Versandhistorie (Daten in `notification_logs` vorhanden, aber kein GET-Endpoint), Digest-Vorschau pro Abo, nächster/letzter Versand auf der Karte, Zeitzone pro Nutzer, Sitzungs-/Geräteverwaltung, Undo, Feed-Paging/Datum/Quelle, Dashboard auf Home, Telegram-Kanal (Enum vorhanden, keine UI), echtes Web-Push, Mobile-Navigation, Lade-Splash, Datenexport (DSGVO).

### 8.2 Testlücken (Agent abgeschlossen)

#### Warum die Kernfehler unentdeckt blieben
| Bug | Grund, warum kein Test anschlägt |
|---|---|
| K1/K2/K3 Slot-Reservierung | Nur der InMemory-Emulationszweig ist getestet (`NotificationLogRepositoryIdempotencyTests.cs`). `NewsletterExecutionIntegrationTests` mockt Job-Client, Schedule-Service, Renderer und Mail-Provider und umgeht den Decorator samt Reservierung. Integrationsprojekt referenziert den Worker gar nicht. ✅ Inzwischen: MySQL-Tests, auch mit 8 gleichzeitigen Workern, und End-to-End-Tests mit dem echten Worker. |
| K4 Verpasster Slot | Integrationstests nutzen nur den Pfad `NextDigestSlotUtc IS NULL` (Kommentar in `NewsletterScheduleDueQueryIntegrationTests.cs:49`). |
| H1 Zeitumstellung | Alle 6 Tests in `NewsletterNextRunCalculatorTests.cs` nutzen gewöhnliche Tage. |
| H2 Zeitplanänderung | Kein Test ändert einen Zeitplan und prüft danach den nächsten Slot. |
| H4 Rate-Limit-Bypass | Rate-Limiting ist in den meisten Integrationstests abgeschaltet. ✅ Inzwischen testet `AuthRateLimitingIntegrationTests` es mit echter API: jede Grenze, 429 und `Retry-After`. |
| M1 SMTP-Retry | `SmtpEmailClientTests` bauen eine eigene Catch-All-Pipeline statt der echten `smtp-retry`-Pipeline. |
| M12 Listenfilter | `GetNewsListAsync` hatte keinen einzigen Test; kein Integrationstest übergab Query-Parameter. ✅ Inzwischen 37 Testfälle. |
| L9 Reaper | Nur InMemory-Pfad getestet. |
| L2 Hangfire-Dashboard-Filter | Hatte Unit-Tests, war aber nirgends eingebunden, also Tests für toten Code. ✅ Inzwischen entfernt. |

#### Ungetestete bzw. kaum getestete Klassen
- **Domain:** `NotificationLog` (keine eigene Testklasse; Zustandsübergänge nie geprüft).
- **Application:** `NotificationLogService`, `UserRegisteredEventHandler`, `UserEmailChangedEventHandler`.
- **Infrastructure:** `NewsletterSubscriptionRepository` (nur JSON-Pfad + Advance auf InMemory), MySQL-Zweig von `NotificationLogRepository`, Fehlermapping in `HermesDbContext.SaveChangesAsync`, `MySqlDbUpdateExceptionMapper`, `EfOutboxStore`/`JsonDomainEventSerializer` (nur als Kollaborateure), `BCryptPasswordHasher`, `UserExistenceValidator`, `CorrelationIdClientFilter`, `VerificationMailJobWrapper`, `NewsletterSchedulerJobWrapper`, `RedisRateLimiter` (nur 3 Integrationstests).
- **Worker:** Pipeline `smtp-retry` in `WorkerServiceCollectionExtensions` (M1). ✅ Inzwischen getestet: Hangfire-Server und alle Recurring Jobs (`WorkerEndToEndTests`).
- **Api:** `RefreshRequestValidator` (einziger Validator ohne Test), `ApiServiceCollectionExtensions` (Rate-Limit-Policies, CORS-Checks), `ApiApplicationPipelineExtensions` (Docs-Key-Gate), `HermesOpenApiServiceExtensions`, HTTP-Mapper nur indirekt, `ValidationResultExtensions`.
- **WebFrontend (Server):** kein Testprojekt; `SecurityHeadersMiddleware` (CSP) ungetestet.
- **WebFrontend.Client:** alle 7 ViewModels getestet, aber ohne eigene Tests: `UserApiClient`, `AuthApiClient`, `NewsFeedApiClient`, `NewsSubscriptionApiClient`, `HermesNewsJsonMapper`, `JwtPayloadExtensions` (✅ inzwischen getestet: `AuthSessionService`, `AuthTokenStore`, `AuthLogoutService`, `ApiResponseReader`). Ohne bUnit-Test: alle `Pages/*` außer `RootRedirect`, `Routes.razor`, beide Layouts, `NewsSubscriptionCard`, `NewsSettingsPanel`, `HermesTopNavigation`, `UserSettings/*` (Profil, Passwort, Verifizierungs-Modal, Konto-löschen-Modal), `NewsSubscriptionEditor`, `NewsFilterToolbar`, `RedirectToLogin`, `AuthSwissPoster` (✅ inzwischen getestet: `GlobalAuthGuard`, `RootRedirect`).

#### Fehlende Testfälle (Auswahl, nach Bereich)
- **Scheduling:** ✅ erledigt: Zeitumstellung (nicht vorhandene und doppelte Stunde, auch im Scheduler), genauer Vergleich mit dem letzten Termin, Sprung auf die nächste Woche, verpasste Termine, geänderter Zeitplan und unbekannte Zeitzone. Offen: `…_Should_HandleNonHourOffsets_When_ZoneIsAsiaKolkata`, `RunAsync_Should_EnqueueOnce_When_InvokedTwiceForSameMinute`, `RunAsync_Should_UseLocalWeekday_When_UtcDateDiffersFromLocalDate`.
- **Idempotenz (MySQL-Integration):** ✅ erledigt: `TryReserveSlotAsync_Should_PersistPendingRow_When_SentAtIsNull`, `…_Should_GrantExactlyOneReservation_When_TwoWorkersRaceSameSlot` (umgesetzt als `…_When_WorkersRaceSameSlot`: 8 Worker gleichzeitig, je für neue, hängende und fehlgeschlagene Sendungen), `…_Should_ReturnActiveLease_When_DuplicateInsertOnMySql`, `…_Should_AllowRetry_When_ExistingLogFailed`. Offen im Decorator: `SendAsync_Should_FinalizeLog_When_InnerReturnsOkFalse`, `…_Should_NotLeakDomainException_When_ReservationThrowsUniqueViolation`.
- **Refresh-Tokens:** `Refresh_Should_RejectLegitSuccessor_When_FamilyRevokedByReplay`, `Parallel_refresh_ten_clients_same_token_yields_exactly_one_success` (aktuell nur 2 Clients), Grenzwerte `ExpiresAt == now` / `AbsoluteExpiresAt == now` mit `FakeTimeProvider`, `AuthLogoutService_Should_SendCurrentRefreshToken_When_LoggingOut`.
- **Verifizierung:** Grenzwert `now == expiry`, führende Nullen (`000123`), `…_Should_LockOut_When_MaxFailedAttemptsReached` (Feature fehlt), Code-Wiederverwendung, `Post_verify_code_for_foreign_user_returns_Forbidden`, `Post_verify_code_rotating_X_Client_Key_still_returns_429`.
- **E-Mail-Änderung:** `ChangePrimaryEmail_Should_ClearPendingTwoFactorCode`, `Update_email_to_existing_address_returns_Conflict`, `Update_email_resets_IsEmailVerified_and_writes_outbox_message`, `Update_email_old_code_cannot_verify_new_address`, Tests für beide Event-Handler.
- **Reaper/Outbox:** Grenzwert `CreatedAt == cutoff`, `…_Should_IncrementRetryCount_OnMySql`, Race „Worker sendet nach Reap“; Outbox `RetryCount == Max-1` vs `== Max`, zwei Prozessoren parallel, Reihenfolge nach `CreatedAt`, `SaveChangesAsync_Should_RetainDomainEvents_When_SaveFails`.
- **News-Client:** ✅ erledigt: ungültiges JSON, Artikel ohne Link oder Titel, API-Key nur im Header und nicht im Log, echte Resilience-Pipeline (503→OK, Anzahl der Versuche, kein Retry bei 400/401), Timeout (M24) und Tageslimit (H7).
- **SMTP:** echte Pipeline mit `SmtpCommandException`, `SocketException`, `AuthenticationException` (kein Retry), 550; Container-Test gegen MailHog.
- **HTML/XSS:** ✅ unsichere Links und Bilder (M17), Platzhalter in Inhalten (L24) und Footer-Links; Begrüßung in Empfänger-Zeitzone.
- **Validatoren/Pagination:** `RefreshRequestValidatorTests`, Max/Max+1 für jede Grenze, undefinierter Wochentag, doppelte Zeiten; ✅ erledigt: `List_Should_ClampPageSize…`, `List_Should_FilterByCategory_OnMySql`, `List_Should_PageWithAfterIdCursor_WithoutDuplicates`.
- **IDOR:** ✅ erledigt: `EndpointSecurityIntegrationTests` liest alle Endpunkte aus der API, damit auch neue geprüft werden: öffentlich erreichbar sind nur die vorgesehenen, alle anderen liefern ohne Token 401 und bei fremdem Nutzer im Pfad 403. Dazu fremde `newsId` auf der eigenen Route (L3) und „alle Abos löschen“.
- **Fehlermapping:** ✅ erledigt: `InvalidEmailException` → 400, Zeitüberschreitung → 504 (L29), und Abbrüche durch den Client übernimmt ASP.NET Core (siehe L6). Offen: TraceId in ProblemDetails, Correlation-ID-Sanitizing.
- **Frontend:** ✅ erledigt: `AuthSessionService` (Idle-Timeout, Refresh innerhalb Skew, Refresh-Fehler, nur ein Refresh bei Parallelaufrufen). Offen: `AuthTokenStore` nach Rotation in anderem Tab, `RedirectToLogin_Should_RejectExternalReturnUrl`, `EmailVerificationModal_Should_DisableSubmit_When_CodeNotSixDigits`.

#### API-Endpunkte ohne bzw. mit lückenhafter Integrationsabdeckung
| Route | Lücke |
|---|---|
| `POST /api/v1/news/preview` | ✅ erledigt mit H7 (`NewsPreviewLimitIntegrationTests`) und M24 (`NewsPreviewResultIntegrationTests`) |
| OpenAPI-Route (Docs-Key-Gate) | **keine** |
| `GET …/newsletter-subscriptions` | ✅ erledigt mit M12 (`q`, `category`, `sort`, `page`, `pageSize`, `afterId`) |
| `DELETE …/newsletter-subscriptions` (alle) | ✅ erledigt (löscht nur eigene Abos) |
| `PUT …/newsletter-subscriptions/{id}` | ✅ erledigt (404, auch für fremde `newsId` auf der eigenen Route) |
| `DELETE …/newsletter-subscriptions/{id}` | ✅ erledigt (403, und 404 für fremde `newsId`) |
| `POST …/email-verifications/confirmations` | Code außerhalb des Bereichs. ✅ fremder Nutzer (403) und 429 erledigt |
| `POST …/email-verifications` | ✅ erledigt mit M22 (Limit, `Retry-After`, 429) |
| `PUT /api/v1/users/{id}` | E-Mail-Konflikt, Reset der Verifizierung |
| alle Auth-Endpunkte | ✅ erledigt (429 mit `Retry-After`) |

- **Worker End-to-End:** ✅ erledigt: `WorkerEndToEndTests` startet den echten Worker mit seiner `appsettings.json` und die echte API, dazu MySQL, Redis und MailHog. Nur der Netzwerkzugriff des News-Clients ist ersetzt. Die vier Tests: von der Registrierung bis zum Newsletter; zwei Worker, derselbe Slot dreimal eingereiht; Wiederholung nach einem Fehler; alle vier Recurring Jobs erledigen ihre Arbeit.
- **Migrationen:** nur implizit angewendet; kein `Migrations_Should_HaveNoPendingModelChanges`, kein `Down()`-Test, kein Schema-Test auf `UX_notification_logs_slot_reservation` – genau dieser Test hätte K1/K2 gefunden.
- **Contract-Tests:** kein OpenAPI-Snapshot (Verify o. ä.), nur handgeschriebene JSON-Form-Checks.

#### Qualitätsprobleme bestehender Tests
| Problem | Ort | Status |
|---|---|---|
| Assertion ohne Aussage: Test heißt `…_Should_ReturnZero…`, prüft aber `Assert.True(processed >= 0)` | `tests/Hermes.IntegrationTests/Outbox/OutboxIntegrationTests.cs:127-138` | `[CODE]` |
| ✅ erledigt mit M13: Timeout-Test und „Circuit-Breaker“-Test prüften nur den Mock. Ersetzt durch Tests mit der echten Registrierung. Den Timeout prüft `NewsPreviewResultIntegrationTests` | `NewsApiClientTests.cs` | `[AGENT]` |
| SMTP-Tests mit selbst gebauter Pipeline und echtem Socket-Connect auf unerreichbaren Host | `SmtpEmailClientTests.cs:82-180` | `[AGENT]` |
| Irreführender Name/Duplikat; `.GetAwaiter().GetResult()` im Event-Handler | `HermesAuthenticationStateProviderTests.cs:119-141` | `[AGENT]` |
| „Integrationstests“, die fast alles mocken | `NewsletterExecutionIntegrationTests.cs:42,95` | `[AGENT]` |
| Echte Wartezeiten (flaky): `Task.Delay(2100)`, `Task.Delay(150)`-Polling | `RedisRateLimiterIntegrationTests.cs:74`, `ReadinessProbeFailureIntegrationTests.cs:46` | `[AGENT]` |
| Echte Uhr trotz referenziertem `Microsoft.Extensions.TimeProvider.Testing` (✅ Scheduler-Tests nutzen eine feste Uhr, `NewsletterSchedulingProviderTests` ist entfallen; offen u. a. 12 Stellen in `NewsletterDigestServiceTests`, 10 in `NewsletterSubscriptionServiceTests`) | diverse | `[AGENT]` |
| Produktionscode nicht zeitsteuerbar: `NotificationLogRepository.cs:57,155`, `NewsDataIoClient.cs:63`, Client `AuthSessionService.cs:40,79`, `AuthTokenStore.cs:54` | diverse | `[AGENT]` |
| Statischer Zustand: `UsersController._lastVerificationMailByUserId`, Test weicht mit magischer `uniqueUserId = 99123` aus | `UsersController.cs:34`, `UsersControllerTests.cs:355` | `[AGENT]` |
| Eine MySQL-Instanz für alle Integrationstests, kein Reset (Respawn) → Zähl-Assertions unzuverlässig | `MySqlApiFixture.cs` | `[AGENT]` |
| Keine Test-Data-Builder (`UserBuilder`, `NewsletterSubscriptionBuilder`, …) | – | `[AGENT]` |
| Uneinheitliche Testnamen (snake_case, `Renders_…`, `X_ReturnsY_WhenZ`, `Method_Should_X_When_Y`) | – | `[AGENT]` |
| Keine übersprungenen oder auskommentierten Tests | – | positiv |

#### Tooling
- **Coverage:** CI misst Unit + Integration und bricht unter **65 % Line-Coverage total** ab (`ci-cd.yml:115-121`). Die bUnit-Tests laufen ohne Coverage (`ci-cd.yml:86-93`; im csproj steht „coverlet“ nur im Kommentar) → Blazor-Client nicht im Gate. Kein Branch-Threshold, kein Cobertura/ReportGenerator/PR-Summary, Migrationen nicht ausgeschlossen (blähen die Quote auf). `[CODE]`
- **Fehlt komplett:** Mutationstests (Stryker), E2E-Browsertests (Playwright: Login, Refresh in zwei Tabs, Abo anlegen, E-Mail bestätigen), Lasttests (k6/NBomber: parallele Refreshes, Scheduler-Minute mit N fälligen Abos, Preview gegen Kontingent), Contract-/Snapshot-Tests.
- **Architekturtests:** 17 vorhanden; fehlen: Regeln für WebFrontend/Client, Hangfire-Typen nur in Infrastructure/Worker, Repositories `internal sealed`, Verbot von `DateTime.UtcNow` (BannedApiAnalyzers).

#### Empfohlene Reihenfolge
1. ✅ MySQL-Integrationstests für Slot-Reservierung + Migrations-Snapshot-Test (K1–K3).
2. DST- und Missed-Slot-Tests (H1, H2, K4); vorher `TimeProvider` in `NotificationLogRepository`.
3. Echte `smtp-retry`-Pipeline (M1). ✅ Worker-E2E mit MailHog erledigt.
4. ✅ Rate-Limiting in eigener Factory eingeschaltet, alle Grenzen und OTP-Brute-Force (H4) getestet.
5. ✅ Listen-Query-Parameter (M12) und `/news/preview`-Integration (H7).
6. ✅ Test über alle Routen (401/403) und fremde `newsId` erledigt.
7. ✅ XSS-Tests (erlaubte Links und Bilder, Platzhalter in Inhalten) erledigt mit M17 und L24.
8. Client-Coverage ins Gate, Branch-Threshold, Stryker auf Domain/Application, OpenAPI-Snapshot.

### 8.3 Design-Ideen und Feature-Vorschläge
Folgen nach Abschluss der Frontend-Analyse.

---

## 9. Pakete und Tooling

**Verwundbare Pakete:** ✅ **erledigt**, `dotnet list package --vulnerable --include-transitive` findet nichts mehr. Die CI bricht jetzt ab, wenn es etwas findet. Vorher war der Schritt immer grün, weil der Befehl auch dann Erfolg meldet. Auch wenn die Prüfung selbst scheitert (z. B. ohne Verbindung zu nuget.org), schlägt der Schritt fehl.

| Paket | Vorher → jetzt | Schwere | Bedeutung für Hermes |
|---|---|---|---|
| `Microsoft.AspNetCore.Components.WebAssembly.Server` | 10.0.10 → 10.0.15 | High (2×) | Am wichtigsten: Wer beim Debuggen der Blazor-Oberfläche einen Ausdruck mit fremden Daten auswertete, konnte auf seinem Rechner fremden Code ausführen ([GHSA-g27p-qf6j-c96c](https://github.com/advisories/GHSA-g27p-qf6j-c96c)) |
| `System.Security.Cryptography.Pkcs` (transitiv) | 10.0.0 → 10.0.15 | High + Moderate | Betroffen ist die Prüfung von Signaturen, die Hermes nicht nutzt ([GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx)) |
| `Newtonsoft.Json` (transitiv) | 11.0.1 → 13.0.4 | High | Nur in Infrastructure noch veraltet ([GHSA-5crp-9r3c-p9vr](https://github.com/advisories/GHSA-5crp-9r3c-p9vr)) |
| `Microsoft.OpenApi` (transitiv) | 2.0.0 → 2.13.0 | High | Betrifft nur das Einlesen fremder Dokumente ([GHSA-v5pm-xwqc-g5wc](https://github.com/advisories/GHSA-v5pm-xwqc-g5wc)). Die erzeugte API-Beschreibung ist gleich geblieben |
| `SSH.NET` (transitiv, Testcontainers) | 2025.1.0 → 2026.0.0 | High (2×) | Nur in den Tests ([GHSA-q939-rpr3-3284](https://github.com/advisories/GHSA-q939-rpr3-3284)) |

**Versionen/Struktur:**
- EF Core 9.0.2 / Pomelo 9.0.0 / `HealthChecks.EntityFrameworkCore` 9.0.2 auf .NET 10; `OpenTelemetry.Instrumentation.EntityFrameworkCore` 1.14.0-beta.1.
- ✅ **erledigt:** `Directory.Packages.props` enthält die Versionen aller 58 verwendeten Pakete und legt zusätzlich `System.Security.Cryptography.Pkcs` fest, das nur andere Pakete mitbringen. Beim Umstellen blieben alle 634 aufgelösten Versionen gleich. `Directory.Build.props` enthält die Einstellungen, die vorher in allen 11 Projekten standen. Beide Dateien kopieren auch die Dockerfiles; alle vier Images sind damit gebaut.
- ✅ **erledigt:** Der Build hat 0 statt 39 Warnungen, mit SDK 11 und mit SDK 10. In der CI schlägt er bei neuen Warnungen fehl, lokal nicht. Beides ist mit einer absichtlichen Warnung geprüft.
- Offen: kein `global.json`. Lokal ist nur SDK 11.0.100 installiert, CI und Container nutzen SDK 10. Eine feste Angabe von SDK 10 würde die lokale Entwicklung blockieren, solange es dort nicht installiert ist.

---

## Änderungsprotokoll dieser Datei

| Zeitpunkt | Änderung |
|---|---|
| 2026-11-28 | Angelegt: Befunde Domain/Application- und Infra/Api/Worker-Agent, eigene Verifikation (Schema-Tests), Paketanalyse, Korrekturen |
| 2026-11-28 | M12 und H1 per temporärem Integrationstest gegen MySQL empirisch bestätigt (Test danach entfernt); Board-Meldungen des Testlücken-Agenten ergänzt |
| 2026-11-28 | Testlücken-Analyse vollständig übernommen (Abschnitt 8.2); L24 Platzhalter-Injection neu (selbst bestätigt); Outbox-Test ohne Aussage, CI-Coverage-Gate 65 % und fehlende bUnit-Coverage selbst geprüft |
| 2026-11-29 | ✅ Aufgabe 1 erledigt: K1 + K2 per Migration behoben, 3 neue MySQL-Integrationstests, Integrationssuite 89/89 grün |
| 2026-11-29 | ✅ Aufgabe 2 erledigt: K3 behoben (Mapping nur für `IX_users_Email`), 1 neuer MySQL-Integrationstest; Integration 90/90, Unit 635/635 grün |
| 2026-11-29 | ✅ Aufgabe 3 erledigt: K4 (Nachholen verpasster Slots, Try pro Abo) + M11 (Lease 4 min); 3 neue Unit-, 1 neuer MySQL-Test; Unit 638/638, Integration 91/91 grün |
| 2026-11-29 | ✅ Aufgabe 4 erledigt: H1 (DST-Lücke, Suche endet beim ersten Treffertag); 4 neue Unit-, 1 neuer API-Integrationstest; Unit 642/642, Integration 92/92 grün |
| 2026-11-29 | ✅ Aufgabe 5 erledigt: H2 (Slot-Reset bei Zeitplanänderung/Reaktivierung), H3 (Failed wiederholbar, max. 3 Versuche), L9; 8 neue Unit-, 2 neue MySQL-Tests; Unit 650/650, Integration 94/94 grün |
| 2026-11-29 | ✅ Aufgabe 6 erledigt: H4 (Rate-Limit nur nach IP + ForwardedHeaders, Code-Sperre nach 5 Versuchen, neue Migration); 4 neue Unit-, 2 neue Integrationstests; Unit 654/654, Integration 96/96 grün |
| 2026-11-29 | ✅ Aufgabe 7 erledigt: H5 (nur verifizierte Adressen, 10 Abos, 24 Zeiten), M15 (signierter Abmelde-Link + One-Click-Header), M4 (Code an die Adresse gebunden, auch bei parallelen Anfragen); neue Pflicht-Konfiguration `Unsubscribe:SigningKey`; `UserSecretsId` im API-Projekt ergänzt (die README-Befehle schlugen ohne sie fehl); neue Befunde M22 und L25 aufgenommen. Testfälle: +59 Unit, +9 bUnit, +26 Integration; Unit 713/713, bUnit 113/113, Integration 122/122 grün |
| 2026-11-29 | ✅ Reste aus Aufgabe 7 erledigt: M22 (Limit für Verifizierungsmails pro Nutzer **und** pro Adresse, neue Tabelle `verification_mails` samt Migration und Aufräum-Job), L5 (kein In-Memory-Cooldown mehr, 429 statt 400) und L25 (Links in der Verifizierungsmail) |
| 2026-11-29 | ✅ Aufgabe 8 erledigt: F1 (Service Worker nur noch für die Offline-Seite, erstmals wirklich registriert), H8/F3 (Logout nur für dieses Gerät, „Auf allen Geräten abmelden“ als eigene Aktion), Logout-Teil von L20. **F1 korrigiert** (API-Antworten wurden nie gespeichert, siehe Abschnitt 7). Neu gefunden und behoben: F20 (geschützte Seiten beim Neuladen leer) und F21 (Sprung auf `/home`). Neu und offen: F22, F23. F10 empirisch bestätigt. Gegenprobe: 8 von 8 (M22) und 19 von 19 (Aufgabe 8) ausgebauten Schutzmechanismen erkannt. Mit echter API, echtem Worker, Frontend und Edge durchgespielt (28 Prüfungen, inkl. Aufräum-Job). Fehlermeldungen im Dark Mode jetzt gut lesbar (6,5:1). Stand nach M22 und Aufgabe 8: Unit 729/729, bUnit + Web-Host 150/150, Integration 136/136, JS 8/8 grün |
| 2026-11-29 | ✅ F22 erledigt: Nur 401 meldet ab; andere Fehler beim Erneuern der Tokens (keine Verbindung, 429, 5xx, WLAN-Anmeldeseite) nicht mehr |
| 2026-11-29 | ✅ Aufgabe 9 erledigt: M12 (Suche und Kategoriefilter; zwei MySQL-Fehler mit `JSON_TABLE` vermieden) und ein Überlauf bei sehr hohen Seitenzahlen. Neue Befunde: M23 (MySQL 8.0 ohne Updates), L26 (veraltete Doku zu Nutzer-Endpunkten), F24 (falsche Größe des App-Symbols) und A11Y-10 (kaum lesbare Texte im Dark Mode). Gegenprobe: 18 von 18 Eingriffen erkannt, auch beide MySQL-Fehler. Mit echter API, Frontend, Edge und MySQL 8.0 durchgespielt (16 Prüfungen). Integrationssuite mit MySQL 8.4 und 8.0 grün. Stand: Unit 729/729, bUnit + Web-Host 177/177, Integration 173/173, JS 8/8 grün |
| 2026-11-29 | ✅ M23 erledigt: Docker-Compose nutzt MySQL 8.4; maßgeblich ist `PinnedMysql84` im Code, und `DockerComposeTests` meldet abweichende Compose-Dateien; README mit Sicherung, Umstieg und Rückweg. Mit einer Kopie der vorhandenen Daten und der echten `docker-compose.yml` getestet (16 Prüfungen). Neuer Befund: L27 (Compose-Projektname) |
| 2026-11-29 | ✅ Aufgabe 10 erledigt: `WorkerEndToEndTests` (4 Tests mit echtem Worker und echter API) und Wettlauf-Test für die Slot-Reservierung (3 Varianten mit je 8 Workern); den Migrations-Drift-Test gab es schon. Dafür registriert der Worker seine Recurring Jobs jetzt in `AddHermesRecurringJobs` statt direkt in `Program.cs` und ohne das globale `JobStorage.Current`. **H6 geprüft:** kein Doppelversand mehr, nur noch niedrig. Neuer Befund: L28 (15 s Wartezeit); L2 ergänzt (Dashboard, das es nicht gibt). Gegenprobe für M23 und Aufgabe 10: 18 von 18 Eingriffen erkannt. Stand: Unit 731/731, bUnit + Web-Host 177/177, Integration 180/180, JS 8/8 grün |
| 2026-11-29 | ✅ L27 erledigt: eigene Projektnamen für beide Compose-Dateien, Volume-Namen unverändert; mit Wegwerf-Stacks getestet, 4 von 4 Eingriffen erkannt. Stand: Unit 733/733 |
| 2026-11-29 | ✅ H7 erledigt: gemeinsamer Tageszähler von API und Worker in MySQL, Limits für Live-Suchen mit Reserve für Newsletter, Zwischenspeicher, 429 mit Wartezeit; ein Deadlock im ersten Entwurf wurde durch die MySQL-Tests gefunden und behoben. Neuer Befund: M24 (nicht gekennzeichnete Beispielartikel). Gegenprobe: 21 von 21 Eingriffen erkannt. Stand: Unit 742/742, bUnit + Web-Host 178/178, Integration 185/185, JS 8/8 grün |
| 2026-11-29 | ✅ M24 erledigt: keine Beispielartikel mehr; bei Fehlern, Zeitüberschreitung oder fehlendem Schlüssel 503 mit Meldung und Log-Eintrag; eigene Meldung, wenn Filter fehlen; „Filter zurücksetzen“ startet keine Suche mehr. Neuer Demo-Modus für Suche und Newsletter, standardmäßig aus und klar gekennzeichnet. In Docker-Compose bekommt jetzt auch die API den Schlüssel. Neuer Befund: L29 (leerer 499 statt 504); M13 ergänzt (Abos nur nach Sprache, Länderfilter). Gegenprobe: 59 von 59 Eingriffen erkannt. Stand: Unit 771/771, bUnit + Web-Host 183/183, Integration 195/195, JS 8/8 grün |
| 2026-11-29 | ✅ M13 und L14 erledigt: Adapter und Einstellungen in `NewsApi` umbenannt (alte Namen gelten weiter). Mit zwei echten Anfragen belegt, dass `country=de` nichts findet und eine Anfrage ohne Filter abgelehnt wird. Deutsche Nachrichten kommen jetzt über `everything`, und nicht unterstützte Suchen und aktive Abos bekommen eine klare Meldung. Vorschau und Newsletter nutzen dieselbe Abfrage (Teil von F17). Der API-Schlüssel steht nur noch im Header. Gegenprobe: 49 von 49 Eingriffen erkannt. Stand: Unit 797/797, bUnit + Web-Host 184/184, Integration 198/198, JS 8/8 grün |
| 2026-11-29 | ✅ L29 und L6 erledigt: Zeitüberschreitungen der API liefern wie vorgesehen 504 mit Beschreibung statt eines leeren 499, und die Fehlerbehandlung ist kürzer und vollständig getestet. Gegenprobe: 7 von 7 Eingriffen erkannt. Stand: Unit 798/798, bUnit + Web-Host 184/184, Integration 199/199, JS 8/8 grün |
| 2026-11-29 | ✅ Phase 1 der Roadmap erledigt (M8, M9, M10, L11, L22): Termine in der laufenden Minute gehen nicht mehr verloren, übersprungene Newsletter haben einen eigenen Status, unbekannte Zeitzonen verhindern den Start, und Datum und Begrüßung stimmen. **Neu gefunden und behoben: L30** (am Ende der Sommerzeit eine Stunde zu früh). Gegenprobe: 20 von 20 Eingriffen erkannt. Stand: Unit 813/813, bUnit + Web-Host 184/184, Integration 200/200, JS 8/8 grün |
| 2026-11-29 | ✅ Verwundbare Pakete aktualisiert (5 gemeldete, jetzt 0), alle Paketversionen und gemeinsamen Einstellungen zentral, 0 statt 39 Warnungen. Die CI bricht bei neuen Warnungen und bei verwundbaren Paketen ab. Geprüft mit SDK 10 und 11 und mit allen vier Docker-Images. Stand: Unit 813/813, bUnit + Web-Host 184/184, Integration 200/200, JS 8/8 grün |
| 2026-11-29 | ✅ M17 und L24 erledigt: Links und Bilder aus der News-API werden geprüft, und Platzhalter in Artikeln oder Namen bleiben normaler Text. Bei L24 war auch die Bestätigungsmail betroffen. Gegenprobe: 15 von 15 Eingriffen erkannt. Stand: Unit 840/840, bUnit + Web-Host 184/184, Integration 200/200, JS 8/8 grün |
| 2026-11-30 | ✅ M18, L23, L2 und L31 erledigt: keine nutzbaren Geheimnisse mehr im Repository, veröffentlichte Signaturschlüssel werden abgelehnt, Docker ist besser abgesichert, und das tote Hangfire-Dashboard ist entfernt. **Neu gefunden und behoben: L31** (MySQL wurde bei jedem Stoppen hart abgebrochen). **Neuer Befund: H9** (echte Schlüssel in der Git-Historie). Hermes lehnt die veröffentlichten Signaturschlüssel jetzt ab. Ausgetauscht werden müssen die Schlüssel noch. Geprüft mit einem Wegwerf-Stack (37 Prüfungen). Gegenprobe: 28 von 28 Eingriffen erkannt. Stand: Unit 858/858, bUnit + Web-Host 184/184, Integration 201/201, JS 8/8 grün |
| 2026-11-30 | ✅ M5 erledigt: Passwörter gelten überall genau so, wie sie eingegeben werden, mit denselben Regeln bei Registrierung und Änderung. Dabei gefunden: Passwörter aus Leerzeichen wurden beim Ändern ohne Hinweis ignoriert, und BCrypt wertet nur 72 Bytes aus (jetzt die Höchstlänge). Gegenprobe: 22 von 22 Eingriffen erkannt. Stand: Unit 869/869, bUnit + Web-Host 197/197, Integration 203/203, JS 8/8 grün |
| 2026-11-30 | ✅ H6, L8, L10, L17 und L18 erledigt: keine zusätzlichen Scheduler-Läufe mehr, Jobs für gelöschte Abos und Konten werden übersprungen, und endgültige Fehler sind in Hangfire sichtbar, ohne wiederholt zu werden. Gegenprobe: 9 von 9 Eingriffen erkannt. Stand: Unit 870/870, bUnit + Web-Host 197/197, Integration 207/207, JS 8/8 grün |
| 2026-11-30 | ✅ L3 und L12 erledigt, dazu Sicherheitstests für alle Endpunkte (Anmeldeschutz, fremde Nutzer, Rate-Limits). Bei L12 zusätzlich gefunden: Ein geänderter Pfad schaltete den Schutz der API-Beschreibung ab. Gegenprobe: 22 von 22 Eingriffen erkannt. Stand: Unit 869/869, bUnit + Web-Host 197/197, Integration 223/223, JS 8/8 grün |
| 2026-11-30 | ✅ F2 und F23 erledigt: Inter lädt von der eigenen Website, die Import-Map ist per Nonce erlaubt, und `'unsafe-eval'` ist entfernt. **Neu gefunden und behoben: L32** (Mails luden eine Schrift von Google). In Edge geprüft (24 Prüfungen). Gegenprobe: 14 von 14 Eingriffen erkannt. Stand: Unit 870/870, bUnit + Web-Host 200/200, Integration 223/223, JS 8/8 grün |
| 2026-11-30 | ✅ F6, M20 und L13 erledigt: Die Website leitet API-Anfragen selbst weiter. **F6 war schlimmer als beschrieben:** Auf einem frischen Klon klappte auch lokal nicht einmal die Registrierung. Mit frischem Klon und Docker-Stack in Edge geprüft (38 Prüfungen). Gegenprobe: 26 von 26 Eingriffen erkannt. Stand: Unit 871/871, bUnit + Web-Host 219/219, Integration 226/226, JS 8/8 grün |
| 2026-11-30 | ✅ **Neu gefunden und behoben: L33 und L34.** Das Datum in der Bestätigungsmail war in UTC, und mit den Standardwerten nutzten Mails fremde Domains (`hermes.de`, `test.com`). Gegenprobe: 6 von 6 Eingriffen erkannt. Stand: Unit 873/873, bUnit + Web-Host 219/219, Integration 226/226, JS 8/8 grün |
| 2026-11-28 | Frontend-Analyse übernommen (Abschnitt 8.1: F1–F19, A11Y-1–9, Design- und Funktionsinventar); F1, F2, F5 (CSP), F9, F10, A11Y-1, A11Y-2 selbst geprüft |
