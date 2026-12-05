/* The user, locked until the transaction ends. Parameter: userId. */
SELECT * FROM users WHERE Id = @userId FOR UPDATE
