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

That creates 12 groups (an India → Maharashtra → Pune → Baner/Kothrud/Aundh tree, Mumbai and Bandra, a runners' club and two activism groups), 260 people, most of them signed in with a home city and saved numbers, and about 2,000 answers with some history. Then open http://localhost:5198/dev/as to switch this browser to any of them. A few personas are set up to show particular experiences: a group admin in the middle of the pack, a top athlete, someone near the bottom, an activist, a newcomer who is counted in Pune but follows only Aundh (and has an invitation waiting), a top plank holder who sees the follow suggestion, and a first-time visitor opening an invite link. Seeded people with accounts are signed in when you switch to them. The "Dev: switch person" link in the footer gets you back there.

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
- `src/RankMonkey.Web/Services`: the visitor (device cookie and sign-in), `Boards` (SQL ranking for groups, parent rollups and places), shared values, places and home city, invitations, the follow suggestion, per-stat standings, and the stat picker.
- `src/RankMonkey.Web/Pages`: home, start a group (`/new`), group (`/g/{slug}`), add stats (`/g/{slug}/add`), stat (`/g/{slug}/s/{id}`), places (`/place/{slug}`), profile, stats and privacy.
- `src/RankMonkey.Web/wwwroot`: theme (`site.css`), page script and install prompt (`site.js`), service worker (`sw.js`), manifest and icons.
- `tests/RankMonkey.Tests`: ranking, standings and parsing tests.

## Model

A **group** is a persistent set of **members** with one link. A group has **stats** (from the library, grouped by category, or custom). Each stat ranks the people **counted** in the group. Every submitted value is also kept in history for progress views later.

**Counting and following are separate.** Rankings read "counted in"; My Groups and the home page read only "following", which is a `Member` row and always takes one tap. Nobody is ever added to My Groups automatically.

**One saved number per person.** A signed-in person has one value per library stat (`PersonValue`, keyed by account), used by every ranking that uses that stat. Saving it once updates all of them, and each submitted value is kept in `PersonValueHistory`. A stat matches on the same library key, kind and unit. Custom stats and guests (not signed in) keep per-group answers (`Answer`) that never count beyond their own group. The migration filled each person's shared value from their latest answer per library stat; signing in does the same for what a guest answered.

**Parent links** let a local group say it is part of a bigger one (a running club in a regional league). The child's admin sets the link by pasting the parent's link; the parent lists the child once its admin approves (automatic when one person admins both). A parent's ranking counts its followers plus the signed-in people in every approved child group, down all levels, each person once with their latest value ("840 people answered"). Guests count only in the groups they joined. Rankings are computed in SQL (counts, the viewer's rank and the top 50 rows), never by loading a whole tree.

**Privacy of counting.** People counted in a group they don't follow show as "Member from Pune" (or "Member"), never with a child group's name. Following the group, or the profile setting "Show my name", shows their nickname. A person always sees their own exact rank.

**Follow suggestion.** On the result screen, one dismissible card suggests following a bigger group or place where the person is in the top 10% of at least 20 answers. Dismissal is stored per target.

**Invitations.** A follower sees an Invite button on anonymous rows. It sends the counted person an in-app invitation (a card on the home page and the result screen) showing the inviter's name and their own rank; the inviter never learns who it was. At most one invitation per person per group, 90 days of quiet after "Not now", a profile switch to turn invitations off, and 10 invitations a day per sender. A follow from an invitation is credited to the inviter through their share code, like `?via=`.

**Places.** Built-in places (City → State → Country, one per place) are not groups and cannot be created. They come from a worldwide country, state and city list in `wwwroot/data/locations` (ODbL; see the README there), and a place gets a row the first time someone picks a city in it. Each signed-in person has one **home city**, chosen on the Profile page or when first asked after a save: they pick a country, then a state, then a city, or tap "Use my current location", which asks the browser for a position and looks the place up with BigDataCloud from the browser. The server checks every choice against the list. It can change at most once every 30 days. Place rankings (`/place/{slug}`) need sign-in and count each person with a home city inside the place once, unless they opted out. After saving, the result screen says "Counts towards Pune, Maharashtra and India rankings" with an opt-out. Places can be followed and then appear in My Groups. Existing user-made groups called "Pune" stay ordinary community groups.

**Location filter.** A group's leaderboard can be filtered to the viewer's city, state or country (or Everyone), so interest groups don't need a copy per city.

Groups are link-only by default. An admin can **list** a group (when starting it, or later from the group page) so it appears on `/discover`. People can search by group name or the name of its parent group. The home page suggests bigger groups and other listed groups their fellow members are in, or popular groups for someone in none.

A group can also be **limited to a place** (a city, a state or a whole country) when it is created. Only signed-in people whose home city is inside it can join, follow it or be invited to it; the admin can always take part, and members who later move away stay members. The group page says "For people who live in Pune".

Group admins choose whether anyone who finds the group can join immediately or needs approval. Anyone can join immediately by default. When approval is required, the **Joining** section on the group page lets the admin approve or decline requests. Members keep their access when the admin changes the setting.

**Profile photo.** A signed-in person can add a photo on the Profile page. The browser shrinks it to 1024 px JPEG before upload (the server accepts JPEG, PNG or WebP up to 2 MB, checked by content, and keeps it in the `UserPhotos` table, served at `/photo/{key}` with a new random key per upload). They tap the part of the photo to keep in the middle of the circle (arrow keys work too, and "Centre photo" resets it). It is saved as `PhotoX`/`PhotoY` and applied as `object-position` wherever the photo is shown in a circle: the profile, invitations and the "invited you" cards, and the pictures below.

Share links carry the sharer's code (`?via=`), so the person who opens one sees who invited them. The stat page can also draw a 1080×1920 picture of your rank (`wwwroot/story.js`) for WhatsApp status or an Instagram story: phones get the share sheet, desktops a download. It carries the sharer's photo in a circle. The group page can draw a similar picture for inviting people: the inviter's photo and name, the group, and a compact list of where they stand in each of the group's stats (`wwwroot/story.js`, built in `GroupModel.BuildInviteCard`).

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
