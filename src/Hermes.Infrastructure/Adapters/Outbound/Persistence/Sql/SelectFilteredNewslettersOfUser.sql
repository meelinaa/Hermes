/* The newsletters of the user that match the category and contain the search text in a keyword.
   Parameters: userId; category as JSON, e.g. "Technology" with the quotes, or NULL; keywordPattern for LIKE, or NULL.
   - CAST decodes the JSON. In the column, "ü" is stored as "\u00FC", for example.
   - JSON_SEARCH is case-sensitive, so both sides are lowercase. The search term uses the collation of JSON text, because
     other collations convert some letters differently, e.g. "ẞ".
   - JSON_VALID skips old rows with an empty value. Otherwise, a single one would make the whole query fail.
   - Do not use a subquery with JSON_TABLE here. EF wraps this SQL in another query, and MySQL 8.0 and 8.4 then evaluate
     JSON_TABLE only once instead of for each row, so matching rows are missing. */
SELECT *
FROM news
WHERE UserId = @userId
  AND (@category IS NULL OR JSON_CONTAINS(IF(JSON_VALID(Category), Category, '[]'), @category))
  AND (@keywordPattern IS NULL OR JSON_SEARCH(
    LOWER(CAST(IF(JSON_VALID(Keywords), Keywords, '[]') AS JSON)),
    'one',
    LOWER(CONVERT(@keywordPattern USING utf8mb4) COLLATE utf8mb4_bin),
    '!',
    '$[*]') IS NOT NULL)
