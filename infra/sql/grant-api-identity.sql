-- Grants the API's user-assigned managed identity access to the application database.
-- Run once against the jmacdb database as the Microsoft Entra SQL administrator, replacing
-- <api-identity-name> with the apiIdentityName deployment output (e.g. id-jmac-prod-api).
-- Schema changes are applied by the migration pipeline identity, not by the API.

CREATE USER [<api-identity-name>] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [<api-identity-name>];
ALTER ROLE db_datawriter ADD MEMBER [<api-identity-name>];
GRANT EXECUTE TO [<api-identity-name>];
