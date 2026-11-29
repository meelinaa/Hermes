# 🏛️ Hermes — Master Technical Guide & Interview Preparation

> Ein umfassendes Wissenskompendium, Architektur-Nachschlagewerk und Fragenkatalog für technische Interviews (Senior .NET / Software Architect) basierend auf dem Projekt **Hermes**.

---

## Inhaltsverzeichnis

- [Teil 1: Der „Elevator Pitch“ & Systemüberblick](#teil-1-der-elevator-pitch--systemüberblick)
  - [1.1 30-Sekunden-Pitch](#11-30-sekunden-pitch)
  - [1.2 2-Minuten-Architekturüberblick](#12-2-minuten-architekturüberblick)
  - [1.3 Technologie-Stack im Überblick](#13-technologie-stack-im-überblick)
- [Teil 2: Architektur, Entwurfsmuster & C#-Praxis](#teil-2-architektur-entwurfsmuster--c-praxis)
  - [2.1 Hexagonale Architektur (Ports & Adapters)](#21-hexagonale-architektur-ports--adapters)
  - [2.2 NetArchTest: Architektur als Unit Test im CI/CD](#22-netarchtest-architektur-als-unit-test-im-cicd)
  - [2.3 CQRS-Lite: EF Core für Writes, Dapper für Reads](#23-cqrs-lite-ef-core-für-writes-dapper-für-reads)
  - [2.4 Domain-Driven Design (DDD) Tactical Patterns](#24-domain-driven-design-ddd-tactical-patterns)
  - [2.5 Transactional Outbox Pattern](#25-transactional-outbox-pattern)
  - [2.6 Verteilte Nebenläufigkeit: Two-Phase Slot Reservation & Leases (ADR-002)](#26-verteilte-nebenläufigkeit-two-phase-slot-reservation--leases-adr-002)
  - [2.7 Functional Result Pattern vs. RFC 7807 Exceptions (ADR-003)](#27-functional-result-pattern-vs-rfc-7807-exceptions-adr-003)
  - [2.8 Sicherheitsarchitektur & Identity](#28-sicherheitsarchitektur--identity)
  - [2.9 Moderne C# 13/14 & .NET 10 Features im Projekt](#29-moderne-c-1314--net-10-features-im-projekt)
  - [2.10 Blazor WebAssembly & Frontend MVVM](#210-blazor-webassembly--frontend-mvvm)
  - [2.11 Testing-Strategie (810 Tests, Testcontainers & bUnit)](#211-testing-strategie-810-tests-testcontainers--bunit)
- [Teil 3: Der Senior-Interview Frage- & Antwortkatalog](#teil-3-der-senior-interview-frage---antwortkatalog)
  - [Kategorie A: Architektur & System Design](#kategorie-a-architektur--system-design)
  - [Kategorie B: Concurrency, Verteilte Systeme & Idempotenz](#kategorie-b-concurrency-verteilte-systeme--idempotenz)
  - [Kategorie C: C# & .NET 10 Deep Dive](#kategorie-c-c--net-10-deep-dive)
  - [Kategorie D: Datenbanken, EF Core & Dapper](#kategorie-d-datenbanken-ef-core--dapper)
  - [Kategorie E: Security, Authentifizierung & API Protection](#kategorie-e-security-authentifizierung--api-protection)
  - [Kategorie F: Blazor WASM & Frontend-Architektur](#kategorie-f-blazor-wasm--frontend-architektur)
  - [Kategorie G: Testing & Qualitätssicherung](#kategorie-g-testing--qualitätssicherung)

---

# Teil 1: Der „Elevator Pitch“ & Systemüberblick

### 1.1 30-Sekunden-Pitch
> „**Hermes** ist eine hochgradig entkoppelte, ausfallsichere Notification- und News-Digest-Plattform auf Basis von **.NET 10** und **Blazor WebAssembly**. Das System löst das Problem des Information Overload, indem Benutzer hochspezifische Filter für globale Nachrichtenquellen definieren können. Ein autonomer Hintergrund-Worker holt diese Daten über externe APIs ab, rendert responsive HTML-Mails und versendet sie über SMTP. Das System setzt auf **Hexagonale Architektur**, **CQRS-Lite**, das **Transactional Outbox Pattern** sowie ein **optimistisches Leasing-Protokoll** mit MySQL-Constraints für strikte Idempotenz und Exactly-Once-Delivery im Multi-Instanz-Betrieb.“

### 1.2 2-Minuten-Architekturüberblick
Wenn der Interviewer nach Details fragt:
1. **Der Kern (Domain & Application)**: 
   - Das Projekt verzichtet auf klassische N-Tier-Monolithen mit durchsickenden EF-Core-Abhängigkeiten. 
   - `Hermes.Domain` ist vollkommen rein (Zero Dependencies).
   - In `Hermes.Application` liegen die Use Cases und die Ports (Inbound für Controller/Worker, Outbound für Repositories/Externe APIs).
2. **Die Infrastruktur (Adapters)**:
   - **Writes**: Entity Framework Core (MySQL via Pomelo) steuert Aggregatzustände, Invarianten und das Transactional Outbox Pattern.
   - **Reads**: Dapper mit rohen, parametrisierten SQL-Queries für maximale Lese-Performance ohne Change-Tracking-Overhead (CQRS-Lite).
   - **Background Processing**: Hangfire mit persistentem MySQL-Storage und autonomem Reaper-Worker für ausfallsichere Lease-Erneuerung.
   - **Caching & Rate Limiting**: Redis zur Überwachung von täglichen API-Quotas externer News-Dienste und für verteiltes Rate Limiting.
3. **Frontend**:
   - Client-side Blazor WebAssembly (.NET 10) nach dem MVVM-Pattern (Model-View-ViewModel) getrennt von der UI.
   - Eigenständiges **Swiss Poster Design System** mit Light/Dark-Mode, Token-basierter CSS-Architektur und Barrierefreiheit.
4. **Qualitätssicherung**:
   - Über 810 automatisierte Tests.
   - **NetArchTest** zur statischen Validierung der Layer-Grenzen in CI/CD.
   - **Testcontainers** mit echtem MySQL 8.4 und Redis für realitätsnahe Integrationstests.
   - **bUnit** für Komponenten- und Layout-Tests im Frontend.

### 1.3 Technologie-Stack im Überblick

| Bereich | Technologie / Bibliothek | Begründung / Einsatzzweck |
|---|---|---|
| **Runtime & SDK** | .NET 10 (C# 13/14) | Neueste Performance-Optimierungen, Primary Constructors, Collection Expressions |
| **Architekturstil** | Hexagonal (Ports & Adapters) | Maximale Testbarkeit, Austauschbarkeit von Infrastruktur, Schutz des Domain-Kerns |
| **ORM / Writes** | EF Core (Pomelo MySQL) | Aggregat-Konsistenz, Change Tracking, Value Converters, Outbox Transaction |
| **Queries / Reads** | Dapper | Minimaler Overhead, direkte Ausführung parametrisierter SQL-Projektionen |
| **Scheduler / Jobs** | Hangfire | Robuste Wiederholungslogik, persistenter MySQL-State, Dashboard-Monitoring |
| **Cache & Quota** | Redis (StackExchange.Redis) | Atomare Zähler für externe API-Limits (NewsData.io), Rate Limiting |
| **Frontend** | Blazor WebAssembly | Single Page Application im Browser, C# Fullstack, MVVM-Entkopplung |
| **UI Design System** | Swiss Poster (Vanilla CSS Tokens) | Reduzierte visuelle Sprache, Dark-Mode-Persistenz, Barrierefreiheit |
| **E-Mail Sink** | MailHog / MimeKit | Lokale SMTP-Entwicklung, Validierung von MIME/Multipart und responsivem HTML |
| **Architekturtests** | NetArchTest.Rules | Verhindert architektonische Drift und illegale Abhängigkeiten automatisch |
| **Integrationstests** | Testcontainers (MySQL 8.4, Redis) | Echte Datenbanken im Testlauf statt limitierter In-Memory-Fakes |
| **Frontend-Tests** | bUnit | Headless-Testen von Blazor-Komponenten und ViewModel-Zuständen |

---

# Teil 2: Architektur, Entwurfsmuster & C#-Praxis

---

## 2.1 Hexagonale Architektur (Ports & Adapters)

### Warum nicht traditionelles N-Tier (Controller -> Service -> Repository/DbContext)?
In traditionellen Schichtenarchitekturen sickern Infrastrukturdetails oft nach oben: Controller geben EF-Core-Entities oder `IQueryable` zurück, Services kennen DB-Modelle und Validierungslogik vermischt sich mit Datenbankabfragen.
Hermes implementiert die **Hexagonale Architektur** (Alistair Cockburn) nach folgenden Regeln:

```mermaid
flowchart TD
    subgraph DrivingAdapters ["Driving / Inbound Adapters"]
        API["Hermes.Api\n(REST Controllers, Auth, OpenAPI)"]
        Worker["Hermes.Worker\n(Hangfire Jobs, Reaper)"]
        Blazor["Hermes.WebFrontend\n(Blazor WASM)"]
    end

    subgraph ApplicationCore ["Application Core (Ports & Use Cases)"]
        InPorts["Inbound Ports\n(IUserService, INewsletterSubscriptionService, etc.)"]
        AppServices["Application Services & Use Cases"]
        OutPorts["Outbound Ports\n(IUserRepository, INewsArticleProvider, IUserReadQueries)"]
    end

    subgraph DomainCore ["Domain Core (Pure DDD)"]
        Entities["Aggregates & Entities\n(User, NewsletterSubscription, NotificationLog)"]
        ValueObjects["Value Objects\n(Email, UserId, NewsletterId)"]
        DomainEvents["Domain Events\n(UserRegisteredEvent, UserEmailChangedEvent)"]
    end

    subgraph DrivenAdapters ["Driven / Outbound Adapters"]
        RepoEF["Hermes.Infrastructure\n(EF Core HermesDbContext, Repositories)"]
        DapperQueries["Hermes.Infrastructure\n(Dapper Read Queries, Raw SQL)"]
        ExtAPI["NewsAPI.org & NewsData.io Adapters"]
        Mailer["Hermes.Notifications\n(SmtpEmailClient, HtmlComposers)"]
    end

    API --> InPorts
    Worker --> InPorts
    InPorts --> AppServices
    AppServices --> Entities
    AppServices --> OutPorts
    OutPorts --> RepoEF
    OutPorts --> DapperQueries
    OutPorts --> ExtAPI
    OutPorts --> Mailer
```

### Die Schichten im Detail:
1. **`Hermes.Domain` (Der unberührte Kern)**:
   - Hat **0 externe Abhängigkeiten** (weder ASP.NET Core noch EF Core oder Fremdpakete).
   - Beinhaltet Aggregat-Wurzeln (`AggregateRoot`, `User`, `NewsletterSubscription`), Value Objects (`Email`, `UserId`) und Domain Events.
   - Methoden schützen Domäneninvarianten (z. B. `User.Rename()`, `NewsletterSubscription.UpdateFilters()`).
2. **`Hermes.Application` (Orchestrierung & Schnittstellen)**:
   - Definiert **Inbound Ports** (Interfaces, die von außen aufgerufen werden, z. B. `IUserAuthenticationService`).
   - Definiert **Outbound Ports** (Interfaces für externe Systeme, z. B. `IUserRepository`, `IEmailProvider`, `INewsArticleProvider`).
   - Beinhaltet Use-Case-Logik, DTOs, Event-Handler und Fehlerdefinitionen (`DomainError`).
3. **`Hermes.Infrastructure` & `Hermes.Api` (Die Adapter im äußeren Ring)**:
   - Implementieren die Outbound-Ports (`UserRepository`, `NewsDataIoClient`, `UserDapperQueries`).
   - `Hermes.Api` fungiert als Inbound-Adapter: Empfängt HTTP-Requests, validiert mit FluentValidation und delegiert an Inbound-Ports.

---

## 2.2 NetArchTest: Architektur als Unit Test im CI/CD

Damit Entwickler die Architekturregeln nicht unbemerkt brechen, wird die Einhaltung in `tests/Hermes.UnitTests/Architecture/HexagonalArchitectureTests.cs` mit der Bibliothek **NetArchTest** zur Build- und Testzeit garantiert:

```csharp
[Fact]
public void Domain_Should_Not_Have_Dependency_On_Outer_Layers()
{
    TestResult result = Types.InAssembly(DomainAssembly)
        .ShouldNot()
        .HaveDependencyOnAny(
            "Hermes.Application",
            "Hermes.Infrastructure",
            "Hermes.Api",
            "Hermes.Worker",
            "Hermes.WebFrontend")
        .GetResult();

    Assert.True(result.IsSuccessful, "Domain layer must remain pure and free from outer layer dependencies.");
}

[Fact]
public void Controllers_Should_Not_Depend_On_Infrastructure_Persistence_Directly()
{
    TestResult result = Types.InAssembly(ApiAssembly)
        .That()
        .ResideInNamespace("Hermes.Api.Controllers")
        .ShouldNot()
        .HaveDependencyOn("Hermes.Infrastructure.Adapters.Outbound.Persistence.Data")
        .GetResult();

    Assert.True(result.IsSuccessful, "API Controllers must invoke Application Inbound Ports, never DbContext directly.");
}
```

**Interview-Erkenntnis**: Wenn jemand fragt: *„Wie verhindern Sie, dass neue Entwickler im Team den DbContext direkt im Controller aufrufen?“* antwortest du:
> „Wir verlassen uns nicht nur auf Code Reviews, sondern erzwingen architektonische Integrität über automatisierte Architektur-Tests mit NetArchTest in der CI-Pipeline. Ein PR, der gegen die Layer-Grenzen verstößt, schlägt sofort fehl.“

---

## 2.3 CQRS-Lite: EF Core für Writes, Dapper für Reads

Hermes implementiert eine pragmatische Trennung von Lese- und Schreiboperationen (**Command Query Responsibility Segregation - Lite**):

```
┌────────────────────────────────────────────────────────┐
│                   Hermes.Application                   │
└───────────┬────────────────────────────────┬───────────┘
            │ Writes (Commands)              │ Reads (Queries)
            ▼                                ▼
┌───────────────────────┐        ┌───────────────────────┐
│     IUserStore /      │        │   IUserReadQueries /  │
│  IUserRepository      │        │ INewsletterReadQueries│
└───────────┬───────────┘        └───────────┬───────────┘
            │                                │
            ▼                                ▼
┌───────────────────────┐        ┌───────────────────────┐
│  EF Core (Pomelo)     │        │  Dapper (Raw SQL)     │
│  - Change Tracking    │        │  - Zero Allocation    │
│  - Business Invariants│        │  - Direct Projections │
│  - Atomic Outbox      │        │  - Bypasses Context   │
└───────────┬───────────┘        └───────────┬───────────┘
            │                                │
            └───────────────┬────────────────┘
                            ▼
                    MySQL 8.4 Database
```

### 1. Schreibseite (Writes / Commands via EF Core):
- Volle DDD-Unterstützung: Aggregat-Wurzeln werden vollständig aus der Datenbank geladen.
- Validierung aller Invarianten über Kapselung und State Changes.
- Atomare Persistierung über `HermesDbContext.SaveChangesAsync` inklusive Transactional Outbox.

### 2. Leseseite (Reads / Queries via Dapper):
- Kein Change-Tracking-Overhead, keine ungenutzten Navigation-Properties.
- Direkte Ausführung indizierter, parametrisierter SQL-Abfragen über `ISqlConnectionFactory` (`MySqlConnectionFactory`).
- Abbildung direkt auf DTOs (z. B. `UserScopeDto` oder paginierte Übersichten).

```csharp
// UserDapperQueries.cs
public async Task<UserScopeDto?> GetUserScopeByIdAsync(int userId, CancellationToken cancellationToken = default)
{
    const string sql = @"
        SELECT Id AS UserId, Name, Email, IsEmailVerified
        FROM users
        WHERE Id = @UserId
        LIMIT 1;";

    using IDbConnection connection = await connectionFactory.CreateOpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    var command = new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken);
    return await connection.QueryFirstOrDefaultAsync<UserScopeDto>(command).ConfigureAwait(false);
}
```

**Warum kein volles CQRS mit Event Sourcing oder separater Read-DB?**
> „Volles CQRS mit separaten Event Stores und synchronisierten Read-Datenbanken bringt enorme operationelle Komplexität mit sich (Eventual Consistency, Data Sync Latency, Dead Letter Queues). Für Hermes genügt CQRS-Lite auf derselben relationalen Datenbank: Die Konsistenz von Schreiboperationen ist garantiert, während Read-Queries blitzschnell und ohne Tracking-Overhead direkt über Dapper laufen.“

---

## 2.4 Domain-Driven Design (DDD) Tactical Patterns

Hermes demonstriert saubere DDD-Praktiken:

### 1. Strongly Typed Identifiers & Value Objects
Primitive Obsession (`int userId`, `string email`) wird konsequent verhindert durch Value Objects:
- `UserId(int Value)`
- `NewsletterId(int Value)`
- `Email`: Validiert bei der Instanziierung reguläre Ausdrücke und Längenbeschränkungen.
- `ScheduleWindow`: Kapselt Zeitfenster und Wochentage.

### 2. Aggregat-Wurzeln und Kapselung
- Die Klasse `User` erbt von `AggregateRoot`.
- Konstruktoren sind `internal` oder `private`. Neue Entitäten entstehen ausschließlich über statische Fabrikmethoden: `User.Create(...)` oder `NewsletterSubscription.CreateForUser(UserId userId)`.
- Collections sind als `IReadOnlyList<T>` nach außen freigegeben (`_newsletterSubscriptions.AsReadOnly()`), sodass Außenstehende nicht manipulierend in Collections eingreifen können (`Add` / `Remove`).
- EF Core greift über Backing Fields darauf zu: `.UsePropertyAccessMode(PropertyAccessMode.Field)`.

### 3. EF Core Value Converters & Comparers
Weil `Hermes.Domain` keine Abhängigkeit zu EF Core hat, konfiguriert `HermesDbContext` Value-Conversions in `OnModelCreating`:
- IDs werden transparent zwischen Value Object und integer/string gemappt:
  ```csharp
  entity.Property(u => u.Id)
      .HasConversion(id => id.Value, val => new UserId(val))
      .ValueGeneratedOnAdd();
  ```
- Komplexe Listen (z. B. `IReadOnlyList<Language>`) werden als JSON-Spalten in MySQL gespeichert und über `ValueComparer<IReadOnlyList<T>>` im Change Tracker überwacht.

---

## 2.5 Transactional Outbox Pattern

### Das Problem: Das Dual-Write-Problem
Wenn sich ein Benutzer registriert, müssen zwei Aktionen ausgeführt werden:
1. Der Benutzer wird in der MySQL-Datenbank gespeichert.
2. Ein Bestätigungs-Event wird versendet (z. B. Verifizierungs-E-Mail senden).

Tritt zwischen Schritt 1 und Schritt 2 ein Serverabsturz auf, ist der Benutzer zwar in der Datenbank, erhält aber niemals eine E-Mail. Versendet man die E-Mail zuerst und die DB stürzt ab, existiert der Account nicht, die E-Mail ist aber raus.

### Die Lösung in Hermes:
In `HermesDbContext.SaveChangesAsync` werden Domain Events automatisch abgefangen und in dieselbe relationale Datenbank-Transaktion als `OutboxMessage` geschrieben:

```csharp
// HermesDbContext.cs (Auszug)
public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
{
    var entriesWithEvents = ChangeTracker.Entries<AggregateRoot>()
        .Where(e => e.Entity.DomainEvents.Any())
        .Select(e => new { Entry = e, e.Entity, Events = e.Entity.DomainEvents.ToList() })
        .ToList();

    foreach (var item in entriesWithEvents)
        item.Entity.ClearDomainEvents();

    bool shouldManageTransaction = entriesWithEvents.Count > 0 && Database.IsRelational() && Database.CurrentTransaction is null;
    IDbContextTransaction? transaction = shouldManageTransaction 
        ? await Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false) 
        : null;

    try
    {
        // 1. Speichern der Entities (generiert auto-increment IDs wie UserId)
        int result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);

        // 2. Persistieren der Domain Events als Outbox-Einträge im SELBEN Commit
        if (entriesWithEvents.Count > 0)
        {
            foreach (var item in entriesWithEvents)
            {
                foreach (var domainEvent in item.Events)
                {
                    // Ersetzt temporäre IDs (0) durch echte persistierte DB-IDs
                    IDomainEvent eventToStore = domainEvent switch
                    {
                        UserRegisteredEvent u when u.UserId.Value == 0 => new UserRegisteredEvent(item.Entity is User user ? user.Id : u.UserId, u.Email),
                        _ => domainEvent
                    };

                    OutboxMessages.Add(OutboxMessage.FromDomainEvent(eventToStore));
                }
            }
            await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return result;
    }
    catch
    {
        if (transaction is not null)
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        throw;
    }
}
```

Ein Hintergrund-Worker fragt die Tabelle `outbox_messages` kontinuierlich über den optimierten Index `IX_outbox_messages_pending` ab (`ProcessedAtUtc == null`), arbeitet die Events ab und markiert sie als verarbeitet.
**Garantie: At-Least-Once-Delivery ohne distributed two-phase commit!**

---

## 2.6 Verteilte Nebenläufigkeit: Two-Phase Slot Reservation & Leases (ADR-002)

### Die Herausforderung:
In einer Produktionsumgebung laufen mehrere Instanzen von `Hermes.Worker`. Wenn ein Newsletter-Digest für 08:00 Uhr fällig wird, dürfen nicht zwei Worker gleichzeitig dieselbe E-Mail an denselben Nutzer schicken.

### Warum keine Redis Distributed Locks (Redlock)?
Viele Architekten greifen reflexartig zu Redis Locks. Hermes hat sich in **ADR-002** bewusst für **ACID-gestützte Slot-Reservierung in MySQL** entschieden:
- Redis Locks sind flüchtig: Bei einem Redis-Failover oder Netzwerk-Partitionierung können Split-Brain-Situationen entstehen.
- Ein Redis Lock hinterlässt keinen persistenten Audit-Trail.
- MySQL ist ohnehin die Single Source of Truth für Zustellnachweise.

### Das Protokoll im Detail:
1. **Zusammengesetzter Unique Index**:
   In der Tabelle `notification_logs` existiert ein strikter Unique Constraint:
   ```csharp
   entity.HasIndex(n => new { n.UserId, n.NewsId, n.Channel, n.ScheduledSlotUtc })
       .IsUnique()
       .HasDatabaseName("UX_notification_logs_slot_reservation");
   ```
2. **Atomare Reservierung (`TryReserveSlotAsync`)**:
   Wenn ein Worker einen Digest bearbeiten will, versucht er einen Datensatz mit `Status = Pending` anzulegen.
   - **Erfolg**: Worker hat den Lease erhalten und darf die E-Mail senden.
   - **DbUpdateException (Unique Constraint Violation)**: Ein anderer Worker war schneller. Hermes fängt die Exception spezifisch ab (`IsUniqueConstraintViolation`), entkoppelt die fehlerhafte Entity (`db.Entry(log).State = EntityState.Detached`) und prüft den Status:
     - Ist der Status `Sent`? -> Vorgang sauber abbrechen (bereits zugestellt).
     - Ist der Status `Pending`, aber die Lease ist noch frisch (< 60s)? -> Anderer Worker arbeitet gerade daran; abbrechen.
     - Ist die Lease abgelaufen (> 60s; Worker ist z. B. abgestürzt)? -> **Compare-And-Swap (CAS)** via `ExecuteUpdateAsync`!

```csharp
// NotificationLogRepository.cs (CAS-Lease Reclaiming)
int affectedRows = await db.NotificationLogs
    .Where(n => n.Id == existing.Id && n.Status == NotificationStatus.Pending && n.CreatedAtUtc <= staleThresholdUtc)
    .ExecuteUpdateAsync(setters => setters
        .SetProperty(n => n.CreatedAtUtc, nowUtc)
        .SetProperty(n => n.RetryCount, n => n.RetryCount + 1),
        cancellationToken)
    .ConfigureAwait(false);

if (affectedRows == 1)
{
    existing.ReclaimLease(nowUtc);
    return SlotReservationResult.Reclaimed(existing);
}
```

3. **Autonomer Reaper-Use-Case (`StaleNotificationReaperService`, per Hangfire im Worker getriggert)**:
   Ein periodischer Hintergrund-Job durchsucht `notification_logs` nach verwaisten `Pending`-Zuständen (z. B. harte OOM-Kills des Pods) und setzt sie kontrolliert auf `Failed` mit geplanter Retry-Zeit zurück.

---

## 2.7 Functional Result Pattern vs. RFC 7807 Exceptions (ADR-003)

### Warum Exceptions für Kontrollfluss ein Anti-Pattern sind:
Viele .NET-Entwickler werfen `UserNotFoundException` oder `InvalidPasswordException`. 
Nachteile:
1. **Performance**: Das Instanziieren einer Exception erfordert das Erfassen des gesamten Callstacks (`StackFrame`-Allokationen), was CPU und GC belastet.
2. **Typensicherheit**: Die Methodensignatur `User GetUser(int id)` verschleiert, dass ein Fehlschlag ein normaler, erwarteter Geschäftsvorfall ist.
3. **Goto-Charakter**: Exceptions durchbrechen den sequentiellen Codefluss.

### Die Hermes-Hybrid-Architektur (ADR-003):
1. **Erwartete Fehler (Business Failures)**:
   - Alle Application Services geben `Result<T>` oder `Result` (via `FluentResults`) zurück.
   - Fehler werden als stark typisierte Klassen abgebildet:
     - `UserNotFoundError` -> 404
     - `DuplicateEmailError` -> 409
     - `InvalidCredentialsError` -> 401
     - `TokenCompromisedError` -> 401
     - `InvalidCurrentPasswordError` -> 400
2. **Controller Pattern Matching**:
   Die API-Controller mappen Domain Errors über eine zentrale Extension (`ToProblemResult`) direkt auf standardisierte **RFC 7807 ProblemDetails**:
   ```csharp
   public static ActionResult ToProblemResult(this ControllerBase controller, IError error) =>
       error switch
       {
           DuplicateEmailError duplicate => controller.ConflictProblem(duplicate.Message),
           InvalidCurrentPasswordError wrongPass => controller.WrongCurrentPasswordProblem(wrongPass.Message),
           UserNotFoundError notFound => controller.NotFoundProblem(notFound.Message),
           InvalidCredentialsError unauthorized => controller.UnauthorizedProblem(unauthorized.Message),
           TokenCompromisedError compromised => controller.UnauthorizedProblem(compromised.Message),
           _ => controller.BadRequestProblem(error.Message)
       };
   ```
3. **Echte Ausnahmezustände (`GlobalExceptionHandler`)**:
   Unerwartete Infrastruktur-Crashes (z. B. DB-Netzwerkverlust, Out of Memory) werden über ASP.NET Cores `IExceptionHandler` abgefangen, geloggt und als 500er ProblemDetails ohne Interna-Leakage an den Client gemeldet.

---

## 2.8 Sicherheitsarchitektur & Identity

1. **JWT + Refresh Token Rotation (RTR)**:
   - Kurze Lebensdauer für JWT Access Tokens (z. B. 15 Minuten).
   - Opaque Refresh Tokens in der Datenbank gespeichert (als SHA-256 Hash).
   - **Rotation**: Bei jedem Refresh-Vorgang wird der alte Refresh Token invalidiert und ein neuer ausgegeben.
   - **Replay Detection**: Versucht ein Angreifer, einen bereits rotierten/benutzten Token erneut einzulösen, schlägt das System Alarm: Es invalidiert sofort die *gesamte Token-Familie* des Benutzers (`TokenCompromisedError`), da von einem Token-Diebstahl ausgegangen werden muss.
2. **BCrypt Password Hashing**:
   - Kein veraltetes SHA-256/Salt.
   - BCrypt mit einstellbarem Work Factor und kryptografisch sicherem internen Salting.
3. **E-Mail-Besitzverifikation**:
   - 6-stelliger kryptografischer OTP-Code mit Ablaufzeit und Resend-Cooldown.
   - Ändert der Benutzer seine E-Mail-Adresse, setzt die Methode `User.ChangePrimaryEmail()` den Verifikationsstatus atomar auf `false` zurück und emittiert ein `UserEmailChangedEvent`.
4. **Schutz vor IDOR (Insecure Direct Object Reference)**:
   - Häufige Schwachstelle: Angreifer ändert `userId` im URL-Pfad (`/api/v1/users/42/subscriptions`), um fremde Daten abzugreifen.
   - Hermes verhindert dies über eine eigene ASP.NET Core Authorization Policy mit `RouteUserMatchesClaimHandler`:
     ```csharp
     // RouteUserMatchesClaimHandler.cs
     if (context.User.TryGetUserId(out int claimUserId) &&
         routeValues.TryGetValue("userId", out object? routeVal) &&
         int.TryParse(routeVal?.ToString(), out int routeUserId))
     {
         if (routeUserId == claimUserId)
             context.Succeed(requirement);
     }
     ```
5. **ASP.NET Core Rate Limiting Middleware**:
   - Endpunkte wie `/api/v1/auth/login` und `/api/v1/auth/refresh` sind mit `[EnableRateLimiting("AuthLoginPolicy")]` gegen Brute-Force- und Credential-Stuffing-Attacken geschützt.
6. **OWASP Security Headers**:
   - `SecurityHeadersMiddleware` setzt `Content-Security-Policy`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Strict-Transport-Security` (HSTS).

---

## 2.9 Moderne C# 13/14 & .NET 10 Features im Projekt

Im Codebase finden sich modernste Sprach- und Framework-Features:

1. **Primary Constructors**:
   ```csharp
   public sealed class UserDapperQueries(ISqlConnectionFactory connectionFactory) : IUserReadQueries
   public sealed class RouteUserMatchesClaimHandler(IHttpContextAccessor httpContextAccessor) : ...
   ```
   Reduziert Boilerplate drastisch, da private Readonly-Felder und Zuweisungen entfallen.
2. **Collection Expressions (`[]`)**:
   ```csharp
   private readonly List<NewsletterSubscription> _newsletterSubscriptions = [];
   public IReadOnlyList<Weekdays> SendOnWeekdays { get; private set; } = [];
   ```
   Einheitliche, hochperformante Initialisierungssyntax für Arrays, Spans und Listen.
3. **Pattern Matching & Switch Expressions**:
   Kompakte, compiler-geprüfte Verzweigungen ohne `if-else`-Kaskaden in Mappern und Event-Dispatchern.
4. **`ValueTask` statt `Task`**:
   In Repositories wie `INotificationLogRepository` wird für Methoden, die häufig synchron oder aus einem Cache zurückkehren können (z. B. `TryReserveSlotAsync`), `ValueTask` genutzt, um Heap-Allokationen von `Task`-Objekten auf 0 zu reduzieren.
5. **EF Core `ExecuteUpdateAsync`**:
   Für das Reclaiming von Leases wird `ExecuteUpdateAsync` eingesetzt. Es sendet direkt ein `UPDATE`-Kommando an die Datenbank, ohne die betroffene Entity erst laden, tracken und committen zu müssen.
6. **Immutability mit Records**:
   Alle DTOs (Request/Response) sind als `record` deklariert (Value-Equality, `with`-Expressions, unbegrenzte Thread-Sicherheit).

---

## 2.10 Blazor WebAssembly & Frontend MVVM

### Architektur im Browser:
- **Hosting**: Standalone WebAssembly (.NET 10 Runtime im Browser via WebAssembly/Wasm).
- **MVVM-Pattern (Model-View-ViewModel)**:
  - Razor Components (`.razor`) enthalten **keine** HTTP-Aufrufe oder Business-Logik.
  - Razor Views binden sich ausschließlich an ein dediziertes ViewModel (z. B. `NewsSettingsViewModel`, `UserSettingsViewModel`).
  - Statusänderungen werden über das `event Action? StateChanged` an die Blazor-Komponente propagiert, welche `StateHasChanged()` aufruft.
  - **Vorteil**: ViewModels können wie normale C#-Klassen in Isolation mit Standard-Unit-Tests getestet werden, ohne einen Browser-DOM hochfahren zu müssen.
- **`AuthMessageHandler`**:
  - Implementiert `DelegatingHandler` in der `HttpClient`-Pipeline.
  - Hängt automatisch den JWT Access Token aus dem `AuthTokenStore` an jeden autorisierten Aufruf an.
  - Interagiert mit `AuthSessionService` für automatischen Session-Refresh.

---

## 2.11 Testing-Strategie (810 Tests, Testcontainers & bUnit)

Hermes hat eine dreistufige Testpyramide mit über 810 Tests:

```
          ▲
         / \     Integration Tests (86 Tests)
        /   \    - Testcontainers (MySQL 8.4, Redis)
       /─────\   - Real DB Migrations & Constraints
      /       \  
     /         \ bUnit Frontend Tests (104 Tests)
    /           \- Blazor Components & ViewModels
   /─────────────\
  /               \ Backend Unit & Architecture Tests (620 Tests)
 /                 \- NetArchTest Layer Guardrails
/                   \- Domain Aggregates & Invariant Checks
─────────────────────
```

### 1. Testcontainers (MySQL 8.4 & Redis):
Keine unzuverlässigen In-Memory-Fakes! In `tests/Hermes.IntegrationTests/Infrastructure/MySqlApiFixture.cs`:
```csharp
public async Task InitializeAsync()
{
    _container = new MySqlBuilder(MySqlTestImage.Name) // mysql:8.4, wie in Docker Compose
        .WithCleanUp(true)
        .Build();

    await _container.StartAsync().ConfigureAwait(false);
    await HermesDatabaseMigrationService.MigrateAsync(_container.GetConnectionString()).ConfigureAwait(false);
    Factory = new HermesApiWebApplicationFactory(_container.GetConnectionString());
}
```
**Vorteil**: Echte SQL-Constraints (wie `UX_notification_logs_slot_reservation`), Foreign Keys, JSON-Spalten und Dapper-Queries werden exakt wie in Produktion validiert.

### 2. bUnit:
Frontend-Komponenten werden headless gerendert. Tests simulieren Mausklicks, Formulareingaben und prüfen, ob die CSS-Klassen des Swiss Poster Design Systems korrekt gerendert werden.

---

# Teil 3: Der Senior-Interview Frage- & Antwortkatalog

> **Tipp für das Interview**: Antworte immer strukturiert nach dem **STAR-Schema** (Situation, Task, Action, Result) oder nach der Formel: **Problemstellung -> Mögliche Ansätze -> Gewählte Lösung & Begründung -> Trade-Offs**.

---

## Kategorie A: Architektur & System Design

### Frage 1: „Warum haben Sie sich für die Hexagonale Architektur (Ports & Adapters) entschieden und nicht für Clean Architecture / Onion Architecture oder ein klassisches 3-Schichten-Modell?“

- **Warum diese Frage gestellt wird**: Der Interviewer will sehen, ob du Architekturstile wirklich verstanden hast oder nur Buzzwords nachbaust. Er prüft, ob du Abhängigkeiten sauber steuern kannst.
- **Die perfekte Senior-Antwort**:
  > „In traditionellen 3-Schichten-Architekturen (Controller -> Service -> Data Access) sickern Infrastruktur- und Datenbank-Details fast unweigerlich nach oben – zum Beispiel, indem `IQueryable` oder EF-Core-Entities bis in die Controller gereicht werden. Das führt zu enger Kopplung und macht echte Unit Tests ohne Datenbank fast unmöglich.
  > 
  > In Hermes habe ich die **Hexagonale Architektur** gewählt, um den Domänenkern (`Hermes.Domain`) absolut rein zu halten – er hat **0 externe Abhängigkeiten**, nicht einmal zu ASP.NET Core oder Entity Framework Core. 
  > 
  > Die Steuerung erfolgt über **Inbound Ports** (wie `IUserService` oder `IUserAuthenticationService`), die von Controllern oder Background-Workern aufgerufen werden, und **Outbound Ports** (wie `IUserRepository`, `INewsArticleProvider` oder `IEmailProvider`), die Schnittstellen zur Außenwelt darstellen. 
  > 
  > Das bietet zwei entscheidende Vorteile:
  > 1. **Maximale Austauschbarkeit**: Ich kann den E-Mail-Provider von SMTP/MailHog auf SendGrid oder AWS SES umstellen, ohne eine einzige Zeile Geschäftslogik anzufassen.
  > 2. **Isolierte Testbarkeit**: Die Use Cases können mit einfachen Mocks in Millisekunden getestet werden.“
- **Red Flags / Was du vermeiden solltest**:
  - Zu sagen: „Weil Clean Architecture veraltet ist.“ (Hexagonal, Onion und Clean Architecture basieren auf denselben Prinzipien der Dependency Inversion).
  - Nicht erklären zu können, was der Unterschied zwischen einem Inbound- und einem Outbound-Port ist.

---

### Frage 2: „Was ist das Dual-Write-Problem und wie lösen Sie es in Hermes?“

- **Warum diese Frage gestellt wird**: Prüft Verständnis von verteilten Systemen, Transaktionsgrenzen und Datenkonsistenz.
- **Die perfekte Senior-Antwort**:
  > „Das Dual-Write-Problem tritt auf, wenn ein System in zwei unterschiedliche Speichersysteme ohne gemeinsame Transaktion schreiben muss – zum Beispiel: Einen neuen Benutzer in MySQL speichern und gleichzeitig ein Event an einen Message Broker senden oder eine Begrüßungs-E-Mail via SMTP auslösen.
  > 
  > Wenn die Datenbank den Commit erfolgreich ausführt, der Server aber vor dem Versenden der E-Mail abstürzt, entsteht ein inkonsistenter Zustand. Dreht man die Reihenfolge um und sendet erst die E-Mail, riskiert man bei einem DB-Fehler Phantom-E-Mails für Benutzer, die gar nicht existieren.
  > 
  > In Hermes löse ich das über das **Transactional Outbox Pattern**:
  > 1. In `HermesDbContext.SaveChangesAsync` fange ich alle Domain Events der modifizierten `AggregateRoot`-Instanzen ab.
  > 2. Die Events werden in dieselbe relationale MySQL-Transaktion als `OutboxMessage` in die Tabelle `outbox_messages` geschrieben, in der auch die Entitätsänderungen committet werden.
  > 3. Da MySQL ACID-Garantien bietet, ist sichergestellt: Entweder werden User **und** Event gespeichert, oder keines von beiden.
  > 4. Ein autonomer Hintergrund-Worker liest die ausstehenden Outbox-Nachrichten über einen dedizierten Index (`IX_outbox_messages_pending`) asynchron ab, versendet die Nachrichten und markiert sie als `ProcessedAtUtc`. Das garantiert **At-Least-Once-Delivery**.“
- **Red Flags**:
  - Vorzuschlagen, man könne Distributed Transactions (2-Phase Commit / MSDTC) im Web verwenden (in modernen Cloud- und Container-Umgebungen nicht skalierbar und obsolet).
  - Zu vergessen, dass Outbox Messages generierte IDs (z. B. Auto-Increment `UserId`) benötigen und diese vor dem Speichern in das Event gepatcht werden müssen.

---

### Frage 3: „Warum haben Sie CQRS-Lite gewählt (EF Core für Writes, Dapper für Reads) statt vollem CQRS mit Event Sourcing?“

- **Warum diese Frage gestellt wird**: Bewertet deine Fähigkeit zu pragmatischen Architekturentscheidungen vs. Overengineering.
- **Die perfekte Senior-Antwort**:
  > „Volles CQRS mit Event Sourcing und getrennten Read- und Write-Datenbanken bringt massive operationelle Komplexität: Eventual Consistency, Synchronisationslatenzen, Replay-Mechanismen und Schemamigrationen von Events. Für ein System wie Hermes wäre das klares Overengineering gewesen.
  > 
  > Dennoch haben Lese- und Schreibpfade fundamental unterschiedliche Anforderungen:
  > - **Write-Pfad**: Hier brauche ich Domain-Driven Design, Kapselung von Invarianten, Change Tracking und transaktionale Sicherheit (Outbox). Dafür ist Entity Framework Core ideal.
  > - **Read-Pfad**: Hier brauche ich maximale Performance, Pagination und flache DTO-Projektionen ohne Change-Tracking-Overhead oder komplexe Navigation-Property-Joins.
  > 
  > Mit **CQRS-Lite** nutzen beide Seiten dieselbe MySQL-Datenbank: Writes laufen über EF-Core-Repositories, während Reads (`IUserReadQueries`, `INewsletterReadQueries`) über Dapper mit optimierten, parametrisierten SQL-Statements direkt auf DTOs projiziert werden. Das liefert 90 % der Performance-Vorteile von CQRS bei 10 % der Komplexität.“
- **Red Flags**:
  - Dapper als „veraltet“ bezeichnen oder EF Core pauschal als „zu langsam“ abstempeln, ohne Nuancen (Change Tracking, Compiled Queries) zu kennen.

---

### Frage 4: „Wie stellen Sie sicher, dass architektonische Regeln im Team langfristig nicht erodieren?“

- **Warum diese Frage gestellt wird**: Zeigt Lead-Kompetenz und Qualitätsbewusstsein in der CI/CD-Pipeline.
- **Die perfekte Senior-Antwort**:
  > „Code Reviews allein reichen nicht aus, weil Menschen unter Termindruck Fehler übersehen. Deshalb habe ich in `tests/Hermes.UnitTests/Architecture` automatisierte Architektur-Tests mit **NetArchTest** eingeführt.
  > 
  > Die Tests prüfen über Reflection statisch den Dependency Graph der Assemblies:
  > - `Domain` darf keine Abhängigkeit zu äußeren Schichten (Application, Infrastructure, Api) haben.
  > - `Application` darf keine Abhängigkeiten zu konkreten Infrastruktur-Adaptern haben.
  > - API-Controller dürfen niemals direkt auf den `HermesDbContext` zugreifen, sondern müssen Inbound-Ports aufrufen.
  > 
  > Wenn ein Entwickler versehentlich `using Hermes.Infrastructure` in der Domain hinzufügt, bricht der Build in der CI-Pipeline sofort ab.“

---

## Kategorie B: Concurrency, Verteilte Systeme & Idempotenz

### Frage 5: „Wie verhindern Sie, dass bei mehreren Instanzen von `Hermes.Worker` dieselbe E-Mail doppelt gesendet wird?“

- **Warum diese Frage gestellt wird**: Prüft dein Wissen über Nebenläufigkeit, Race Conditions und Idempotenz in Microservices und Hintergrund-Workern.
- **Die perfekte Senior-Antwort**:
  > „Das ist genau die Fragestellung, die wir in **ADR-002** gelöst haben. Wenn mehrere Replicas des Workers horizontal skaliert laufen und ein Slot fällig wird (z. B. 08:00 UTC), besteht die Gefahr von Race Conditions.
  > 
  > Wir lösen das über ein **Two-Phase Slot Reservation Protocol** mit Datenbank-gestützter Idempotenz:
  > 1. In der Tabelle `notification_logs` existiert ein zusammengesetzter Unique Constraint über `(UserId, NewsId, Channel, ScheduledSlotUtc)`.
  > 2. Bevor ein Worker die News aggregiert und versendet, versucht er in `TryReserveSlotAsync` atomar einen Datensatz mit dem Status `Pending` einzufügen.
  > 3. Der schnellste Worker erhält den Slot. Alle konkurrierenden Worker laufen auf eine MySQL Unique Constraint Violation (`DbUpdateException`).
  > 4. Der Verlierer fängt die Exception ab, entkoppelt die fehlerhafte Entity (`db.Entry(log).State = EntityState.Detached`, um den DbContext-Zustand sauber zu halten) und bricht die Ausführung geräuschlos ab.
  > 
  > Dadurch dient die Tabelle `notification_logs` gleichzeitig als Ausführungsschranke und als permanenter Audit-Trail.“
- **Red Flags**:
  - Vorschlagen, das Problem mit einem C#-`lock()` im Worker-Prozess zu lösen (funktioniert nur in-process auf einer einzigen Instanz, nicht verteilt!).

---

### Frage 6: „Warum haben Sie für die Slot-Reservierung keine verteilten Locks mit Redis (Redlock) verwendet?“

- **Warum diese Frage gestellt wird**: Senior-Prüfung auf Vor- und Nachteile von relationalen vs. NoSQL/In-Memory-Locking-Mechanismen.
- **Die perfekte Senior-Antwort**:
  > „Redis-basierte Locks wie Redlock sind in der Praxis fehleranfällig, wie u.a. Martin Kleppmann in seiner Analyse dargelegt hat:
  > 1. **Timeouts & GC Pauses**: Ein Redis Lock basiert auf TTL (Time-To-Live). Wenn ein Worker-Thread eine längere Stop-the-World GC-Pause hat oder der externe News-API-Aufruf trödelt, läuft das Redis-Lock ab. Ein zweiter Worker schnappt sich das Lock – und plötzlich arbeiten beide parallel.
  > 2. **Split-Brain & Asynchrone Replikation**: Redis repliziert asynchron. Fällt der Redis-Master aus, bevor das Lock auf das Replica synchronisiert wurde, kann ein zweiter Knoten dasselbe Lock auf dem neuen Master erwerben.
  > 3. **Audit-Trail fehlt**: Ein Redis-Lock ist nach dem Release weg. In MySQL habe ich mit `notification_logs` ohnehin die relationale Tabelle, in der ich Nachweise für versendete Mails brauche.
  > 
  > Die relationale ACID-Garantie von MySQL mit einem Unique Index ist absolut konsistent, driftet nicht durch Zeitversatz ab und benötigt kein zusätzliches distributed two-phase commit Protokoll.“

---

### Frage 7: „Was passiert, wenn ein Worker-Pod während der E-Mail-Zustellung hart abstürzt (OOMKilled)? Wie wird die verwaiste Lease gerettet?“

- **Warum diese Frage gestellt wird**: Prüft Ausfallsicherheit und Selbstheilung von Hintergrundsystemen.
- **Die perfekte Senior-Antwort**:
  > „Wenn ein Pod hart abstürzt, bleibt der Eintrag in `notification_logs` im Status `Pending` stehen. Dafür haben wir zwei Sicherheitsnetze implementiert:
  > 
  > 1. **Optimistisches Lease-Reclaiming mit CAS (Compare-And-Swap)**:
  >    Wenn ein Folgeworker denselben Slot anfragt und feststellt, dass er auf `Pending` steht, prüft er das Alter (`CreatedAtUtc`). Ist die Lease älter als 60 Sekunden (stale threshold), führt der Worker ein atomares Update über EF Cores `ExecuteUpdateAsync` aus:
  >    ```csharp
  >    int affectedRows = await db.NotificationLogs
  >        .Where(n => n.Id == existing.Id && n.Status == NotificationStatus.Pending && n.CreatedAtUtc <= staleThresholdUtc)
  >        .ExecuteUpdateAsync(setters => setters
  >            .SetProperty(n => n.CreatedAtUtc, nowUtc)
  >            .SetProperty(n => n.RetryCount, n => n.RetryCount + 1));
  >    ```
  >    Nur wenn `affectedRows == 1` zurückkommt, hat dieser Worker das atomare CAS-Rennen gewonnen und darf den Job fortsetzen.
  > 
  > 2. **Autonomer Reaper-Use-Case (`StaleNotificationReaperService`, per Hangfire im Worker getriggert)**:
  >    Als zweite Verteidigungslinie läuft ein periodischer Reaper-Job, der verwaiste Einträge aufspürt, diagnostische Logs schreibt und den Status geordnet auf `Failed` setzt, damit Hangfire einen regulären Retry planen kann.“

---

## Kategorie C: C# & .NET 10 Deep Dive

### Frage 8: „Wann verwenden Sie `ValueTask` statt `Task`, und wo wird das in Hermes angewendet?“

- **Warum diese Frage gestellt wird**: Verständnis von Heap-Allokationen, Garbage Collection und asynchronem State-Machine-Overhead in .NET.
- **Die perfekte Senior-Antwort**:
  > „`Task` ist ein Referenztyp (Klasse). Jeder Aufruf einer Methode, die `Task` zurückgibt und asynchron läuft, allokiert ein Objekt auf dem Managed Heap. Wenn eine Methode jedoch in vielen Fällen **synchron** abgeschlossen werden kann (z. B. weil das Ergebnis aus einem Cache stammt oder eine Validierungsprüfung fehlschlägt), ist die Allokation reine Verschwendung.
  > 
  > `ValueTask` ist ein Werttyp (`readonly struct`). Wenn das Ergebnis synchron verfügbar ist, allokiert `ValueTask` 0 Bytes auf dem Heap. Nur wenn die Methode tatsächlich auf I/O warten muss, wird intern eine Heap-Struktur allokiert.
  > 
  > In Hermes nutzen wir `ValueTask` im `INotificationLogRepository` (z. B. `TryReserveSlotAsync`), da bei Slot-Kollisionen oder Duplicate-Key-Checks die Methode oft synchron mit einem statischen Ergebnis (z. B. `SlotReservationResult.AlreadySent()`) zurückkehrt.
  > 
  > **Wichtiger Fallstrick**: Eine `ValueTask` darf **niemals mehrfach geawaitet** werden und sollte nicht mit `Task.WhenAll` kombiniert werden, ohne vorher `.AsTask()` aufzurufen, da die zugrundeliegende Struktur recycelt werden kann.“

---

### Frage 9: „Welche modernen Sprachfeatures aus C# 12, 13 und .NET 10 haben Sie eingesetzt und warum?“

- **Warum diese Frage gestellt wird**: Prüft, ob du technisch am Puls der Zeit bist und modernen, idiomatischer C#-Code schreibst.
- **Die perfekte Senior-Antwort**:
  > „Im Projekt nutzen wir gezielt moderne C#-Features:
  > 1. **Primary Constructors**:
  >    Klassen wie `UserDapperQueries(ISqlConnectionFactory connectionFactory)` deklarieren Abhängigkeiten direkt in der Klassensignatur. Das spart redundante private readonly Felder und Zuweisungen.
  > 2. **Collection Expressions (`[]`)**:
  >    Einheitliche Syntax für Initialisierungen (`private readonly List<User> _users = [];`). Der Compiler generiert intern je nach Szenario die performanteste Speicherrepräsentation (z. B. `Array.Empty<T>()` oder optimale Kapazitätsreservierung).
  > 3. **Pattern Matching Switch Expressions**:
  >    Eingesetzt in `ApiProblemResultExtensions.ToProblemResult`, um stark typisierte `DomainError`-Klassen direkt in semantische HTTP-Statuscodes zu mappen.
  > 4. **Compiled Regular Expressions / Regex Source Generators**:
  >    In `NewsDataIoClient` verwenden wir vorkompilierte Regex (`RegexOptions.Compiled`), um API-Keys aus Query-Strings vor dem Logging blitzschnell und allokationsarm zu maskieren.
  > 5. **`ExecuteUpdateAsync`**:
  >    Für atomare Updates in EF Core ohne Change-Tracking-Ladezyklus.“

---

### Frage 10: „Warum sind viele Klassen in Hermes als `sealed` deklariert?“

- **Warum diese Frage gestellt wird**: Verständnis von JIT-Compiler-Optimierung und API-Design.
- **Die perfekte Senior-Antwort**:
  > „Dafür gibt es zwei Gründe:
  > 1. **JIT-Optimierung (Devirtualisierung)**:
  >    Wenn eine Klasse `sealed` ist (z. B. `NotificationLogRepository` oder `UserDapperQueries`), weiß die .NET Core JIT (RyuJIT), dass es keine abgeleiteten Klassen geben kann. Virtuelle Interface-Aufrufe können 'devirtualisiert' und direkt als non-virtual Aufruf (`call` statt `callvirt`) compiliert oder sogar geinlinet werden. Das spart CPU-Zyklen in hochfrequentierten Pfaden.
  > 2. **Design-Prinzip: Composition over Inheritance**:
  >    Klassen sollten explizit für Vererbung entworfen sein oder sie verbieten (*Design for extension or prohibit it*). Das verhindert unkontrolliertes Subclassing und unerwartete Seiteneffekte.“

---

## Kategorie D: Datenbanken, EF Core & Dapper

### Frage 11: „Wie mappen Sie DDD Value Objects in EF Core, ohne Domänenklassen mit ORM-Attributen zu verschmutzen?“

- **Warum diese Frage gestellt wird**: Prüft saubere Trennung von Domäne und Persistenz.
- **Die perfekte Senior-Antwort**:
  > „In `Hermes.Domain` gibt es keine Annotationen wie `[Table]` oder `[Column]`. Die Konfiguration erfolgt komplett im Infrastruktur-Projekt in `HermesDbContext.OnModelCreating` über die **EF Core Fluent API**:
  > 
  > - **Strongly Typed IDs**: 
  >   ```csharp
  >   entity.Property(u => u.Id)
  >       .HasConversion(id => id.Value, val => new UserId(val))
  >       .ValueGeneratedOnAdd();
  >   ```
  > - **Value Objects (z. B. `Email`)**:
  >   ```csharp
  >   entity.Property(u => u.Email)
  >       .HasConversion(e => e.Value, val => Email.Parse(val));
  >   ```
  > - **Kapselung privater Collections**:
  >   Damit EF Core Entitäten materialisieren kann, ohne die Kapselung über öffentliche Setter aufzugeben, nutzen wir Backing Fields:
  >   ```csharp
  >   entity.Navigation(e => e.NewsletterSubscriptions).UsePropertyAccessMode(PropertyAccessMode.Field);
  >   ```
  > Dadurch bleibt das Domänenmodell 100 % sauber und framework-agnostisch.“

---

### Frage 12: „Warum benötigt man bei JSON-Spalten in EF Core einen `ValueComparer`?“

- **Warum diese Frage gestellt wird**: Sehr spezifische EF Core Interna-Frage für Senior-Entwickler.
- **Die perfekte Senior-Antwort**:
  > „Wenn man komplexe Typen oder Listen (z. B. `IReadOnlyList<Language>`) über einen Value Converter als JSON-String in MySQL speichert, speichert der EF Core Change Tracker den Snapshot des C#-Objekts.
  > 
  > Bei Referenztypen prüft EF Core standardmäßig nur die **Objektreferenz** (`ReferenceEquals`). Wenn jemand Elemente zur Liste hinzufügt oder ändert, bleibt die Referenz auf die Liste dieselbe – EF Core bemerkt die Änderung nicht und generiert kein `UPDATE`-Statement!
  > 
  > Deshalb muss man zwingend einen `ValueComparer<IReadOnlyList<T>>` an die Eigenschaft hängen:
  > ```csharp
  > entity.Property(news => news.Languages)
  >     .HasConversion(...)
  >     .Metadata.SetValueComparer(CreateNullableReadOnlyListValueComparer<Language>());
  > ```
  > Der Comparer führt beim Snapshotting einen Deep-Clone der Liste durch und vergleicht die Elemente mit `SequenceEqual`, sodass EF Core Inhaltsänderungen zuverlässig erkennt.“

---

## Kategorie E: Security, Authentifizierung & API Protection

### Frage 13: „Wie funktioniert Refresh Token Rotation (RTR) und wie erkennen Sie Token-Diebstahl?“

- **Warum diese Frage gestellt wird**: Prüft Verständnis moderner Authentifizierungsstandards (OAuth2 BCP - Best Current Practice).
- **Die perfekte Senior-Antwort**:
  > „JWT Access Tokens müssen aus Sicherheitsgründen kurzlebig sein (in Hermes 15 Minuten). Um den Benutzer nicht ständig neu einzuloggen, verwenden wir **Refresh Token Rotation**:
  > 1. Beim Login erhält der Client einen JWT und einen kryptografisch sicheren, zufälligen Refresh Token (Opaque Token).
  > 2. In der Datenbank speichern wir nur den SHA-256-Hash des Refresh Tokens zusammen mit der `UserId`, Ablaufzeit und einer Verkettung (`ReplacedByTokenId`).
  > 3. **Rotation**: Wenn der Client `/api/v1/auth/refresh` aufruft, wird der alte Token sofort invalidiert (`RevokedAtUtc = DateTime.UtcNow`) und ein komplett neues Token-Paar ausgegeben.
  > 4. **Replay Detection (Angriffserkennung)**:
  >    Wenn ein Angreifer einen Refresh Token stiehlt, der legitime Nutzer ihn aber bereits rotiert hat, versucht der Angreifer einen bereits widerrufenen Token einzulösen.
  >    Das System erkennt dies sofort: Es markiert die gesamte Token-Kette als kompromittiert, invalidiert alle aktiven Sessions dieses Benutzers und gibt einen `TokenCompromisedError` (HTTP 401) zurück. Der legitime Nutzer muss sich neu authentifizieren, aber der Angreifer ist ausgesperrt.“

---

### Frage 14: „Was ist eine IDOR-Schwachstelle und wie verhindert Hermes unberechtigten Datenzugriff?“

- **Warum diese Frage gestellt wird**: OWASP Top 10 Security-Verständnis in REST-APIs.
- **Die perfekte Senior-Antwort**:
  > „IDOR steht für **Insecure Direct Object Reference**. Es passiert, wenn ein Endpunkt wie `GET /api/v1/users/{userId}/subscriptions` zwar prüft, ob der Aufrufer *angemeldet* ist (`[Authorize]`), aber nicht prüft, ob die `{userId}` im URL-Pfad dem angemeldeten Benutzer gehört. Ein Angreifer könnte einfach die Zahl auf `43` ändern und die Daten eines anderen Nutzers sehen.
  > 
  > In Hermes haben wir das deklarativ über eine eigene ASP.NET Core Authorization Policy gelöst:
  > - Anforderungs-Klasse: `RouteUserMatchesClaimPolicy("userId")`
  > - Handler: `RouteUserMatchesClaimHandler`
  > 
  > Der Handler extrahiert die `userId` aus den `RouteValues` des Requests und gleicht sie mit dem `ClaimTypes.NameIdentifier` des authentifizierten ClaimsPrincipal ab. Stimmen sie nicht überein, schlägt die Autorisierung fehl (HTTP 403 Forbidden). Controller-Methoden müssen diese Prüfung nicht mehr manuell implementieren – es genügt `[Authorize(Policy = "RouteUserMatchesClaim")]`.“

---

## Kategorie F: Blazor WASM & Frontend-Architektur

### Frage 15: „Warum haben Sie im Blazor Frontend MVVM gewählt und keine Business-Logik in `@code` geschrieben?“

- **Warum diese Frage gestellt wird**: Frontend-Architektur, Testbarkeit und Trennung von Belangen (Separation of Concerns).
- **Die perfekte Senior-Antwort**:
  > „In vielen Blazor-Projekten verleitet die `@code`-Sektion dazu, `HttpClient`-Aufrufe, Exception-Handling, Filterlogik und UI-State direkt in die Razor-Komponente zu schreiben. Das macht Komponenten schwer wartbar und man kann sie nur über aufwendige UI-Tests testen.
  > 
  > In Hermes setzen wir auf **MVVM**:
  > - Die Razor-Komponente (`NewsSettingsPanel.razor`) ist eine reine View. Sie bindet Properties und Event-Callbacks (`@onclick="vm.ToggleActiveAsync"`).
  > - Die gesamte Logik (Pagination, Suchfilterung, API-Aufrufe, Toast-Meldungen) liegt im `NewsSettingsViewModel`.
  > - Das ViewModel benachrichtigt die View über ein Event (`public event Action? StateChanged`), woraufhin die View `StateHasChanged()` aufruft.
  > - **Riesiger Vorteil**: Wir können `NewsSettingsViewModel` mit ganz normalen C#-Unit-Tests testen, Mocks für den `HttpClient` injecten und jede Verzweigung testen, ohne je einen Browser starten zu müssen.“

---

## Kategorie G: Testing & Qualitätssicherung

### Frage 16: „Warum nutzen Sie Testcontainers und keine EF Core In-Memory Database für Integrationstests?“

- **Warum diese Frage gestellt wird**: Bewertet deinen Qualitätsanspruch an automatisiertes Testen.
- **Die perfekte Senior-Antwort**:
  > „Die EF Core In-Memory-Datenbank (`Microsoft.EntityFrameworkCore.InMemory`) ist trügerisch:
  > 1. Sie ist keine relationale Datenbank: Sie ignoriert Foreign-Key-Constraints, kaskadierendes Löschen und Transaktionen (`BeginTransactionAsync`).
  > 2. Sie unterstützt keine rohen SQL-Queries: Unsere Dapper-Queries (`IUserReadQueries`) stürzen auf In-Memory sofort ab.
  > 3. Sie validiert keine datenbankspezifischen Constraints wie unseren zusammengesetzten Unique Index `UX_notification_logs_slot_reservation`.
  > 
  > Mit **Testcontainers** starten wir im Testlauf automatisch einen echten **MySQL 8.4** Docker-Container über `MySqlApiFixture` (`IAsyncLifetime`). Wir lassen echte EF-Core-Migrationen laufen und testen exakt gegen die Engine, die auch in Produktion läuft. Ein Test, der hier grün ist, funktioniert garantiert auch in Staging und Production.“

---

## 💡 Fragen, die DU dem Interviewer stellen kannst (Reverse Interviewing)

Wenn der Interviewer am Ende fragt: *„Haben Sie noch Fragen an uns?“*, hebst du dich mit diesen Fragen sofort von der Masse ab:

1. **Zur Architektur**: *„Wie handhaben Sie in Ihrer aktuellen Architektur das Thema Konsistenz zwischen Datenbank und Message Brokern – setzen Sie auch auf das Outbox Pattern oder nutzen Sie Frameworks wie MassTransit / Wolverine?“*
2. **Zu CI/CD & Governance**: *„Nutzen Sie in Ihren Pipelines automatische Architektur-Guardrails wie NetArchTest oder ArchUnit, um Schichtgrenzen zu erzwingen, oder wie halten Sie die Codebase bei wachsendem Team sauber?“*
3. **Zum Distributed Systems Design**: *„Wie lösen Sie distributed Locking bei Hintergrund-Jobs – setzen Sie auf relationale Locks, Redis Redlock oder koordinieren Sie über Leader-Election via Kubernetes/Consul?“*
4. **Zur Teststrategie**: *„Wie hoch ist bei Ihnen der Anteil von echten Integrationstests mit Testcontainers im Vergleich zu Unit-Tests mit Mocks?“*
