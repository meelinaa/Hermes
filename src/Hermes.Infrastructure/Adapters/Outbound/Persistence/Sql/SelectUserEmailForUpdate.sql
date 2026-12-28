/* The address of the user, locked until the transaction ends. Parameter: userId. */
SELECT Email FROM users WHERE Id = @userId FOR UPDATE
