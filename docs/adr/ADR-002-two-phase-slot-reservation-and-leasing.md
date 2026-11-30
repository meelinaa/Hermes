# ADR-002: Two-Phase Slot Reservation, Leases, and Distributed Idempotency

## Status
**Accepted**

## Context
When scheduling recurring newsletter digests across multiple background worker replicas, race conditions could cause duplicate emails to be delivered to users if jobs are enqueued concurrently or re-attempted following transient network failures.

## Decision
We implemented a **Two-Phase Slot Reservation & Optimistic Leasing Protocol** backed by relational ACID constraints rather than distributed Redis locks:
1. **Slot Reservation**: The `notification_logs` table enforces a composite unique database index `UX_notification_logs_slot_reservation` over `(UserId, NewsId, Channel, ScheduledSlotUtc)`.
2. **Atomic Lease Granting**: When a worker processes a scheduled digest, it attempts to atomically insert a reservation record in `Pending` state (`TryReserveSlotAsync`). If the slot already exists (duplicate key), the job does nothing, unless the previous delivery has failed or stopped.
3. **Leases and Crashes**: A delivery reserves its slot for four minutes and always ends earlier, so there is no heartbeat. If the worker crashes, Hangfire starts the interrupted job again after five minutes. The job marks the stopped delivery as failed and tries it again. There are at most three attempts per slot, including those that crashed. A recurring job (*reaper*) also marks stopped deliveries as failed, e.g. if no job tries them again. It does not start any jobs.

## Consequences
- **Positive**:
  - Several jobs for the same slot send only one email, even at the same time, and without distributed two-phase commit overhead.
  - Relational auditability: `notification_logs` doubles as delivery log and concurrency barrier.
- **Negative**:
  - Requires database write operations on every digest schedule dispatch.
  - After a crash, an email is sent about five minutes late. It is sent twice if the worker crashes after the mail server has accepted it but before the result is saved.
