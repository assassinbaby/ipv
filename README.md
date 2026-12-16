# Final Station Part Verification

Fresh solution (backend core, step 1). See `docs/` for the requirements.

## Layout
- `src/FinalStation.Domain` – rules and records (no I/O)
- `src/FinalStation.Application` – use cases and interfaces
- `src/FinalStation.Infrastructure` – station folder search, SQLite database (EF Core), backup
- `tests/FinalStation.Tests` – xunit tests

## Build and test
    dotnet build FinalStation.slnx
    dotnet test  FinalStation.slnx

## Create the database migration (once, and after every model change)
    dotnet tool install --global dotnet-ef
    dotnet ef migrations add InitialCreate --project src/FinalStation.Infrastructure --output-dir Persistence/Migrations

The application will apply migrations at start-up (`Database.Migrate()`), added with the app shell.
