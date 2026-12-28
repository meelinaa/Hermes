/* Creates the counter of a scope for a day, unless it exists. Parameters: day, scope. */
INSERT IGNORE INTO news_api_usage (Day, Scope, Requests) VALUES (@day, @scope, 0)
