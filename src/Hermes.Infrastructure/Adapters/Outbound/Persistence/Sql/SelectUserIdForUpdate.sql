/* The ID of the user, locked until the transaction ends. Parameter: userId. */
SELECT Id FROM users WHERE Id = @userId FOR UPDATE
