/* The newsletters of verified users without a time zone that have no planned slot yet and are due on this weekday at
   this time. Parameters: weekday, e.g. "Monday", and time, e.g. "08:30:00", like in the JSON of the columns. */
SELECT n.Id AS Id, n.UserId AS UserId
FROM news n
INNER JOIN users u ON u.Id = n.UserId AND u.IsEmailVerified = 1 AND u.TimeZoneId IS NULL
WHERE n.Id > 0 AND n.UserId > 0
  AND n.IsEnabled = 1
  AND n.NextDigestSlotUtc IS NULL
  AND JSON_SEARCH(
    IF(
      n.SendOnWeekdays IS NOT NULL
      AND CHAR_LENGTH(TRIM(n.SendOnWeekdays)) > 0
      AND JSON_VALID(n.SendOnWeekdays),
      n.SendOnWeekdays,
      '[]'),
      'one',
      @weekday,
      NULL,
      '$[*]') IS NOT NULL
  AND JSON_SEARCH(
    IF(
      n.SendAtTimes IS NOT NULL
      AND CHAR_LENGTH(TRIM(n.SendAtTimes)) > 0
      AND JSON_VALID(n.SendAtTimes),
      n.SendAtTimes,
      '[]'),
      'one',
      @time,
      NULL,
      '$[*]') IS NOT NULL
ORDER BY n.Id
