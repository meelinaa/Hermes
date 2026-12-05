/* All newsletters of the user, locked until the transaction ends. Parameter: userId. */
SELECT * FROM news WHERE UserId = @userId FOR UPDATE
