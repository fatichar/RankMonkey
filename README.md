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

### Sample data

To see the app full of people, seed it (Development only; this deletes every group first):

```bash
dotnet run --project src/RankMonkey.Web --launch-profile http -- --seed
```

That creates 12 groups (an India → Maharashtra → Pune → Baner/Kothrud/Aundh tree, Mumbai and Bandra, a runners' club and two activism groups), 260 people and about 2,000 answers with some history. Then open http://localhost:5198/dev/as to switch this browser to any of them. A few personas are set up to show particular experiences: a group admin in the middle of the pack, a top athlete, someone near the bottom, an activist, a newcomer, and a first-time visitor opening an invite link. The "Dev: switch person" link in the footer gets you back there.

## Settings

Set these with `dotnet user-secrets` locally or environment variables in production. All are optional.

For local Google sign-in, set the Firebase values on `src/RankMonkey.Web` and run the `http` or `https` launch profile so ASP.NET Core loads the Development user secrets. If you use a custom Rider **.NET Project** configuration, set `ASPNETCORE_ENVIRONMENT=Development` in its environment variables. Add `localhost` to the Firebase project's authorized domains.

| Setting | Purpose |
|---|---|
| `Authentication:Firebase:ApiKey`, `Authentication:Firebase:AuthDomain`, `Authentication:Firebase:ProjectId` | Turns on Google sign-in through Firebase. Enable the Google provider in Firebase Authentication and add the site's hostname to Authorized domains. |
| `Authentication:Google:ClientId`, `Authentication:Google:ClientSecret` | Enables direct Google OAuth when Firebase is unconfigured. Register `/signin-google` as the redirect URI. |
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

A group can link to a **parent** group (a local running club can link to its regional league). The child's admin sets the link by pasting the parent's link; the parent lists the child once its admin approves (automatic when one person admins both). Members of the child are offered the nearest bigger group they haven't joined, and joining it (`/g/{slug}/join`) can bring their answers to matching library stats, only the ones they tick. Nobody is ever added to a group automatically.

Groups are link-only by default. An admin can **list** a group (when starting it, or later from the group page) so it appears on `/discover`. People can search by group name or the name of its parent group. The home page suggests bigger groups and other listed groups their fellow members are in, or popular groups for someone in none.

Group admins choose whether anyone who finds the group can join immediately or needs approval. Anyone can join immediately by default. When approval is required, the **Joining** section on the group page lets the admin approve or decline requests. Members keep their access when the admin changes the setting.

Share links carry the sharer's code (`?via=`), so the person who opens one sees who invited them. The stat page can also draw a 1080×1920 picture of your rank (`wwwroot/story.js`) for WhatsApp status or an Instagram story: phones get the share sheet, desktops a download.

## Install as an app

`manifest.webmanifest` and `sw.js` make the site installable. Signed-in visitors get an install prompt: on Chrome, Edge and Android it triggers the browser's installer; on iPhone Safari it explains Share → Add to Home Screen. Dismissing it hides it for 14 days. Installation needs HTTPS in production (localhost is exempt).

The service worker caches only the app shell and an offline page. Pages are always fetched from the network. Bump `VERSION` in `sw.js` when shell files change.

## Database

After changing an entity, add a migration:

```bash
dotnet ef migrations add <Name> --project src/RankMonkey.Web -o Data/Migrations
```

## Deployment

Pushes to `master` run **Build and Deploy to VPS**. The workflow runs the Release tests, checks the migration snapshot, and smoke-tests the published app against SQLite before deploying to rankmonkey.in.

The GitHub `Prod` environment is restricted to `master`. It stores the deployment SSH key and pinned VPS host key. The VPS restricts that SSH account to the installed copy of `deploy/rankmonkey-release.sh`, which backs up SQLite before restarting the service. The site's Nginx configuration serves a maintenance response until the release passes its health check. To change the release helper itself, install the reviewed script on the VPS as `/usr/local/sbin/rankmonkey-release`.

For the custom Firebase sign-in domain, include `deploy/rankmonkey-firebase-auth.conf` in the HTTPS server block and install it at `/etc/nginx/snippets/rankmonkey-firebase-auth.conf`. The Google OAuth web client used by Firebase must authorize `https://rankmonkey.in/__/auth/handler`, and Firebase Authentication must authorize `rankmonkey.in`. Once those checks pass, set `Authentication__Firebase__AuthDomain=rankmonkey.in` in the systemd service.
