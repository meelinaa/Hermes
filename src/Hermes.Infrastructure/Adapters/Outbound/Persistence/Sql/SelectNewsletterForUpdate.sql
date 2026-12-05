/* A newsletter of the user, locked until the transaction ends. Parameters: newsletterId, userId. */
SELECT * FROM news WHERE Id = @newsletterId AND UserId = @userId FOR UPDATE
