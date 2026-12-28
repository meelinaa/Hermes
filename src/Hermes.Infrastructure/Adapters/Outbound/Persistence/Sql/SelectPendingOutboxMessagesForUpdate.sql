/* The oldest messages that still have to be handled. Messages that another worker has locked are skipped.
   Parameters: createdUntilUtc, maxRetryCount, batchSize. */
SELECT * FROM outbox_messages
WHERE ProcessedAtUtc IS NULL AND CreatedAtUtc <= @createdUntilUtc AND RetryCount < @maxRetryCount
ORDER BY CreatedAtUtc
LIMIT @batchSize
FOR UPDATE SKIP LOCKED
