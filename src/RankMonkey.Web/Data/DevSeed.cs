using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Data;

/// <summary>
/// Development-only sample data: a few hundred people across a tree of vegan groups
/// (India → Maharashtra → Pune → Baner…), clubs and activism groups, with answers that
/// hang together (fit people rank well on fitness stats everywhere) and some history.
/// Most people are signed in (account id "dev-" + device id) with a home city and saved numbers, so
/// the place rankings, parent-group counting, follow suggestions and invitations all have something to show.
/// Run with: dotnet run --project src/RankMonkey.Web -- --seed
/// </summary>
public static class DevSeed
{
    public record Persona(string Name, string DeviceId, string About, string? StartAt = null);

    /// <summary>People worth looking through the eyes of. /dev/as lists them.</summary>
    public static readonly IReadOnlyList<Persona> Personas =
    [
        new("Pravin Chaudhary", Dev(1), "Runs Pune Vegans and Baner Vegans. Middle of the pack on most stats. Not yet in India Vegans."),
        new("Ananya Kulkarni", Dev(2), "Tops most fitness stats. In Baner, Pune, Maharashtra, India and the runners' club."),
        new("Rohit Deshmukh", Dev(3), "New to fitness and near the bottom of most rankings. What does it feel like to rank low?"),
        new("Meera Iyer", Dev(4), "Leads on activism. Runs Animal Save Pune; in Tarana India and Pune Vegans."),
        new("Kabir Shah", Dev(5), "Mumbai. Runs Bandra Vegans; in Mumbai, Maharashtra and India."),
        new("Sneha Joshi", Dev(6), "Joined Aundh Vegans yesterday with one plank answer. Counted in Pune, Maharashtra and India without following them; has an invitation from Ananya waiting."),
        new("A new visitor", Dev(7), "Never been here. Opens Pravin's invite link to Baner Vegans' plank stat.", "invite"),
        new("Tanvi Gokhale", Dev(8), "Tops the plank in Pune but only follows Baner Vegans. Counted in Pune, Maharashtra and India, so the follow suggestion shows."),
    ];

    private static string Dev(int n) => $"de{n:D30}";

    /// <summary>The account id of a seeded person who is signed in. Guests have no account.</summary>
    public static string UserIdFor(string device) => $"dev-{device}";

    private record Person(string Name, string City, string DeviceId, double Fit, double Act, bool Signed = true);

    private record GroupSpec(
        string Name, string? Parent, int DaysAgo, string[] Stats, Func<Person, double> Pick, int Size,
        string? Owner = null, bool PendingParent = false, (string Key, int DaysAgo)[]? AddedLater = null,
        (string Name, string Unit, Direction Dir, double Mean, double Sd, double Max)[]? Custom = null);

    public static async Task Run(AppDb db, LocationData locations)
    {
        var rng = new Random(2026);
        var now = DateTime.UtcNow;

        await db.Invitations.ExecuteDeleteAsync();
        await db.NudgeDismissals.ExecuteDeleteAsync();
        await db.PlaceFollows.ExecuteDeleteAsync();
        await db.PersonValueHistory.ExecuteDeleteAsync();
        await db.PersonValues.ExecuteDeleteAsync();
        await db.Users.Where(u => u.Id.StartsWith("dev-")).ExecuteDeleteAsync();
        await db.Events.ExecuteDeleteAsync();
        await db.ValueHistory.ExecuteDeleteAsync();
        await db.Answers.ExecuteDeleteAsync();
        await db.Members.ExecuteDeleteAsync();
        await db.Stats.ExecuteDeleteAsync();
        await db.Groups.ExecuteUpdateAsync(s => s.SetProperty(g => g.ParentGroupId, (int?)null));
        await db.Groups.ExecuteDeleteAsync();

        var people = MakePeople(rng);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());

        // Personas: fixed traits.
        var personaTraits = new Dictionary<string, (string City, double Fit, double Act)>
        {
            [Dev(1)] = ("Pune", 0.55, 0.4), [Dev(2)] = ("Pune", 2.2, 0.1), [Dev(3)] = ("Pune", -1.7, -0.4),
            [Dev(4)] = ("Pune", -0.2, 2.3), [Dev(5)] = ("Mumbai", 0.6, 0.4), [Dev(6)] = ("Pune", 0.0, 0.0),
            [Dev(8)] = ("Pune", 2.4, 0.0),
        };
        foreach (var p in Personas.Where(p => personaTraits.ContainsKey(p.DeviceId)))
        {
            var t = personaTraits[p.DeviceId];
            people.Insert(0, new Person(p.Name, t.City, p.DeviceId, t.Fit, t.Act));
        }

        // Who is forced into which group (personas), and who isn't.
        var forced = new Dictionary<string, string[]>
        {
            ["Pune Vegans"] = [Dev(1), Dev(2), Dev(3), Dev(4)],
            ["Baner Vegans"] = [Dev(1), Dev(2), Dev(8)],
            ["Kothrud Vegans"] = [Dev(3)],
            ["Aundh Vegans"] = [Dev(6)],
            ["Maharashtra Vegans"] = [Dev(1), Dev(2), Dev(5)],
            ["India Vegans"] = [Dev(2), Dev(4), Dev(5)],
            ["Mumbai Vegans"] = [Dev(5)],
            ["Bandra Vegans"] = [Dev(5)],
            ["Pune Vegan Runners"] = [Dev(1), Dev(2)],
            ["Animal Save Pune"] = [Dev(4)],
            ["Tarana India"] = [Dev(4)],
        };
        var excluded = new Dictionary<string, string[]>
        {
            ["India Vegans"] = [Dev(1), Dev(3), Dev(6)],
            ["Maharashtra Vegans"] = [Dev(3), Dev(4), Dev(6)],
        };
        string[] allPersonaDevices = Personas.Select(p => p.DeviceId).ToArray();

        var pune = new[] { "Pune" };
        var specs = new GroupSpec[]
        {
            new("India Vegans", null, 90, ["plank", "pushups", "yearsvegan", "helped", "outreach"],
                p => 0.55, 170),
            new("Maharashtra Vegans", "India Vegans", 75, ["plank", "pushups", "run5k", "yearsvegan", "helped"],
                p => p.City is "Pune" or "Mumbai" ? 0.65 : 0, 120),
            new("Pune Vegans", "Maharashtra Vegans", 60,
                ["pushups", "plank", "run5k", "steps", "yearsvegan", "restaurants", "proteinq", "outreach", "conversations", "volunteer"],
                p => p.City == "Pune" ? 0.85 : 0, 95, Owner: Dev(1), AddedLater: [("pullups", 4)]),
            new("Baner Vegans", "Pune Vegans", 45, ["pushups", "plank", "squats", "steps", "dishes", "chai", "outreach"],
                p => p.City == "Pune" ? 0.25 : 0, 24, Owner: Dev(1), AddedLater: [("longestrun", 2)]),
            new("Kothrud Vegans", "Pune Vegans", 40, ["plank", "pushups", "yearsvegan", "restaurants"],
                p => p.City == "Pune" ? 0.2 : 0, 19),
            new("Aundh Vegans", "Pune Vegans", 20, ["plank", "steps", "dishes"],
                p => p.City == "Pune" ? 0.15 : 0, 12),
            new("Hinjewadi Office Vegans", "Pune Vegans", 12, ["steps", "chai", "dishes", "pushups"],
                p => p.City == "Pune" ? 0.15 : 0, 15, PendingParent: true),
            new("Mumbai Vegans", "Maharashtra Vegans", 55, ["plank", "pushups", "run5k", "yearsvegan", "outreach"],
                p => p.City == "Mumbai" ? 0.85 : 0, 45),
            new("Bandra Vegans", "Mumbai Vegans", 30, ["plank", "pushups", "steps", "restaurants"],
                p => p.City == "Mumbai" ? 0.3 : 0, 15, Owner: Dev(5)),
            new("Pune Vegan Runners", null, 50, ["run5k", "longestrun", "workouts", "steps"],
                p => p.City == "Pune" ? 0.15 + 0.25 * Math.Max(0, p.Fit) : 0, 32,
                Custom: [("Marathons finished", "marathons", Direction.HigherIsBetter, 2, 2.5, 40)]),
            new("Animal Save Pune", null, 70, ["outreach", "conversations", "volunteer", "helped"],
                p => p.City == "Pune" ? 0.1 + 0.3 * Math.Max(0, p.Act) : 0, 28, Owner: Dev(4),
                Custom: [("Vigils attended this year", "vigils", Direction.HigherIsBetter, 6, 6, 120)]),
            new("Tarana India", null, 85, ["outreach", "helped", "conversations", "volunteer"],
                p => 0.08 + 0.25 * Math.Max(0, p.Act), 48),
        };

        // Each person's underlying value per library stat, so they're consistent across groups.
        var baseValue = new Dictionary<(string Device, string Key), double>();
        double ValueFor(Person p, MetricDef def)
        {
            if (baseValue.TryGetValue((p.DeviceId, def.Key), out var v)) return v;
            // Personas stay close to their described traits; everyone else varies more.
            var noise = allPersonaDevices.Contains(p.DeviceId) ? 0.2 : 0.75;
            v = Draw(def, p, Gauss, noise);
            baseValue[(p.DeviceId, def.Key)] = v;
            return v;
        }

        // Accounts: everyone but the new visitor and a third of the crowd, each with a home city.
        // Home cities come from the worldwide location list, like a real person's choice.
        (string City, string State)[] seedCities = [("Pune", "MH"), ("Mumbai", "MH"), ("Nagpur", "MH"), ("Bengaluru", "KA"), ("Delhi", "DL"), ("Panaji", "GA")];
        var cities = new Dictionary<string, int>();
        foreach (var (city, state) in seedCities)
            cities[city.ToLowerInvariant()] = (await Places.Resolve(db, locations.Check("IN", state, city)!)).Id;
        foreach (var p in people.Where(p => p.Signed))
        {
            db.Users.Add(new User
            {
                Id = UserIdFor(p.DeviceId), Name = p.Name, CreatedAt = now.AddDays(-rng.Next(5, 80)),
                HomeCityId = cities[p.City.ToLowerInvariant()],
                // A few people have chosen to show their name on boards they don't follow.
                ShowNameOnPlaceBoards = !allPersonaDevices.Contains(p.DeviceId) && rng.NextDouble() < 0.1,
            });
        }
        await db.SaveChangesAsync();

        var groups = new Dictionary<string, Group>();
        var memberIndex = new List<(Group Group, Member Member, Person Person)>();

        foreach (var spec in specs)
        {
            var created = now.AddDays(-spec.DaysAgo).AddHours(-rng.Next(0, 20));
            var forcedIn = forced.GetValueOrDefault(spec.Name) ?? [];
            var forcedOut = excluded.GetValueOrDefault(spec.Name) ?? [];

            var chosen = people.Where(p => forcedIn.Contains(p.DeviceId)).ToList();
            var pool = people
                .Where(p => !forcedIn.Contains(p.DeviceId) && !forcedOut.Contains(p.DeviceId) && !allPersonaDevices.Contains(p.DeviceId))
                .Where(p => rng.NextDouble() < spec.Pick(p))
                .OrderBy(_ => rng.Next())
                .Take(Math.Max(0, spec.Size - chosen.Count));
            chosen.AddRange(pool);

            var ownerDevice = spec.Owner ?? chosen[rng.Next(chosen.Count)].DeviceId;
            var group = new Group
            {
                Slug = Visitor.NewCode(8),
                Name = spec.Name,
                OwnerDeviceId = ownerDevice,
                CreatedAt = created,
                // Most sample groups are listed; the office group stays link-only.
                IsPublic = spec.Name != "Hinjewadi Office Vegans",
            };

            var position = 0;
            foreach (var key in spec.Stats)
                group.Stats.Add(LibraryStat(key, position++, created));
            foreach (var (key, daysAgo) in spec.AddedLater ?? [])
                group.Stats.Add(LibraryStat(key, position++, now.AddDays(-daysAgo)));
            foreach (var c in spec.Custom ?? [])
                group.Stats.Add(new Stat
                {
                    Position = position++, Category = MetricLibrary.CustomCategory, Name = c.Name, Question = c.Name,
                    Kind = ValueKind.Whole, Unit = c.Unit, Direction = c.Dir, CreatedAt = created,
                });

            // The owner joins first, others over time (more early on).
            chosen = chosen.OrderBy(p => p.DeviceId == ownerDevice ? 0 : 1).ThenBy(_ => rng.Next()).ToList();
            var span = (now - created).TotalMinutes;
            for (var i = 0; i < chosen.Count; i++)
            {
                var p = chosen[i];
                var joined = i == 0 ? created.AddMinutes(5) : created.AddMinutes(span * Math.Pow(rng.NextDouble(), 1.8));
                if (p.DeviceId == Dev(6)) joined = now.AddDays(-1);
                var inviter = i > 0 && rng.NextDouble() < 0.6 ? group.Members[rng.Next(Math.Min(i, group.Members.Count))] : null;
                var member = new Member
                {
                    DeviceId = p.DeviceId,
                    UserId = p.Signed ? UserIdFor(p.DeviceId) : null,
                    Nickname = p.Name,
                    ShareCode = Visitor.NewCode(6),
                    Via = inviter?.ShareCode,
                    JoinedAt = joined,
                };
                group.Members.Add(member);
                memberIndex.Add((group, member, p));
            }

            db.Groups.Add(group);
            groups[spec.Name] = group;
        }
        await db.SaveChangesAsync();

        // Parent links.
        foreach (var spec in specs.Where(s => s.Parent is not null))
        {
            var g = groups[spec.Name];
            g.ParentGroupId = groups[spec.Parent!].Id;
            g.ParentApproved = !spec.PendingParent;
            g.ParentLinkedAt = g.CreatedAt.AddDays(1);
        }

        // Answers, with some history of improvement.
        var history = new List<ValueHistory>();
        var latestAnswer = new Dictionary<(string Device, string Key), DateTime>();
        foreach (var (group, member, person) in memberIndex)
        {
            foreach (var stat in group.Stats)
            {
                var start = stat.CreatedAt > member.JoinedAt ? stat.CreatedAt : member.JoinedAt;
                if (start > now) continue;

                double rate = person.DeviceId switch
                {
                    var d when d == Dev(6) => stat.LibraryKey == "plank" ? 1 : 0,
                    var d when allPersonaDevices.Contains(d) => 0.92,
                    _ => stat.Category == "Fitness" ? 0.55 + 0.12 * person.Fit : stat.Category == "Activism" ? 0.45 + 0.15 * person.Act : 0.55,
                };
                if (rng.NextDouble() > rate) continue;

                double value;
                if (stat.LibraryKey is { } key && MetricLibrary.Find(key) is { } def)
                {
                    value = ValueFor(person, def);
                }
                else
                {
                    var c = specs.SelectMany(s => s.Custom ?? []).First(x => x.Name == stat.Name);
                    var z = 0.6 * (group.Name.Contains("Run") ? person.Fit : person.Act) + 0.8 * Gauss();
                    value = Math.Round(Math.Clamp(c.Mean + c.Sd * z, 0, c.Max));
                }

                var answeredAt = start.AddMinutes((now - start).TotalMinutes * Math.Pow(rng.NextDouble(), 2.5) * 0.4 + 2);
                var answer = new Answer { StatId = stat.Id, Value = value, CreatedAt = answeredAt, UpdatedAt = answeredAt };

                // Some people have been improving: earlier, worse values.
                var improves = stat.Category == "Fitness" && stat.Direction != Direction.Neutral && rng.NextDouble() < 0.35;
                if (improves && stat.LibraryKey is { } k2 && MetricLibrary.Find(k2) is { } d2)
                {
                    var steps = rng.Next(1, 4);
                    var updated = answeredAt;
                    for (var s = steps; s >= 1; s--)
                    {
                        var worse = Worse(d2, value, s * (0.06 + 0.06 * rng.NextDouble()));
                        history.Add(new ValueHistory { MemberId = member.Id, StatId = stat.Id, Value = worse, At = updated });
                        updated = updated.AddDays(rng.Next(3, 12));
                        if (updated > now) { updated = now.AddHours(-rng.Next(1, 48)); break; }
                    }
                    answer.UpdatedAt = updated;
                }
                history.Add(new ValueHistory { MemberId = member.Id, StatId = stat.Id, Value = value, At = answer.UpdatedAt });
                member.Answers.Add(answer);
                if (person.Signed && stat.LibraryKey is { } answered)
                {
                    var k = (person.DeviceId, answered);
                    if (!latestAnswer.TryGetValue(k, out var seen) || seen < answer.UpdatedAt) latestAnswer[k] = answer.UpdatedAt;
                }
            }
        }
        db.ValueHistory.AddRange(history);

        // Signed-in people keep one saved number per library stat, shared by every ranking that uses it.
        foreach (var ((device, key), at) in latestAnswer)
        {
            var def = MetricLibrary.Find(key)!;
            var value = baseValue[(device, key)];
            db.PersonValues.Add(new PersonValue { UserId = UserIdFor(device), LibraryKey = key, Kind = def.Kind, Unit = def.Unit, Value = value, UpdatedAt = at });
            db.PersonValueHistory.Add(new PersonValueHistory { UserId = UserIdFor(device), LibraryKey = key, Value = value, At = at });
        }

        // Ananya follows Maharashtra; Kabir follows Mumbai. Nobody else follows a place.
        var placeIds = await db.Places.ToDictionaryAsync(p => p.Slug, p => p.Id);
        db.PlaceFollows.Add(new PlaceFollow { UserId = UserIdFor(Dev(2)), PlaceId = placeIds["maharashtra"], CreatedAt = now.AddDays(-3) });
        db.PlaceFollows.Add(new PlaceFollow { UserId = UserIdFor(Dev(5)), PlaceId = placeIds["mumbai"], CreatedAt = now.AddDays(-3) });

        // Sneha is counted in Pune Vegans through Aundh Vegans without following it. Ananya has invited her.
        var puneGroup = groups["Pune Vegans"];
        var ananya = memberIndex.First(m => m.Group == puneGroup && m.Person.DeviceId == Dev(2)).Member;
        db.Invitations.Add(new Invitation
        {
            GroupId = puneGroup.Id, StatId = puneGroup.Stats.First(x => x.LibraryKey == "plank").Id,
            ToUserId = UserIdFor(Dev(6)), FromDeviceId = Dev(2), FromUserId = UserIdFor(Dev(2)),
            FromNickname = ananya.Nickname, FromShareCode = ananya.ShareCode,
            CreatedAt = now.AddHours(-5), Status = InvitationStatus.Pending,
        });

        // A little analytics so /stats has something to show.
        foreach (var (group, member, _) in memberIndex)
        {
            db.Events.Add(new Event { Name = "open", GroupId = group.Id, DeviceId = member.DeviceId, Via = member.Via, At = member.JoinedAt.AddMinutes(-2) });
            if (rng.NextDouble() < 0.35)
                db.Events.Add(new Event { Name = "open", GroupId = group.Id, DeviceId = member.DeviceId, At = member.JoinedAt.AddDays(rng.Next(1, 10)) < now ? member.JoinedAt.AddDays(rng.Next(1, 10)) : now });
            if (rng.NextDouble() < 0.2)
                db.Events.Add(new Event { Name = rng.NextDouble() < 0.7 ? "share_whatsapp" : "share_status", GroupId = group.Id, DeviceId = member.DeviceId, At = member.JoinedAt.AddMinutes(10) });
            db.Events.Add(new Event { Name = "join", GroupId = group.Id, DeviceId = member.DeviceId, Via = member.Via, At = member.JoinedAt });
        }
        await db.SaveChangesAsync();
    }

    public static async Task<string?> StartUrl(AppDb db, Persona persona)
    {
        if (persona.StartAt != "invite") return null;
        var baner = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Name == "Baner Vegans");
        var plank = baner?.Stats.FirstOrDefault(s => s.LibraryKey == "plank");
        var code = await db.Members.Where(m => m.GroupId == baner!.Id && m.DeviceId == Dev(1)).Select(m => m.ShareCode).FirstOrDefaultAsync();
        return baner is null || plank is null ? null : $"/g/{baner.Slug}/s/{plank.Id}?via={code}";
    }

    private static Stat LibraryStat(string key, int position, DateTime created)
    {
        var def = MetricLibrary.Find(key)!;
        return new Stat
        {
            LibraryKey = def.Key, Category = def.Category, Name = def.Name, Question = def.Question,
            Kind = def.Kind, Unit = def.Unit, Direction = def.Direction, Position = position, CreatedAt = created,
        };
    }

    /// <summary>Typical value for a person: mean ± spread, nudged by how fit or active they are.</summary>
    private static double Draw(MetricDef def, Person p, Func<double> gauss, double noise)
    {
        var (mean, sd, min, max, trait) = def.Key switch
        {
            "pushups" => (25.0, 14.0, 0.0, 90.0, p.Fit),
            "squats" => (45, 25, 5, 200, p.Fit),
            "pullups" => (6, 5, 0, 30, p.Fit),
            "plank" => (110, 60, 15, 480, p.Fit),
            "run5k" => (1800, 300, 1080, 3000, -p.Fit),
            "longestrun" => (10, 7, 1, 60, p.Fit),
            "steps" => (7500, 3500, 800, 30000, p.Fit),
            "workouts" => (3.5, 2, 0, 12, p.Fit),
            "yearsvegan" => (4, 3.5, 0.2, 30, p.Act * 0.5),
            "dishes" => (25, 15, 2, 150, 0),
            "restaurants" => (18, 12, 0, 120, 0),
            "proteinq" => (4, 3, 0, 30, 0),
            "chai" => (2, 1.3, 0, 8, 0),
            "helped" => (3, 4, 0, 60, p.Act),
            "outreach" => (8, 8, 0, 80, p.Act),
            "conversations" => (12, 10, 0, 120, p.Act),
            "volunteer" => (9, 8, 0, 80, p.Act),
            _ => (10, 5, 0, 100, 0),
        };
        var z = 0.65 * trait + noise * gauss();
        var v = Math.Clamp(mean + sd * z, min, max);
        return Round(def, v);
    }

    private static double Worse(MetricDef def, double value, double fraction)
    {
        var v = def.Direction == Direction.LowerIsBetter ? value * (1 + fraction) : value * (1 - fraction);
        return Round(def, Math.Clamp(v, def.HardMin, def.HardMax));
    }

    private static double Round(MetricDef def, double v) => def.Kind switch
    {
        ValueKind.Whole or ValueKind.Duration => Math.Round(v),
        _ => Math.Round(v, 1),
    };

    private static List<Person> MakePeople(Random rng)
    {
        string[] first =
        [
            "Aarav", "Aditi", "Aditya", "Akash", "Amit", "Anika", "Anjali", "Arjun", "Asha", "Ayesha", "Bhavna", "Chetan",
            "Deepa", "Dev", "Divya", "Farah", "Gaurav", "Gayatri", "Harsh", "Ishaan", "Isha", "Jay", "Juhi", "Karan",
            "Kavya", "Kiran", "Lakshmi", "Manish", "Maya", "Mihir", "Naina", "Neel", "Neha", "Nikhil", "Nisha", "Om",
            "Pallavi", "Pooja", "Prachi", "Pranav", "Priya", "Rahul", "Raj", "Ravi", "Riya", "Rohan", "Ruchi", "Sahil",
            "Sakshi", "Sameer", "Sanjana", "Shreya", "Siddharth", "Simran", "Sonal", "Sunil", "Swati", "Tanvi", "Tara",
            "Tejas", "Uma", "Varun", "Vedika", "Vikram", "Vinay", "Yash", "Zara", "Aniket", "Rutuja", "Omkar",
            "Shruti", "Mandar", "Ketaki", "Hrishikesh", "Gauri", "Nupur", "Parth", "Radhika", "Tushar", "Vaishnavi",
        ];
        string[] last =
        [
            "Agarwal", "Bhat", "Bose", "Chopra", "Dalvi", "Desai", "Gokhale", "Gupta", "Hegde", "Inamdar", "Jain",
            "Joshi", "Kapoor", "Kelkar", "Khan", "Kulkarni", "Mehta", "Menon", "Mishra", "More", "Nair", "Naik",
            "Pandey", "Patel", "Patil", "Pawar", "Phadke", "Rao", "Reddy", "Sathe", "Sawant", "Sen", "Shah", "Sharma",
            "Shinde", "Singh", "Sinha", "Thakur", "Vaidya", "Verma", "Wagh", "Yadav", "Ranade", "Gadgil", "Apte",
        ];
        (string City, int Count)[] cities = [("Pune", 150), ("Mumbai", 70), ("Bengaluru", 30), ("Delhi", 25), ("Nagpur", 12), ("Panaji", 8)];
        string[] reserved = ["Pravin Chaudhary", "Ananya Kulkarni", "Rohit Deshmukh", "Meera Iyer", "Kabir Shah", "Sneha Joshi", "Tanvi Gokhale"];

        var used = new HashSet<string>(reserved);
        var people = new List<Person>();
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        foreach (var (city, count) in cities)
        {
            for (var i = 0; i < count; i++)
            {
                string name;
                do name = $"{first[rng.Next(first.Length)]} {last[rng.Next(last.Length)]}";
                while (!used.Add(name));
                var device = Convert.ToHexString(Guid.NewGuid().ToByteArray()).ToLowerInvariant();
                people.Add(new Person(name, city, device, Gauss(), Gauss(), Signed: rng.NextDouble() < 0.7));
            }
        }
        return people;
    }
}
