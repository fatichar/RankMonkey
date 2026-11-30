# RankMonkey geographic rankings and group following

**Proposal for review**

People should be counted in the rankings of every bigger group above them, without joining those groups. A group should appear in My Groups and the feed only when they choose **Follow**. If you live in Pune and publish your plank time, it counts in Pune, Maharashtra and India. You save it once. Maharashtra and India appear in My Groups only if you follow them.

Today, RankMonkey ties counting and following together. A parent group ranks only the people who took the extra step to join it, so the Maharashtra ranking depends on who bothered. Publishing a value to several groups means ticking each destination. [Current group model](../README.md#model) · [Current stat update flow](../src/RankMonkey.Web/Pages/Stat.cshtml.cs#L113)

## The main idea: separate counting from following

| | **Counted in** (automatic) | **Following** (your choice) |
|---|---|---|
| What it means | Your value appears in that group's ranking | The group shows in My Groups and your feed |
| How you get it | Your home city, plus approved parent links above groups you joined | You tap Join or Follow |
| Stored as | Worked out when a page asks, with no extra rows | `Member`, as today |

My Groups and the feed read only "Following". Rankings read "Counted in". Being counted needs no clicks. Following always needs one.

## Two kinds of groups

- **Place groups** are built into the app. There is exactly one per place, arranged as City → State → Country (Pune → Maharashtra → India). Nobody creates them, so there's no "Pune #2" and no copies to choose between.
- **Community groups** (employer, interest, club) are user-created and people join them, exactly as today. Anyone can join as many as they like, including "Mumbai Runners" when they live in Pune. That's an interest, not their location.

**Location is a profile property.** Each signed-in user has one home city. They pick their country, then state, then city, or use their current location to fill those in. The state and country are worked out from the city. That one setting puts a person into exactly one place chain, so nobody is counted in two cities.

## Save once per person

Today the same plank time is stored once per group, so publishing takes clicks. Instead, keep **one value per person for each library stat** (person, library key, value, updated time):

- Library stats such as plank time or steps read from this shared value. Updating it once updates every ranking that uses it.
- Custom stats, such as "time for our group's puzzle", keep per-group answers and never count beyond their group.
- To match, a stat must use the same library key, kind and unit. That's the rule the "also update" check uses today. [Metric library](../src/RankMonkey.Web/Domain/MetricLibrary.cs#L64)
- Every submitted value is still kept in the value history.

## How a parent ranking is built

The Maharashtra ranking for plank time includes:

- everyone whose home city is in Maharashtra and who has a plank value, **plus**
- for community hierarchies, the answers from approved child groups, following parent links down every level.

Each person counts **once**, using their latest value, and is identified by their signed-in account. Guests who haven't signed in count in the community groups they joined but not in place rankings. Place rankings need sign-in, which also makes them harder to game. Show how many people answered ("840 people answered") so the rank shows how many took part.

## Location as a filter, not more sub-groups

When location is a property of the person, groups like "Baner Vegans → Pune Vegans → Maharashtra Vegans" aren't needed just for geography. A single "Vegans" group gets a **Pune / Maharashtra / India / Everyone** filter on its leaderboards. Parent links then go back to describing organisations (team → department → company, or club → league), and the same counting applies to them. This avoids a large tree of near-empty city copies of every interest group. [Current parent links](../src/RankMonkey.Web/Services/GroupLinks.cs)

## Privacy

- **Counting and showing your name are separate.** By default, people who don't follow a group appear there anonymously ("Member from Pune"). They still count towards the total and the rank, and they can see their own exact rank. Following the group, or turning on a profile setting ("Show my name on city and state boards"), shows the nickname.
- **Invite from an anonymous row.** Each "Member from Pune" row has a small **Invite** button for people who follow the group. Tapping it sends that person an in-app invitation to follow, without revealing who they are to the person who invited them. See [Inviting anonymous members](#inviting-anonymous-members).
- A value entered in a private or approval-only group never reveals that group. Rankings show the place, not where the value came from.
- When someone saves a value, show "Counts towards Pune, Maharashtra and India rankings", with a way to opt out. The privacy page needs updating to match. [Current privacy wording](../src/RankMonkey.Web/Pages/Privacy.cshtml#L18)

## Stopping people from city-hopping

Once location affects ranks, people may move to an easier city. To prevent that:

- people can change their home city at most once every 30 days;
- a change applies from then on, not to past rankings;
- city rankings need sign-in.

## When to suggest following a parent

People don't follow groups they're only counted in. If someone ranks in the **top 10% of at least 20 answers** there, show one dismissible card on the result screen after a save:

> **You're 7th of 840 for plank time in Maharashtra.** [View ranking] [Follow]

Show one suggestion at a time, and once it's dismissed, don't show it again for that group. Following takes one tap because their result already counts. This replaces today's suggestion to join the nearest parent group, which asks before people have any reason to say yes.

## Inviting anonymous members

The **Invite** button on an anonymous row turns a ranking into a way to grow the group, without exposing the person on that row.

- **Who sees the button:** only people who follow the group, and only on rows of people who are counted there but don't follow it.
- **What the invited person sees:** an invitation the next time they open the app: "Asha from Maharashtra Vegans invited you. You're 7th of 840 for plank time there." It offers [Follow] and [Not now]. The inviter's nickname is shown. The invited person's identity is never shown to the inviter, who sees only "Invitation sent".
- **Protection against spam:**
  - a person receives at most one invitation per group, whoever sends it;
  - after "Not now", that group can't invite them again for 90 days;
  - a profile setting turns off invitations entirely;
  - each person can send a limited number of invitations per day.
- **Counted with sharing:** an invitation that leads to a follow is credited to the inviter, as share links are today through `?via=`.
- **Delivery:** RankMonkey has no notifications yet. Start with a card on the home page and the result screen, which is where the follow nudge already appears. Add push notifications later through the installed app.

## Rollout

1. **Shared values and counting through parent links.** Fill each person's shared value from their latest answer for each library stat. Remove the "also update" tick boxes, count approved child groups in parent rankings, and add the nudge and the Invite button on anonymous rows. Nobody's My Groups changes.
2. **Home city and place groups.** Ask for a city the first time someone sees a place ranking or saves a library stat after signing in. Use a worldwide country, state and city list from the start, so launching outside India needs no data changes.
3. **Location filter on community groups.**

## Decisions needed

- **Anonymous by default, or named by default** on boards people don't follow? Recommended: anonymous.
- **Where the city list comes from:** decided. Use the worldwide Countries States Cities Database (ODbL), as VeganAdda does, so a global launch needs no data changes.
- **Existing user-made groups called "Pune" and the like:** leave them as community groups, or let their admin link them to the built-in place group? Recommended: leave them for now.
