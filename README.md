# RankMonkey

Start a group, pick the stats worth comparing, and share one link. Everyone sees where they rank. No account needed to join. Installable as a PWA.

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
- `src/RankMonkey.Web/Services`: the visitor (device cookie and sign-in), per-stat standings, and the stat picker.
- `src/RankMonkey.Web/Pages`: home, start a group (`/new`), group (`/g/{slug}`), add stats (`/g/{slug}/add`), stat (`/g/{slug}/s/{id}`), stats and privacy.
- `src/RankMonkey.Web/wwwroot`: theme (`site.css`), page script and install prompt (`site.js`), service worker (`sw.js`), manifest and icons.
- `tests/RankMonkey.Tests`: ranking, standings and parsing tests.

## Model

A **group** is a persistent set of **members** with one link. A group has **stats** (from the library, grouped by category, or custom); each member has at most one **answer** per stat, and each stat ranks the members who answered it. Every submitted value is also kept in `ValueHistory` for progress views later.

A group can link to a **parent** group (Baner Vegans → Pune Vegans → Maharashtra Vegans). The child's admin sets the link by pasting the parent's link; the parent lists the child once its admin approves (automatic when one person admins both). Members of the child are offered the nearest bigger group they haven't joined, and joining it (`/g/{slug}/join`) can bring their answers to matching library stats, only the ones they tick. Nobody is ever added to a group automatically.

Share links carry the sharer's code (`?via=`), so the person who opens one sees who invited them. The stat page can also draw a 1080×1920 picture of your rank (`wwwroot/story.js`) for WhatsApp status or an Instagram story: phones get the share sheet, desktops a download.

## Install as an app

`manifest.webmanifest` and `sw.js` make the site installable. Signed-in visitors get an install prompt: on Chrome, Edge and Android it triggers the browser's installer; on iPhone Safari it explains Share → Add to Home Screen. Dismissing it hides it for 14 days. Installation needs HTTPS in production (localhost is exempt).

The service worker caches only the app shell and an offline page. Pages are always fetched from the network. Bump `VERSION` in `sw.js` when shell files change.

## Database

After changing an entity, add a migration:

```bash
dotnet ef migrations add <Name> --project src/RankMonkey.Web -o Data/Migrations
```
