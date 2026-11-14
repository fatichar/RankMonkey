# RankMonkey

Start a board, share one link, and everyone in the group sees where they rank. No account needed to join.

ASP.NET Core Razor Pages on .NET 10, EF Core with SQLite.

## Run

```bash
dotnet run --project src/RankMonkey.Web --launch-profile http
```

Then open http://localhost:5198. The database file is created and migrated on first start.

```bash
dotnet test
```

## Settings

Set these with `dotnet user-secrets` locally or environment variables in production. All are optional.

| Setting | Purpose |
|---|---|
| `Authentication:Google:ClientId`, `Authentication:Google:ClientSecret` | Turns on "Continue with Google". Register `/signin-google` as the redirect URI. Without these the app is guest-only. |
| `Admin:Key` | Turns on the stats page at `/stats?key=<key>`. |
| `ConnectionStrings:Default` | SQLite connection string. Defaults to `Data Source=rankmonkey.db`. |

## Layout

- `src/RankMonkey.Web/Domain`: the metric library, ranking rules and value parsing. No web or database dependencies.
- `src/RankMonkey.Web/Data`: entities, `AppDb` and migrations.
- `src/RankMonkey.Web/Pages`: home, create (`/new`), board (`/b/{slug}`), stats and privacy.
- `tests/RankMonkey.Tests`: ranking and parsing tests.

After changing an entity, add a migration:

```bash
dotnet ef migrations add <Name> --project src/RankMonkey.Web -o Data/Migrations
```
