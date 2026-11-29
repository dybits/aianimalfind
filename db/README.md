# Database package

Everything needed to read, create and fill the AIAnimalFind databases.

| Path | What it is |
|---|---|
| [data-dictionary.md](data-dictionary.md) | Data dictionary: every table and column, keys, indexes, check constraints, code values. Also the logical schema (ER diagrams), the normalisation notes, personal data and its masking, the views, the trigger and the access roles. |
| [ddl/auth.sql](ddl/auth.sql) | Schema script of the `auth` database (accounts, roles, sessions; 2 views, masked e-mail columns). |
| [ddl/main.sql](ddl/main.sql) | Schema script of the `main` database (listings, reports, moderation, contact requests; 4 views, the audit-trail trigger, masked columns). |
| [seed/auth-seed.sql](seed/auth-seed.sql) | Test accounts: two owners, a finder, a moderator, an admin and one unverified account. |
| [seed/main-seed.sql](seed/main-seed.sql) | Test listings in Vilnius with photos (metadata), reports, moderation actions and contact requests. |
| [security/auth-roles.sql](security/auth-roles.sql), [security/main-roles.sql](security/main-roles.sql) | Access roles: service (data only), migrator (structure), reporting (read-only, no personal data). |
| [security/verify-auth-roles.sql](security/verify-auth-roles.sql), [security/verify-main-roles.sql](security/verify-main-roles.sql) | Checks that each role can do what it should and nothing more. |
| [security/add-local-user.sql](security/add-local-user.sql) | Creates a local SQL login and puts it into one role. |
| [security/add-azure-identity.sql](security/add-azure-identity.sql) | Azure SQL: puts a managed identity into one role (no password). |
| [security/add-migrator.sql](security/add-migrator.sql), [security/verify-migrator.sql](security/verify-migrator.sql) | Azure SQL (FEAT-024): add the CD migration identity (`db_ddladmin`, `db_datareader`, `db_datawriter`; `UNMASK` + `ALTER ANY MASK` in `auth` and `main` only) and check it. Run by the human as Entra admin in `auth`, `main` and `ai` before the first CD run and only after the identity's credential and lock exist; the pipeline never runs them. |
| [ddl/ai.sql](ddl/ai.sql) | Schema script of the `ai` database of the AiAnalysis service (traits, embeddings in a `vector(1536)` column, usage counters). Needs Azure SQL or SQL Server 2025; see "The ai database". |
| [generate-ddl.ps1](generate-ddl.ps1) | Regenerates the three schema scripts from the migrations. |

The source of truth for the schema is the EF Core migrations:

- `src/Services/Auth/Auth.Infrastructure/Persistence/Migrations` (8 migrations)
- `src/Services/Main/Main.Infrastructure/Persistence/Migrations` (11 migrations)
- `src/Services/AiAnalysis/AiAnalysis.Infrastructure/Persistence/Migrations` (5 migrations)

The scripts in `ddl/` are generated from them and are never edited by hand.

## Create the databases locally

SQL Server LocalDB and `sqlcmd` are enough; no Azure access is needed.

```
sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "CREATE DATABASE aaf_auth; CREATE DATABASE aaf_main;"
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_auth -i db/ddl/auth.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_main -i db/ddl/main.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_auth -i db/seed/auth-seed.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_main -i db/seed/main-seed.sql
```

`-I` turns on `QUOTED_IDENTIFIER`, which the filtered indexes require. `-b` stops at the first error.

## Access roles

The service does not connect as an administrator. After the schema and seed scripts (the checks of the masks need
data), create the roles, check them and add a login for the service:

```
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_auth -i db/security/auth-roles.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_main -i db/security/main-roles.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_auth -i db/security/verify-auth-roles.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_main -i db/security/verify-main-roles.sql
sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_main -i db/security/add-local-user.sql -v Login="aaf_main_app" Role="main_app" Password="<your password>"
```

The verify scripts print one line per check with PASS or FAIL and leave the database unchanged. The password of
a local login is given on the command line and is never stored in the repository. In Azure SQL the services use
managed identities, so there is no password at all (`add-azure-identity.sql`). The roles and what each may do are
described in the data dictionary, section "Access roles".

## Views, trigger and masking

They are part of the schema scripts, because they are created by migrations like the tables:

- six reporting views (`main.vw_PublicListings`, `main.vw_OpenReports`, `main.vw_ReportHandlingByMonth`,
  `main.vw_ContactRequestOutcomes`, `auth.vw_UserDirectory`, `auth.vw_AccountDeletions`);
- the trigger `main.TR_ModerationActions_AppendOnly`, which keeps the moderation audit trail append-only;
- dynamic data masking on the e-mail columns and the microchip number.

Quick look after loading the test data:

```
sqlcmd -S "(localdb)\MSSQLLocalDB" -d aaf_main -Q "SELECT * FROM main.vw_OpenReports; SELECT * FROM main.vw_ReportHandlingByMonth;"
sqlcmd -S "(localdb)\MSSQLLocalDB" -d aaf_main -Q "DELETE FROM main.ModerationActions;"
```

The second command is refused by the trigger. Each object is described in the data dictionary.

## The ai database

The third service, AiAnalysis, has its own database `ai`. Its script `ddl/ai.sql` is generated the same way, but it
uses the native `vector` type, which SQL Server LocalDB 2019 does not have, so it was not run locally: it needs
Azure SQL Database or SQL Server 2025. The data dictionary, the seed scripts and the access roles in this package
cover `auth` and `main` only.

## Reference data

- **Roles** (`auth.Roles`: User, Moderator, Admin) are inserted by `ddl/auth.sql` with fixed ids, because they
  belong to the schema: every environment must have exactly these three rows.
- **Code lists** (listing type, species, status, report reason and so on) are `tinyint` codes guarded by check
  constraints, not tables. Their values are documented in the data dictionary.

## Test data

The seed scripts are for local databases only and stop with an error on Azure SQL, because the test accounts use
a published test password (written in `seed/auth-seed.sql`). Both scripts use fixed ids and can be run again:
they delete their own rows and insert them anew. They do not touch other rows. To remove its two audit rows,
`main-seed.sql` switches the append-only trigger off and on again inside its transaction.

The same account ids are used in both databases, so the listings in `main` belong to the accounts in `auth`.

## Regenerate the schema scripts

After a new migration:

```
pwsh db/generate-ddl.ps1
```

The script calls `dotnet ef migrations script` for the three services and puts every statement into its own batch.
It needs no database connection.
