using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RankMonkey.Web.Data;

namespace RankMonkey.Tests;

public class MigrationTests
{
    [Fact]
    public void The_migration_fills_each_signed_in_persons_shared_value_from_their_latest_answer_per_library_stat()
    {
        using var t = new TestDb(migrate: false);
        var migrator = t.Db.GetService<IMigrator>();
        migrator.Migrate("20261130073900_GroupJoinApproval");

        void Sql(string sql) => t.Db.Database.ExecuteSqlRaw(sql);
        Sql(@"INSERT INTO Groups (Id, Slug, Name, OwnerDeviceId, CreatedAt, ParentApproved, IsPublic, RequiresJoinApproval) VALUES (1,'aaaaaaaa','A','o','2026-01-01',0,0,0),(2,'bbbbbbbb','B','o','2026-01-01',0,0,0)");
        // Stats: plank in both groups, steps in A, a group-specific puzzle in A, a custom stat in B.
        Sql(@"INSERT INTO Stats (Id, GroupId, Position, LibraryKey, Category, Name, Question, Kind, Unit, Direction, CreatedAt) VALUES
               (1,1,0,'plank','Fitness','Plank','q',2,'',0,'2026-01-01'),
               (2,2,0,'plank','Fitness','Plank','q',2,'',0,'2026-01-01'),
               (3,1,1,'steps','Fitness','Steps','q',0,'steps',0,'2026-01-01'),
               (4,1,2,'puzzlebest','Hobbies','Puzzle','q',2,'',1,'2026-01-01'),
               (5,2,1,NULL,'Your own','Custom','q',0,'x',0,'2026-01-01')");
        // Members: asha is signed in and in both groups; guest is not signed in.
        Sql(@"INSERT INTO Members (Id, GroupId, DeviceId, UserId, Nickname, ShareCode, JoinedAt) VALUES
               (1,1,'d1','asha','Asha','c1','2026-01-01'),
               (2,2,'d1','asha','Asha','c2','2026-01-01'),
               (3,1,'d2',NULL,'Guest','c3','2026-01-01')");
        Sql(@"INSERT INTO Answers (Id, MemberId, StatId, Value, CreatedAt, UpdatedAt) VALUES
               (1,1,1,100,'2026-01-01','2026-01-10'),
               (2,2,2,150,'2026-01-01','2026-02-10'),
               (3,1,3,9000,'2026-01-01','2026-01-10'),
               (4,1,4,400,'2026-01-01','2026-01-10'),
               (5,2,5,7,'2026-01-01','2026-01-10'),
               (6,3,1,500,'2026-01-01','2026-03-10')");
        Sql(@"INSERT INTO ValueHistory (MemberId, StatId, Value, At) VALUES (1,1,100,'2026-01-10'),(2,2,150,'2026-02-10'),(3,1,500,'2026-03-10')");

        migrator.Migrate();

        var values = t.Db.PersonValues.AsNoTracking().OrderBy(v => v.LibraryKey).ToList();
        Assert.Equal(["plank", "steps"], values.Select(v => v.LibraryKey));
        Assert.All(values, v => Assert.Equal("asha", v.UserId));
        Assert.Equal(150, values[0].Value); // the newer of her two plank answers
        Assert.Equal(9000, values[1].Value);
        Assert.Equal(2, t.Db.PersonValueHistory.Count(h => h.UserId == "asha" && h.LibraryKey == "plank"));
        Assert.Equal(0, t.Db.PersonValueHistory.Count(h => h.UserId != "asha"));
        Assert.True(t.Db.Users.Count() == 0 || t.Db.Users.All(u => u.CountInPlaceRankings));
    }

    [Fact]
    public void Catalog_units_migration_maps_typed_units_and_makes_whole_counts_whole()
    {
        using var t = new TestDb(migrate: false);
        var migrator = t.Db.GetService<IMigrator>();
        migrator.Migrate("20261130213138_GroupPlaceLimit");

        void Sql(string sql) => t.Db.Database.ExecuteSqlRaw(sql);
        Sql(@"INSERT INTO Groups (Id, Slug, Name, OwnerDeviceId, CreatedAt, ParentApproved, IsPublic, RequiresJoinApproval) VALUES (1,'aaaaaaaa','A','o','2026-01-01',0,0,0)");
        // Kind: 0 Whole, 1 Decimal, 2 Duration.
        Sql(@"INSERT INTO Stats (Id, GroupId, Position, LibraryKey, Category, Name, Question, Kind, Unit, Direction, CreatedAt) VALUES
               (1,1,0,NULL,'Your own','Run','q',1,' Kms ',0,'2026-01-01'),
               (2,1,1,NULL,'Your own','Laps','q',1,'',0,'2026-01-01'),
               (3,1,2,NULL,'Your own','Swims','q',1,'Times',0,'2026-01-01'),
               (4,1,3,NULL,'Your own','Books','q',1,'books',0,'2026-01-01'),
               (5,1,4,'steps','Fitness','Steps','q',0,'Steps',0,'2026-01-01'),
               (6,1,5,NULL,'Your own','Weight','q',1,'LBS',0,'2026-01-01')");
        Sql(@"INSERT INTO Members (Id, GroupId, DeviceId, UserId, Nickname, ShareCode, JoinedAt) VALUES (1,1,'d1',NULL,'A','c1','2026-01-01')");
        // Laps are all whole; swims has a fractional value, so it stays decimal.
        Sql(@"INSERT INTO Answers (Id, MemberId, StatId, Value, CreatedAt, UpdatedAt) VALUES
               (1,1,2,12,'2026-01-01','2026-01-01'),
               (2,1,3,2.5,'2026-01-01','2026-01-01')");

        migrator.Migrate();

        var stats = t.Db.Stats.AsNoTracking().ToDictionary(s => s.Id);
        Assert.Equal(("km", RankMonkey.Web.Domain.ValueKind.Decimal), (stats[1].Unit, stats[1].Kind));
        Assert.Equal(("", RankMonkey.Web.Domain.ValueKind.Whole), (stats[2].Unit, stats[2].Kind));
        Assert.Equal(("times", RankMonkey.Web.Domain.ValueKind.Decimal), (stats[3].Unit, stats[3].Kind));
        Assert.Equal("books", stats[4].Unit); // unknown units are left as typed
        Assert.Equal("Steps", stats[5].Unit); // library stats are untouched
        Assert.Equal("lb", stats[6].Unit);
    }
}
