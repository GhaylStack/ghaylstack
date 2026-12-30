CREATE INDEX "IX_UserSessions_ExpiresAt" ON "identity"."UserSessions" USING btree ("ExpiresAt");
